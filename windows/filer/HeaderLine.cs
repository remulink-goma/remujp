namespace REMUJP;

/// <summary>
/// 上部の1行。Windows標準の省略は末尾を切るため、長い名前や
/// パスでは使わず、実際のフォントで測って中略する。文字そのものは
/// 変えないので、窓を広げれば全部が戻る。
/// </summary>
internal sealed class HeaderLine : Label
{
    public HeaderLine()
    {
        AutoEllipsis = false;
        UseMnemonic = false;
    }

    protected override void OnTextChanged(EventArgs e)
    {
        base.OnTextChanged(e);
        Invalidate();
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        Invalidate();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var bounds = new Rectangle(
            Padding.Left, Padding.Top,
            Math.Max(0, ClientSize.Width - Padding.Horizontal),
            Math.Max(0, ClientSize.Height - Padding.Vertical));
        if (bounds.Width <= 0 || bounds.Height <= 0 || Text.Length == 0) return;

        const TextFormatFlags flags = TextFormatFlags.Left |
            TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
            TextFormatFlags.NoPrefix;
        int Measure(string value) => TextRenderer.MeasureText(
            e.Graphics, value, Font,
            new Size(int.MaxValue, bounds.Height), flags).Width;
        TextRenderer.DrawText(e.Graphics,
            HeaderText.Fit(Text, bounds.Width, Measure),
            Font, bounds, ForeColor, flags);
    }
}
