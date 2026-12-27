using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

// REMUJP TIME の画面に依存しない部分。
// ファイル名からの動画ID抽出、yt-dlp 呼び出しの抽象、公開日時の取得結果の解釈、
// ファイルの日付(作成・更新・アクセス)の書き換え、1ファイル分の処理の流れ、
// タイトル・説明文テキスト (.txt) の作成。

/// <summary>ファイル名から YouTube 動画ID (11文字) を取り出す。</summary>
static class VideoIdExtractor
{
    static readonly Regex IdPattern = new(@"^[A-Za-z0-9_-]{11}$", RegexOptions.Compiled);
    static readonly Regex BracketPattern = new(@"\[([^\]]*)\]", RegexOptions.Compiled);
    static readonly Regex SegmentSplit = new(@"[\s\.\(\)\[\]]+", RegexOptions.Compiled);
    static readonly Regex PieceSplit = new(@"[-_]+", RegexOptions.Compiled);

    public static bool IsId(string s) => IdPattern.IsMatch(s);

    /// <summary>
    /// yt-dlp の既定ファイル名「タイトル [ID].拡張子」の角括弧内を最優先し、
    /// 無ければ拡張子の直前など末尾側の妥当な位置にある ID 候補を使う。
    /// 取れなければ null。
    /// </summary>
    public static string? Extract(string fileName)
    {
        string name = Path.GetFileNameWithoutExtension(fileName);

        // 1) 角括弧内を後ろから (「タイトル [2024] [dQw4w9WgXcQ]」のような場合も末尾側優先)
        var brackets = BracketPattern.Matches(name);
        for (int i = brackets.Count - 1; i >= 0; i--)
        {
            string inner = brackets[i].Groups[1].Value;
            if (IsId(inner)) return inner;
        }

        // 2) 末尾側の区切りセグメント全体、またはその末尾ピース
        //    (「Title - dQw4w9WgXcQ」「Title-dQw4w9WgXcQ」「dQw4w9WgXcQ」等)
        var segments = SegmentSplit.Split(name);
        for (int i = segments.Length - 1; i >= 0; i--)
        {
            string seg = segments[i];
            if (seg.Length == 0) continue;
            if (IsId(seg)) return seg;
            var pieces = PieceSplit.Split(seg);
            string last = pieces[^1];
            if (last.Length > 0 && IsId(last)) return last;
            // このセグメントで見つからなければ、それより前は見ない
            // (タイトル中の英単語などを誤って拾わないため、末尾セグメントだけを見る)
            break;
        }
        return null;
    }
}

/// <summary>動画IDから公開日時 (epoch秒, UTC) を取得する手段の抽象。テストでは差し替える。</summary>
interface ITimestampFetcher
{
    /// <summary>取得できれば true。できなければ false で reason に理由を入れる。</summary>
    bool TryFetch(string videoId, out long epochSeconds, out string reason);
}

/// <summary>同梱の yt-dlp.exe を呼んで公開日時を取得する実物。</summary>
sealed class YtDlpTimestampFetcher : ITimestampFetcher
{
    readonly string exePath;

    public YtDlpTimestampFetcher(string exePath) => this.exePath = exePath;

    public bool TryFetch(string videoId, out long epochSeconds, out string reason)
    {
        epochSeconds = 0;
        reason = "";
        if (!File.Exists(exePath))
        {
            reason = $"yt-dlp.exe が見つかりません ({exePath})";
            return false;
        }
        var psi = new ProcessStartInfo
        {
            FileName = exePath,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add("--no-download");
        psi.ArgumentList.Add("--print");
        psi.ArgumentList.Add("timestamp");
        psi.ArgumentList.Add("--no-warnings");
        psi.ArgumentList.Add("--no-playlist");
        psi.ArgumentList.Add("--");
        psi.ArgumentList.Add($"https://www.youtube.com/watch?v={videoId}");
        string stdout, stderr;
        int exitCode;
        try
        {
            using var proc = Process.Start(psi)!;
            var errTask = proc.StandardError.ReadToEndAsync();
            stdout = proc.StandardOutput.ReadToEnd();
            stderr = errTask.GetAwaiter().GetResult();
            proc.WaitForExit();
            exitCode = proc.ExitCode;
        }
        catch (Exception ex)
        {
            reason = $"yt-dlp を起動できませんでした: {ex.Message}";
            return false;
        }
        if (exitCode != 0)
        {
            reason = "yt-dlp が公開日時を取得できませんでした" + LastErrorLine(stderr);
            return false;
        }
        if (!TimestampParsing.TryParse(stdout, out epochSeconds))
        {
            reason = "yt-dlp の出力から公開日時を読み取れませんでした";
            return false;
        }
        return true;
    }

    static string LastErrorLine(string stderr)
    {
        foreach (var line in stderr.Split('\n').Select(s => s.Trim()).Reverse())
            if (line.Length > 0) return $": {line}";
        return "";
    }
}

static class TimestampParsing
{
    /// <summary>yt-dlp --print timestamp の出力 (epoch秒の行) を解釈する。</summary>
    public static bool TryParse(string stdout, out long epochSeconds)
    {
        epochSeconds = 0;
        foreach (var line in stdout.Split('\n'))
        {
            string t = line.Trim();
            if (t.Length == 0) continue;
            return long.TryParse(t, out epochSeconds) && epochSeconds > 0;
        }
        return false;
    }

    public static DateTime EpochToUtc(long epochSeconds) =>
        DateTimeOffset.FromUnixTimeSeconds(epochSeconds).UtcDateTime;
}

/// <summary>ファイルの作成・更新・アクセス日時をすべて同じ UTC 日時にそろえる。</summary>
static class FileDateSetter
{
    public static void Apply(string path, DateTime utc)
    {
        File.SetCreationTimeUtc(path, utc);
        File.SetLastWriteTimeUtc(path, utc);
        File.SetLastAccessTimeUtc(path, utc);
    }
}

enum ProcessOutcome { Done, Skipped }

readonly record struct ProcessResult(ProcessOutcome Outcome, string? VideoId, DateTime? UploadUtc, string Reason);

/// <summary>1ファイル分の処理: ID抽出 → 公開日時取得 → 日付書き換え。失敗はスキップとして返す。</summary>
static class FileProcessor
{
    public static ProcessResult ProcessOne(string path, ITimestampFetcher fetcher)
    {
        string? id = VideoIdExtractor.Extract(path);
        if (id is null)
            return new(ProcessOutcome.Skipped, null, null, "ファイル名から動画IDが取れませんでした");
        if (!fetcher.TryFetch(id, out long epoch, out string reason))
            return new(ProcessOutcome.Skipped, id, null, reason);
        var utc = TimestampParsing.EpochToUtc(epoch);
        try
        {
            FileDateSetter.Apply(path, utc);
        }
        catch (Exception ex)
        {
            return new(ProcessOutcome.Skipped, id, utc, $"日付を書き換えられませんでした: {ex.Message}");
        }
        return new(ProcessOutcome.Done, id, utc, "");
    }
}

/// <summary>対象にする動画ファイルの拡張子 (フォルダ指定時に直下から拾う)。</summary>
static class TargetFiles
{
    static readonly HashSet<string> Exts = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".mkv", ".webm", ".mov", ".avi", ".flv", ".wmv",
        ".m4v", ".mpg", ".mpeg", ".ts", ".m2ts", ".mp3", ".m4a",
    };

    public static bool IsTarget(string path) => Exts.Contains(Path.GetExtension(path));

    /// <summary>yt-dlp の情報ファイル (〜.info.json) かどうか。テキスト作成の対象になる。</summary>
    public static bool IsInfoJson(string path) =>
        Path.GetFileName(path).EndsWith(".info.json", StringComparison.OrdinalIgnoreCase);

    /// <summary>処理対象 (動画ファイル、または .info.json) かどうか。</summary>
    public static bool IsProcessTarget(string path) => IsTarget(path) || IsInfoJson(path);

    /// <summary>フォルダ直下 (サブフォルダは含めない) の対象ファイルを名前順で返す。</summary>
    public static List<string> FromFolder(string folder)
    {
        var list = Directory.GetFiles(folder).Where(IsProcessTarget).ToList();
        list.Sort(StringComparer.OrdinalIgnoreCase);
        return list;
    }

    /// <summary>
    /// パス列 (ファイル/フォルダ混在) を対象ファイル一覧にする。
    /// フォルダは直下のみ展開し、存在しないパスと対象外の拡張子は除く。
    /// 引数でファイルが複数渡された場合 (ファイラーの関連付け $F など) もここで受ける。
    /// </summary>
    public static List<string> Expand(IEnumerable<string> paths)
    {
        var list = new List<string>();
        foreach (var p in paths)
        {
            if (Directory.Exists(p)) list.AddRange(FromFolder(p));
            else if (File.Exists(p) && IsProcessTarget(p)) list.Add(p);
        }
        return list;
    }
}

enum StartupKind
{
    /// <summary>引数 (ファイル/フォルダ) で対象が決まっている。窓で確認を出して実行待ちにする。</summary>
    Args,
    /// <summary>引数なし: カレントフォルダ直下に対象がある。窓で確認を出して実行待ちにする。</summary>
    CurrentFolder,
    /// <summary>引数なし: カレントフォルダ直下に対象が無い。確認も処理も出さず窓で待機。</summary>
    CurrentFolderEmpty,
}

readonly record struct StartupPlan(StartupKind Kind, List<string> Files, string Folder);

/// <summary>
/// 起動時の対象決定 (画面に依存しない部分)。
/// 引数があればそれを対象とし、引数が無ければカレントフォルダ直下を対象とする
/// (コマンドライン的な使い方: cd したフォルダで引数なしで実行する想定)。
/// カレントフォルダは呼び出し側が渡す (テストで差し替えられるように)。
/// </summary>
static class StartupResolver
{
    public static StartupPlan Resolve(string[] args, string currentDirectory)
    {
        if (args.Length > 0)
            return new(StartupKind.Args, TargetFiles.Expand(args), "");
        if (!Directory.Exists(currentDirectory))
            return new(StartupKind.CurrentFolderEmpty, new List<string>(), currentDirectory);
        var files = TargetFiles.FromFolder(currentDirectory);
        return files.Count == 0
            ? new(StartupKind.CurrentFolderEmpty, files, currentDirectory)
            : new(StartupKind.CurrentFolder, files, currentDirectory);
    }
}

/// <summary>実行対象の振り分け: 実際に処理するものと、テキスト作成オフで外された .info.json。</summary>
readonly record struct RunTargets(List<string> Run, List<string> SkippedInfoJson);

/// <summary>
/// 確認・実行に使う対象を決める (画面に依存しない部分)。
/// テキスト作成がオンのときは、渡されたもの全部が実行対象。
/// オフのときは、テキスト作りにしか使わない .info.json を実行対象から外して
/// SkippedInfoJson に分ける (呼び出し側で静かにログに出す)。
/// </summary>
static class TargetSelection
{
    public static RunTargets Select(IReadOnlyList<string> files, bool makeText)
    {
        if (makeText) return new(new List<string>(files), new List<string>());
        var run = new List<string>();
        var skipped = new List<string>();
        foreach (var f in files)
            (TargetFiles.IsInfoJson(f) ? skipped : run).Add(f);
        return new(run, skipped);
    }
}

/// <summary>
/// 実行対象の処理順 (画面に依存しない部分)。
/// TIME はファイルの日付を公開日 (=今より古い日付) に書き換えるので、
/// 処理済みのファイルは古い日付になり、未処理のものは新しい日付
/// (ダウンロードした日時) のまま残る。そこで「現在の最終更新日時の新しい順」に
/// 処理すると、未処理のものが先に片付き、同じフォルダをもう一度実行したときも
/// 済んだものを後回しにできる。日時は UTC の最終更新日時 (LastWriteTimeUtc) で比べる。
/// 同じ日時のものはファイル名順 (大文字小文字を区別しない) にし、
/// それでも並ばなければフルパス順にして、順番が必ず一通りに決まるようにする。
/// 日時が取れないファイルは一番古いものとして最後に回す。
/// </summary>
static class RunOrdering
{
    public static List<string> NewestFirst(IReadOnlyList<string> files, Func<string, DateTime>? lastWriteUtc = null)
    {
        lastWriteUtc ??= static p => File.GetLastWriteTimeUtc(p);
        return files
            .Select(p => (Path: p, Time: SafeTime(lastWriteUtc, p)))
            .OrderByDescending(x => x.Time)
            .ThenBy(x => Path.GetFileName(x.Path), StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.Path, StringComparer.OrdinalIgnoreCase)
            .Select(x => x.Path)
            .ToList();
    }

    static DateTime SafeTime(Func<string, DateTime> f, string p)
    {
        try { return f(p); }
        catch { return DateTime.MinValue; }
    }
}

/// <summary>
/// TIME の設定: テキスト (.txt) を作るかどうかだけを覚える。
/// ファイラー REMUJP と同じ流儀で、exe の隣の REMUJP_TIME_config/settings.txt に
/// 「key = value」のテキストで書く。既定は作る (オン)。
/// 読めない・書けない・値が壊れている場合は黙って既定値で動く
/// (設定のために処理を止めない)。保存は読み直してからキーを書き換える。
/// </summary>
static class TimeSettings
{
    public static string ConfigPath(string baseDir) =>
        Path.Combine(baseDir, "REMUJP_TIME_config", "settings.txt");

    static Dictionary<string, string> ReadAll(string baseDir)
    {
        var kv = new Dictionary<string, string>();
        try
        {
            foreach (var raw in File.ReadAllLines(ConfigPath(baseDir)))
            {
                var line = raw.Trim();
                if (line.StartsWith("#")) continue;
                int eq = line.IndexOf('=');
                if (eq < 0) continue;
                kv[line[..eq].Trim()] = line[(eq + 1)..].Trim();
            }
        }
        catch { /* 無ければ空 */ }
        return kv;
    }

    static void WriteAll(string baseDir, Dictionary<string, string> kv)
    {
        try
        {
            var path = ConfigPath(baseDir);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var lines = new List<string> { "# REMUJP_TIME settings" };
            if (kv.TryGetValue("make_text", out var m)) lines.Add("make_text = " + m);
            File.WriteAllText(path, string.Join("\n", lines) + "\n");
        }
        catch { /* 書けなくても処理は続ける */ }
    }

    /// <summary>テキストを作るかどうか。既定は true (作る)。</summary>
    public static bool LoadMakeText(string baseDir)
    {
        var kv = ReadAll(baseDir);
        if (kv.TryGetValue("make_text", out var s))
        {
            if (s == "on") return true;
            if (s == "off") return false;
        }
        return true;
    }

    public static void SaveMakeText(string baseDir, bool makeText)
    {
        var kv = ReadAll(baseDir);
        kv["make_text"] = makeText ? "on" : "off";
        WriteAll(baseDir, kv);
    }
}

/// <summary>
/// 動画のタイトル・説明文・投稿日 (.info.json / yt-dlp の JSON 出力から取る)。
/// PublishDate は "yyyy-MM-dd" の形にした投稿日。情報に無ければ null。
/// UploadUtc は投稿日時そのもの (UTC)。timestamp があればその正確な時刻、
/// 無ければ upload_date の日の 00:00 (UTC)。どちらも無ければ null。
/// .txt のファイル日時を動画に合わせるために使う。
/// </summary>
readonly record struct VideoInfo(string Title, string Description, string? PublishDate, DateTime? UploadUtc = null);

/// <summary>yt-dlp の情報 JSON (title / description / 投稿日) の解釈。</summary>
static class InfoJsonParsing
{
    public static bool TryParse(string json, out VideoInfo info, out string reason)
    {
        info = default;
        reason = "";
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json);
        }
        catch (Exception ex)
        {
            reason = $"情報JSONを読み取れませんでした: {ex.Message}";
            return false;
        }
        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("title", out var titleEl) ||
                titleEl.ValueKind != JsonValueKind.String ||
                string.IsNullOrEmpty(titleEl.GetString()))
            {
                reason = "情報JSONにタイトルが含まれていませんでした";
                return false;
            }
            string description = "";
            if (root.TryGetProperty("description", out var descEl) &&
                descEl.ValueKind == JsonValueKind.String)
                description = descEl.GetString() ?? "";
            var (publishDate, uploadUtc) = UploadDateOf(root);
            info = new VideoInfo(titleEl.GetString()!, description, publishDate, uploadUtc);
            return true;
        }
    }

    /// <summary>
    /// 投稿日 ("yyyy-MM-dd") と投稿日時 (UTC) を返す。まず timestamp (epoch秒) を、
    /// ファイル日時書き換えと同じ変換 (EpochToUtc) で日時にする。timestamp が無ければ
    /// upload_date (YYYYMMDD) を使い、日時はその日の 00:00 (UTC) とする。
    /// どちらも無ければ両方 null (呼び出し側で .txt に日付行を入れず、日時も合わせない)。
    /// </summary>
    static (string? PublishDate, DateTime? UploadUtc) UploadDateOf(JsonElement root)
    {
        if (root.TryGetProperty("timestamp", out var tsEl) &&
            tsEl.ValueKind == JsonValueKind.Number &&
            tsEl.TryGetInt64(out long epoch) && epoch > 0)
        {
            var utc = TimestampParsing.EpochToUtc(epoch);
            return (utc.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), utc);
        }
        if (root.TryGetProperty("upload_date", out var udEl) &&
            udEl.ValueKind == JsonValueKind.String &&
            DateTime.TryParseExact(udEl.GetString(), "yyyyMMdd",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
        {
            var utc = DateTime.SpecifyKind(d, DateTimeKind.Utc);
            return (utc.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), utc);
        }
        return (null, null);
    }
}

/// <summary>動画IDからタイトル・説明文を取得する手段の抽象。テストでは差し替える。</summary>
interface IVideoInfoFetcher
{
    /// <summary>取得できれば true。できなければ false で reason に理由を入れる。</summary>
    bool TryFetchInfo(string videoId, out VideoInfo info, out string reason);
}

/// <summary>同梱の yt-dlp.exe を呼んでタイトル・説明文を取得する実物 (JSONダンプ、メディアは落とさない)。</summary>
sealed class YtDlpInfoFetcher : IVideoInfoFetcher
{
    readonly string exePath;

    public YtDlpInfoFetcher(string exePath) => this.exePath = exePath;

    public bool TryFetchInfo(string videoId, out VideoInfo info, out string reason)
    {
        info = default;
        reason = "";
        if (!File.Exists(exePath))
        {
            reason = $"yt-dlp.exe が見つかりません ({exePath})";
            return false;
        }
        var psi = new ProcessStartInfo
        {
            FileName = exePath,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add("--dump-single-json");
        psi.ArgumentList.Add("--no-warnings");
        psi.ArgumentList.Add("--no-playlist");
        psi.ArgumentList.Add("--");
        psi.ArgumentList.Add($"https://www.youtube.com/watch?v={videoId}");
        string stdout, stderr;
        int exitCode;
        try
        {
            using var proc = Process.Start(psi)!;
            var errTask = proc.StandardError.ReadToEndAsync();
            stdout = proc.StandardOutput.ReadToEnd();
            stderr = errTask.GetAwaiter().GetResult();
            proc.WaitForExit();
            exitCode = proc.ExitCode;
        }
        catch (Exception ex)
        {
            reason = $"yt-dlp を起動できませんでした: {ex.Message}";
            return false;
        }
        if (exitCode != 0)
        {
            reason = "yt-dlp が動画情報を取得できませんでした" + LastErrorLine(stderr);
            return false;
        }
        return InfoJsonParsing.TryParse(stdout, out info, out reason);
    }

    static string LastErrorLine(string stderr)
    {
        foreach (var line in stderr.Split('\n').Select(s => s.Trim()).Reverse())
            if (line.Length > 0) return $": {line}";
        return "";
    }
}

enum TextWriteOutcome { Written, AlreadySame, Conflict, Failed }

readonly record struct TextWriteResult(TextWriteOutcome Outcome, string TxtPath, string Reason);

/// <summary>
/// タイトル・説明文のテキスト (.txt) を動画と同じ名前で作る部分。
/// 中身は「タイトル / 投稿日：YYYY-MM-DD (取れた場合) / 空行 / 説明文 (そのまま)」。
/// ファイル末尾は改行で終わる形にそろえる (説明文の内部は一切いじらない)。
/// 投稿日が情報から取れなければ、日付行なしで作り、結果の Reason にその旨を入れる。
/// 同じ名前の .txt が既にあり内容が違う場合は上書きせず Conflict として返す
/// (そのファイルの日時も触らない)。
/// 作った .txt のファイル日時 (作成・更新・アクセス) は、動画に適用した投稿日時に
/// そろえる。呼び出し側から適用済みの日時が渡されればそれを最優先し、無ければ
/// 情報に含まれる投稿日時を使う。投稿日時が分からなければ日時は触らない。
/// 既に同じ内容の .txt がある場合 (AlreadySame) も、日時だけはそろえ直す
/// (もう一度実行すれば日時が直るように)。
/// 情報の出どころは、隣の .info.json があればそれ、無ければ yt-dlp 取得の順。
/// </summary>
static class InfoTextWriter
{
    static readonly Encoding Utf8NoBom = new UTF8Encoding(false);

    /// <summary>
    /// .txt の中身を組み立てる。説明文が空ならタイトル (+投稿日) だけ。
    /// 投稿日が無ければ従来どおり「タイトル / 空行 / 説明文」。
    /// </summary>
    public static string BuildContent(VideoInfo info)
    {
        var sb = new StringBuilder();
        sb.Append(info.Title).Append('\n');
        if (info.PublishDate is not null)
            sb.Append("投稿日：").Append(info.PublishDate).Append('\n');
        if (info.Description.Length == 0) return sb.ToString();
        sb.Append('\n').Append(info.Description);
        string body = sb.ToString();
        return body.EndsWith('\n') ? body : body + "\n";
    }

    /// <summary>
    /// 「名前.拡張子」または「名前.info.json」から、組になるファイルの土台パス
    /// (拡張子を除いたフルパス) を返す。.info.json は二重拡張子として外す。
    /// </summary>
    public static string BasePath(string path)
    {
        string full = Path.GetFullPath(path);
        if (TargetFiles.IsInfoJson(full))
            return full[..^".info.json".Length];
        return Path.Combine(Path.GetDirectoryName(full)!, Path.GetFileNameWithoutExtension(full));
    }

    /// <summary>
    /// 動画ファイル用: 隣の .info.json → 無ければ yt-dlp 取得、の順で情報を得て .txt を作る。
    /// appliedUtc (動画へ実際に適用した投稿日時) が渡されれば、.txt の日時はそれにそろえる。
    /// </summary>
    public static TextWriteResult WriteForVideo(string videoPath, IVideoInfoFetcher fetcher, DateTime? appliedUtc = null)
    {
        string basePath = BasePath(videoPath);
        string txtPath = basePath + ".txt";
        string siblingJson = basePath + ".info.json";
        if (File.Exists(siblingJson))
        {
            if (!TryReadInfoFile(siblingJson, out var info, out string reason))
                return new(TextWriteOutcome.Failed, txtPath, reason);
            return Write(txtPath, info, appliedUtc);
        }
        string? id = VideoIdExtractor.Extract(videoPath);
        if (id is null)
            return new(TextWriteOutcome.Failed, txtPath, "ファイル名から動画IDが取れませんでした");
        if (!fetcher.TryFetchInfo(id, out var fetched, out string fetchReason))
            return new(TextWriteOutcome.Failed, txtPath, fetchReason);
        return Write(txtPath, fetched, appliedUtc);
    }

    /// <summary>.info.json 自体が対象として渡された場合: その中身から .txt を作る。</summary>
    public static TextWriteResult WriteForInfoJson(string infoJsonPath)
    {
        string txtPath = BasePath(infoJsonPath) + ".txt";
        if (!TryReadInfoFile(infoJsonPath, out var info, out string reason))
            return new(TextWriteOutcome.Failed, txtPath, reason);
        return Write(txtPath, info);
    }

    static bool TryReadInfoFile(string jsonPath, out VideoInfo info, out string reason)
    {
        info = default;
        string json;
        try
        {
            json = File.ReadAllText(jsonPath);
        }
        catch (Exception ex)
        {
            reason = $"情報ファイルを読み取れませんでした: {ex.Message}";
            return false;
        }
        return InfoJsonParsing.TryParse(json, out info, out reason);
    }

    static TextWriteResult Write(string txtPath, VideoInfo info, DateTime? appliedUtc = null)
    {
        string content = BuildContent(info);
        // .txt に合わせる日時: 動画へ適用済みの日時があればそれ、無ければ情報の投稿日時
        DateTime? dateUtc = appliedUtc ?? info.UploadUtc;
        try
        {
            if (File.Exists(txtPath))
            {
                string existing = File.ReadAllText(txtPath, Utf8NoBom);
                if (existing == content)
                {
                    // 中身はそのままで、日時だけそろえ直す
                    if (!TryApplyDate(txtPath, dateUtc, out string sameReason))
                        return new(TextWriteOutcome.Failed, txtPath, sameReason);
                    return new(TextWriteOutcome.AlreadySame, txtPath, "");
                }
                return new(TextWriteOutcome.Conflict, txtPath,
                    "同じ名前のテキストが既にあり、内容が違うため上書きしませんでした");
            }
            File.WriteAllText(txtPath, content, Utf8NoBom);
            if (!TryApplyDate(txtPath, dateUtc, out string reason))
                return new(TextWriteOutcome.Failed, txtPath, reason);
            return new(TextWriteOutcome.Written, txtPath,
                info.PublishDate is null ? "投稿日の情報が無かったため、日付なしで作りました" : "");
        }
        catch (Exception ex)
        {
            return new(TextWriteOutcome.Failed, txtPath, $"テキストを書けませんでした: {ex.Message}");
        }
    }

    /// <summary>
    /// .txt の作成・更新・アクセス日時を動画と同じ投稿日時にそろえる。
    /// 合わせる日時が無ければ何もしない (成功扱い)。失敗したら false で理由を返す。
    /// </summary>
    static bool TryApplyDate(string txtPath, DateTime? dateUtc, out string reason)
    {
        reason = "";
        if (dateUtc is null) return true;
        try
        {
            FileDateSetter.Apply(txtPath, dateUtc.Value);
            return true;
        }
        catch (Exception ex)
        {
            reason = $"テキストは作りましたが、日付を合わせられませんでした: {ex.Message}";
            return false;
        }
    }
}
