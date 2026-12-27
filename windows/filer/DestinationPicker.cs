using System.Collections.Specialized;

namespace REMUJP;

/// <summary>
/// 行き先窓が主窓と分け合うものへの入口。履歴は主窓と同じ1本ずつ、
/// 番号ジャンプは主窓の覚えた場所そのまま、V／Eの開く判定と
/// インターネット印の確認は主窓の同じ処理。別方式は作らない。
/// </summary>
internal sealed record PickerHost(
    FilerConfig? Config = null,
    IReadOnlyList<string>? SearchHistory = null,
    Func<string, IReadOnlyList<string>>? RecordSearch = null,
    Func<string, IReadOnlyList<string>>? RecordFolder = null,
    Dictionary<int, string>? Numbered = null,
    Action? DisplayChanged = null,
    Action<Form, string, FileEntry, string, Action<string>>? OpenItem = null,
    Action<string, FileEntry, Action<string>>? ViewItem = null,
    Func<string?>? BusyReason = null);

/// <summary>
/// コピー・移動先を選ぶほぼ普通の大きさのファイラー画面。入力欄を空のままEnterした
/// 時だけ出る。主画面と同じ一覧部品と表示の組み直しを使う。
/// 本人の訂正（2026-12-17）で「普通の窓でできることはほぼできる」
/// まで広げた。移動（J／L／H／数字／履歴／番号ジャンプ／戻る・進む）、
/// 表示（S／F5〜F8／Y）、探す（F、I／@のインクリメンタルサーチ、
/// F1キー一覧）、マーク類、行き先での片付け（K、N、確認付きのD、
/// V、E、A、Alt+Enter、B、Ctrl+C／X、Ctrl+T、Ctrl+E）まで、
/// 主窓と同じ部品・同じ確認で効く。
///
/// 「ほぼ」で止めるのは、進行中のコピー／移動と入れ子になるC／Mと
/// Ctrl+V・ドラッグ＆ドロップ、実行のR／XとファイルのEnter、
/// ランチャーのZ、圧縮／解凍のP／U、窓操作（Tab／F2／F3／Ctrl+W）、
/// Explorerの右クリックメニュー、キーを持たない設定窓。
/// ファイルのEnterで何も開かないので、Enterから実行へはつながらない。
/// 削除等の操作中はこの窓の決定もキャンセルも受け付けず、Escは
/// 中止だけにするので、片付けと転送が重なることはない。
/// Escは内側から抜ける（操作中止→サーチ→絞り込み解除→窓）。
///
/// 行き先はカーソルの項目ではなく、今表示しているフォルダ。
/// 知らないと使えない操作なので、Shift+Returnは下にはっきり書く。
/// 読み込みは画面の外で行い、開けない場所では今のフォルダに残る。
/// ネットワークや他のドライブを自動で探すことはしない。
///
/// 大きさと位置は主窓とは別の window-picker.txt に覚える。初回だけ
/// 親より少し小さい既定で、自分で変えた通常時の大きさが次回も出る。
/// 決定・キャンセル・Esc・×のどれで閉じても、最後の通常時の矩形を
/// 保存する。書けなくても選択は止めない。
/// </summary>
internal sealed class DestinationPicker : Form
{
    private readonly FileListControl _list = new() { Dock = DockStyle.Fill };
    private readonly HeaderLine _pathLabel = new();
    private readonly Label _status = new();
    private readonly Label _capacity = new();
    private readonly DriveBarControl _driveBar = new();
    private readonly GenerationGate _gate = new();
    private readonly IReadOnlyList<MenuDef> _jump;
    private readonly string _jumpMissing;
    private IReadOnlyList<string> _folderHistory;
    private IReadOnlyList<string> _searchHistory;
    private readonly PickerHost _host;
    private readonly Dictionary<int, string> _numbered;
    private readonly List<string> _back = new();
    private readonly List<string> _forward = new();
    private bool _searchMode;
    private string _incSearch = "";
    // 削除・日時変更の最中は決定もキャンセルも受け付けない。
    private CancellationTokenSource? _operation;
    private string _operationVerb = "";
    private IReadOnlyList<string> _wildcardHistory;
    private readonly Func<string, IReadOnlyList<string>>? _recordWildcard;
    private readonly Func<string?>? _sortChanged;
    private ViewOptions _options;
    private readonly DisplaySettings _settings;
    private readonly string _baseDir;
    // 通常時の矩形だけ。最大化・最小化中の座標では壊さない。
    private readonly NormalWindowBounds _normalBounds = new();
    // 保存は、動かし終わって少し静かになってから1回だけ。閉じる時にも書く。
    private readonly System.Windows.Forms.Timer _windowTimer = new() { Interval = 600 };
    private bool _shown;

    private string _path;
    private FolderSnapshot _snapshot;
    private DisplayState _display = new(Array.Empty<FileEntry>(), -1, new HashSet<string>());
    private string _message = "";
    private readonly DestinationCompletion _completion = new();
    private bool _closeQueued;

    private DestinationPicker(string title, string startPath,
        IReadOnlyList<MenuDef> jump, string jumpMissing,
        IReadOnlyList<string> folderHistory, ViewOptions options, string baseDir,
        IReadOnlyList<string>? wildcardHistory = null,
        Func<string, IReadOnlyList<string>>? recordWildcard = null,
        Func<string?>? sortChanged = null, PickerHost? host = null)
    {
        _host = host ?? new PickerHost();
        _searchHistory = _host.SearchHistory ?? Array.Empty<string>();
        _numbered = _host.Numbered ?? new Dictionary<int, string>();
        _baseDir = baseDir;
        _path = startPath;
        _snapshot = FolderSnapshot.Empty(startPath);
        _jump = jump;
        _jumpMissing = jumpMissing;
        _folderHistory = folderHistory;
        _wildcardHistory = wildcardHistory ?? Array.Empty<string>();
        _recordWildcard = recordWildcard;
        _sortChanged = sortChanged;
        // 表示設定は主窓のものそのまま（列・色・フォルダ優先／分類も）。
        // だからここで変えた並びは主窓と display.txt にも同じく残る。
        // 主窓のマスクと検索だけは持ち込まない。
        _settings = options.EffectiveSettings();
        _options = options with
            { Wildcard = null, Search = null, Settings = _settings };
        _list.Settings = _settings;

        Text = title;
        BackColor = Theme.Back;
        ForeColor = Theme.Fore;
        Font = Theme.Mono(11f);
        // 実画面は少し小さい程度で、ほぼ普通のファイラー画面。
        Width = 1040;
        Height = 720;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        KeyPreview = true;
        AcceptButton = null;
        CancelButton = null;
        // 一文字キーで動く窓なので、IMEがオンでもJ／L／Hや数字が届くように。
        ImeMode = ImeMode.Disable;
        _list.ImeMode = ImeMode.Disable;
        Theme.ApplyLanguage(this);
        Theme.ApplyIcon(this);
        _list.RightToLeft = RightToLeft.No; // 一覧の順序は言語で変えない
        _pathLabel.RightToLeft = RightToLeft.No;

        _pathLabel.Dock = DockStyle.Fill;
        _pathLabel.ForeColor = Theme.Fore;
        _pathLabel.Font = Theme.Mono(12f);
        _pathLabel.Padding = new Padding(10, 8, 10, 0);
        // 長い場所は末尾を切らず中略する（HeaderLine）。
        _status.Dock = DockStyle.Fill;
        _status.ForeColor = Theme.Gray;
        _status.Padding = new Padding(10, 6, 10, 0);
        _status.AutoEllipsis = true;

        var hint = new Label
        {
            Text = L.T("pickerHint"),
            Dock = DockStyle.Fill, ForeColor = Theme.Exec,
            Font = Theme.Mono(12f), Padding = new Padding(10, 6, 10, 0),
        };

        // 主画面と同じ詰めたバー。現在ドライブも同じ姿で出る。
        _driveBar.DriveClicked += drive => { GoDrive(drive); _list.Focus(); };
        _driveBar.Populate();
        _capacity.Dock = DockStyle.Right;
        _capacity.Width = 320;
        _capacity.ForeColor = Theme.Fore;
        _capacity.Font = Theme.Mono(11f);
        _capacity.TextAlign = ContentAlignment.MiddleRight;
        _capacity.Padding = new Padding(0, 0, 10, 0);

        Button Make(string text, int width, Action click)
        {
            var b = new Button
            {
                Text = text, Width = Theme.ButtonWidth(text, width), Height = 38, TabStop = false,
                BackColor = Theme.BarBack, ForeColor = Theme.Fore,
                FlatStyle = FlatStyle.Flat, Font = Theme.Mono(11f),
                ImeMode = ImeMode.Disable, Margin = new Padding(10, 6, 0, 6),
            };
            b.Click += (_, _) => click();
            return b;
        }
        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, BackColor = Theme.Back,
            Margin = new Padding(0), Padding = new Padding(0),
        };
        var middle = new Panel
        {
            Dock = DockStyle.Fill, BackColor = Theme.Back,
            Margin = new Padding(0), Padding = new Padding(0),
        };
        middle.Controls.Add(_list);
        middle.Controls.Add(_driveBar);
        var bottom = new Panel
        {
            Dock = DockStyle.Fill, BackColor = Theme.Back,
            Margin = new Padding(0), Padding = new Padding(0),
        };
        buttons.Controls.Add(Make(L.T("okCurrentFolder"), 230, SelectDisplayed));
        buttons.Controls.Add(Make(L.T("cancel"), 170, Cancel));
        bottom.Controls.Add(buttons);
        bottom.Controls.Add(_capacity);

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5,
            BackColor = Theme.Back, Margin = new Padding(0), Padding = new Padding(0),
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 62));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
        layout.Controls.Add(_pathLabel, 0, 0);
        layout.Controls.Add(middle, 0, 1);
        layout.Controls.Add(_status, 0, 2);
        layout.Controls.Add(hint, 0, 3);
        layout.Controls.Add(bottom, 0, 4);
        Controls.Add(layout);

        _list.ItemClicked += SetCursor;
        _list.KeyPress += (_, e) => HandleChar(e); // 主窓と同じ保険
        _list.ItemDoubleClicked += i => { SetCursor(i); EnterCurrent(); };
        _windowTimer.Tick += (_, _) => { _windowTimer.Stop(); SaveWindowPlacement(); };
        LocationChanged += (_, _) => WindowMoved();
        SizeChanged += (_, _) => WindowMoved();
        // 決定・キャンセル・Esc・×は全部ここを通る。最後の通常時の
        // 矩形を書く。書けなくても閉じることは止めない。
        FormClosing += (_, e) =>
        {
            if (_operation is not null)
            {
                // 片付けの最中は閉じない。まず中止し、終わってから選べる。
                e.Cancel = true;
                _operation.Cancel();
                SetMessage(L.F("operationCancelling", _operationVerb));
                return;
            }
            _windowTimer.Stop();
            if (_shown) RememberCurrentBounds();
            SaveWindowPlacement();
        };
        Shown += async (_, _) =>
        {
            // 親の中央へ置く等の初期配置が済んだ後の矩形から覚える。
            _shown = true;
            RememberCurrentBounds();
            _list.Focus();
            await NavigateAsync(_path, initial: true);
        };
        UpdateLabels();
    }

    private void RememberCurrentBounds() =>
        _normalBounds.Observe(
            new WindowRect(Bounds.X, Bounds.Y, Bounds.Width, Bounds.Height),
            WindowState == FormWindowState.Normal);

    private void WindowMoved()
    {
        if (!_shown) return; // 初期配置の途中の座標は覚えない
        RememberCurrentBounds();
        // ドラッグ中は連打せず、静かになってから1回。異常終了でも
        // 直近の大きさが残るよう、閉じる時だけでなくここでも保存する。
        _windowTimer.Stop();
        _windowTimer.Start();
    }

    private void SaveWindowPlacement()
    {
        if (_normalBounds.Current is { } bounds)
            FolderPickerWindow.Save(_baseDir, bounds);
    }

    public static string? Show(IWin32Window owner, string title, string startPath,
        IReadOnlyList<MenuDef> jump, string jumpMissing,
        IReadOnlyList<string> folderHistory, ViewOptions options, string baseDir,
        IReadOnlyList<string>? wildcardHistory = null,
        Func<string, IReadOnlyList<string>>? recordWildcard = null,
        Func<string?>? sortChanged = null, PickerHost? host = null)
    {
        using var form = new DestinationPicker(
            title, startPath, jump, jumpMissing, folderHistory, options, baseDir,
            wildcardHistory, recordWildcard, sortChanged, host);
        if (owner is Form parent)
        {
            // 保存が無い初回は今までどおり、親の窓より少し小さい程度。
            var size = FolderPickerWindow.DefaultSize(parent.Width, parent.Height);
            form.Width = size.Width;
            form.Height = size.Height;
        }
        try
        {
            // プライマリを先頭に。作業領域はタスクバーを除いた範囲。
            // 保存が壊れている・無い時は、上の既定のまま親の中央へ。
            var screens = Screen.AllScreens
                .OrderByDescending(s => s.Primary)
                .Select(s => new WindowRect(s.WorkingArea.X, s.WorkingArea.Y,
                    s.WorkingArea.Width, s.WorkingArea.Height))
                .ToArray();
            if (FolderPickerWindow.Load(baseDir, screens) is { } saved)
            {
                form.StartPosition = FormStartPosition.Manual;
                form.Bounds = new Rectangle(saved.X, saved.Y, saved.Width, saved.Height);
            }
        }
        catch { /* 大きさが読めなくても既定の大きさで開く */ }
        form.ShowDialog(owner);
        // DialogResult の取りこぼしで選択を失わない。答えは保持した方。
        return form._completion.Choice?.Path;
    }

    private void UpdateLabels()
    {
        // 一覧の反転表示はモードと入力に追随させる（主窓と同じ）。
        _list.SearchText = _searchMode ? _incSearch : "";
        _pathLabel.Text = L.F("pathLabel", _path);
        _driveBar.SetCurrentPath(_path); // 開けなかった時は今のまま
        var parts = new List<string>();
        if (_message.Length > 0) parts.Add(_message);
        if (!string.IsNullOrEmpty(_options.Wildcard))
            parts.Add(L.F("wildcardStatus", _options.Wildcard));
        if (_searchMode) parts.Add(L.F("searchModeStatus", _incSearch));
        else if (!string.IsNullOrEmpty(_options.Search))
            parts.Add(L.F("searchStatus", _options.Search));
        if (_display.Marks.Count > 0)
            parts.Add(L.F("markedCount", _display.Marks.Count));
        parts.Add(L.F("sortCurrent", SettingsDialog.MethodName(_settings.Sort),
            L.T(_settings.Descending ? "sortDescending" : "sortAscending")));
        _status.Text = string.Join("  ", parts);
        _capacity.Text = FilerCore.FormatCapacity(
            _snapshot.FreeBytes, _snapshot.TotalBytes);
    }

    private void SetMessage(string message)
    {
        _message = message;
        UpdateLabels();
    }

    private void SetCursor(int index)
    {
        if (_display.Items.Count == 0) return;
        _display = _display with
        {
            Cursor = Math.Clamp(index, 0, _display.Items.Count - 1),
        };
        _list.State = _display;
        UpdateLabels();
    }

    /// <summary>
    /// 明示的に選ばれた場所だけを画面の外で読む。開けなければ今の
    /// フォルダと一覧をそのまま残し、下の行へ理由を出す。遅れて
    /// 帰ってきた古い読み込みは世代で捨てる。
    /// </summary>
    private async Task<bool> NavigateAsync(string target, string? selectPath = null,
        bool initial = false, bool keepView = false, bool remember = true,
        string? afterMessage = null)
    {
        if (string.IsNullOrWhiteSpace(target) || _operation is not null)
            return false; // 片付けの最中はドライブバー等からも移らない
        var from = _path;
        var generation = _gate.Next();
        SetMessage(L.F("openingPath", target));

        FolderSnapshot snapshot;
        try
        {
            snapshot = await Task.Run(() =>
            {
                var path = target;
                try
                {
                    if (File.Exists(path)) path = Path.GetDirectoryName(path) ?? path;
                }
                catch { }
                return FilerCore.LoadSnapshot(path);
            });
        }
        catch (Exception ex)
        {
            snapshot = FolderSnapshot.Empty(target, FilerCore.ShortError(ex));
        }

        if (IsDisposed || !_gate.IsCurrent(generation)) return false;
        if (snapshot.Error is not null && !initial)
        {
            SetMessage(L.F("cannotOpenReason", target, snapshot.Error));
            return false;
        }

        if (remember && !initial &&
            !FilerCore.PathComparer.Equals(from, snapshot.Path))
        {
            _back.Add(from);
            _forward.Clear();
        }
        _path = snapshot.Path;
        _snapshot = snapshot;
        // 別の場所へ移ったらマスク・検索・マークは外す（主窓の移動と
        // 同じ）。開けなかった時は上で戻っているので、今の表示は残る。
        // 読み直しと片付けの後の更新だけ keepView で残す（消えた
        // マークは組み直しが落とす）。
        if (!keepView)
        {
            _options = _options with { Wildcard = null, Search = null };
            _incSearch = "";
            SetSearchMode(false);
        }
        _display = FilerCore.BuildDisplay(_snapshot, _options, selectPath,
            keepView ? _display.Cursor : -1,
            keepView ? _display.Marks : null);
        // 開いた直後だけ実画面と同じく親の行。親へ戻る移動は initial では
        // ないので、出てきたフォルダへカーソルが来る挙動はそのまま残る。
        if (initial)
            _display = _display with { Cursor = DestinationSelection.InitialCursor(_display) };
        _list.State = _display;
        _message = afterMessage ?? snapshot.Error ?? "";
        UpdateLabels();
        _list.Focus();
        return true;
    }

    private void MoveTo(PickerMove? move)
    {
        if (move is not null) _ = NavigateAsync(move.Path, move.SelectPath);
    }

    private void EnterCurrent()
    {
        var move = DestinationSelection.Enter(_display.Current, _path);
        if (move is not null) MoveTo(move);
        else if (_display.Current is { IsDirectory: false })
            SetMessage(L.T("pickerFileNotOpened"));
    }

    private void SelectDisplayed()
    {
        if (_operation is not null) return; // 片付けと転送を重ねない
        // 答えを先に確定し、閉じるのはキー処理／クリックの外へ回す。
        if (_completion.TryChoose(
                DestinationSelection.Selected(_path, _display.Current)))
            QueueClose();
    }

    private void Cancel()
    {
        if (_operation is not null) return;
        if (_completion.TryCancel()) QueueClose();
    }

    private void QueueClose()
    {
        if (_closeQueued || IsDisposed) return;
        _closeQueued = true;
        try
        {
            BeginInvoke(() =>
            {
                if (IsDisposed) return;
                DialogResult = _completion.Choice is null
                    ? DialogResult.Cancel : DialogResult.OK;
                Close();
            });
        }
        catch { Close(); }
    }

    private void Jump()
    {
        if (_jump.Count == 0)
        {
            SetMessage(_jumpMissing);
            return;
        }
        var picked = MenuPicker.ShowNested(this, L.T("jump"), _jump, new Point(84, 42));
        if (!string.IsNullOrWhiteSpace(picked?.Value))
            _ = NavigateAsync(Environment.ExpandEnvironmentVariables(picked!.Value!));
        _list.Focus();
    }

    private void ChooseDrive()
    {
        string[] drives;
        try { drives = Environment.GetLogicalDrives(); }
        catch { drives = Array.Empty<string>(); }
        var defs = drives.Select(d => new MenuDef(d[..1], d, d)).ToArray();
        var picked = MenuPicker.Show(this, L.T("drive"), defs);
        if (picked?.Value is { } v) _ = NavigateAsync(v);
        _list.Focus();
    }

    private void GoDrive(string root)
    {
        string[] drives;
        try { drives = Environment.GetLogicalDrives(); }
        catch { drives = Array.Empty<string>(); }
        if (!DriveKeys.IsListed(root, drives))
        {
            SetMessage(L.F("pathMissing", root));
            return;
        }
        // 文字はあっても開けないものは、NavigateAsyncがその1台だけを
        // 画面の外で読み、失敗したら今のフォルダに残る。
        _ = NavigateAsync(root);
    }

    private void InputPath()
    {
        var path = HistoryPrompt.Show(this, L.T("folderSpecify"),
            L.T("folderInputLabel"), _path, _folderHistory);
        if (!string.IsNullOrWhiteSpace(path))
            _ = NavigateAsync(Environment.ExpandEnvironmentVariables(path.Trim()));
        _list.Focus();
    }

    /// <summary>
    /// 今の一覧を作り直す。カーソルの項目はパスで保ち、消えたり
    /// マスクで隠れたりすれば近い位置へ寄る（主窓のRebuildと同じ）。
    /// </summary>
    private void Rebuild()
    {
        _display = FilerCore.BuildDisplay(_snapshot, _options,
            _display.Current?.FullPath, _display.Cursor, _display.Marks);
        _list.Settings = _settings;
        _list.State = _display;
        UpdateLabels();
    }

    private void SortChanged()
    {
        // 保存と主窓の追随は主窓側の1回だけ。書けなくてもこの窓では
        // 効き、理由を下の行に出すだけで選択は続けられる。
        if (_sortChanged?.Invoke() is { } error) _message = error;
        Rebuild();
    }

    private void ChooseSort()
    {
        if (_settings.ApplySortKey(SortPrompt.Show(this, _settings)))
            SortChanged();
        _list.Focus();
    }

    private void InputWildcard()
    {
        var pattern = HistoryPrompt.Show(this, L.T("wildcard"),
            L.T("wildcardLabel"), _options.Wildcard ?? "*.*", _wildcardHistory);
        if (pattern is not null)
        {
            var mask = MaskInput.Normalize(pattern);
            _options = _options with { Wildcard = mask, Search = null };
            // 履歴は主窓と同じ1本。解除の入力は入れない。
            if (mask is not null)
                _wildcardHistory = _recordWildcard?.Invoke(mask)
                    ?? InputHistory.Record(_wildcardHistory, mask);
            Rebuild();
        }
        _list.Focus();
    }

    /// <summary>別の窓で転送等が動いている間は、片付けを始めない。</summary>
    private bool HostBusy()
    {
        if (_host.BusyReason?.Invoke() is not { } busy) return false;
        SetMessage(busy);
        return true;
    }

    private void NewFolder()
    {
        if (HostBusy()) return;
        var name = TextPrompt.Show(this, L.T("newFolder"), L.T("folderName"), "");
        var made = FolderCreation.Create(_path, name);
        if (made.Error is { } error) SetMessage(error);
        else if (made.Path is { } path)
            // マスク中でもフォルダは残るので、新フォルダへカーソルが合う。
            _ = NavigateAsync(_path, path, keepView: true);
        _list.Focus();
    }


    // ---------- 普通の窓にほぼそろえた操作 ----------
    // 部品と確認は主窓と同じものだけを使う。ここにあるのは、
    // この窓の表示・場所・理由の出し先への配線だけ。

    private void InputSearch()
    {
        var text = HistoryPrompt.Show(this, L.T("search"), L.T("searchLabel"),
            _options.Search ?? "", _searchHistory);
        if (text is not null)
        {
            _options = _options with { Search = text, Wildcard = null };
            if (!string.IsNullOrWhiteSpace(text))
                _searchHistory = _host.RecordSearch?.Invoke(text)
                    ?? InputHistory.Record(_searchHistory, text);
            Rebuild();
        }
        _list.Focus();
    }

    private void SetSearchMode(bool on)
    {
        _searchMode = on;
        // 主窓と同じ。検索中もIMEを野放しにしない。
        var mode = on ? ImeMode.Off : ImeMode.Disable;
        ImeMode = mode;
        _list.ImeMode = mode;
        if (on) _list.Focus();
    }

    private void StartSearch()
    {
        _incSearch = "";
        SetSearchMode(true);
        UpdateLabels();
    }

    private void IncrementalType(char c)
    {
        var text = _incSearch + c;
        var i = FilerCore.IncrementalMatch(_display.Items, text);
        if (i < 0) return; // 合うものが無い文字は受け付けない
        _incSearch = text;
        SetCursor(i);
    }

    private void IncrementalBack()
    {
        if (_incSearch.Length == 0) return;
        _incSearch = _incSearch[..^1];
        var i = FilerCore.IncrementalMatch(_display.Items, _incSearch);
        if (i >= 0) SetCursor(i); else UpdateLabels();
    }

    private void IncrementalNext()
    {
        var i = FilerCore.IncrementalMatch(
            _display.Items, _incSearch, _display.Cursor);
        if (i >= 0) SetCursor(i);
    }

    private void ClearFilter()
    {
        _options = _options with { Wildcard = null, Search = null };
        _incSearch = "";
        SetSearchMode(false);
        Rebuild();
    }

    private void ToggleHidden()
    {
        var on = !(_settings.ShowHidden || _settings.ShowSystem);
        _settings.ShowHidden = on;
        _settings.ShowSystem = on;
        // 設定は主窓のものそのもの。主窓の一覧もその場でそろえる。
        // 主窓のF8と同じく display.txt へは書かない。
        _host.DisplayChanged?.Invoke();
        Rebuild();
    }

    private void ShowKeys() => KeyListDialog.Show(this);

    private async void GoBack()
    {
        if (_back.Count == 0) return;
        var target = _back[^1];
        var from = _path;
        // 開けなかったら積み方を変えない。
        if (await NavigateAsync(target, remember: false))
        {
            _back.RemoveAt(_back.Count - 1);
            _forward.Add(from);
        }
    }

    private async void GoForward()
    {
        if (_forward.Count == 0) return;
        var target = _forward[^1];
        var from = _path;
        if (await NavigateAsync(target, remember: false))
        {
            _forward.RemoveAt(_forward.Count - 1);
            _back.Add(from);
        }
    }

    private void JumpHistory()
    {
        if (_folderHistory.Count == 0)
        {
            SetMessage(L.T("historyNone"));
            return;
        }
        var picked = MenuPicker.ShowStrings(this, L.T("historyMove"), _folderHistory);
        if (!string.IsNullOrWhiteSpace(picked)) _ = NavigateAsync(picked!);
        _list.Focus();
    }

    private void SetMarks(IEnumerable<string> marks)
    {
        _display = _display with
        {
            Marks = new HashSet<string>(marks, FilerCore.PathComparer),
        };
        _list.State = _display;
        UpdateLabels();
    }

    private void ToggleMark()
    {
        if (_display.Current is not { IsParent: false } item) return;
        // 主窓と同じく、マークと前進は1回の差し替えで済ませる
        // （キーリピートの連続マークで二重に更新しない）。
        var marks = new HashSet<string>(_display.Marks, FilerCore.PathComparer);
        if (!marks.Remove(item.FullPath)) marks.Add(item.FullPath);
        _display = _display with
        {
            Marks = marks,
            Cursor = FilerCore.WrapCursor(_display.Cursor, _display.Items.Count, 1),
        };
        _list.State = _display;
        UpdateLabels();
    }

    private void WildMark()
    {
        var pattern = TextPrompt.Show(this, L.T("markWildcard"),
            L.T("markWildcardLabel"), "*.*");
        if (!string.IsNullOrWhiteSpace(pattern))
        {
            var marks = new HashSet<string>(_display.Marks, FilerCore.PathComparer);
            foreach (var item in _display.Items.Where(x => !x.IsParent &&
                         FilerCore.WildcardMatch(pattern.Trim(), x.Name)))
                marks.Add(item.FullPath);
            SetMarks(marks);
        }
        _list.Focus();
    }

    private IReadOnlyList<FileEntry> Selected() => FilerCore.SelectedItems(_display);

    /// <summary>
    /// 削除・日時変更は画面の外で1つだけ。最中はこの窓の決定も
    /// キャンセルもキーも受け付けず（Escの中止だけ）、終わるまで
    /// 転送と重ならない。進み具合は、削除は主窓と同じ進捗窓へ、
    /// 日時変更は下の行へ。
    /// </summary>
    private async Task<OperationResult?> RunPickerOperation(string verb,
        Func<Action<OperationProgress>, CancellationToken, OperationResult> work,
        string? progressVerb = null)
    {
        if (_operation is not null) return null;
        var cts = new CancellationTokenSource();
        _operation = cts;
        _operationVerb = verb;
        SetMessage(L.F("operationRunning", verb));
        var window = progressVerb is null ? null :
            new OperationProgressWindow(this, progressVerb, cts.Cancel,
                deletion: true);
        void Progress(OperationProgress progress)
        {
            if (window is not null) { window.Update(progress); return; }
            var text = FileTransfer.FormatProgress(verb, progress);
            if (IsDisposed) return;
            try { BeginInvoke(() => SetMessage(text)); }
            catch { }
        }
        try
        {
            return await Task.Run(() => work(Progress, cts.Token));
        }
        catch (Exception ex)
        {
            return new OperationResult(0, new[] { FileTransfer.Reason(ex) });
        }
        finally
        {
            window?.Finish();
            _operation = null;
            _operationVerb = "";
            cts.Dispose();
        }
    }

    private async void DeleteSelected()
    {
        if (HostBusy()) return;
        var items = Selected();
        if (items.Count == 0) return;
        var marked = _display.Items.Any(
            x => !x.IsParent && _display.Marks.Contains(x.FullPath));
        var cursorPath = _display.Current?.FullPath;
        // 主窓と同じ確認。Dの次にY完全削除、Rゴミ箱、Nキャンセル。
        var choice = DeletePrompt.Show(this, items, marked);
        if (choice is DeleteChoice.Cancel or DeleteChoice.None)
        {
            _list.Focus();
            return;
        }
        var result = await RunPickerOperation(L.T("delete"), (progress, token) =>
            choice == DeleteChoice.Permanent
                ? Deletion.DeletePermanently(items, progress, token)
                : FileOps.DeleteToRecycleBin(items, progress, token),
            progressVerb: L.T("delete"));
        if (result is null || IsDisposed) return;
        await NavigateAsync(_path, cursorPath, keepView: true, remember: false,
            afterMessage: result.Summary(
                choice == DeleteChoice.Permanent
                    ? L.T("permanentDelete") : L.T("recycleBin")));
    }

    private void RenameCurrent()
    {
        if (HostBusy()) return;
        if (_display.Current is not { IsParent: false } item) return;
        var name = TextPrompt.Show(this, L.T("rename"), L.T("newName"), item.Name,
            RenameSelection.Length(item.Name, item.IsDirectory));
        var renamed = ItemRename.Rename(_path, item, name);
        if (renamed.Error is { } error) SetMessage(error);
        else if (renamed.Path is { } path)
            _ = NavigateAsync(_path, path, keepView: true, remember: false);
        _list.Focus();
    }

    private void NewFile()
    {
        if (HostBusy()) return;
        if (_host.Config is not { } config) return;
        var name = TextPrompt.Show(this, L.T("newFile"), L.T("newFileLabel"), "");
        if (string.IsNullOrWhiteSpace(name)) { _list.Focus(); return; }
        try
        {
            var path = Path.Combine(_path, name.Trim());
            if (!File.Exists(path)) File.WriteAllText(path, "");
            FileOps.Start(config.Editor, FileOps.Quote(path), _path);
            _ = NavigateAsync(_path, path, keepView: true, remember: false);
        }
        catch (Exception ex) { SetMessage(FilerCore.ShortError(ex)); }
        _list.Focus();
    }

    private async void ChangeTimestamp()
    {
        if (HostBusy()) return;
        var items = Selected();
        if (items.Count == 0)
        {
            SetMessage(L.T("noTarget"));
            return;
        }
        if (TimestampPrompt.Show(this, items) is not { } value)
        {
            _list.Focus();
            return;
        }
        var verb = L.T("changeTimestamp");
        var cursorPath = _display.Current?.FullPath;
        var result = await RunPickerOperation(verb, (progress, token) =>
            FileTimestamp.Change(items, value, progress, token));
        if (result is null || IsDisposed) return;
        await NavigateAsync(_path, cursorPath, keepView: true, remember: false,
            afterMessage: result.Summary(verb));
    }

    private void ViewCurrent()
    {
        if (_display.Current is not { } item) return;
        if (item.IsDirectory) { EnterCurrent(); return; } // 主窓のVと同じ
        _host.OpenItem?.Invoke(this, _path, item, "V", SetMessage);
        _list.Focus();
    }

    private void EditCurrent()
    {
        if (_display.Current is { IsDirectory: false } item)
            _host.OpenItem?.Invoke(this, _path, item, "E", SetMessage);
        _list.Focus();
    }

    private void ShowAttributes()
    {
        if (_display.Current is not { IsParent: false } item) return;
        string? zone = null;
        string? error = null;
        var blocked = !item.IsDirectory &&
                      FileOps.TryReadZoneIdentifier(item.FullPath, out zone, out error) &&
                      MarkOfWeb.IsBlocked(zone);
        var text =
            $"{item.FullPath}\n\n" +
            (item.IsDirectory ? L.T("folder") : L.F("bytesCount", item.Size)) + "\n" +
            L.F("modifiedLine", item.Modified.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)) + "\n" +
            L.F("attributesLine", item.Attributes) +
            (item.IsDirectory ? ""
                : error is not null ? L.F("blockUnknown", error)
                : blocked ? L.T("blockBlocked")
                : L.T("blockNone"));
        if (!blocked)
        {
            MessageBox.Show(this, text, L.T("attributes"),
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            _list.Focus();
            return;
        }
        var answer = MessageBox.Show(this,
            L.F("unblockWithoutRun", text),
            L.T("attributes"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
            MessageBoxDefaultButton.Button2);
        if (answer == DialogResult.Yes)
            SetMessage(FileOps.TryRemoveZoneIdentifier(item.FullPath, out error)
                ? L.F("unblocked", item.Name)
                : L.F("unblockFailed", error));
        _list.Focus();
    }

    private void ShowProperties()
    {
        var plan = FilePropertiesRules.Plan(_display,
            path => File.Exists(path) || Directory.Exists(path));
        if (plan.Paths.Count == 0)
        {
            SetMessage(plan.Missing > 0 ? L.T("propertiesGone") : L.T("noTarget"));
            return;
        }
        SetMessage(!ShellProperties.TryShow(Handle, plan.Paths, out var error)
            ? string.IsNullOrEmpty(error)
                ? L.T("propertiesFailed")
                : L.F("propertiesFailedReason", error)
            : plan.Missing > 0 ? L.F("propertiesSkipped", plan.Missing) : "");
    }

    private void ClipboardSelectionText(bool fullPath)
    {
        var items = Selected();
        if (items.Count == 0)
        {
            SetMessage(L.T("noTarget"));
            return;
        }
        var content = SelectionText.ForItems(items, fullPath);
        bool success;
        try
        {
            Clipboard.SetText(content);
            success = true;
            SetMessage(L.F(fullPath ? "clipboardPaths" : "clipboardNames",
                items.Count));
        }
        catch (Exception ex)
        {
            success = false;
            SetMessage(L.F("clipboardFailed", FilerCore.ShortError(ex)));
        }
        ClipboardNotice.Show(this, success, _message, content);
        _list.Focus();
    }

    private void ClipboardFiles(bool cut)
    {
        var items = Selected();
        if (items.Count == 0) return;
        try
        {
            var list = new StringCollection();
            list.AddRange(items.Select(x => x.FullPath).ToArray());
            var data = new DataObject();
            data.SetFileDropList(list);
            data.SetData("Preferred DropEffect",
                new MemoryStream(BitConverter.GetBytes(cut ? 2 : 5)));
            Clipboard.SetDataObject(data, true);
            SetMessage(L.F("clipboardCount", L.T(cut ? "cut" : "copy"), items.Count));
        }
        catch (Exception ex) { SetMessage(FilerCore.ShortError(ex)); }
    }

    private void GoRoot()
    {
        try
        {
            if (Path.GetPathRoot(_path) is { Length: > 0 } r)
                _ = NavigateAsync(r);
        }
        catch { }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        try
        {
            if (HandleKey(keyData)) return true;
        }
        catch (Exception ex)
        {
            SetMessage(FilerCore.ShortError(ex));
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnKeyPress(KeyPressEventArgs e)
    {
        HandleChar(e);
        if (e.Handled) return;
        base.OnKeyPress(e);
    }

    private void HandleChar(KeyPressEventArgs e)
    {
        if (_operation is not null || _completion.Finished) return;
        if (_searchMode && !char.IsControl(e.KeyChar))
        {
            IncrementalType(e.KeyChar);
            e.Handled = true;
            return;
        }
        if (!_searchMode && e.KeyChar == '@')
        {
            StartSearch();
            e.Handled = true;
            return;
        }
        if (!_searchMode && e.KeyChar is '\\' or '¥')
        {
            GoRoot();
            e.Handled = true;
        }
    }

    private bool HandleKey(Keys keyData)
    {
        if (_completion.Finished) return true; // 閉じる途中で窓を重ねない
        var key = keyData & Keys.KeyCode;
        var ctrl = (keyData & Keys.Control) != 0;
        var shift = (keyData & Keys.Shift) != 0;
        var alt = (keyData & Keys.Alt) != 0;

        // Escは内側から。判定は DestinationSelection.Escape 1か所。
        if (key == Keys.Escape && !ctrl && !alt)
        {
            switch (DestinationSelection.Escape(_operation is not null,
                        _searchMode,
                        !string.IsNullOrEmpty(_options.Wildcard) ||
                        !string.IsNullOrEmpty(_options.Search)))
            {
                case PickerEscape.CancelOperation:
                    _operation!.Cancel();
                    SetMessage(L.F("operationCancelling", _operationVerb));
                    break;
                case PickerEscape.ExitSearch:
                    _incSearch = "";
                    SetSearchMode(false);
                    UpdateLabels();
                    break;
                case PickerEscape.ClearFilter: ClearFilter(); break;
                default: Cancel(); break;
            }
            return true;
        }
        // 削除等の最中はEscの中止以外を受け付けない。決定も含め、
        // 片付けが終わるまで転送へ進む道を作らない。
        if (_operation is not null) return true;

        if (KeyListRules.IsKey(key == Keys.F1, ctrl, shift, alt,
                _searchMode, operationRunning: false))
        {
            ShowKeys();
            _list.Focus();
            return true;
        }

        if (_searchMode)
        {
            switch (key)
            {
                // サーチ中でもShift+Returnの行き先決定だけはそのまま。
                case Keys.Enter when shift && !ctrl && !alt:
                    SelectDisplayed(); return true;
                case Keys.Enter: SetSearchMode(false); UpdateLabels(); return true;
                case Keys.Tab: IncrementalNext(); return true;
                case Keys.Back: IncrementalBack(); return true;
                case Keys.Up:
                    SetCursor(FilerCore.WrapCursor(_display.Cursor, _display.Items.Count, -1));
                    return true;
                case Keys.Down:
                    SetCursor(FilerCore.WrapCursor(_display.Cursor, _display.Items.Count, 1));
                    return true;
                default: return false; // 文字は OnKeyPress へ（IMEも通す）
            }
        }

        if (key == Keys.Enter && shift && !ctrl && !alt)
        {
            SelectDisplayed();
            return true;
        }
        if (alt)
        {
            if (FilePropertiesRules.IsKey(alt, ctrl, shift,
                    key == Keys.Enter, _searchMode))
            { ShowProperties(); return true; }
            if (key == Keys.Left) { GoBack(); return true; }
            if (key == Keys.Right) { GoForward(); return true; }
            if (key == Keys.Home) { GoRoot(); return true; }
            return false;
        }

        // 番号ジャンプは主窓の覚えた場所そのまま。
        if (key is >= Keys.D1 and <= Keys.D9 && (ctrl || shift))
        {
            var n = key - Keys.D0;
            if (ctrl) { _numbered[n] = _path; SetMessage(L.F("numberRemembered", n)); }
            else if (_numbered.TryGetValue(n, out var target)) _ = NavigateAsync(target);
            return true;
        }

        int? digit =
            key is >= Keys.D1 and <= Keys.D9 ? key - Keys.D0 :
            key is >= Keys.NumPad1 and <= Keys.NumPad9 ? key - Keys.NumPad0 :
            null;
        if (digit is { } d && DriveKeys.RootForDigit(d, ctrl, shift, alt) is { } root)
        {
            GoDrive(root);
            return true;
        }

        if (ctrl && shift)
        {
            switch (key)
            {
                case Keys.A:
                    SetMarks(FilerCore.ToggleVisibleMarks(_display, false, reverse: true));
                    return true;
                case Keys.V:
                    if (_display.Current is { } i && !i.IsDirectory)
                        _host.ViewItem?.Invoke(_path, i, SetMessage);
                    return true;
                default: return false;
            }
        }

        if (ctrl)
        {
            switch (key)
            {
                case Keys.Up: SetCursor(0); return true;
                case Keys.Down: SetCursor(_display.Items.Count - 1); return true;
                case Keys.Left: SetCursor(0); return true;
                case Keys.Right: SetCursor(_display.Items.Count - 1); return true;
                case Keys.A:
                    SetMarks(FilerCore.ToggleVisibleMarks(_display, false));
                    return true;
                case Keys.B: ClipboardSelectionText(fullPath: true); return true;
                case Keys.T: ChangeTimestamp(); return true;
                case Keys.C: ClipboardFiles(cut: false); return true;
                case Keys.X: ClipboardFiles(cut: true); return true;
                // Ctrl+Vの貼り付けは入れ子の転送になるので無い。
                case Keys.E: NewFile(); return true;
                case Keys.H:
                    _folderHistory = _host.RecordFolder?.Invoke(_path)
                        ?? InputHistory.Record(_folderHistory, _path);
                    SetMessage(L.T("historyAdded"));
                    return true;
                case Keys.K: WildMark(); return true;
                case Keys.L: InputPath(); return true;
                case Keys.R:
                    _ = NavigateAsync(_path, _display.Current?.FullPath,
                        keepView: true, remember: false);
                    return true;
                default: return false; // W／P／U／Vは無い
            }
        }

        switch (key)
        {
            case Keys.Up:
                SetCursor(FilerCore.WrapCursor(_display.Cursor, _display.Items.Count, -1));
                return true;
            case Keys.Down:
                SetCursor(FilerCore.WrapCursor(_display.Cursor, _display.Items.Count, 1));
                return true;
            case Keys.Left: // 主窓と同じく1列分
                SetCursor(FilerCore.ClampCursor(
                    _display.Cursor, _display.Items.Count, -_list.ColumnStep));
                return true;
            case Keys.Right:
                SetCursor(FilerCore.ClampCursor(
                    _display.Cursor, _display.Items.Count, _list.ColumnStep));
                return true;
            case Keys.PageUp: // 完全に収まる列数分
                SetCursor(FilerCore.ClampCursor(
                    _display.Cursor, _display.Items.Count, -_list.PageSize));
                return true;
            case Keys.PageDown:
                SetCursor(FilerCore.ClampCursor(
                    _display.Cursor, _display.Items.Count, _list.PageSize));
                return true;
            case Keys.Home:
                SetMarks(FilerCore.ToggleVisibleMarks(_display, true, reverse: shift));
                return true;
            case Keys.Space: ToggleMark(); return true;
            case Keys.Enter: EnterCurrent(); return true;
            case Keys.Back: MoveTo(DestinationSelection.Parent(_path)); return true;
            case Keys.OemBackslash: // JISの¥等
            case Keys.OemPipe:      // US等の\
                GoRoot();
                return true;
            // 窓操作はモーダルの間は無い。フォーカスも逃がさない。
            case Keys.Tab:
            case Keys.F2:
            case Keys.F3:
                return true;
            case Keys.F5: _settings.ToggleSort(SortKind.Name); SortChanged(); return true;
            case Keys.F6: _settings.ToggleSort(SortKind.Date); SortChanged(); return true;
            case Keys.F7: _settings.ToggleSort(SortKind.Size); SortChanged(); return true;
            case Keys.F8: ToggleHidden(); return true;
        }

        if (key is < Keys.A or > Keys.Z) return false;

        if (shift)
        {
            switch (key)
            {
                case Keys.J: JumpHistory(); return true;
                case Keys.B: ClipboardSelectionText(fullPath: true); return true;
                default: return true; // Shift+C／Mも入れ子になるので無い
            }
        }

        switch (DestinationSelection.Letter((char)key, ctrl, shift, alt))
        {
            case PickerLetter.Jump: Jump(); break;
            case PickerLetter.DriveMenu: ChooseDrive(); break;
            case PickerLetter.FolderInput: InputPath(); break;
            case PickerLetter.Sort: ChooseSort(); break;
            case PickerLetter.Wildcard: InputWildcard(); break;
            case PickerLetter.NewFolder: NewFolder(); break;
            case PickerLetter.Attributes: ShowAttributes(); break;
            case PickerLetter.ClipboardNames: ClipboardSelectionText(fullPath: false); break;
            case PickerLetter.Delete: DeleteSelected(); break;
            case PickerLetter.Edit: EditCurrent(); break;
            case PickerLetter.Search: InputSearch(); break;
            case PickerLetter.IncrementalSearch: StartSearch(); break;
            case PickerLetter.Rename: RenameCurrent(); break;
            case PickerLetter.CloseWindow: Cancel(); break;
            case PickerLetter.View: ViewCurrent(); break;
            default: break; // C／M／R／X／Z／P／Uはここでは何もしない
        }
        return true;
    }
}
