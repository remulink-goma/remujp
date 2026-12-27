package jp.remu.movie;

import java.io.*;
import java.nio.charset.StandardCharsets;
import java.util.*;

// 合体版 REMUJP CUT+VOL (試作) の切り出し側の芯。CUT試作の Core
// (Windows版 REMUJP_CUT (cut-app/Core.cs) の切り出し移植) をそのまま使う。
// 音側は SoundCore が担う。
// 方式・罠対策は Windows版と同じ:
//  (1)生ビットストリームでなくMKVの片をconcat (Bフレーム表示順を失わない)
//  (2)キーフレームちょうどでなくGOPの中へシーク (前GOPを入れない)
//  (3)-copyts + 絶対ptsのtrim (コンテナ開始時刻のずれを避ける)
//  (4)concatリストに正確なduration
// 位置はすべて実タイムスタンプ基準。フレームレート一定は前提にしない:
// 各フレームの実ptsを表に持ち、区間指定・境界・音はその時刻で処理する。
// 出力は入力と同じコンテナ・同じ拡張子 (変換しない)。音声コーデックだけは
// コンテナに合わせて選ぶ (MPEG-PS は AAC を持てないので MP2、WebM は Opus)。
// WebM (VP8/VP9) はこの試作だけの対応 (同梱 ffmpeg に libvpx を入れた)。
// Windows版 CUT にはまだ無い。
// このファイルはAndroid APIを使わないので、ホスト側でも同じコードで検証できる。
public final class CutCore {
    public interface Listener { void say(String s); void progress(double p); }

    // 画面に出る文言。Core は Android API を使わない (ホスト側でも同じ
    // コードで検証する) ので、リソース参照は持たず、この表をアプリ側
    // (MainActivity) が strings.xml から読み込んで差し込む。差し込まれ
    // なければ日本語の既定値のまま (ホスト側テストはこちら)。
    public static final class Texts {
        public String failedWhat = "%1$sに失敗しました: %2$s";
        public String whatVideoCopy = "映像コピー";
        public String whatReencode = "境界の作り直し";
        public String whatAudio = "音声";
        public String whatAudioJoin = "音声の連結";
        public String whatOutput = "出力";
        public String noVideo = "映像がありません。この試作では動画ファイルだけ切れます。";
        public String unsupportedCodec = "この動画は %1$s で録れています。この試作で切れるのは H.264 と MPEG-2 と VP8/VP9 の動画だけです。全体を作り直す逃げ道へは黙って進みません。";
        public String hevcName = "HEVC（高効率動画）";
        public String noAudio = "音声がありません。この試作は音のある動画用です。";
        public String noFrames = "映像フレームを読めませんでした。";
        public String noSpans = "区間がありません。残す区間を追加してください。";
        public String spanOutOfRange = "%1$s から %2$s は録画の範囲（0:00:00.000 から %3$s）の外です。";
        public String spanEndBeforeStart = "終わりが始まりより前か同じ区間があります。";
        public String spansOverlap = "区間が重なっています。";
        public String plan = "%1$d区間、合計 %2$s。作り直すのは境界の %3$.1f秒ぶんだけ、残り %4$.1f秒はコピーです。";
        public String joining = "つないでいます…";
        public String done = "できました（%1$d秒）";
        public String noWorkdir = "作業フォルダを作れませんでした。";
    }
    public static volatile Texts T = new Texts();

    // ---- 中止 ----
    // 実行中の外部プロセス (ffmpeg/ffprobe) を止めるための共有状態。
    // 音側の SoundCore も同じレジストリを使う (処理は単一スレッドで
    // 順に走るので、現在のプロセスは常に1つだけ見れば足りる)。
    // FinishService.cancel() が requestCancel() を呼び、実行中の
    // プロセスを destroy する。run/runOut はプロセス終了後に
    // Cancelled を投げ、パイプライン側が「失敗」と区別してほどける。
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

    public static final class Info {
        public double fps, t0;              // fps は平均レート（表示と目安用）
        public double[] times = new double[0];  // 表示順フレームの絶対pts
        public int frames, width, height;
        public List<Integer> keys = new ArrayList<>();
        public String codec = "", colorSpace = "bt709", colorTrc = "bt709",
                      colorPrim = "bt709", colorRange = "tv";
        public boolean hasAudio;
        public double lastInterval() { return frames >= 2 ? times[frames-1] - times[frames-2] : 1.0 / fps; }
        public double duration() { return frames == 0 ? 0 : times[frames-1] - t0 + lastInterval(); }
        // n番目フレームの絶対pts。n=frames は終端（最後のフレームの終わり）
        public double absFrame(int n) { return frames == 0 ? t0 : n <= 0 ? times[0] : n >= frames ? t0 + duration() : times[n]; }
        public double relFrame(int n) { return absFrame(n) - t0; }
        // rel秒の時点で画面に出ているフレーム番号（0始まり）
        public int frameAt(double rel) {
            if (frames == 0 || rel <= 0) return 0;
            if (rel >= duration()) return frames - 1;
            int i = Arrays.binarySearch(times, t0 + rel + 1e-6);
            if (i < 0) i = -i - 2;
            return Math.max(0, Math.min(frames - 1, i));
        }
        // rel秒以降に始まる最初のフレーム番号（0始まり）。頭出し用
        public int frameFrom(double rel) {
            if (frames == 0) return 0;
            int i = Arrays.binarySearch(times, t0 + rel - 1e-6);
            if (i < 0) i = -i - 1;
            return Math.max(0, Math.min(frames - 1, i));
        }
        // 境界（rel秒）に一番近いフレーム境界の番号。区間の端をフレームへ寄せる
        public int nearestFrame(double rel) {
            if (frames == 0 || rel <= 0) return 0;
            if (rel >= duration()) return frames;
            int i = frameAt(rel);
            double lo = times[i] - t0, hi = i + 1 < frames ? times[i + 1] - t0 : duration();
            return rel - lo <= hi - rel ? i : i + 1;
        }
    }

    public final String ffmpeg, ffprobe, tmpDir;
    public CutCore(String ffmpeg, String ffprobe, String tmpDir) {
        this.ffmpeg = ffmpeg; this.ffprobe = ffprobe; this.tmpDir = tmpDir;
    }

    static final int SR = 48000;
    static String N(double x) { return String.format(Locale.US, "%.6f", x); }
    static double db(double x) { return x > 0 ? 20 * Math.log10(x) : -999; }

    public static String fmt(double t) {
        if (t < 0) t = 0;
        long ms = Math.round(t * 1000);
        return String.format(Locale.US, "%d:%02d:%02d.%03d",
            ms / 3600000, ms / 60000 % 60, ms / 1000 % 60, ms % 1000);
    }

    // 入力として受け付ける拡張子 (Windows版 + WebM)。WebM は Windows版では
    // 「出力も同じ形式」にできないので含めていないが、この試作では libvpx を
    // 同梱したので .webm も受ける (VP8/VP9 の境界再エンコードが可能になった)。
    public static final String[] INPUT_EXTENSIONS =
        { ".mp4", ".mkv", ".ts", ".m2ts", ".mov", ".avi", ".flv", ".wmv", ".m4v", ".mpg", ".mpeg", ".webm" };
    public static boolean isSupportedInput(String name) {
        String e = extOf(name);
        for (String x : INPUT_EXTENSIONS) if (x.equals(e)) return true;
        return false;
    }
    public static String extOf(String name) {
        int dot = name.lastIndexOf('.');
        return dot > 0 ? name.substring(dot).toLowerCase(Locale.US) : "";
    }

    // ---- プロセス ----
    static String readAll(InputStream in) throws IOException {
        ByteArrayOutputStream b = new ByteArrayOutputStream();
        byte[] buf = new byte[65536]; int n;
        while ((n = in.read(buf)) > 0) b.write(buf, 0, n);
        return new String(b.toByteArray(), StandardCharsets.UTF_8);
    }
    ProcessBuilder pb(List<String> cmd) {
        ProcessBuilder b = new ProcessBuilder(cmd);
        if (tmpDir != null) b.environment().put("TMPDIR", tmpDir);
        return b;
    }
    String runOut(String exe, List<String> args) throws Exception {
        List<String> cmd = new ArrayList<>(); cmd.add(exe); cmd.addAll(args);
        Process p = pb(cmd).start();
        track(p);
        final String[] err = {""};
        Thread t = new Thread(() -> { try { err[0] = readAll(p.getErrorStream()); } catch (Exception e) {} });
        t.start();
        String o = readAll(p.getInputStream());
        int rc = p.waitFor(); t.join();
        untrack(p);
        if (cancelRequested) throw new Cancelled();
        if (rc != 0) throw new Exception(err[0].trim());
        return o;
    }
    void run(String exe, List<String> args, String what) throws Exception {
        List<String> cmd = new ArrayList<>(); cmd.add(exe); cmd.addAll(args);
        Process p = pb(cmd).start();
        track(p);
        final String[] err = {""};
        Thread t = new Thread(() -> { try { err[0] = readAll(p.getErrorStream()); } catch (Exception e) {} });
        Thread t2 = new Thread(() -> { try { readAll(p.getInputStream()); } catch (Exception e) {} });
        t.start(); t2.start();
        int rc = p.waitFor(); t.join(); t2.join();
        untrack(p);
        if (cancelRequested) throw new Cancelled();
        if (rc != 0) {
            String e = err[0].trim();
            if (e.length() > 600) e = e.substring(e.length() - 600);
            throw new Exception(String.format(T.failedWhat, what, e));
        }
    }
    static List<String> L(String... a) { return Arrays.asList(a); }

    // ---- 調べる ----
    public Info probe(String src) throws Exception {
        String out = runOut(ffprobe, L("-v", "error", "-show_entries",
            "stream=codec_type,codec_name,width,height,avg_frame_rate,color_space,color_transfer,color_primaries,color_range",
            "-of", "default", src));
        Info info = new Info();
        Map<String,String> v = null, cur = null;
        List<Map<String,String>> streams = new ArrayList<>();
        for (String line : out.split("\n")) {
            line = line.trim();
            if (line.equals("[STREAM]")) { cur = new HashMap<>(); streams.add(cur); continue; }
            int i = line.indexOf('=');
            if (cur != null && i > 0 && !line.startsWith("[")) {
                String k = line.substring(0, i), val = line.substring(i + 1);
                if (k.startsWith("TAG:")) k = k.substring(4);
                cur.putIfAbsent(k, val);
            }
        }
        for (Map<String,String> s : streams) {
            if ("video".equals(s.get("codec_type")) && v == null) v = s;
            if ("audio".equals(s.get("codec_type"))) info.hasAudio = true;
        }
        if (v == null) throw new Exception(T.noVideo);
        info.codec = v.getOrDefault("codec_name", "");
        if (!info.codec.equals("h264") && !info.codec.equals("mpeg2video")
                && !info.codec.equals("vp9") && !info.codec.equals("vp8")) {
            String friendly = info.codec.equals("hevc") ? T.hevcName : info.codec;
            throw new Exception(String.format(T.unsupportedCodec, friendly));
        }
        if (!info.hasAudio) throw new Exception(T.noAudio);
        info.width = Integer.parseInt(v.getOrDefault("width", "0"));
        info.height = Integer.parseInt(v.getOrDefault("height", "0"));
        String[] fp = v.getOrDefault("avg_frame_rate", "30/1").split("/");
        try { info.fps = Double.parseDouble(fp[0]) / (fp.length > 1 ? Double.parseDouble(fp[1]) : 1); }
        catch (NumberFormatException e) { info.fps = 0; }
        // 可変レート等で 0/0 (NaN) の時は、フレームの実時刻から後で平均を求める
        info.colorSpace = pick(v, "color_space", "bt709"); info.colorTrc = pick(v, "color_transfer", "bt709");
        info.colorPrim = pick(v, "color_primaries", "bt709"); info.colorRange = pick(v, "color_range", "tv");

        // AVI/ASFは pts が無く dts だけ返る。時刻の集合としては dts で足りる
        // (一定レートでは提示時刻と一致する)。pts があれば pts を使う (Windows版と同じ)。
        String csv = runOut(ffprobe, L("-v", "error", "-select_streams", "v:0",
            "-show_entries", "packet=pts_time,dts_time,flags", "-of", "csv=p=0", src));
        List<double[]> pk = new ArrayList<>(); // {pts, key?1:0}
        for (String line : csv.split("\n")) {
            String[] c = line.trim().split(",");
            if (c.length < 3) continue;
            double p;
            try { p = Double.parseDouble(c[0]); }
            catch (NumberFormatException e) {
                try { p = Double.parseDouble(c[1]); }
                catch (NumberFormatException e2) { continue; }
            }
            pk.add(new double[]{p, c[2].contains("K") ? 1 : 0});
        }
        if (pk.isEmpty()) throw new Exception(T.noFrames);
        pk.sort(Comparator.comparingDouble(a -> a[0]));
        info.t0 = pk.get(0)[0];
        info.frames = pk.size();
        info.times = new double[pk.size()];
        for (int i = 0; i < pk.size(); i++) {
            info.times[i] = pk.get(i)[0];
            if (pk.get(i)[1] == 1) info.keys.add(i);
        }
        if (!(info.fps > 0) || !Double.isFinite(info.fps))
            info.fps = info.frames >= 2 && info.times[info.frames-1] > info.t0
                ? (info.frames - 1) / (info.times[info.frames-1] - info.t0) : 30;
        if (info.keys.isEmpty() || info.keys.get(0) != 0) info.keys.add(0, 0);
        return info;
    }
    static String pick(Map<String,String> m, String k, String d) {
        String x = m.get(k);
        return (x != null && !x.isEmpty() && !x.equals("unknown") && !x.equals("N/A")) ? x : d;
    }

    // ---- 区間の検査。数字(秒) -> フレーム、時刻順、問題があれば理由 ----
    public static List<int[]> toFrames(Info info, List<double[]> spans) throws Exception {
        if (spans.isEmpty()) throw new Exception(T.noSpans);
        List<double[]> sorted = new ArrayList<>(spans);
        sorted.sort(Comparator.comparingDouble(s -> s[0]));
        List<int[]> r = new ArrayList<>();
        for (double[] s : sorted) {
            double a = s[0], b = s[1];
            int x = info.nearestFrame(a), y = info.nearestFrame(b);
            if (a < 0 || b > info.duration() + 0.5 / info.fps)
                throw new Exception(String.format(T.spanOutOfRange, fmt(a), fmt(b), fmt(info.duration())));
            if (y <= x) throw new Exception(T.spanEndBeforeStart);
            if (!r.isEmpty() && x < r.get(r.size()-1)[1]) throw new Exception(T.spansOverlap);
            r.add(new int[]{x, y});
        }
        return r;
    }

    // GOPの中へシークする位置（ちょうどキーフレームだと1つ前のGOPが来る）
    static double seekInto(Info info, int key) {
        int next = info.frames;
        for (int k : info.keys) if (k > key) { next = k; break; }
        double inside = Math.min(1.0, Math.max(0.05, (info.absFrame(next) - info.absFrame(key)) / 2));
        return info.absFrame(key) + inside;
    }

    // 切り出し本体。音量は変えない (af は anull 固定)。outFile の拡張子は
    // 入力と同じものが呼び出し側から渡される前提 (同形式出力)。
    public void cut(String src, Info info, List<double[]> spans,
                    File workDir, File outFile, Listener lis) throws Exception {
        List<int[]> intervals = toFrames(info, spans);
        long tStart = System.currentTimeMillis();
        String af = "anull";
        lis.progress(0.08);

        List<List<int[]>> plan = new ArrayList<>(); // {copy?1:0, x, y}
        double reencSec = 0, copySec = 0;
        for (int[] iv : intervals) {
            int a = iv[0], b = iv[1];
            int kAfter = -1, kLast = -1;
            if (info.keys.contains(a)) kAfter = a;
            else for (int k : info.keys) if (k > a) { kAfter = k; break; }
            if (info.keys.contains(b)) kLast = b;
            else for (int k : info.keys) if (k < b) kLast = k;
            List<int[]> segs = new ArrayList<>();
            if (kAfter < 0 || kAfter >= b || kLast <= a) segs.add(new int[]{0, a, b});
            else {
                if (kAfter > a) segs.add(new int[]{0, a, kAfter});
                if (kLast > kAfter) segs.add(new int[]{1, kAfter, kLast});
                if (b > kLast) segs.add(new int[]{0, kLast, b});
            }
            for (int[] s : segs) { double sec = info.absFrame(s[2]) - info.absFrame(s[1]); if (s[0] == 1) copySec += sec; else reencSec += sec; }
            plan.add(segs);
        }
        double total = 0; for (int[] i : intervals) total += info.absFrame(i[1]) - info.absFrame(i[0]);
        lis.say(String.format(Locale.US, T.plan,
            intervals.size(), fmt(total), reencSec, copySec));

        if (!workDir.exists() && !workDir.mkdirs()) throw new Exception(T.noWorkdir);
        List<String> pieces = new ArrayList<>(); List<Double> pieceDur = new ArrayList<>();
        int steps = 1 + intervals.size();
        for (List<int[]> p : plan) steps += p.size();
        int done = 0;

        String srcExt = extOf(src);
        boolean genpts = srcExt.equals(".mpg") || srcExt.equals(".mpeg")
                      || srcExt.equals(".avi") || srcExt.equals(".wmv");
        for (int ii = 0; ii < intervals.size(); ii++)
            for (int jj = 0; jj < plan.get(ii).size(); jj++) {
                int[] s = plan.get(ii).get(jj);
                int x = s[1], y = s[2];
                String name = "v" + ii + "_" + jj + ".mkv";
                pieces.add(name); pieceDur.add(info.absFrame(y) - info.absFrame(x));
                String outp = new File(workDir, name).getAbsolutePath();
                if (s[0] == 1) {
                    List<String> a = new ArrayList<>(L("-v","error","-y"));
                    // MPEG-PS と AVI/ASF は PTS の無いパケットがあり、そのままだと
                    // 片へ書けない。無い分だけ dts から生成させる (Windows版と同じ)。
                    if (genpts) { a.add("-fflags"); a.add("+genpts"); }
                    a.addAll(L("-ss",N(seekInto(info,x)),"-i",src,
                        "-map","0:v:0","-frames:v",""+(y-x),"-c:v","copy",outp));
                    run(ffmpeg, a, T.whatVideoCopy);
                } else {
                    // 再エンコード側のシークはキーフレームの実ptsちょうどへ。
                    // GOPの中へ入れると、疎なVFRではデコーダが途中で打ち切ることがある
                    // (Windows版 v0.1.8 で実測)。頭の余分は -copyts + trim が捨てる。
                    // コピー側は seekInto のまま (ちょうど/手前だと1つ前のGOPが来る)。
                    int prev = 0; for (int k : info.keys) if (k <= x) prev = k;
                    List<String> a = new ArrayList<>(L("-v","error","-y","-ss",N(info.absFrame(prev)),"-copyts","-i",src,
                        "-map","0:v:0","-vf","trim=start="+N(info.absFrame(x))+",setpts=PTS-STARTPTS",
                        "-frames:v",""+(y-x),"-an","-fps_mode","passthrough"));
                    // 再エンコードも入力と同じコーデックで (コピー部分と揃える)
                    if (info.codec.equals("mpeg2video"))
                        a.addAll(L("-c:v","mpeg2video","-q:v","2","-bf","2",
                            "-g","100000","-sc_threshold","0"));
                    else if (info.codec.equals("vp9"))
                        // libvpx-vp9。隠しフレーム (alt-ref) を作ると
                        // 1パケット=1フレームの前提が崩れるので切る。
                        a.addAll(L("-c:v","libvpx-vp9","-crf","16","-b:v","0",
                            "-deadline","good","-cpu-used","2","-row-mt","1",
                            "-g","100000","-auto-alt-ref","0","-lag-in-frames","0"));
                    else if (info.codec.equals("vp8"))
                        a.addAll(L("-c:v","libvpx","-crf","8","-b:v","0",
                            "-deadline","good","-cpu-used","2",
                            "-g","100000","-auto-alt-ref","0","-lag-in-frames","0"));
                    else
                        a.addAll(L("-c:v","libx264","-profile:v","high","-preset","veryfast","-crf","16",
                            "-refs","2","-bf","3","-g","100000","-sc_threshold","0",
                            "-x264-params","weightp=0:weightb=0:b-pyramid=2"));
                    a.addAll(L("-color_primaries",info.colorPrim,"-color_trc",info.colorTrc,
                        "-colorspace",info.colorSpace,"-color_range",info.colorRange,outp));
                    run(ffmpeg, a, T.whatReencode);
                }
                lis.progress(0.08 + 0.82 * (++done) / steps);
            }

        List<String> wavs = new ArrayList<>();
        for (int ii = 0; ii < intervals.size(); ii++) {
            int a = intervals.get(ii)[0], b = intervals.get(ii)[1];
            double start = info.absFrame(a), dur = info.absFrame(b) - start;
            double pre = Math.min(1.0, start);
            String name = "a" + ii + ".wav"; wavs.add(name);
            run(ffmpeg, L("-v","error","-y","-ss",N(Math.max(0, start-pre-1)),"-copyts","-i",src,
                "-map","0:a:0","-ac","2","-ar",""+SR,
                "-af","atrim=start="+N(start-pre)+",asetpts=PTS-STARTPTS,"+af+",atrim=start="+N(pre)+":end="+N(dur+pre)+",asetpts=PTS-STARTPTS",
                "-c:a","pcm_s16le", new File(workDir, name).getAbsolutePath()), T.whatAudio);
            lis.progress(0.08 + 0.82 * (++done) / steps);
        }
        StringBuilder al = new StringBuilder();
        for (String w : wavs) al.append("file '").append(w).append("'\n");
        write(new File(workDir, "alist.txt"), al.toString());
        run(ffmpeg, L("-v","error","-y","-f","concat","-safe","0",
            "-i", new File(workDir,"alist.txt").getAbsolutePath(), "-c","copy",
            new File(workDir,"audio.wav").getAbsolutePath()), T.whatAudioJoin);
        StringBuilder vl = new StringBuilder();
        for (int i = 0; i < pieces.size(); i++)
            vl.append("file '").append(pieces.get(i)).append("'\nduration ")
              .append(N(pieceDur.get(i))).append("\n");
        write(new File(workDir, "vlist.txt"), vl.toString());

        lis.say(T.joining);
        // 出力は入力と同じコンテナ・同じ拡張子で出す。変換はしない。
        // 音声コーデックだけはコンテナに合わせて選ぶ (MPEG-PS は AAC を持てないので MP2、
        // WebM は Opus か Vorbis しか持てないので Opus)。
        String outExt = extOf(outFile.getName());
        boolean ps = outExt.equals(".mpg") || outExt.equals(".mpeg");
        boolean webm = outExt.equals(".webm");
        String acodec = ps ? "mp2" : webm ? "opus" : "aac", abitrate = ps ? "256k" : "320k";
        List<String> fa = new ArrayList<>(L("-v","error","-n","-f","concat","-safe","0",
            "-i", new File(workDir,"vlist.txt").getAbsolutePath(),
            "-i", new File(workDir,"audio.wav").getAbsolutePath(),
            "-map","0:v","-map","1:a","-c:v","copy","-c:a",acodec,"-b:a",abitrate));
        // 同梱の Opus エンコーダは FFmpeg 純正 (実験扱い) なので -strict -2 が要る
        if (webm) { fa.add("-strict"); fa.add("-2"); }
        fa.add(outFile.getAbsolutePath());
        if (outFile.exists()) outFile.delete();
        try {
            run(ffmpeg, fa, T.whatOutput);
        } catch (Exception e) { if (outFile.exists()) outFile.delete(); throw e; }
        lis.progress(1);
        lis.say(String.format(T.done, Math.round((System.currentTimeMillis()-tStart)/1000.0)));
    }
    static void write(File f, String s) throws IOException {
        try (FileOutputStream o = new FileOutputStream(f)) { o.write(s.getBytes(StandardCharsets.UTF_8)); }
    }
}
