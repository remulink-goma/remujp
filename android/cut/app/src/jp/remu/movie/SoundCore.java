package jp.remu.movie;

import java.io.*;
import java.nio.charset.StandardCharsets;
import java.util.*;
import java.util.regex.*;

// 合体版 REMUJP CUT+VOL (試作) の音側の芯。Android版 REMUJP VOL (試作) の
// Core を土台に、合体版の都合で変えた所:
//  - 出力ファイルは呼び出し側が決める (名前・コンテナはこちらでは決めない)。
//    コンテナは入力と同じものが渡される前提で、音声コーデックだけ
//    コンテナに合わせて選ぶ (CUT 側と同じ規則: MPEG-PS は MP2、WebM は
//    Opus、それ以外は AAC)。
//  - 音量調整にも左右バランス補正を入れた (音量調整の一部として常時。
//    測り方はマスタリングの前バランスと同じ: 100msブロック、合成RMS が
//    -50dBFS を超える部分の左右RMS、幾何平均への pan 補正)。
// 方式は Windows版 REMUJP_VOL と同じ:
//  - 音量調整: ffmpeg loudnorm で integrated LUFS とトゥルーピークを測り、
//    全体ゲイン = 目標LUFS - 実測LUFS を掛ける (トゥルーピーク 0dB を
//    超えない範囲)。
//  - マスタリング: 同梱の phase_limiter (ai-mastering/phaselimiter の
//    ARM 移植) を Windows版と同じ引数 (mastering5 / reference -9 /
//    eval 40000 / seed 1) で実行する。「左右を合わせてからマスタリング」が
//    オンなら、エンジンに渡す前に pan 補正した WAV を作る。
// このファイルは Android API を使わない。
public final class SoundCore {
    public interface Listener { void say(String s); }

    public final String ffmpeg, engine, cacheFile, tmpDir;
    public SoundCore(String ffmpeg, String engine, String cacheFile, String tmpDir) {
        this.ffmpeg = ffmpeg; this.engine = engine;
        this.cacheFile = cacheFile; this.tmpDir = tmpDir;
    }

    static String readAll(InputStream in) throws IOException {
        ByteArrayOutputStream b = new ByteArrayOutputStream();
        byte[] buf = new byte[65536]; int n;
        while ((n = in.read(buf)) > 0) b.write(buf, 0, n);
        return new String(b.toByteArray(), StandardCharsets.UTF_8);
    }

    // プロセスを実行し、stderr を行ごとに listener へ流す。戻り値は終了コード。
    // 中止レジストリ (CutCore 側) に載せるので、「やめる」で実際に止まる。
    // 中止されたら終了コードでなく CutCore.Cancelled を投げる。
    int run(List<String> cmd, Listener listener) throws Exception {
        ProcessBuilder pb = new ProcessBuilder(cmd);
        pb.environment().put("TMPDIR", tmpDir);
        pb.redirectErrorStream(true);
        Process p = pb.start();
        CutCore.track(p);
        BufferedReader r = new BufferedReader(
            new InputStreamReader(p.getInputStream(), StandardCharsets.UTF_8));
        String line;
        while ((line = r.readLine()) != null) if (listener != null) listener.say(line);
        int rc = p.waitFor();
        CutCore.untrack(p);
        if (CutCore.cancelRequested) throw new CutCore.Cancelled();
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

    // 出力コンテナ (拡張子) に合わせた音声コーデック指定。CUT 側と同じ規則。
    static void addAudioCodec(List<String> a, File outFile) {
        String ext = CutCore.extOf(outFile.getName());
        if (ext.equals(".mpg") || ext.equals(".mpeg")) {
            a.addAll(Arrays.asList("-c:a", "mp2", "-b:a", "256k"));
        } else if (ext.equals(".webm")) {
            a.addAll(Arrays.asList("-c:a", "opus", "-b:a", "320k", "-strict", "-2"));
        } else {
            a.addAll(Arrays.asList("-c:a", "aac", "-b:a", "320k"));
        }
    }

    // 音量調整 (LUFS)。左右バランスは音量調整の一部として常に行う
    // (Windows版 VOL と同じ。バランススイッチはマスタリング専用で、
    // ここには関係しない)。
    // 順序は Windows版 VOL と同じく「先にバランス、後で音量」: バランスで
    // 全体の音量も動くので、loudnorm の計測は pan を通した後の信号で
    // 行う (バランス前の信号で測ると目標 LUFS から外れる)。
    // 目標 LUFS は利用者が変えられる (既定 -14)。
    public void level(File input, File outFile, double targetLufs,
                      Listener listener) throws Exception {
        // 1) 左右バランスの倍率を先に決める。
        //    測り方はマスタリング前バランスと同じ
        String pan = null;
        {
            File dir = outFile.getParentFile();
            File srcWav = new File(dir, "level-src.wav");
            if (run(cmd(ffmpeg, "-y", "-i", input.getAbsolutePath(),
                    "-acodec", "pcm_f32le", "-ac", "2", "-ar", "44100", "-f", "wav",
                    srcWav.getAbsolutePath()), listener) != 0 || !srcWav.exists())
                throw new IllegalStateException("decode to WAV failed");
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
        }
        // 2) 計測 (バランスを通した後の信号で測る)
        String measureAf = (pan != null ? pan + "," : "") + "loudnorm=print_format=json";
        List<String> probe = cmd(ffmpeg, "-i", input.getAbsolutePath(),
            "-af", measureAf, "-f", "null", "-");
        ProcessBuilder pb = new ProcessBuilder(probe);
        pb.environment().put("TMPDIR", tmpDir);
        pb.redirectErrorStream(true);
        Process p = pb.start();
        CutCore.track(p);
        String log = readAll(p.getInputStream());
        int probeRc = p.waitFor();
        CutCore.untrack(p);
        if (CutCore.cancelRequested) throw new CutCore.Cancelled();
        if (probeRc != 0) throw new IllegalStateException("loudnorm measurement failed");
        double inI = jsonNum(log, "input_i");
        double inTp = jsonNum(log, "input_tp");
        double gain = targetLufs - inI;
        if (inTp + gain > 0.0) gain = -inTp;   // トゥルーピーク ceiling 0 dB
        if (listener != null) listener.say(String.format(Locale.US,
            "measured %.2f LUFS / TP %.2f dB -> gain %+.2f dB", inI, inTp, gain));
        // 3) 適用 (映像はコピー、音だけ整える)
        String af = (pan != null ? pan + "," : "")
            + String.format(Locale.US, "volume=%.2fdB", gain);
        List<String> apply = new ArrayList<>(cmd(ffmpeg, "-y", "-i", input.getAbsolutePath(),
            "-af", af, "-c:v", "copy"));
        addAudioCodec(apply, outFile);
        apply.add(outFile.getAbsolutePath());
        if (run(apply, listener) != 0 || !outFile.exists())
            throw new IllegalStateException("level apply failed");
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
    // エンジンの結果 WAV を、入力の映像 (あればコピー) と合わせて
    // outFile (入力と同じコンテナ) へ出す。
    // balanceFirst がオンなら、エンジンに渡す前に左右バランスを合わせる。
    public void mastering(File input, File outFile, boolean balanceFirst,
                          Listener listener) throws Exception {
        File dir = outFile.getParentFile();
        // エンジンが内部で行うのと同じ形式 (float WAV / 2ch / 44100) に先に出す。
        // バランス計測にも、エンジンへの入力にも、この WAV を使う。
        File srcWav = new File(dir, "src.wav");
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
                    File balWav = new File(dir, "balanced.wav");
                    if (run(cmd(ffmpeg, "-y", "-i", srcWav.getAbsolutePath(),
                            "-af", panFilter(bal[0], bal[1]),
                            "-acodec", "pcm_f32le", balWav.getAbsolutePath()), listener) != 0
                            || !balWav.exists())
                        throw new IllegalStateException("balance apply failed");
                    engineIn = balWav;
                }
            }
        }
        File wav = new File(dir, "mastered.wav");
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
        // 映像 (あれば) はコピー、音はマスタリング結果に差し替えて、
        // 入力と同じコンテナで出す。映像が無い入力なら音だけを出す。
        List<String> mux;
        if (hasVideo(input)) {
            mux = new ArrayList<>(cmd(ffmpeg, "-y",
                "-i", input.getAbsolutePath(), "-i", wav.getAbsolutePath(),
                "-map", "0:v:0", "-map", "1:a:0", "-c:v", "copy"));
        } else {
            mux = new ArrayList<>(cmd(ffmpeg, "-y", "-i", wav.getAbsolutePath()));
        }
        addAudioCodec(mux, outFile);
        mux.add("-shortest");
        mux.add(outFile.getAbsolutePath());
        if (run(mux, listener) != 0 || !outFile.exists())
            throw new IllegalStateException("mastering mux failed");
    }
}
