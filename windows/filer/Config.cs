using System.Text;

namespace REMUJP;

/// <summary>
/// ジャンプ／ランチャーの1項目。Children があれば束（グループ）。
/// Value はジャンプならフォルダ、ランチャーなら実行コマンド。
/// </summary>
public sealed record MenuDef(
    string Key,
    string Label,
    string? Value = null,
    string? Args = null,
    string? WorkDir = null,
    IReadOnlyList<MenuDef>? Children = null)
{
    public bool IsGroup => Children is { Count: > 0 };
}

/// <summary>
/// メニューに出す文字。設定ファイルでは表示名と、実際に飛ぶパス／
/// 実行するコマンドが分かれているので、画面にはキーと表示名だけを出す。
/// Value・Args・WorkDirは選択後の動作だけに使い、表示へ混ぜない。
/// 履歴は表示名そのものが値でも一度だけ、ドライブは C:\ を一度だけ出す。
/// </summary>
public static class MenuText
{
    public static string Display(MenuDef item)
    {
        var drive = item.Key.Length == 1 && item.Label.Length >= 2 &&
            char.ToUpperInvariant(item.Label[0]) == char.ToUpperInvariant(item.Key[0]) &&
            item.Label[1] == ':';
        var head = drive || string.IsNullOrEmpty(item.Key)
            ? item.Label : item.Key + "  " + item.Label;
        return head + (item.IsGroup ? "  >" : "");
    }
}

/// <summary>
/// Windows標準の入れ子メニューへ渡す1項目。画面の部品から切り離してあるので、
/// 親子関係、表示文字、選べるものと選べないものを合成テストで確かめられる。
/// Sourceが空なのは、空の束の中に出す「（空）」だけ。
/// </summary>
public sealed record NestedMenuNode(
    MenuDef? Source,
    string Text,
    bool IsGroup,
    IReadOnlyList<NestedMenuNode> Children,
    bool Enabled = true);

/// <summary>
/// ジャンプ／ランチャー設定を入れ子のまま組み立てる。
///
/// 束を開くたびに一覧窓を置き換えると、今どの束の中にいるかが画面から
/// 消えてしまう。ここでは親を残したまま子を開ける木の形を保ち、実際の
/// 表示とキー操作はWindows標準メニューに任せる。見た目を既存ファイラーへ
/// 完全に寄せることより、親子関係が分かり、キーボードで辿れて落ちない
/// ことを先にする。
///
/// 表示は「キー: 表示名」だけ。実パス・コマンド・引数・作業フォルダは
/// 混ぜない。一文字キーはWindowsのニーモニック（下線）になるよう
/// &amp; を前に置く。同じキーが複数あっても項目は減らさず、標準メニューの
/// 候補巡回に任せる。表示名の中の &amp; は文字として出るよう二重にする。
/// </summary>
public static class NestedMenu
{
    // 設定ファイル由来でここまで深くなることはまずないが、壊れた・
    // 極端な設定で再帰が終わらなくなる経路は作らない。
    public const int MaxDepth = 32;

    public static IReadOnlyList<NestedMenuNode> Build(IReadOnlyList<MenuDef> items) =>
        Build(items, 0);

    private static IReadOnlyList<NestedMenuNode> Build(
        IReadOnlyList<MenuDef> items, int depth) =>
        items.Select(item => Build(item, depth)).ToArray();

    private static NestedMenuNode Build(MenuDef item, int depth)
    {
        // Childrenが空配列でも、設定では束として書かれたもの。
        // 値のない葉として選ばせず、束のまま「（空）」を見せる。
        if (item.Children is { } children)
        {
            if (depth >= MaxDepth)
                return new(item, Text(item), true, Array.Empty<NestedMenuNode>(), false);
            var built = children.Count == 0
                ? new[] { new NestedMenuNode(null, L.T("emptyMenu"), false,
                    Array.Empty<NestedMenuNode>(), false) }
                : Build(children, depth + 1);
            return new(item, Text(item), true, built);
        }

        // 飛ぶ先／実行するものの無い葉は、見せても選ばせない。
        return new(item, Text(item), false, Array.Empty<NestedMenuNode>(),
            !string.IsNullOrWhiteSpace(item.Value));
    }

    public static string Text(MenuDef item)
    {
        static string Escape(string s) => s.Replace("&", "&&");

        var label = Escape(string.IsNullOrWhiteSpace(item.Label) ? L.T("unnamed") : item.Label);
        var key = item.Key.Trim();
        if (key.Length == 0 || key.Any(char.IsControl)) return label;
        if (key.Length == 1 && key[0] != '&')
            return "&" + key + ": " + label; // &の次が下線付きの一文字キー
        // &自身や複数文字は、別のキーを勝手に割り当てず文字として出す。
        return Escape(key) + ": " + label;
    }

    /// <summary>結果になるのは、値のある葉だけ。束と空表示は結果にしない。</summary>
    public static MenuDef? Select(NestedMenuNode node) =>
        !node.IsGroup && node.Enabled ? node.Source : null;
}

public sealed record AssocDef(string Extensions, string Action, string Command, string? Args = null);

/// <summary>ファイルを開く先。判定だけを分けて、どこでもテストできるようにする。</summary>
public enum OpenRoute
{
    /// <summary>拡張子の個別指定。</summary>
    SpecificAssoc,
    /// <summary>Windowsの関連付け（既定アプリ）。</summary>
    Windows,
    /// <summary>* の指定（内蔵表示など）。</summary>
    FallbackAssoc,
    BuiltInView,
    Editor,
}

public sealed record OpenDecision(OpenRoute Route, AssocDef? Assoc = null);

public sealed partial class FilerConfig
{
    public string Editor { get; set; } = "notepad.exe";
    public string Shell { get; set; } = "cmd";
    public string? StartPath { get; set; }
    public string? LastPath { get; set; }
    public string? ZeroConfigDir { get; set; }
    public bool ShowHidden { get; set; } = true;
    public string? Language { get; set; }
    public DisplaySettings Display { get; set; } = new();
    public IReadOnlyList<MenuDef> Jump { get; set; } = Array.Empty<MenuDef>();
    public IReadOnlyList<MenuDef> Launcher { get; set; } = Array.Empty<MenuDef>();
    public IReadOnlyList<AssocDef> Assocs { get; set; } = Array.Empty<AssocDef>();
    public List<string> Notes { get; } = new();

    /// <summary>関連付けの $z が指す場所。無ければ null。</summary>
    public string? ZeroDir =>
        string.IsNullOrWhiteSpace(ZeroConfigDir)
            ? null
            : Directory.GetParent(ZeroConfigDir!.TrimEnd('\\', '/'))?.FullName;

    // filer.txt の zero_config。無くてよい。実在した場所は ZeroConfigDir に入る。
    private string? _zeroConfigHint;
    private bool _editorExplicit;

    /// <summary>
    /// 設定を読む。exeの隣の REMUJP_config の中のREMUJP自身の txt が
    /// 正式で、ファイルごとに最優先。
    /// jump.txt があれば壊れた行があってもそのファイルを使い、読める行を
    /// 残して行番号を知らせる（古いJSONへ黙って戻らない）。
    ///
    /// 既存JSON読み取りは移行期間の予備で、txtが無い時だけ。公開用では
    /// LegacyZeroConfig.cs と、ここの予備への呼び出しを外せるよう分けてある。
    /// 既存設定は読むだけで、絶対に書き換えない。壊れた設定でも起動は止めない。
    /// </summary>
    public static FilerConfig Load(string baseDir)
    {
        var cfg = new FilerConfig();
        try { cfg.ReadMain(ConfigFiles.PathFor(baseDir, "filer.txt")); }
        catch (Exception ex) { cfg.Notes.Add(ConfigFiles.DisplayName("filer.txt") + ": " + ex.Message); }

        // 並べ方と表示はREMUJP自身のdisplay.txtだけ。既存ファイラーから
        // 借りるのはジャンプ等の本人のデータで、設定の作りは借りない。
        var displayPath = ConfigFiles.PathFor(baseDir, "display.txt");
        if (File.Exists(displayPath))
        {
            try { cfg.Display = DisplaySettings.Parse(ReadText(displayPath), cfg.Notes); }
            catch (Exception ex) { cfg.Notes.Add(ConfigFiles.DisplayName("display.txt") + ": " + ex.Message); }
        }
        else
        {
            cfg.Display.ShowHidden = cfg.ShowHidden;
            cfg.Display.ShowSystem = cfg.ShowHidden;
        }

        cfg.ZeroConfigDir = FindZeroConfigDir(baseDir, cfg._zeroConfigHint);

        cfg.Jump = cfg.LoadMenu(baseDir, "jump.txt", "Jump.json", launcher: false);
        cfg.Launcher = cfg.LoadMenu(baseDir, "launcher.txt", "Launcher.json", launcher: true);
        cfg.Assocs = cfg.LoadAssocs(baseDir);

        // filer.txt に editor があればそれが最優先。無ければ移行用の予備。
        // 表示関係は、項目名と意味を確認できていないものを推測で読まない。
        // 既定値（隠し表示・MSゴシック12・黒背景・マーク「＞」）は観察した
        // 普段の画面に合わせてあり、実機で確認できてから借りる範囲を広げる。
        if (!cfg._editorExplicit && cfg.ZeroFile("Zero.json") is { } zeroJson)
        {
            try
            {
                var editor = ReadZeroEditor(ReadText(zeroJson));
                if (!string.IsNullOrWhiteSpace(editor)) cfg.Editor = editor!;
            }
            catch (Exception ex) { cfg.Notes.Add("Zero.json: " + ex.Message); }
        }
        return cfg;
    }

    private IReadOnlyList<MenuDef> LoadMenu(string baseDir, string textName, string jsonName, bool launcher)
    {
        var text = ConfigFiles.PathFor(baseDir, textName);
        if (File.Exists(text))
        {
            try { return ParsePlainMenu(ReadText(text), launcher, Notes, ConfigFiles.DisplayName(textName)); }
            catch (Exception ex) { Notes.Add(ConfigFiles.DisplayName(textName) + ": " + ex.Message); return Array.Empty<MenuDef>(); }
        }
        if (ZeroFile(jsonName) is { } json)
        {
            try { return ParseZeroMenu(ReadText(json), launcher); }
            catch (Exception ex) { Notes.Add(jsonName + ": " + ex.Message); }
        }
        return Array.Empty<MenuDef>();
    }

    private IReadOnlyList<AssocDef> LoadAssocs(string baseDir)
    {
        var text = ConfigFiles.PathFor(baseDir, "assoc.txt");
        if (File.Exists(text))
        {
            try { return ParseAssocs(ReadText(text), Notes, ConfigFiles.DisplayName("assoc.txt")); }
            catch (Exception ex) { Notes.Add(ConfigFiles.DisplayName("assoc.txt") + ": " + ex.Message); return Array.Empty<AssocDef>(); }
        }
        if (ZeroFile("Ext.json") is { } ext)
        {
            try { return ParseZeroExt(ReadText(ext)); }
            catch (Exception ex) { Notes.Add("Ext.json: " + ex.Message); }
        }
        return Array.Empty<AssocDef>();
    }

    /// <summary>設定エラーをその言語で出すため、filer.txt の language だけ先に見る。</summary>
    public static string? PeekLanguage(string baseDir)
    {
        try
        {
            var cfg = new FilerConfig();
            cfg.ReadMain(ConfigFiles.PathFor(baseDir, "filer.txt"), report: false);
            return cfg.Language;
        }
        catch { return null; }
    }

    private void ReadMain(string path, bool report = true)
    {
        if (!File.Exists(path)) return;
        var lines = ReadText(path).Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        for (var n = 0; n < lines.Length; n++)
        {
            var line = lines[n].Trim();
            if (line.Length == 0 || IsComment(line)) continue;
            var i = line.IndexOf('=');
            if (i <= 0)
            {
                if (report) LineError(Notes, ConfigFiles.DisplayName("filer.txt"), n + 1, "configReasonSetting");
                continue;
            }
            var key = line[..i].Trim().ToLowerInvariant();
            var value = line[(i + 1)..].Trim();
            var known = true;
            switch (key)
            {
                case "editor":
                    if (value.Length > 0) { Editor = value; _editorExplicit = true; }
                    break;
                case "shell": if (value.Length > 0) Shell = value; break;
                case "start": StartPath = value.Length > 0 ? value : null; break;
                case "last_folder": LastPath = value.Length > 0 ? value : null; break;
                case "zero_config": _zeroConfigHint = value; break;
                case "language":
                case "lang": if (value.Length > 0) Language = value; break;
                case "show_hidden":
                    if (value.ToLowerInvariant() is "1" or "true" or "yes" or "on")
                        ShowHidden = true;
                    else if (value.ToLowerInvariant() is "0" or "false" or "no" or "off")
                        ShowHidden = false;
                    else known = false;
                    break;
                default: known = false; break;
            }
            if (!known && report)
                LineError(Notes, ConfigFiles.DisplayName("filer.txt"), n + 1, "configReasonSetting");
        }
    }

    /// <summary>設定はUTF-8。壊れたバイトがあっても起動は止めない。</summary>
    public static string ReadText(string path) =>
        new UTF8Encoding(false).GetString(File.ReadAllBytes(path)).TrimStart('﻿');

    private static bool IsComment(string line) =>
        line.Length > 0 && line[0] is '#' or ';' &&
        (line.Length == 1 || char.IsWhiteSpace(line[1]));

    private static void LineError(ICollection<string>? notes, string file, int line,
        string reasonKey) =>
        notes?.Add(L.F("configLineError", file, line, L.T(reasonKey)));

    /// <summary>
    /// | で分ける。ただし \| は文字としての |。
    /// 円マークが特別なのは | の直前だけで、n個あれば n-1個と | になる。
    /// だから C:\TMP も \\server\c もそのまま読め、引数の中の | や \|
    /// も、書く時に円マークを1個足すだけで無損失に残せる。
    /// </summary>
    public static string[] SplitConfigFields(string line)
    {
        var fields = new List<string>();
        var current = new StringBuilder();
        for (var i = 0; i < line.Length;)
        {
            if (line[i] == '\\')
            {
                var start = i;
                while (i < line.Length && line[i] == '\\') i++;
                var count = i - start;
                if (i < line.Length && line[i] == '|')
                {
                    current.Append('\\', count - 1).Append('|');
                    i++;
                }
                else current.Append('\\', count);
                continue;
            }
            if (line[i] == '|')
            {
                fields.Add(current.ToString().Trim());
                current.Clear();
                i++;
                continue;
            }
            current.Append(line[i++]);
        }
        fields.Add(current.ToString().Trim());
        return fields.ToArray();
    }

    private sealed class PlainNode
    {
        public required int Line;
        public required int Indent;
        public required string[] Fields;
        public List<PlainNode> Children { get; } = new();
    }

    /// <summary>
    /// REMUJP自身の jump.txt / launcher.txt。
    ///
    /// ジャンプ:
    ///   キー | パス                  （表示名もパス）
    ///   キー | 表示名 | パス
    ///   キー | 束の名前              （子行を字下げ。空の束は末尾にもう1つ |）
    /// ランチャー:
    ///   キー | コマンド
    ///   キー | 表示名 | コマンド
    ///   キー | 表示名 | コマンド | 引数 | 作業フォルダ
    ///
    /// 引数や作業フォルダがある時は表示名も必ず書くので、3項目目が
    /// コマンドか引数かで迷わない。作業フォルダだけで引数が無ければ
    /// 引数の場所を空にする。キーなしは行頭の |、同じキーは何件でもよい。
    /// 字下げの深さに上限は置かず、壊れた1行は行番号つきで知らせて、
    /// 読める行はそのまま残す。空行と「# 」「; 」の行は無視する。
    /// </summary>
    public static IReadOnlyList<MenuDef> ParsePlainMenu(string text,
        bool launcher = false, ICollection<string>? notes = null,
        string fileName = "jump.txt")
    {
        var roots = new List<PlainNode>();
        var stack = new List<PlainNode>();
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        for (var n = 0; n < lines.Length; n++)
        {
            var raw = lines[n];
            if (string.IsNullOrWhiteSpace(raw)) continue;
            var indent = 0;
            var i = 0;
            while (i < raw.Length && raw[i] is ' ' or '\t')
                indent += raw[i++] == '\t' ? 4 : 1;
            var line = raw[i..].TrimEnd();
            if (IsComment(line)) continue;
            var node = new PlainNode
            {
                Line = n + 1, Indent = indent, Fields = SplitConfigFields(line),
            };
            while (stack.Count > 0 && stack[^1].Indent >= indent)
                stack.RemoveAt(stack.Count - 1);
            if (stack.Count == 0)
            {
                if (indent > 0)
                    LineError(notes, fileName, node.Line, "configReasonIndent");
                roots.Add(node);
            }
            else stack[^1].Children.Add(node);
            stack.Add(node);
        }

        MenuDef? Build(PlainNode node)
        {
            var p = node.Fields;
            var max = launcher ? 5 : 3;
            if (p.Length < 2 || p.Length > max)
            {
                LineError(notes, fileName, node.Line, "configReasonFields");
                return null;
            }
            var children = node.Children.Select(Build)
                .Where(x => x is not null).Cast<MenuDef>().ToArray();
            var emptyGroup = p.Length == 3 && p[2].Length == 0;
            if (node.Children.Count > 0 || emptyGroup)
            {
                if (p.Length > 3 || (p.Length == 3 && p[2].Length > 0))
                    LineError(notes, fileName, node.Line, "configReasonGroupValue");
                if (p[1].Length == 0)
                {
                    LineError(notes, fileName, node.Line, "configReasonEmpty");
                    return null;
                }
                return new MenuDef(p[0], p[1], Children: children);
            }
            if (p.Length == 2)
            {
                if (p[1].Length == 0)
                {
                    LineError(notes, fileName, node.Line, "configReasonEmpty");
                    return null;
                }
                return new MenuDef(p[0], p[1], p[1]);
            }
            if (p[2].Length == 0)
            {
                LineError(notes, fileName, node.Line, "configReasonEmpty");
                return null;
            }
            string? Get(int i) => i < p.Length && p[i].Length > 0 ? p[i] : null;
            return new MenuDef(p[0], p[1].Length > 0 ? p[1] : p[2], p[2],
                launcher ? Get(3) : null, launcher ? Get(4) : null);
        }

        return roots.Select(Build).Where(x => x is not null)
            .Cast<MenuDef>().ToArray();
    }

    /// <summary>assoc.txt: 拡張子 | 動作 | コマンド | 引数（引数は省略可）</summary>
    public static IReadOnlyList<AssocDef> ParseAssocs(string text,
        ICollection<string>? notes = null, string fileName = "assoc.txt")
    {
        var result = new List<AssocDef>();
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        for (var n = 0; n < lines.Length; n++)
        {
            var line = lines[n].Trim();
            if (line.Length == 0 || IsComment(line)) continue;
            var p = SplitConfigFields(line);
            if (p.Length is < 3 or > 4)
            {
                LineError(notes, fileName, n + 1, "configReasonFields");
                continue;
            }
            if (p[0].Length == 0 || p[2].Length == 0)
            {
                LineError(notes, fileName, n + 1, "configReasonEmpty");
                continue;
            }
            var action = new[] { "Enter", "V", "E", "ShiftEnter" }.FirstOrDefault(a =>
                string.Equals(a, p[1], StringComparison.OrdinalIgnoreCase));
            if (action is null)
            {
                LineError(notes, fileName, n + 1, "configReasonAction");
                continue;
            }
            result.Add(new AssocDef(p[0], action, p[2],
                p.Length > 3 && p[3].Length > 0 ? p[3] : null));
        }
        return result;
    }

    private static string[] ExtensionsOf(AssocDef a) =>
        a.Extensions.Split(',').Select(x => x.Trim().TrimStart('.')).ToArray();

    /// <summary>拡張子の個別指定だけ。* は含まない。</summary>
    public AssocDef? FindSpecificAssoc(string fileName, string action)
    {
        var ext = Path.GetExtension(fileName).TrimStart('.');
        if (ext.Length == 0) return null;
        return Assocs.FirstOrDefault(a =>
            string.Equals(a.Action, action, StringComparison.OrdinalIgnoreCase) &&
            ExtensionsOf(a).Any(x =>
                string.Equals(x, ext, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>* の指定だけ（内蔵表示やエディタへの落とし先）。</summary>
    public AssocDef? FindFallbackAssoc(string action) =>
        Assocs.FirstOrDefault(a =>
            string.Equals(a.Action, action, StringComparison.OrdinalIgnoreCase) &&
            ExtensionsOf(a).Contains("*"));

    /// <summary>拡張子と動作に合う関連付け。個別指定を * より先に見る。</summary>
    public AssocDef? FindAssoc(string fileName, string action) =>
        FindSpecificAssoc(fileName, action) ?? FindFallbackAssoc(action);

    /// <summary>
    /// ファイルをどこで開くか。ここが曖昧だとファイラーとして使えないので、
    /// 順序はこれ1か所で決める。
    ///
    /// Enter／ダブルクリック:
    ///   1. 拡張子の個別指定があればそれ
    ///   2. 無ければ Windowsの関連付け（既定アプリ）。
    ///      ファイラー側で指定していない動画等は、ここで開くのが本人の使い方。
    ///      * の内蔵表示を先に返してしまうと、Windowsへ一生届かない
    ///      （v0.1.2の実機で実際に起きた）。
    ///   3. Windowsにも関連付けが無ければ * の指定、それも無ければ内蔵表示
    ///
    /// Vは閲覧なので個別V指定 → * → 内蔵表示で、Windowsへは行かない。
    /// E／Shift+Enterはエディタの動作なので、個別指定 → * → 設定のエディタ。
    /// Eで @view のような内蔵指定に当たった時もエディタで開く。
    ///
    /// windowsHasAssociation は、実行側がWindowsへ実際に開かせてみて
    /// 「関連付けなし」と分かったら false で呼び直すためのもの。
    /// レジストリを推測で読むより、開かせた結果の方が確かだから。
    /// </summary>
    public OpenDecision DecideOpen(string fileName, string action, bool windowsHasAssociation)
    {
        var specific = FindSpecificAssoc(fileName, action);
        var fallback = FindFallbackAssoc(action);

        if (string.Equals(action, "Enter", StringComparison.OrdinalIgnoreCase))
        {
            if (specific is not null) return new(OpenRoute.SpecificAssoc, specific);
            if (windowsHasAssociation) return new(OpenRoute.Windows);
            return fallback is not null
                ? new(OpenRoute.FallbackAssoc, fallback)
                : new(OpenRoute.BuiltInView);
        }

        if (string.Equals(action, "V", StringComparison.OrdinalIgnoreCase))
        {
            if (specific is not null) return new(OpenRoute.SpecificAssoc, specific);
            return fallback is not null
                ? new(OpenRoute.FallbackAssoc, fallback)
                : new(OpenRoute.BuiltInView);
        }

        if (string.Equals(action, "E", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(action, "ShiftEnter", StringComparison.OrdinalIgnoreCase))
        {
            var assoc = specific ?? fallback;
            if (assoc is null || assoc.Command.StartsWith('@'))
                return new(OpenRoute.Editor);
            return new(specific is not null ? OpenRoute.SpecificAssoc : OpenRoute.FallbackAssoc,
                assoc);
        }

        if (specific is not null) return new(OpenRoute.SpecificAssoc, specific);
        return fallback is not null
            ? new(OpenRoute.FallbackAssoc, fallback)
            : new(OpenRoute.Windows);
    }
}
