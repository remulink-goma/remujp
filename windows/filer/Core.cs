using System.Collections.ObjectModel;
using System.Runtime.InteropServices;

namespace REMUJP;

/// <summary>
/// 一覧の1項目。読み込んだ後は書き換えない。
/// IsParent は一覧の一番上に出る親ディレクトリの行（表示は &lt;..&gt;、
/// 名前は ..）。実ファイルではないので、件数にも操作対象にも入れない。
/// </summary>
public sealed record FileEntry(
    string Name,
    string FullPath,
    bool IsDirectory,
    long Size,
    DateTime Modified,
    FileAttributes Attributes,
    bool IsParent = false,
    DateTime Created = default,
    DateTime Accessed = default);

/// <summary>
/// ある瞬間のフォルダの中身。
/// 元一覧はこれだけを持ち、絞り込み・並び替え・表示は毎回ここから作り直す。
/// 途中で消えたファイルや読めなかった項目があっても、残りは正常な一覧として扱う。
/// </summary>
public sealed record FolderSnapshot(
    string Path,
    IReadOnlyList<FileEntry> Items,
    string? Error,
    long? FreeBytes,
    DateTime LoadedAt,
    string? ParentPath = null,
    long? TotalBytes = null,
    DateTime ParentModified = default,
    FileAttributes ParentAttributes = 0)
{
    public static FolderSnapshot Empty(string path, string? error = null) =>
        new(path, Array.Empty<FileEntry>(), error, null, DateTime.Now,
            FilerCore.ParentOf(path));
}

public enum SortKind { Name, Date, Size, Extension, Attributes, None }

public sealed record ViewOptions(
    string? Wildcard = null,
    string? Search = null,
    bool ShowHidden = true,
    SortKind Sort = SortKind.Name,
    bool Descending = false,
    DisplaySettings? Settings = null)
{
    /// <summary>設定があればそれ、無ければ従来の引数から既定設定を作る。</summary>
    public DisplaySettings EffectiveSettings() => Settings ?? new DisplaySettings
    {
        Sort = Sort, Descending = Descending,
        ShowHidden = ShowHidden, ShowSystem = ShowHidden,
    };
}

/// <summary>表示用の一覧と、そこに合わせて直したカーソル・マーク。</summary>
public sealed record DisplayState(
    IReadOnlyList<FileEntry> Items,
    int Cursor,
    IReadOnlySet<string> Marks)
{
    public FileEntry? Current =>
        Cursor >= 0 && Cursor < Items.Count ? Items[Cursor] : null;

    /// <summary>親の行を除いた件数。画面の件数表示はこちら。</summary>
    public int RealCount => Items.Count(x => !x.IsParent);
}

/// <summary>
/// 非同期再読込の世代管理。古い読み込みが後から帰ってきても捨てる。
/// フォルダ変更イベントが何百回来ても、UIが受け取るのは最後の結果だけになる。
/// </summary>
public sealed class GenerationGate
{
    private int _current;
    public int Next() => Interlocked.Increment(ref _current);
    public int Current => Volatile.Read(ref _current);
    public bool IsCurrent(int generation) => generation == Current;
}

/// <summary>
/// 親フォルダへの移動と、そこで選び直す「今出てきたフォルダ」。
/// BkSpでも親の行 &lt;..&gt; のEnter／ダブルクリックでも、同じ形にそろえる。
/// </summary>
public sealed record ParentMove(string ParentPath, string ChildPath);

/// <summary>
/// 移動先の読み込みが終わった時に一度だけ適用するカーソル指定。
/// 画面側は世代が現在の読み込みでだけ <see cref="Take"/> するので、
/// 遅れて帰ってきた古い読み込みが選択を奪ったり消したりしない。
/// 別の場所へ移動すれば前の指定は捨て、適用済みの指定も残さないので、
/// その後の手動移動や更新は今までどおり今のカーソルから始まる。
/// </summary>
public sealed class PendingSelection
{
    private string? _forPath;
    private string? _selectPath;

    /// <summary>移動のたびに呼ぶ。指定が無ければ前の指定も消える。</summary>
    public void Set(string forPath, string? selectPath)
    {
        _forPath = string.IsNullOrEmpty(selectPath) ? null : forPath;
        _selectPath = string.IsNullOrEmpty(selectPath) ? null : selectPath;
    }

    /// <summary>
    /// その場所向けの指定なら取り出して消す。別の場所の読み込みでは
    /// 何も返さず、指定も消費しない。
    /// </summary>
    public string? Take(string path)
    {
        if (_selectPath is null || !FilerCore.SamePath(_forPath, path)) return null;
        var select = _selectPath;
        _forPath = null;
        _selectPath = null;
        return select;
    }
}

/// <summary>
/// DOSのFD／ファイルメンテ系の数字キーによるドライブ移動。
/// 修飾キーなしの1〜9がA〜Iドライブの根で、3ならC、4ならD。
/// 0には対応を発明しない。Shift／Ctrl＋数字は番号ジャンプのもの
/// なので、修飾キーが一つでもあればここでは何も返さない。
/// 画面側はインクリメンタルサーチや文字入力を先に処理するので、
/// そちらで打った数字がここへ来ることもない。
/// </summary>
public static class DriveKeys
{
    public static string? RootForDigit(
        int digit, bool ctrl = false, bool shift = false, bool alt = false) =>
        !ctrl && !shift && !alt && digit is >= 1 and <= 9
            ? $@"{(char)('A' + digit - 1)}:\"
            : null;

    /// <summary>
    /// 論理ドライブの一覧にその文字があるか。一覧は文字だけで、
    /// 他のドライブの準備や中身を聞きに行くことはしない。
    /// 表記は C:\ でも c: でも同じに受ける。
    /// </summary>
    public static bool IsListed(string root, IEnumerable<string>? logicalDrives) =>
        logicalDrives is not null &&
        LetterOf(root) is { } letter &&
        logicalDrives.Any(d => LetterOf(d) == letter);

    private static char? LetterOf(string? path) =>
        path is { Length: >= 2 } && path[1] == ':' && char.IsAsciiLetter(path[0])
            ? char.ToUpperInvariant(path[0])
            : null;
}

/// <summary>
/// キー一覧のキーか。修飾なしのF1だけ。インクリメンタルサーチ中は
/// 打っている途中の検索を邪魔せず、コピー等の操作中も確認や中止の
/// 前へ一覧を出さない。文字入力等の窓は別窓なのでここへ来ない。
/// </summary>
public static class KeyListRules
{
    public static bool IsKey(bool f1, bool ctrl, bool shift, bool alt,
        bool searchMode, bool operationRunning) =>
        f1 && !ctrl && !shift && !alt && !searchMode && !operationRunning;

    /// <summary>
    /// 一覧のCtrl／Shiftチェックの4状態。Altは数が少ないので
    /// チェックを増やさず、両方オフ側にAlt+…と明記して残す。
    /// </summary>
    public static string StringKey(bool ctrl, bool shift) =>
        ctrl ? shift ? "keysCtrlShift" : "keysCtrl"
             : shift ? "keysShift" : "keysPlain";

    public static readonly string[] StringKeys =
        { "keysPlain", "keysCtrl", "keysShift", "keysCtrlShift" };

    /// <summary>空の状態でも空白の窓にせず、その旨だけを出す。</summary>
    public static string Display(string? text, string none) =>
        string.IsNullOrWhiteSpace(text) ? none : text;
}

/// <summary>ドライブ種別。値はGetDriveTypeの戻りからだけ決める。</summary>
public enum DriveKind { Unknown, Removable, Fixed, Network, Optical, Ram }

/// <summary>
/// 種別とWindows標準ストックアイコン（SHSTOCKICONID）の対応。
/// 実ルートやメディアは見に行かない。不明・ルート無し・未知の値は
/// 不明ドライブの標準アイコンへ倒す。
/// </summary>
public static class DriveIconMap
{
    public static DriveKind FromWindowsType(uint type) => type switch
    {
        2 => DriveKind.Removable, // DRIVE_REMOVABLE
        3 => DriveKind.Fixed,     // DRIVE_FIXED
        4 => DriveKind.Network,   // DRIVE_REMOTE
        5 => DriveKind.Optical,   // DRIVE_CDROM
        6 => DriveKind.Ram,       // DRIVE_RAMDISK
        _ => DriveKind.Unknown,   // 0不明、1ルート無し、その他
    };

    public static int StockIconId(DriveKind kind) => kind switch
    {
        DriveKind.Removable => 7,  // SIID_DRIVEREMOVE
        DriveKind.Fixed => 8,      // SIID_DRIVEFIXED
        DriveKind.Network => 9,    // SIID_DRIVENET（切断は探らない）
        DriveKind.Optical => 11,   // SIID_DRIVECD
        DriveKind.Ram => 12,       // SIID_DRIVERAM
        _ => 38,                   // SIID_DRIVEUNKNOWN
    };
}

public static class FilerCore
{
    public static readonly StringComparer PathComparer = StringComparer.OrdinalIgnoreCase;

    /// <summary>
    /// インクリメンタルサーチの候補。一覧は絞らず、名前が入力で
    /// 始まる実項目へカーソルを移す（日本のキーボードファイラーの
    /// 手つき）。大文字小文字は問わず、親の行は対象にしない。
    /// after の次から探して端では先頭へ回る。-1 は候補なし。
    /// </summary>
    public static int IncrementalMatch(
        IReadOnlyList<FileEntry> items, string text, int after = -1)
    {
        if (string.IsNullOrEmpty(text) || items.Count == 0) return -1;
        for (var n = 1; n <= items.Count; n++)
        {
            var i = ((after + n) % items.Count + items.Count) % items.Count;
            if (!items[i].IsParent &&
                items[i].Name.StartsWith(text, StringComparison.OrdinalIgnoreCase))
                return i;
        }
        return -1;
    }

    /// <summary>
    /// フォルダを1回だけ読んでスナップショットにする。例外は外へ出さない。
    /// 列挙の途中で失敗したら、そこまで読めた分とエラー文を返す。
    /// </summary>
    public static FolderSnapshot LoadSnapshot(string path)
    {
        IEnumerable<string> names;
        try
        {
            names = Directory.EnumerateFileSystemEntries(path);
        }
        catch (Exception ex)
        {
            return FolderSnapshot.Empty(path, ShortError(ex));
        }
        var (free, total) = TryDriveBytes(path);
        var (parentModified, parentAttributes) = TryParentInfo(path);
        return BuildSnapshot(path, names, TryReadEntry, free, total,
            parentModified, parentAttributes);
    }

    /// <summary>テストできるよう、列挙と項目読み取りを差し替えられる形にしてある。</summary>
    public static FolderSnapshot BuildSnapshot(
        string path,
        IEnumerable<string> names,
        Func<string, FileEntry?> readEntry,
        long? freeBytes = null,
        long? totalBytes = null,
        DateTime parentModified = default,
        FileAttributes parentAttributes = 0)
    {
        var items = new List<FileEntry>();
        var seen = new HashSet<string>(PathComparer);
        string? error = null;

        IEnumerator<string>? e = null;
        try
        {
            e = names.GetEnumerator();
            while (true)
            {
                string name;
                try
                {
                    if (!e.MoveNext()) break;
                    name = e.Current;
                }
                catch (Exception ex)
                {
                    // ネットワーク切断・フォルダ消失など。読めた分は捨てない。
                    error = ShortError(ex);
                    break;
                }

                if (string.IsNullOrEmpty(name) || !seen.Add(name)) continue;
                FileEntry? item;
                try { item = readEntry(name); }
                catch { item = null; } // 消えた／読めない項目は1件だけ捨てる
                if (item is not null) items.Add(item);
            }
        }
        catch (Exception ex)
        {
            error ??= ShortError(ex);
        }
        finally
        {
            try { e?.Dispose(); } catch { }
        }

        return new FolderSnapshot(
            path,
            new ReadOnlyCollection<FileEntry>(items.ToArray()),
            error,
            freeBytes,
            DateTime.Now,
            ParentOf(path),
            totalBytes,
            parentModified,
            parentAttributes);
    }

    public static FileEntry? TryReadEntry(string fullPath)
    {
        try
        {
            var attrs = File.GetAttributes(fullPath);
            var isDir = (attrs & FileAttributes.Directory) != 0;
            var name = Path.GetFileName(fullPath.TrimEnd(
                Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (string.IsNullOrEmpty(name)) name = fullPath;

            if (isDir)
            {
                var d = new DirectoryInfo(fullPath);
                return new FileEntry(name, fullPath, true, 0, SafeTime(() => d.LastWriteTime), attrs,
                    Created: SafeTime(() => d.CreationTime), Accessed: SafeTime(() => d.LastAccessTime));
            }
            var f = new FileInfo(fullPath);
            long size;
            try { size = f.Length; } catch { size = 0; }
            return new FileEntry(name, fullPath, false, size, SafeTime(() => f.LastWriteTime), attrs,
                Created: SafeTime(() => f.CreationTime), Accessed: SafeTime(() => f.LastAccessTime));
        }
        catch
        {
            return null;
        }
    }

    private static DateTime SafeTime(Func<DateTime> get)
    {
        try { return get(); } catch { return DateTime.MinValue; }
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool GetDiskFreeSpaceEx(string lpDirectoryName,
        out ulong freeBytesAvailable, out ulong totalNumberOfBytes,
        out ulong totalNumberOfFreeBytes);

    /// <summary>OSへ直接聞く部分だけを分けたもの。失敗は null。</summary>
    private static (long Free, long Total)? OsDiskFree(string fullPath)
    {
        try
        {
            return GetDiskFreeSpaceEx(fullPath, out var free, out var total, out _) &&
                total > 0 && total <= long.MaxValue && free <= long.MaxValue
                ? ((long)free, (long)total)
                : null;
        }
        catch { return null; }
    }

    internal static (long? Free, long? Total) TryDriveBytes(string path)
    {
        try
        {
            // UNCはOSへ直接聞く時だけ対象にする。取れなければ不明の
            // まま（ルートのドライブ情報で代用すると、別ドライブの
            // 数字が出てしまう）。判定は絶対パス化の前の原文でする。
            if (path.StartsWith(@"\\", StringComparison.Ordinal) ||
                path.StartsWith("//", StringComparison.Ordinal))
            {
                var unc = OsDiskFree(path);
                return unc is { } u ? (u.Free, u.Total) : (null, null);
            }
            var full = Path.GetFullPath(path);
            // まずOSへ直接聞く。固定ドライブでなくても（USB等の
            // リムーバブル、割り当て済みネットワークでも）同じ形で
            // 取れる。「取れないから出さない」ではなく、作業する
            // ドライブの残りが分かることが本人の希望。
            if (OsDiskFree(full) is { } os) return (os.Free, os.Total);
            var root = Path.GetPathRoot(full);
            if (string.IsNullOrEmpty(root)) return (null, null);
            var drive = new DriveInfo(root);
            return drive.IsReady
                ? (drive.AvailableFreeSpace, drive.TotalSize)
                : (null, null);
        }
        catch { return (null, null); }
    }

    /// <summary>
    /// 親の行 &lt;..&gt; へ出す親フォルダの日付と属性。表示のためだけなので、
    /// 取れなければ空欄の値（最小日時と属性0）でよい。UNCでは、明示的に
    /// 開いたフォルダの外へ余計な問い合わせをしない。
    /// </summary>
    private static (DateTime Modified, FileAttributes Attributes) TryParentInfo(string path)
    {
        try
        {
            if (path.StartsWith(@"\\", StringComparison.Ordinal) ||
                path.StartsWith("//", StringComparison.Ordinal))
                return (DateTime.MinValue, 0);
            if (ParentOf(path) is not { } parent) return (DateTime.MinValue, 0);
            var attrs = File.GetAttributes(parent);
            return (SafeTime(() => new DirectoryInfo(parent).LastWriteTime), attrs);
        }
        catch { return (DateTime.MinValue, 0); }
    }

    /// <summary>選ぶ画面の下右の容量。どちらか取れなければ何も出さない。</summary>
    public static string FormatCapacity(long? freeBytes, long? totalBytes)
    {
        if (freeBytes is not { } free || totalBytes is not { } total || total < 0)
            return "";
        static string Gb(long n) =>
            (Math.Max(0, n) / (1024.0 * 1024 * 1024)).ToString("N0", L.Culture) + " GB";
        return L.F("capacityFree", Gb(free), Gb(total));
    }

    internal static long AddBytes(long total, long value)
    {
        value = Math.Max(0, value);
        return total > long.MaxValue - value ? long.MaxValue : total + value;
    }

    /// <summary>
    /// Home／Ctrl+Aのトグル。対象は表示中の親以外の項目で、filesOnlyなら
    /// ファイルだけ。対象が全部マーク済みなら対象だけ外し、一部または
    /// 無ければ全部マークする。対象外（フォルダ、絞り込みで隠れたもの）の
    /// マークは触らない。reverseはShift付きの従来どおり個別反転。
    /// </summary>
    public static HashSet<string> ToggleVisibleMarks(
        DisplayState display, bool filesOnly, bool reverse = false)
    {
        var marks = new HashSet<string>(display.Marks, PathComparer);
        var targets = display.Items
            .Where(x => !x.IsParent && (!filesOnly || !x.IsDirectory)).ToArray();
        if (reverse)
        {
            foreach (var x in targets)
                if (!marks.Remove(x.FullPath)) marks.Add(x.FullPath);
        }
        else if (targets.Length > 0 && targets.All(x => marks.Contains(x.FullPath)))
        {
            foreach (var x in targets) marks.Remove(x.FullPath);
        }
        else
        {
            foreach (var x in targets) marks.Add(x.FullPath);
        }
        return marks;
    }

    /// <summary>画面上部に出す、読み込み済み一覧だけから作る集計。</summary>
    public sealed record HeaderSummary(
        int MarkedCount, long MarkedFileBytes, int MarkedFolders,
        int VisibleCount, int TotalCount, long VisibleFileBytes);

    /// <summary>
    /// 上部の集計。マークは絞り込みで隠れたものも元一覧から数える。
    /// フォルダは件数だけ数え、中身を再帰走査しない。したがって
    /// MarkedFileBytes／VisibleFileBytes は実ファイルの合計であり、
    /// フォルダの大きさを含んだふりはしない。合計は溢れても上限で止まる。
    /// </summary>
    public static HeaderSummary SummarizeHeader(
        FolderSnapshot snapshot, DisplayState display)
    {
        var visible = SummarizeVisible(snapshot, display);
        var marked = SummarizeMarked(BuildPathIndex(snapshot.Items), display.Marks);
        return new HeaderSummary(
            marked.Count, marked.FileBytes, marked.Folders,
            visible.VisibleCount, visible.TotalCount, visible.VisibleFileBytes);
    }

    /// <summary>見えている側の集計。項目が変わらない限り同じ値になる。</summary>
    public sealed record VisibleSummary(
        int VisibleCount, int TotalCount, long VisibleFileBytes);

    /// <summary>マーク側の集計。件数と、実ファイルの合計と、フォルダの件数。</summary>
    public sealed record MarkedSummary(int Count, long FileBytes, int Folders);

    public static VisibleSummary SummarizeVisible(
        FolderSnapshot snapshot, DisplayState display)
    {
        long visibleBytes = 0;
        foreach (var x in display.Items.Where(x => !x.IsParent && !x.IsDirectory))
            visibleBytes = AddBytes(visibleBytes, x.Size);
        return new VisibleSummary(
            display.RealCount, snapshot.Items.Count, visibleBytes);
    }

    /// <summary>
    /// 元一覧をパスで引ける索引。マークの集計を元一覧の全件走査では
    /// なくマーク済みの件数分だけで済ませるため、一覧が差し替わる
    /// たびに一度だけ作る。
    /// </summary>
    public static IReadOnlyDictionary<string, FileEntry> BuildPathIndex(
        IReadOnlyList<FileEntry> items)
    {
        var index = new Dictionary<string, FileEntry>(PathComparer);
        foreach (var x in items) index.TryAdd(x.FullPath, x);
        return index;
    }

    /// <summary>
    /// マーク側の集計。SummarizeHeader と同じ意味で、絞り込みで
    /// 隠れた項目のマークも数え、フォルダは件数だけ、大きさは
    /// 実ファイルだけ。索引に無いパス（消えたファイル）は数えない。
    /// </summary>
    public static MarkedSummary SummarizeMarked(
        IReadOnlyDictionary<string, FileEntry> index,
        IEnumerable<string> marks)
    {
        var count = 0;
        long bytes = 0;
        var folders = 0;
        foreach (var path in marks)
        {
            if (!index.TryGetValue(path, out var x) || x.IsParent) continue;
            count++;
            if (x.IsDirectory) folders++;
            else bytes = AddBytes(bytes, x.Size);
        }
        return new MarkedSummary(count, bytes, folders);
    }

    /// <summary>
    /// マーク1件の付け外しに対する集計の差分。結果は SummarizeMarked
    /// と一致する。スペースのキーリピートで連続マークする時、打鍵
    /// ごとに集計をやり直さず、この差分だけで合計を保つためにある。
    /// </summary>
    public static MarkedSummary AdjustMarked(
        MarkedSummary summary, FileEntry item, bool added)
    {
        if (item.IsParent) return summary;
        if (added)
            return new MarkedSummary(
                summary.Count + 1,
                item.IsDirectory ? summary.FileBytes
                    : AddBytes(summary.FileBytes, item.Size),
                summary.Folders + (item.IsDirectory ? 1 : 0));
        return new MarkedSummary(
            Math.Max(0, summary.Count - 1),
            item.IsDirectory ? summary.FileBytes
                : Math.Max(0, summary.FileBytes - Math.Max(0, item.Size)),
            Math.Max(0, summary.Folders - (item.IsDirectory ? 1 : 0)));
    }

    /// <summary>
    /// 上部用の大きさ。10進で、999まではB、100MB未満は整数kB、
    /// 100GB未満は整数MB、100TB未満は整数GB、それ以上は整数TB。
    /// 切り捨てなので、実際の大きさより大きく見せることはない。
    /// 正確なバイト数はカーソル項目の表示で別に出す。
    /// </summary>
    public static string FormatHeaderBytes(long bytes)
    {
        bytes = Math.Max(0, bytes);
        var (value, unit) = bytes switch
        {
            < 1_000 => (bytes, "B"),
            < 100_000_000 => (bytes / 1_000, "kB"),
            < 100_000_000_000 => (bytes / 1_000_000, "MB"),
            < 100_000_000_000_000 => (bytes / 1_000_000_000, "GB"),
            _ => (bytes / 1_000_000_000_000, "TB"),
        };
        return value.ToString("N0", L.Culture) + " " + unit;
    }

    public static string FormatMarkedHeader(HeaderSummary x) =>
        x.MarkedFolders > 0
            ? L.F("headerMarkedWithFolders", x.MarkedCount,
                FormatHeaderBytes(x.MarkedFileBytes), x.MarkedFolders)
            : L.F("headerMarked", x.MarkedCount, FormatHeaderBytes(x.MarkedFileBytes));

    /// <summary>空き容量。取得済みの固定ドライブ値だけを使い、ここでは問い合わせない。</summary>
    public static string FormatFreeHeader(long? freeBytes, long? totalBytes)
    {
        if (freeBytes is not { } free) return "";
        free = Math.Max(0, free);
        if (totalBytes is not { } total || total <= 0)
            return L.F("headerFreeOnly", FormatHeaderBytes(free));
        var percent = (long)Math.Clamp(Math.Floor(free * 100.0 / total), 0, 100);
        return L.F("headerFree", FormatHeaderBytes(free), FormatHeaderBytes(total), percent);
    }

    /// <summary>
    /// 空き容量バーの段階。0=不明（全体が取れない）、1=余裕、2=中間、
    /// 3=残りわずか。Zeroの右下の空き容量バーと同じ役目で、色分けの
    /// 境目は空き割合で決める（3割以上=余裕、1割未満=わずか。黄色の
    /// 帯は本人の希望で広め: 2026-12-20、当初2割から3割へ）。
    /// </summary>
    public static int FreeLevel(long? freeBytes, long? totalBytes)
    {
        if (freeBytes is not { } free || totalBytes is not { } total || total <= 0)
            return 0;
        var ratio = Math.Clamp(free / (double)total, 0, 1);
        return ratio >= 0.30 ? 1 : ratio >= 0.10 ? 2 : 3;
    }

    /// <summary>使用済みの割合（0〜1）。全体が取れなければ null。</summary>
    public static double? UsedFraction(long? freeBytes, long? totalBytes)
    {
        if (freeBytes is not { } free || totalBytes is not { } total || total <= 0)
            return null;
        return Math.Clamp(1 - free / (double)total, 0, 1);
    }

    public static string AttributeText(FileAttributes a) =>
        string.Concat(
            (a & FileAttributes.Hidden) != 0 ? "H" : "-",
            (a & FileAttributes.System) != 0 ? "S" : "-",
            (a & FileAttributes.Directory) != 0 ? "D" : "-",
            (a & FileAttributes.Archive) != 0 ? "A" : "-",
            (a & FileAttributes.ReadOnly) != 0 ? "R" : "-");

    /// <summary>
    /// カーソル項目の名前の後ろに出す詳細。ファイルは正確なバイト数、
    /// フォルダと親の行は種別だけ（再帰走査した大きさは出さない）。
    /// 日時が取れていない項目は日時を省く。空一覧では空文字。
    /// </summary>
    public static string FormatSelectedDetails(FileEntry? item)
    {
        if (item is null) return "";
        var parts = new List<string>
        {
            item.IsDirectory || item.IsParent
                ? L.T("dirMarker")
                : Math.Max(0, item.Size).ToString("N0", L.Culture) + " B",
        };
        if (item.Modified != DateTime.MinValue)
            parts.Add(item.Modified.ToString("yyyy-MM-dd HH:mm:ss",
                System.Globalization.CultureInfo.InvariantCulture));
        if (item.Attributes != 0) parts.Add(AttributeText(item.Attributes));
        return string.Join("  ", parts);
    }

    public static string ShortError(Exception ex) => ex switch
    {
        DirectoryNotFoundException => L.T("errorFolderMissing"),
        FileNotFoundException => L.T("errorFileMissing"),
        UnauthorizedAccessException => L.T("errorReadPermission"),
        PathTooLongException => L.T("errorPathTooLong"),
        IOException => L.F("errorLoadFailed", ex.Message),
        _ => ex.Message,
    };

    /// <summary>
    /// 元一覧から表示一覧を作り直す。ここが一番大事なところ。
    /// - 空結果は正常（カーソルは -1）
    /// - カーソルのあったファイルが消えたら、近い位置へ寄せる
    /// - マークは元一覧に残っているものだけ残す（絞り込みで隠れただけなら消さない）
    /// </summary>
    public static DisplayState BuildDisplay(
        FolderSnapshot snapshot,
        ViewOptions options,
        string? cursorPath,
        int previousCursor,
        IEnumerable<string>? marks)
    {
        IEnumerable<FileEntry> q = snapshot.Items;
        var settings = options.EffectiveSettings();
        if (!settings.ShowHidden)
            q = q.Where(x => (x.Attributes & FileAttributes.Hidden) == 0);
        if (!settings.ShowSystem)
            q = q.Where(x => (x.Attributes & FileAttributes.System) == 0);

        if (!string.IsNullOrWhiteSpace(options.Wildcard))
        {
            var pattern = options.Wildcard.Trim();
            // Yのマスクはファイルだけに効く。フォルダまで消すと
            // マスクしたまま移動できなくなるので、通常・読み取り
            // 専用・隠し・システムのどれでも残す（隠し／システムを
            // 消す表示設定は上で先に効いている）。フォルダかどうかは
            // 読み込み時のDirectory属性だけで決めるため、ジャンクションや
            // フォルダへのリンクはフォルダ、ファイルへのリンクは
            // ファイルとして扱う。F検索とインクリメンタルサーチは別で、
            // 従来どおり名前の合わないフォルダも絞る。
            q = q.Where(x => x.IsDirectory || WildcardMatch(pattern, x.Name));
        }

        if (!string.IsNullOrEmpty(options.Search))
        {
            var s = options.Search;
            q = q.Where(x => x.Name.Contains(s, StringComparison.OrdinalIgnoreCase));
        }

        // 親の行は並べ替えの外で、常時一番上。ワイルドカードや検索の
        // 間も残す（絞り込みで空になっても、親へ戻る道は一覧の中にある。
        // 件数とマークと操作対象には入れないので、絞り込みの結果自体は
        // 汚れない）。ルートには親が無いので出ない。
        var sorted = Sort(q, settings).ToArray();
        // 親の行のサイズは、今表示している実ファイルの合計だけ。
        // 親の行自身は件数・合計・マーク・操作対象のどれにも入れない
        // （合計を数える側も実ファイルだけを見る）ので、二重にはならない。
        var displayedTotal = sorted.Where(x => !x.IsDirectory).Aggregate(0L, (t, x) => AddBytes(t, x.Size));
        var list = (snapshot.ParentPath is { } parent
            ? new[]
              {
                  ParentEntry(parent, displayedTotal, snapshot.ParentModified,
                      snapshot.ParentAttributes),
              }.Concat(sorted)
            : sorted).ToArray();

        var alive = new HashSet<string>(snapshot.Items.Select(x => x.FullPath), PathComparer);
        var keptMarks = new HashSet<string>(PathComparer);
        if (marks is not null)
            foreach (var m in marks)
                if (!string.IsNullOrEmpty(m) && alive.Contains(m)) keptMarks.Add(m);

        int cursor;
        if (list.Length == 0)
        {
            cursor = -1;
        }
        else
        {
            cursor = -1;
            if (!string.IsNullOrEmpty(cursorPath))
            {
                for (var i = 0; i < list.Length; i++)
                {
                    // 大文字小文字、末尾の円マーク、区切りの向きが
                    // 違っても同じ場所として見つける（親へ戻った時に、
                    // 出てきたフォルダへカーソルを置くため）。
                    if (SamePath(list[i].FullPath, cursorPath))
                    {
                        cursor = i;
                        break;
                    }
                }
            }
            if (cursor < 0 && previousCursor < 0)
            {
                // 移動直後（フォルダEnter・ジャンプ・ドライブ・H・起動・
                // 行き先ピッカー）。Zero／Pyxisと同じく一番上の点点
                // <..> に置く。ルート等で親の行が無ければ先頭項目。
                // 例外は親へ戻った時だけで、出てきたフォルダの指定が
                // 上で見つかればそちら。消えていたり見えなかったり
                // すれば、ここへ落ちて点点になる。
                // 再読込・監視更新・並べ替え・絞り込みは previousCursor
                // を持ってくるので、ここへは来ず先頭へ飛ばない。
                cursor = 0;
            }
            else if (cursor < 0)
                cursor = Math.Clamp(previousCursor, 0, list.Length - 1);
        }

        return new DisplayState(
            new ReadOnlyCollection<FileEntry>(list), cursor, keptMarks);
    }

    private static IEnumerable<FileEntry> Sort(
        IEnumerable<FileEntry> items, DisplaySettings o)
    {
        var indexed = items.Select((x, i) => (Item: x, Index: i)).ToList();
        static int Text(string a, string b) =>
            Math.Sign(StringComparer.OrdinalIgnoreCase.Compare(a, b));
        int Within(FileEntry a, FileEntry b)
        {
            var name = Text(o.NameByFullPath ? a.FullPath : a.Name,
                o.NameByFullPath ? b.FullPath : b.Name);
            var primary = o.Sort switch
            {
                SortKind.Date => a.Modified.CompareTo(b.Modified),
                SortKind.Size => a.Size.CompareTo(b.Size),
                SortKind.Extension => Text(Path.GetExtension(a.Name),
                    Path.GetExtension(b.Name)),
                _ => name, // 名前と「分類のみ」は分類の中を名前で安定させる
            };
            if (primary != 0) return Math.Sign(primary);
            if (name != 0) return name;
            return Text(a.FullPath, b.FullPath);
        }

        // フォルダ優先と分類の2スイッチで決まる枠は「なし」を含め
        // どの方法でも先に効く。両方オフなら全項目が同じ枠になる。
        // 降順で反転するのは枠の中だけで、枠そのものの順は動かさない。
        // 「なし」の中身は読み込んだ順（降順なら枠の中だけその逆）。
        // <..>はここには入っておらず、呼び出し側で常に先頭に置かれる。
        indexed.Sort((a, b) =>
        {
            var rank = o.Rank(a.Item).CompareTo(o.Rank(b.Item));
            if (rank != 0) return rank;
            if (o.Sort == SortKind.None)
                return o.Descending
                    ? b.Index.CompareTo(a.Index)
                    : a.Index.CompareTo(b.Index);
            var within = Within(a.Item, b.Item);
            if (within != 0) return o.Descending ? -within : within;
            return a.Index.CompareTo(b.Index);
        });
        return indexed.Select(x => x.Item);
    }

    /// <summary>
    /// * と ? だけのワイルドカード。正規表現に変換しないので、
    /// 変なパターンを入れても例外にならない。大文字小文字は区別しない。
    /// </summary>
    public static bool WildcardMatch(string? pattern, string? text)
    {
        if (string.IsNullOrEmpty(pattern)) return true;
        if (text is null) return false;

        int p = 0, t = 0, starP = -1, starT = 0;
        while (t < text.Length)
        {
            if (p < pattern.Length &&
                (pattern[p] == '?' ||
                 char.ToUpperInvariant(pattern[p]) == char.ToUpperInvariant(text[t])))
            {
                p++; t++;
            }
            else if (p < pattern.Length && pattern[p] == '*')
            {
                starP = p++;
                starT = t;
            }
            else if (starP >= 0)
            {
                p = starP + 1;
                t = ++starT;
            }
            else return false;
        }
        while (p < pattern.Length && pattern[p] == '*') p++;
        return p == pattern.Length;
    }

    // ---------- F検索（下のフォルダまで探す実検索） ----------

    /// <summary>
    /// F検索の入力をパターン列に分ける。Pyxis／Zeroと同じ「;」区切りを
    /// 本式とし、本人が実際に打った「,」も受ける（全角も）。空の要素は捨てる。
    /// </summary>
    public static IReadOnlyList<string> ParseSearchPatterns(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return Array.Empty<string>();
        return text.Split(new[] { ';', ',', '；', '，' },
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    /// <summary>
    /// 名前がどれか1つのパターンに合えば真（OR）。
    /// * ? を含むパターンはワイルドカード全体一致、含まない素の文字列は
    /// 従来どおり部分一致。autoAsterisk は Zero の「前後に『*』を自動で
    /// 追加」で、付いていない側へだけ足す。
    /// </summary>
    public static bool SearchNameMatches(
        IReadOnlyList<string> patterns, string name, bool autoAsterisk)
    {
        foreach (var raw in patterns)
        {
            var p = raw;
            if (autoAsterisk)
            {
                if (!p.StartsWith('*')) p = "*" + p;
                if (!p.EndsWith('*')) p += "*";
            }
            var hit = p.IndexOfAny(new[] { '*', '?' }) >= 0
                ? WildcardMatch(p, name)
                : name.Contains(p, StringComparison.OrdinalIgnoreCase);
            if (hit) return true;
        }
        return false;
    }

    /// <summary>
    /// F検索の進み具合。今たどっているフォルダ、たどったフォルダ数、
    /// 見つかった件数。進捗ダイアログがこのまま表示する。
    /// </summary>
    public sealed record SearchProgress(string CurrentDirectory, int Directories, int Found);

    /// <summary>
    /// root の下を全部たどって、名前に合うものを集める。結果の Name は
    /// root からの相対パス（結果一覧で場所が分かるように）、FullPath は実物。
    /// フォルダは常に対象をたどるが、結果へ入れるのは includeFolders の時だけ。
    /// ジャンクション等のリパースポイントはたどらない（循環で終わらなく
    /// なるのを防ぐ。項目自体は結果に入りうる）。読めないフォルダは飛ばす。
    /// 中止は OperationCanceledException。
    /// </summary>
    public static IReadOnlyList<FileEntry> SearchTree(
        string root,
        IReadOnlyList<string> patterns,
        bool includeFolders,
        bool autoAsterisk,
        Action<SearchProgress>? progress,
        CancellationToken token)
    {
        var results = new List<FileEntry>();
        var pending = new Stack<string>();
        pending.Push(root);
        var dirs = 0;
        while (pending.Count > 0)
        {
            token.ThrowIfCancellationRequested();
            var dir = pending.Pop();
            dirs++;
            string[] names;
            try { names = Directory.EnumerateFileSystemEntries(dir).ToArray(); }
            catch { continue; } // 読めないフォルダは飛ばす
            foreach (var path in names)
            {
                var entry = TryReadEntry(path);
                if (entry is null) continue;
                if (entry.IsDirectory)
                {
                    if ((entry.Attributes & FileAttributes.ReparsePoint) == 0)
                        pending.Push(path);
                    if (!includeFolders) continue;
                }
                if (SearchNameMatches(patterns, entry.Name, autoAsterisk))
                    results.Add(entry with
                    {
                        Name = Path.GetRelativePath(root, entry.FullPath),
                    });
            }
            progress?.Invoke(new SearchProgress(dir, dirs, results.Count));
        }
        results.Sort((a, b) =>
            string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        return results;
    }

    /// <summary>検索結果でEnterした時の行き先。フォルダと、着いたら選ぶ項目。</summary>
    public sealed record SearchJump(string Folder, string? SelectPath);

    /// <summary>
    /// 結果の1件から行き先を決める。ファイルは在るフォルダへ移って
    /// そのファイルにカーソル、フォルダの結果はそのフォルダ自体へ入る。
    /// 親が取れない形（相対名だけ等）は null（移動しない）。
    /// 親の判定は ParentOf（区切りの向きに寄らない）を使う。
    /// </summary>
    public static SearchJump? SearchJumpFor(FileEntry entry)
    {
        if (entry.IsDirectory) return new SearchJump(entry.FullPath, null);
        var parent = ParentOf(entry.FullPath);
        return parent is null ? null : new SearchJump(parent, entry.FullPath);
    }

    /// <summary>結果窓のE／Vキーで何をするか。本体と同じ作法の行き先。</summary>
    public enum SearchOpen { None, Edit, View, Jump }

    /// <summary>
    /// 結果窓のE（編集）／V（表示）キー。本体と同じ作法: Eは
    /// ファイルだけが対象で（フォルダでは何もしない）、Vは
    /// ファイルを表示で開き、フォルダならEnterと同じくその
    /// フォルダへ移る。カーソルが無ければ何もしない。E／V以外の
    /// キーは対象外（None）。
    /// </summary>
    public static SearchOpen SearchOpenFor(char key, FileEntry? current)
    {
        if (current is null) return SearchOpen.None;
        return char.ToUpperInvariant(key) switch
        {
            'E' => current.IsDirectory ? SearchOpen.None : SearchOpen.Edit,
            'V' => current.IsDirectory ? SearchOpen.Jump : SearchOpen.View,
            _ => SearchOpen.None,
        };
    }

    /// <summary>結果一覧での表示名。root からの相対パス。</summary>
    public static string SearchDisplayName(string root, string fullPath) =>
        Path.GetRelativePath(root, fullPath);

    /// <summary>
    /// 結果窓でコピー／移動／削除をした後の一覧。実物がもう元の場所に
    /// 無い行（移動で出ていった・削除された）だけを落とす。コピーは
    /// 元が残るので行も残る。フォルダを移動・削除すれば、その下の
    /// 行も実物が消えているので一緒に落ちる。有無の判定は呼び出し側
    /// が渡す（画面側は File／Directory.Exists、テストは実ファイル）。
    /// </summary>
    public static IReadOnlyList<FileEntry> PruneSearchResults(
        IReadOnlyList<FileEntry> results, Func<string, bool> exists) =>
        results.Where(x => exists(x.FullPath)).ToArray();

    /// <summary>
    /// 結果窓での名前変更の後の一覧。変えた行の FullPath と表示名を
    /// 新しい場所で書き直し、そのフォルダの下にいた行も、新しい
    /// 場所へ付け替える。並びは変えない（変えた行が一覧の中で
    /// 飛ぶと、今どこを見ているか分からなくなるため）。
    /// </summary>
    public static IReadOnlyList<FileEntry> SearchResultsAfterRename(
        IReadOnlyList<FileEntry> results, string root,
        string oldPath, string newPath)
    {
        var prefix = oldPath + Path.DirectorySeparatorChar;
        var altPrefix = oldPath + Path.AltDirectorySeparatorChar;
        var updated = new FileEntry[results.Count];
        for (var i = 0; i < results.Count; i++)
        {
            var entry = results[i];
            string? moved = null;
            if (PathComparer.Equals(entry.FullPath, oldPath))
                moved = newPath;
            else if (entry.FullPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                moved = newPath + entry.FullPath[oldPath.Length..];
            else if (entry.FullPath.StartsWith(altPrefix, StringComparison.OrdinalIgnoreCase))
                moved = newPath + entry.FullPath[oldPath.Length..];
            updated[i] = moved is null ? entry : entry with
            {
                FullPath = moved,
                Name = SearchDisplayName(root, moved),
            };
        }
        return updated;
    }

    /// <summary>履歴へ1件足す。同じ場所は先頭へ寄せ、上限で切る。</summary>
    public static IReadOnlyList<string> PushHistory(
        IEnumerable<string> history, string path, int limit = 100)
    {
        var result = new List<string>();
        if (!string.IsNullOrWhiteSpace(path)) result.Add(path);
        foreach (var h in history)
        {
            if (string.IsNullOrWhiteSpace(h)) continue;
            if (result.Any(x => PathComparer.Equals(x, h))) continue;
            result.Add(h);
            if (result.Count >= limit) break;
        }
        return result;
    }

    /// <summary>親ディレクトリの行。名前は ..（File欄はこれ）、一覧では &lt;..&gt;。</summary>
    public static FileEntry ParentEntry(string parentPath, long displayedTotal = 0,
        DateTime parentModified = default, FileAttributes parentAttributes = 0) =>
        new("..", parentPath, true, Math.Max(0, displayedTotal), parentModified,
            parentAttributes, IsParent: true);

    /// <summary>
    /// 親フォルダ。ルート（ドライブの根、UNCの共有、/）には無いので null。
    /// 区切りは円マークとスラッシュの両方を受け、Windowsのパスでも
    /// どこでテストしても同じ答えになるようにしてある。
    /// </summary>
    public static string? ParentOf(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        var s = path.Trim();
        var trimmed = s.TrimEnd('\\', '/');
        if (trimmed.Length == 0) return null;                 // / や ¥¥ だけ
        if (trimmed.Length == 2 && trimmed[1] == ':') return null; // C: C:\
        if (trimmed.StartsWith("\\\\", StringComparison.Ordinal) ||
            trimmed.StartsWith("//", StringComparison.Ordinal))
        {
            // UNC。\\サーバー\\共有 までが根で、その上は無い。
            var parts = trimmed[2..].Split(new[] { '\\', '/' },
                StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length <= 2) return null;
        }
        var i = trimmed.LastIndexOfAny(new[] { '\\', '/' });
        if (i < 0) return null;
        if (i == 0) return trimmed[..1];                      // /a -> /
        if (i == 2 && trimmed[1] == ':') return trimmed[..3]; // C:\a -> C:\
        return trimmed[..i];
    }

    /// <summary>
    /// Windowsで同じ場所か。大文字小文字、末尾の円マーク、区切りの向き
    /// （円マーク／スラッシュ）は違ってもよい。根だけのパスは根のまま
    /// 比べるので、空文字とは同じにならない。
    /// </summary>
    public static bool SamePath(string? a, string? b)
    {
        static string? Normalize(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            var s = path.Trim().Replace('/', '\\');
            var trimmed = s.TrimEnd('\\');
            return trimmed.Length == 0 ? "\\" : trimmed;
        }
        var x = Normalize(a);
        var y = Normalize(b);
        return x is not null && y is not null && PathComparer.Equals(x, y);
    }

    /// <summary>
    /// 今の場所から親への移動（BkSpとメニュー）。ルートには親が無いので
    /// null。子は今の場所そのもので、親の一覧で選び直す相手になる。
    /// </summary>
    public static ParentMove? ParentMoveFrom(string? currentPath) =>
        ParentOf(currentPath) is { } parent
            ? new ParentMove(parent, currentPath!.Trim())
            : null;

    /// <summary>
    /// 親の行 &lt;..&gt; のEnter／ダブルクリックからの移動。親の行でなければ
    /// null。行き先と子は行の表示ではなく今の場所から作るので、BkSpと
    /// まったく同じ移動になり、ルートでは何も起きない。
    /// </summary>
    public static ParentMove? ParentMoveFromRow(FileEntry? item, string? currentPath) =>
        item is { IsParent: true } ? ParentMoveFrom(currentPath) : null;

    /// <summary>
    /// コピー・移動・削除等の操作対象。見えているマーク、無ければ
    /// カーソルの1件。親の行は実ファイルではないので決して入れない
    /// （親の行にカーソルがあるだけなら対象なし）。
    /// </summary>
    public static IReadOnlyList<FileEntry> SelectedItems(DisplayState display)
    {
        var marked = display.Items
            .Where(x => !x.IsParent && display.Marks.Contains(x.FullPath)).ToArray();
        if (marked.Length > 0) return marked;
        return display.Current is { IsParent: false } c
            ? new[] { c }
            : Array.Empty<FileEntry>();
    }

    /// <summary>
    /// アイコンのキャッシュの鍵。フォルダ（親の行も）と拡張子ごとだけ。
    /// ファイルごとにはしないので、大量ファイルやネットワーク先でも
    /// 一覧表示は止まらない。
    /// </summary>
    public static string IconKey(FileEntry item) =>
        item.IsDirectory
            ? "<dir>"
            : Path.GetExtension(item.Name).ToLowerInvariant() is { Length: > 1 } ext
                ? ext
                : "<file>";

    /// <summary>
    /// そのファイル固有のアイコンを持ちうる種類か。プログラムと
    /// ショートカットはファイルごとに絵が違い、Zeroの一覧でも
    /// exeの中のアイコンがそのまま小さく出る。それ以外は
    /// 拡張子の種類アイコンで足りる。
    /// </summary>
    public static bool HasOwnIcon(FileEntry item) =>
        !item.IsDirectory && !item.IsParent &&
        Path.GetExtension(item.Name).ToLowerInvariant()
            is ".exe" or ".com" or ".scr" or ".lnk";

    /// <summary>
    /// 1行移動。既存Zeroと同じく端で反対側へ回る
    /// （一番上で上なら一番下、一番下で下なら一番上）。
    /// 上下キーと、Spaceでマークした後の「次へ」がこれ。
    /// 空一覧は -1、1件だけならその1件のまま。範囲外の現在位置は
    /// 先に範囲へ寄せてから動くので、絞り込み中でも範囲外にならない。
    /// </summary>
    public static int WrapCursor(int current, int count, int delta)
    {
        if (count <= 0) return -1;
        var start = Math.Clamp(current, 0, count - 1);
        var next = (start + (long)delta) % count;
        return (int)(next < 0 ? next + count : next);
    }

    /// <summary>
    /// ページ移動。こちらは回さず端で止める。端の近くから剰余で
    /// 変な場所へ飛ぶと、どこへ行ったか分からなくなるため。
    /// </summary>
    public static int ClampCursor(int current, int count, int delta)
    {
        if (count <= 0) return -1;
        var start = Math.Clamp(current, 0, count - 1);
        return (int)Math.Clamp(start + (long)delta, 0, count - 1);
    }
}

/// <summary>
/// インターネットから来たファイルの印（NTFSの Zone.Identifier）の判定だけ。
/// 実際の読み取り・削除はWindows側（FileOps）で、ここはどこでもテストできる。
///
/// SmartScreenの「詳細情報→実行」はエクスプローラーからでないと出せず、
/// ファイラーからダウンロードしたexeを開くと実行できないになる。
/// だから開く直前にここで見分け、本人がその1ファイルについて
/// 確認した時だけ解除する。黙って外したり、セキュリティ全体を
/// 切ったりはしない。
/// </summary>
public static class MarkOfWeb
{
    private static readonly HashSet<string> ExecutableExtensions =
        new(StringComparer.OrdinalIgnoreCase)
        {
            "exe", "com", "bat", "cmd", "msi", "msp", "scr", "cpl",
            "ps1", "vbs", "vbe", "js", "jse", "wsf", "wsh", "lnk",
        };

    public static bool IsExecutableName(string name) =>
        ExecutableExtensions.Contains(Path.GetExtension(name).TrimStart('.'));

    /// <summary>代替データストリームのパス。対象は常にその1ファイルだけ。</summary>
    public static string ZoneStreamPath(string path) => path + ":Zone.Identifier";

    /// <summary>[ZoneTransfer] の ZoneId を読む。来た場所のURL等は見ない。</summary>
    public static int? ParseZoneId(string? streamText)
    {
        if (string.IsNullOrEmpty(streamText)) return null;
        foreach (var raw in streamText.Split('\n'))
        {
            var line = raw.Trim();
            var i = line.IndexOf('=');
            if (i <= 0) continue;
            if (!string.Equals(line[..i].Trim(), "ZoneId",
                    StringComparison.OrdinalIgnoreCase)) continue;
            return int.TryParse(line[(i + 1)..].Trim(), out var zone) ? zone : null;
        }
        return null;
    }

    /// <summary>
    /// 止められているか。ZoneId 3（インターネット）／4（制限付き）以上。
    /// ストリームはあるのに ZoneId が読めないものも、安全側に「印あり」として
    /// 本人に聞く。社内・信頼済み（0〜2）は止められていないので聞かない。
    /// </summary>
    public static bool IsBlocked(string? streamText) =>
        streamText is not null && (ParseZoneId(streamText) is not { } zone || zone >= 3);

    /// <summary>開く前に確認が要るか。実行ファイルで、印が付いている時だけ。</summary>
    public static bool NeedsPrompt(string name, string? streamText) =>
        IsExecutableName(name) && IsBlocked(streamText);
}

/// <summary>
/// Enterで直接実行するファイルと、実行窓の1行の読み書き。
/// 対象は今までEnterが関連付けを経ず直接開いていた拡張子だけ。
/// データファイルの関連付け、R、V、E、Shift+Enter、Xのコマンド窓、
/// ランチャーはここへ寄せない。初期値は空白の有無によらず引用符で
/// 囲むので、空白入りパスへ引数を足しても境目が壊れない。
/// </summary>
public static class RunCommandLine
{
    private static readonly HashSet<string> DirectExtensions =
        new(StringComparer.OrdinalIgnoreCase)
            { "exe", "com", "bat", "cmd", "msi", "lnk" };

    public static bool IsDirectExecutable(string name) =>
        DirectExtensions.Contains(Path.GetExtension(name).TrimStart('.'));

    public static string Initial(string path) => "\"" + path + "\"";

    public static bool TryParse(string? text, string resolveBase,
        out string file, out string args)
    {
        file = ""; args = "";
        var t = (text ?? "").Trim();
        if (t.Length == 0) return false;
        string name;
        if (t[0] == '"')
        {
            var end = t.IndexOf('"', 1);
            if (end <= 1) return false;
            name = t[1..end];
            args = t[(end + 1)..].Trim();
        }
        else
        {
            var split = t.IndexOfAny(new[] { ' ', '\t' });
            name = split < 0 ? t : t[..split];
            args = split < 0 ? "" : t[(split + 1)..].Trim();
        }
        name = Environment.ExpandEnvironmentVariables(name.Trim());
        if (name.Length == 0) return false;
        file = Path.IsPathRooted(name) ? name : Path.Combine(resolveBase, name);
        return true;
    }
}

/// <summary>
/// 実行窓が使うフォルダの振り分け。窓位置の状態ファイルは exe の
/// 隣（baseDir）の REMUJP_config に残し、相対パスの解決は表示中
/// フォルダ（currentFolder）で行う。この2つは別物で、混ぜては
/// いけない。v0.1.56 までは実行窓が表示中フォルダを baseDir と
/// して受け取り両方に使っていたため、実行窓を開いたフォルダへ
/// REMUJP_config\window-execute.txt が書かれ、関係ないフォルダに
/// REMUJP_config ができた（2026-12-19 実機・本人の指摘）。
/// ExecutePrompt は引数を2つに分けて受け取り、状態ファイル名は
/// ここの定数を WindowMemory へ渡す。テストも同じ定数と規則で
/// 保存先を確かめる。
/// </summary>
public static class ExecutePromptRules
{
    /// <summary>実行窓の位置ファイル名（exe の隣の REMUJP_config の中）。</summary>
    public const string StateFileName = "window-execute.txt";

    /// <summary>実行窓の状態ファイルの実パス。exe の隣でなければならない。</summary>
    public static string StateFilePath(string baseDir) =>
        ConfigFiles.PathFor(baseDir, StateFileName);
}

/// <summary>
/// Nの名前変更窓で最初に選ぶ長さ。ファイルは最後の拡張子の
/// ドットの前までだけ選び、開いてすぐCtrl+Cしても拡張子まで
/// 入らないようにする。複数ドットは最後のドットまでが名前。
/// 拡張子なし、先頭ドットだけ、末尾ドットだけは全部選ぶ。
/// フォルダは名前にドットがあっても拡張子とは限らないので全部。
/// </summary>
public static class RenameSelection
{
    public static int Length(string? name, bool isDirectory)
    {
        if (string.IsNullOrEmpty(name)) return 0;
        if (isDirectory) return name.Length;
        var dot = name.LastIndexOf('.');
        return dot > 0 && dot < name.Length - 1 ? dot : name.Length;
    }
}

/// <summary>
/// Alt+Enter／ファイルメニューの「プロパティ」でWindows標準の窓へ
/// 渡す対象。対象の選び方は他の操作と同じで、見えているマーク、
/// 無ければカーソルの1件。親の行 &lt;..&gt; は実ファイルではないので
/// 決して入れない（親の行にカーソルがあるだけなら対象なし）。
///
/// ローカルで既に消えているものは除いて数だけ返す。UNCは有無を
/// 聞くだけで待たされることがあるので、ここでは確認せずそのまま
/// Windowsへ渡す（本人が明示的に開いた場所で、明示的に押した操作）。
/// </summary>
public sealed record PropertiesPlan(IReadOnlyList<string> Paths, int Missing)
{
    public bool IsMulti => Paths.Count > 1;
}

public static class FilePropertiesRules
{
    /// <summary>
    /// プロパティのキーか。Alt+Enterだけ。Ctrl／Shift付きは奪わず、
    /// インクリメンタルサーチ中はEnterが検索の確定なので発火しない。
    /// 文字入力の窓は別窓なので、そちらのキーはここへ来ない。
    /// </summary>
    public static bool IsKey(bool alt, bool ctrl, bool shift, bool enter,
        bool searchMode) =>
        alt && enter && !ctrl && !shift && !searchMode;

    public static bool IsUnc(string? path) =>
        path is not null &&
        (path.StartsWith(@"\\", StringComparison.Ordinal) ||
         path.StartsWith("//", StringComparison.Ordinal));

    public static PropertiesPlan Plan(DisplayState display,
        Func<string, bool> exists)
    {
        var paths = new List<string>();
        var seen = new HashSet<string>(FilerCore.PathComparer);
        var missing = 0;
        foreach (var item in FilerCore.SelectedItems(display))
        {
            if (string.IsNullOrEmpty(item.FullPath) ||
                !seen.Add(item.FullPath)) continue;
            if (!IsUnc(item.FullPath))
            {
                bool there;
                try { there = exists(item.FullPath); }
                catch { there = true; } // 確かめられないものはWindowsに判断させる
                if (!there) { missing++; continue; }
            }
            paths.Add(item.FullPath);
        }
        return new PropertiesPlan(paths, missing);
    }
}
