using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;

// REMUJP_CUTの芯。smart-cut-check.md で実測した方式そのまま:
// 境界のGOPだけ再エンコードし、中の完全なGOPは映像コピーでつなぐ。
// 罠対策: (1)生ビットストリームでなくMKVの片をconcat (2)キーフレームちょうどでなく
// GOPの中へシーク (3)-copyts+絶対ptsのtrim (4)concatリストに正確なduration。
// 音は残す区間だけを LUFS (BS.1770、ffmpeg loudnorm解析) で測ってから、
// その区間に掛ける (v0.1.12〜。全体を測ると長い録画で測定に時間がかかり、
// 切り捨てる部分の音量に引きずられる)。複数区間はつないで1回で測る。
// 位置はすべて実タイムスタンプ基準 (v0.1.8〜)。フレームレート一定は前提にしない:
// 各フレームの実ptsを表に持ち、区間指定・境界・音はその時刻で処理するので、
// 可変フレームレートの録画もそのまま開いて切れる。
// 出力は入力と同じコンテナで出す (v0.1.11〜)。変換はしない。

record Tools(string Ffmpeg, string Ffprobe, string Ffplay);

class Info
{
    public double Fps, T0;                               // Fpsは平均レート(表示と目安用)
    public double[] Times = Array.Empty<double>();     // 表示順フレームの絶対pts
    public int Width, Height;
    public List<int> Keys = new();
    public string Codec = "", ColorSpace = "bt709", ColorTrc = "bt709", ColorPrim = "bt709", ColorRange = "tv";
    public bool HasAudio;
    public int AudioChannels = 2;
    public int Frames => Times.Length;
    public double LastInterval => Frames >= 2 ? Times[^1] - Times[^2] : 1.0 / Fps;
    public double Duration => Frames == 0 ? 0 : Times[^1] - T0 + LastInterval;   // 0 = 最初のフレーム
    public double Abs(double t) => T0 + t;               // 表示の数字 -> 絶対pts
    // n番目フレームの絶対pts。n=Framesは終端(最後のフレームの終わり)
    public double AbsFrame(int n) => Frames == 0 ? T0 : n <= 0 ? Times[0] : n >= Frames ? T0 + Duration : Times[n];
    public double RelFrame(int n) => AbsFrame(n) - T0;
    // rel秒の時点で画面に出ているフレーム番号(0始まり)
    public int FrameAt(double rel)
    {
        if (Frames == 0 || rel <= 0) return 0;
        if (rel >= Duration) return Frames - 1;
        int i = Array.BinarySearch(Times, T0 + rel + 1e-6);
        if (i < 0) i = ~i - 1;
        return Math.Clamp(i, 0, Frames - 1);
    }
    // rel秒以降に始まる最初のフレーム番号(0始まり)。再生の頭出し用
    public int FrameFrom(double rel)
    {
        if (Frames == 0) return 0;
        int i = Array.BinarySearch(Times, T0 + rel - 1e-6);
        if (i < 0) i = ~i;
        return Math.Clamp(i, 0, Frames - 1);
    }
    // 境界(rel秒)に一番近いフレーム境界の番号。区間の端をフレームへ寄せる
    public int NearestFrame(double rel)
    {
        if (Frames == 0 || rel <= 0) return 0;
        if (rel >= Duration) return Frames;
        int i = FrameAt(rel);
        double lo = Times[i] - T0, hi = i + 1 < Frames ? Times[i + 1] - T0 : Duration;
        return rel - lo <= hi - rel ? i : i + 1;
    }
}

// 設定の保存。%LOCALAPPDATA%\REMUJP_CUT\settings.txt に key=value のテキストで持つ
// (REMUJP_VOL と同じ流儀)。音量の目標LUFSと、処理モード (音量調整/マスタリング)。
// 保存は読み直してから片方のキーだけ書き換える (もう片方を消さない)。
static class Settings
{
    public const double DefaultTargetLufs = -14.0;
    public const double MinTargetLufs = -60.0, MaxTargetLufs = 0.0;
    public static string Dir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "REMUJP_CUT");
    public static string FilePath => Path.Combine(Dir, "settings.txt");

    public static bool TryParseTarget(string? s, out double v)
    {
        v = DefaultTargetLufs;
        if (s == null) return false;
        s = s.Trim().Replace(',', '.');
        if (!double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var x)) return false;
        if (!double.IsFinite(x) || x < MinTargetLufs || x > MaxTargetLufs) return false;
        v = Math.Round(x, 1);
        return true;
    }

    static Dictionary<string, string> ReadKv(string? path)
    {
        var kv = new Dictionary<string, string>();
        try
        {
            foreach (var line in File.ReadAllLines(path ?? FilePath))
            {
                var p = line.Split('=', 2);
                if (p.Length == 2) kv[p[0].Trim()] = p[1].Trim();
            }
        }
        catch { }
        return kv;
    }

    static void WriteKv(Dictionary<string, string> kv, string? path)
    {
        path ??= FilePath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var lines = new List<string>();
        if (kv.TryGetValue("target_lufs", out var t)) lines.Add("target_lufs=" + t);
        if (kv.TryGetValue("mode", out var m)) lines.Add("mode=" + m);
        if (kv.TryGetValue("balance_mastering", out var b)) lines.Add("balance_mastering=" + b);
        File.WriteAllText(path, string.Join("\n", lines) + "\n");
    }

    public static double LoadTarget(string? path = null)
    {
        var kv = ReadKv(path);
        if (kv.TryGetValue("target_lufs", out var s) && TryParseTarget(s, out var v)) return v;
        return DefaultTargetLufs;
    }

    public static void SaveTarget(double v, string? path = null)
    {
        var kv = ReadKv(path);
        kv["target_lufs"] = v.ToString("0.0", CultureInfo.InvariantCulture);
        WriteKv(kv, path);
    }

    /// <summary>処理モード。true = マスタリング、false = 音量調整 (既定)。</summary>
    public static bool LoadMastering(string? path = null) =>
        ReadKv(path).TryGetValue("mode", out var m) && m == "mastering";

    public static void SaveMastering(bool mastering, string? path = null)
    {
        var kv = ReadKv(path);
        kv["mode"] = mastering ? "mastering" : "level";
        WriteKv(kv, path);
    }

    /// <summary>
    /// マスタリング前に左右バランスを合わせるか。既定は ON (合わせる)。
    /// 明示的に "off" と書いてある時だけ OFF になる。
    /// </summary>
    public static bool LoadBalanceMastering(string? path = null) =>
        !(ReadKv(path).TryGetValue("balance_mastering", out var b) && b == "off");

    public static void SaveBalanceMastering(bool balance, string? path = null)
    {
        var kv = ReadKv(path);
        kv["balance_mastering"] = balance ? "on" : "off";
        WriteKv(kv, path);
    }
}

// ファイルごとのカット区間の記憶。「失敗だった、数字を少し変えたい」時に
// 入れ直さずに済むよう、決めた区間をファイルごとに覚える。
// 誤復元を避けるためファイルサイズと更新時刻 (UTC) が両方一致した時だけ
// 復元する (差し替え・別ファイルには出さない)。
// 置き場所は v0.1.16 から動画の隣のサイドカーファイル (動画名 + ".spans.txt")。
// 中身の形式は従来の中央ファイルと同じ [file] 形式のテキスト。
// サイドカーが無いファイルについては、従来の中央ファイル
// (%LOCALAPPDATA%\REMUJP_CUT\spans.txt) に記録があれば、そちらから読む
// (後方互換。保存はサイドカーへだけ行う)。
static class SpanStore
{
    public static string FilePath => Path.Combine(Settings.Dir, "spans.txt");
    const int MaxEntries = 50;

    /// <summary>その動画のサイドカーファイルの置き場所 (動画と同じフォルダ・同じ名前 + ".spans.txt")。</summary>
    public static string SidecarPath(string filePath) =>
        Path.GetFullPath(filePath) + ".spans.txt";

    public record Entry(string Path, long Size, long MtimeTicks, List<(double a, double b)> Spans);

    static string F(double x) => x.ToString("0.000000", CultureInfo.InvariantCulture);

    public static List<Entry> LoadAll(string? storePath = null)
    {
        var all = new List<Entry>();
        try
        {
            string? path = null; long size = 0, mtime = 0; List<(double, double)>? spans = null;
            void Flush()
            {
                if (path != null && spans != null)
                    all.Add(new Entry(path, size, mtime, spans));
                path = null; spans = null; size = 0; mtime = 0;
            }
            foreach (var raw in File.ReadAllLines(storePath ?? FilePath))
            {
                var line = raw.Trim();
                if (line == "[file]") { Flush(); continue; }
                if (line.StartsWith("#") || line.Length == 0) continue;
                var kv = line.Split('=', 2);
                if (kv.Length != 2) continue;
                string key = kv[0].Trim(), val = kv[1].Trim();
                if (key == "path") path = val;
                else if (key == "size") long.TryParse(val, out size);
                else if (key == "mtime") long.TryParse(val, out mtime);
                else if (key == "spans")
                {
                    spans = new List<(double, double)>();
                    foreach (var part in val.Split(';', StringSplitOptions.RemoveEmptyEntries))
                    {
                        var ab = part.Split('-');
                        if (ab.Length == 2 &&
                            double.TryParse(ab[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var a) &&
                            double.TryParse(ab[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var b))
                            spans.Add((a, b));
                    }
                }
            }
            Flush();
        }
        catch { }
        return all;
    }

    static void WriteAll(List<Entry> all, string? storePath)
    {
        var path = storePath ?? FilePath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var sb = new System.Text.StringBuilder("# REMUJP_CUT spans\n");
        foreach (var e in all)
        {
            sb.Append("[file]\n");
            sb.Append("path=").Append(e.Path).Append('\n');
            sb.Append("size=").Append(e.Size).Append('\n');
            sb.Append("mtime=").Append(e.MtimeTicks).Append('\n');
            sb.Append("spans=").Append(string.Join(";", e.Spans.Select(s => F(s.a) + "-" + F(s.b)))).Append('\n');
        }
        File.WriteAllText(path, sb.ToString());
    }

    static List<(double a, double b)>? Match(List<Entry> all, string full, FileInfo fi)
    {
        foreach (var e in all)
            if (string.Equals(e.Path, full, StringComparison.OrdinalIgnoreCase) &&
                e.Size == fi.Length && e.MtimeTicks == fi.LastWriteTimeUtc.Ticks)
                return e.Spans;
        return null;
    }

    /// <summary>
    /// そのファイルの前回の区間。サイズ・更新時刻が合わなければ null。
    /// サイドカーがあればそれを正とし、無い時だけ中央ファイル (storePath が
    /// あればその場所、無ければ従来の置き場所) を見る。
    /// </summary>
    public static List<(double a, double b)>? LoadFor(string filePath, string? storePath = null)
    {
        var fi = new FileInfo(filePath);
        if (!fi.Exists) return null;
        string full = Path.GetFullPath(filePath);
        string sidecar = SidecarPath(filePath);
        if (File.Exists(sidecar)) return Match(LoadAll(sidecar), full, fi);
        return Match(LoadAll(storePath), full, fi);
    }

    /// <summary>
    /// そのファイルの区間をサイドカーへ覚える (空ならサイドカーを消す)。
    /// storePath は読み側の後方互換用に残してある引数で、保存先には使わない。
    /// </summary>
    public static void SaveFor(string filePath, List<(double a, double b)> spans, string? storePath = null)
    {
        var fi = new FileInfo(filePath);
        if (!fi.Exists) return;
        string full = Path.GetFullPath(filePath);
        string sidecar = SidecarPath(filePath);
        if (spans.Count == 0)
        {
            try { if (File.Exists(sidecar)) File.Delete(sidecar); } catch { }
            return;
        }
        WriteAll(new List<Entry> { new(full, fi.Length, fi.LastWriteTimeUtc.Ticks, spans.ToList()) }, sidecar);
    }
}

static class Core
{
    const int SR = 48000;
    const double CeilDb = -1.0;   // トゥルーピークの上限 (dBTP)
    static string N(double x) => x.ToString("0.000000", CultureInfo.InvariantCulture);
    static string G(double x) => x.ToString("0.00000000", CultureInfo.InvariantCulture);

    // 入力として受け付ける拡張子。WebMは「出力も同じ形式」にできない (H.264を
    // WebMへ格納できない) ので含めない。開けないものは理由を出して止まる。
    public static readonly string[] InputExtensions =
        { ".mp4", ".mkv", ".ts", ".m2ts", ".mov", ".avi", ".flv", ".wmv", ".m4v", ".mpg", ".mpeg" };
    public static bool IsSupportedInput(string path) =>
        InputExtensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    // ---- 数字 ----
    public static string Fmt(double t)
    {
        if (t < 0) t = 0;
        long ms = (long)Math.Round(t * 1000);
        return $"{ms / 3600000}:{ms / 60000 % 60:00}:{ms / 1000 % 60:00}.{ms % 1000:000}";
    }

    // "1:02:03.500" "2:03.5" "123.5" を受ける
    public static bool TryParse(string s, out double t)
    {
        t = 0;
        var parts = s.Trim().Split(':');
        if (parts.Length is < 1 or > 3) return false;
        double v = 0;
        for (int i = 0; i < parts.Length; i++)
        {
            if (!double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var x) || x < 0) return false;
            if (i < parts.Length - 1 && x != Math.Floor(x)) return false;
            v = v * 60 + x;
        }
        t = v;
        return true;
    }

    // ---- プロセス ----
    static Process Start(string exe, IEnumerable<string> args)
    {
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        return Process.Start(psi)!;
    }

    static string RunOut(string exe, string[] args)
    {
        using var p = Start(exe, args);
        var err = p.StandardError.ReadToEndAsync();
        string o = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0) throw new Exception(err.Result.Trim());
        return o;
    }

    // loudnorm解析は結果JSONを標準エラー側へ出すので、そちらを返す
    static string RunErr(string exe, string[] args)
    {
        using var p = Start(exe, args);
        var outT = p.StandardOutput.ReadToEndAsync();
        string e = p.StandardError.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0) throw new Exception(e.Trim());
        _ = outT;
        return e;
    }

    static void Run(string exe, List<string> args, string what)
    {
        using var p = Start(exe, args);
        var outT = p.StandardOutput.ReadToEndAsync();
        string err = p.StandardError.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0)
            throw new Exception(L.F("failedWhat", what, (err.Length > 600 ? err[^600..] : err).Trim()));
    }

    // ---- 調べる ----
    public static Info Probe(Tools tools, string src)
    {
        // WebMは出力も同じ形式にそろえる都合で受け付けない (理由を先に出す)
        if (Path.GetExtension(src).Equals(".webm", StringComparison.OrdinalIgnoreCase))
            throw new Exception(L.T("webmSameFormat"));
        string json = RunOut(tools.Ffprobe, new[] { "-v", "error", "-show_entries",
            "stream=codec_type,codec_name,width,height,avg_frame_rate,color_space,color_transfer,color_primaries,color_range,channels",
            "-of", "json", src });
        using var doc = JsonDocument.Parse(json);
        var info = new Info();
        JsonElement? v = null;
        foreach (var s in doc.RootElement.GetProperty("streams").EnumerateArray())
        {
            string type = s.GetProperty("codec_type").GetString() ?? "";
            if (type == "video" && v == null) v = s;
            if (type == "audio")
            {
                info.HasAudio = true;
                if (s.TryGetProperty("channels", out var ch)) info.AudioChannels = ch.GetInt32();
            }
        }
        if (v == null) throw new Exception(L.T("noVideoStream"));
        var vs = v.Value;
        info.Codec = vs.GetProperty("codec_name").GetString() ?? "";
        if (info.Codec != "h264" && info.Codec != "mpeg2video")
            throw new Exception(L.F("onlySupportedCodecs", info.Codec));
        if (!info.HasAudio) throw new Exception(L.T("noAudioStream"));
        info.Width = vs.GetProperty("width").GetInt32();
        info.Height = vs.GetProperty("height").GetInt32();
        string fr = vs.GetProperty("avg_frame_rate").GetString() ?? "30/1";
        var fp = fr.Split('/');
        double num = double.Parse(fp[0], CultureInfo.InvariantCulture);
        double den = fp.Length > 1 ? double.Parse(fp[1], CultureInfo.InvariantCulture) : 1;
        info.Fps = den > 0 ? num / den : 0;   // 可変レート等で 0/0 の時は後で実測に置き換える
        string S(string k, string d) => vs.TryGetProperty(k, out var e) && e.GetString() is { Length: > 0 } x && x != "unknown" ? x : d;
        info.ColorSpace = S("color_space", "bt709"); info.ColorTrc = S("color_transfer", "bt709");
        info.ColorPrim = S("color_primaries", "bt709"); info.ColorRange = S("color_range", "tv");

        // AVI/ASFは pts が無く dts だけ返る。時刻の集合としては dts で足りる
        // (一定レートでは提示時刻と一致する)。pts があれば pts を使う。
        string csv = RunOut(tools.Ffprobe, new[] { "-v", "error", "-select_streams", "v:0",
            "-show_entries", "packet=pts_time,dts_time,flags", "-of", "csv=p=0", src });
        var pk = new List<(double pts, bool key)>();
        foreach (var line in csv.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var c = line.Trim().Split(',');
            if (c.Length < 3) continue;
            bool ok = double.TryParse(c[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var p)
                   || double.TryParse(c[1], NumberStyles.Float, CultureInfo.InvariantCulture, out p);
            if (ok) pk.Add((p, c[2].Contains('K')));
        }
        if (pk.Count == 0) throw new Exception(L.T("noFramesRead"));
        pk.Sort((a, b) => a.pts.CompareTo(b.pts));
        info.T0 = pk[0].pts;
        info.Times = pk.Select(p => p.pts).ToArray();
        for (int i = 0; i < pk.Count; i++)
            if (pk[i].key) info.Keys.Add(i);
        if (!(info.Fps > 0) || !double.IsFinite(info.Fps))
            info.Fps = info.Frames >= 2 && info.Times[^1] > info.T0
                ? (info.Frames - 1) / (info.Times[^1] - info.T0) : 30;
        if (info.Keys.Count == 0 || info.Keys[0] != 0) info.Keys.Insert(0, 0);
        return info;
    }

    // ---- 区間の検査。数字(秒) -> フレーム、時刻順、問題があれば理由 ----
    public static List<(int a, int b)> ToFrames(Info info, List<(double a, double b)> spans)
    {
        if (spans.Count == 0) throw new Exception(L.T("noSpans"));
        var r = new List<(int a, int b)>();
        foreach (var (a, b) in spans.OrderBy(s => s.a))
        {
            int x = info.NearestFrame(a), y = info.NearestFrame(b);
            if (a < 0 || b > info.Duration + 0.5 / info.Fps) throw new Exception(L.F("spanOutOfRange", Fmt(a), Fmt(b), Fmt(info.Duration)));
            if (y <= x) throw new Exception(L.F("spanEndBeforeStart", Fmt(a), Fmt(b)));
            if (r.Count > 0 && x < r[^1].b) throw new Exception(L.T("spansOverlap"));
            r.Add((x, y));
        }
        return r;
    }

    // ---- 音量の測定: LUFS integrated とトゥルーピーク (BS.1770 / EBU R128) ----
    // ffmpeg の loudnorm 解析で測る。ChL/ChR は左右別々に測った integrated で、
    // 左右のバランス取りに使う。測れない/片側がほぼ無音なら NaN (バランスなし)。
    // 測るのは残す区間だけ (v0.1.12〜): 区間ごとに同じファイルを入力シークで開き、
    // 絶対ptsの atrim で切り取って concat でつないだものを1回で測る。区間外は
    // デコードしないので、長い録画から短く切る時も測定は区間の長さで済む。
    // intervals が null の時だけ全体を測る (出力ファイルの確認用)。
    public record Loudness(double Integrated, double TruePeak, double ChL, double ChR);

    static (double i, double tp) Loudnorm(string ffmpeg, string src, string? preFilter,
        IReadOnlyList<(double start, double end)>? intervals = null)
    {
        string[] args;
        if (intervals == null || intervals.Count == 0)
        {
            string af = (preFilter != null ? preFilter + "," : "") + "loudnorm=print_format=json";
            args = new[] { "-v", "info", "-i", src, "-map", "0:a:0", "-af", af, "-f", "null", "-" };
        }
        else
        {
            // 区間ごとに -ss (1秒手前から) + -copyts で開き、絶対ptsの atrim で
            // 区間ちょうどに切る (音声を取り出す側と同じ時刻の扱い)。
            var a = new List<string> { "-v", "info" };
            var fc = new System.Text.StringBuilder();
            for (int j = 0; j < intervals.Count; j++)
            {
                var (start, end) = intervals[j];
                a.AddRange(new[] { "-ss", N(Math.Max(0, start - 1)), "-copyts", "-i", src });
                fc.Append($"[{j}:a:0]atrim=start={N(start)}:end={N(end)},asetpts=PTS-STARTPTS[s{j}];");
            }
            for (int j = 0; j < intervals.Count; j++) fc.Append($"[s{j}]");
            fc.Append($"concat=n={intervals.Count}:v=0:a=1");
            if (preFilter != null) fc.Append(',').Append(preFilter);
            fc.Append(",loudnorm=print_format=json[out]");
            a.AddRange(new[] { "-filter_complex", fc.ToString(), "-map", "[out]", "-f", "null", "-" });
            args = a.ToArray();
        }
        string err = RunErr(ffmpeg, args);
        int k = err.LastIndexOf("\"input_i\"", StringComparison.Ordinal);
        if (k < 0) throw new Exception(L.F("measureFailed", "loudnorm"));
        int s = err.LastIndexOf('{', k), e = err.IndexOf('}', k);
        if (s < 0 || e < 0) throw new Exception(L.F("measureFailed", "loudnorm"));
        using var doc = JsonDocument.Parse(err[s..(e + 1)]);
        double P(string key) => double.Parse(doc.RootElement.GetProperty(key).GetString()!, CultureInfo.InvariantCulture);
        double i = P("input_i"), tp = P("input_tp");
        if (!double.IsFinite(i)) throw new Exception(L.F("measureFailed", "loudnorm"));   // 無音など
        return (i, tp);
    }

    /// <summary>
    /// 左右バランスの補正量 (dB)。左右それぞれの LUFS を中点へ寄せる
    /// (±12dBまで)。片側でも測れていなければ補正しない (0, 0)。
    /// </summary>
    public static (double offL, double offR) BalanceOffsets(Loudness ln)
    {
        if (!double.IsFinite(ln.ChL) || !double.IsFinite(ln.ChR)) return (0, 0);
        double mid = (ln.ChL + ln.ChR) / 2;
        return (Math.Clamp(mid - ln.ChL, -12, 12), Math.Clamp(mid - ln.ChR, -12, 12));
    }

    /// <summary>バランス補正量 (dB) から pan フィルタ文字列を作る。</summary>
    public static string BalancePanFilter(double offL, double offR, int channels) =>
        channels >= 2
            ? $"pan=stereo|c0={G(Math.Pow(10, offL / 20))}*c0|c1={G(Math.Pow(10, offR / 20))}*c1"
            : $"pan=mono|c0={G(Math.Pow(10, (offL + offR) / 2 / 20))}*c0";

    // intervals は絶対ptsの (開始, 終了)。null なら全体 (出力の確認用)。
    public static Loudness MeasureLoudness(string ffmpeg, string src, int channels,
        IReadOnlyList<(double start, double end)>? intervals = null)
    {
        var (i, tp) = Loudnorm(ffmpeg, src, null, intervals);
        double cl = double.NaN, cr = double.NaN;
        if (channels >= 2)
        {
            try
            {
                var (l, _) = Loudnorm(ffmpeg, src, "pan=mono|c0=c0", intervals);
                var (r, _) = Loudnorm(ffmpeg, src, "pan=mono|c0=c1", intervals);
                if (l > -70 && r > -70) { cl = l; cr = r; }
            }
            catch { /* 片側が測れなければバランスは取らない */ }
        }
        return new Loudness(i, tp, cl, cr);
    }

    static string Unique(string path)
    {
        if (!File.Exists(path)) return path;
        string dir = Path.GetDirectoryName(path)!, stem = Path.GetFileNameWithoutExtension(path), ext = Path.GetExtension(path);
        for (int i = 1; ; i++)
        {
            var q = Path.Combine(dir, $"{stem} ({i}){ext}");
            if (!File.Exists(q)) return q;
        }
    }

    // GOPの中へシークする位置（ちょうどキーフレームだと1つ前のGOPが来る）
    static double SeekInto(Info info, int key)
    {
        int next = info.Keys.FirstOrDefault(k => k > key, info.Frames);
        double inside = Math.Min(1.0, Math.Max(0.05, (info.AbsFrame(next) - info.AbsFrame(key)) / 2));
        return info.AbsFrame(key) + inside;
    }

    public static string Cut(Tools tools, string src, Info info, List<(double a, double b)> spans,
        bool volume, double targetLufs, Action<string> say, Action<double> progress, string? outDir = null,
        MasteringEngine? mastering = null, bool balanceMastering = true)
    {
        var intervals = ToFrames(info, spans);
        var sw = Stopwatch.StartNew();
        string af = "anull";
        if (volume && mastering == null)
        {
            say(L.T("measuringVolume"));
            // 測るのは残す区間だけ (フレームに寄せた区間の絶対pts)
            var ln = MeasureLoudness(tools.Ffmpeg, src, info.AudioChannels,
                intervals.Select(iv => (info.AbsFrame(iv.a), info.AbsFrame(iv.b))).ToList());
            // 左右バランス: 左右それぞれの LUFS を中点へ寄せる (±12dBまで)
            var (offL, offR) = BalanceOffsets(ln);
            // バランスを取ると全体のラウドネスも動く (大きい側を下げる分が勝つ)。
            // 左右のエネルギー比から、その動きを先に差し引いて目標へ合わせる。
            double dI = 0;
            if (double.IsFinite(ln.ChL) && double.IsFinite(ln.ChR) && (offL != 0 || offR != 0))
            {
                double before = Math.Pow(10, ln.ChL / 10) + Math.Pow(10, ln.ChR / 10);
                double after = Math.Pow(10, (ln.ChL + offL) / 10) + Math.Pow(10, (ln.ChR + offR) / 10);
                dI = 10 * Math.Log10(after / before);
            }
            double common = targetLufs - ln.Integrated - dI;
            // トゥルーピークが -1dBTP を超えるぶんはゲインを抑え、リミッターも併用する
            bool limiter = false;
            double predTp = ln.TruePeak + common + Math.Max(offL, offR);
            if (predTp > CeilDb) { common -= predTp - CeilDb; limiter = true; }
            double gL = common + offL, gR = common + offR;
            say(L.F("gainLine", ln.Integrated, targetLufs, gL, gR));
            af = info.AudioChannels >= 2
                ? $"pan=stereo|c0={G(Math.Pow(10, gL / 20))}*c0|c1={G(Math.Pow(10, gR / 20))}*c1"
                : $"pan=mono|c0={G(Math.Pow(10, common / 20))}*c0";
            if (limiter)
                af += $",alimiter=limit={G(Math.Pow(10, CeilDb / 20))}:level=false:latency=true:attack=5:release=50";
        }
        progress(0.08);

        // 計画: 区間ごとに 再エンコード/コピー/再エンコード
        var plan = new List<List<(bool copy, int x, int y)>>();
        double reencSec = 0;
        foreach (var (a, b) in intervals)
        {
            int kAfter = info.Keys.Contains(a) ? a : info.Keys.FirstOrDefault(k => k > a, -1);
            int kLast = info.Keys.Contains(b) ? b : info.Keys.LastOrDefault(k => k < b, -1);
            var segs = new List<(bool, int, int)>();
            if (kAfter < 0 || kAfter >= b || kLast <= a) segs.Add((false, a, b));
            else
            {
                if (kAfter > a) segs.Add((false, a, kAfter));
                if (kLast > kAfter) segs.Add((true, kAfter, kLast));
                if (b > kLast) segs.Add((false, kLast, b));
            }
            foreach (var s in segs) if (!s.Item1) reencSec += info.AbsFrame(s.Item3) - info.AbsFrame(s.Item2);
            plan.Add(segs);
        }
        double total = intervals.Sum(i => info.AbsFrame(i.b) - info.AbsFrame(i.a));
        say(L.F("planLine", intervals.Count, Fmt(total), reencSec));

        string work = Path.Combine(Path.GetTempPath(), "REMUJP_CUT-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(work);
        try
        {
            var pieces = new List<(string name, double dur)>();
            int steps = plan.Sum(p => p.Count) + intervals.Count + 1, done = 0;
            void Step() => progress(0.08 + 0.82 * (++done) / steps);

            for (int ii = 0; ii < intervals.Count; ii++)
                for (int jj = 0; jj < plan[ii].Count; jj++)
                {
                    var (isCopy, x, y) = plan[ii][jj];
                    string name = $"v{ii}_{jj}.mkv";
                    pieces.Add((name, info.AbsFrame(y) - info.AbsFrame(x)));
                    string outp = Path.Combine(work, name);
                    if (isCopy)
                    {
                        var cargs = new List<string> { "-v", "error", "-y" };
                        // MPEG-PS と AVI/ASF は PTS の無いパケットがあり、そのままだと
                        // 片へ書けない。無い分だけ dts から生成させる (PTS を持つ形式では何もしない)。
                        string ext0 = Path.GetExtension(src).ToLowerInvariant();
                        if (ext0 is ".mpg" or ".mpeg" or ".avi" or ".wmv") { cargs.Add("-fflags"); cargs.Add("+genpts"); }
                        cargs.AddRange(new[] { "-ss", N(SeekInto(info, x)), "-i", src,
                            "-map", "0:v:0", "-frames:v", (y - x).ToString(), "-c:v", "copy", outp });
                        Run(tools.Ffmpeg, cargs, L.T("whatVideoCopy"));
                    }
                    else
                    {
                        // 再エンコード側のシークはキーフレームの実ptsちょうどへ。
                        // GOPの中へ入れると、疎なVFRではデコーダが途中で打ち切ることがある (v0.1.8で実測)。
                        // 頭の余分は -copyts + trim が捨てる。コピー側は SeekInto のまま
                        // (キーフレームちょうど/手前だと1つ前のGOPから始まってしまう)。
                        int prev = info.Keys.LastOrDefault(k => k <= x, 0);
                        var args = new List<string> { "-v", "error", "-y", "-ss", N(info.AbsFrame(prev)), "-copyts", "-i", src,
                            "-map", "0:v:0", "-vf", $"trim=start={N(info.AbsFrame(x))},setpts=PTS-STARTPTS",
                            "-frames:v", (y - x).ToString(), "-an", "-fps_mode", "passthrough" };
                        // 再エンコードも入力と同じコーデックで (コピー部分と揃える)
                        if (info.Codec == "mpeg2video")
                            args.AddRange(new[] { "-c:v", "mpeg2video", "-q:v", "2", "-bf", "2",
                                "-g", "100000", "-sc_threshold", "0" });
                        else
                            args.AddRange(new[] { "-c:v", "libx264", "-profile:v", "high", "-preset", "veryfast", "-crf", "16",
                                "-refs", "2", "-bf", "3", "-g", "100000", "-sc_threshold", "0",
                                "-x264-params", "weightp=0:weightb=0:b-pyramid=2" });
                        args.AddRange(new[] { "-color_primaries", info.ColorPrim, "-color_trc", info.ColorTrc,
                            "-colorspace", info.ColorSpace, "-color_range", info.ColorRange, outp });
                        Run(tools.Ffmpeg, args, L.T("whatReencode"));
                    }
                    Step();
                }

            var wavs = new List<string>();
            for (int ii = 0; ii < intervals.Count; ii++)
            {
                var (a, b) = intervals[ii];
                double start = info.AbsFrame(a), dur = info.AbsFrame(b) - start;
                double pre = Math.Min(1.0, start);   // リミッターの先読みぶん前から処理して捨てる
                string name = $"a{ii}.wav";
                wavs.Add(name);
                Run(tools.Ffmpeg, new() { "-v", "error", "-y", "-ss", N(Math.Max(0, start - pre - 1)), "-copyts", "-i", src,
                    "-map", "0:a:0", "-ac", "2", "-ar", SR.ToString(),
                    "-af", $"atrim=start={N(start - pre)},asetpts=PTS-STARTPTS,{af},atrim=start={N(pre)}:end={N(dur + pre)},asetpts=PTS-STARTPTS",
                    "-c:a", "pcm_s16le", Path.Combine(work, name) }, L.T("whatAudio"));
                Step();
            }
            File.WriteAllText(Path.Combine(work, "alist.txt"), string.Concat(wavs.Select(w => $"file '{w}'\n")));
            Run(tools.Ffmpeg, new() { "-v", "error", "-y", "-f", "concat", "-safe", "0",
                "-i", Path.Combine(work, "alist.txt"), "-c", "copy", Path.Combine(work, "audio.wav") }, L.T("whatAudioJoin"));
            File.WriteAllText(Path.Combine(work, "vlist.txt"),
                string.Concat(pieces.Select(p => $"file '{p.name}'\nduration {N(p.dur)}\n")));

            // マスタリングモード: つないだ音声を丸ごと音圧爆上げ君エンジン
            // (mastering5) に通し、その出力で最終ミックスする。区間の音量
            // そろえ (LUFS) はこのモードでは行わない (エンジンが全部やる)。
            // balanceMastering の時は、エンジンに左右バランスを整える工程が
            // 無いので、先に左右を測ってパン補正した中間 WAV を作り、それを
            // エンジンへ渡す。OFF の時はつないだ音声をそのまま渡す。
            string audioForMux = Path.Combine(work, "audio.wav");
            if (mastering != null && volume)
            {
                say(L.T("masteringBusy"));
                string engineInput = audioForMux;
                if (balanceMastering)
                {
                    try
                    {
                        var bl = MeasureLoudness(tools.Ffmpeg, audioForMux, info.AudioChannels);
                        var (boL, boR) = BalanceOffsets(bl);
                        if (boL != 0 || boR != 0)
                        {
                            string balanced = Path.Combine(work, "balanced.wav");
                            Run(tools.Ffmpeg, new() { "-v", "error", "-y", "-i", audioForMux,
                                "-ac", "2", "-ar", SR.ToString(),
                                "-af", BalancePanFilter(boL, boR, info.AudioChannels),
                                "-c:a", "pcm_s16le", balanced }, L.T("whatAudio"));
                            engineInput = balanced;
                        }
                    }
                    catch { /* バランスが取れなければそのままエンジンへ渡す */ }
                }
                string mOut = Path.Combine(work, "mastered.wav");
                Mastering.Run(mastering, tools.Ffmpeg, engineInput, mOut, say,
                    f => progress(0.90 + f * 0.09));
                try
                {
                    var ml = MeasureLoudness(tools.Ffmpeg, mOut, info.AudioChannels);
                    say(L.F("masteredLine", ml.Integrated, ml.TruePeak));
                }
                catch { /* 測れなくても出力は続ける */ }
                audioForMux = mOut;
            }

            // 出力は入力と同じコンテナ・同じ拡張子で出す。変換はしない。
            // 音声コーデックだけはコンテナに合わせて選ぶ (MPEG-PS は AAC を持てないので MP2)。
            string dir = outDir ?? Path.GetDirectoryName(Path.GetFullPath(src))!;
            string ext = Path.GetExtension(src);
            string outFile = Unique(Path.Combine(dir, Path.GetFileNameWithoutExtension(src) + "_cut" + ext));
            bool ps = ext.Equals(".mpg", StringComparison.OrdinalIgnoreCase) || ext.Equals(".mpeg", StringComparison.OrdinalIgnoreCase);
            string acodec = ps ? "mp2" : "aac", abitrate = ps ? "256k" : "320k";
            say(L.T("joining"));
            try
            {
                Run(tools.Ffmpeg, new() { "-v", "error", "-n", "-f", "concat", "-safe", "0",
                    "-i", Path.Combine(work, "vlist.txt"), "-i", audioForMux,
                    "-map", "0:v", "-map", "1:a", "-c:v", "copy", "-c:a", acodec, "-b:a", abitrate, outFile }, L.T("whatOutput"));
            }
            catch { if (File.Exists(outFile)) File.Delete(outFile); throw; }
            progress(1);
            say(L.F("doneLine", sw.Elapsed.TotalSeconds, Path.GetFileName(outFile)));
            return outFile;
        }
        finally { try { Directory.Delete(work, true); } catch { } }
    }
}
