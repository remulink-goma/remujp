namespace REMUJP;

/// <summary>自前メニューが、項目のものかフォルダ背景のものか。</summary>
public enum ContextMenuKind { Items, Background }

public sealed record ContextMenuPlan(
    ContextMenuKind Kind, IReadOnlyList<string> Paths, int Missing);

/// <summary>
/// REMUJP自前の右クリックメニューの1項目。並びはこの列挙の宣言順
/// ではなく、Compose系の関数が決める。
/// </summary>
public enum OwnMenuAction
{
    Open, Edit, View,
    Copy, Move,
    CreateShortcut, Pack, Unpack,
    CopyName, CopyFullPath,
    Rename, Delete,
    Properties,
    NewFolder, Paste,
}

/// <summary>
/// 項目メニューの組み立ての材料。対象の件数と、1件だけの時に
/// フォルダかどうかだけを見る。ファイルの種類で項目を出し分け
/// る判定は持たない（解凍も常時出す。2026-12-19本人の簡素化）。
/// </summary>
public sealed record OwnMenuTargets(int Count, bool SingleIsDirectory);

/// <summary>
/// 右クリックメニューの対象の決め方と、出す項目の組み立て。
/// 画面とOSから分けて、合成テストで確かめる。
///
/// v0.1.59 で、Explorerのシェルメニューを別プロセスに出させる
/// 方式（v0.1.33〜v0.1.58）はやめ、Pyxisと同じくREMUJP自前の
/// メニューへ替えた（2026-12-19本人の決定）。シェル方式は実機で
/// 失敗し続け、Windows側の作りが変われば使えなくなるものでも
/// あった。自前メニューは「キーを知らない人への入口」で、項目は
/// 全部REMUJP自身の既存機能（キー操作と同じ処理）につなぐ。
/// Explorerの真似はしない: 共有・送る・以前のバージョンの復元・
/// 他社製の拡張項目は入れない。プロパティだけは従来どおり
/// Windows標準の窓を呼ぶ（ShellProperties。単発の安定した
/// 呼び出しで、20年前のPyxisでも今なお使えている）。
///
/// 右クリックした行が実項目ならその行へカーソルを移す。その行が
/// マークされていれば見えているマーク一式、マーク外ならその1つ
/// だけ。マーク自体は消さない（右クリックで選択が壊れる方が
/// 困る）。親の行 &lt;..&gt; と空き場所は、今表示しているフォルダ
/// 自体への背景メニュー。親フォルダ自体の削除や名前変更を
/// &lt;..&gt; から出さないためでもある。ローカルで消えたものは
/// 除いて件数を残し、UNCは有無を聞かずそのまま残す
/// （プロパティと同じ規則）。
/// </summary>
public static class ContextMenuRules
{
    /// <summary>右クリックでカーソルを置く行。空き場所では今のカーソルのまま。</summary>
    public static int CursorFor(DisplayState display, int pressed) =>
        pressed >= 0 && pressed < display.Items.Count ? pressed : display.Cursor;

    public static ContextMenuPlan Plan(DisplayState display, string currentPath,
        int pressed, Func<string, bool> exists)
    {
        if (pressed < 0 || pressed >= display.Items.Count ||
            display.Items[pressed].IsParent)
        {
            var (folder, folderMissing) = Keep(new[] { currentPath }, exists);
            return new ContextMenuPlan(ContextMenuKind.Background, folder, folderMissing);
        }

        var item = display.Items[pressed];
        var targets = display.Marks.Contains(item.FullPath)
            ? display.Items
                .Where(x => !x.IsParent && display.Marks.Contains(x.FullPath))
                .Select(x => x.FullPath)
            : new[] { item.FullPath };
        var (paths, missing) = Keep(targets, exists);
        return new ContextMenuPlan(ContextMenuKind.Items, paths, missing);
    }

    private static (IReadOnlyList<string> Paths, int Missing) Keep(
        IEnumerable<string> candidates, Func<string, bool> exists)
    {
        var paths = new List<string>();
        var seen = new HashSet<string>(FilerCore.PathComparer);
        var missing = 0;
        foreach (var path in candidates)
        {
            if (string.IsNullOrEmpty(path) || !seen.Add(path)) continue;
            if (!FilePropertiesRules.IsUnc(path))
            {
                bool there;
                try { there = exists(path); }
                catch { there = true; } // 確かめられないものは残す
                if (!there) { missing++; continue; }
            }
            paths.Add(path);
        }
        return (paths, missing);
    }

    /// <summary>
    /// メニューキーか Shift+F10 か。サーチ中と修飾の余計なものは
    /// 奪わない。F10単独はシステム側のキーなので、Shift付きの時
    /// だけ受ける。シェル方式の頃にあった「Shift付き＝拡張項目」
    /// の区別は、自前メニューでは要らない（いつも同じ項目）。
    /// </summary>
    public static bool IsKey(bool apps, bool f10, bool ctrl, bool shift,
        bool alt, bool searchMode) =>
        !searchMode && !ctrl && !alt && (apps || f10 && shift);

    /// <summary>対象一覧から、項目の組み立てに要る材料だけを抜く。</summary>
    public static OwnMenuTargets Describe(IReadOnlyList<FileEntry> targets) =>
        new(targets.Count,
            targets.Count == 1 && targets[0].IsDirectory);

    /// <summary>
    /// 項目メニューの中身。開く・コピー・移動・ショートカット作成・
    /// 圧縮・名前／パスのコピー・削除・プロパティは対象が何件でも
    /// 出す（キー操作と同じ対象集合で動く）。編集と閲覧と名前変更
    /// は、キー操作自体がカーソルの1件だけを見るので、対象が
    /// 1件の時だけ出す（複数で出すと、押しても1件しか見ない項目に
    /// なる）。解凍はファイルの種類によらず常時出す。押した時に
    /// 解凍できるかどうかはUキーと同じ本体（UnpackZipRun）が
    /// 判断し、書庫でなければ従来どおり知らせるだけで、メニュー
    /// 側で対象ごとに項目を変える判定は持たない（2026-12-19
    /// 本人の設計簡素化: 「一括で出して構わない。解凍できない
    /// のは動かないだけでいい」）。フォルダ1件では編集と閲覧は
    /// 出さない（どちらもファイル専用）。
    /// </summary>
    public static IReadOnlyList<OwnMenuAction> ItemsMenu(OwnMenuTargets targets)
    {
        if (targets.Count <= 0) return Array.Empty<OwnMenuAction>();
        var single = targets.Count == 1;
        var list = new List<OwnMenuAction> { OwnMenuAction.Open };
        if (single && !targets.SingleIsDirectory)
        {
            list.Add(OwnMenuAction.Edit);
            list.Add(OwnMenuAction.View);
        }
        list.Add(OwnMenuAction.Copy);
        list.Add(OwnMenuAction.Move);
        list.Add(OwnMenuAction.CreateShortcut);
        list.Add(OwnMenuAction.Pack);
        list.Add(OwnMenuAction.Unpack);
        list.Add(OwnMenuAction.CopyName);
        list.Add(OwnMenuAction.CopyFullPath);
        if (single) list.Add(OwnMenuAction.Rename);
        list.Add(OwnMenuAction.Delete);
        list.Add(OwnMenuAction.Properties);
        return list;
    }

    /// <summary>
    /// 背景メニューは最小限。今のフォルダへの新規フォルダと、その
    /// フォルダ自身のプロパティだけを常に出し、貼り付けは
    /// クリップボードにファイルがある時だけ足す。
    /// </summary>
    public static IReadOnlyList<OwnMenuAction> BackgroundMenu(bool clipboardHasFiles)
    {
        var list = new List<OwnMenuAction> { OwnMenuAction.NewFolder };
        if (clipboardHasFiles) list.Add(OwnMenuAction.Paste);
        list.Add(OwnMenuAction.Properties);
        return list;
    }
}
