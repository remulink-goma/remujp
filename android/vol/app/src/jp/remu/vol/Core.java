package jp.remu.vol;

import java.io.*;
import java.nio.charset.StandardCharsets;
import java.util.*;
import java.util.regex.*;

// Android版 REMUJP VOL (試作) の芯。Android API を使わない部分だけをここに置く。
// 方式は Windows版 REMUJP_VOL と同じ:
//  - 音量調整: 左右バランス補正 (左右RMSを幾何平均にそろえる) を
//    音量調整の一部として常に行い、バランスを通した後の信号を
//    ffmpeg loudnorm で測って integrated LUFS とトゥルーピークを取り、
//    全体ゲイン = 目標LUFS - 実測LUFS を掛ける (トゥルーピーク 0dB を
//    超えない範囲)。目標LUFS は利用者が変えられる (既定 -14)。
//  - マスタリング: 同梱の phase_limiter (ai-mastering/phaselimiter の ARM 移植) を
//    Windows版と同じ引数 (mastering5 / reference -9 / eval 40000 / seed 1) で実行する。
//    「左右を合わせてからマスタリング」がオンの時は、先に音声を WAV に出して、
//    Windows版 VOL の計測 (100msブロック、合成RMS > -50dBFS の部分の左右RMS) と
//    同じ測り方で左右RMSを測り、幾何平均への pan 補正 (Level.Balance と同じ式) を
//    掛けた WAV をエンジンに渡す。
public final class Core {
    public interface Listener { void say(String s); }

    public final String ffmpeg, engine, cacheFile, tmpDir;
    public Core(String ffmpeg, String engine, String cacheFile, String tmpDir) {
        this.ffmpeg = ffmpeg; this.engine = engine;
        this.cacheFile = cacheFile; this.tmpDir = tmpDir;
    }

    static String readAll(InputStream in) throws IOException {
        ByteArrayOutputStream b = new ByteArrayOutputStream();
        byte[] buf = new byte[65536]; int n;
        while ((n = in.read(buf)) > 0) b.write(buf, 0, n);
        return new String(b.toByteArray(), StandardCharsets.UTF_8);
    }

    // ---- 中止 ----
    // 実行中の外部プロセス (ffmpeg / phase_limiter) を止めるための
    // 共有状態。処理は単一スレッドで順に走るので、現在のプロセスは
    // 常に1つだけ見れば足りる。RunService.requestCancel() が
    // requestCancel() を呼び、実行中のプロセスを destroy する。
    // run はプロセス終了後に Cancelled を投げ、呼び出し側が「失敗」
    // と区別してほどける。
    public static final class Cancelled extends Exception {
        public Cancelled() { super("cancelled"); }
    }
    static volatile Process currentProcess;
    public static volatile boolean cancelRequested = false;

    public static void resetCancel() { cancelRequested = false; }
    public static void requestCancel() {
        cancelRequested = true;
        Process p = currentProcess;
        if (p != null) killNow(p);
    }
    static void killNow(final Process p) {
        p.destroy();
        // SIGTERM で死なない相手には、少し待ってから強制終了する
        Thread k = new Thread(() -> {
            try { Thread.sleep(800); } catch (InterruptedException ignored) { }
            if (p.isAlive()) p.destroyForcibly();
        });
        k.setDaemon(true);
        k.start();
    }
    static void track(Process p) {
        currentProcess = p;
        // 「やめる」が押された直後に始まったプロセスも、その場で止める
        // (押した時点ではまだ前の処理の合間で、プロセスが無かった場合)
        if (cancelRequested) killNow(p);
    }
    static void untrack(Process p) { if (currentProcess == p) currentProcess = null; }
    public static void throwIfCancelled() throws Cancelled {
        if (cancelRequested) throw new Cancelled();
    }

    // プロセスを実行し、stderr を行ごとに listener へ流す。戻り値は終了コード。
    // 中止されたら終了コードでなく Cancelled を投げる。
    int run(List<String> cmd, Listener listener) throws Exception {
        ProcessBuilder pb = new ProcessBuilder(cmd);
        pb.environment().put("TMPDIR", tmpDir);
        pb.redirectErrorStream(true);
        Process p = pb.start();
        track(p);
        BufferedReader r = new BufferedReader(
            new InputStreamReader(p.getInputStream(), StandardCharsets.UTF_8));
        String line;
        while ((line = r.readLine()) != null) if (listener != null) listener.say(line);
        int rc = p.waitFor();
        untrack(p);
        if (cancelRequested) throw new Cancelled();
        return rc;
    }

    static List<String> cmd(String exe, String... args) {
        List<String> c = new ArrayList<>(); c.add(exe); c.addAll(Arrays.asList(args));
        return c;
    }

    public boolean hasVideo(File input) throws Exception {
        Process p = new ProcessBuilder(cmd(ffmpeg, "-i", input.getAbsolutePath())).start();
        String err = readAll(p.getErrorStream());
        p.waitFor();
        return err.contains("Video:");
    }

    static double jsonNum(String text, String key) {
        Matcher m = Pattern.compile("\"" + key + "\"\\s*:\\s*\"?(-?[0-9.]+)").matcher(text);
        if (!m.find()) throw new IllegalStateException("loudnorm output is missing " + key);
        return Double.parseDouble(m.group(1));
    }

    // 音量調整 (LUFS)。出力は動画なら MP4 (映像コピー+AAC)、音だけなら M4A。
    // 左右バランスは音量調整の一部として常に行う (Windows版と同じ)。
    // バランスで全体の音量も動くので、loudnorm の計測は pan を通した後の
    // 信号で行う (バランス前の信号で測ると目標 LUFS から外れる)。
    // 順序は合体版 REMUJP CUT の SoundCore.level と同じ。
    public File level(File input, File outDir, double targetLufs, Listener listener) throws Exception {
        // 1) 左右バランスの倍率を先に決める。
        //    測り方はマスタリング前バランスと同じ (100msブロック、合成RMS が
        //    -50dBFS を超える部分の左右RMS、幾何平均への pan 補正)。
        File srcWav = new File(outDir, "level-src.wav");
        if (run(cmd(ffmpeg, "-y", "-i", input.getAbsolutePath(),
                "-acodec", "pcm_f32le", "-ac", "2", "-ar", "44100", "-f", "wav",
                srcWav.getAbsolutePath()), listener) != 0 || !srcWav.exists())
            throw new IllegalStateException("decode to WAV failed");
        String pan = null;
        double[] rms = measureChannelRms(srcWav);
        if (rms == null) {
            if (listener != null) listener.say("balance: no active signal measured, skipped");
        } else {
            double[] bal = balanceGains(rms[0], rms[1]);
            if (listener != null) listener.say(String.format(Locale.US,
                "balance: L/R RMS %.2f / %.2f dB -> gains x%.4f / x%.4f",
                20 * Math.log10(rms[0]), 20 * Math.log10(rms[1]), bal[0], bal[1]));
            if (bal[0] != 1.0 || bal[1] != 1.0) pan = panFilter(bal[0], bal[1]);
        }
        srcWav.delete();
        // 2) 計測 (バランスを通した後の信号で測る)
        //    -vn が必須: 同梱 ffmpeg には映像デコーダが無いため、映像ストリームを
        //    null 出力へ流そうとすると "no decoder found" で計測ごと失敗する
        //    (2026-12-23 実機で一括・単一とも音量調整が全件失敗した原因)。
        String measureAf = (pan != null ? pan + "," : "") + "loudnorm=print_format=json";
        List<String> probe = cmd(ffmpeg, "-i", input.getAbsolutePath(),
            "-vn", "-af", measureAf, "-f", "null", "-");
        ProcessBuilder pb = new ProcessBuilder(probe);
        pb.environment().put("TMPDIR", tmpDir);
        pb.redirectErrorStream(true);
        Process p = pb.start();
        track(p);
        String log = readAll(p.getInputStream());
        int probeRc = p.waitFor();
        untrack(p);
        if (cancelRequested) throw new Cancelled();
        if (probeRc != 0) throw new IllegalStateException("loudnorm measurement failed");
        double inI = jsonNum(log, "input_i");
        double inTp = jsonNum(log, "input_tp");
        double gain = targetLufs - inI;
        if (inTp + gain > 0.0) gain = -inTp;   // トゥルーピーク ceiling 0 dB
        if (listener != null) listener.say(String.format(Locale.US,
            "measured %.2f LUFS / TP %.2f dB -> gain %+.2f dB", inI, inTp, gain));
        // 3) 適用
        boolean video = hasVideo(input);
        File out = new File(outDir, video ? "level.mp4" : "level.m4a");
        String af = (pan != null ? pan + "," : "")
            + String.format(Locale.US, "volume=%.2fdB", gain);
        List<String> apply = cmd(ffmpeg, "-y", "-i", input.getAbsolutePath(),
            "-af", af,
            "-c:v", "copy", "-c:a", "aac", "-b:a", "192k", out.getAbsolutePath());
        if (run(apply, listener) != 0 || !out.exists())
            throw new IllegalStateException("level apply failed");
        return out;
    }

    // WAV (IEEE float / 16bit int) を読み、Windows版 VOL の Measure と同じ
    // ゲート付きで左右チャンネルの RMS を測る。能動ブロックが無ければ null。
    static double[] measureChannelRms(File wav) throws IOException {
        byte[] header = new byte[12];
        try (InputStream in = new BufferedInputStream(new FileInputStream(wav))) {
            if (in.read(header) != 12 || header[0] != 'R' || header[1] != 'I'
                    || header[2] != 'F' || header[3] != 'F')
                throw new IOException("not a WAV file: " + wav);
            int format = -1, channels = 0, sampleRate = 0, bits = 0;
            long dataBytes = -1;
            byte[] chunkHead = new byte[8];
            while (dataBytes < 0) {
                if (in.read(chunkHead) != 8) throw new IOException("WAV has no data chunk");
                long size = u32le(chunkHead, 4);
                String id = new String(chunkHead, 0, 4, StandardCharsets.US_ASCII);
                if (id.equals("fmt ")) {
                    byte[] fmt = new byte[(int) size];
                    if (in.read(fmt) != fmt.length) throw new IOException("short fmt chunk");
                    format = u16le(fmt, 0); channels = u16le(fmt, 2);
                    sampleRate = (int) u32le(fmt, 4); bits = u16le(fmt, 14);
                    if (format == 0xFFFE && fmt.length >= 26)
                        format = u16le(fmt, 24);   // WAVE_FORMAT_EXTENSIBLE の実タグ
                    if (size % 2 == 1) in.skip(1);
                } else if (id.equals("data")) {
                    dataBytes = size;
                } else {
                    in.skip(size + (size % 2 == 1 ? 1 : 0));
                }
            }
            if (channels != 2 || sampleRate <= 0 || !(format == 3 || format == 1))
                throw new IOException("unsupported WAV for RMS measure: format=" + format
                    + " channels=" + channels + " rate=" + sampleRate);
            int bytesPerSample = (format == 3) ? 4 : 2;
            int blockFrames = sampleRate / 10;              // 100ms ブロック
            byte[] block = new byte[blockFrames * 2 * bytesPerSample];
            double gate = Math.pow(10, -50.0 / 20);         // -50 dBFS
            double ss0 = 0, ss1 = 0; long activeFrames = 0;
            long remaining = dataBytes;
            while (remaining >= block.length) {
                int got = 0;
                while (got < block.length) {
                    int r = in.read(block, got, block.length - got);
                    if (r < 0) break;
                    got += r;
                }
                if (got < block.length) break;              // 末尾の端数ブロックは入れない
                remaining -= got;
                double s0 = 0, s1 = 0;
                for (int i = 0; i < blockFrames; i++) {
                    double l = sampleAt(block, (2 * i) * bytesPerSample, format);
                    double r = sampleAt(block, (2 * i + 1) * bytesPerSample, format);
                    s0 += l * l; s1 += r * r;
                }
                if (Math.sqrt((s0 + s1) / (2.0 * blockFrames)) > gate) {
                    ss0 += s0; ss1 += s1; activeFrames += blockFrames;
                }
            }
            if (activeFrames == 0) return null;
            return new double[]{ Math.sqrt(ss0 / activeFrames), Math.sqrt(ss1 / activeFrames) };
        }
    }

    static int u16le(byte[] b, int o) { return (b[o] & 0xFF) | ((b[o + 1] & 0xFF) << 8); }
    static long u32le(byte[] b, int o) {
        return (b[o] & 0xFFL) | ((b[o + 1] & 0xFFL) << 8)
             | ((b[o + 2] & 0xFFL) << 16) | ((b[o + 3] & 0xFFL) << 24);
    }
    static double sampleAt(byte[] b, int o, int format) {
        if (format == 3) {
            int bits = (b[o] & 0xFF) | ((b[o + 1] & 0xFF) << 8)
                     | ((b[o + 2] & 0xFF) << 16) | (b[o + 3] << 24);
            return Float.intBitsToFloat(bits);
        }
        return ((b[o] & 0xFF) | (b[o + 1] << 8)) / 32768.0;
    }

    // Windows版 Level.Balance と同じ: 左右RMSの幾何平均にそろえる倍率。
    // 片側が無音なら補正しない。
    static double[] balanceGains(double rmsL, double rmsR) {
        if (rmsL <= 0 || rmsR <= 0) return new double[]{1.0, 1.0};
        double geo = Math.sqrt(rmsL * rmsR);
        return new double[]{ geo / rmsL, geo / rmsR };
    }

    static String panFilter(double gl, double gr) {
        return String.format(Locale.US, "pan=stereo|c0=%.8f*c0|c1=%.8f*c1", gl, gr);
    }

    // マスタリング (phase_limiter, Windows版 VOL と同じ引数)。
    // 結果は WAV。入力に映像があれば、それを映像コピー+マスタリング音声で MP4 化したものも返す。
    // balanceFirst がオンなら、エンジンに渡す前に左右バランスを合わせる。
    public File mastering(File input, File outDir, boolean balanceFirst, Listener listener) throws Exception {
        // エンジンが内部で行うのと同じ形式 (float WAV / 2ch / 44100) に先に出す。
        // バランス計測にも、エンジンへの入力にも、この WAV を使う。
        File srcWav = new File(outDir, "src.wav");
        if (run(cmd(ffmpeg, "-y", "-i", input.getAbsolutePath(),
                "-acodec", "pcm_f32le", "-ac", "2", "-ar", "44100", "-f", "wav",
                srcWav.getAbsolutePath()), listener) != 0 || !srcWav.exists())
            throw new IllegalStateException("decode to WAV failed");
        File engineIn = srcWav;
        if (balanceFirst) {
            double[] rms = measureChannelRms(srcWav);
            if (rms == null) {
                if (listener != null) listener.say("balance: no active signal measured, skipped");
            } else {
                double[] bal = balanceGains(rms[0], rms[1]);
                if (listener != null) listener.say(String.format(Locale.US,
                    "balance: L/R RMS %.2f / %.2f dB -> gains x%.4f / x%.4f",
                    20 * Math.log10(rms[0]), 20 * Math.log10(rms[1]), bal[0], bal[1]));
                if (bal[0] != 1.0 || bal[1] != 1.0) {
                    File balWav = new File(outDir, "balanced.wav");
                    if (run(cmd(ffmpeg, "-y", "-i", srcWav.getAbsolutePath(),
                            "-af", panFilter(bal[0], bal[1]),
                            "-acodec", "pcm_f32le", balWav.getAbsolutePath()), listener) != 0
                            || !balWav.exists())
                        throw new IllegalStateException("balance apply failed");
                    engineIn = balWav;
                }
            }
        }
        File wav = new File(outDir, "mastered.wav");
        List<String> c = cmd(engine,
            "--input", engineIn.getAbsolutePath(),
            "--disable_input_encode", "true",
            "--output", wav.getAbsolutePath(),
            // エンジンの --tmp 既定値は /tmp/phase_limiter で、Android には
            // /tmp が無いため実機で create_directories が例外になった
            // (2026-12-23 実機テスト)。アプリのキャッシュ領域を明示する。
            "--tmp", new File(tmpDir, "phase_limiter").getAbsolutePath(),
            "--ffmpeg", ffmpeg,
            "--sound_quality2_cache", cacheFile,
            "--mastering", "true",
            "--low_cut_freq", "20",
            "--high_cut_freq", "20000",
            "--lowpass_true_peak_cut_freq", "15000",
            "--limiter_external_oversample", "1",
            "--limiter_internal_oversample", "1",
            "--max_iter1", "100",
            "--max_iter2", "400",
            "--noise_update_mode", "linear",
            "--mastering_mode", "mastering5",
            "--limiting_mode", "phase",
            "--reference", "-9",
            "--reference_mode", "loudness",
            "--mastering_matching_level", "1",
            "--mastering_ms_matching_level", "1",
            "--mastering5_mastering_level", "1",
            "--erb_eval_func_weighting", "true",
            "--pre_compression", "true",
            "--ceiling_mode", "true_peak",
            "--ceiling", "0",
            "--output_format", "wav",
            "--sample_rate", "44100",
            "--bit_depth", "16",
            "--worker_count", "0",
            "--mastering5_optimization_algorithm", "de_prmm",
            "--mastering5_optimization_max_eval_count", "40000",
            "--mastering5_optimization_seed", "1");
        if (run(c, listener) != 0 || !wav.exists())
            throw new IllegalStateException("phase_limiter failed");
        if (hasVideo(input)) {
            File mp4 = new File(outDir, "mastered.mp4");
            List<String> mux = cmd(ffmpeg, "-y",
                "-i", input.getAbsolutePath(), "-i", wav.getAbsolutePath(),
                "-map", "0:v:0", "-map", "1:a:0",
                "-c:v", "copy", "-c:a", "aac", "-b:a", "320k",
                "-shortest", mp4.getAbsolutePath());
            if (run(mux, listener) == 0 && mp4.exists()) return mp4;
        }
        return wav;
    }
}
