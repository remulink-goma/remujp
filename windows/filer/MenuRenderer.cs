using System.Drawing.Drawing2D;

namespace REMUJP;

/// <summary>
/// Windows標準メニューの動きはそのままに、色だけREMUJPの黒い画面へ
/// 揃えるための配線。親を残して子を開くこと、一文字キーと重複キーの
/// 巡回、上下左右／Enter／Esc、マウス、画面端での寄せ直しは、
/// ContextMenuStrip自身の仕事のまま触らない。
/// </summary>
internal static class DarkMenus
{
    public static void Apply(ToolStrip strip, Font font)
    {
        strip.Renderer = new RemujpMenuRenderer();
        strip.BackColor = MenuTheme.BackgroundFor(strip is ToolStripDropDown);
        strip.ForeColor = MenuTheme.Foreground;
        strip.Font = font;
    }

    public static void ApplyDropDown(ToolStripDropDownMenu menu, Font font)
    {
        Apply(menu, font);
        menu.ShowCheckMargin = false;
        menu.ShowImageMargin = false;

        // 項目が多い時の上下スクロール矢印は、レンダラーの外にある
        // 標準メニュー内部のLabelで、元の絵は白地用の黒い三角。
        // 黒地では見えなくなるので、現れた所で背景と絵だけを替える。
        // 押した時のスクロールそのものは標準メニューのまま。
        var dressing = false;
        void DressScrollButtons()
        {
            if (dressing || menu.IsDisposed) return;
            dressing = true;
            try
            {
                var labels = menu.Controls.OfType<Label>()
                    .OrderBy(x => x.Top).ThenBy(x => x.Left).ToArray();
                for (var i = 0; i < labels.Length; i++)
                {
                    var label = labels[i];
                    var up = i == 0;
                    var tag = up ? "REMUJP-scroll-up" : "REMUJP-scroll-down";
                    var changed = label.BackColor != MenuTheme.Background;
                    label.BackColor = MenuTheme.Background;
                    label.ForeColor = MenuTheme.Accent;
                    if (label.Image?.Tag as string != tag)
                    {
                        var old = label.Image;
                        label.Image = ScrollImage(old?.Size ?? new Size(16, 16), up, tag);
                        // 元の標準画像は共有物なので捨てない。自分で作った
                        // 前の絵だけ、向きを付け替える時に片付ける。
                        if (old?.Tag is string oldTag &&
                            oldTag.StartsWith("REMUJP-scroll-", StringComparison.Ordinal))
                            old.Dispose();
                        changed = true;
                    }
                    if (changed) label.Invalidate();
                }
            }
            catch { /* 矢印の色だけで、メニューの選択を止めない */ }
            finally { dressing = false; }
        }

        menu.ControlAdded += (_, _) => DressScrollButtons();
        menu.Layout += (_, _) => DressScrollButtons();
        menu.Opened += (_, _) => DressScrollButtons();
    }

    public static void DressItem(ToolStripItem item, bool dropDown = true)
    {
        item.BackColor = MenuTheme.BackgroundFor(dropDown);
        item.ForeColor = item.Enabled ? MenuTheme.Foreground : MenuTheme.Disabled;
    }

    private static Bitmap ScrollImage(Size size, bool up, string tag)
    {
        var image = new Bitmap(Math.Max(9, size.Width), Math.Max(7, size.Height));
        image.Tag = tag;
        using var g = Graphics.FromImage(image);
        g.Clear(Color.Transparent);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var brush = new SolidBrush(MenuTheme.Accent);
        g.FillPolygon(brush, MenuTheme.ArrowPoints(
            new Rectangle(Point.Empty, image.Size), up ? MenuArrow.Up : MenuArrow.Down));
        return image;
    }
}

/// <summary>
/// 標準レンダラーの脇の場所（グラデーション、画像余白、はみ出しボタン等）
/// にもシステムの白が戻らないよう、色表の背景は全部REMUJPの色にする。
/// </summary>
internal sealed class RemujpMenuColorTable : ProfessionalColorTable
{
    private static Color Black => MenuTheme.Background;
    private static Color Bar => MenuTheme.BarBackground;
    private static Color Selected => MenuTheme.SelectedBackground;
    private static Color Accent => MenuTheme.Accent;

    public override Color ButtonCheckedGradientBegin => Selected;
    public override Color ButtonCheckedGradientEnd => Selected;
    public override Color ButtonCheckedGradientMiddle => Selected;
    public override Color ButtonCheckedHighlight => Selected;
    public override Color ButtonCheckedHighlightBorder => Accent;
    public override Color ButtonPressedBorder => Accent;
    public override Color ButtonPressedGradientBegin => Selected;
    public override Color ButtonPressedGradientEnd => Selected;
    public override Color ButtonPressedGradientMiddle => Selected;
    public override Color ButtonPressedHighlight => Selected;
    public override Color ButtonPressedHighlightBorder => Accent;
    public override Color ButtonSelectedBorder => Accent;
    public override Color ButtonSelectedGradientBegin => Selected;
    public override Color ButtonSelectedGradientEnd => Selected;
    public override Color ButtonSelectedGradientMiddle => Selected;
    public override Color ButtonSelectedHighlight => Selected;
    public override Color ButtonSelectedHighlightBorder => Accent;
    public override Color CheckBackground => Black;
    public override Color CheckPressedBackground => Selected;
    public override Color CheckSelectedBackground => Selected;
    public override Color GripDark => MenuTheme.Separator;
    public override Color GripLight => Bar;
    public override Color ImageMarginGradientBegin => Black;
    public override Color ImageMarginGradientEnd => Black;
    public override Color ImageMarginGradientMiddle => Black;
    public override Color ImageMarginRevealedGradientBegin => Black;
    public override Color ImageMarginRevealedGradientEnd => Black;
    public override Color ImageMarginRevealedGradientMiddle => Black;
    public override Color MenuBorder => MenuTheme.Border;
    public override Color MenuItemBorder => Accent;
    public override Color MenuItemPressedGradientBegin => Selected;
    public override Color MenuItemPressedGradientEnd => Selected;
    public override Color MenuItemPressedGradientMiddle => Selected;
    public override Color MenuItemSelected => Selected;
    public override Color MenuItemSelectedGradientBegin => Selected;
    public override Color MenuItemSelectedGradientEnd => Selected;
    public override Color MenuStripGradientBegin => Bar;
    public override Color MenuStripGradientEnd => Bar;
    public override Color OverflowButtonGradientBegin => Bar;
    public override Color OverflowButtonGradientEnd => Bar;
    public override Color OverflowButtonGradientMiddle => Bar;
    public override Color RaftingContainerGradientBegin => Bar;
    public override Color RaftingContainerGradientEnd => Bar;
    public override Color SeparatorDark => MenuTheme.Separator;
    public override Color SeparatorLight => Black;
    public override Color StatusStripBorder => MenuTheme.Border;
    public override Color StatusStripGradientBegin => Bar;
    public override Color StatusStripGradientEnd => Bar;
    public override Color ToolStripBorder => MenuTheme.Border;
    public override Color ToolStripContentPanelGradientBegin => Black;
    public override Color ToolStripContentPanelGradientEnd => Black;
    public override Color ToolStripDropDownBackground => Black;
    public override Color ToolStripGradientBegin => Bar;
    public override Color ToolStripGradientEnd => Bar;
    public override Color ToolStripGradientMiddle => Bar;
    public override Color ToolStripPanelGradientBegin => Bar;
    public override Color ToolStripPanelGradientEnd => Bar;
}

/// <summary>
/// 黒地のメニュー描画。背景・枠・選択行・文字・束の矢印・無効な行・
/// 区切り・画像余白・はみ出しまでここで描き、標準の白い下地や
/// 無効文字の白い影を残さない。項目の大きさと置き場所は変えない。
/// </summary>
internal sealed class RemujpMenuRenderer : ToolStripProfessionalRenderer
{
    public RemujpMenuRenderer() : base(new RemujpMenuColorTable())
    {
        RoundedEdges = false;
    }

    private static bool IsDropDown(ToolStrip? strip) => strip is ToolStripDropDown;

    private static bool IsSelected(ToolStripItem item) =>
        item.Selected || item.Pressed ||
        item is ToolStripMenuItem { Checked: true } ||
        item is ToolStripButton { Checked: true };

    private static MenuItemColors Colors(ToolStripItemRenderEventArgs e) =>
        MenuTheme.Item(e.Item.Enabled, IsSelected(e.Item), IsDropDown(e.ToolStrip));

    private static void Fill(Graphics g, Rectangle bounds, Color color)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0) return;
        using var brush = new SolidBrush(color);
        g.FillRectangle(brush, bounds);
    }

    private static void PaintItemBackground(ToolStripItemRenderEventArgs e)
    {
        var bounds = new Rectangle(Point.Empty, e.Item.Size);
        var colors = Colors(e);
        Fill(e.Graphics, bounds, colors.Background);
        if (colors.Border is { } border && bounds.Width > 1 && bounds.Height > 1)
        {
            using var pen = new Pen(border);
            e.Graphics.DrawRectangle(pen, 0, 0, bounds.Width - 1, bounds.Height - 1);
        }
    }

    private static void DrawArrow(Graphics g, Rectangle bounds, MenuArrow direction, Color color)
    {
        var points = MenuTheme.ArrowPoints(bounds, direction);
        if (points.Length == 0) return;
        var old = g.SmoothingMode;
        try
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var brush = new SolidBrush(color);
            g.FillPolygon(brush, points);
        }
        finally { g.SmoothingMode = old; }
    }

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) =>
        Fill(e.Graphics, e.AffectedBounds, MenuTheme.BackgroundFor(IsDropDown(e.ToolStrip)));

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        var bounds = e.AffectedBounds;
        if (bounds.Width <= 1 || bounds.Height <= 1) return;
        using var pen = new Pen(IsDropDown(e.ToolStrip) ? MenuTheme.Border : MenuTheme.Separator);
        if (IsDropDown(e.ToolStrip))
            e.Graphics.DrawRectangle(pen, bounds.X, bounds.Y,
                bounds.Width - 1, bounds.Height - 1);
        else
            e.Graphics.DrawLine(pen, bounds.Left, bounds.Bottom - 1,
                bounds.Right - 1, bounds.Bottom - 1);
    }

    protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) =>
        Fill(e.Graphics, e.AffectedBounds, MenuTheme.Background);

    protected override void OnRenderItemBackground(ToolStripItemRenderEventArgs e) =>
        PaintItemBackground(e);

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e) =>
        PaintItemBackground(e);

    protected override void OnRenderButtonBackground(ToolStripItemRenderEventArgs e) =>
        PaintItemBackground(e);

    protected override void OnRenderDropDownButtonBackground(ToolStripItemRenderEventArgs e) =>
        PaintItemBackground(e);

    protected override void OnRenderLabelBackground(ToolStripItemRenderEventArgs e) =>
        PaintItemBackground(e);

    protected override void OnRenderToolStripStatusLabelBackground(
        ToolStripItemRenderEventArgs e) => PaintItemBackground(e);

    protected override void OnRenderOverflowButtonBackground(ToolStripItemRenderEventArgs e)
    {
        PaintItemBackground(e);
        var bounds = new Rectangle(Point.Empty, e.Item.Size);
        var side = Math.Min(bounds.Width, bounds.Height);
        DrawArrow(e.Graphics,
            new Rectangle((bounds.Width - side) / 2, (bounds.Height - side) / 2, side, side),
            MenuArrow.Down, Colors(e).Arrow);
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        if (string.IsNullOrEmpty(e.Text)) return;
        var colors = Colors(e);
        TextRenderer.DrawText(e.Graphics, e.Text, e.TextFont, e.TextRectangle,
            colors.Text, e.TextFormat);

        // 行頭の一文字キーだけ、本体のマークと同じ黄色で重ねる。
        // 同じ枠・同じ書式で描くので、下線も場所も標準のまま。
        // 右寄せや右から左の文字では場所を推測せず、白いままにする。
        const TextFormatFlags notLeading = TextFormatFlags.Right |
            TextFormatFlags.HorizontalCenter | TextFormatFlags.RightToLeft |
            TextFormatFlags.NoPrefix;
        if (e.TextDirection == ToolStripTextDirection.Horizontal &&
            (e.TextFormat & notLeading) == 0 &&
            MenuTheme.LeadingMnemonic(e.Text) is { } key)
            TextRenderer.DrawText(e.Graphics, key, e.TextFont, e.TextRectangle,
                colors.Key, e.TextFormat);
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        var colors = e.Item is { } item
            ? MenuTheme.Item(item.Enabled, IsSelected(item), IsDropDown(item.Owner))
            : MenuTheme.Item(enabled: true, selected: false);
        DrawArrow(e.Graphics, e.ArrowRectangle, e.Direction switch
        {
            ArrowDirection.Up => MenuArrow.Up,
            ArrowDirection.Down => MenuArrow.Down,
            ArrowDirection.Left => MenuArrow.Left,
            _ => MenuArrow.Right,
        }, colors.Arrow);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        var bounds = new Rectangle(Point.Empty, e.Item.Size);
        Fill(e.Graphics, bounds, MenuTheme.BackgroundFor(IsDropDown(e.ToolStrip)));
        if (bounds.Width <= 0 || bounds.Height <= 0) return;
        using var pen = new Pen(MenuTheme.Separator);
        if (e.Vertical)
            e.Graphics.DrawLine(pen, bounds.Width / 2, 3,
                bounds.Width / 2, Math.Max(3, bounds.Height - 4));
        else
            e.Graphics.DrawLine(pen, 4, bounds.Height / 2,
                Math.Max(4, bounds.Width - 5), bounds.Height / 2);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        var colors = Colors(e);
        Fill(e.Graphics, e.ImageRectangle, colors.Background);
        var r = e.ImageRectangle;
        if (r.Width < 5 || r.Height < 5) return;
        using var pen = new Pen(colors.Arrow, Math.Max(1.5f, r.Height / 8f));
        e.Graphics.DrawLines(pen, new[]
        {
            new Point(r.Left + r.Width / 6, r.Top + r.Height / 2),
            new Point(r.Left + r.Width * 2 / 5, r.Bottom - r.Height / 5),
            new Point(r.Right - r.Width / 8, r.Top + r.Height / 6),
        });
    }

    protected override void OnRenderGrip(ToolStripGripRenderEventArgs e)
    {
        Fill(e.Graphics, e.GripBounds, MenuTheme.BarBackground);
        using var brush = new SolidBrush(MenuTheme.Separator);
        var r = e.GripBounds;
        for (var y = r.Top + 4; y < r.Bottom - 2; y += 5)
            e.Graphics.FillRectangle(brush, r.Left + r.Width / 2 - 1, y, 2, 2);
    }

    protected override void OnRenderStatusStripSizingGrip(ToolStripRenderEventArgs e)
    {
        Fill(e.Graphics, e.AffectedBounds, MenuTheme.BarBackground);
        using var pen = new Pen(MenuTheme.Separator);
        var r = e.AffectedBounds;
        for (var i = 4; i < Math.Min(r.Width, r.Height); i += 4)
            e.Graphics.DrawLine(pen, r.Right - i, r.Bottom - 2, r.Right - 2, r.Bottom - i);
    }

    protected override void OnRenderToolStripPanelBackground(ToolStripPanelRenderEventArgs e)
    {
        Fill(e.Graphics, e.ToolStripPanel.ClientRectangle, MenuTheme.BarBackground);
        e.Handled = true;
    }

    protected override void OnRenderToolStripContentPanelBackground(
        ToolStripContentPanelRenderEventArgs e)
    {
        Fill(e.Graphics, e.ToolStripContentPanel.ClientRectangle, MenuTheme.Background);
        e.Handled = true;
    }
}
