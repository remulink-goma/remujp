namespace REMUJP;

/// <summary>
/// F検索の結果窓。Pyxis／Zeroと同じく、本体の窓ではなくコピー等の
/// 小窓と同じ流儀の別の小さな窓に、相対パス付きで一覧を出す
/// （v0.1.51までは本体の一覧へ差し込んでいた）。本体の窓は検索前の
/// 状態のまま残る。Enterは本体と同じく「開く」: ファイルは関連付け
/// 等で開き（結果窓は開いたまま残るので、並んだ結果を続けて開ける）、
/// フォルダの結果だけはそのフォルダへ本体が移って結果窓は閉じる
/// （v0.1.68で変更。それまではファイルでも移動だけだった）。
/// Escは結果窓を閉じるだけで、本体には触らない。
///
/// v0.1.53: 枠をドラッグで拡縮できる普通の窓にし、大きさと位置は
/// window-search.txt に覚える（行き先窓と同じ流儀）。あわせて、
/// この窓の中でも本体と同じキー作法でファイル操作ができるように
/// した: Spaceマーク、Cコピー、M移動、D削除、N名前変更。
/// v0.1.69: 全マークも本体と同じ作法で付けた（Homeはファイルだけ、
/// Ctrl+Aはフォルダも含めて切替、Shiftで反転）。
/// v0.1.70: 一覧の見た目を本体に合わせた。標準のリスト部品の素の
/// 描画（青い反転と「■」の印）をやめ、本体の一覧と同じ流儀で自前で
/// 描く: カーソル行は本体と同じ色で塗り、マークは「＞」を本体と
/// 同じ色で左に描き、小さいアイコンと、種類ごとの名前の色（本体の
/// 表示設定そのもの）を使う。行き先
/// 指定や確認は本体窓の既存ダイアログをそのまま使い（Ops経由）、
/// 操作後は実物に合わせて一覧を直す（移動・削除した行は消え、
/// 名前変更は新しい名前で残る）。対象は見えているマーク、
/// 無ければカーソルの1件（本体と同じ選び方）。
/// v0.1.97: E（編集）とV（表示）も本体と同じ作法で効くように
/// した（それまでは結果窓のキー処理に無く、押しても何も起き
/// なかった）。行き先は FilerCore.SearchOpenFor、開く判定は
/// 本体側の OpenDecided（Ops.OpenAction 経由）。
/// </summary>
internal sealed class SearchResultsWindow : Form
{
    /// <summary>
    /// 本体窓にやってもらう操作。行き先ダイアログ・進捗・失敗一覧は
    /// 本体側の既存の仕組みが持ち、終わったら completed で結果を
    /// 返してもらう。notice はこの窓の下の行へ出す言葉。
    /// </summary>
    internal sealed record Ops(
        Action<Form, IReadOnlyList<FileEntry>, bool, Action<string>,
            Action<OperationResult>> CopyMove,
        Action<Form, IReadOnlyList<FileEntry>, bool, Action<string>,
            Action<OperationResult>> Delete,
        Action<Form, FileEntry, Action<string>> Open,
        Action<Form, FileEntry, string, Action<string>> OpenAction);

    private readonly List<FileEntry> _results;
    private readonly HashSet<string> _marks = new(FilerCore.PathComparer);
    private readonly string _root;
    private readonly string _baseDir;
    private readonly Action<FileEntry> _jump;
    private readonly Ops _ops;
    private readonly Func<FileEntry, Color> _colorOf;
    private readonly ListBox _list = new();
    private readonly Label _status = new();
    private readonly NormalWindowBounds _normalBounds = new();
    private readonly System.Windows.Forms.Timer _windowTimer = new() { Interval = 600 };
    private bool _shown;

    public SearchResultsWindow(Form owner, IReadOnlyList<FileEntry> results,
        string root, string baseDir, Action<FileEntry> jump, Ops ops,
        Func<FileEntry, Color> colorOf)
    {
        _results = new List<FileEntry>(results);
        _root = root;
        _baseDir = baseDir;
        _jump = jump;
        _ops = ops;
        _colorOf = colorOf;
        // 固有アイコンが裏で届いたら描き直す（本体の一覧と同じ）。
        ShellIcons.IconReady += OnIconReady;
        FormClosed += (_, _) => ShellIcons.IconReady -= OnIconReady;
        Text = L.F("searchFound", results.Count);
        Theme.ApplyIcon(this);
        BackColor = Theme.Back;
        ForeColor = Theme.Fore;
        Font = Theme.Mono(11f);
        var defaults = SearchResultsWindowPlacement.DefaultBounds;
        Width = defaults.Width;
        Height = defaults.Height;
        Theme.ApplyLanguage(this);
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        KeyPreview = true;
        ImeMode = ImeMode.Disable;
        // FixedDialog はやめ、枠で拡縮できる普通の窓にする（行き先窓と同じ）。

        _list.Dock = DockStyle.Fill;
        _list.BackColor = Theme.Back;
        _list.ForeColor = Theme.Fore;
        _list.Font = Theme.Mono(12f);
        _list.BorderStyle = BorderStyle.None;
        _list.IntegralHeight = false;
        _list.HorizontalScrollbar = true;
        _list.TabStop = true;
        _list.ImeMode = ImeMode.Disable;
        // 見た目は本体の一覧と同じ流儀で自前で描く（OnDrawItem）。
        // 行の高さも本体と同じ計算（フォントの高さ+3、最低18）。
        _list.DrawMode = DrawMode.OwnerDrawFixed;
        _list.ItemHeight = Math.Max(18, _list.Font.Height + 3);
        _list.DrawItem += OnDrawItem;
        RebuildList(0);
        _list.DoubleClick += (_, _) => OpenOrJumpCurrent();
        _list.KeyDown += OnListKeyDown;

        _status.Text = L.T("searchResultsHint");
        _status.Dock = DockStyle.Fill;
        _status.ForeColor = Theme.Gray;
        _status.Font = Theme.Mono(11f);
        _status.Padding = new Padding(10, 8, 10, 0);
        _status.AutoEllipsis = true;
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2,
            BackColor = Theme.Back, Margin = new Padding(0), Padding = new Padding(0),
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        layout.Controls.Add(_list, 0, 0);
        layout.Controls.Add(_status, 0, 1);
        Controls.Add(layout);

        KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Escape) return;
            e.Handled = e.SuppressKeyPress = true;
            Close();
        };

        // 前回の大きさと位置があれば、親の中央ではなくそこへ出す。
        try
        {
            var screens = Screen.AllScreens
                .OrderByDescending(s => s.Primary)
                .Select(s => new WindowRect(s.WorkingArea.X, s.WorkingArea.Y,
                    s.WorkingArea.Width, s.WorkingArea.Height))
                .ToArray();
            if (SearchResultsWindowPlacement.Load(baseDir, screens) is { } saved)
            {
                StartPosition = FormStartPosition.Manual;
                Bounds = new Rectangle(saved.X, saved.Y, saved.Width, saved.Height);
            }
        }
        catch { /* 読めなくても既定の大きさで開く */ }

        _windowTimer.Tick += (_, _) => { _windowTimer.Stop(); SaveWindowPlacement(); };
        LocationChanged += (_, _) => WindowMoved();
        SizeChanged += (_, _) => WindowMoved();
        FormClosing += (_, _) =>
        {
            _windowTimer.Stop();
            if (_shown) RememberCurrentBounds();
            SaveWindowPlacement();
        };
        Shown += (_, _) =>
        {
            _shown = true;
            RememberCurrentBounds();
            _list.Focus();
        };
    }

    private void RememberCurrentBounds() =>
        _normalBounds.Observe(
            new WindowRect(Bounds.X, Bounds.Y, Bounds.Width, Bounds.Height),
            WindowState == FormWindowState.Normal);

    private void WindowMoved()
    {
        if (!_shown) return; // 初期配置の途中の座標は覚えない
        RememberCurrentBounds();
        _windowTimer.Stop();
        _windowTimer.Start();
    }

    private void SaveWindowPlacement()
    {
        if (_normalBounds.Current is { } bounds)
            SearchResultsWindowPlacement.Save(_baseDir, bounds);
    }

    /// <summary>一覧の1行。フォルダは末尾の区切り、マークは印で分かるようにする。</summary>
    internal static string DisplayText(FileEntry entry) =>
        entry.IsDirectory
            ? entry.Name + Path.DirectorySeparatorChar
            : entry.Name;

    private void OnIconReady()
    {
        if (IsDisposed || !IsHandleCreated) return;
        try { BeginInvoke(new Action(() => _list.Invalidate())); } catch { }
    }

    // マークは文字ではなく描画で出す（本体と同じ「＞」）ので、行の
    // 文字列自体には印を付けない。
    private string RowText(FileEntry entry) => DisplayText(entry);

    /// <summary>
    /// 本体の一覧（FileListControl.DrawItem）と同じ流儀の描画:
    /// カーソル行はその項目の種類の色でアイコンの位置から塗り、
    /// マークは左に「＞」を Theme.Mark で描き、小さいアイコンを
    /// 挟んで、名前は種類ごとの色（本体の表示設定からもらう）で描く。
    /// </summary>
    private void OnDrawItem(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= _results.Count) return;
        var entry = _results[e.Index];
        var g = e.Graphics;
        var selected = (e.State & DrawItemState.Selected) != 0;
        const int iconX = 26; // 本体の一覧と同じ置き場所
        using (var brush = new SolidBrush(Theme.Back))
            g.FillRectangle(brush, e.Bounds);
        if (selected)
        {
            // 本体と同じく、面はアイコンの位置から塗り、左端の
            // マークの帯は残す（マークは常に黄色）。面の色は
            // Zeroと同じく、その項目の種類の色。
            using var brush = new SolidBrush(_colorOf(entry));
            g.FillRectangle(brush, new Rectangle(e.Bounds.X + iconX, e.Bounds.Y,
                e.Bounds.Width - iconX, e.Bounds.Height));
        }
        if (_marks.Contains(entry.FullPath))
            TextRenderer.DrawText(g, "＞", _list.Font,
                new Point(e.Bounds.X + 2, e.Bounds.Y + 1),
                Theme.Mark);
        if (ShellIcons.Of(entry) is { } icon)
        {
            var side = Math.Min(icon.Width, e.Bounds.Height - 2);
            try
            {
                g.DrawImage(icon, new Rectangle(
                    e.Bounds.X + iconX, e.Bounds.Y + (e.Bounds.Height - side) / 2,
                    side, side));
            }
            catch { }
        }
        var nameX = e.Bounds.X + iconX + Math.Max(24, e.Bounds.Height);
        TextRenderer.DrawText(g, DisplayText(entry), _list.Font,
            new Rectangle(nameX, e.Bounds.Y + 1,
                e.Bounds.Width - (nameX - e.Bounds.X), e.Bounds.Height),
            selected ? Theme.CursorFore : _colorOf(entry),
            TextFormatFlags.Left | TextFormatFlags.NoPrefix |
            TextFormatFlags.EndEllipsis);
    }

    private void RebuildList(int selectIndex)
    {
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var entry in _results) _list.Items.Add(RowText(entry));
        if (_results.Count > 0)
            _list.SelectedIndex = Math.Clamp(selectIndex, 0, _results.Count - 1);
        _list.EndUpdate();
        Text = L.F("searchFound", _results.Count);
    }

    private void RefreshRow(int index)
    {
        if (index < 0 || index >= _results.Count) return;
        _list.Items[index] = RowText(_results[index]);
        // 自前描画では、マークの「＞」は文字列ではなく描画で出すので、
        // 行の再描画を明示する。
        _list.Invalidate(_list.GetItemRectangle(index));
    }

    private void SetMessage(string message) => _status.Text = message;

    private FileEntry? Current =>
        _list.SelectedIndex >= 0 && _list.SelectedIndex < _results.Count
            ? _results[_list.SelectedIndex] : null;

    /// <summary>操作対象は、見えているマーク。無ければカーソルの1件（本体と同じ）。</summary>
    private IReadOnlyList<FileEntry> Selected() =>
        FilerCore.SelectedItems(new DisplayState(
            _results,
            _list.SelectedIndex,
            _marks));

    private void OnListKeyDown(object? sender, KeyEventArgs e)
    {
        // 全マークは本体と同じ作法: Homeはファイルだけ、Ctrl+Aは
        // フォルダも含めて、どちらも切替（全部付いていれば全部外す）。
        // Shiftを付けると反転（付いているものは外れ、外れているものが付く）。
        if (e.KeyCode == Keys.Home)
        {
            e.Handled = e.SuppressKeyPress = true;
            ToggleAllMarks(filesOnly: true, reverse: e.Shift);
            return;
        }
        if (e.Control && e.KeyCode == Keys.A)
        {
            e.Handled = e.SuppressKeyPress = true;
            ToggleAllMarks(filesOnly: false, reverse: e.Shift);
            return;
        }
        switch (e.KeyCode)
        {
            case Keys.Enter:
                e.Handled = e.SuppressKeyPress = true;
                OpenOrJumpCurrent();
                return;
            case Keys.Escape:
                e.Handled = e.SuppressKeyPress = true;
                Close();
                return;
            case Keys.Space:
                e.Handled = e.SuppressKeyPress = true;
                ToggleMark();
                return;
        }
        if (e.Control || e.Alt) return;
        switch (e.KeyCode)
        {
            case Keys.C:
                e.Handled = e.SuppressKeyPress = true;
                StartCopyMove(move: false);
                break;
            case Keys.M:
                e.Handled = e.SuppressKeyPress = true;
                StartCopyMove(move: true);
                break;
            case Keys.D:
                e.Handled = e.SuppressKeyPress = true;
                StartDelete();
                break;
            case Keys.N:
                e.Handled = e.SuppressKeyPress = true;
                RenameCurrent();
                break;
            case Keys.E:
                e.Handled = e.SuppressKeyPress = true;
                OpenEditOrView('E');
                break;
            case Keys.V:
                e.Handled = e.SuppressKeyPress = true;
                OpenEditOrView('V');
                break;
        }
    }

    /// <summary>
    /// E（編集）／V（表示）。行き先の決め方は FilerCore.SearchOpenFor
    /// （本体と同じ作法）で、開く判定と確認は本体側（Ops.OpenAction、
    /// 本体の OpenDecided）に任せる。Vでフォルダの時は Enter と
    /// 同じくそのフォルダへ本体が移って結果窓は閉じる。Eで
    /// フォルダの時は何もしない（本体の編集と同じ）。
    /// </summary>
    private void OpenEditOrView(char key)
    {
        switch (FilerCore.SearchOpenFor(key, Current))
        {
            case FilerCore.SearchOpen.Edit:
                _ops.OpenAction(this, Current!, "E", SetMessage);
                break;
            case FilerCore.SearchOpen.View:
                _ops.OpenAction(this, Current!, "V", SetMessage);
                break;
            case FilerCore.SearchOpen.Jump:
                JumpCurrent();
                break;
        }
    }

    private void ToggleAllMarks(bool filesOnly, bool reverse)
    {
        var updated = FilerCore.ToggleVisibleMarks(
            new DisplayState(_results, _list.SelectedIndex, _marks),
            filesOnly, reverse);
        _marks.Clear();
        _marks.UnionWith(updated);
        RebuildList(_list.SelectedIndex);
        _list.Focus();
    }

    private void ToggleMark()
    {
        if (Current is not { } item) return;
        if (!_marks.Remove(item.FullPath)) _marks.Add(item.FullPath);
        RefreshRow(_list.SelectedIndex);
        // 本体と同じく、マークしたら1行下へ（一番下では一番上へ回る）。
        if (_results.Count > 0)
            _list.SelectedIndex = (_list.SelectedIndex + 1) % _results.Count;
    }

    private void StartCopyMove(bool move)
    {
        var items = Selected();
        if (items.Count == 0) return;
        _ops.CopyMove(this, items, move, SetMessage, _ => AfterOperation());
    }

    private void StartDelete()
    {
        var items = Selected();
        if (items.Count == 0) return;
        _ops.Delete(this, items, _marks.Count > 0, SetMessage,
            _ => AfterOperation());
    }

    /// <summary>
    /// コピー／移動／削除の後。実物が元の場所に無い行（移動で出て
    /// いった・削除された）を落とし、消えた行のマークも外す。
    /// コピーは元が残るので一覧もそのまま。
    /// </summary>
    private void AfterOperation()
    {
        if (IsDisposed) return;
        var cursorPath = Current?.FullPath;
        var kept = FilerCore.PruneSearchResults(_results,
            p => File.Exists(p) || Directory.Exists(p));
        _results.Clear();
        _results.AddRange(kept);
        _marks.RemoveWhere(p => !_results.Any(x => FilerCore.PathComparer.Equals(x.FullPath, p)));
        var index = cursorPath is null ? 0
            : _results.FindIndex(x => FilerCore.PathComparer.Equals(x.FullPath, cursorPath));
        RebuildList(Math.Max(index, 0));
        _list.Focus();
    }

    private void RenameCurrent()
    {
        if (Current is not { } item) return;
        var parent = FilerCore.ParentOf(item.FullPath);
        if (parent is null) return;
        // 結果の Name は相対パスなので、変更窓と共有判定には実名の
        // 項目として渡す（ItemRename は Name を今の名前として扱う）。
        var named = item with { Name = Path.GetFileName(item.FullPath) };
        var name = TextPrompt.Show(this, L.T("rename"), L.T("newName"), named.Name,
            RenameSelection.Length(named.Name, item.IsDirectory));
        var renamed = ItemRename.Rename(parent, named, name);
        if (renamed.Error is { } error) { SetMessage(error); return; }
        if (renamed.Path is not { } newPath) return; // キャンセル・同じ名前は無言
        var updated = FilerCore.SearchResultsAfterRename(
            _results, _root, item.FullPath, newPath);
        if (_marks.Remove(item.FullPath)) _marks.Add(newPath);
        _results.Clear();
        _results.AddRange(updated);
        RebuildList(_results.FindIndex(
            x => FilerCore.PathComparer.Equals(x.FullPath, newPath)));
        _list.Focus();
    }

    /// <summary>
    /// Enter／ダブルクリック。本体と同じく、ファイルは開く（本体側の
    /// 判定・実行窓・関連付けをそのまま使う）。結果窓は閉じないので、
    /// 並んだ結果を続けて開ける。フォルダだけは今までどおり、その
    /// フォルダへ本体が移って結果窓は閉じる。
    /// </summary>
    private void OpenOrJumpCurrent()
    {
        if (Current is not { } item) return;
        if (item.IsDirectory) { JumpCurrent(); return; }
        _ops.Open(this, item, SetMessage);
    }

    private void JumpCurrent()
    {
        var i = _list.SelectedIndex;
        if (i < 0 || i >= _results.Count) return;
        var entry = _results[i];
        Close();
        _jump(entry);
    }
}
