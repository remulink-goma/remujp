namespace REMUJP;

/// <summary>
/// コピー・移動先フォルダーのダイアログ。本人が送った既存Zeroの
/// 実画面に合わせ、上に空の入力欄（右端に履歴の矢印）、その下に
/// 今開いている窓のフォルダ一覧と「ジャンプ」「参照」、下に
/// OK／キャンセルと、既定で入りの「フォルダー統合確認」を置く。
///
/// 手触りは前の版のまま。書いてEnter、↓で行き先履歴、空欄Returnで
/// フォルダー選択画面。参照は空欄Returnと同じ画面で、ジャンプは
/// 既存 Jump.json の行き先から選ぶ。近道は実画面の文字に合わせた
/// Alt+Z／Alt+J／Alt+B（統合確認は Alt+M）だけで、素の文字は
/// パスを書いている入力のものなので決して奪わない。キーは画面に書く。
/// 選ぶ画面やジャンプをやめた時はこのダイアログへ戻り、書いた文字と
/// 統合確認の入り切りはそのまま残る。
///
/// 一覧からの選択はPyxis／Zeroと同じ二段構え（2026-12-21 本人指定）。
/// 動作中の窓・参照・ジャンプ・履歴のどれで選んでも即実行にはならず、
/// 手で書いたのと同じく入力欄へ入るだけ。ダイアログは開いたままで、
/// 実行は欄のEnter（とOK）だけ。Escでやめられる。本人が慣れている
/// そちらの手触りを優先し、動作が1回増えるのは承知の上。
/// </summary>
internal static class DestinationDialog
{
    public static DestinationChoice? Show(IWin32Window owner, string verb, int count,
        string startPath, IReadOnlyList<string> history,
        IReadOnlyList<string> openWindows, IReadOnlyList<MenuDef> jump,
        string jumpMissing, IReadOnlyList<string> folderHistory, ViewOptions options,
        string baseDir, string initialText = "", string error = "",
        bool initialConfirmMerge = true,
        IReadOnlyList<string>? wildcardHistory = null,
        Func<string, IReadOnlyList<string>>? recordWildcard = null,
        Func<string?>? sortChanged = null, PickerHost? host = null)
    {
        using var form = Theme.DarkForm(L.F("destinationTitle", verb), 900, 640);
        WindowMemory.Attach(form, "window-destination.txt",
            rememberSize: true, baseDir);
        form.ImeMode = ImeMode.Off; // 欄はパス記法の英数字が基本。開いた時は半角で、日本語は本人がIMEキーで切り替える
        form.AcceptButton = null;
        form.CancelButton = null;

        var caption = new Label
        {
            Text = L.F("destinationCaption", count),
            Dock = DockStyle.Fill, ForeColor = Theme.Fore,
            Padding = new Padding(10, 8, 10, 0),
        };
        var box = new TextBox
        {
            Text = initialText, Dock = DockStyle.Fill,
            BackColor = Color.FromArgb(25, 25, 25), ForeColor = Theme.Fore,
            Font = Theme.Mono(12f), BorderStyle = BorderStyle.FixedSingle,
            ImeMode = ImeMode.Off,
        };

        Button Make(string text, int width, Action click)
        {
            var b = new Button
            {
                Text = text, Width = Theme.ButtonWidth(text, width), Height = 38, TabStop = false,
                BackColor = Theme.BarBack, ForeColor = Theme.Fore,
                FlatStyle = FlatStyle.Flat, Font = Theme.Mono(11f),
                Margin = new Padding(10, 6, 0, 6),
            };
            b.Click += (_, _) => click();
            return b;
        }

        var cursor = new HistoryCursor(history, initialText);
        var historyList = new ListBox
        {
            Dock = DockStyle.Fill, BackColor = Theme.Back, ForeColor = Theme.Fore,
            Font = Theme.Mono(12f), BorderStyle = BorderStyle.None,
            IntegralHeight = false, HorizontalScrollbar = true, TabStop = false,
        };
        foreach (var item in history) historyList.Items.Add(item);
        historyList.SelectedIndex = -1;

        var setting = false;
        void Put(string text)
        {
            setting = true;
            try
            {
                box.Text = text;
                historyList.SelectedIndex = cursor.Index;
            }
            finally { setting = false; }
            box.Focus();
            box.SelectionStart = box.TextLength;
            box.SelectionLength = 0;
        }

        // 答えは DialogResult と別に1回だけ保持する。入れ子モーダルを
        // キー処理の中で開かず、閉じるのもキー処理の外へ回すので、
        // Shift+Returnの選択が画面側の都合で消える経路を作らない。
        var completion = new DestinationCompletion();
        var confirmMerge = initialConfirmMerge;
        var closeQueued = false;
        var nestedOpen = false;
        void QueueClose()
        {
            if (closeQueued || form.IsDisposed) return;
            closeQueued = true;
            try
            {
                form.BeginInvoke(() =>
                {
                    if (form.IsDisposed) return;
                    form.DialogResult = completion.Choice is null
                        ? DialogResult.Cancel : DialogResult.OK;
                    form.Close();
                });
            }
            catch { form.Close(); }
        }
        void Finish(string path)
        {
            if (completion.TryChoose(path, confirmMerge)) QueueClose();
        }
        void CancelDialog()
        {
            if (completion.TryCancel()) QueueClose();
        }
        void QueueNested(Action act)
        {
            if (completion.Finished || nestedOpen || form.IsDisposed) return;
            nestedOpen = true;
            try
            {
                form.BeginInvoke(() =>
                {
                    try { if (!completion.Finished) act(); }
                    finally
                    {
                        nestedOpen = false;
                        if (!completion.Finished && !form.IsDisposed) box.Focus();
                    }
                });
            }
            catch { nestedOpen = false; }
        }
        void Browse() => QueueNested(() =>
        {
            var picked = DestinationPicker.Show(form, L.T("folderSelection"), startPath,
                jump, jumpMissing, folderHistory, options, baseDir,
                wildcardHistory, recordWildcard, sortChanged, host);
            if (!string.IsNullOrWhiteSpace(picked)) Put(picked!);
        });
        void Jump() => QueueNested(() =>
        {
            if (jump.Count == 0)
            {
                MessageBox.Show(form, jumpMissing, L.T("jump"),
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            var picked = MenuPicker.ShowNested(form, L.T("jump"), jump, new Point(16, 84));
            if (!string.IsNullOrWhiteSpace(picked?.Value))
                Put(Environment.ExpandEnvironmentVariables(picked!.Value!));
        });
        void Enter()
        {
            if (DestinationSelection.DecideEnter(box.Text) == DestinationEnter.Picker)
                Browse();
            else Finish(box.Text);
        }

        var inputBar = new Panel
        {
            Dock = DockStyle.Fill, BackColor = Theme.Back,
            Margin = new Padding(0), Padding = new Padding(0),
        };
        var drop = Make("▼", 44, () => Put(cursor.Move(1, box.Text)));
        drop.Dock = DockStyle.Right;
        drop.Margin = new Padding(0);
        inputBar.Controls.Add(box);
        inputBar.Controls.Add(drop);

        var folders = DestinationSelection.OpenWindowFolders(openWindows);
        var windowsList = new ListBox
        {
            Dock = DockStyle.Fill, BackColor = Color.FromArgb(25, 25, 25),
            ForeColor = Theme.Fore, Font = Theme.Mono(12f),
            BorderStyle = BorderStyle.FixedSingle, IntegralHeight = false,
            HorizontalScrollbar = true, ImeMode = ImeMode.Disable,
        };
        foreach (var folder in folders) windowsList.Items.Add(folder);
        windowsList.SelectedIndex = -1;
        void FocusWindows()
        {
            if (windowsList.Items.Count == 0) { box.Focus(); return; }
            if (windowsList.SelectedIndex < 0) windowsList.SelectedIndex = 0;
            windowsList.Focus();
        }
        void ChooseWindow()
        {
            if (windowsList.SelectedItem is string folder) Put(folder);
        }

        var windowsHeader = new Panel
        {
            Dock = DockStyle.Fill, BackColor = Theme.Back,
            Margin = new Padding(0), Padding = new Padding(0),
        };
        var windowsCaption = new Label
        {
            Text = L.T("runningRemujp"), Dock = DockStyle.Fill,
            ForeColor = Theme.Fore, Padding = new Padding(10, 12, 10, 0),
        };
        var headerButtons = new FlowLayoutPanel
        {
            Dock = DockStyle.Right, Width = L.CurrentCode == "ja" ? 430 : 560, BackColor = Theme.Back,
            Margin = new Padding(0), Padding = new Padding(0),
        };
        headerButtons.Controls.Add(Make(L.T("jumpButton"), 205, Jump));
        headerButtons.Controls.Add(Make(L.T("browseButton"), 185, Browse));
        windowsHeader.Controls.Add(windowsCaption);
        windowsHeader.Controls.Add(headerButtons);

        var historyCaption = new Label
        {
            Text = history.Count == 0 ? L.T("destinationHistoryNone") : L.T("destinationHistoryNewest"),
            Dock = DockStyle.Fill, ForeColor = Theme.Gray,
            Padding = new Padding(10, 8, 10, 0),
        };
        var hint = new Label
        {
            Text = L.T("destinationHint"),
            Dock = DockStyle.Fill, ForeColor = Theme.Fore, Font = Theme.Mono(12f),
            Padding = new Padding(10, 6, 10, 0),
        };
        var mergeCheck = new CheckBox
        {
            Text = L.T("mergeConfirmCheck"), Checked = initialConfirmMerge,
            AutoSize = true, ForeColor = Theme.Fore, BackColor = Theme.Back,
            Font = Theme.Mono(11f), Margin = new Padding(24, 14, 0, 6),
        };
        mergeCheck.CheckedChanged += (_, _) => confirmMerge = mergeCheck.Checked;
        var bottom = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, BackColor = Theme.Back,
            Margin = new Padding(0), Padding = new Padding(0),
        };
        bottom.Controls.Add(Make(L.T("ok"), 170, Enter));
        bottom.Controls.Add(Make(L.T("cancel"), 170, CancelDialog));
        bottom.Controls.Add(mergeCheck);

        // 行き先を作れなかった理由。書いた文字は入力欄に残したまま、
        // ここへ黄色で出すので、直してそのままReturnできる。
        var errorLabel = new Label
        {
            Text = error, Dock = DockStyle.Fill, ForeColor = Theme.Exec,
            Font = Theme.Mono(12f), Padding = new Padding(10, 4, 10, 0),
        };
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 9,
            BackColor = Theme.Back, Margin = new Padding(0), Padding = new Padding(0),
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute,
            error.Length > 0 ? 46 : 0));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 112));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 62));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));
        layout.Controls.Add(caption, 0, 0);
        layout.Controls.Add(errorLabel, 0, 1);
        layout.Controls.Add(inputBar, 0, 2);
        layout.Controls.Add(windowsHeader, 0, 3);
        layout.Controls.Add(windowsList, 0, 4);
        layout.Controls.Add(historyCaption, 0, 5);
        layout.Controls.Add(historyList, 0, 6);
        layout.Controls.Add(hint, 0, 7);
        layout.Controls.Add(bottom, 0, 8);
        form.Controls.Add(layout);

        box.TextChanged += (_, _) =>
        {
            if (setting) return;
            cursor.Edited(box.Text);
            historyList.SelectedIndex = -1;
        };
        historyList.Click += (_, _) =>
        {
            if (historyList.SelectedIndex >= 0)
                Put(cursor.Select(historyList.SelectedIndex, box.Text));
        };
        historyList.DoubleClick += (_, _) =>
        {
            if (historyList.SelectedIndex < 0) return;
            Put(cursor.Select(historyList.SelectedIndex, box.Text));
        };
        windowsList.DoubleClick += (_, _) => ChooseWindow();

        form.KeyDown += (_, e) =>
        {
            void Handled() { e.Handled = true; e.SuppressKeyPress = true; }

            if (e.KeyCode is >= Keys.A and <= Keys.Z &&
                DestinationSelection.DialogKey(
                    (char)e.KeyCode, e.Control, e.Shift, e.Alt) is var near &&
                near != DestinationDialogKey.None)
            {
                Handled();
                switch (near)
                {
                    case DestinationDialogKey.OpenWindows: FocusWindows(); break;
                    case DestinationDialogKey.Jump: Jump(); break;
                    case DestinationDialogKey.Browse: Browse(); break;
                    case DestinationDialogKey.MergeConfirm:
                        mergeCheck.Checked = !mergeCheck.Checked;
                        break;
                }
                return;
            }
            if (e.KeyCode == Keys.Escape)
            {
                Handled();
                CancelDialog();
                return;
            }
            if (windowsList.Focused)
            {
                // 上下は一覧自身のもの。Enterは欄へ入れるだけ（実行は欄のEnter）。
                if (e.KeyCode == Keys.Enter) { Handled(); ChooseWindow(); }
                return;
            }
            if (mergeCheck.Focused)
            {
                if (e.KeyCode == Keys.Enter) { Handled(); Enter(); }
                return; // Spaceの入り切りはチェック自身のもの
            }
            switch (e.KeyCode)
            {
                case Keys.Enter: Enter(); break;
                case Keys.Down: Put(cursor.Move(1, box.Text)); break;
                case Keys.Up: Put(cursor.Move(-1, box.Text)); break;
                case Keys.PageDown: Put(cursor.Move(10, box.Text)); break;
                case Keys.PageUp: Put(cursor.Move(-10, box.Text)); break;
                default: return;
            }
            Handled();
        };
        form.Shown += (_, _) =>
        {
            box.Focus();
            box.SelectionStart = box.TextLength;
            box.SelectionLength = 0;
        };
        form.ShowDialog(owner);
        // DialogResult ではなく、先に確定して保持した答えを返す。
        return completion.Choice;
    }
}
