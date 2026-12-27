namespace REMUJP;

/// <summary>
/// 同名ファイルの「上書き確認」。本人が送った既存Zeroの実画面どおり、
/// 左に方針6つ、右に新しいファイル名（自動／手動）と以降設定
/// （同設定／毎回設定）を置く。T/S/V/N/R/K、B/M、A/E、Enter、Escで
/// キーボードだけで完結し、手動名を書いている間は文字入力を奪わない。
/// </summary>
internal static class OverwritePrompt
{
    public static ConflictDecision Show(IWin32Window owner, ConflictRequest request,
        string headKey = "overwriteHead")
    {
        using var form = Theme.DarkForm(L.T("overwriteTitle"), 1060, 600);
        form.ImeMode = ImeMode.Disable;
        form.AcceptButton = null;
        form.CancelButton = null;

        string Folder(string path) => path.Length == 0 ? "" :
            path.EndsWith(Path.DirectorySeparatorChar) ||
            path.EndsWith(Path.AltDirectorySeparatorChar)
                ? path : path + Path.DirectorySeparatorChar;
        string Stamp(DateTime utc) => utc == DateTime.MinValue
            ? L.T("unknownDate")
            : utc.ToLocalTime().ToString("yyyy-MM-dd  HH:mm:ss",
                System.Globalization.CultureInfo.InvariantCulture);
        var head = new Label
        {
            Text = L.F(headKey, request.FileName,
                Folder(request.SourceFolder), Stamp(request.SourceWrittenUtc),
                request.SourceSize, Folder(request.DestinationFolder),
                Stamp(request.DestinationWrittenUtc), request.DestinationSize),
            Dock = DockStyle.Fill, ForeColor = Theme.Fore,
            Font = Theme.Mono(12f), Padding = new Padding(14, 12, 14, 0),
            AutoEllipsis = true,
        };

        RadioButton Radio(string text) => new()
        {
            Text = text, AutoSize = true, ForeColor = Theme.Fore,
            BackColor = Theme.Back, Font = Theme.Mono(12f),
            ImeMode = ImeMode.Disable, Margin = new Padding(10, 7, 10, 7),
        };
        var actions = new[]
        {
            (ConflictAction.NewerOnly, Radio(L.T("conflictNewer"))),
            (ConflictAction.LargerOnly, Radio(L.T("conflictLarger"))),
            (ConflictAction.Overwrite, Radio(L.T("conflictOverwrite"))),
            (ConflictAction.RenameIncoming, Radio(L.T("conflictRenameIncoming"))),
            (ConflictAction.RenameExisting, Radio(L.T("conflictRenameExisting"))),
            (ConflictAction.Skip, Radio(L.T("conflictSkip"))),
        };
        var automatic = Radio(L.T("nameAutomatic"));
        var manual = Radio(L.T("nameManual"));
        var same = Radio(L.T("sameSetting"));
        var every = Radio(L.T("everyTime"));
        var box = new TextBox
        {
            Text = request.AutomaticName, Dock = DockStyle.Fill,
            BackColor = Color.FromArgb(25, 25, 25), ForeColor = Theme.Fore,
            Font = Theme.Mono(12f), BorderStyle = BorderStyle.FixedSingle,
            ImeMode = ImeMode.NoControl, // 手動名は日本語入力のまま
        };
        var error = new Label
        {
            Dock = DockStyle.Fill, ForeColor = Color.Orange,
            Font = Theme.Mono(11f), Padding = new Padding(10, 6, 10, 0),
            AutoEllipsis = true,
        };

        ConflictAction Action() => actions.First(x => x.Item2.Checked).Item1;
        bool Renaming() => Action() is ConflictAction.RenameIncoming or ConflictAction.RenameExisting;
        void Refresh()
        {
            foreach (var radio in actions.Select(x => x.Item2)
                         .Concat(new[] { automatic, manual, same, every }))
                radio.ForeColor = radio.Checked ? Theme.Exec : Theme.Fore;
            automatic.Enabled = manual.Enabled = Renaming();
            box.Enabled = Renaming() && manual.Checked;
            if (!manual.Checked) box.Text = request.AutomaticName;
            error.Text = "";
        }
        void Select(ConflictAction action)
        {
            foreach (var x in actions) x.Item2.Checked = x.Item1 == action;
            Refresh();
            if (Renaming() && manual.Checked) { box.Focus(); box.SelectAll(); }
        }
        foreach (var x in actions)
            x.Item2.CheckedChanged += (_, _) => { if (x.Item2.Checked) Refresh(); };
        automatic.CheckedChanged += (_, _) => { if (automatic.Checked) Refresh(); };
        manual.CheckedChanged += (_, _) =>
        {
            if (!manual.Checked) return;
            Refresh();
            box.Focus();
            box.SelectAll();
        };
        same.CheckedChanged += (_, _) => Refresh();
        every.CheckedChanged += (_, _) => Refresh();

        // 初期選択は実画面どおり無条件で上書き＋同設定（前回方針があればそれ）。
        foreach (var x in actions) x.Item2.Checked = x.Item1 == request.Initial.Action;
        automatic.Checked = request.Initial.NameMode == ConflictNameMode.Automatic;
        manual.Checked = !automatic.Checked;
        same.Checked = request.Initial.ApplyToRest;
        every.Checked = !same.Checked;
        Refresh();

        var result = ConflictDecision.Cancel;
        void Ok()
        {
            if (Renaming() && manual.Checked)
            {
                var invalid = ConflictNames.ValidateManual(box.Text, request.DestinationFolder);
                if (invalid is not null)
                {
                    error.Text = L.F("fixName", invalid);
                    box.Focus();
                    box.SelectAll();
                    return; // 黙って上書きせず、その場で直せる
                }
            }
            result = new ConflictDecision(Action(),
                manual.Checked ? ConflictNameMode.Manual : ConflictNameMode.Automatic,
                Renaming() && manual.Checked ? box.Text : null,
                ApplyToRest: same.Checked);
            form.DialogResult = DialogResult.OK;
        }
        void Cancel()
        {
            result = ConflictDecision.Cancel;
            form.DialogResult = DialogResult.Cancel;
        }
        Button Make(string text, Action click)
        {
            var b = new Button
            {
                Text = text, Width = Theme.ButtonWidth(text, 180), Height = 40, TabStop = false,
                BackColor = Theme.BarBack, ForeColor = Theme.Fore,
                FlatStyle = FlatStyle.Flat, Font = Theme.Mono(11f),
                ImeMode = ImeMode.Disable, Margin = new Padding(10, 6, 0, 6),
            };
            b.Click += (_, _) => click();
            return b;
        }

        GroupBox Group(string title) => new()
        {
            Text = title, Dock = DockStyle.Fill, ForeColor = Theme.Fore,
            BackColor = Theme.Back, Font = Theme.Mono(11f),
            Margin = new Padding(8),
        };
        var left = Group("");
        var leftFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown,
            WrapContents = false, BackColor = Theme.Back,
            Padding = new Padding(6, 10, 6, 6),
        };
        foreach (var x in actions) leftFlow.Controls.Add(x.Item2);
        left.Controls.Add(leftFlow);

        var nameGroup = Group(L.T("newFileName"));
        var nameFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, BackColor = Theme.Back,
            Padding = new Padding(6, 8, 6, 6),
        };
        nameFlow.Controls.Add(automatic);
        nameFlow.Controls.Add(manual);
        nameGroup.Controls.Add(nameFlow);
        var afterGroup = Group(L.T("afterSetting"));
        var afterFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, BackColor = Theme.Back,
            Padding = new Padding(6, 8, 6, 6),
        };
        afterFlow.Controls.Add(same);
        afterFlow.Controls.Add(every);
        afterGroup.Controls.Add(afterFlow);

        var right = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4,
            BackColor = Theme.Back, Margin = new Padding(0),
        };
        right.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        right.RowStyles.Add(new RowStyle(SizeType.Absolute, 82));
        right.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        right.RowStyles.Add(new RowStyle(SizeType.Absolute, 82));
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        right.Controls.Add(nameGroup, 0, 0);
        right.Controls.Add(box, 0, 1);
        right.Controls.Add(afterGroup, 0, 2);
        right.Controls.Add(error, 0, 3);

        var choices = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1,
            BackColor = Theme.Back, Margin = new Padding(0),
        };
        choices.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 56));
        choices.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 44));
        choices.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        choices.Controls.Add(left, 0, 0);
        choices.Controls.Add(right, 1, 0);

        var bottom = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, BackColor = Theme.Back,
            Margin = new Padding(0), Padding = new Padding(0),
        };
        bottom.Controls.Add(Make(L.T("ok"), Ok));
        bottom.Controls.Add(Make(L.T("cancel"), Cancel));
        bottom.Controls.Add(new Label
        {
            Text = L.T("overwriteHint"),
            AutoSize = true, ForeColor = Theme.Gray, Font = Theme.Mono(11f),
            Margin = new Padding(18, 16, 0, 6),
        });

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3,
            BackColor = Theme.Back, Margin = new Padding(0),
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 210));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
        layout.Controls.Add(head, 0, 0);
        layout.Controls.Add(choices, 0, 1);
        layout.Controls.Add(bottom, 0, 2);
        form.Controls.Add(layout);

        form.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.Handled = e.SuppressKeyPress = true;
                Ok();
                return;
            }
            if (e.KeyCode == Keys.Escape)
            {
                e.Handled = e.SuppressKeyPress = true;
                Cancel();
                return;
            }
            // 手動名を書いている間と修飾キー付きは、入力や通常操作のもの。
            if (box.Focused || e.Control || e.Alt) return;
            var handled = true;
            switch (e.KeyCode)
            {
                case Keys.T: Select(ConflictAction.NewerOnly); break;
                case Keys.S: Select(ConflictAction.LargerOnly); break;
                case Keys.V: Select(ConflictAction.Overwrite); break;
                case Keys.N: Select(ConflictAction.RenameIncoming); break;
                case Keys.R: Select(ConflictAction.RenameExisting); break;
                case Keys.K: Select(ConflictAction.Skip); break;
                case Keys.B: if (Renaming()) automatic.Checked = true; break;
                case Keys.M: if (Renaming()) manual.Checked = true; break;
                case Keys.A: same.Checked = true; break;
                case Keys.E: every.Checked = true; break;
                default: handled = false; break;
            }
            if (handled) e.Handled = e.SuppressKeyPress = true;
        };
        form.Shown += (_, _) =>
        {
            if (Renaming() && manual.Checked) { box.Focus(); box.SelectAll(); }
            else form.Focus();
        };
        // 統合確認と同じく、進捗窓を残して少しずらした次の段に出す。
        // 保存があれば段重ねより前回の場所を優先する（初回は段重ね）。
        Theme.PlaceNested(form, owner);
        WindowMemory.Attach(form, "window-overwrite.txt", rememberSize: true);
        return form.ShowDialog(owner) == DialogResult.OK ? result : ConflictDecision.Cancel;
    }
}
