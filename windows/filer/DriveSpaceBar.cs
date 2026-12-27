namespace REMUJP;

/// <summary>
/// 今いるドライブの空き容量バー。Zeroの参照窓の右下にある表示と
/// 同じ役目で、本体下部の集計（件数・合計・空き容量）の左隣に出す。
/// 数字は集計の文が持っているので、ここは割合と色だけ: 塗りが
/// 使用済みの割合、色は空きの段階（緑=余裕、黄=中間、赤=わずか）。
/// 全体容量が取れない場所では出さない。
/// </summary>
internal sealed class DriveSpaceBar : Control
{
    private long? _free;
    private long? _total;

    public DriveSpaceBar()
    {
        BackColor = Theme.BarBack;
        TabStop = false;
        DoubleBuffered = true;
        Width = 110;
        Height = 28;
    }

    public void Set(long? freeBytes, long? totalBytes)
    {
        if (_free == freeBytes && _total == totalBytes) return;
        _free = freeBytes;
        _total = totalBytes;
        Invalidate();
    }

    public bool HasData => FilerCore.UsedFraction(_free, _total) is not null;

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (FilerCore.UsedFraction(_free, _total) is not { } used) return;
        var g = e.Graphics;
        var h = 10;
        var track = new Rectangle(1, (Height - h) / 2, Math.Max(0, Width - 2), h);
        using (var back = new SolidBrush(Theme.Back))
            g.FillRectangle(back, track);
        using (var pen = new Pen(MenuTheme.Separator))
            g.DrawRectangle(pen, track.X, track.Y, track.Width - 1, track.Height - 1);
        // 色は意味で選ぶ: 余裕=平凡な色、黄=中間、赤=危険。余裕の
        // 側は目立つ必要がないので、彩度を落とした灰色寄りの緑で
        // 「平凡に」（本人の言葉、2026-12-20 15:13）。赤は「オレンジ
        // っぽくなく、ド血い赤」（同15:12）——緑成分をほぼ落とした
        // 深い赤。黄は原色だと明るすぎるという指摘で落としてある。
        var color = FilerCore.FreeLevel(_free, _total) switch
        {
            3 => Color.FromArgb(200, 8, 16),
            2 => Color.FromArgb(198, 164, 36),
            _ => Color.FromArgb(96, 128, 100),
        };
        var fillWidth = (int)Math.Round((track.Width - 2) * used);
        if (fillWidth > 0)
        {
            using var fill = new SolidBrush(color);
            g.FillRectangle(fill, track.X + 1, track.Y + 1,
                fillWidth, track.Height - 2);
        }
    }
}
