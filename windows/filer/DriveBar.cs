namespace REMUJP;

/// <summary>
/// 左端のドライブバー。主画面と行き先ピッカーで同じものを使う。
///
/// 幅は固定しない。ドライブ文字を太字で実測し、実際に取れた種別
/// アイコンの大きさと合わせて、枠と小さい余白だけの必要最小限に詰める
/// （計算は DriveBarRules）。標準ボタンだと中身の周りの決まった余白が
/// 残るので、一覧と同じく自前で描く。縦スクロールバーが出る時だけ
/// その幅を足し、入るようになれば一覧へ返す。
///
/// 今表示しているドライブは、一覧の選択行と同じ暗い青に、太い水色の枠と
/// 太字。色だけでなく枠の太さと字でも分かる。UNCではどれも現在にしない。
/// ドライブ文字と GetDriveType の種別だけ見て、準備できているかも
/// 空き容量も聞かないのは今までどおり。
/// </summary>
internal sealed class DriveBarControl : FlowLayoutPanel
{
    private readonly List<DriveButton> _buttons = new();
    private readonly Font _normal = Theme.Mono(11f);
    private readonly Font _bold;
    private DriveBarRules.Metrics? _metrics;
    private string? _currentPath;
    private bool _fitting;

    public event Action<string>? DriveClicked;

    public DriveBarControl()
    {
        _bold = new Font(_normal, FontStyle.Bold);
        Dock = DockStyle.Left;
        BackColor = Theme.BarBack;
        FlowDirection = FlowDirection.TopDown;
        WrapContents = false;
        AutoScroll = true;
        RightToLeft = RightToLeft.No;
        Margin = new Padding(0);
        Padding = new Padding(0);
        TabStop = false;
        DpiChangedAfterParent += (_, _) => Fit();
    }

    /// <summary>ドライブ文字だけ並べる。押された1台だけを後で確かめる。</summary>
    public void Populate()
    {
        foreach (var old in _buttons) { Controls.Remove(old); old.Dispose(); }
        _buttons.Clear();
        string[] drives;
        try { drives = Environment.GetLogicalDrives(); }
        catch { drives = Array.Empty<string>(); }
        foreach (var drive in drives)
        {
            var button = new DriveButton(this, drive);
            _buttons.Add(button);
            Controls.Add(button);
        }
        Fit();
        ApplyCurrent();
    }

    /// <summary>
    /// 今表示している場所。移動のたびにラベル更新から呼ばれるので、
    /// ジャンプ・H・数字・L・親移動・クリックのどれでも追従する。
    /// </summary>
    public void SetCurrentPath(string? path)
    {
        if (string.Equals(_currentPath, path, StringComparison.Ordinal)) return;
        _currentPath = path;
        ApplyCurrent();
    }

    private void ApplyCurrent()
    {
        foreach (var button in _buttons)
            button.IsCurrent = DriveBarRules.IsCurrent(button.Root, _currentPath);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        Fit(); // 高さでスクロールバーの要る／要らないが変わる
    }

    private void Fit()
    {
        if (_fitting) return;
        if (_buttons.Count == 0) { if (Width != 0) Width = 0; return; }
        _fitting = true;
        try
        {
            const TextFormatFlags flags =
                TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;
            var text = _buttons
                .Select(b => TextRenderer.MeasureText(b.Label, _bold, Size.Empty, flags))
                .Aggregate(Size.Empty, (a, b) =>
                    new Size(Math.Max(a.Width, b.Width), Math.Max(a.Height, b.Height)));
            var iconW = _buttons.Max(b => b.Icon?.Width ?? 0);
            var iconH = _buttons.Max(b => b.Icon?.Height ?? 0);
            var plain = DriveBarRules.Layout(DeviceDpi, text.Width, text.Height,
                iconW, iconH);
            var metrics = DriveBarRules.NeedsScrollbar(_buttons.Count, plain, Height)
                ? DriveBarRules.Layout(DeviceDpi, text.Width, text.Height, iconW, iconH,
                    SystemInformation.VerticalScrollBarWidth)
                : plain;
            _metrics = metrics;
            foreach (var button in _buttons)
            {
                button.Size = new Size(metrics.ButtonWidth, metrics.ButtonHeight);
                button.Margin = new Padding(metrics.SideMargin, metrics.VerticalMargin,
                    metrics.SideMargin, metrics.VerticalMargin);
                button.Invalidate();
            }
            if (Width != metrics.BarWidth) Width = metrics.BarWidth;
        }
        finally { _fitting = false; }
    }

    private sealed class DriveButton : Control
    {
        private readonly DriveBarControl _bar;
        private bool _current;
        private bool _hover;
        private bool _pressed;

        public string Root { get; }
        public string Label { get; }
        public Image? Icon { get; }

        public bool IsCurrent
        {
            get => _current;
            set { if (_current != value) { _current = value; Invalidate(); } }
        }

        public DriveButton(DriveBarControl bar, string root)
        {
            _bar = bar;
            Root = root;
            Label = root.TrimEnd('\\');
            Icon = ShellIcons.Drive(root); // 種別だけ。実物は探らない
            DoubleBuffered = true;
            TabStop = false;
            ImeMode = ImeMode.Disable;
            AccessibleRole = AccessibleRole.PushButton;
            AccessibleName = Label;
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            _hover = true;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hover = false;
            _pressed = false;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left) { _pressed = true; Invalidate(); }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            var clicked = _pressed && e.Button == MouseButtons.Left &&
                          ClientRectangle.Contains(e.Location);
            _pressed = false;
            Invalidate();
            if (clicked) _bar.DriveClicked?.Invoke(Root);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var m = _bar._metrics;
            var back = _current
                ? _pressed ? Color.FromArgb(28, 28, 70)
                    : _hover ? Color.FromArgb(52, 52, 112) : MenuTheme.SelectedBackground
                : _pressed ? Color.FromArgb(30, 30, 30)
                    : _hover ? Color.FromArgb(62, 62, 62) : Theme.BarBack;
            g.Clear(back);
            if (m is null) return;

            if (Icon is { } icon)
            {
                try
                {
                    g.DrawImage(icon, new Rectangle(
                        m.IconX + (m.IconSlot - icon.Width) / 2,
                        (Height - icon.Height) / 2, icon.Width, icon.Height));
                }
                catch { /* 絵が描けなくても文字のボタンとして動く */ }
            }
            TextRenderer.DrawText(g, Label, _current ? _bar._bold : _bar._normal,
                new Rectangle(m.TextX, 0, m.TextWidth, Height), Theme.Fore,
                TextFormatFlags.NoPadding | TextFormatFlags.SingleLine |
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter);

            // 現在は太い水色、それ以外は細い灰色。寸法は太い方で取ってある。
            var thickness = _current ? m.CurrentBorder : m.Border;
            using var pen = new Pen(_current ? Theme.Dir : Theme.Gray, thickness);
            var inset = thickness / 2f;
            g.DrawRectangle(pen, inset, inset,
                Width - thickness, Height - thickness);
        }
    }
}
