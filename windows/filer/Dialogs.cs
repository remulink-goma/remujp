using System.Runtime.InteropServices;

namespace REMUJP;

internal static class Theme
{
    // メニューと本体で、黒・文字・カーソルの色がずれないよう1か所から取る。
    public static readonly Color Back = MenuTheme.Background;
    public static readonly Color Fore = MenuTheme.Foreground;
    public static readonly Color Dir = MenuTheme.Accent;
    public static readonly Color Exec = MenuTheme.Key;
    public static readonly Color Mark = MenuTheme.Key;
    public static readonly Color Hidden = ListTheme.Hidden;
    public static readonly Color System = ListTheme.System;
    public static readonly Color ReadOnly = ListTheme.ReadOnly;
    public static readonly Color Gray = MenuTheme.Disabled;
    // 一覧のカーソルはZero実機の実測どおり、シアン (0,255,255) の面に
    // 黒文字。メニューの選択色（紺）と兼用していたため薄暗く沈んでいた。
    public static readonly Color CursorBack = Color.FromArgb(0, 255, 255);
    public static readonly Color CursorFore = Color.Black;
    public static readonly Color BarBack = MenuTheme.BarBackground;

    private static Icon? _appIcon;
    private static bool _appIconTried;

    /// <summary>exeへ埋め込んだ専用アイコン。窓とタスクバーにも同じ絵を使う。</summary>
    public static Icon? AppIcon
    {
        get
        {
            if (!_appIconTried)
            {
                _appIconTried = true;
                try { _appIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
                catch { _appIcon = null; }
            }
            return _appIcon;
        }
    }

    public static void ApplyIcon(Form form)
    {
        if (AppIcon is { } icon) form.Icon = icon;
    }

    public static Font Mono(float size = 12f)
    {
        // 日本語は今までどおり。他の言語は豆腐にならないWindows標準へ。
        // 等幅にこだわるより、読めることを先にする。
        var names = L.CurrentCode switch
        {
            "ja" => new[] { "ＭＳ ゴシック", "MS Gothic", "Consolas" },
            "ko" => new[] { "Malgun Gothic", "GulimChe", "Segoe UI" },
            "zh" => new[] { "Microsoft YaHei UI", "NSimSun", "Segoe UI" },
            "hi" => new[] { "Nirmala UI", "Mangal", "Segoe UI" },
            "ar" => new[] { "Segoe UI", "Tahoma" },
            _ => new[] { "Consolas", "Segoe UI" },
        };
        foreach (var name in names)
        {
            try
            {
                var f = new Font(name, size);
                if (string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase)) return f;
                f.Dispose();
            }
            catch { }
        }
        return new Font(FontFamily.GenericMonospace, size);
    }

    /// <summary>翻訳が長くてもボタンの文字が切れない幅。</summary>
    public static int ButtonWidth(string text, int minimum) =>
        Math.Max(minimum, TextRenderer.MeasureText(text, Mono(11f)).Width + 36);

    /// <summary>
    /// アラビア語のUI文言は右から左。配置自体は反転させないので、
    /// パスとファイル一覧の順序（そちらは明示的に左から右）は壊れない。
    /// </summary>
    public static void ApplyLanguage(Form form)
    {
        form.RightToLeft = L.IsRightToLeft ? RightToLeft.Yes : RightToLeft.No;
        form.RightToLeftLayout = false;
    }

    public static Form DarkForm(string title, int w, int h)
    {
        // 日本語の寸法は今までどおり。長い翻訳の言語だけ少し広げる。
        if (L.CurrentCode != "ja")
        {
            w = Math.Min(1400, (int)(w * 1.2));
            h = (int)(h * 1.08);
        }
        var form = new Form
        {
        Text = title,
        BackColor = Back,
        ForeColor = Fore,
        Font = Mono(11f),
        Width = w,
        Height = h,
        StartPosition = FormStartPosition.CenterParent,
        MinimizeBox = false,
        MaximizeBox = false,
        ShowInTaskbar = false,
        KeyPreview = true,
        };
        ApplyLanguage(form);
        ApplyIcon(form);
        return form;
    }

    /// <summary>
    /// 操作中の確認窓を、親の中央ではなく次の段として少しずらして重ねる。
    /// 画面端と作業領域への収め直しは、テストできる配置計算へ任せる。
    /// 場所が取れなくても、DarkFormの親中央のまま確認自体は出す。
    /// </summary>
    public static void PlaceNested(Form form, IWin32Window owner)
    {
        try
        {
            if (owner is not Form parent || parent.IsDisposed) return;
            var screens = Screen.AllScreens
                .OrderByDescending(s => s.Primary)
                .Select(s => new WindowRect(s.WorkingArea.X, s.WorkingArea.Y,
                    s.WorkingArea.Width, s.WorkingArea.Height))
                .ToArray();
            var bounds = parent.WindowState == FormWindowState.Minimized
                ? parent.RestoreBounds : parent.Bounds;
            var placed = NestedWindowPlacement.Place(
                new WindowRect(bounds.X, bounds.Y, bounds.Width, bounds.Height),
                form.Width, form.Height, screens);
            form.StartPosition = FormStartPosition.Manual;
            form.Bounds = new Rectangle(placed.X, placed.Y, placed.Width, placed.Height);
        }
        catch { /* 配置だけで確認を止めない */ }
    }
}

/// <summary>
/// ダイアログの表示位置を覚える共通部品。本人の原則（2026-12-19）:
/// 「窓は全部覚えてほしい」。主窓・行き先選択窓・検索結果窓に続き、
/// 残りの窓とダイアログも全部、1窓1ファイル（window-*.txt）で
/// 前回の場所へ出す。拡縮できる窓（Sizable）は大きさも、固定
/// ダイアログは位置だけを覚える。保存が無い初回は今までどおり
/// （親の中央、または PlaceNested の段重ね）。読めない・書けない
/// 場合も、その窓の操作自体は止めない。
///
/// 復元は Attach の時点で即行い、出る前から場所を決める。保存は
/// 実際に表示された後の通常時の矩形だけを、閉じる時に1回書く
/// （出なかった窓の (0,0) を保存して次回を壊さないため）。
/// </summary>
internal static class WindowMemory
{
    public static void Attach(Form form, string fileName,
        bool rememberSize, string? baseDir = null)
    {
        var dir = baseDir ?? AppContext.BaseDirectory;
        try
        {
            var screens = Screen.AllScreens
                .OrderByDescending(s => s.Primary)
                .Select(s => new WindowRect(s.WorkingArea.X, s.WorkingArea.Y,
                    s.WorkingArea.Width, s.WorkingArea.Height))
                .ToArray();
            if (WindowStateFile.Load(dir, fileName, screens) is { } saved)
            {
                form.StartPosition = FormStartPosition.Manual;
                if (rememberSize)
                    form.Bounds = new Rectangle(saved.X, saved.Y,
                        saved.Width, saved.Height);
                else
                    form.Location = new Point(saved.X, saved.Y);
            }
        }
        catch { /* 場所が読めなくても既定の場所で出す */ }

        var normal = new NormalWindowBounds();
        var shown = false;
        void Observe()
        {
            if (!shown) return; // 初期配置の途中の座標は覚えない
            normal.Observe(
                new WindowRect(form.Bounds.X, form.Bounds.Y,
                    form.Bounds.Width, form.Bounds.Height),
                form.WindowState == FormWindowState.Normal);
        }
        form.Shown += (_, _) => { shown = true; Observe(); };
        form.LocationChanged += (_, _) => Observe();
        form.SizeChanged += (_, _) => Observe();
        form.FormClosed += (_, _) =>
        {
            Observe();
            if (normal.Current is { } bounds)
                WindowStateFile.Save(dir, fileName, bounds);
        };
    }
}

/// <summary>
/// F1のキー一覧。Windows標準のメッセージボックスは文字が小さいので、
/// 本体（12pt）より大きい14ptの、黒いREMUJP自身の窓で出す。
/// 主窓と行き先選択窓で同じものを使う。大きさは毎回測るが、
/// 表示位置だけは他の窓と同じく前回を覚える（2026-12-19の原則）。
///
/// 上のCtrl／Shiftチェックで、その状態のキーだけを出す（4状態）。
/// Altは数が少ないのでチェックを増やさず、両方オフ側にAlt+…と
/// 明記する。最初からスクロールする設計で、全部を一画面に無理に
/// 収めない。窓は今の言語の一覧を測った無理のない大きさで開き、
/// 親のいるモニターの作業領域は超えず、チェックのたびに大きさは
/// 変えない。入り切らない分は文字を小さくせず縦横スクロール。
/// 測るのは親のDPIの描画先で、大きさへの換算は1回だけなので、
/// Windowsの拡大と二重には掛からない。
/// </summary>
internal static class KeyListDialog
{
    public static void Show(IWin32Window owner)
    {
        // 4状態とも先に読み、窓の大きさは開く時に1回だけ決める。
        var states = KeyListRules.StringKeys.ToDictionary(k => k,
            k => KeyListRules.Display(L.T(k), L.T("keysNone"))
                .Replace("\r\n", "\n").TrimEnd('\n').Split('\n'));
        var control = owner as Control;
        using var font = Theme.Mono(14f);

        var flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
            TextFormatFlags.SingleLine |
            (L.IsRightToLeft ? TextFormatFlags.RightToLeft : 0);
        int contentWidth = 0, lineHeight = 0;
        using (var graphics = control?.CreateGraphics())
        {
            foreach (var line in states.Values.SelectMany(x => x))
            {
                var text = line.Length == 0 ? " " : line;
                var size = graphics is null
                    ? TextRenderer.MeasureText(text, font, Size.Empty, flags)
                    : TextRenderer.MeasureText(graphics, text, font,
                        Size.Empty, flags);
                contentWidth = Math.Max(contentWidth, size.Width);
                lineHeight = Math.Max(lineHeight, size.Height);
            }
        }

        using var form = new Form
        {
            Text = L.T("keysTitle"),
            BackColor = Theme.Back,
            ForeColor = Theme.Fore,
            Font = font,
            Padding = new Padding(12),
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            ShowInTaskbar = false,
            KeyPreview = true,
            ImeMode = ImeMode.Disable,
        };
        Theme.ApplyLanguage(form); // アラビア語は右から左のまま
        Theme.ApplyIcon(form);

        var box = new TextBox
        {
            Dock = DockStyle.Fill, Multiline = true, ReadOnly = true,
            ScrollBars = ScrollBars.Both,
            // キーと説明の並びを崩さない。長い行は横スクロール。
            WordWrap = false,
            BackColor = Theme.Back, ForeColor = Theme.Fore,
            BorderStyle = BorderStyle.None, Font = font,
            ImeMode = ImeMode.Disable,
            TabIndex = 0,
            Text = string.Join("\r\n", states["keysPlain"]),
        };

        // Ctrl／Shiftの入り切り。手本と同じ下線文字（Alt+C／Alt+S）
        // と、Tabで移ってSpace。独自のキーは増やさない。
        var header = new FlowLayoutPanel
        {
            Dock = DockStyle.Top, BackColor = Theme.Back,
            Margin = new Padding(0), Padding = new Padding(0, 0, 0, 8),
        };
        CheckBox MakeCheck(string text, int tab) => new()
        {
            Text = text, AutoSize = true, TabIndex = tab,
            BackColor = Theme.Back, ForeColor = Theme.Fore, Font = font,
            Margin = new Padding(0, 0, 28, 0),
        };
        var ctrlCheck = MakeCheck("&Ctrl", 1);
        var shiftCheck = MakeCheck("&Shift", 2);
        header.Controls.Add(ctrlCheck);
        header.Controls.Add(shiftCheck);
        header.Height = lineHeight + 16;
        void ShowState()
        {
            // 中身だけ替える。窓の大きさは跳ねさせない。
            box.Text = string.Join("\r\n", states[
                KeyListRules.StringKey(ctrlCheck.Checked, shiftCheck.Checked)]);
            box.Select(0, 0);
        }
        ctrlCheck.CheckedChanged += (_, _) => ShowState();
        shiftCheck.CheckedChanged += (_, _) => ShowState();
        var ok = new Button
        {
            Text = L.T("ok"), Dock = DockStyle.Bottom, Height = 40,
            TabIndex = 3, BackColor = Theme.BarBack, ForeColor = Theme.Fore,
            FlatStyle = FlatStyle.Flat, Font = Theme.Mono(11f),
        };
        ok.Click += (_, _) => form.Close();
        form.Controls.Add(box);
        form.Controls.Add(ok);
        form.Controls.Add(header);

        try
        {
            // 中身＋余白＋スクロールバー＋テキスト部品の内側の隙間。
            // 大画面で不要なスクロールが出ないよう、バーも先に数える。
            form.ClientSize = new Size(
                contentWidth + form.Padding.Horizontal +
                    SystemInformation.VerticalScrollBarWidth + 8,
                lineHeight * Math.Min(28, states.Values.Max(x => x.Length)) + ok.Height +
                    header.Height + form.Padding.Vertical +
                    SystemInformation.HorizontalScrollBarHeight + 8);
            var area = (control is null
                ? Screen.FromHandle(owner.Handle)
                : Screen.FromControl(control)).WorkingArea;
            var bounds = control is Form parent
                ? parent.WindowState == FormWindowState.Minimized
                    ? parent.RestoreBounds : parent.Bounds
                : control?.Bounds ?? area;
            var placed = KeyListWindow.Place(form.Width, form.Height,
                new WindowRect(bounds.X, bounds.Y, bounds.Width, bounds.Height),
                new WindowRect(area.X, area.Y, area.Width, area.Height));
            form.StartPosition = FormStartPosition.Manual;
            form.Bounds = new Rectangle(
                placed.X, placed.Y, placed.Width, placed.Height);
        }
        catch { /* 大きさが決められなくても、親中央で一覧自体は出す */ }
        // 大きさは測った値のまま、場所だけ前回を覚える（全部の窓の原則）。
        WindowMemory.Attach(form, "window-keys.txt", rememberSize: false);

        form.KeyDown += (_, e) =>
        {
            if (e.Alt || e.Control) return; // Ctrl+Home等は標準のまま
            if (e.KeyCode is Keys.Escape or Keys.Enter or Keys.Q or Keys.F1)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                form.Close();
            }
            // Enterはチェックの上でも閉じる（入り切りはSpace）。
            // 矢印／PgUp／PgDn／Home／Endはテキスト部品の標準に任せる。
        };
        form.Shown += (_, _) => { box.Focus(); box.Select(0, 0); };
        form.ShowDialog(owner);
    }
}

internal static class TextPrompt
{
    public static string? Show(IWin32Window owner, string title, string label,
        string initial = "", int? initialSelectionLength = null)
    {
        using var form = Theme.DarkForm(title, 720, 150);
        WindowMemory.Attach(form, "window-text.txt", rememberSize: true);
        var caption = new Label
        {
            Text = label, Dock = DockStyle.Top, Height = 34,
            ForeColor = Theme.Fore, Padding = new Padding(10, 8, 10, 0),
        };
        var box = new TextBox
        {
            Text = initial, Dock = DockStyle.Top, BackColor = Color.FromArgb(25, 25, 25),
            ForeColor = Theme.Fore, Font = Theme.Mono(12f), BorderStyle = BorderStyle.FixedSingle,
        };
        var hint = new Label
        {
            Text = L.T("enterConfirmEscCancel"), Dock = DockStyle.Fill,
            ForeColor = Theme.Gray, Padding = new Padding(10, 8, 10, 0),
        };
        form.ImeMode = ImeMode.NoControl; // 文字入力は日本語のまま
        box.ImeMode = ImeMode.NoControl;
        form.Controls.Add(hint);
        form.Controls.Add(box);
        form.Controls.Add(caption);
        form.AcceptButton = null;
        form.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { form.DialogResult = DialogResult.OK; e.Handled = true; }
            else if (e.KeyCode == Keys.Escape) { form.DialogResult = DialogResult.Cancel; e.Handled = true; }
        };
        form.Shown += (_, _) =>
        {
            // フォーカスの後で選ぶ。名前変更で拡張子の前だけを
            // 選ぶ時も、全選択へ戻らない。
            box.Focus();
            box.Select(0, Math.Clamp(
                initialSelectionLength ?? box.TextLength, 0, box.TextLength));
        };
        return form.ShowDialog(owner) == DialogResult.OK ? box.Text : null;
    }
}


/// <summary>
/// 更新日時の入力窓。手本（Pyxis 6.0iをエミュレーターで実見、
/// 2026-12-17）と同じ考え方で、年月日時分秒＋ミリ秒の分かれた欄に
/// 初期値を入れておき、Tabで移ると全選択になるので直したい欄だけ
/// 打てる。自動送りも矢印の増減も手本に無いので付けない。開いた
/// 直後から年欄が選ばれている所と、不正なら閉じずにその欄へ戻る
/// 所だけ手本より一手減らす。対象は更新日時だけで、作成・参照の
/// 行は足さない。複数では最初の対象の日時が出て、全員を窓の日時へ
/// 揃える（手本と同じ）。
/// </summary>
internal static class TimestampPrompt
{
    public static DateTime? Show(
        IWin32Window owner, IReadOnlyList<FileEntry> items)
    {
        var initial = items[0].Modified == DateTime.MinValue
            ? DateTime.Now : items[0].Modified;
        using var form = Theme.DarkForm(L.T("changeTimestamp"), 720, 285);
        WindowMemory.Attach(form, "window-timestamp.txt", rememberSize: true);
        var caption = new Label
        {
            Text = items.Count == 1
                ? L.F("timestampSingle", items[0].Name)
                : L.F("timestampMultiple", items.Count),
            Dock = DockStyle.Fill, ForeColor = Theme.Fore,
            Padding = new Padding(10, 8, 10, 0), AutoEllipsis = true,
        };
        var fieldsPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, BackColor = Theme.Back,
            Margin = new Padding(0), Padding = new Padding(10, 4, 0, 0),
            RightToLeft = RightToLeft.No, // 日時の並びは左から右
            WrapContents = false,
        };
        var labels = L.T("timestampFields").Split('|');
        var widths = new[] { 78, 54, 54, 54, 54, 54, 66 };
        var separators = new[] { "-", "-", "  ", ":", ":", "." };
        var boxes = new TextBox[7];
        for (var i = 0; i < 7; i++)
        {
            var box = boxes[i] = new TextBox
            {
                Width = widths[i], TabIndex = i,
                MaxLength = i == 0 ? 4 : i == 6 ? 3 : 2,
                TextAlign = HorizontalAlignment.Center,
                BackColor = Color.FromArgb(25, 25, 25),
                ForeColor = Theme.Fore, Font = Theme.Mono(14f),
                BorderStyle = BorderStyle.FixedSingle,
                ImeMode = ImeMode.Disable, Margin = new Padding(0),
            };
            // Tabで移った先は全選択。打てばその欄だけ置き換わる。
            box.Enter += (_, _) => box.SelectAll();
            var column = new FlowLayoutPanel
            {
                FlowDirection = FlowDirection.TopDown, AutoSize = true,
                BackColor = Theme.Back, Margin = new Padding(0),
                Padding = new Padding(0), WrapContents = false,
            };
            column.Controls.Add(box);
            column.Controls.Add(new Label
            {
                Text = i < labels.Length ? labels[i] : "",
                Width = widths[i], TextAlign = ContentAlignment.MiddleCenter,
                ForeColor = Theme.Gray, Font = Theme.Mono(10f),
                Margin = new Padding(0, 3, 0, 0),
            });
            fieldsPanel.Controls.Add(column);
            if (i < 6) fieldsPanel.Controls.Add(new Label
            {
                Text = separators[i], AutoSize = true,
                ForeColor = Theme.Fore, Font = Theme.Mono(14f),
                Margin = new Padding(3, 6, 3, 0),
            });
        }
        void Fill(DateTime value)
        {
            var parts = FileTimestamp.Fields(value);
            for (var i = 0; i < 7; i++) boxes[i].Text = parts[i];
        }
        Fill(initial);
        var hint = new Label
        {
            Text = L.T("timestampHint"), Dock = DockStyle.Fill,
            ForeColor = Theme.Gray, Padding = new Padding(10, 7, 10, 0),
        };
        var error = new Label
        {
            Dock = DockStyle.Fill, ForeColor = Theme.Mark,
            Padding = new Padding(10, 5, 10, 0), AutoEllipsis = true,
        };
        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, BackColor = Theme.Back,
            Margin = new Padding(0), Padding = new Padding(4, 4, 0, 0),
        };
        Button Make(string text, Action act)
        {
            var button = new Button
            {
                Text = text, Width = Theme.ButtonWidth(text, 150), Height = 38,
                BackColor = Theme.BarBack, ForeColor = Theme.Fore,
                FlatStyle = FlatStyle.Flat, Font = Theme.Mono(11f),
                Margin = new Padding(6, 4, 0, 4),
            };
            button.Click += (_, _) => act();
            buttons.Controls.Add(button);
            return button;
        }

        DateTime? result = null;
        void Confirm()
        {
            if (!FileTimestamp.TryAssemble(
                    boxes.Select(x => (string?)x.Text).ToArray(),
                    out var value, out var bad))
            {
                error.Text = L.T("timestampInvalid");
                boxes[bad].Focus();
                boxes[bad].SelectAll();
                return;
            }
            result = value;
            form.DialogResult = DialogResult.OK;
        }
        Make(L.T("timestampNow"), () =>
        {
            Fill(DateTime.Now);
            error.Text = "";
            boxes[0].Focus();
            boxes[0].SelectAll();
        });
        Make(L.T("ok"), Confirm);
        Make(L.T("cancel"), () => form.DialogResult = DialogResult.Cancel);

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5,
            BackColor = Theme.Back, Margin = new Padding(0),
            Padding = new Padding(0),
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (var height in new[] { 42, 78, 42, 34, 58 })
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
        layout.Controls.Add(caption, 0, 0);
        layout.Controls.Add(fieldsPanel, 0, 1);
        layout.Controls.Add(hint, 0, 2);
        layout.Controls.Add(error, 0, 3);
        layout.Controls.Add(buttons, 0, 4);
        form.Controls.Add(layout);
        form.AcceptButton = null;
        form.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                Confirm();
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
            else if (e.KeyCode == Keys.Escape)
            {
                form.DialogResult = DialogResult.Cancel;
                e.Handled = true;
            }
        };
        form.Shown += (_, _) => { boxes[0].Focus(); boxes[0].SelectAll(); };
        return form.ShowDialog(owner) == DialogResult.OK ? result : null;
    }
}

/// <summary>
/// 履歴のある文字入力（H／Y／Fで共通）。上に入力欄、下に新しい順の履歴。
///
/// 書いてEnterでも、下キーで履歴へ入って上下で選び、そのままEnterでもよい。
/// 一番新しい履歴から上へ戻ると、書いていた文字に戻る。呼び出した履歴を
/// 書き換えることもできる。入力欄からフォーカスを離さないので、
/// 選ぶ途中でそのまま書き足せる。IMEは切らない（変換中のキーはIME側が
/// 受け取るので、候補選択の上下や確定のEnterをここで横取りしない）。
/// </summary>
internal static class HistoryPrompt
{
    public sealed record OptionResult(string Text, bool Checked);

    public static string? Show(IWin32Window owner, string title, string label,
        string initial, IReadOnlyList<string> history,
        string? hintText = null, bool buttons = false)
        => ShowCore(owner, title, label, initial, history, hintText, buttons,
            null, false)?.Text;

    /// <summary>チェックボックス付き（Yのマスク入力で使う）。</summary>
    public static OptionResult? ShowWithCheck(IWin32Window owner, string title,
        string label, string initial, IReadOnlyList<string> history,
        string checkText, bool checkInitial)
        => ShowCore(owner, title, label, initial, history, null, false,
            checkText, checkInitial);

    private static OptionResult? ShowCore(IWin32Window owner, string title,
        string label, string initial, IReadOnlyList<string> history,
        string? hintText, bool buttons, string? checkText, bool checkInitial)
    {
        using var form = Theme.DarkForm(title, 820, checkText is null ? 500 : 540);
        WindowMemory.Attach(form, "window-history.txt", rememberSize: true);
        var caption = new Label
        {
            Text = label, Dock = DockStyle.Fill,
            ForeColor = Theme.Fore, Padding = new Padding(10, 8, 10, 0),
        };
        var box = new TextBox
        {
            Text = initial, Dock = DockStyle.Fill, BackColor = Color.FromArgb(25, 25, 25),
            ForeColor = Theme.Fore, Font = Theme.Mono(12f), BorderStyle = BorderStyle.FixedSingle,
        };
        CheckBox? check = checkText is null ? null : new CheckBox
        {
            Text = checkText, Checked = checkInitial, Dock = DockStyle.Fill,
            ForeColor = Theme.Fore, Font = Theme.Mono(12f),
            Padding = new Padding(10, 4, 10, 0), TabStop = true,
        };
        var historyCaption = new Label
        {
            Text = history.Count == 0 ? L.T("historyNone") : L.T("historyNewest"),
            Dock = DockStyle.Fill, ForeColor = Theme.Gray,
            Padding = new Padding(10, 8, 10, 0),
        };
        var list = new ListBox
        {
            Dock = DockStyle.Fill, BackColor = Theme.Back, ForeColor = Theme.Fore,
            Font = Theme.Mono(12f), BorderStyle = BorderStyle.None,
            IntegralHeight = false, HorizontalScrollbar = true, TabStop = false,
        };
        foreach (var item in history) list.Items.Add(item);
        list.SelectedIndex = -1;
        var hint = new Label
        {
            Text = hintText ?? L.T("historyHint"),
            Dock = DockStyle.Fill,
            // 行き先入力のように、知らないと使えない操作を書く時は
            // 小さい注記にせず、通常の文字色ではっきり出す。
            ForeColor = hintText is null ? Theme.Gray : Theme.Fore,
            Font = Theme.Mono(12f),
            Padding = new Padding(10, 8, 10, 0),
        };

        var hasCheck = check is not null;
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1,
            RowCount = (buttons ? 6 : 5) + (hasCheck ? 1 : 0),
            BackColor = Theme.Back, Margin = new Padding(0), Padding = new Padding(0),
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        if (hasCheck) layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        if (buttons) layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
        var row = 0;
        layout.Controls.Add(caption, 0, row++);
        layout.Controls.Add(box, 0, row++);
        if (check is not null) layout.Controls.Add(check, 0, row++);
        layout.Controls.Add(historyCaption, 0, row++);
        layout.Controls.Add(list, 0, row++);
        layout.Controls.Add(hint, 0, row++);
        if (buttons)
        {
            // マウス用にも置くが、既定ボタンにはしない。入力欄のEnterは
            // 下のKeyDownだけが受け、空欄Enterをボタンに奪われない。
            Button Make(string text, DialogResult result)
            {
                var b = new Button
                {
                    Text = text, Width = Theme.ButtonWidth(text, 170), Height = 38, TabStop = false,
                    BackColor = Theme.BarBack, ForeColor = Theme.Fore,
                    FlatStyle = FlatStyle.Flat, Font = Theme.Mono(11f),
                    Margin = new Padding(10, 6, 0, 6),
                };
                b.Click += (_, _) => form.DialogResult = result;
                return b;
            }
            var buttonBar = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill, BackColor = Theme.Back,
                Margin = new Padding(0), Padding = new Padding(0),
            };
            buttonBar.Controls.Add(Make(L.T("ok"), DialogResult.OK));
            buttonBar.Controls.Add(Make(L.T("cancel"), DialogResult.Cancel));
            layout.Controls.Add(buttonBar, 0, row);
        }
        form.Controls.Add(layout);

        form.ImeMode = ImeMode.NoControl; // 文字入力は日本語のまま
        box.ImeMode = ImeMode.NoControl;
        form.AcceptButton = null;

        var cursor = new HistoryCursor(history, initial);
        var setting = false;
        void Put(string text)
        {
            setting = true;
            try
            {
                box.Text = text;
                list.SelectedIndex = cursor.Index;
            }
            finally { setting = false; }
            box.Focus();
            box.SelectionStart = box.TextLength;
            box.SelectionLength = 0;
        }

        box.TextChanged += (_, _) =>
        {
            if (setting) return;
            // 自分で書き換えたら履歴の選択は外れ、その文字が下書きになる。
            cursor.Edited(box.Text);
            list.SelectedIndex = -1;
        };
        form.KeyDown += (_, e) =>
        {
            // チェックボックスにフォーカスがある時のEnter／Escは決定に
            // しない（Spaceでの切り替えを邪魔しない。F検索窓と同じ）。
            if (check is not null && check.Focused) return;
            switch (e.KeyCode)
            {
                case Keys.Enter:
                    form.DialogResult = DialogResult.OK;
                    break;
                case Keys.Escape:
                    form.DialogResult = DialogResult.Cancel;
                    break;
                case Keys.Down: Put(cursor.Move(1, box.Text)); break;
                case Keys.Up: Put(cursor.Move(-1, box.Text)); break;
                case Keys.PageDown: Put(cursor.Move(10, box.Text)); break;
                case Keys.PageUp: Put(cursor.Move(-10, box.Text)); break;
                default: return;
            }
            e.Handled = true;
            e.SuppressKeyPress = true;
        };
        list.Click += (_, _) =>
        {
            if (list.SelectedIndex >= 0) Put(cursor.Select(list.SelectedIndex, box.Text));
        };
        list.DoubleClick += (_, _) =>
        {
            if (list.SelectedIndex < 0) return;
            Put(cursor.Select(list.SelectedIndex, box.Text));
            form.DialogResult = DialogResult.OK;
        };
        form.Shown += (_, _) => { box.Focus(); box.SelectAll(); };
        return form.ShowDialog(owner) == DialogResult.OK
            ? new OptionResult(box.Text, check?.Checked ?? false)
            : null;
    }
}

/// <summary>
/// F検索の入力窓。HistoryPrompt と同じ作り（履歴一覧・上下で履歴移動）に、
/// Zeroの検索で確認した2つの選択肢を足したもの。
/// ・フォルダー名も検索対象にする
/// ・前後に「*」を自動で追加
/// 対象範囲の指定は置かない。Fは今のフォルダの下全部が常に範囲
/// （Pyxis／Zeroとも範囲はダイアログでなく置き場所で決まる）。
/// </summary>
internal static class SearchDialog
{
    public sealed record Result(string Text, bool IncludeFolders, bool AutoAsterisk);

    public static Result? Show(IWin32Window owner, string initial,
        IReadOnlyList<string> history, bool includeFolders, bool autoAsterisk)
    {
        using var form = Theme.DarkForm(L.T("search"), 820, 560);
        WindowMemory.Attach(form, "window-search-input.txt", rememberSize: true);
        var caption = new Label
        {
            Text = L.T("searchPatternLabel"), Dock = DockStyle.Fill,
            ForeColor = Theme.Fore, Padding = new Padding(10, 8, 10, 0),
        };
        var box = new TextBox
        {
            Text = initial, Dock = DockStyle.Fill, BackColor = Color.FromArgb(25, 25, 25),
            ForeColor = Theme.Fore, Font = Theme.Mono(12f), BorderStyle = BorderStyle.FixedSingle,
        };
        CheckBox Option(string text, bool on) => new()
        {
            Text = text, Checked = on, Dock = DockStyle.Fill,
            ForeColor = Theme.Fore, Font = Theme.Mono(12f),
            Padding = new Padding(10, 4, 10, 0), TabStop = true,
        };
        var folders = Option(L.T("searchIncludeFolders"), includeFolders);
        var asterisk = Option(L.T("searchAutoAsterisk"), autoAsterisk);
        var historyCaption = new Label
        {
            Text = history.Count == 0 ? L.T("historyNone") : L.T("historyNewest"),
            Dock = DockStyle.Fill, ForeColor = Theme.Gray,
            Padding = new Padding(10, 8, 10, 0),
        };
        var list = new ListBox
        {
            Dock = DockStyle.Fill, BackColor = Theme.Back, ForeColor = Theme.Fore,
            Font = Theme.Mono(12f), BorderStyle = BorderStyle.None,
            IntegralHeight = false, HorizontalScrollbar = true, TabStop = false,
        };
        foreach (var item in history) list.Items.Add(item);
        list.SelectedIndex = -1;

        Button Make(string text, DialogResult result)
        {
            var b = new Button
            {
                Text = text, Width = Theme.ButtonWidth(text, 170), Height = 38, TabStop = false,
                BackColor = Theme.BarBack, ForeColor = Theme.Fore,
                FlatStyle = FlatStyle.Flat, Font = Theme.Mono(11f),
                Margin = new Padding(10, 6, 0, 6),
            };
            b.Click += (_, _) => form.DialogResult = result;
            return b;
        }
        var buttonBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, BackColor = Theme.Back,
            Margin = new Padding(0), Padding = new Padding(0),
        };
        buttonBar.Controls.Add(Make(L.T("ok"), DialogResult.OK));
        buttonBar.Controls.Add(Make(L.T("cancel"), DialogResult.Cancel));

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 7,
            BackColor = Theme.Back, Margin = new Padding(0), Padding = new Padding(0),
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
        layout.Controls.Add(caption, 0, 0);
        layout.Controls.Add(box, 0, 1);
        layout.Controls.Add(folders, 0, 2);
        layout.Controls.Add(asterisk, 0, 3);
        layout.Controls.Add(historyCaption, 0, 4);
        layout.Controls.Add(list, 0, 5);
        layout.Controls.Add(buttonBar, 0, 6);
        form.Controls.Add(layout);

        form.ImeMode = ImeMode.NoControl; // 文字入力は日本語のまま
        box.ImeMode = ImeMode.NoControl;
        form.AcceptButton = null;

        var cursor = new HistoryCursor(history, initial);
        var setting = false;
        void Put(string text)
        {
            setting = true;
            try
            {
                box.Text = text;
                list.SelectedIndex = cursor.Index;
            }
            finally { setting = false; }
            box.Focus();
            box.SelectionStart = box.TextLength;
            box.SelectionLength = 0;
        }

        box.TextChanged += (_, _) =>
        {
            if (setting) return;
            cursor.Edited(box.Text);
            list.SelectedIndex = -1;
        };
        form.KeyDown += (_, e) =>
        {
            // チェックボックスにフォーカスがある時のEnter／Escは決定にしない
            // （Spaceでの切り替えを邪魔しない）。入力欄と一覧だけが対象。
            if (folders.Focused || asterisk.Focused) return;
            switch (e.KeyCode)
            {
                case Keys.Enter:
                    form.DialogResult = DialogResult.OK;
                    break;
                case Keys.Escape:
                    form.DialogResult = DialogResult.Cancel;
                    break;
                case Keys.Down: Put(cursor.Move(1, box.Text)); break;
                case Keys.Up: Put(cursor.Move(-1, box.Text)); break;
                case Keys.PageDown: Put(cursor.Move(10, box.Text)); break;
                case Keys.PageUp: Put(cursor.Move(-10, box.Text)); break;
                default: return;
            }
            e.Handled = true;
            e.SuppressKeyPress = true;
        };
        list.Click += (_, _) =>
        {
            if (list.SelectedIndex >= 0) Put(cursor.Select(list.SelectedIndex, box.Text));
        };
        list.DoubleClick += (_, _) =>
        {
            if (list.SelectedIndex < 0) return;
            Put(cursor.Select(list.SelectedIndex, box.Text));
            form.DialogResult = DialogResult.OK;
        };
        form.Shown += (_, _) => { box.Focus(); box.SelectAll(); };
        return form.ShowDialog(owner) == DialogResult.OK
            ? new Result(box.Text, folders.Checked, asterisk.Checked)
            : null;
    }
}

/// <summary>
/// キー付きメニュー。束のあるジャンプ／ランチャーはWindows標準の
/// 入れ子ポップアップの動きで、親を残したまま子の束を右へ開く。
/// 見た目は既存ファイラーの白地へ合わせず、REMUJPの黒地のまま。
/// 束のない履歴・並べ替え・ドライブは、今までどおりの一覧窓でよい。
/// </summary>
internal static class MenuPicker
{
    /// <summary>
    /// ジャンプ／ランチャーを題名バーのない標準メニューで出す。
    /// 色とフォントだけREMUJPの黒地テーマへ揃え、動きは替えない。
    ///
    /// 上下、右／Enterで束へ、左／Escで一段戻るか閉じる、Enterで決定、
    /// 同じ一文字キーの候補巡回、マウスで辿る動き、画面端で子メニューを
    /// 画面内へ寄せる動きは、全部ContextMenuStripの標準動作に任せる。
    /// 自前で似せると、ここが一番壊れやすい。
    ///
    /// ContextMenuStrip.Show自体はすぐ戻るので、選んだ答えを別に保持し、
    /// メニューが閉じるまでメッセージを回してから返す。モーダルな行き先
    /// ダイアログやピッカーの中でも、呼び出し側は今までどおり選択結果を
    /// その場で受け取れる。メニュー表示中は標準のモーダルメニュー処理が
    /// 外側のクリックやキーを受け持つ。IMEは親メニューでも子メニューでも
    /// 切るので、文字入力欄からAlt+Jで開いても一文字キーが変換へ入らない。
    /// </summary>
    public static MenuDef? ShowNested(
        Control owner, string title, IReadOnlyList<MenuDef> items, Point location)
    {
        if (items.Count == 0 || owner.IsDisposed) return null;

        var nodes = NestedMenu.Build(items);
        MenuDef? result = null;
        var closed = false;

        using var menu = new ContextMenuStrip
        {
            AccessibleName = title,
            AutoClose = true,
            ImeMode = ImeMode.Disable,
        };
        // 主窓・行き先ダイアログ・選択窓のどれから開いても、親子とも
        // 本体と同じフォントと黒地。レンダラーは色だけを受け持ち、
        // 標準メニューのキー・マウス・画面端の動きには入らない。
        DarkMenus.ApplyDropDown(menu, Theme.Mono(11f));

        void Configure(ToolStripDropDownMenu dropDown)
        {
            dropDown.ImeMode = ImeMode.Disable;
            DarkMenus.ApplyDropDown(dropDown, menu.Font);
        }

        void Add(ToolStripItemCollection into, IReadOnlyList<NestedMenuNode> level)
        {
            foreach (var node in level)
            {
                var item = new ToolStripMenuItem(node.Text)
                {
                    Enabled = node.Enabled,
                    Tag = node,
                };
                DarkMenus.DressItem(item);
                if (node.IsGroup && node.Children.Count > 0)
                {
                    // 束は結果にしない。標準メニューが右端の > と、
                    // 親を残したまま開く子メニューを引き受ける。
                    Add(item.DropDownItems, node.Children);
                    if (item.DropDown is ToolStripDropDownMenu dropDown)
                    {
                        Configure(dropDown);
                        item.DropDownOpened += (_, _) => ShowAccelerators(dropDown);
                    }
                }
                else if (NestedMenu.Select(node) is { } picked)
                {
                    // 答えは閉じる処理と別に、最初の1回だけ保持する。
                    item.Click += (_, _) => result ??= picked;
                }
                into.Add(item);
            }
        }

        Add(menu.Items, nodes);
        menu.Closed += (_, _) => closed = true;

        var restore = (owner as Form)?.ActiveControl;
        var point = new Point(
            Math.Clamp(location.X, 0, Math.Max(0, owner.ClientSize.Width - 40)),
            Math.Clamp(location.Y, 0, Math.Max(0, owner.ClientSize.Height - 40)));
        try
        {
            menu.Show(owner, point);
            if (!menu.Visible) return result;
            ShowAccelerators(menu);
            menu.Focus();
            menu.Items.Cast<ToolStripItem>().FirstOrDefault(x => x.Enabled)?.Select();

            while (!closed && menu.Visible && !menu.IsDisposed)
            {
                Application.DoEvents();
                if (!closed && menu.Visible) Thread.Sleep(10);
            }
            return result;
        }
        finally
        {
            if (!owner.IsDisposed)
            {
                if (restore is { IsDisposed: false }) restore.Focus();
                else owner.Focus();
            }
        }
    }

    /// <summary>
    /// プログラムから開いた標準メニューでも、一文字キーの下線を最初から
    /// 出す。Windowsの設定で普段は下線を隠していても、キーで選ぶ画面では
    /// 見えている方がよい。失敗してもメニュー自体はそのまま動く。
    /// </summary>
    private static void ShowAccelerators(Control menu)
    {
        const int wmUpdateUiState = 0x0128;
        const int uisClear = 2;
        const int uisfHideAccel = 2;
        try
        {
            if (menu.IsHandleCreated)
                SendMessageW(menu.Handle, wmUpdateUiState,
                    (IntPtr)(uisClear | (uisfHideAccel << 16)), IntPtr.Zero);
        }
        catch { /* 下線だけの話で、選択を止めない */ }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageW(
        IntPtr window, int message, IntPtr wParam, IntPtr lParam);

    public static MenuDef? Show(IWin32Window owner, string title, IReadOnlyList<MenuDef> items)
    {
        var current = items;
        var currentTitle = title;
        while (true)
        {
            var picked = ShowOnce(owner, currentTitle, current);
            if (picked is null) return null;
            if (!picked.IsGroup) return picked;
            current = picked.Children!;
            currentTitle = title + " - " + picked.Label;
        }
    }

    private static MenuDef? ShowOnce(IWin32Window owner, string title, IReadOnlyList<MenuDef> items)
    {
        if (items.Count == 0) return null;
        using var form = Theme.DarkForm(title, 820, 560);
        WindowMemory.Attach(form, "window-menu.txt", rememberSize: true);
        var list = new ListBox
        {
            Dock = DockStyle.Fill, BackColor = Theme.Back, ForeColor = Theme.Fore,
            Font = Theme.Mono(12f), BorderStyle = BorderStyle.None, IntegralHeight = false,
        };
        foreach (var item in items)
            list.Items.Add(MenuText.Display(item)); // 実パス・コマンド・内部値は出さない
        list.SelectedIndex = 0;
        // キー一文字で選ぶ窓なので、IMEがオンでも素のキーが届くように。
        form.ImeMode = ImeMode.Disable;
        list.ImeMode = ImeMode.Disable;
        form.Controls.Add(list);

        MenuDef? result = null;
        void Choose(int i)
        {
            if (i < 0 || i >= items.Count) return;
            result = items[i];
            form.DialogResult = DialogResult.OK;
        }

        form.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { Choose(list.SelectedIndex); e.Handled = true; }
            else if (e.KeyCode == Keys.Escape) { form.DialogResult = DialogResult.Cancel; e.Handled = true; }
        };
        // 文字ではなく印字された文字の仮想キーで見る。AZERTYでも
        // Y/Z逆でも印字どおりで、入力言語の文字に引きずられない。
        form.KeyDown += (_, e) =>
        {
            if (e.Control || e.Alt) return;
            var code = e.KeyCode;
            if (code is < Keys.A or > Keys.Z && code is < Keys.D0 or > Keys.D9) return;
            var key = code is >= Keys.D0 and <= Keys.D9
                ? ((char)('0' + code - Keys.D0)).ToString() : ((char)code).ToString();
            var matches = Enumerable.Range(0, items.Count)
                .Where(i => string.Equals(items[i].Key, key, StringComparison.OrdinalIgnoreCase))
                .ToArray();
            if (matches.Length == 0) return;
            e.Handled = true;
            e.SuppressKeyPress = true;
            if (matches.Length == 1) { Choose(matches[0]); return; }
            var next = matches.FirstOrDefault(i => i > list.SelectedIndex, matches[0]);
            list.SelectedIndex = next;
        };
        list.DoubleClick += (_, _) => Choose(list.SelectedIndex);
        form.Shown += (_, _) => list.Focus();
        return form.ShowDialog(owner) == DialogResult.OK ? result : null;
    }

    public static string? ShowStrings(IWin32Window owner, string title, IReadOnlyList<string> items)
    {
        var defs = items.Select(x => new MenuDef("", x, x)).ToArray();
        return ShowOnce(owner, title, defs)?.Value;
    }
}

/// <summary>
/// Dの削除確認。既存Zeroの手触りそのままに、Yが完全削除、
/// Rがゴミ箱へ、N（とEsc）がキャンセルで、一文字で決まる。
/// 本人はDの次にYを押すのが習慣なので、Enterに危ない既定は置かず、
/// ボタンにもY／R／Nを明記する。IMEは切るので、IMEがオンのままでも
/// 素のキーが届く。
/// </summary>
internal static class DeletePrompt
{
    public static DeleteChoice Show(
        IWin32Window owner, IReadOnlyList<FileEntry> items, bool marked)
    {
        using var form = Theme.DarkForm(L.T("delete"), 720, 380);
        WindowMemory.Attach(form, "window-delete.txt", rememberSize: true);
        form.ImeMode = ImeMode.Disable;

        var names = string.Join("\n", items.Take(10).Select(x => x.Name));
        if (items.Count > 10) names += "\n" + L.F("deleteMoreNames", items.Count - 10);
        var caption = new Label
        {
            Text = L.F(marked ? "deleteMarkedCaption" : "deleteCaption", items.Count),
            Dock = DockStyle.Fill, ForeColor = Theme.Fore,
            Padding = new Padding(10, 8, 10, 0),
        };
        var list = new Label
        {
            Text = names, Dock = DockStyle.Fill, ForeColor = Theme.Fore,
            Padding = new Padding(10, 4, 10, 0), AutoEllipsis = true,
        };
        var hint = new Label
        {
            Text = L.T("deleteHint"),
            Dock = DockStyle.Fill, ForeColor = Theme.Gray,
            Padding = new Padding(10, 8, 10, 0),
        };

        var choice = DeleteChoice.Cancel;
        void Choose(DeleteChoice c)
        {
            choice = c;
            form.DialogResult = DialogResult.OK;
        }
        Button Make(string text, DeleteChoice c)
        {
            var b = new Button
            {
                Text = text, Width = Theme.ButtonWidth(text, 180), Height = 38, TabStop = false,
                BackColor = Theme.BarBack, ForeColor = Theme.Fore,
                FlatStyle = FlatStyle.Flat, Font = Theme.Mono(11f),
                ImeMode = ImeMode.Disable, Margin = new Padding(10, 6, 0, 6),
            };
            b.Click += (_, _) => Choose(c);
            return b;
        }
        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, BackColor = Theme.Back,
            Margin = new Padding(0), Padding = new Padding(0),
        };
        buttons.Controls.Add(Make(L.T("deletePermanentButton"), DeleteChoice.Permanent));
        buttons.Controls.Add(Make(L.T("deleteRecycleButton"), DeleteChoice.RecycleBin));
        buttons.Controls.Add(Make(L.T("deleteCancelButton"), DeleteChoice.Cancel));

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4,
            BackColor = Theme.Back, Margin = new Padding(0), Padding = new Padding(0),
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        layout.Controls.Add(caption, 0, 0);
        layout.Controls.Add(list, 0, 1);
        layout.Controls.Add(buttons, 0, 2);
        layout.Controls.Add(hint, 0, 3);
        form.Controls.Add(layout);
        form.AcceptButton = null;
        form.CancelButton = null;

        form.KeyDown += (_, e) =>
        {
            var c = e.KeyCode switch
            {
                Keys.Y => Deletion.FromKey('Y'),
                Keys.R => Deletion.FromKey('R'),
                Keys.N => Deletion.FromKey('N'),
                Keys.Escape => Deletion.FromKey('\x1b'),
                _ => DeleteChoice.None,
            };
            if (c == DeleteChoice.None) return;
            e.Handled = true;
            e.SuppressKeyPress = true;
            Choose(c);
        };
        // ×で閉じた時もキャンセルのまま。
        return form.ShowDialog(owner) == DialogResult.OK ? choice : DeleteChoice.Cancel;
    }
}

/// <summary>
/// 同名フォルダーの統合確認。ここだけWindows標準の白いMessageBoxにせず、
/// 進捗窓や親窓を残したまま少しずらして重なる、REMUJP自前の黒い窓で聞く。
///
/// 最初に選ばれているのは前回の明示選択（初回はY）で、起動をまたいでも
/// 覚える。Y／Nは一文字で即決定、Enterは選ばれている方、Esc／×は
/// 今回だけ統合せず記憶を上書きしない。IMEは切る。元と先のパスは
/// 別々の折り返し欄なので、長いパスでも注記やボタンを押し出さない。
/// </summary>
internal static class MergePrompt
{
    public static bool Show(IWin32Window owner, MergeRequest request, string baseDir)
    {
        using var form = Theme.DarkForm(L.T("mergeConfirmTitle"), 780, 470);
        form.ImeMode = ImeMode.Disable;
        form.AcceptButton = null;
        form.CancelButton = null;

        var answer = new MergeConfirmationAnswer(MergeConfirmationState.Load(baseDir));
        void Choose(bool merge, bool remember = true)
        {
            if (!answer.TryChoose(merge, remember)) return;
            form.DialogResult = DialogResult.OK;
        }

        Label Text(string text, bool gray = false) => new()
        {
            Text = text, Dock = DockStyle.Fill,
            ForeColor = gray ? Theme.Gray : Theme.Fore,
            Font = Theme.Mono(12f), Padding = new Padding(14, 9, 14, 0),
            AutoEllipsis = false, ImeMode = ImeMode.Disable,
        };
        TextBox PathText(string path) => new()
        {
            Text = path, Dock = DockStyle.Fill, ReadOnly = true,
            Multiline = true, WordWrap = true, ScrollBars = ScrollBars.Vertical,
            BackColor = Theme.Back, ForeColor = Theme.Fore,
            Font = Theme.Mono(12f), BorderStyle = BorderStyle.None,
            TabStop = false, ImeMode = ImeMode.Disable,
            RightToLeft = RightToLeft.No, // パスは左から右
            Margin = new Padding(14, 2, 14, 2),
        };
        Button Make(string text, bool merge)
        {
            var b = new Button
            {
                Text = text, Width = Theme.ButtonWidth(text, 190), Height = 40, TabStop = false,
                BackColor = Theme.BarBack,
                // 前回選んだ方を、選択中の色ではっきり出す。
                ForeColor = answer.Selected == merge ? Theme.Exec : Theme.Fore,
                FlatStyle = FlatStyle.Flat, Font = Theme.Mono(11f),
                ImeMode = ImeMode.Disable, Margin = new Padding(14, 7, 0, 7),
            };
            b.Click += (_, _) => Choose(merge);
            return b;
        }
        var yes = Make(L.T("mergeYesButton"), true);
        var no = Make(L.T("mergeNoButton"), false);
        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, BackColor = Theme.Back,
            Margin = new Padding(0), Padding = new Padding(0),
        };
        buttons.Controls.Add(yes);
        buttons.Controls.Add(no);

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 7,
            BackColor = Theme.Back, Margin = new Padding(0), Padding = new Padding(0),
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        layout.Controls.Add(Text(L.T("mergePrompt")), 0, 0);
        layout.Controls.Add(PathText(request.Source), 0, 1);
        var arrow = Text("↓", gray: true);
        arrow.RightToLeft = RightToLeft.No;
        layout.Controls.Add(arrow, 0, 2);
        layout.Controls.Add(PathText(request.Destination), 0, 3);
        layout.Controls.Add(Text(L.T("mergeNote")), 0, 4);
        layout.Controls.Add(buttons, 0, 5);
        var hint = Text(L.T("mergeHint"), gray: true);
        hint.Font = Theme.Mono(11f);
        layout.Controls.Add(hint, 0, 6);
        form.Controls.Add(layout);

        form.KeyDown += (_, e) =>
        {
            if (e.Control || e.Alt) return;
            var key = e.KeyCode switch
            {
                Keys.Y => 'Y',
                Keys.N => 'N',
                Keys.Enter => '\r',
                Keys.Escape => '\x1b',
                _ => '\0',
            };
            if (key == '\0' || !answer.TryKey(key)) return;
            e.Handled = e.SuppressKeyPress = true;
            form.DialogResult = DialogResult.OK;
        };
        form.Shown += (_, _) => (answer.Selected ? yes : no).Focus();
        Theme.PlaceNested(form, owner);
        // 保存があれば段重ねより前回の場所を優先する（初回は段重ね）。
        WindowMemory.Attach(form, "window-merge.txt", rememberSize: true, baseDir);
        form.ShowDialog(owner);

        // DialogResultではなく、最初に保持した答えを使う。×は今回だけN。
        // 明示選択だけを次回へ覚え、書けなくても今回の答えはそのまま返す。
        if (answer.Value is { } value && answer.Remember)
            MergeConfirmationState.Save(baseDir, value);
        return answer.Result;
    }
}

/// <summary>
/// B／Ctrl+Bの結果窓。下の行は集計や並び替えと場所を取り合って
/// 切れるので、コピーできたかどうかは黒い入れ子窓ではっきり出す。
/// 件数入りの見出しと、入れた文字そのもの（失敗時は理由と入れようと
/// した文字）を出し、Enter／Esc／SpaceかOKで閉じる。音は出さない。
/// </summary>
internal static class ClipboardNotice
{
    public static void Show(IWin32Window owner, bool success,
        string caption, string content)
    {
        using var form = Theme.DarkForm(L.T("clipboardTitle"), 720, 380);
        form.ImeMode = ImeMode.Disable;
        form.AcceptButton = null;
        form.CancelButton = null;
        var head = new Label
        {
            Text = (success ? "✓ " : "✕ ") + caption,
            Dock = DockStyle.Fill,
            ForeColor = success ? Theme.Dir : Theme.Mark,
            Font = new Font(Theme.Mono(13f), FontStyle.Bold),
            Padding = new Padding(14, 10, 14, 0),
            AutoEllipsis = false, ImeMode = ImeMode.Disable,
        };
        var box = new TextBox
        {
            Text = content, Dock = DockStyle.Fill, ReadOnly = true,
            Multiline = true, WordWrap = true, ScrollBars = ScrollBars.Vertical,
            BackColor = Theme.Back, ForeColor = Theme.Fore,
            Font = Theme.Mono(12f), BorderStyle = BorderStyle.FixedSingle,
            TabStop = false, ImeMode = ImeMode.Disable,
            RightToLeft = RightToLeft.No, // 名前とパスは左から右
            Margin = new Padding(14, 4, 14, 4),
        };
        var ok = new Button
        {
            Text = L.T("ok"), Width = Theme.ButtonWidth(L.T("ok"), 150),
            Height = 40, TabStop = false, BackColor = Theme.BarBack,
            ForeColor = Theme.Fore, FlatStyle = FlatStyle.Flat,
            Font = Theme.Mono(11f), ImeMode = ImeMode.Disable,
            Margin = new Padding(14, 7, 0, 7),
        };
        ok.Click += (_, _) => form.DialogResult = DialogResult.OK;
        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, BackColor = Theme.Back,
            Margin = new Padding(0), Padding = new Padding(0),
        };
        buttons.Controls.Add(ok);
        var hint = new Label
        {
            Text = L.T("clipboardCloseHint"), Dock = DockStyle.Fill,
            ForeColor = Theme.Gray, Font = Theme.Mono(11f),
            Padding = new Padding(14, 7, 14, 0), ImeMode = ImeMode.Disable,
        };
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4,
            BackColor = Theme.Back, Margin = new Padding(0),
            Padding = new Padding(0),
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 64));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        layout.Controls.Add(head, 0, 0);
        layout.Controls.Add(box, 0, 1);
        layout.Controls.Add(buttons, 0, 2);
        layout.Controls.Add(hint, 0, 3);
        form.Controls.Add(layout);
        form.KeyDown += (_, e) =>
        {
            if (e.Control || e.Alt) return;
            var key = e.KeyCode switch
            {
                Keys.Enter => '\r',
                Keys.Escape => '\x1b',
                Keys.Space => ' ',
                _ => '\0',
            };
            if (!ClipboardNoticeRules.ClosesWith(key)) return;
            e.Handled = e.SuppressKeyPress = true;
            form.DialogResult = DialogResult.OK;
        };
        form.Shown += (_, _) => ok.Focus();
        Theme.PlaceNested(form, owner);
        WindowMemory.Attach(form, "window-clipboard.txt", rememberSize: true);
        form.ShowDialog(owner);
    }
}

/// <summary>
/// 実行ファイルへのEnterで先に出る実行窓。ファイル名を直したり
/// 引数を足したりでき、この窓でもう一度Enterして初めて実行へ進む。
/// Escは中止。無いファイルなら閉じずに理由を出す。音は出さない。
/// ダウンロード印の確認はこの窓の後、実行直前に別に行う。
///
/// baseDir は exe の場所（窓位置の保存先）、currentFolder は表示中
/// フォルダ（相対パスの解決先）。v0.1.56 までは表示中フォルダを
/// baseDir として受け取り窓位置にも使っていたため、実行窓を
/// 開いたフォルダに REMUJP_config ができていた（実機・本人の
/// 指摘）。2つを混ぜないよう引数を分けてある
/// （ExecutePromptRules）。
/// </summary>
internal static class ExecutePrompt
{
    public static (string File, string Args)? Show(
        IWin32Window owner, FileEntry item, string baseDir,
        string currentFolder)
    {
        using var form = Theme.DarkForm(L.T("executeTitle"), 780, 230);
        var caption = new Label
        {
            Text = L.T("executeLabel"), Dock = DockStyle.Fill,
            ForeColor = Theme.Fore, Padding = new Padding(14, 10, 14, 0),
        };
        var box = new TextBox
        {
            Text = RunCommandLine.Initial(item.FullPath),
            Dock = DockStyle.Fill, BackColor = Color.FromArgb(25, 25, 25),
            ForeColor = Theme.Fore, Font = Theme.Mono(12f),
            BorderStyle = BorderStyle.FixedSingle,
            RightToLeft = RightToLeft.No, // パスは左から右
            Margin = new Padding(14, 4, 14, 4),
        };
        var error = new Label
        {
            Dock = DockStyle.Fill, ForeColor = Theme.Mark,
            Padding = new Padding(14, 5, 14, 0), AutoEllipsis = true,
        };
        var hint = new Label
        {
            Text = L.T("executeHint"), Dock = DockStyle.Fill,
            ForeColor = Theme.Gray, Padding = new Padding(14, 7, 14, 0),
        };
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4,
            BackColor = Theme.Back, Margin = new Padding(0),
            Padding = new Padding(0),
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.Controls.Add(caption, 0, 0);
        layout.Controls.Add(box, 0, 1);
        layout.Controls.Add(error, 0, 2);
        layout.Controls.Add(hint, 0, 3);
        form.Controls.Add(layout);
        form.ImeMode = ImeMode.NoControl; // ファイル名の編集は日本語のまま
        box.ImeMode = ImeMode.NoControl;
        form.AcceptButton = null;
        form.CancelButton = null;
        (string, string)? result = null;
        void Confirm()
        {
            if (!RunCommandLine.TryParse(box.Text, currentFolder, out var file, out var args) ||
                !File.Exists(file))
            {
                error.Text = L.F("executeMissing",
                    file.Length > 0 ? file : box.Text.Trim());
                box.Focus();
                return;
            }
            result = (file, args);
            form.DialogResult = DialogResult.OK;
        }
        form.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                Confirm();
                e.Handled = e.SuppressKeyPress = true;
            }
            else if (e.KeyCode == Keys.Escape)
            {
                form.DialogResult = DialogResult.Cancel;
                e.Handled = e.SuppressKeyPress = true;
            }
        };
        // すぐ引数を足せるよう、カーソルは末尾。選択はしないので、
        // もう一度のEnterだけでもそのまま実行できる。
        form.Shown += (_, _) =>
        {
            box.Focus();
            box.SelectionStart = box.TextLength;
            box.SelectionLength = 0;
        };
        Theme.PlaceNested(form, owner);
        WindowMemory.Attach(form, ExecutePromptRules.StateFileName,
            rememberSize: true, baseDir);
        return form.ShowDialog(owner) == DialogResult.OK ? result : null;
    }
}
