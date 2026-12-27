namespace REMUJP;

/// <summary>
/// 左端ドライブバーの判定と寸法だけ。画面部品から分けて、現在ドライブと
/// 幅の計算を合成テストで確かめる。
///
/// 幅は固定値にしない。文字は太字（現在ドライブの姿）で実測した値、
/// アイコンは実際に取れた絵の大きさを渡してもらい、枠・余白・間隔だけを
/// DPIで換算する。だからDPIが違っても、文字もアイコンも切れず、右に
/// 余分な空きも残らない。現在の太い水色枠のぶんは最初から寸法に入れて
/// あるので、現在が移ってもボタンの大きさも中身の位置も動かない。
/// </summary>
public static class DriveBarRules
{
    /// <summary>ボタン1個とバー全体の寸法。全部その画面の実ピクセル。</summary>
    public sealed record Metrics(
        int ButtonWidth, int ButtonHeight, int BarWidth,
        int Border, int CurrentBorder, int SideMargin, int VerticalMargin,
        int IconX, int IconSlot, int TextX, int TextWidth);

    /// <summary>96DPIでの値をその画面のDPIへ。0にはしない。</summary>
    public static int Scale(int dpi, int value) =>
        Math.Max(1, (int)Math.Round(value * Math.Max(1, dpi) / 96.0,
            MidpointRounding.AwayFromZero));

    /// <summary>
    /// textWidth／textHeightは一番広いドライブ文字を太字で実測した値、
    /// iconWidth／iconHeightは取れたアイコンの一番大きい値（無ければ0）。
    /// scrollbarWidthは縦スクロールバーが出る時だけその幅、出なければ0。
    /// </summary>
    public static Metrics Layout(int dpi, int textWidth, int textHeight,
        int iconWidth, int iconHeight, int scrollbarWidth = 0)
    {
        var border = Scale(dpi, 1);
        var currentBorder = Math.Max(border + 1, Scale(dpi, 2));
        var pad = Scale(dpi, 3);          // 枠の内側の左右
        var gap = iconWidth > 0 ? Scale(dpi, 3) : 0;
        var side = Scale(dpi, 1);         // バーの端とボタンの間
        var iconX = currentBorder + pad;
        var textX = iconX + Math.Max(0, iconWidth) + gap;
        var width = textX + Math.Max(0, textWidth) + pad + currentBorder;
        // 高さは今までどおり押しやすい34。文字や絵がそれより大きければ広げる。
        var height = Math.Max(Scale(dpi, 34),
            2 * currentBorder + 2 * pad +
            Math.Max(Math.Max(0, textHeight), Math.Max(0, iconHeight)));
        return new Metrics(width, height,
            width + 2 * side + Math.Max(0, scrollbarWidth),
            border, currentBorder, side, Scale(dpi, 3),
            iconX, Math.Max(0, iconWidth), textX, Math.Max(0, textWidth));
    }

    /// <summary>縦に全部入らない時だけスクロールバーの幅が要る。</summary>
    public static bool NeedsScrollbar(int count, Metrics metrics, int barHeight) =>
        count > 0 && barHeight > 0 &&
        count * (metrics.ButtonHeight + 2 * metrics.VerticalMargin) > barHeight;

    /// <summary>
    /// パスのドライブ文字（大文字）。UNC、根だけ、相対パス、空は null で、
    /// どれの現在にもならない。\\?\C:\ のような拡張長パスだけは中身を見る。
    /// ドライブを調べに行くことは決してしない。文字だけの判定。
    /// </summary>
    public static char? LetterOf(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        var s = path.Trim().Replace('/', '\\');
        if (s.StartsWith(@"\\?\", StringComparison.Ordinal) ||
            s.StartsWith(@"\\.\", StringComparison.Ordinal))
            s = s[4..]; // \\?\UNC\サーバー\共有 はこの後も文字にならない
        return s.Length >= 2 && char.IsAsciiLetter(s[0]) && s[1] == ':'
            ? char.ToUpperInvariant(s[0])
            : null;
    }

    /// <summary>このドライブが今表示している場所のドライブか。</summary>
    public static bool IsCurrent(string? driveRoot, string? currentPath) =>
        LetterOf(driveRoot) is { } drive && LetterOf(currentPath) == drive;

    /// <summary>並んだドライブのうち現在の位置。UNC等では -1。</summary>
    public static int CurrentIndex(IReadOnlyList<string> drives, string? currentPath)
    {
        for (var i = 0; i < drives.Count; i++)
            if (IsCurrent(drives[i], currentPath)) return i;
        return -1;
    }
}
