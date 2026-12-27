using System.Text;

namespace REMUJP;

/// <summary>
/// 起動時に開くフォルダ。優先順位は、コマンドライン引数
/// （ショートカット側の明示指定）、前回閉じた時のフォルダ
/// （filer.txt の last_folder）、設定した開始フォルダ
/// （filer.txt の start）、今までどおりのユーザーフォルダ。
///
/// 指定先が消えている・読めない時は、落ちたり空の一覧で止まったり
/// せず、次の候補で開いて、開けなかった指定を呼び側へ返す
/// （下の行に理由として残す）。UNCは応答しない相手だと有無を
/// 聞くだけで長く待たされるので、短い上限を付けて別スレッドで
/// 確かめ、間に合わなければ今までどおりの場所で開く。ローカルは
/// その場で1件だけ列挙できるか見るだけなので、起動は遅くならない。
/// </summary>
public static class StartFolder
{
    public enum Source { Argument, Last, Configured, Fallback }

    public sealed record Choice(string Path, string? Rejected,
        Source? RejectedSource = null, Source Source = Source.Fallback);

    public static readonly TimeSpan UncLimit = TimeSpan.FromMilliseconds(1200);

    /// <summary>引用符と環境変数をほどき、相対パスは基準フォルダから。</summary>
    public static string? Normalize(string? value, string baseDir)
    {
        var s = (value ?? "").Trim().Trim('"').Trim();
        if (s.Length == 0) return null;
        s = Environment.ExpandEnvironmentVariables(s);
        try
        {
            return Path.IsPathRooted(s) || FilePropertiesRules.IsUnc(s)
                ? s
                : Path.GetFullPath(s, baseDir);
        }
        catch { return s; } // 形の悪いものは、開けるかの確認で落とす
    }

    /// <summary>実際に列挙を始められるか。空フォルダも開ける。</summary>
    public static bool CanOpen(string path)
    {
        try
        {
            using var e = Directory.EnumerateFileSystemEntries(path).GetEnumerator();
            e.MoveNext();
            return true;
        }
        catch { return false; }
    }

    public static Choice Choose(IEnumerable<string?> candidates, string fallback,
        Func<string, bool>? canOpen = null, TimeSpan? uncLimit = null) =>
        Choose(candidates.Select(x => (Path: x, Source: Source.Configured)),
            fallback, canOpen, uncLimit);

    /// <summary>
    /// 明示された引数が先。普段は前回閉じたフォルダで、その記録が
    /// 無い・開けない時だけ設定した開始フォルダ、最後に既定の場所。
    /// </summary>
    public static Choice ChooseStartup(string? argument, string? last,
        string? configured, string fallback,
        Func<string, bool>? canOpen = null, TimeSpan? uncLimit = null) =>
        Choose(new[]
        {
            (Path: argument, Source: Source.Argument),
            (Path: last, Source: Source.Last),
            (Path: configured, Source: Source.Configured),
        }, fallback, canOpen, uncLimit);

    private static Choice Choose(
        IEnumerable<(string? Path, Source Source)> candidates, string fallback,
        Func<string, bool>? canOpen, TimeSpan? uncLimit)
    {
        canOpen ??= CanOpen;
        string? rejected = null;
        Source? rejectedSource = null;
        // 前回と開始フォルダが同じ無応答UNCなら、短い見切りも1回だけ。
        var tried = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var candidate in candidates)
        {
            if (string.IsNullOrWhiteSpace(candidate.Path)) continue;
            var path = candidate.Path.Trim();
            if (!tried.Add(path)) continue;
            if (Opens(path, canOpen, uncLimit ?? UncLimit))
                return new Choice(path, rejected, rejectedSource, candidate.Source);
            if (rejected is null)
            {
                rejected = path;
                rejectedSource = candidate.Source;
            }
        }
        return new Choice(fallback, rejected, rejectedSource);
    }

    private static bool Opens(string path, Func<string, bool> canOpen, TimeSpan limit)
    {
        try
        {
            if (!FilePropertiesRules.IsUnc(path)) return canOpen(path);
            // 応答しないUNCで起動を止めない。遅れて帰る確認は捨てる。
            var probe = Task.Run(() =>
            {
                try { return canOpen(path); }
                catch { return false; }
            });
            return probe.Wait(limit) && probe.Result;
        }
        catch { return false; }
    }

    // ---------- filer.txt の start／last_folder 行 ----------
    // 設定窓や終了時の記録で変えても、本人が手で書いた他の行・
    // コメント・順序は残す。書き換えるのは指定した項目の行だけで、
    // 空にしたらその行を消す。

    public static string Rewrite(string? existing, string? start) =>
        RewriteKey(existing, "start", start);

    public static string RewriteLast(string? existing, string? last) =>
        RewriteKey(existing, "last_folder", last);

    private static string RewriteKey(string? existing, string key, string? start)
    {
        var value = (start ?? "").Trim();
        var lines = new List<string>();
        var placed = false;
        foreach (var raw in (existing ?? "").Replace("\r\n", "\n")
                     .Replace('\r', '\n').Split('\n'))
        {
            if (IsKeyLine(raw, key))
            {
                if (!placed && value.Length > 0) lines.Add(key + " = " + value);
                placed = true; // 重なった項目は最初の場所へ1つだけ
                continue;
            }
            lines.Add(raw);
        }
        while (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        if (!placed && value.Length > 0) lines.Add(key + " = " + value);
        return lines.Count == 0 ? "" : string.Join("\r\n", lines) + "\r\n";
    }

    private static bool IsKeyLine(string raw, string key)
    {
        var line = raw.Trim();
        if (line.Length == 0 || line[0] is '#' or ';') return false;
        var i = line.IndexOf('=');
        return i > 0 && line[..i].Trim()
            .Equals(key, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// filer.txt の指定した項目だけを置き換える。一時ファイルへ書いてから
    /// 置くので、途中で落ちても半端な設定を残しにくい。ファイルが
    /// 無くて空の指定なら、何も作らない。
    /// </summary>
    public static bool Save(string baseDir, string? start, out string? error) =>
        SaveKey(baseDir, "start", start, out error);

    /// <summary>窓を閉じた時のフォルダ。最後に閉じた窓の記録が残る。</summary>
    public static bool SaveLast(string baseDir, string? last, out string? error) =>
        SaveKey(baseDir, "last_folder", last, out error);

    private static bool SaveKey(string baseDir, string key, string? start,
        out string? error)
    {
        error = null;
        var path = ConfigFiles.PathFor(baseDir, "filer.txt");
        var tmp = Path.Combine(ConfigFiles.DirectoryFor(baseDir), $".filer.{Environment.ProcessId}.tmp");
        try
        {
            var existing = File.Exists(path) ? FilerConfig.ReadText(path) : null;
            if (existing is null && string.IsNullOrWhiteSpace(start)) return true;
            ConfigFiles.Ensure(baseDir);
            File.WriteAllText(tmp, RewriteKey(existing, key, start), new UTF8Encoding(false));
            File.Move(tmp, path, overwrite: true);
            return true;
        }
        catch (Exception ex)
        {
            error = FilerCore.ShortError(ex);
            try { File.Delete(tmp); } catch { }
            return false;
        }
    }
}
