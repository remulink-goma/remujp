namespace REMUJP;

/// <summary>
/// 並べ方と表示の設定窓。設定ファイルだけを手で直させる形にはせず、
/// 窓で変えた結果を同じ display.txt へ残す。分類の分け方と既定の
/// 手触りは長く使われたキーボードファイラーを基準にするが、画面と
/// 文言はREMUJPの黒い見た目と自分の言葉で作る。
/// </summary>
internal static class SettingsDialog
{
    public static (DisplaySettings Settings, bool Invalid, string? StartPath)? Show(
        IWin32Window owner, DisplaySettings current,
        string? startPath = null, string? currentFolder = null)
    {
        var d = current.Clone();
        using var form = Theme.DarkForm(L.T("settingsTitle"), 1060, 800);
        WindowMemory.Attach(form, "window-settings.txt", rememberSize: true);
        form.MinimizeBox = false;
        form.MaximizeBox = true;
        var scroll = new Panel
        {
            Dock = DockStyle.Fill, AutoScroll = true,
            BackColor = Theme.Back, ForeColor = Theme.Fore,
        };
        var bottom = new Panel
        {
            Dock = DockStyle.Bottom, Height = 58, BackColor = Theme.BarBack,
        };
        form.Controls.Add(scroll);
        form.Controls.Add(bottom);

        var y = 14;
        Label AddLabel(string text, int x, int width, Color? color = null,
            int height = 28)
        {
            var label = new Label
            {
                Text = text, Left = x, Top = y, Width = width, Height = height,
                ForeColor = color ?? Theme.Fore, BackColor = Theme.Back,
                AutoEllipsis = true,
            };
            scroll.Controls.Add(label);
            return label;
        }
        void Section(string text)
        {
            AddLabel(text, 16, 700, Theme.Dir, 34);
            y += 38;
        }
        ComboBox AddCombo(int x, int width, IEnumerable<string> items, int selected)
        {
            var combo = new ComboBox
            {
                Left = x, Top = y, Width = width, Height = 30,
                DropDownStyle = ComboBoxStyle.DropDownList,
                BackColor = Color.FromArgb(25, 25, 25), ForeColor = Theme.Fore,
                FlatStyle = FlatStyle.Flat, Font = Theme.Mono(11f),
            };
            combo.Items.AddRange(items.Cast<object>().ToArray());
            combo.SelectedIndex = Math.Clamp(selected, 0, combo.Items.Count - 1);
            scroll.Controls.Add(combo);
            return combo;
        }
        CheckBox AddCheck(string text, int x, int width, bool value)
        {
            var check = new CheckBox
            {
                Text = text, Left = x, Top = y, Width = width, Height = 30,
                Checked = value, ForeColor = Theme.Fore, BackColor = Theme.Back,
                FlatStyle = FlatStyle.Flat,
            };
            scroll.Controls.Add(check);
            return check;
        }
        TextBox AddText(int x, int width, string value, bool enabled = true)
        {
            var box = new TextBox
            {
                Left = x, Top = y, Width = width, Height = 30, Text = value,
                Enabled = enabled, BackColor = Color.FromArgb(25, 25, 25),
                ForeColor = enabled ? Theme.Fore : Theme.Gray,
                BorderStyle = BorderStyle.FixedSingle, Font = Theme.Mono(11f),
                ImeMode = ImeMode.NoControl,
            };
            scroll.Controls.Add(box);
            return box;
        }

        // 普段の起動は前回閉じたフォルダ。ここの開始フォルダは、
        // その記録が無い・開けない時の落とし先で、誤解のないよう
        // 欄のそばにも順序を書く。引数があればそちらが先になる。
        Section(L.T("settingsStartFolder"));
        var startFolder = AddText(16, 600, startPath ?? "");
        var useCurrent = new Button
        {
            Text = L.T("startFolderCurrent"), Left = 632, Top = y,
            Width = Math.Min(368, Theme.ButtonWidth(L.T("startFolderCurrent"), 220)),
            Height = 36, BackColor = Color.FromArgb(25, 25, 25),
            ForeColor = Theme.Fore, FlatStyle = FlatStyle.Flat,
            Enabled = !string.IsNullOrEmpty(currentFolder),
        };
        useCurrent.Click += (_, _) => startFolder.Text = currentFolder ?? "";
        scroll.Controls.Add(useCurrent);
        y += 42;
        var startHint = AddLabel(L.T("startFolderHint"), 16, 984, Theme.Gray, 34);
        startHint.AutoEllipsis = false;
        startHint.Height = Math.Max(34, TextRenderer.MeasureText(
            startHint.Text, form.Font, new Size(startHint.Width, int.MaxValue),
            TextFormatFlags.WordBreak).Height + 4);
        y += startHint.Height + 12;

        Section(L.T("settingsSort"));
        var methods = new[]
        {
            SortKind.Name, SortKind.Extension, SortKind.Date, SortKind.Size,
            SortKind.Attributes, SortKind.None,
        };
        AddLabel(L.T("sortMethod"), 16, 150);
        var method = AddCombo(170, 230, methods.Select(MethodName),
            Array.IndexOf(methods, d.Sort));
        AddLabel(L.T("sortOrder"), 430, 110);
        var order = AddCombo(545, 190,
            new[] { L.T("sortAscending"), L.T("sortDescending") },
            d.Descending ? 1 : 0);
        y += 40;
        // 属性枠の順は固定なので、効かない先頭分類の選択は出さない。
        var folderFirst = AddCheck(L.T("folderFirst"), 16, 760, d.FolderFirst);
        y += 38;
        var classification = AddCheck(L.T("sortCategories"), 16, 760,
            d.Classification);
        y += 38;
        var fullPath = AddCheck(L.T("nameByFullPath"), 16, 360, d.NameByFullPath);
        y += 52;

        Section(L.T("settingsDisplay"));
        var showHidden = AddCheck(L.T("showHidden"), 16, 300, d.ShowHidden);
        var showSystem = AddCheck(L.T("showSystem"), 340, 300, d.ShowSystem);
        y += 38;
        AddLabel(L.T("columns"), 16, 150, Theme.Dir);
        y += 32;
        var columnChecks = new List<(CheckBox Box, Action<bool> Set)>();
        void Column(string key, bool value, Action<bool> set)
        {
            var index = columnChecks.Count;
            if (index > 0 && index % 3 == 0) y += 36;
            columnChecks.Add((AddCheck(L.T(key), 16 + index % 3 * 320, 300, value), set));
        }
        Column("columnSize", d.ColumnSize, x => d.ColumnSize = x);
        Column("modifiedDate", d.ModifiedDate, x => d.ModifiedDate = x);
        Column("modifiedTime", d.ModifiedTime, x => d.ModifiedTime = x);
        Column("createdDate", d.CreatedDate, x => d.CreatedDate = x);
        Column("createdTime", d.CreatedTime, x => d.CreatedTime = x);
        Column("accessedDate", d.AccessedDate, x => d.AccessedDate = x);
        Column("accessedTime", d.AccessedTime, x => d.AccessedTime = x);
        Column("columnAttributes", d.ColumnAttributes, x => d.ColumnAttributes = x);
        y += 46;
        var separate = AddCheck(L.T("separateExtension"), 16, 300, d.SeparateExtension);
        var auto = AddCheck(L.T("autoAdjust"), 340, 660, d.AutoAdjust);
        y += 42;
        AddLabel(L.T("nameMax"), 16, 250);
        var nameMax = AddText(275, 90, d.NameMax.ToString());
        AddLabel(L.T("extensionMax"), 400, 270);
        var extensionMax = AddText(680, 90, d.ExtensionMax.ToString());
        y += 40;
        AddLabel(L.T("fontSize"), 16, 250);
        var mainSizeChoice = FontChoices.Sizes(FontChoices.ListSizes, d.FontSize);
        var mainFontSize = AddCombo(275, 110,
            mainSizeChoice.Items, mainSizeChoice.Selected);
        y += 58;


        // 長い名前のために、右の列をその場で詰められる所。名前の幅は実測か
        // 残り全部なので、固定の名前幅を数字で合わせる必要はない。
        Section(L.T("columnLayout"));
        Button AddButton(string text, int x, int minimum)
        {
            var button = new Button
            {
                Text = text, Left = x, Top = y,
                Width = Theme.ButtonWidth(text, minimum), Height = 36,
                BackColor = Color.FromArgb(25, 25, 25), ForeColor = Theme.Fore,
                FlatStyle = FlatStyle.Flat,
            };
            scroll.Controls.Add(button);
            return button;
        }
        var widenName = AddButton(L.T("widenName"), 16, 230);
        var standardColumns = AddButton(L.T("standardColumns"),
            widenName.Right + 14, 230);
        y += 48;
        var sampleTime = new DateTime(2026, 12, 16, 23, 51, 30);
        (ComboBox Format, TextBox Width) ColumnRow(
            string label, string full, string compact, bool isCompact, int width)
        {
            AddLabel(label, 16, 180);
            var format = AddCombo(205, 330, new[]
            {
                L.T("fullDisplay") + "  " + full,
                L.T("compactDisplay") + "  " + compact,
            }, isCompact ? 1 : 0);
            AddLabel(L.T("columnWidth"), 565, 110);
            var box = AddText(685, 90, width.ToString());
            y += 40;
            return (format, box);
        }
        var sizeColumn = ColumnRow(L.T("columnSize"),
            DisplaySettings.FormatSize(1_234_567_890, false),
            DisplaySettings.FormatSize(1_234_567_890, true),
            d.CompactSize, d.SizeWidth);
        var dateColumn = ColumnRow(L.T("dateColumn"),
            DisplaySettings.FormatDate(sampleTime, false),
            DisplaySettings.FormatDate(sampleTime, true),
            d.CompactDate, d.DateWidth);
        var timeColumn = ColumnRow(L.T("timeColumn"),
            DisplaySettings.FormatTime(sampleTime, false),
            DisplaySettings.FormatTime(sampleTime, true),
            d.CompactTime, d.TimeWidth);
        AddLabel(L.T("columnAttributes") + "  " + L.T("columnWidth"), 16, 250);
        var attributesWidth = AddText(275, 90, d.AttributesWidth.ToString());
        AddLabel(L.T("categoryExtensions") + "  " + L.T("columnWidth"), 400, 250);
        var extensionWidth = AddText(660, 90, d.ExtensionWidth.ToString());
        y += 40;
        AddLabel(L.T("columnLayoutHint"), 16, 984, Theme.Gray, 34);
        y += 38;
        AddLabel(L.T("columnPreview"), 16, 180, Theme.Dir);
        y += 32;
        // 見本は主一覧の部品そのもの。列の計算や省略の仕方が本物とずれない。
        var preview = new FileListControl
        {
            Left = 16, Top = y, Width = 984, Height = 62, TabStop = false,
            SingleColumnOnly = true, // 列の入／切と幅が読める見本のまま
        };
        preview.State = new DisplayState(new[]
        {
            new FileEntry(
                "a-very-long-practice-video-name-that-needs-much-more-room-on-the-screen-2026-12-16.mp4",
                "preview.mp4", false, 1_234_567_890, sampleTime,
                FileAttributes.Archive, Created: sampleTime, Accessed: sampleTime),
            new FileEntry("folder", "preview-folder", true, 0, sampleTime,
                FileAttributes.Directory, Created: sampleTime, Accessed: sampleTime),
        }, 0, new HashSet<string>());
        scroll.Controls.Add(preview);
        y += 78;

        bool ReadColumns(DisplaySettings target)
        {
            var valid = true;
            target.ColumnSize = columnChecks[0].Box.Checked;
            target.ModifiedDate = columnChecks[1].Box.Checked;
            target.ModifiedTime = columnChecks[2].Box.Checked;
            target.CreatedDate = columnChecks[3].Box.Checked;
            target.CreatedTime = columnChecks[4].Box.Checked;
            target.AccessedDate = columnChecks[5].Box.Checked;
            target.AccessedTime = columnChecks[6].Box.Checked;
            target.ColumnAttributes = columnChecks[7].Box.Checked;
            target.SeparateExtension = separate.Checked;
            target.AutoAdjust = auto.Checked;
            target.CompactSize = sizeColumn.Format.SelectedIndex == 1;
            target.CompactDate = dateColumn.Format.SelectedIndex == 1;
            target.CompactTime = timeColumn.Format.SelectedIndex == 1;
            void Width(TextBox box, Action<int> set)
            {
                if (int.TryParse(box.Text, out var width) &&
                    width is >= 24 and <= 500) set(width);
                else valid = false;
            }
            Width(sizeColumn.Width, x => target.SizeWidth = x);
            Width(dateColumn.Width, x => target.DateWidth = x);
            Width(timeColumn.Width, x => target.TimeWidth = x);
            Width(attributesWidth, x => target.AttributesWidth = x);
            Width(extensionWidth, x => target.ExtensionWidth = x);
            return valid;
        }
        void RefreshPreview()
        {
            var shown = d.Clone();
            ReadColumns(shown);
            if (int.TryParse(nameMax.Text, out var n) && n is >= 1 and <= 1000)
                shown.NameMax = n;
            if (int.TryParse(extensionMax.Text, out var e) && e is >= 1 and <= 1000)
                shown.ExtensionMax = e;
            shown.FontSize = FontChoices.ChosenSize(mainFontSize, shown.FontSize);
            preview.Settings = shown;
        }
        void ShowColumns(DisplaySettings value)
        {
            sizeColumn.Format.SelectedIndex = value.CompactSize ? 1 : 0;
            dateColumn.Format.SelectedIndex = value.CompactDate ? 1 : 0;
            timeColumn.Format.SelectedIndex = value.CompactTime ? 1 : 0;
            sizeColumn.Width.Text = value.SizeWidth.ToString();
            dateColumn.Width.Text = value.DateWidth.ToString();
            timeColumn.Width.Text = value.TimeWidth.ToString();
            attributesWidth.Text = value.AttributesWidth.ToString();
            extensionWidth.Text = value.ExtensionWidth.ToString();
            RefreshPreview();
        }
        widenName.Click += (_, _) =>
        {
            var value = d.Clone();
            ReadColumns(value); // 拡張子の幅など、今の入力を残したまま詰める
            value.ApplyCompactColumns();
            ShowColumns(value);
        };
        standardColumns.Click += (_, _) =>
        {
            var value = d.Clone();
            value.ApplyStandardColumns();
            ShowColumns(value);
        };
        foreach (var combo in new[]
                     {
                         sizeColumn.Format, dateColumn.Format, timeColumn.Format,
                         mainFontSize,
                     })
            combo.SelectedIndexChanged += (_, _) => RefreshPreview();
        foreach (var box in new[]
                 {
                     sizeColumn.Width, dateColumn.Width, timeColumn.Width,
                     attributesWidth, extensionWidth, nameMax, extensionMax,
                 })
            box.TextChanged += (_, _) => RefreshPreview();
        foreach (var check in columnChecks.Select(x => x.Box)
                     .Concat(new[] { separate, auto }))
            check.CheckedChanged += (_, _) => RefreshPreview();
        RefreshPreview();

        // テキスト表示（V）のフォントだけ。エディターは本体設定の
        // 一箇所のままで、表示側に別の設定は作らない。
        Section(L.T("settingsViewer"));
        AddLabel(L.T("viewerFont"), 16, 180);
        var nameChoice = FontChoices.Names(d.ViewerFont);
        var viewerFont = AddCombo(205, 330,
            nameChoice.Items, nameChoice.Selected);
        AddLabel(L.T("viewerFontSize"), 565, 140);
        var viewerSizeChoice = FontChoices.Sizes(
            FontChoices.ViewerSizes, d.ViewerFontSize);
        var viewerFontSize = AddCombo(715, 110,
            viewerSizeChoice.Items, viewerSizeChoice.Selected);
        y += 40;
        var viewerWrap = AddCheck(L.T("viewerWrap"), 16, 600, d.ViewerWrap);
        y += 38;
        AddLabel(L.T("viewerFontHint"), 16, 984, Theme.Gray, 34);
        y += 46;

        Section(L.T("settingsCategories"));
        AddLabel(L.T("zipOnlyNote"), 16, 980, Theme.Gray, 34);
        y += 38;
        AddLabel("", 16, 190);
        AddLabel(L.T("categoryColor"), 350, 150, Theme.Gray);
        AddLabel(L.T("categoryExtensions"), 550, 300, Theme.Gray);
        y += 32;

        var rows = new List<(SortCategory Category, ComboBox Place,
            TextBox Color, TextBox Extensions)>();
        foreach (var category in d.Categories)
        {
            AddLabel(CategoryName(category.Id), 16, 190, category.Color);
            var place = AddCombo(215, 120,
                new[] { L.T("categoryFront"), L.T("categoryBack"), L.T("categoryOff") },
                DisplaySettings.IsFixedFrame(category.Id) ? 0 : (int)category.Place);
            // 紫・青・緑・シアンの枠は動かせない。色だけ変えられる。
            place.Enabled = !DisplaySettings.IsFixedFrame(category.Id);
            var color = AddText(350, 130,
                $"{category.Color.R},{category.Color.G},{category.Color.B}");
            var pick = new Button
            {
                Text = "■", Left = 490, Top = y, Width = 42, Height = 30,
                BackColor = Color.FromArgb(25, 25, 25), ForeColor = category.Color,
                FlatStyle = FlatStyle.Flat, TabStop = false,
            };
            pick.Click += (_, _) =>
            {
                using var dialog = new ColorDialog
                {
                    FullOpen = true,
                    Color = DisplaySettings.TryParseColor(color.Text, out var c)
                        ? c : category.Color,
                };
                if (dialog.ShowDialog(form) != DialogResult.OK) return;
                color.Text = $"{dialog.Color.R},{dialog.Color.G},{dialog.Color.B}";
                pick.ForeColor = dialog.Color;
            };
            scroll.Controls.Add(pick);
            var hasExtensions = category.Id is "list" or "archive" or "executable" ||
                category.Id.StartsWith("user", StringComparison.Ordinal);
            var extensions = AddText(550, 450,
                string.Join(";", category.Extensions), hasExtensions);
            rows.Add((category, place, color, extensions));
            y += 38;
        }
        y += 10;
        AddLabel(L.T("settingsHint"), 16, 980, Theme.Gray, 34);
        y += 50;
        scroll.AutoScrollMinSize = new Size(1020, y);

        var ok = new Button
        {
            Text = L.T("ok"), Width = Theme.ButtonWidth(L.T("ok"), 130),
            Height = 38, Top = 10, BackColor = Theme.Back, ForeColor = Theme.Fore,
            FlatStyle = FlatStyle.Flat, DialogResult = DialogResult.OK,
        };
        var cancel = new Button
        {
            Text = L.T("cancel"), Width = Theme.ButtonWidth(L.T("cancel"), 130),
            Height = 38, Top = 10, BackColor = Theme.Back, ForeColor = Theme.Fore,
            FlatStyle = FlatStyle.Flat, DialogResult = DialogResult.Cancel,
        };
        bottom.Controls.Add(ok);
        bottom.Controls.Add(cancel);
        void PlaceButtons()
        {
            cancel.Left = Math.Max(10, bottom.ClientSize.Width - cancel.Width - 16);
            ok.Left = Math.Max(10, cancel.Left - ok.Width - 12);
        }
        bottom.Resize += (_, _) => PlaceButtons();
        PlaceButtons();
        form.AcceptButton = ok;
        form.CancelButton = cancel;

        if (form.ShowDialog(owner) != DialogResult.OK) return null;

        var invalid = false;
        d.Sort = methods[Math.Clamp(method.SelectedIndex, 0, methods.Length - 1)];
        d.Descending = order.SelectedIndex == 1;
        d.FolderFirst = folderFirst.Checked;
        d.Classification = classification.Checked;
        d.NameByFullPath = fullPath.Checked;
        d.ShowHidden = showHidden.Checked;
        d.ShowSystem = showSystem.Checked;
        if (!ReadColumns(d)) invalid = true;
        if (int.TryParse(nameMax.Text, out var n) && n is >= 1 and <= 1000)
            d.NameMax = n;
        else invalid = true;
        if (int.TryParse(extensionMax.Text, out var e) && e is >= 1 and <= 1000)
            d.ExtensionMax = e;
        else invalid = true;
        foreach (var row in rows)
        {
            if (!DisplaySettings.IsFixedFrame(row.Category.Id))
                row.Category.Place =
                    (CategoryPlace)Math.Clamp(row.Place.SelectedIndex, 0, 2);
            if (DisplaySettings.TryParseColor(row.Color.Text, out var color))
                row.Category.Color = color;
            else invalid = true;
            if (row.Extensions.Enabled)
            {
                if (DisplaySettings.NormalizeExtensions(row.Extensions.Text) is { } ext)
                    row.Category.Extensions = ext;
                else invalid = true;
            }
        }
        // フォント名も大きさも一覧から選ぶ形だけなので、ここへ来る
        // 値は常に範囲内。候補に無い名前・大きさが設定ファイルに
        // 残っていた場合も、候補へ足してあるので落とさない。
        d.ViewerFont = FontChoices.ChosenName(viewerFont);
        d.ViewerFontSize =
            FontChoices.ChosenSize(viewerFontSize, d.ViewerFontSize);
        d.ViewerWrap = viewerWrap.Checked;
        d.FontSize = FontChoices.ChosenSize(mainFontSize, d.FontSize);
        var start = startFolder.Text.Trim();
        return (d, invalid, start.Length == 0 ? null : start);
    }

    public static string MethodName(SortKind kind) => L.T(kind switch
    {
        SortKind.Extension => "sortExtension",
        SortKind.Date => "sortDate",
        SortKind.Size => "sortSize",
        SortKind.Attributes => "sortAttributes",
        SortKind.None => "sortNone",
        _ => "sortName",
    });

    private static string CategoryName(string id) => id switch
    {
        "directory" => L.T("categoryDirectory"),
        "file" => L.T("categoryFile"),
        "system" => L.T("categorySystem"),
        "hidden" => L.T("categoryHidden"),
        "readonly" => L.T("categoryReadOnly"),
        "list" => L.T("categoryList"),
        "archive" => L.T("categoryArchive"),
        "executable" => L.T("categoryExecutable"),
        _ => L.F("categoryUser", id[4..]),
    };
}

/// <summary>Sの次の一文字で即座に変える、小さい黒い選択。</summary>
internal static class SortPrompt
{
    public static char? Show(IWin32Window owner, DisplaySettings settings)
    {
        var rows = new (char Key, string Text, bool Current)[]
        {
            ('N', L.T("sortName"), settings.Sort == SortKind.Name),
            ('E', L.T("sortExtension"), settings.Sort == SortKind.Extension),
            ('D', L.T("sortDate"), settings.Sort == SortKind.Date),
            ('S', L.T("sortSize"), settings.Sort == SortKind.Size),
            ('A', L.T("sortAttributes"), settings.Sort == SortKind.Attributes),
            ('C', L.T("sortNone"), settings.Sort == SortKind.None),
            ('F', L.T("sortAscending"), !settings.Descending),
            ('B', L.T("sortDescending"), settings.Descending),
        };
        using var form = Theme.DarkForm(
            L.T("sort") + "  " + L.F("sortCurrent",
                SettingsDialog.MethodName(settings.Sort),
                L.T(settings.Descending ? "sortDescending" : "sortAscending")),
            520, 390);
        WindowMemory.Attach(form, "window-sort.txt", rememberSize: true);
        form.ImeMode = ImeMode.Disable;
        var list = new ListBox
        {
            Dock = DockStyle.Fill, BackColor = Theme.Back, ForeColor = Theme.Fore,
            Font = Theme.Mono(13f), BorderStyle = BorderStyle.None,
            IntegralHeight = false, ImeMode = ImeMode.Disable,
        };
        foreach (var row in rows)
            list.Items.Add($"{(row.Current ? "●" : " ")} {row.Key}  {row.Text}");
        list.SelectedIndex = Math.Max(0, Array.FindIndex(rows, x =>
            x.Current && x.Key is not ('F' or 'B')));
        form.Controls.Add(list);
        char? result = null;
        void Choose(int i)
        {
            if (i < 0 || i >= rows.Length) return;
            result = rows[i].Key;
            form.DialogResult = DialogResult.OK;
        }
        form.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { Choose(list.SelectedIndex); e.Handled = true; }
            else if (e.KeyCode == Keys.Escape)
            {
                form.DialogResult = DialogResult.Cancel;
                e.Handled = true;
            }
            else if (!e.Control && !e.Alt && e.KeyCode is >= Keys.A and <= Keys.Z)
            {
                var i = Array.FindIndex(rows, x => x.Key == (char)e.KeyCode);
                if (i >= 0) { Choose(i); e.Handled = true; e.SuppressKeyPress = true; }
            }
        };
        list.DoubleClick += (_, _) => Choose(list.SelectedIndex);
        form.Shown += (_, _) => list.Focus();
        return form.ShowDialog(owner) == DialogResult.OK ? result : null;
    }
}
