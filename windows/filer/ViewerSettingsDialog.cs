using System.Drawing.Text;

namespace REMUJP;

/// <summary>
/// フォント名と大きさの選択肢。名前を文字で打つ形では、PCに
/// どんなフォントがあるか分からず実際には選べないので、名前は
/// インストール済みの一覧から、大きさは決まった候補から選ぶ形に
/// そろえる。本体の表示設定とビューアー専用設定の両方で使う。
/// 手書きのdisplay.txt等で候補に無い値が入っていた時は、その値を
/// 候補へ足して選ばれた状態にする（黙って落とさない）。
/// </summary>
internal static class FontChoices
{
    public static readonly int[] ViewerSizes =
        { 8, 9, 10, 11, 12, 14, 16, 18, 20, 24, 28, 32, 36, 48 };
    public static readonly int[] ListSizes =
        { 8, 9, 10, 11, 12, 14, 16, 18, 20, 24, 28, 32 };

    public static (string[] Items, int Selected) Sizes(int[] candidates, int current)
    {
        var values = candidates.Contains(current)
            ? candidates
            : candidates.Append(current).OrderBy(x => x).ToArray();
        return (values.Select(x => x.ToString()).ToArray(),
            Array.IndexOf(values, current));
    }

    public static int ChosenSize(ComboBox combo, int fallback) =>
        int.TryParse(combo.SelectedItem?.ToString(), out var size)
            ? size : fallback;

    /// <summary>先頭は「（既定）」＝言語ごとの標準フォント（保存値は空）。</summary>
    public static (string[] Items, int Selected) Names(string current)
    {
        var items = new List<string> { L.T("viewerFontDefault") };
        try
        {
            using var fonts = new InstalledFontCollection();
            items.AddRange(fonts.Families.Select(f => f.Name)
                .Where(n => n.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase));
        }
        catch { /* 一覧が取れなくても既定だけは選べる形で開く */ }
        var selected = 0;
        if (current.Length > 0)
        {
            selected = items.FindIndex(x =>
                string.Equals(x, current, StringComparison.OrdinalIgnoreCase));
            if (selected < 0)
            {
                items.Add(current); // そのPCに無い名前も、値は落とさない
                selected = items.Count - 1;
            }
        }
        return (items.ToArray(), selected);
    }

    public static string ChosenName(ComboBox combo) =>
        combo.SelectedIndex <= 0 ? "" : combo.SelectedItem?.ToString() ?? "";
}

/// <summary>
/// ビューアー専用の小さい設定。本体の「表示の設定」全体を出すと
/// 関係ない項目で混乱するので、ビューアーの表示に関する3項目
/// （フォント名・大きさ・折り返し）だけを切り取る。保存先は本体と
/// 同じdisplay.txtで、同じ項目を両方から触れる。
/// </summary>
internal static class ViewerSettingsDialog
{
    public static bool Show(IWin32Window owner, DisplaySettings settings)
    {
        using var form = Theme.DarkForm(L.T("settingsViewer"), 620, 340);
        WindowMemory.Attach(form, "window-viewer-settings.txt",
            rememberSize: false);
        var bottom = new Panel
        {
            Dock = DockStyle.Bottom, Height = 58, BackColor = Theme.BarBack,
        };
        form.Controls.Add(bottom);

        ComboBox AddCombo(int x, int y, int width, string[] items, int selected)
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
            form.Controls.Add(combo);
            return combo;
        }
        Label AddLabel(string text, int x, int y, int width, Color? color = null)
        {
            var label = new Label
            {
                Text = text, Left = x, Top = y, Width = width, Height = 28,
                ForeColor = color ?? Theme.Fore, BackColor = Theme.Back,
                AutoEllipsis = true,
            };
            form.Controls.Add(label);
            return label;
        }

        AddLabel(L.T("viewerFont"), 16, 18, 150);
        var nameChoice = FontChoices.Names(settings.ViewerFont);
        var name = AddCombo(180, 16, 400, nameChoice.Items, nameChoice.Selected);
        AddLabel(L.T("viewerFontSize"), 16, 60, 150);
        var sizeChoice = FontChoices.Sizes(
            FontChoices.ViewerSizes, settings.ViewerFontSize);
        var size = AddCombo(180, 58, 110, sizeChoice.Items, sizeChoice.Selected);
        var wrap = new CheckBox
        {
            Text = L.T("viewerWrap"), Left = 16, Top = 100, Width = 500,
            Height = 30, Checked = settings.ViewerWrap,
            ForeColor = Theme.Fore, BackColor = Theme.Back,
            FlatStyle = FlatStyle.Flat,
        };
        form.Controls.Add(wrap);
        AddLabel(L.T("viewerFontHint"), 16, 140, 570, Theme.Gray);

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

        if (form.ShowDialog(owner) != DialogResult.OK) return false;
        settings.ViewerFont = FontChoices.ChosenName(name);
        settings.ViewerFontSize =
            FontChoices.ChosenSize(size, settings.ViewerFontSize);
        settings.ViewerWrap = wrap.Checked;
        return true;
    }
}
