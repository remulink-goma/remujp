using System.Drawing;

namespace REMUJP;

public enum DropAction { None, Copy, Move }

/// <summary>
/// ドラッグ＆ドロップの判定だけ。画面部品から分けて、しきい値・対象・
/// 落とし先・コピー／移動を合成テストで確かめる。
///
/// 左ボタンだけ。Windowsの慣習どおりCtrlはコピー、Shiftは移動、
/// 修飾なしは同じドライブ／共有なら移動、違う所からならコピー。
/// Ctrl+Shiftのショートカット作成は作らないので、その時は受けない。
/// フォルダ行へ落とせばそのフォルダ、親の行なら親、ファイル行や
/// 空いた所なら今表示しているフォルダが行き先。
/// </summary>
public static class DragDropRules
{
    public static bool ShouldStart(Point start, Point current, Size dragSize)
    {
        var x = Math.Max(4, dragSize.Width / 2);
        var y = Math.Max(4, dragSize.Height / 2);
        return Math.Abs(current.X - start.X) >= x ||
               Math.Abs(current.Y - start.Y) >= y;
    }

    /// <summary>押した行が実項目の時だけ。見えているマークがあればその一式。</summary>
    public static IReadOnlyList<FileEntry> Items(DisplayState display, int pressed)
    {
        if (pressed < 0 || pressed >= display.Items.Count ||
            display.Items[pressed].IsParent)
            return Array.Empty<FileEntry>();
        var marked = display.Items
            .Where(x => !x.IsParent && display.Marks.Contains(x.FullPath)).ToArray();
        return marked.Length > 0 ? marked : new[] { display.Items[pressed] };
    }

    public static string Destination(string currentPath, FileEntry? item) =>
        item is { IsDirectory: true } ? item.FullPath : currentPath;

    public static string RootOf(string path)
    {
        var p = path.Trim().Replace('/', '\\');
        if (p.Length >= 2 && p[1] == ':' && char.IsAsciiLetter(p[0]))
            return char.ToUpperInvariant(p[0]) + ":\\";
        if (p.StartsWith(@"\\", StringComparison.Ordinal))
        {
            var parts = p[2..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
            return parts.Length >= 2 ? @"\\" + parts[0] + "\\" + parts[1] + "\\" : @"\\";
        }
        return Path.GetPathRoot(path) ?? "";
    }

    /// <summary>keyStateとallowedはWinFormsの値。Copy=1、Move=2。</summary>
    public static DropAction Action(
        IReadOnlyList<string> paths, string destination, int keyState, int allowed)
    {
        if (paths.Count == 0 || string.IsNullOrWhiteSpace(destination))
            return DropAction.None;
        var shift = (keyState & 4) != 0;
        var ctrl = (keyState & 8) != 0;
        if (shift && ctrl) return DropAction.None; // ショートカットは作らない
        var wanted = ctrl ? DropAction.Copy
            : shift ? DropAction.Move
            : paths.All(x => string.Equals(RootOf(x), RootOf(destination),
                    StringComparison.OrdinalIgnoreCase))
                ? DropAction.Move : DropAction.Copy;
        var bit = wanted == DropAction.Copy ? 1 : 2;
        return (allowed & bit) != 0 ? wanted : DropAction.None;
    }

    /// <summary>重複を寄せ、消えたものは名前を残して分ける。</summary>
    public static (IReadOnlyList<FileEntry> Items, IReadOnlyList<string> Missing)
        ReadExisting(IEnumerable<string> paths)
    {
        var seen = new HashSet<string>(FilerCore.PathComparer);
        var items = new List<FileEntry>();
        var missing = new List<string>();
        foreach (var path in paths)
        {
            if (string.IsNullOrWhiteSpace(path) || !seen.Add(path)) continue;
            if (FilerCore.TryReadEntry(path) is { } item) items.Add(item);
            else missing.Add(Path.GetFileName(path.TrimEnd(
                Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)) is
                { Length: > 0 } name ? name : path);
        }
        return (items, missing);
    }
}
