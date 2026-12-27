namespace REMUJP;

/// <summary>
/// 操作でできなかった項目を、終わってからまとめて1回だけ出す窓。
/// 本人の決め（2026-12-18）: 処理は失敗しても止めずに最後まで進め、
/// 終わってから失敗したファイル名と理由を一覧で1回だけ表示する。
/// 1件ごとにダイアログで止めない。これまでは結果が本体窓の一番下の
/// 1行にしか出ず、ロック中のファイルの移動が無言で終わったように
/// 見えた（2026-12-18実機報告）。Esc／Enter／×で閉じるだけの窓で、
/// 本体の状態には触らない。
/// </summary>
internal sealed class OperationProblemsWindow : Form
{
    private readonly ListBox _list = new();

    private OperationProblemsWindow(IReadOnlyList<string> problems)
    {
        Text = L.F("problemsTitle", problems.Count);
        Theme.ApplyIcon(this);
        BackColor = Theme.Back;
        ForeColor = Theme.Fore;
        Font = Theme.Mono(11f);
        Width = 760;
        Height = 420;
        Theme.ApplyLanguage(this);
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        KeyPreview = true;
        ImeMode = ImeMode.Disable;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        // 固定大きさの窓なので、場所だけ前回を覚える。
        WindowMemory.Attach(this, "window-problems.txt", rememberSize: false);

        _list.Dock = DockStyle.Fill;
        _list.BackColor = Theme.Back;
        _list.ForeColor = Theme.Fore;
        _list.Font = Theme.Mono(12f);
        _list.BorderStyle = BorderStyle.None;
        _list.IntegralHeight = false;
        _list.HorizontalScrollbar = true;
        _list.TabStop = true;
        foreach (var problem in problems) _list.Items.Add(problem);
        _list.KeyDown += (_, e) =>
        {
            if (e.KeyCode is Keys.Enter or Keys.Escape)
            {
                e.Handled = e.SuppressKeyPress = true;
                Close();
            }
        };

        var hint = new Label
        {
            Text = L.T("problemsHint"), Dock = DockStyle.Fill,
            ForeColor = Theme.Gray, Font = Theme.Mono(11f),
            Padding = new Padding(10, 8, 10, 0),
        };
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2,
            BackColor = Theme.Back, Margin = new Padding(0), Padding = new Padding(0),
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        layout.Controls.Add(_list, 0, 0);
        layout.Controls.Add(hint, 0, 1);
        Controls.Add(layout);

        KeyDown += (_, e) =>
        {
            if (e.KeyCode is Keys.Enter or Keys.Escape)
            {
                e.Handled = e.SuppressKeyPress = true;
                Close();
            }
        };
        Shown += (_, _) => _list.Focus();
    }

    /// <summary>
    /// 失敗が1件でもあれば、まとめて1回だけモーダルで出す。
    /// 失敗が無ければ何もしない。呼び出し側は結果の要約行も従来どおり出す。
    /// </summary>
    public static void ShowIfAny(Form owner, OperationResult result)
    {
        if (result.Problems.Count == 0) return;
        using var window = new OperationProblemsWindow(result.Problems);
        window.ShowDialog(owner);
    }
}
