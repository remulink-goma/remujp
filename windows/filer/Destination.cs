namespace REMUJP;

/// <summary>行き先入力でEnterした時、書いた場所か、選ぶ画面か。</summary>
public enum DestinationEnter
{
    Picker,
    Typed,
}

/// <summary>
/// 行き先を選ぶ小さい画面の文字キー。本人の訂正（2026-12-17）で、
/// 「普通の窓でできることはほぼできる」まで広げた。移動・表示・
/// 探す操作と、行き先での片付け（名前変更・確認付き削除・表示・
/// 編集・属性・名前のコピー）まで。進行中のコピー／移動と入れ子に
/// なるC／M、実行のR／X、ランチャーのZ、圧縮／解凍のP／Uだけは
/// 割り当てない（「ほぼ」で止める。落ちないことが先）。
/// </summary>
public enum PickerLetter
{
    None,
    Jump,
    DriveMenu,
    FolderInput,
    Sort,
    Wildcard,
    NewFolder,
    Attributes,
    ClipboardNames,
    Delete,
    Edit,
    Search,
    IncrementalSearch,
    Rename,
    CloseWindow,
    View,
}

/// <summary>行き先窓のEscが今すること。内側から順に抜ける。</summary>
public enum PickerEscape
{
    CancelOperation,
    ExitSearch,
    ClearFilter,
    CancelWindow,
}

/// <summary>行き先ダイアログの Alt 付きキー。素の文字は入力のもの。</summary>
public enum DestinationDialogKey
{
    None,
    OpenWindows,
    Jump,
    Browse,
    MergeConfirm,
}

/// <summary>行き先画面の中の移動。親へ戻る時だけ、選び直す子も持つ。</summary>
public sealed record PickerMove(string Path, string? SelectPath = null);

/// <summary>
/// コピー・移動先の決め方のうち、画面なしで確かめられる部分。
///
/// 入力欄は空から始まり、空のままEnterなら小さいファイラー画面、
/// 何か書いてあればその場所。選ぶ画面では、カーソルの項目ではなく
/// 今表示しているフォルダが行き先になる。ファイルのEnterは移動に
/// ならないので、Enterから実行へつながる道自体が無い。文字キーは
/// PickerLetter のとおり普通の窓にほぼそろえ、入れ子になる転送と
/// 実行・ランチャー・圧縮／解凍だけを割り当てない。
/// </summary>
public static class DestinationSelection
{
    public static DestinationEnter DecideEnter(string? text) =>
        string.IsNullOrWhiteSpace(text) ? DestinationEnter.Picker : DestinationEnter.Typed;

    /// <summary>
    /// Shift+Return／OKで選ぶ場所。カーソルがどのフォルダやファイルに
    /// あっても、答えは今表示しているフォルダだけ。
    /// </summary>
    public static string Selected(string displayedPath, FileEntry? cursor = null) =>
        displayedPath;

    /// <summary>
    /// 選ぶ画面のEnter／ダブルクリック。親の行とフォルダだけが移動になり、
    /// ファイルは何もしない（開く・実行する判断をここへ入れない）。
    /// </summary>
    public static PickerMove? Enter(FileEntry? item, string currentPath)
    {
        if (FilerCore.ParentMoveFromRow(item, currentPath) is { } parent)
            return new PickerMove(parent.ParentPath, parent.ChildPath);
        return item is { IsDirectory: true, IsParent: false }
            ? new PickerMove(item.FullPath)
            : null;
    }

    /// <summary>BkSp。親の一覧では今出てきたフォルダを選び直す。</summary>
    public static PickerMove? Parent(string currentPath) =>
        FilerCore.ParentMoveFrom(currentPath) is { } move
            ? new PickerMove(move.ParentPath, move.ChildPath)
            : null;

    /// <summary>
    /// 選ぶ画面の修飾なし文字キー。主窓の割り当てそのままで、
    /// C／M（入れ子の転送）、R／X／Z（実行・ランチャー）、
    /// P／U（圧縮／解凍）だけが無い。Qは主窓の「窓を閉じる」の
    /// まま、この窓をやめる。修飾付きは画面側が主窓と同じく扱う。
    /// </summary>
    public static PickerLetter Letter(
        char key, bool ctrl = false, bool shift = false, bool alt = false)
    {
        if (ctrl || shift || alt) return PickerLetter.None;
        return char.ToUpperInvariant(key) switch
        {
            'A' => PickerLetter.Attributes,
            'B' => PickerLetter.ClipboardNames,
            'D' => PickerLetter.Delete,
            'E' => PickerLetter.Edit,
            'F' => PickerLetter.Search,
            'H' => PickerLetter.FolderInput,
            'I' => PickerLetter.IncrementalSearch,
            'J' => PickerLetter.Jump,
            'K' => PickerLetter.NewFolder,
            'L' => PickerLetter.DriveMenu,
            'N' => PickerLetter.Rename,
            'Q' => PickerLetter.CloseWindow,
            'S' => PickerLetter.Sort,
            'V' => PickerLetter.View,
            'Y' => PickerLetter.Wildcard,
            _ => PickerLetter.None,
        };
    }

    /// <summary>
    /// Escは内側から。削除等の操作中は中止、インクリメンタル
    /// サーチ中はまずサーチを抜け、F／Yの絞り込み中は主窓と同じく
    /// 解除し、何も無い時だけ窓のキャンセルになる。絞り込みで
    /// 表示が空でも、Esc1回で戻れる。
    /// </summary>
    public static PickerEscape Escape(
        bool operationRunning, bool searchMode, bool hasFilter) =>
        operationRunning ? PickerEscape.CancelOperation
        : searchMode ? PickerEscape.ExitSearch
        : hasFilter ? PickerEscape.ClearFilter
        : PickerEscape.CancelWindow;

    /// <summary>
    /// 行き先ダイアログの近道。実画面の「動作中のZero(Z)」
    /// 「ジャンプ(J)」「参照(B)」に合わせ、Alt+Z／Alt+J／Alt+Bだけを使う。
    /// Alt+Mはフォルダー統合確認の入り切り。素のZ／J／B／Mはパスを
    /// 書いている文字なので決して奪わず、CtrlやShiftが付いたものも使わない。
    /// </summary>
    public static DestinationDialogKey DialogKey(
        char key, bool ctrl = false, bool shift = false, bool alt = false)
    {
        if (!alt || ctrl || shift) return DestinationDialogKey.None;
        return char.ToUpperInvariant(key) switch
        {
            'Z' => DestinationDialogKey.OpenWindows,
            'J' => DestinationDialogKey.Jump,
            'B' => DestinationDialogKey.Browse,
            'M' => DestinationDialogKey.MergeConfirm,
            _ => DestinationDialogKey.None,
        };
    }

    /// <summary>
    /// 今開いている窓のフォルダ一覧。窓の順序は保ち、空と、表記だけ違う
    /// 同じフォルダの重なりは落とす。行き先として意味があるのは場所だけ。
    /// </summary>
    public static IReadOnlyList<string> OpenWindowFolders(
        IEnumerable<string?>? paths)
    {
        var result = new List<string>();
        if (paths is null) return result;
        foreach (var path in paths)
        {
            if (string.IsNullOrWhiteSpace(path)) continue;
            var clean = path.Trim();
            if (!result.Any(x => FilerCore.SamePath(x, clean))) result.Add(clean);
        }
        return result;
    }

    /// <summary>
    /// 選ぶ画面を開いた直後のカーソル。実画面と同じく親の行があればそこ。
    /// ルートでは組み直しが決めた最初の実項目（無ければ -1）のまま。
    /// 親へ戻る移動では使わないので、出てきたフォルダの選択は残る。
    /// </summary>
    public static int InitialCursor(DisplayState display) =>
        display.Items.Count > 0 && display.Items[0].IsParent ? 0 : display.Cursor;
}

/// <summary>行き先ダイアログの答え。行き先と、統合確認の入り切り。</summary>
internal sealed record DestinationChoice(string Path, bool ConfirmMerge);

/// <summary>
/// モーダル窓の答えを、WinFormsの DialogResult とは別に1回だけ保持する。
///
/// v0.1.10実機で、フォルダー選択画面のShift+Return後に何もせず終わる
/// 報告があった。キー処理の中で入れ子モーダルを開き、その中でまた
/// DialogResult を設定して閉じる経路は、画面側の都合で結果が
/// 取りこぼされても不思議ではない形だった。答えは先にここへ確定し、
/// 窓を閉じるのはキー処理の外へ後回しにし、戻り値は DialogResult では
/// なくこの保持した答えで決める。最初の決定／キャンセルだけが勝つ。
/// </summary>
internal sealed class DestinationCompletion
{
    public DestinationChoice? Choice { get; private set; }
    public bool Finished { get; private set; }

    public bool TryChoose(string? path, bool confirmMerge = true)
    {
        if (Finished || string.IsNullOrWhiteSpace(path)) return false;
        Choice = new DestinationChoice(path, confirmMerge);
        Finished = true;
        return true;
    }

    public bool TryCancel()
    {
        if (Finished) return false;
        Finished = true;
        return true;
    }
}

/// <summary>
/// 操作結果の下の行。読み込み中表示や監視の読み直しとは別に持つので、
/// コピーの直後にフォルダが変わって読み直しても、結果は即消えない。
/// 次の明示的な移動か、次の結果でだけ替わる。
/// </summary>
internal sealed class OperationNotice
{
    public string Text { get; private set; } = "";
    public void Show(string text) => Text = text;
    public void Reloaded() { } // 監視・手動の読み直しでは消さない
    public void Clear() => Text = "";
}

/// <summary>Yの入力。主窓と行き先窓で同じ。空と *.* は解除。</summary>
public static class MaskInput
{
    public static string? Normalize(string pattern) =>
        string.IsNullOrWhiteSpace(pattern) || pattern.Trim() == "*.*"
            ? null : pattern.Trim();

    /// <summary>
    /// 「前後に『*』を自動で追加」（F検索と同じ規則）。付いていない
    /// 側へだけ足す。*.* はそのまま（Normalizeで解除になる）。
    /// </summary>
    public static string ApplyAutoAsterisk(string pattern)
    {
        var p = pattern.Trim();
        if (p.Length == 0) return p;
        if (!p.StartsWith('*')) p = "*" + p;
        if (!p.EndsWith('*')) p += "*";
        return p;
    }
}

/// <summary>
/// Kのフォルダ作成。主窓と行き先窓で同じ判定を使う。入力窓と
/// 文言は画面側の既存のもので、ここは作るかどうかだけを持つ。
/// キャンセル・空は無言、同名・Windowsで使えない名前・書けない
/// 場所は理由を返し、例外を外へ出さない。絶対パスを書いても
/// 表示中フォルダの外へは作らない（a\b の多段は今までどおり）。
/// </summary>
public static class FolderCreation
{
    public sealed record Result(string? Path, string? Error);

    public static Result Create(string displayedPath, string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return new(null, null);
        var clean = name.Trim();
        if (Path.IsPathRooted(clean) || clean.StartsWith('\\') ||
            clean.StartsWith('/') ||
            (clean.Length >= 2 && char.IsLetter(clean[0]) && clean[1] == ':'))
            return new(null, L.T("invalidNameChars"));
        string dest;
        try { dest = Path.GetFullPath(Path.Combine(displayedPath, clean)); }
        catch (Exception ex) { return new(null, FilerCore.ShortError(ex)); }
        try
        {
            if (File.Exists(dest) || Directory.Exists(dest))
                return new(null, L.T("nameExists"));
            if (DestinationTransfer.InvalidWindowsName(dest) is not null)
                return new(null, L.T("invalidNameChars"));
            Directory.CreateDirectory(dest);
            return Directory.Exists(dest)
                ? new(dest, null)
                : new(null, L.T("destinationMissing"));
        }
        catch (Exception ex) { return new(null, FilerCore.ShortError(ex)); }
    }
}

/// <summary>
/// Nの名前変更。主窓と行き先窓で同じ判定を使う。キャンセル・空・
/// 同じ名前は無言、使えない文字・同名・消えた元は理由を返し、
/// 例外を外へ出さない。既存のものは決して上書きしない。
/// </summary>
public static class ItemRename
{
    public sealed record Result(string? Path, string? Error);

    public static Result Rename(string displayedPath, FileEntry item, string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim() == item.Name)
            return new(null, null);
        var clean = name.Trim();
        if (clean.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            DestinationTransfer.IsInvalidNamePart(clean))
            return new(null, L.T("invalidNameChars"));
        try
        {
            var dest = Path.Combine(displayedPath, clean);
            // 大文字小文字だけの変更は、行き先にあるのが自分自身。
            // 存在するからと断ると、ケースだけ直す変更が永久にできない
            // （実機で「できるフォルダとできないフォルダがある」の一因。
            // 2026-12-19調査）。自分自身ならそのまま移す。
            var selfOnly = string.Equals(dest, item.FullPath,
                StringComparison.OrdinalIgnoreCase);
            if (!selfOnly && (File.Exists(dest) || Directory.Exists(dest)))
                return new(null, L.T("nameExists"));
            if (item.IsDirectory) Directory.Move(item.FullPath, dest);
            else File.Move(item.FullPath, dest);
            return new(dest, null);
        }
        catch (Exception ex) { return new(null, FilerCore.ShortError(ex)); }
    }
}

/// <summary>
/// 選ばれた行き先から実コピー／移動までの経路。画面側はダイアログと
/// 進捗表示だけを持ち、行き先確認・履歴へ入れてよいかの判定・安全な
/// 転送本体の呼び出しはここに置く。画面なしのテストでも、選択結果から
/// ファイルが実際に届く所まで同じ経路を通せる。
/// </summary>
internal static class DestinationTransfer
{
    public static string Normalize(string path) =>
        Environment.ExpandEnvironmentVariables(path.Trim());

    /// <summary>行き先の準備結果。使える絶対パスか、見せる理由のどちらか。</summary>
    public sealed record Preparation(string? Path, string? Error);

    /// <summary>
    /// 書かれた行き先を実際に使えるフォルダにする。
    ///
    /// 相対パスはプロセスの現在地ではなく、今表示しているフォルダ基準。
    /// 無いフォルダは相対でも絶対でも作る（a\b のような多段も一度に）。
    /// 既存Zeroで「mmmmm」と書いてReturnすれば今のフォルダの下に
    /// そのフォルダができてそこへ移るのに、REMUJPは無い行き先を
    /// 無言で終わらせていた（2026-12-16実機）。作れない時は、理由を
    /// 返して入力欄へ戻れる形にする。同名ファイル（途中の段も含む）、
    /// Windowsで使えない名前、権限、無いドライブ等を黙って潰さない。
    /// </summary>
    public static Preparation Prepare(string? path, string currentPath)
    {
        var expanded = Normalize(path ?? "");
        if (expanded.Length == 0) return new(null, L.T("destinationMissing"));
        string dest;
        try { dest = Path.GetFullPath(expanded, currentPath); }
        catch (Exception ex)
        {
            return new(null, L.F("destinationCreateFailed", expanded,
                FileTransfer.Reason(ex)));
        }
        try
        {
            if (Directory.Exists(dest)) return new(dest, null);
            // 行き先そのもの、または途中の段がファイルなら、作る前に言う。
            for (var p = dest; p is not null; p = Path.GetDirectoryName(p))
            {
                if (File.Exists(p)) return new(null, L.F("destinationIsFile", p));
                if (Directory.Exists(p)) break;
            }
            if (InvalidWindowsName(dest) is { } bad)
                return new(null, L.F("destinationCreateFailed", dest,
                    L.F("destinationInvalidName", bad)));
            Directory.CreateDirectory(dest);
            return Directory.Exists(dest)
                ? new(dest, null)
                : new(null, L.F("destinationMissingPath", dest));
        }
        catch (Exception ex)
        {
            return new(null, L.F("destinationCreateFailed", dest,
                FileTransfer.Reason(ex)));
        }
    }

    /// <summary>
    /// これから作るパスの中の、Windowsで使えない段。OSの判定に任せると
    /// 合成テスト（Linux）で | 等が通ってしまうので、書庫展開と同じ
    /// 基準で自分で見る。根（ドライブ・UNCの共有まで）は対象にしない。
    /// </summary>
    internal static string? InvalidWindowsName(string dest)
    {
        var root = Path.GetPathRoot(dest) ?? "";
        foreach (var part in dest[root.Length..]
                     .Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries))
        {
            if (IsInvalidNamePart(part)) return part;
        }
        return null;
    }

    /// <summary>
    /// 名前1段分だけの判定（行き先の段も名前変更の新しい名前も同じ）。
    /// 末尾のドット・空白、予約名（CON／NUL等）は、OSに任せると
    /// 意味の分からない例外になるのでここで先に見る。
    /// </summary>
    internal static bool IsInvalidNamePart(string part)
    {
        if (part.Length > 255 || part.EndsWith('.') || part.EndsWith(' ') ||
            part.IndexOfAny(new[] { '<', '>', ':', '"', '|', '?', '*' }) >= 0 ||
            part.Any(char.IsControl))
            return true;
        var stem = Path.GetFileNameWithoutExtension(part).ToUpperInvariant();
        return stem is "CON" or "PRN" or "AUX" or "NUL" ||
            (stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) &&
             stem[3] is >= '1' and <= '9');
    }

    public static OperationResult Execute(
        IReadOnlyList<FileEntry> items, DestinationChoice choice,
        string currentPath, bool move,
        Action<OperationProgress>? progress = null,
        CancellationToken token = default,
        Func<MergeRequest, bool>? confirmMerge = null,
        Func<ConflictRequest, ConflictDecision>? confirmConflict = null,
        Action<string>? usableDestination = null,
        FileOpHooks? hooks = null,
        Action<string>? preparationFailed = null,
        Action<string>? resolvedDestination = null)
    {
        if (token.IsCancellationRequested)
            return new OperationResult(0, Array.Empty<string>(), true,
                Unprocessed: items.Count);
        var prepared = Prepare(choice.Path, currentPath);
        if (prepared.Path is not { } dest)
        {
            var error = prepared.Error ?? L.T("destinationMissing");
            // 画面側はこの知らせで、書いた文字を残したまま入力へ戻す。
            try { preparationFailed?.Invoke(error); } catch { }
            return new OperationResult(0, new[] { error });
        }
        try { resolvedDestination?.Invoke(dest); } catch { }
        // 実際に使える行き先だけを履歴へ入れる。作ったフォルダも入る。
        // 履歴の失敗で操作は止めない。
        try { usableDestination?.Invoke(dest); } catch { }
        return FileTransfer.CopyOrMove(items, dest, move, progress, token,
            hooks: hooks,
            merge: FolderMergeChoice.FromConfirmCheck(choice.ConfirmMerge),
            confirmMerge: confirmMerge, confirmConflict: confirmConflict);
    }
}
