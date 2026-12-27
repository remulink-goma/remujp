
namespace REMUJP;

/// <summary>
/// REMUJPが読み書きする設定と状態の置き場所。
///
/// exeの隣の REMUJP_config フォルダの中に、短い名前のまま全部まとめる
/// （jump.txt 等の設定5つ、履歴4つ、窓位置21、統合確認1つの計31）。
/// 窓位置は「窓は全部覚える」原則（2026-12-19）で1窓1ファイル。
/// 新しい窓を足す時は window-*.txt を1つ増やし、FileNames へも足す。
/// exeの隣に散らかさず、同じ場所に他のソフトの config フォルダが
/// あっても、そちらは使わない。中の名前に REMUJP_ は二重に付けない。
///
/// フォルダが無ければ起動時に作る。書けない場所では作れなくても
/// 起動は止めず、設定なしで動き、保存の失敗は今までどおり各所が
/// 理由を出すか黙って諦める。書き換え用の一時ファイルもこの
/// フォルダの中に置く（コピー・ZIP等の操作用一時ファイルだけは、
/// 同じドライブで確定できるよう行き先フォルダに .remujp-*.part）。
///
/// v0.1.33までは12ファイルともexeの隣に直接あったので、起動時に
/// 一度だけ旧置き場所から写す。ただし jump.txt のような普通の名前は
/// 他のソフトのものかもしれないので、名前だけでは奪わない。
/// 条件は Prepare の説明のとおり。旧ファイルは消さないし書き換えも
/// しないので、条件に合わず運ばれなかったものは手で入れればよい。
/// </summary>
public static class ConfigFiles
{
    public const string FolderName = "REMUJP_config";

    /// <summary>REMUJP_config の中の全ファイル。増やす時はここへも足す。</summary>
    public static readonly string[] FileNames =
    {
        "jump.txt", "launcher.txt", "assoc.txt", "filer.txt", "display.txt",
        "history.txt", "history-wildcard.txt", "history-search.txt",
        "history-destination.txt",
        "window.txt", "window-picker.txt", "window-search.txt",
        "window-progress.txt", "window-search-progress.txt",
        "window-problems.txt", "window-destination.txt", "window-text.txt",
        "window-timestamp.txt", "window-history.txt",
        "window-search-input.txt", "window-menu.txt", "window-delete.txt",
        "window-merge.txt", "window-clipboard.txt", "window-execute.txt",
        "window-overwrite.txt", "window-settings.txt", "window-sort.txt",
        "window-keys.txt", "window-viewer.txt",
        "merge-choice.txt",
    };

    private static readonly string[] HistoryNames =
    {
        "history.txt", "history-wildcard.txt", "history-search.txt",
        "history-destination.txt",
    };

    /// <summary>exeのあるフォルダから、設定フォルダへ。</summary>
    public static string DirectoryFor(string exeDir) =>
        Path.Combine(exeDir, FolderName);

    public static string PathFor(string exeDir, string name) =>
        Path.Combine(DirectoryFor(exeDir), name);

    /// <summary>画面のエラー等に出す名前。どこにあるかまで言う。</summary>
    public static string DisplayName(string name) => FolderName + "\\" + name;

    /// <summary>無ければ作る。書けない場所でも例外にしない。</summary>
    public static bool Ensure(string exeDir)
    {
        try { Directory.CreateDirectory(DirectoryFor(exeDir)); return true; }
        catch { return false; }
    }

    /// <summary>
    /// 起動時の下ごしらえ。REMUJP_config を作り、旧置き場所（exeの隣に
    /// 直接）に残ったREMUJP自身のファイルがあれば、まだ無いものだけを
    /// 写す。写した名前を返す（テストと確認用）。何が起きても起動は
    /// 止めない。旧ファイルは消さず、REMUJP_config 側が既にあれば
    /// 決して上書きしない。
    ///
    /// 「REMUJP自身のもの」の見分け方。名前だけでは決めない。
    /// - 冒頭のコメントに REMUJP の印があるもの（REMUJPが書いた
    ///   display / 窓位置 / 統合確認と、サンプルから書いた設定）は、
    ///   壊れた行が混じっていてもそのまま写す。
    /// - filer.txt の last_folder（窓を閉じた時にREMUJPが残す行）や、
    ///   display.txt の特徴的な項目が揃ったものも、印が無くても
    ///   REMUJPのものとして写す。
    /// - そういう確かなものが1つでも旧置き場所にあれば、そこは
    ///   REMUJPが使っていた場所なので、残りも中身がREMUJPの書式に
    ///   きれいに合うものだけ写す。jump / launcher / assoc は1件以上
    ///   読めて行のエラーが無いこと、窓位置は知っている項目だけで
    ///   読めること、履歴はNULの無い100行以内のテキストであること。
    /// - 確かなものが1つも無ければ、jump.txt 等が並んでいても何も
    ///   写さない（他のソフトのフォルダにexeを置いただけかもしれない）。
    ///
    /// 限界: 印が無く、壊れた行の混じった手書き設定や、確かな
    /// ファイルが1つも無い場所の手書き設定は自動では運ばない。
    /// 旧ファイルは残っているので、REMUJP_config へ手で入れればよい。
    /// </summary>
    public static IReadOnlyList<string> Prepare(string exeDir)
    {
        var copied = new List<string>();
        if (!Ensure(exeDir)) return copied;

        var old = new Dictionary<string, string>();
        foreach (var name in FileNames)
        {
            try
            {
                var path = Path.Combine(exeDir, name);
                // 設定と状態は小さいテキストだけ。巨大な同名ファイルは
                // REMUJPのものではないとして触らない。
                if (File.Exists(path) && new FileInfo(path).Length <= 8 * 1024 * 1024)
                    old[name] = FilerConfig.ReadText(path);
            }
            catch { /* 読めない1件で起動を止めない */ }
        }
        if (old.Count == 0) return copied;

        var anchor = old.Any(x => SelfIdentified(x.Key, x.Value));
        foreach (var (name, text) in old)
        {
            try
            {
                var destination = PathFor(exeDir, name);
                if (File.Exists(destination)) continue; // 新しい側が正
                if (!SelfIdentified(name, text) &&
                    !(anchor && LooksLikeOurs(name, text))) continue;
                File.Copy(Path.Combine(exeDir, name), destination, overwrite: false);
                copied.Add(name);
            }
            catch { /* 写せない1件は旧置き場所に残るだけ */ }
        }
        return copied;
    }

    private static string[] Lines(string text) =>
        text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

    private static bool IsComment(string line) =>
        line.Length > 0 && line[0] is '#' or ';';

    /// <summary>冒頭のコメントに REMUJP の印があるか。</summary>
    private static bool Marked(string text) =>
        Lines(text).Take(8).Select(x => x.Trim())
            .Any(x => IsComment(x) &&
                x.Contains("REMUJP", StringComparison.OrdinalIgnoreCase));

    /// <summary>空行とコメントを除いた中身の行。</summary>
    private static string[] Body(string text) =>
        Lines(text).Select(x => x.Trim())
            .Where(x => x.Length > 0 && !IsComment(x)).ToArray();

    /// <summary>全部「名前=値」なら、その名前の一覧。違えば null。</summary>
    private static string[]? Keys(string text)
    {
        var keys = new List<string>();
        foreach (var line in Body(text))
        {
            var i = line.IndexOf('=');
            if (i <= 0) return null;
            keys.Add(line[..i].Trim().ToLowerInvariant());
        }
        return keys.ToArray();
    }

    /// <summary>単独でREMUJPのものと言えるか。履歴は単独では言えない。</summary>
    private static bool SelfIdentified(string name, string text)
    {
        if (HistoryNames.Contains(name)) return false;
        if (Marked(text)) return true;
        return name switch
        {
            // last_folder は窓を閉じた時にREMUJPが残す行。
            "filer.txt" => Keys(text) is { } keys && keys.Contains("last_folder"),
            "display.txt" => DisplayOk(text, strong: true),
            _ => false,
        };
    }

    private static bool DisplayOk(string text, bool strong)
    {
        var notes = new List<string>();
        DisplaySettings.Parse(text, notes);
        if (notes.Count > 0 || Keys(text) is not { Length: > 0 } keys) return false;
        if (!strong) return true;
        // 印なしで単独に認めるのは、特徴的な項目が揃った時だけ。
        var distinctive = keys.Count(k =>
            k is "frame_order" or "attribute_order" or "name_by" or
                "separate_extension" or "auto_adjust" or "name_max" or
                "extension_max" or "size_format" or "date_format" or
                "time_format" || k.StartsWith("category.") ||
            k.StartsWith("column_"));
        return distinctive >= 3;
    }

    /// <summary>確かなファイルのある場所で、中身が書式に合うか。</summary>
    private static bool LooksLikeOurs(string name, string text)
    {
        // 窓位置は1窓1ファイルで増えていくので、名前の規則でまとめて見る。
        if (name == "window.txt" ||
            (name.StartsWith("window-", StringComparison.Ordinal) &&
             name.EndsWith(".txt", StringComparison.Ordinal)))
        {
            return WindowPlacement.Parse(text) is not null &&
                Keys(text) is { } windowKeys && windowKeys.All(k =>
                    k is "x" or "y" or "width" or "height" or "maximized");
        }
        if (HistoryNames.Contains(name))
        {
            // 履歴は1行1件・最大100件のただのテキストで、印が無い。
            // 確かなファイルのある場所なら前の版がここへ書いていた
            // ものなので、形が履歴らしくないものだけを除く。
            var lines = Lines(text).Where(x => !string.IsNullOrWhiteSpace(x)).ToArray();
            return lines.Length is > 0 and <= InputHistory.Limit &&
                lines.All(x => x.Length <= 4096 &&
                    x.All(c => !char.IsControl(c) || c == '\t'));
        }
        switch (name)
        {
            case "jump.txt":
            case "launcher.txt":
            {
                var notes = new List<string>();
                var items = FilerConfig.ParsePlainMenu(text,
                    launcher: name == "launcher.txt", notes: notes, fileName: name);
                return notes.Count == 0 && items.Count > 0;
            }
            case "assoc.txt":
            {
                var notes = new List<string>();
                var items = FilerConfig.ParseAssocs(text, notes);
                return notes.Count == 0 && items.Count > 0;
            }
            case "filer.txt":
                return Keys(text) is { Length: > 0 } keys && keys.Any(k =>
                    k is "editor" or "shell" or "start" or "last_folder" or
                        "language" or "lang" or "show_hidden");
            case "display.txt":
                return DisplayOk(text, strong: false);
            case "merge-choice.txt":
                return Keys(text) is { Length: > 0 } mergeKeys &&
                    mergeKeys.All(k => k == "merge");
            default:
                return false;
        }
    }
}
