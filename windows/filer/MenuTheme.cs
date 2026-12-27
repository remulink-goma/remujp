using System.Drawing;

namespace REMUJP;

/// <summary>メニューの矢印の向き。画面部品の型に寄せないので、形もテストできる。</summary>
public enum MenuArrow
{
    Up,
    Down,
    Left,
    Right,
}

/// <summary>メニュー1行の色。Borderが空なら、行の枠は描かない。</summary>
public readonly record struct MenuItemColors(
    Color Background,
    Color Text,
    Color Key,
    Color Arrow,
    Color? Border);

/// <summary>
/// REMUJPのメニューの色。ジャンプ／ランチャーの入れ子そのものは
/// Windows標準メニューに任せ、見た目だけ本体の黒い画面へ揃える。
///
/// 色の判定をWinFormsのレンダラーから分けてあるので、白い背景が
/// 混じらないこと、選択行が本体カーソルと同じ色であること、
/// 無効な行と一文字キーの色を、Windows実機なしでもテストできる。
/// </summary>
public static class MenuTheme
{
    public static readonly Color Background = Color.Black;
    public static readonly Color BarBackground = Color.FromArgb(45, 45, 45);
    public static readonly Color Foreground = Color.White;
    public static readonly Color Disabled = Color.Gray;
    public static readonly Color SelectedBackground = Color.FromArgb(40, 40, 90);
    public static readonly Color Accent = Color.Aqua;
    public static readonly Color Key = Color.Yellow;
    public static readonly Color Border = Color.FromArgb(0, 170, 180);
    public static readonly Color Separator = Color.FromArgb(95, 95, 95);

    /// <summary>
    /// レンダラーと色表が背景に使う色の全部。グラデーションや
    /// 画像余白のような脇の場所にも、ここ以外の背景色を持ち込まない。
    /// </summary>
    public static IReadOnlyList<Color> BackgroundColors { get; } =
        new[] { Background, BarBackground, SelectedBackground };

    /// <summary>ポップアップは本体と同じ黒、上のメニューバーだけ今までの帯の色。</summary>
    public static Color BackgroundFor(bool dropDown) =>
        dropDown ? Background : BarBackground;

    /// <summary>
    /// 1行の色。選ばれている・押されている・子の束を開いている行は、
    /// 本体一覧のカーソルと同じ濃い青に水色の枠。無効な行は、
    /// どういう状態で呼ばれても選択色にせず灰色のままにする。
    /// </summary>
    public static MenuItemColors Item(bool enabled, bool selected, bool dropDown = true)
    {
        if (!enabled)
            return new(BackgroundFor(dropDown), Disabled, Disabled, Disabled, null);
        return selected
            ? new(SelectedBackground, Foreground, Key, Accent, Accent)
            : new(BackgroundFor(dropDown), Foreground, Key, Accent, null);
    }

    /// <summary>
    /// 行頭の一文字キーだけを、ニーモニックの下線付きのまま返す。
    /// 入れ子メニューの表示は「&amp;T: 表示名」なので、ここがキーの場所。
    /// 表示名の中の &amp; は二重にしてあるし、キーなし・複数文字・
    /// &amp;自身の行では何も返さず、別の文字を勝手に色付けしない。
    /// </summary>
    public static string? LeadingMnemonic(string? text) =>
        text is { Length: >= 2 } && text[0] == '&' && text[1] != '&' &&
        !char.IsControl(text[1]) && !char.IsWhiteSpace(text[1])
            ? text[..2]
            : null;

    /// <summary>
    /// 束の &gt; と、多い項目の上下スクロール矢印の三角形。
    /// 渡された枠の内側に収め、小さい枠でも潰れて逆転しない。
    /// </summary>
    public static Point[] ArrowPoints(Rectangle bounds, MenuArrow direction)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0) return Array.Empty<Point>();

        // 枠いっぱいにはせず、文字や枠とくっつかない余白を残す。
        // ただし余白の方が大きくなって三角形が消えることはない。
        var insetX = Math.Min(bounds.Width / 4, Math.Max(0, (bounds.Width - 3) / 2));
        var insetY = Math.Min(bounds.Height / 4, Math.Max(0, (bounds.Height - 3) / 2));
        var left = bounds.Left + insetX;
        var right = Math.Max(left, bounds.Right - 1 - insetX);
        var top = bounds.Top + insetY;
        var bottom = Math.Max(top, bounds.Bottom - 1 - insetY);
        var centerX = left + (right - left) / 2;
        var centerY = top + (bottom - top) / 2;

        return direction switch
        {
            MenuArrow.Up => new[]
                { new Point(centerX, top), new Point(right, bottom), new Point(left, bottom) },
            MenuArrow.Down => new[]
                { new Point(left, top), new Point(right, top), new Point(centerX, bottom) },
            MenuArrow.Left => new[]
                { new Point(left, centerY), new Point(right, top), new Point(right, bottom) },
            _ => new[]
                { new Point(left, top), new Point(right, centerY), new Point(left, bottom) },
        };
    }
}

/// <summary>既定分類の色。実際の行の色はDisplaySettingsが決める。</summary>
public static class ListTheme
{
    public static readonly Color Folder = MenuTheme.Accent;
    public static readonly Color Executable = MenuTheme.Key;
    public static readonly Color Hidden = Color.CornflowerBlue;
    public static readonly Color System = Color.MediumPurple;
    public static readonly Color ReadOnly = Color.Lime;
    public static readonly Color Temporary = MenuTheme.Disabled;
    public static readonly Color Archive = Color.FromArgb(150, 150, 190);
    public static Color ColorOf(FileEntry item) => new DisplaySettings().ColorOf(item);
}
