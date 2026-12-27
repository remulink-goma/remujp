using System.Collections.Specialized;
using System.Runtime.InteropServices;
using System.Text;

namespace REMUJP;

internal sealed class MainForm : Form
{
    private static readonly List<MainForm> Windows = new();

    private readonly FilerConfig _config;
    private readonly string _baseDir;
    private readonly FileListControl _list = new() { Dock = DockStyle.Fill };
    private readonly HeaderLine _pathLabel = new();
    private readonly HeaderLine _fileLabel = new();
    private readonly Label _markedLabel = new();
    private readonly Label _selectedDetails = new();
    private readonly Label _summaryLabel = new();
    private readonly Label _status = new();
    private readonly Label _statusRight = new();
    private readonly DriveSpaceBar _driveSpace = new();
    private readonly DriveBarControl _driveBar = new();
    private readonly System.Windows.Forms.Timer _watchTimer = new() { Interval = 200 };
    // 窓位置の保存は、動かし終わって少し静かになってから1回だけ。
    private readonly System.Windows.Forms.Timer _windowTimer = new() { Interval = 600 };
    private readonly GenerationGate _gate = new();
    // 親へ戻った時、出てきたフォルダへカーソルを置くための一度だけの指定。
    // 読み込みが終わるまで持つが、適用するのは現在の世代の結果だけ。
    private readonly PendingSelection _pendingSelection = new();
    private readonly List<string> _back = new();
    private readonly List<string> _forward = new();
    private readonly Dictionary<int, string> _numbered = new();
    // 数字キーで押したドライブの確認が遅れて帰ってきた時、後からの
    // 数字キーや別の移動を上書きしないための番号。
    private int _driveRequest;

    private string _path;
    private FolderSnapshot _snapshot;
    private DisplayState _display = new(Array.Empty<FileEntry>(), -1, new HashSet<string>());
    // 上部の集計の使い回し。項目とマークが変わらない限り集計は
    // 変わらないので、参照が同じ間は数え直さない。スペースの
    // キーリピートで打鍵ごとに全件を走査しないためにある。
    // マーク側は付け外しの差分でも保つ（ToggleMark）。
    private FolderSnapshot? _headerSnapshot;
    private IReadOnlyDictionary<string, FileEntry>? _headerIndex;
    private IReadOnlyList<FileEntry>? _headerItems;
    private FilerCore.VisibleSummary? _headerVisible;
    private IReadOnlySet<string>? _headerMarks;
    private FilerCore.MarkedSummary _headerMarked = new(0, 0, 0);
    private string? _wildcard;
    private bool _searchMode;
    // インクリメンタルサーチの入力。F検索とは別で、
    // 一覧はそのままにカーソルだけを移す。
    private string _incSearch = "";
    // 検索は、モードへ入った時に選択していた項目より後から探す
    // （Zeroの手つき）。矢印で選択を移したら、そこが新しい起点。
    private int _searchAnchor;
    // F検索。前回入力と選択肢（この窓の間だけ覚える。Zeroは選択肢を
    // 覚えるが、ここでは履歴ファイルとは別にしない）。進捗と結果は
    // 本体の窓ではなく、それぞれ小さな別の窓に出す（Pyxis／Zero式）。
    private string _searchInput = "";
    private bool _searchIncludeFolders;
    private bool _searchAutoAsterisk;
    // Yマスクの「前後に『*』を自動で追加」（この窓の間だけ覚える）。
    // 既定はON: Yは「単語を打てば *単語* でマスク」が本人の思う
    // 動き（2026-12-19夜の確認）。外したい時だけチェックを外す。
    private bool _wildcardAutoAsterisk = true;
    private SearchProgressWindow? _searchProgressWindow;
    private SearchResultsWindow? _searchResultsWindow;
    private DisplaySettings _settings;
    private string _message = "";
    // 操作結果は監視の読み直しで消えないよう別に持つ。
    private readonly OperationNotice _notice = new();
    // H／Y／Fとコピー・移動の行き先の入力履歴はそれぞれ別。ただし
    // 実際に使えた行き先だけはHの先頭にも入れる（コピー先へHで移動できる）。
    private IReadOnlyList<string> _history = Array.Empty<string>();
    private IReadOnlyList<string> _wildcardHistory = Array.Empty<string>();
    private IReadOnlyList<string> _searchHistory = Array.Empty<string>();
    private IReadOnlyList<string> _destinationHistory = Array.Empty<string>();
    // この窓で前に記録した現在地。読み直しで現在地をHの先頭へ戻さないため。
    private string? _lastHistoryCurrent;
    private FileSystemWatcher? _watcher;
    private int _watchPending;
    private long _watchLastEvent;
    // コピー・移動・削除は、本体全体で一度に1つだけ。重い操作の最中に
    // もう一つ始めたり、窓を閉じて中途半端にしたりしないため。
    // 見る・移動する・探すはそのままできる。進み具合は下の行に出て、
    // 監視の再読込で消えないよう _message とは別に持つ。
    private static CancellationTokenSource? _operation;
    private static string _operationVerb = "";
    private static string _operationText = "";
    private static OperationProgressWindow? _progressWindow;
    private bool _closeAfterOperation;
    private bool _contextMenuOpen;

    // 窓位置を覚えるのは、起動時の主窓だけ。Ctrl+Wで後から開いた窓は
    // 復元も保存もしないので、主窓の場所を無秩序に上書きしない。
    // 主窓を閉じても残りの窓が引き継いだりはしない（単純で安定な規則）。
    private readonly bool _rememberWindow;
    private Rectangle _normalBounds;
    private bool _maximized;
    private bool _maximizeOnShown;

    public MainForm(FilerConfig config, string baseDir, string startPath,
        bool rememberWindow = false, string? startNotice = null,
        DisplaySettings? initialDisplay = null)
    {
        // 開けなかった開始フォルダの理由。読み込み表示で消えないよう
        // 操作結果と同じ場所へ置く。
        if (!string.IsNullOrEmpty(startNotice)) _notice.Show(startNotice);
        _rememberWindow = rememberWindow;
        _config = config;
        _baseDir = baseDir;
        _path = startPath;
        // 起動時は display.txt の並び、新しい窓は開いた窓の今の表示。
        // どちらも写しなので、その後は窓ごとに別々に変えられる。
        _settings = (initialDisplay ?? config.Display).Clone();
        _list.Settings = _settings;
        _snapshot = FolderSnapshot.Empty(startPath);
        _history = InputHistory.Load(baseDir, InputHistoryKind.Folder);
        _wildcardHistory = InputHistory.Load(baseDir, InputHistoryKind.Wildcard);
        _searchHistory = InputHistory.Load(baseDir, InputHistoryKind.Search);
        _destinationHistory = InputHistory.Load(baseDir, InputHistoryKind.Destination);

        Text = "REMUJP";
        BackColor = Theme.Back;
        ForeColor = Theme.Fore;
        Font = Theme.Mono(11f);
        Width = 1100;
        Height = 760;
        KeyPreview = true;
        // ファイラー画面ではIMEを切る。IMEがオンだと一文字キーは
        // VK_PROCESSKEY になって ProcessCmdKey に素のキーが届かない。
        // インクリメンタルサーチの間だけ SetSearchMode が戻し、
        // 文字入力ダイアログは別窓なので日本語入力はそのまま使える。
        ImeMode = ImeMode.Disable;
        _list.ImeMode = ImeMode.Disable;
        _normalBounds = Bounds;
        if (_rememberWindow) RestoreWindowPlacement();

        Theme.ApplyLanguage(this);
        Theme.ApplyIcon(this);
        BuildUi();
        _list.ItemClicked += SetCursor;
        // KeyPreviewで窓が先に受けて処理済みにした文字はここへ来ない。
        // 万一窓を通らなかった文字も一覧側で拾うための保険。
        _list.KeyPress += (_, e) => HandleChar(e);
        _list.ItemDoubleClicked += i => { SetCursor(i); OpenCurrent("Enter"); };
        _list.EnableFileDrag = true;
        _list.EnableContextMenu = true;
        _list.ContextMenuRequested += (index, point) =>
            ShowContextMenu(index, point);
        _list.AllowDrop = true;
        _list.DragEnter += ListDragOver;
        _list.DragOver += ListDragOver;
        _list.DragDrop += ListDragDrop;
        _watchTimer.Tick += (_, _) => CheckWatcher();
        _watchTimer.Start();

        if (_rememberWindow)
        {
            _windowTimer.Tick += (_, _) => { _windowTimer.Stop(); SaveWindowPlacement(); };
            LocationChanged += (_, _) => WindowMoved();
            SizeChanged += (_, _) => WindowMoved();
            // 終了時にも書く。最小化したまま閉じても、通常時の場所が残る。
            FormClosing += (_, _) => { _windowTimer.Stop(); SaveWindowPlacement(); };
        }

        FormClosing += (_, e) =>
        {
            if (_operation is null) return;
            e.Cancel = true; // 操作の最中は、まず閉じない
            if (_operation.IsCancellationRequested)
            {
                _closeAfterOperation = true;
                return;
            }
            var answer = MessageBox.Show(this,
                L.F("operationClosePrompt", _operationVerb),
                "REMUJP", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2);
            if (answer != DialogResult.Yes) return;
            _closeAfterOperation = true;
            _operation.Cancel();
        };

        Windows.Add(this);
        FormClosed += (_, _) =>
        {
            // どの窓も閉じた時の表示フォルダを残すので、複数窓では
            // 最後に閉じた窓が次回起動の場所になる。書けなくても
            // SaveLast の中で理由へ変えるだけで、終了は止めない。
            StartFolder.SaveLast(_baseDir, _path, out _);
            StopWatcher();
            _watchTimer.Stop();
            _windowTimer.Stop();
            Windows.Remove(this);
            if (Windows.Count == 0) Application.ExitThread();
        };
        Shown += (_, _) =>
        {
            // 最大化は通常時の場所をWindowsに覚えさせてから。
            if (_maximizeOnShown) { _maximizeOnShown = false; WindowState = FormWindowState.Maximized; }
            else if (_rememberWindow && WindowState == FormWindowState.Normal)
                _normalBounds = Bounds;
            _list.Focus();
            Reload();
        };
    }

    private void BuildUi()
    {
        var menu = new MenuStrip();
        // 上の帯も、その下へ開くメニューも、ジャンプと同じ黒地の配線。
        DarkMenus.Apply(menu, Theme.Mono(11f));
        ToolStripMenuItem Menu(string title, params (string Label, Action Act)[] items)
        {
            var m = new ToolStripMenuItem(title);
            DarkMenus.DressItem(m, dropDown: false);
            foreach (var (label, act) in items)
            {
                var item = new ToolStripMenuItem(label);
                DarkMenus.DressItem(item);
                item.Click += (_, _) => Safe(act);
                m.DropDownItems.Add(item);
            }
            if (m.DropDown is ToolStripDropDownMenu dropDown)
                DarkMenus.ApplyDropDown(dropDown, menu.Font);
            return m;
        }

        menu.Items.Add(Menu(L.T("menuFile"),
            (L.T("menuOpen"), () => OpenCurrent("Enter")),
            (L.T("menuEdit"), EditCurrent),
            (L.T("menuNewFile"), NewFile),
            (L.T("menuNewFolder"), NewFolder),
            (L.T("menuRename"), RenameCurrent),
            (L.T("menuShortcut"), CreateShortcuts),
            (L.T("menuTimestamp"), ChangeTimestamp),
            (L.T("menuCopy"), () => CopyMove(false)),
            (L.T("menuMove"), () => CopyMove(true)),
            (L.T("menuPack"), PackZip),
            (L.T("menuUnpack"), UnpackZip),
            (L.T("menuDelete"), DeleteSelected),
            (L.T("menuAttributes"), ShowAttributes),
            (L.T("menuProperties"), ShowProperties),
            (L.T("menuClose"), Close)));
        menu.Items.Add(Menu(L.T("menuNavigate"),
            (L.T("menuParent"), GoParent),
            (L.T("menuFolderSpecify"), InputPath),
            (L.T("menuJump"), Jump),
            (L.T("menuHistoryMove"), JumpHistory),
            (L.T("menuDrive"), ChooseDrive),
            (L.T("menuBack"), GoBack),
            (L.T("menuForward"), GoForward)));
        menu.Items.Add(Menu(L.T("menuView"),
            (L.T("menuRefresh"), () => Reload()),
            (L.T("menuWildcard"), InputWildcard),
            (L.T("menuIncremental"), StartSearch),
            (L.T("menuClearFilter"), ClearFilter),
            (L.T("menuSort"), ChooseSort),
            (L.T("menuHidden"), ToggleHidden),
            (L.T("menuSettings"), ShowSettings),
            (L.T("menuNewWindow"), NewWindow)));
        menu.Items.Add(Menu(L.T("menuRun"),
            (L.T("menuLauncher"), Launch),
            (L.T("menuCommand"), RunCommand),
            (L.T("menuCmdWindow"), () => OpenShell("cmd")),
            (L.T("menuPowerShellWindow"), () => OpenShell("powershell")),
            (L.T("menuWindowsAssoc"), RunWithWindows)));
        menu.Items.Add(Menu(L.T("menuHelp"),
            (L.T("menuKeys"), ShowKeys),
            (L.T("menuAbout"), () => MessageBox.Show(this,
                L.F("aboutText", "v" + (typeof(MainForm).Assembly.GetName().Version?.ToString(3) ?? "")),
                "REMUJP", MessageBoxButtons.OK, MessageBoxIcon.Information))));

        // 上部は3行。場所、選択中の名前だけ、サイズ・日時・属性・
        // マーク・件数・合計・空き容量。2行に詰めると長い名前の
        // 後ろが切れるため、一覧を1行減らしてでも名前へ窓いっぱいを
        // 渡す。名前やパスが窓でも入り切らない時だけ中略し、
        // 「その２」「解説」や今のフォルダのある末尾を残す。
        var header = new TableLayoutPanel
        {
            Dock = DockStyle.Top, Height = HeaderLayout.Height,
            BackColor = Theme.BarBack,
            ColumnCount = 3, RowCount = HeaderLayout.RowCount,
            Margin = new Padding(0), Padding = new Padding(0),
        };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        for (var row = 0; row < HeaderLayout.RowCount; row++)
            header.RowStyles.Add(new RowStyle(
                SizeType.Absolute, HeaderLayout.RowHeight));
        void HeaderLabel(Label label, Color color, float size,
            ContentAlignment align, bool ellipsis = false)
        {
            label.Dock = DockStyle.Fill;
            label.AutoSize = true;
            label.AutoEllipsis = ellipsis;
            label.ForeColor = color;
            label.Font = Theme.Mono(size);
            label.TextAlign = align;
            label.Margin = new Padding(0);
            label.Padding = new Padding(8, 2, 8, 0);
            label.RightToLeft = RightToLeft.No;
        }
        HeaderLabel(_pathLabel, Theme.Fore, 12f, ContentAlignment.MiddleLeft);
        HeaderLabel(_fileLabel, Theme.Fore, 11f, ContentAlignment.MiddleLeft);
        HeaderLabel(_selectedDetails, Theme.Gray, 11f, ContentAlignment.MiddleLeft);
        HeaderLabel(_markedLabel, Theme.Mark, 11f, ContentAlignment.MiddleLeft, true);
        HeaderLabel(_summaryLabel, Theme.Gray, 11f, ContentAlignment.MiddleRight);
        // 長い名前やパスの希望幅で詳細行の列を押し広げない。
        // 全幅の2行と、伸縮するマーク欄は与えられた幅の中で描く。
        _pathLabel.AutoSize = false;
        _fileLabel.AutoSize = false;
        _markedLabel.AutoSize = false;
        header.Controls.Add(_pathLabel, 0, HeaderLayout.PathRow);
        header.SetColumnSpan(_pathLabel, HeaderLayout.FullWidthSpan);
        header.Controls.Add(_fileLabel, 0, HeaderLayout.FileRow);
        header.SetColumnSpan(_fileLabel, HeaderLayout.FullWidthSpan);
        header.Controls.Add(_selectedDetails, 0, HeaderLayout.DetailsRow);
        header.Controls.Add(_markedLabel, 1, HeaderLayout.DetailsRow);
        header.Controls.Add(_summaryLabel, 2, HeaderLayout.DetailsRow);
        _list.RightToLeft = RightToLeft.No;

        // 幅は文字とアイコンの実測で必要最小限。現在ドライブも出る。
        _driveBar.DriveClicked += drive => { Navigate(drive); _list.Focus(); };
        _driveBar.Populate();

        // 下部は左に操作結果等の言葉、右下に件数・合計・空き容量。
        // 結果や理由が出ている間は、上部にもある右下の集計を下げて
        // 全幅を言葉へ渡す。DockとAutoSizeを重ねると幅の取り合いが
        // 読めなくなるので、左は枠いっぱい、右だけ中身の幅にする。
        var statusBar = new TableLayoutPanel
        {
            Dock = DockStyle.Bottom, Height = 28, BackColor = Theme.BarBack,
            ColumnCount = 3, RowCount = 1, Margin = new Padding(0),
            Padding = new Padding(0),
        };
        statusBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        statusBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        statusBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _status.Dock = DockStyle.Fill;
        _status.AutoSize = false;
        _status.AutoEllipsis = true;
        _status.BackColor = Theme.BarBack;
        _status.ForeColor = Theme.Fore;
        _status.Font = Theme.Mono(11f);
        _status.TextAlign = ContentAlignment.MiddleLeft;
        _status.Margin = new Padding(0);
        _status.Padding = new Padding(8, 2, 8, 0);
        _statusRight.Dock = DockStyle.Fill;
        _statusRight.AutoSize = true; // AutoSize列なので中身の幅が要る
        _statusRight.BackColor = Theme.BarBack;
        _statusRight.ForeColor = Theme.Gray;
        _statusRight.Font = Theme.Mono(11f);
        _statusRight.TextAlign = ContentAlignment.MiddleRight;
        _statusRight.Margin = new Padding(0);
        _statusRight.Padding = new Padding(8, 2, 8, 0);
        _statusRight.RightToLeft = RightToLeft.No;
        // 右下の集計の左隣に、Zeroと同じ役目の空き容量バー。
        _driveSpace.Margin = new Padding(0);
        _driveSpace.Dock = DockStyle.Fill;
        statusBar.Controls.Add(_status, 0, 0);
        statusBar.Controls.Add(_driveSpace, 1, 0);
        statusBar.Controls.Add(_statusRight, 2, 0);

        Controls.Add(_list);
        Controls.Add(_driveBar);
        Controls.Add(header);
        Controls.Add(statusBar);
        Controls.Add(menu);
        MainMenuStrip = menu;
    }

    private void MainMessage(string message)
    {
        _message = message;
        UpdateLabels();
    }

    private void Safe(Action act, Action<string>? setMessage = null)
    {
        try { act(); }
        catch (Exception ex) { (setMessage ?? MainMessage)(FilerCore.ShortError(ex)); }
    }

    // ---------- 読み込みと表示 ----------

    private void Navigate(string path, bool remember = true, string? selectPath = null)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        try { if (File.Exists(path)) path = Path.GetDirectoryName(path) ?? path; } catch { }
        if (remember && !FilerCore.PathComparer.Equals(path, _path))
        {
            _back.Add(_path);
            _forward.Clear();
        }
        _path = path;
        // 移動のたびに指定し直す。親への移動だけが出てきたフォルダを渡し、
        // 他の移動では前の指定が消える。
        _pendingSelection.Set(path, selectPath);
        _wildcard = null;
        SetSearchMode(false);
        _snapshot = FolderSnapshot.Empty(path);
        _display = new DisplayState(Array.Empty<FileEntry>(), -1, new HashSet<string>());
        _list.State = _display;
        StopWatcher();
        _notice.Clear(); // 明示的に移った時だけ前の結果を下げる
        Reload();
    }

    private async void Reload(string? afterMessage = null)
    {
        // 読み直しは実フォルダの一覧を作る。検索結果は別の小窓に出る
        // ので、ここは実フォルダだけを見ればよい。
        var generation = _gate.Next();
        var path = _path;
        if (afterMessage is not null) _notice.Show(afterMessage);
        _notice.Reloaded(); // 監視の読み直しでも操作結果は残す
        _message = L.T("loading");
        UpdateLabels();

        FolderSnapshot snapshot;
        try
        {
            snapshot = await Task.Run(() => FilerCore.LoadSnapshot(path));
        }
        catch (Exception ex)
        {
            snapshot = FolderSnapshot.Empty(path, FilerCore.ShortError(ex));
        }

        // 古い読み込み、別フォルダへ移った後の結果は捨てる。
        if (IsDisposed || !_gate.IsCurrent(generation) ||
            !FilerCore.PathComparer.Equals(path, _path)) return;

        _snapshot = snapshot;
        _message = snapshot.Error ?? "";
        // 世代と場所が現在の結果でだけ、一度だけのカーソル指定を取り出す。
        // 古い読み込みは上で捨てられているので、選択を奪うことも
        // 消費して消すこともない。読み込み中の手動更新が新しい世代に
        // なっても、同じ場所の指定はその結果で適用される。
        Rebuild(_pendingSelection.Take(path));
        // 現在地はHへ入れるが、前に記録した場所と同じ読み直しでは
        // 入れ直さない。コピー後の読み直しや監視更新で、Hの先頭の
        // コピー先が現在地に押し戻されないため（InputHistory.RecordCurrent）。
        var before = _history;
        (_history, _lastHistoryCurrent) = InputHistory.RecordCurrent(
            _history, path, _lastHistoryCurrent, snapshot.Error is null);
        if (!ReferenceEquals(before, _history)) SaveHistory();
        if (snapshot.Error is null) StartWatcher(path, generation);
    }

    private void Rebuild(string? selectPath = null)
    {
        // 指定がある時はそれを選び、無ければ今のカーソルを保つ。指定した
        // フォルダが消えていたり見えなかったりすれば、前の位置を -1 に
        // してあるので最初の実項目（無ければ親の行）へ落ちる。
        // 一覧への差し替えで、カーソルが見える所までスクロールする。
        var cursorPath = selectPath ?? _display.Current?.FullPath;
        _display = FilerCore.BuildDisplay(
            _snapshot,
            new ViewOptions(_wildcard, null, _settings.ShowHidden,
                _settings.Sort, _settings.Descending, _settings),
            cursorPath, selectPath is null ? _display.Cursor : -1, _display.Marks);
        _list.Settings = _settings;
        _list.State = _display;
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

    /// <summary>1行移動。既存Zeroと同じく端で反対側へ回る。</summary>
    private void MoveCursor(int delta)
    {
        if (_display.Items.Count == 0) return;
        SetCursor(FilerCore.WrapCursor(_display.Cursor, _display.Items.Count, delta));
    }

    /// <summary>ページ移動。回さず端で止める。</summary>
    private void MoveCursorPage(int delta)
    {
        if (_display.Items.Count == 0) return;
        SetCursor(FilerCore.ClampCursor(_display.Cursor, _display.Items.Count, delta));
    }

    /// <summary>元一覧の索引。元一覧が差し替わるたびに作り直す。</summary>
    private IReadOnlyDictionary<string, FileEntry> HeaderIndex()
    {
        if (!ReferenceEquals(_headerSnapshot, _snapshot))
        {
            _headerSnapshot = _snapshot;
            _headerIndex = FilerCore.BuildPathIndex(_snapshot.Items);
            _headerItems = null;
            _headerMarks = null;
        }
        return _headerIndex!;
    }

    /// <summary>今のマーク集合に対する集計。集合が差し替わった時だけ数え直す。</summary>
    private FilerCore.MarkedSummary CurrentMarkedSummary()
    {
        var index = HeaderIndex();
        if (!ReferenceEquals(_headerMarks, _display.Marks))
        {
            _headerMarks = _display.Marks;
            _headerMarked = FilerCore.SummarizeMarked(index, _display.Marks);
        }
        return _headerMarked;
    }

    /// <summary>差分で出した集計を、そのマーク集合の値として置く。</summary>
    private void SeedMarkedSummary(IReadOnlySet<string> marks,
        FilerCore.MarkedSummary value)
    {
        HeaderIndex();
        _headerMarks = marks;
        _headerMarked = value;
    }

    private FilerCore.HeaderSummary CurrentHeader()
    {
        HeaderIndex();
        if (!ReferenceEquals(_headerItems, _display.Items))
        {
            _headerItems = _display.Items;
            _headerVisible = FilerCore.SummarizeVisible(_snapshot, _display);
        }
        var marked = CurrentMarkedSummary();
        var visible = _headerVisible!;
        return new FilerCore.HeaderSummary(
            marked.Count, marked.FileBytes, marked.Folders,
            visible.VisibleCount, visible.TotalCount, visible.VisibleFileBytes);
    }

    private void UpdateLabels()
    {
        // 一覧の反転表示はモードと入力に追随させる。
        _list.SearchText = _searchMode ? _incSearch : "";
        Text = "REMUJP - " + _path;
        _driveBar.SetCurrentPath(_path); // どの移動でもここを通る
        _pathLabel.Text = L.F("pathLabel", _path);
        _fileLabel.Text = L.F("fileLabel", _display.Current?.Name ?? "");
        _selectedDetails.Text = FilerCore.FormatSelectedDetails(_display.Current);
        var header = CurrentHeader();
        _markedLabel.Text = FilerCore.FormatMarkedHeader(header);
        var freeHeader = FilerCore.FormatFreeHeader(_snapshot.FreeBytes, _snapshot.TotalBytes);
        _summaryLabel.Text = L.F("filesStatus", header.VisibleCount, header.TotalCount) +
            " = " + FilerCore.FormatHeaderBytes(header.VisibleFileBytes) +
            (freeHeader.Length > 0 ? "  " + freeHeader : "");
        // 右下も上部と同じ集計。件数に親の行は数えず、合計は実ファイルだけ。
        _statusRight.Text = _summaryLabel.Text;
        var filters = new List<string>();
        if (!string.IsNullOrEmpty(_wildcard)) filters.Add(L.F("wildcardStatus", _wildcard));
        if (_searchMode) filters.Add(L.F("searchModeStatus", _incSearch));
        // 設定の読み込みエラーは黙って飲み込まない。起動は止めず、
        // 下の行に残し続ける（読み込み中表示などで消えない）。
        var config = _config.Notes.Count > 0
            ? L.F("configError", string.Join(" / ", _config.Notes)) : "";
        // 結果と理由が先、並び替えの常時表示は最後。結果が出ている間は
        // 右下の集計（上部にもある）を下げ、下の行の全幅を言葉へ渡す。
        _status.Text = StatusLine.Compose(_operationText, _notice.Text,
            _message, config, filters,
            L.F("sortCurrent", SettingsDialog.MethodName(_settings.Sort),
                L.T(_settings.Descending ? "sortDescending" : "sortAscending")));
        _statusRight.Visible = StatusLine.ShowSummary(
            _operationText, _notice.Text, _message, config);
        // 空き容量バーは集計と一緒に上げ下げする。全体容量が取れない
        // 場所（ネットワーク等）では集計の数字だけにしてバーを出さない。
        _driveSpace.Set(_snapshot.FreeBytes, _snapshot.TotalBytes);
        _driveSpace.Visible = _statusRight.Visible && _driveSpace.HasData;
    }

    // ---------- フォルダ監視 ----------
    // イベントではUIに触らない。時刻だけ覚え、静かになってから1回だけ読み直す。

    private async void StartWatcher(string path, int generation)
    {
        if (path.StartsWith(@"\\", StringComparison.Ordinal)) return; // UNCは手動更新
        FileSystemWatcher? watcher = null;
        try
        {
            watcher = await Task.Run(() =>
            {
                var w = new FileSystemWatcher(path)
                {
                    IncludeSubdirectories = false,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName |
                                   NotifyFilters.Size | NotifyFilters.LastWrite |
                                   NotifyFilters.Attributes,
                    InternalBufferSize = 64 * 1024,
                };
                void Changed(object? s, FileSystemEventArgs e)
                {
                    if (!FilerCore.PathComparer.Equals(path, _path)) return;
                    Volatile.Write(ref _watchLastEvent, Environment.TickCount64);
                    Volatile.Write(ref _watchPending, 1);
                }
                w.Created += Changed;
                w.Deleted += Changed;
                w.Changed += Changed;
                w.Renamed += (s, e) => Changed(s, e);
                w.Error += (_, _) =>
                {
                    // バッファ溢れ等も「読み直せ」という合図としてだけ扱う。
                    if (!FilerCore.PathComparer.Equals(path, _path)) return;
                    Volatile.Write(ref _watchLastEvent, Environment.TickCount64);
                    Volatile.Write(ref _watchPending, 1);
                };
                w.EnableRaisingEvents = true;
                return w;
            });
        }
        catch
        {
            watcher?.Dispose();
            return; // 監視できなくても手動更新で使える
        }

        if (IsDisposed || !_gate.IsCurrent(generation) ||
            !FilerCore.PathComparer.Equals(path, _path))
        {
            watcher.Dispose();
            return;
        }
        StopWatcher();
        _watcher = watcher;
    }

    private void CheckWatcher()
    {
        if (_operation is not null) return; // 操作中は読み直さない。終わってから1回
        if (Volatile.Read(ref _watchPending) == 0) return;
        if (Environment.TickCount64 - Volatile.Read(ref _watchLastEvent) < 400) return;
        Volatile.Write(ref _watchPending, 0);
        Reload();
    }

    private void StopWatcher()
    {
        try { _watcher?.Dispose(); } catch { }
        _watcher = null;
        Volatile.Write(ref _watchPending, 0);
    }

    // ---------- 窓の場所 ----------
    // 既存Zeroと同じく、表示していた場所を覚えて次回も同じ所に出す。
    // 保存先は REMUJP_config の window.txt だけ。Zeroの設定には触らない。
    // 書けない場所、壊れたファイル、別プロセスとの競合でも本体は止めない。

    private string WindowPath => ConfigFiles.PathFor(_baseDir, "window.txt");

    private void RestoreWindowPlacement()
    {
        try
        {
            if (!File.Exists(WindowPath)) return;
            if (WindowPlacement.Parse(FilerConfig.ReadText(WindowPath)) is not { } saved)
                return; // 壊れていたら保存なしとして既定の場所へ

            // プライマリを先頭に。作業領域はタスクバーを除いた範囲。
            var screens = Screen.AllScreens
                .OrderByDescending(s => s.Primary)
                .Select(s => new WindowRect(s.WorkingArea.X, s.WorkingArea.Y,
                    s.WorkingArea.Width, s.WorkingArea.Height))
                .ToArray();
            var fit = WindowPlacement.FitToWorkAreas(saved.NormalBounds, screens);

            StartPosition = FormStartPosition.Manual;
            Bounds = new Rectangle(fit.X, fit.Y, fit.Width, fit.Height);
            _normalBounds = Bounds;
            _maximized = saved.Maximized;
            _maximizeOnShown = saved.Maximized;
        }
        catch { /* 場所が読めなくても既定の場所で起動する */ }
    }

    private void WindowMoved()
    {
        // 最大化・最小化中の座標で通常時の場所を壊さない。
        // 最小化では最大化していたかどうかの記憶も変えない。
        switch (WindowState)
        {
            case FormWindowState.Normal:
                if (Bounds.Width > 0 && Bounds.Height > 0) _normalBounds = Bounds;
                _maximized = false;
                break;
            case FormWindowState.Maximized:
                _maximized = true;
                break;
        }
        // ドラッグ中は連打せず、静かになってから1回。異常終了でも
        // 直近の場所が残るよう、終了時だけでなくここでも保存する。
        _windowTimer.Stop();
        _windowTimer.Start();
    }

    private void SaveWindowPlacement()
    {
        if (!_rememberWindow || _normalBounds.Width <= 0 || _normalBounds.Height <= 0)
            return;
        var text = WindowPlacement.Format(new SavedWindowPlacement(
            new WindowRect(_normalBounds.X, _normalBounds.Y,
                _normalBounds.Width, _normalBounds.Height),
            _maximized));
        // 一時ファイルへ書いてから置き換える。書いている途中で落ちたり、
        // 別プロセスと重なったりしても、半端な状態ファイルを残しにくい。
        var tmp = Path.Combine(ConfigFiles.DirectoryFor(_baseDir), $".window.{Environment.ProcessId}.tmp");
        try
        {
            ConfigFiles.Ensure(_baseDir);
            File.WriteAllText(tmp, text, new UTF8Encoding(false));
            File.Move(tmp, WindowPath, overwrite: true);
        }
        catch
        {
            try { File.Delete(tmp); } catch { }
            // 書けない場所でも本体は止めない
        }
    }

    // ---------- 履歴 ----------

    // 保存先はREMUJP自身の history.txt / history-wildcard.txt /
    // history-search.txt / history-destination.txt（REMUJP_config の中）。
    // 既存ファイラーの設定や履歴には
    // 触らない。書けなくても本体は止めない（InputHistory.Save）。
    private void SaveHistory() =>
        InputHistory.Save(_baseDir, InputHistoryKind.Folder, _history);

    private IReadOnlyList<string> RecordWildcard(string pattern)
    {
        _wildcardHistory = InputHistory.Record(_wildcardHistory, pattern);
        InputHistory.Save(_baseDir, InputHistoryKind.Wildcard, _wildcardHistory);
        return _wildcardHistory; // 行き先窓のYも同じ履歴をその場で使える
    }

    private IReadOnlyList<string> RecordSearch(string text)
    {
        _searchHistory = InputHistory.Record(_searchHistory, text);
        InputHistory.Save(_baseDir, InputHistoryKind.Search, _searchHistory);
        return _searchHistory; // 行き先窓のFも同じ履歴をその場で使える
    }

    private IReadOnlyList<string> RecordFolder(string path)
    {
        _history = InputHistory.Record(_history, path);
        SaveHistory();
        return _history; // 行き先窓のCtrl+Hも同じ履歴
    }

    private void RecordDestination(string path)
    {
        // 行き先が準備できた時点で呼ばれる。専用履歴とHの通常履歴の
        // 両方の先頭へ入れ、どちらも保存する。
        (_history, _destinationHistory) =
            InputHistory.RecordDestination(_history, _destinationHistory, path);
        SaveHistory();
        InputHistory.Save(_baseDir, InputHistoryKind.Destination, _destinationHistory);
    }

    // ---------- 移動 ----------

    private void GoParent()
    {
        try
        {
            if (FilerCore.ParentMoveFrom(_path) is { } move) GoParentMove(move);
        }
        catch (Exception ex) { _message = FilerCore.ShortError(ex); UpdateLabels(); }
    }

    /// <summary>
    /// 親への移動は全部ここ。親の一覧が読めたら、今出てきたフォルダに
    /// カーソルが置かれる（並び替えが何でも、見える所までスクロールして）。
    /// </summary>
    private void GoParentMove(ParentMove move) =>
        Navigate(move.ParentPath, selectPath: move.ChildPath);

    private void GoRoot()
    {
        try
        {
            var root = Path.GetPathRoot(_path);
            if (!string.IsNullOrEmpty(root)) Navigate(root);
        }
        catch { }
    }

    private void GoBack()
    {
        if (_back.Count == 0) return;
        var target = _back[^1];
        _back.RemoveAt(_back.Count - 1);
        _forward.Add(_path);
        Navigate(target, remember: false);
    }

    private void GoForward()
    {
        if (_forward.Count == 0) return;
        var target = _forward[^1];
        _forward.RemoveAt(_forward.Count - 1);
        _back.Add(_path);
        Navigate(target, remember: false);
    }

    private void InputPath()
    {
        // Hは書く欄と履歴が同じ画面。書いても、履歴から選んでも移動できる。
        // 存在しないフォルダやネットワーク先は Navigate／Reload の
        // 既存エラー処理へ渡し、本体は落とさない。開けた場所は
        // Reload が履歴の先頭へ入れる。
        var path = HistoryPrompt.Show(this, L.T("folderSpecify"),
            L.T("folderInputLabel"), _path, _history);
        if (!string.IsNullOrWhiteSpace(path)) Navigate(Environment.ExpandEnvironmentVariables(path.Trim()));
    }

    // REMUJP_config のtxtがあればそちらの名前で、無ければ移行用の
    // 既存config側の名前で言う。どちらも無ければ見つからない。
    private string MissingConfig(string name, string textFile, string jsonFile) =>
        File.Exists(ConfigFiles.PathFor(_baseDir, textFile))
            ? L.F("configEmpty", name, ConfigFiles.DisplayName(textFile))
            : _config.ZeroConfigDir is null
                ? L.F("configNotFound", name)
                : L.F("configEmpty", name, "config\\" + jsonFile);

    private void Jump()
    {
        if (_config.Jump.Count == 0)
        {
            _message = MissingConfig(L.T("jump"), "jump.txt", "Jump.json");
            UpdateLabels();
            return;
        }
        var picked = MenuPicker.ShowNested(this, L.T("jump"), _config.Jump, new Point(84, 82));
        if (!string.IsNullOrWhiteSpace(picked?.Value))
            Navigate(Environment.ExpandEnvironmentVariables(picked!.Value!));
    }

    private void JumpHistory()
    {
        if (_history.Count == 0)
        {
            _message = L.T("historyNone");
            UpdateLabels();
            return;
        }
        var picked = MenuPicker.ShowStrings(this, L.T("historyMove"), _history);
        if (!string.IsNullOrWhiteSpace(picked)) Navigate(picked!);
    }

    private void ChooseDrive()
    {
        string[] drives;
        try { drives = Environment.GetLogicalDrives(); }
        catch { drives = Array.Empty<string>(); }
        var defs = drives.Select(d => new MenuDef(d[..1], d, d)).ToArray();
        var picked = MenuPicker.Show(this, L.T("drive"), defs);
        if (picked?.Value is { } v) Navigate(v);
    }

    /// <summary>
    /// 数字キーで明示的に押されたドライブだけを開く。まず論理ドライブの
    /// 文字の一覧で見て、無ければその場で下の行へ出して今のフォルダに
    /// 残る。文字はあっても開けないもの（空のリムーバブル、切れた
    /// 割り当て等）は、その1台だけを画面の外で確かめてから移動するので、
    /// 画面は固まらず、他のドライブやネットワークを探しにも行かない。
    /// 確認の間に別の数字キーや別の移動があれば、遅れた結果は捨てる。
    /// 開ける時は通常の Navigate なので、履歴・監視・絞り込み解除・
    /// 最初の実項目のカーソルは普通の移動と同じ。今のドライブの
    /// 数字でもその根へ行く。
    /// </summary>
    private async void GoDrive(string root)
    {
        var request = ++_driveRequest;
        var from = _path;
        string[] drives;
        try { drives = Environment.GetLogicalDrives(); }
        catch { drives = Array.Empty<string>(); }
        if (!DriveKeys.IsListed(root, drives))
        {
            _message = L.F("pathMissing", root);
            UpdateLabels();
            return;
        }

        _message = L.F("openingPath", root);
        UpdateLabels();
        bool available;
        try { available = await Task.Run(() => Directory.Exists(root)); }
        catch { available = false; }

        if (IsDisposed || request != _driveRequest ||
            !FilerCore.PathComparer.Equals(from, _path)) return;
        if (!available)
        {
            _message = L.F("cannotOpen", root);
            UpdateLabels();
            return;
        }
        Navigate(root);
    }

    private void NewWindow()
    {
        var form = new MainForm(_config, _baseDir, _path,
            initialDisplay: _settings);
        form.Show();
        form.Activate();
    }

    private void SwitchWindow(int delta)
    {
        if (Windows.Count < 2) return;
        var i = Windows.IndexOf(this);
        var next = Windows[((i + delta) % Windows.Count + Windows.Count) % Windows.Count];
        next.Activate();
        next._list.Focus();
    }

    private void ListWindows()
    {
        var titles = Windows.Select(w => w._path).ToArray();
        var picked = MenuPicker.ShowStrings(this, L.T("windowsTitle"), titles);
        var target = Windows.FirstOrDefault(w => w._path == picked);
        target?.Activate();
    }

    // ---------- 表示 ----------

    private void InputWildcard()
    {
        // マスクがかかっている時にYをもう一度押したら、その場で
        // 解除する（窓は開かない。本人の選択 2026-12-19夜）。
        if (_wildcard is not null)
        {
            _wildcard = null;
            Rebuild();
            return;
        }
        // Yを開いたら常に空から始める（前回のマスクは残さない）。
        // 自動追加があるので *.* を出す必要はなくなった（本人の実機
        // 要望 2026-12-19夜。当初は *.* 始まりだった）。空のまま
        // Returnすればマスク解除になる。
        // 「前後に『*』を自動で追加」も付けた（F検索と同じ。本人の要望
        // 2026-12-19）。ONの時は、付ける前の形でなく付けた後の形が
        // マスクになり、履歴にもその形が残る。
        var result = HistoryPrompt.ShowWithCheck(this, L.T("wildcard"),
            L.T("wildcardLabel"),
            "", _wildcardHistory,
            L.T("searchAutoAsterisk"), _wildcardAutoAsterisk);
        if (result is null) return;
        _wildcardAutoAsterisk = result.Checked;
        var pattern = result.Checked
            ? MaskInput.ApplyAutoAsterisk(result.Text)
            : result.Text;
        // 空と *.* は今までどおり解除。解除の入力は履歴へ入れない。
        _wildcard = MaskInput.Normalize(pattern);
        if (_wildcard is not null) RecordWildcard(_wildcard);
        Rebuild();
    }

    // Fは「今のフォルダ以下を全部探す検索」。以前は表示中フォルダ内の
    // 名前絞り込みだったため、* や , を含む入力では何も起きなかった。
    // Pyxis／Zeroの実物どおり、対象は今いるフォルダの下全部で、
    // パターンは ; か , 区切りで複数、* ? のワイルドカードが使える。
    private void InputSearch()
    {
        if (OperationBusy()) return;
        var result = SearchDialog.Show(this, _searchInput, _searchHistory,
            _searchIncludeFolders, _searchAutoAsterisk);
        if (result is null) return;
        var patterns = FilerCore.ParseSearchPatterns(result.Text);
        if (patterns.Count == 0) return; // 空は検索しない（絞り込み解除はEsc）
        _searchInput = result.Text;
        _searchIncludeFolders = result.IncludeFolders;
        _searchAutoAsterisk = result.AutoAsterisk;
        RecordSearch(result.Text);
        _ = RunSearchAsync(patterns);
    }

    /// <summary>
    /// 検索の実行。コピー等と同じ _operation の枠で走らせるので、
    /// 本体側のEscは既存の分岐が中止として受ける。進み具合は
    /// 進捗ダイアログへ出す（下の行だけでは何が起きているか
    /// 分かりにくい、という実機の指摘で v0.1.52 から窓にした）。
    /// 結果は本体の一覧へ差し込まず、結果窓へ出す。
    /// </summary>
    private async Task RunSearchAsync(IReadOnlyList<string> patterns)
    {
        var cts = new CancellationTokenSource();
        _operation = cts;
        _operationVerb = L.T("search");
        _operationText = L.F("searchProgress", 0, 0);
        UpdateLabels();
        var root = _path;
        var includeFolders = _searchIncludeFolders;
        var autoAsterisk = _searchAutoAsterisk;
        var window = new SearchProgressWindow(this, cts.Cancel);
        _searchProgressWindow = window;
        void Progress(FilerCore.SearchProgress p) => window.Update(p);

        IReadOnlyList<FileEntry> found;
        try
        {
            found = await Task.Run(() => FilerCore.SearchTree(
                root, patterns, includeFolders, autoAsterisk, Progress, cts.Token));
        }
        catch (OperationCanceledException)
        {
            FinishSearchProgress(window);
            _message = L.T("searchCancelled");
            ClearOperation(cts);
            UpdateLabels();
            return;
        }
        catch (Exception ex)
        {
            FinishSearchProgress(window);
            _message = FilerCore.ShortError(ex);
            ClearOperation(cts);
            UpdateLabels();
            return;
        }
        FinishSearchProgress(window);
        ClearOperation(cts);
        if (IsDisposed) return;
        if (found.Count == 0)
        {
            // Pyxis／Zeroと同じく、見つからなければ結果窓ではなく言葉で出す。
            _message = L.T("searchNotFound");
            UpdateLabels();
            return;
        }
        ShowSearchResults(found, root);
    }

    private void FinishSearchProgress(SearchProgressWindow window)
    {
        window.Finish();
        if (ReferenceEquals(_searchProgressWindow, window))
            _searchProgressWindow = null;
    }

    private void ClearOperation(CancellationTokenSource cts)
    {
        if (!ReferenceEquals(_operation, cts)) return;
        _operation = null;
        _operationVerb = "";
        _operationText = "";
        cts.Dispose();
    }

    /// <summary>
    /// 結果を小さな別の窓へ出す。本体の一覧・監視・現在地には触らない
    /// ので、Escで結果窓を閉じれば検索前の状態がそのまま残る。
    /// 前の検索の結果窓が開いたままなら閉じてから出す。
    /// </summary>
    private void ShowSearchResults(IReadOnlyList<FileEntry> found, string root)
    {
        if (_searchResultsWindow is { IsDisposed: false } old)
        {
            old.Close();
            _searchResultsWindow = null;
        }
        // 結果窓の中の操作（C／M／D）も本体の同じ流れでやる。
        // 行き先の基準は検索したフォルダ（相対の行き先はそこから）。
        var ops = new SearchResultsWindow.Ops(
            (owner, items, move, notice, done) =>
                SearchCopyMove(items, move, owner, root, notice, done),
            (owner, items, marked, notice, done) =>
                SearchDelete(items, marked, owner, notice, done),
            OpenSearchResult,
            OpenSearchResultAction);
        var window = new SearchResultsWindow(this, found, root, _baseDir,
            JumpToSearchResult, ops, item => _settings.ColorOf(item));
        _searchResultsWindow = window;
        window.FormClosed += (_, _) =>
        {
            if (ReferenceEquals(_searchResultsWindow, window))
                _searchResultsWindow = null;
        };
        _message = L.F("searchFound", found.Count);
        UpdateLabels();
        window.Show(this);
    }

    /// <summary>
    /// 結果窓でフォルダの結果を選んだ時の移動。本体はそのフォルダへ
    /// 移る（ファイルの結果は OpenSearchResult が開くので、ここへ来る
    /// のはフォルダだけ）。行き先の決定は FilerCore.SearchJumpFor。
    /// </summary>
    private void JumpToSearchResult(FileEntry entry)
    {
        if (FilerCore.SearchJumpFor(entry) is not { } jump) return;
        if (IsDisposed) return;
        Activate();
        Navigate(jump.Folder, selectPath: jump.SelectPath);
        _list.Focus();
    }

    /// <summary>
    /// 結果窓でファイルの結果を開く。本体のEnterと全く同じ流れ:
    /// 実行ファイルは実行窓を先に出し、それ以外は関連付け等の判定
    /// （OpenDecided）で開く。結果の Name は相対パスなので、判定には
    /// 実名だけの項目として渡す（ItemRename と同じ扱い）。作業場所は
    /// そのファイルのあるフォルダ。理由の出し先は結果窓の下の行。
    /// </summary>
    private void OpenSearchResult(Form owner, FileEntry entry, Action<string> notice)
    {
        var item = entry with { Name = Path.GetFileName(entry.FullPath) };
        var dir = FilerCore.ParentOf(entry.FullPath) ?? _path;
        if (RunCommandLine.IsDirectExecutable(item.Name))
        {
            if (ExecutePrompt.Show(owner, item, _baseDir, dir) is not { } run) return;
            if (ConfirmUnblockedPath(run.File, owner, notice))
                Safe(() => FileOps.Start(run.File, run.Args, dir), notice);
            return;
        }
        OpenDecided(owner, dir, item, "Enter", notice);
    }

    /// <summary>
    /// 結果窓のE（編集）／V（表示）。Enter専用の実行確認は付けず、
    /// 本体のE／Vと同じく、名前と場所をEnterの時と同じに直して
    /// 開く判定（OpenDecided）へそのまま通す。
    /// </summary>
    private void OpenSearchResultAction(Form owner, FileEntry entry, string action,
        Action<string> notice)
    {
        var item = entry with { Name = Path.GetFileName(entry.FullPath) };
        var dir = FilerCore.ParentOf(entry.FullPath) ?? _path;
        OpenDecided(owner, dir, item, action, notice);
    }

    private void SetSearchMode(bool on)
    {
        _searchMode = on;
        // 検索中もIMEを野放し（NoControl）にしない。日本語IMEが
        // オンだと打った文字が変換待ちに吸われ、WM_CHARが来ないまま
        // 何も起きない（実機で「機能していない」になった原因）。
        // Offなら英数字はそのまま届き、日本語が要る時だけ自分で
        // IMEを入れ直せる。
        var mode = on ? ImeMode.Off : ImeMode.Disable;
        ImeMode = mode;
        _list.ImeMode = mode;
        _list.SearchMode = on;
        // 検索中は下の行の地色をカーソル行と同じにして、モードに
        // 入っていることを一目で分かるようにする。通常キーが
        // 効かない理由が、画面から読めるようにするため。
        var bar = on ? MenuTheme.SelectedBackground : Theme.BarBack;
        _status.BackColor = bar;
        _statusRight.BackColor = bar;
        _driveSpace.BackColor = bar;
        if (on) _list.Focus();
    }

    private void StartSearch()
    {
        _incSearch = "";
        _searchAnchor = _display.Cursor;
        SetSearchMode(true);
        UpdateLabels();
    }

    // 打つたびに、一覧を絞らず名前の頭が合う最初の項目へ飛ぶ。
    // 合うものが無い文字は受け付けない（入力もカーソルもそのまま）。
    // Zero実機で確認した挙動: 探す起点はモードへ入った時にいた項目
    // そのもの（含む）で、端まで無ければ先頭へ回る。
    private void IncrementalType(char c)
    {
        var text = _incSearch + c;
        var i = FilerCore.IncrementalMatch(_display.Items, text,
            Math.Max(-1, _searchAnchor - 1));
        if (i < 0) return;
        _incSearch = text;
        SetCursor(i);
    }

    // Zero実機で確認した挙動: 1字消してもカーソルは動かない
    // （短くなった入力でも、今いる項目は必ず合うため）。
    private void IncrementalBack()
    {
        if (_incSearch.Length == 0) return;
        _incSearch = _incSearch[..^1];
        UpdateLabels();
    }

    // 検索モードを抜ける。入力は消え、カーソルは今いる項目のまま。
    private void ExitSearch()
    {
        _incSearch = "";
        SetSearchMode(false);
        UpdateLabels();
    }

    private void IncrementalNext()
    {
        var i = FilerCore.IncrementalMatch(
            _display.Items, _incSearch, _display.Cursor);
        if (i >= 0) SetCursor(i);
    }

    private void ClearFilter()
    {
        _wildcard = null;
        _incSearch = "";
        SetSearchMode(false);
        Rebuild();
    }

    private void ToggleHidden()
    {
        var on = !(_settings.ShowHidden || _settings.ShowSystem);
        _settings.ShowHidden = on;
        _settings.ShowSystem = on;
        Rebuild();
    }

    private void SetSort(SortKind kind)
    {
        _settings.ToggleSort(kind); // F5/F6/F7は今までどおり
        SortChanged();
    }

    /// <summary>
    /// キーで変えた並びをその場で display.txt へ残し、次に開く窓の
    /// 既定にもする。移動は _settings を触らないので、次のフォルダも
    /// ジャンプ先も別のドライブも今の並びのまま。書けなくても
    /// この窓と新しい窓では効き、理由を下の行に出すだけで続ける。
    /// </summary>
    private string? PersistSort()
    {
        _config.Display.Sort = _settings.Sort;
        _config.Display.Descending = _settings.Descending;
        return _settings.SaveSort(ConfigFiles.PathFor(_baseDir, "display.txt"),
                out var error)
            ? null : L.F("settingsSaveFailed", error ?? "");
    }

    private void SortChanged()
    {
        if (PersistSort() is { } error) _notice.Show(error);
        Rebuild();
    }

    /// <summary>
    /// Wキー: 名前だけで並べる状態の入り切り。入っている間は
    /// フォルダ優先も分類の枠も外れ、名前の昇順だけになる。
    /// もう一度押すと、入る前の並びへ戻る。その場で display.txt
    /// へ残し、次に開く窓の既定にもする。
    /// </summary>
    private void ToggleNameOnly()
    {
        _settings.ToggleNameOnly();
        if (PersistNameOnly() is { } error) _notice.Show(error);
        Rebuild();
    }

    private string? PersistNameOnly()
    {
        _config.Display.Sort = _settings.Sort;
        _config.Display.Descending = _settings.Descending;
        _config.Display.FolderFirst = _settings.FolderFirst;
        _config.Display.Classification = _settings.Classification;
        _config.Display.NameOnly = _settings.NameOnly;
        _config.Display.SavedSort = _settings.SavedSort;
        _config.Display.SavedDescending = _settings.SavedDescending;
        _config.Display.SavedFolderFirst = _settings.SavedFolderFirst;
        _config.Display.SavedClassification = _settings.SavedClassification;
        try
        {
            _settings.Save(ConfigFiles.PathFor(_baseDir, "display.txt"));
            return null;
        }
        catch (Exception ex)
        {
            return L.F("settingsSaveFailed", FilerCore.ShortError(ex));
        }
    }

    private void ChooseSort()
    {
        // Sの次の一文字で即座に決まる。方法のキーは順を勝手に反転せず、
        // F／Bで昇順／降順をはっきり選ぶ。カーソルとマークは
        // Rebuildが同じパスから保ち、親の行は常に先頭。
        if (_settings.ApplySortKey(SortPrompt.Show(this, _settings)))
            SortChanged();
    }

    private void ShowSettings()
    {
        if (SettingsDialog.Show(this, _settings, _config.StartPath, _path)
                is not { } result) return;
        try
        {
            result.Settings.Save(ConfigFiles.PathFor(_baseDir, "display.txt"));
        }
        catch (Exception ex)
        {
            _notice.Show(L.F("settingsSaveFailed", FilerCore.ShortError(ex)));
            UpdateLabels();
            return;
        }
        // 開始フォルダは filer.txt の start 行だけ。変えた時だけ書き、
        // 手で書いた他の行は残す。書けなければ理由を出して続ける。
        string? startError = null;
        if (!string.Equals(result.StartPath ?? "", _config.StartPath ?? "",
                StringComparison.Ordinal))
        {
            if (StartFolder.Save(_baseDir, result.StartPath, out startError))
                _config.StartPath = result.StartPath;
        }
        _settings = result.Settings;
        _config.Display = _settings.Clone();
        _notice.Show(startError is not null
            ? L.F("startFolderSaveFailed", startError)
            : L.T("settingsSaved") +
              (result.Invalid ? "  " + L.T("settingsInvalid") : ""));
        Rebuild();
    }

    // ---------- マーク ----------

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
        if (_display.Current is not { IsParent: false } item) return; // 親の行はマークしない
        // マークと前進を1回の差し替えで済ませる。間にラベル更新を
        // 挟むと、キーリピートの打鍵ごとにレイアウト計算と全件集計
        // が二重に走り、連続マークが打鍵に追いつかなくなる。
        // 集計は付け外しの差分で保ち、最終値は従来と一致する。
        var before = CurrentMarkedSummary();
        var marks = new HashSet<string>(_display.Marks, FilerCore.PathComparer);
        var added = !marks.Remove(item.FullPath);
        if (added) marks.Add(item.FullPath);
        _display = _display with
        {
            Marks = marks,
            // 1行移動なので、一番下をマークしたら一番上へ回る
            Cursor = FilerCore.WrapCursor(_display.Cursor, _display.Items.Count, 1),
        };
        _list.State = _display;
        SeedMarkedSummary(marks,
            FilerCore.AdjustMarked(before, item, added));
        UpdateLabels();
    }

    private void MarkVisible(Func<FileEntry, bool> where, bool reverse = false)
    {
        var marks = new HashSet<string>(_display.Marks, FilerCore.PathComparer);
        foreach (var item in _display.Items.Where(x => !x.IsParent && where(x)))
        {
            if (reverse)
            {
                if (!marks.Remove(item.FullPath)) marks.Add(item.FullPath);
            }
            else marks.Add(item.FullPath);
        }
        SetMarks(marks);
    }

    private void WildMark()
    {
        var pattern = TextPrompt.Show(this, L.T("markWildcard"), L.T("markWildcardLabel"), "*.*");
        if (string.IsNullOrWhiteSpace(pattern)) return;
        MarkVisible(x => FilerCore.WildcardMatch(pattern.Trim(), x.Name));
    }

    /// <summary>操作対象は、見えているマーク。無ければカーソルの1件。親の行は入れない。</summary>
    private IReadOnlyList<FileEntry> Selected() => FilerCore.SelectedItems(_display);

    // ---------- 開く・実行 ----------

    private string? ZeroDir => _config.ZeroDir;

    /// <summary>
    /// Windowsに開かせる直前の確認。インターネットから来た印が付いた
    /// 実行ファイルは、ファイラーからだとSmartScreenの「詳細情報→実行」
    /// が出せず実行できないになるので、その1ファイルについて本人に聞く。
    /// はいの時だけ印を消して進み、いいえ・確認失敗なら何もしない（false）。
    /// </summary>
    private bool ConfirmUnblocked(FileEntry item, Form? owner = null,
        Action<string>? setMessage = null) =>
        item.IsDirectory || ConfirmUnblockedPath(item.FullPath, owner, setMessage);

    private bool ConfirmUnblockedPath(string path, Form? owner = null,
        Action<string>? setMessage = null)
    {
        owner ??= this;
        setMessage ??= MainMessage;
        var item = (Name: Path.GetFileName(path), FullPath: path);
        if (MarkOfWeb.IsExecutableName(item.Name))
        {
            if (!FileOps.TryReadZoneIdentifier(item.FullPath, out var zone, out var error))
            {
                setMessage(L.F("blockCheckFailed", error));
                return false;
            }
            if (MarkOfWeb.NeedsPrompt(item.Name, zone))
            {
                var answer = MessageBox.Show(owner,
                    L.F("blockedPrompt", item.FullPath),
                    L.T("blockedFile"), MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
                if (answer != DialogResult.Yes) return false; // 何もしない
                if (!FileOps.TryRemoveZoneIdentifier(item.FullPath, out error))
                {
                    setMessage(L.F("unblockFailedNotRun", error));
                    return false;
                }
                setMessage(L.F("unblocked", item.Name));
            }
        }
        return true;
    }

    private void OpenWithWindowsChecked(FileEntry item, Form? owner = null,
        string? path = null, Action<string>? setMessage = null)
    {
        if (ConfirmUnblocked(item, owner, setMessage))
            Safe(() => FileOps.OpenWithWindows(item.FullPath, path ?? _path), setMessage);
    }

    /// <summary>
    /// 判定（FilerConfig.DecideOpen）のとおりに開く。順序の正解は判定側1か所。
    /// Windowsの関連付けだけは、実際に開かせてみるまで有無が分からないので、
    /// 「あるつもり」で判定し、関連付けなしが返ったら「なし」で判定し直して
    /// * の内蔵表示等へ落とす。実エラーは落とさず、下の行に理由を出す。
    /// </summary>
    private void OpenDecided(FileEntry item, string action) =>
        OpenDecided(this, _path, item, action, MainMessage);

    // 行き先窓・結果窓のV／Eもこの同じ判定・同じ確認を通す。窓と
    // 表示中の場所と、理由の出し先だけが違う。
    private void OpenDecided(Form owner, string path, FileEntry item,
        string action, Action<string> setMessage)
    {
        var decision = _config.DecideOpen(item.Name, action, windowsHasAssociation: true);
        if (decision.Route == OpenRoute.Windows)
        {
            if (!ConfirmUnblocked(item, owner, setMessage)) return;
            var result = FileOps.TryOpenWithWindowsAssociation(
                item.FullPath, path, owner.Handle, out var error);
            if (result == FileOps.WindowsOpen.Opened) return;
            if (result == FileOps.WindowsOpen.Failed)
            {
                setMessage(L.F("windowsAssocFailed", error, item.Name));
                return;
            }
            decision = _config.DecideOpen(item.Name, action, windowsHasAssociation: false);
        }

        switch (decision.Route)
        {
            case OpenRoute.SpecificAssoc:
            case OpenRoute.FallbackAssoc:
                RunAssoc(decision.Assoc!, item, owner, path, setMessage);
                break;
            case OpenRoute.Editor:
                Safe(() => FileOps.Start(_config.Editor, FileOps.Quote(item.FullPath), path),
                    setMessage);
                break;
            case OpenRoute.Windows: // 落とし先が無い動作。従来どおりWindowsへ
                OpenWithWindowsChecked(item, owner, path, setMessage);
                break;
            default:
                ViewFile(item, path, setMessage);
                break;
        }
    }

    private void OpenCurrent(string action)
    {
        if (_display.Current is not { } item) return;
        // 親の行 <..> はBkSpと同じ移動で、出てきたフォルダにカーソルを
        // 置く。普通のフォルダへ入る時は今までどおり最初の実項目。
        if (FilerCore.ParentMoveFromRow(item, _path) is { } move)
        {
            GoParentMove(move);
            return;
        }
        if (item.IsDirectory) { Navigate(item.FullPath); return; }

        // 実行ファイルだけは一発で実行せず、実行窓を先に出す。
        // 窓でもう一度Enterして初めて実行される。フォルダは上で
        // そのまま入り、データファイルの関連付けも二段にしない。
        if (action == "Enter" && RunCommandLine.IsDirectExecutable(item.Name))
        {
            if (ExecutePrompt.Show(this, item, _baseDir, _path) is not { } run) return;
            // 名前を直した場合も、実際に実行するファイルの印を確認する。
            // 実行窓でZone.Identifier確認・既定Noを迂回しない。
            if (ConfirmUnblockedPath(run.File))
                Safe(() => FileOps.Start(run.File, run.Args, _path));
            return;
        }
        OpenDecided(item, action);
    }

    private void RunAssoc(AssocDef assoc, FileEntry item, Form owner,
        string path, Action<string> setMessage)
    {
        if (assoc.Command.StartsWith("@view", StringComparison.OrdinalIgnoreCase))
        {
            ViewFile(item, path, setMessage);
            return;
        }
        if (assoc.Command is "$C" or "$F")
        {
            OpenWithWindowsChecked(item, owner, path, setMessage);
            return;
        }
        Safe(() =>
        {
            var command = FileOps.Expand(assoc.Command, item.FullPath, path, ZeroDir);
            var args = string.IsNullOrWhiteSpace(assoc.Args)
                ? FileOps.Quote(item.FullPath)
                : FileOps.Expand(assoc.Args!, item.FullPath, path, ZeroDir);
            FileOps.Start(command, args, path);
        }, setMessage);
    }

    private void EditCurrent()
    {
        if (_display.Current is not { } item || item.IsDirectory) return;
        OpenDecided(item, "E");
    }

    private void RunWithWindows()
    {
        if (_display.Current is { IsParent: false } item)
            OpenWithWindowsChecked(item);
    }

    /// <summary>
    /// テキスト表示は、同じexeを別プロセスで開く（Viewer.cs）。ここへ
    /// 来るのは関連付けの判定で内蔵表示になったものだけで、個別指定や
    /// Windows側で開くもの（画像等）の優先順位は今までどおり。
    /// </summary>
    private void ViewFile(FileEntry item) => ViewFile(item, _path, MainMessage);

    private void ViewFile(FileEntry item, string path, Action<string> setMessage) =>
        Safe(() => Viewer.Launch(item.FullPath, path), setMessage);

    private void Launch()
    {
        if (_config.Launcher.Count == 0)
        {
            _message = MissingConfig(L.T("launcher"), "launcher.txt", "Launcher.json");
            UpdateLabels();
            return;
        }
        var picked = MenuPicker.ShowNested(this, L.T("launcher"), _config.Launcher, new Point(84, 82));
        if (string.IsNullOrWhiteSpace(picked?.Value)) return;
        Safe(() =>
        {
            var file = _display.Current is { IsParent: false } c ? c.FullPath : null;
            var command = FileOps.Expand(picked!.Value!, file, _path, ZeroDir);
            var args = picked.Args is null ? "" : FileOps.Expand(picked.Args, file, _path, ZeroDir);
            var work = picked.WorkDir is null
                ? _path
                : FileOps.Expand(picked.WorkDir, file, _path, ZeroDir).Trim('"');
            FileOps.Start(command, args, work);
        });
    }

    /// <summary>
    /// ドロップオープン（O）。Pyxisと同じく、動作中でドロップを
    /// 受け付けるアプリの窓から1つ選び、対象をその窓へドロップ
    /// として渡す。アプリの登録や新規起動はしない。対象が無ければ
    /// 窓も開かない。渡せなかった時（窓が消えた等）だけ理由を出す。
    /// </summary>
    private void DropOpen()
    {
        var targets = DropOpenRules.Targets(_display);
        if (targets.Count == 0) return;
        var picked = DropOpenDialog.Show(this, DropOpenWindows.Enumerate());
        if (picked is null) return;
        var paths = targets.Select(x => x.FullPath).ToArray();
        if (!DropOpenWindows.Send(picked.Handle, paths))
        {
            _message = L.T("dropOpenGone");
            UpdateLabels();
        }
    }

    private void RunCommand()
    {
        var command = TextPrompt.Show(this, L.T("command"),
            L.T("commandLabel"), "");
        if (command is null) return;
        if (string.IsNullOrWhiteSpace(command)) { OpenShell(_config.Shell); return; }
        Safe(() =>
        {
            if (string.Equals(_config.Shell, "powershell", StringComparison.OrdinalIgnoreCase))
                FileOps.Start("powershell.exe", "-NoExit -Command " + FileOps.Quote(command), _path);
            else
                FileOps.Start("cmd.exe", "/k " + command, _path);
        });
    }

    private void OpenShell(string shell) =>
        Safe(() => FileOps.Start(
            string.Equals(shell, "powershell", StringComparison.OrdinalIgnoreCase)
                ? "powershell.exe" : "cmd.exe", "", _path));

    // ---------- ファイル操作 ----------
    // 本体は Transfer.cs／Deletion.cs。ここは一度に1つだけにすることと、
    // 進み具合を下の行へ出すこと、中止と終了の競合を無くすことだけ。

    private bool OperationBusy()
    {
        if (_operation is null) return false;
        _message = L.F("operationBusy", _operationVerb);
        UpdateLabels();
        return true;
    }

    private async Task<OperationResult?> RunOperation(string verb,
        Func<Action<OperationProgress>, CancellationToken, OperationResult> work,
        string? progressVerb = null, bool deletionProgress = false)
    {
        if (OperationBusy()) return null;
        var cts = new CancellationTokenSource();
        _operation = cts;
        _operationVerb = verb;
        _operationText = L.F("operationRunning", verb);
        UpdateLabels();
        // コピー・移動・Ctrl+Vと削除がPyxis式の窓。短ければ出ない。
        var window = progressVerb is null ? null :
            new OperationProgressWindow(this, progressVerb, cts.Cancel,
                deletionProgress);
        _progressWindow = window;
        void Progress(OperationProgress p)
        {
            if (window is not null) { window.Update(p); return; }
            var text = FileTransfer.FormatProgress(verb, p);
            if (IsDisposed) return;
            try { BeginInvoke(() => { _operationText = text; UpdateLabels(); }); }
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
            if (ReferenceEquals(_progressWindow, window)) _progressWindow = null;
            _operation = null;
            _operationVerb = "";
            _operationText = "";
            cts.Dispose();
            // 操作中に「中止して閉じる」と言われた窓は、片付けが済んでから閉じる。
            foreach (var w in Windows.Where(w => w._closeAfterOperation).ToArray())
            {
                w._closeAfterOperation = false;
                if (!w.IsDisposed) w.Close();
            }
        }
    }

    /// <summary>
    /// 操作の結果表示。要約は下の行に残し、できなかった項目があれば
    /// まとめて一覧の窓を1回出す（2026-12-18本人の決め: 処理は止めず、
    /// 終わってから失敗した名前と理由を一覧で1回だけ）。下の1行だけ
    /// では、ロック中のファイルの移動が無言で終わったように見えた。
    /// </summary>
    private void ShowResult(OperationResult result, string summary)
    {
        Reload(summary);
        if (!IsDisposed) OperationProblemsWindow.ShowIfAny(this, result);
    }

    /// <summary>
    /// 同名フォルダーの統合確認。操作は画面の外で動いているので、
    /// 聞く時だけ画面側へ戻す。選ばれているのは前回の明示選択
    /// （初回はY）で、聞けなければ統合しない。
    /// </summary>
    private bool ConfirmMerge(MergeRequest request)
    {
        if (IsDisposed) return false;
        if (InvokeRequired)
        {
            try { return (bool)Invoke(() => ConfirmMerge(request)); }
            catch { return false; }
        }
        _progressWindow?.ShowNow();
        Form owner = _progressWindow is { Visible: true, IsDisposed: false } progress
            ? progress : this;
        return MergePrompt.Show(owner, request, _baseDir);
    }

    /// <summary>同名ファイルの上書き確認。聞く時だけ画面側へ戻す。</summary>
    private ConflictDecision ConfirmConflict(ConflictRequest request) =>
        ConfirmConflict(request, "overwriteHead");

    private ConflictDecision ConfirmConflict(ConflictRequest request, string headKey)
    {
        if (IsDisposed) return ConflictDecision.Cancel;
        if (InvokeRequired)
        {
            try { return (ConflictDecision)Invoke(() => ConfirmConflict(request, headKey)); }
            catch { return ConflictDecision.Cancel; }
        }
        _progressWindow?.ShowNow(); // 進捗は止まり、確認が前に出る
        Form owner = _progressWindow is { Visible: true, IsDisposed: false } progress
            ? progress : this;
        return OverwritePrompt.Show(owner, request, headKey);
    }

    /// <summary>
    /// C／Mで実際に処理できた項目だけマークを外す。失敗・スキップ・
    /// 未処理は残し、対象外のマークには触らない。貼り付けやドロップは
    /// マーク操作ではないので、ここを通らないものは従来どおり。
    /// </summary>
    private void ClearCompletedCopyMoveMarks(OperationResult result)
    {
        var remaining = result.RemainingMarks(_display.Marks);
        if (remaining.Count != _display.Marks.Count) SetMarks(remaining);
    }

    private void CopyMove(bool move) => CopyMoveItems(move, Selected());

    /// <summary>自前メニューから。対象はメニュー側で決めた一式。</summary>
    private async void CopyMoveItems(bool move, IReadOnlyList<FileEntry> items) =>
        await CopyMoveRun(move, items, this, _path,
            notice: text => { _notice.Show(text); UpdateLabels(); },
            finish: (result, summary) =>
            {
                ClearCompletedCopyMoveMarks(result);
                ShowResult(result, summary);
            });

    /// <summary>
    /// 検索結果窓からのコピー／移動。本体と同じ流れ・同じダイアログを
    /// 使い、親窓と知らせの行き先だけ結果窓へ替える。終わったら
    /// 本体の一覧も読み直し、失敗は結果窓の前に一覧で出す。
    /// </summary>
    internal void SearchCopyMove(IReadOnlyList<FileEntry> items, bool move,
        Form owner, string root, Action<string> notice,
        Action<OperationResult> completed) =>
        _ = CopyMoveRun(move, items, owner, root, notice,
            finish: (result, summary) =>
            {
                Reload();
                OperationProblemsWindow.ShowIfAny(owner, result);
                notice(summary);
                completed(result);
            });

    private async Task CopyMoveRun(bool move,
        IReadOnlyList<FileEntry> items, Form owner, string displayed,
        Action<string> notice, Action<OperationResult, string> finish)
    {
        var verb = move ? L.T("move") : L.T("copy");
        try
        {
            if (_operation is not null)
            {
                if (ReferenceEquals(owner, this)) OperationBusy();
                else notice(L.F("operationBusy", _operationVerb));
                return;
            }
            if (items.Count == 0)
            {
                notice(L.F("notPerformed", verb, L.T("noTarget")));
                return;
            }

            // 既存Zeroの実画面の手触り。行き先は空から始まり、書いても、
            // 下キーで前の行き先を呼び出しても、動作中の窓・ジャンプ・参照・
            // 空のままEnterしたフォルダー選択画面で選んでもよい。
            // 前の行き先を最初から入れてはおかない。書いた行き先が
            // 無ければ作る（相対は displayed 基準。本体は表示中の
            // フォルダ、結果窓からなら検索したフォルダ）。作れなければ
            // 無言で終わらず、書いた文字と統合確認を残したまま理由を出して
            // 入力へ戻す。
            var initialText = "";
            var destinationError = "";
            var confirmMergeCheck = true;
            while (true)
            {
                var choice = DestinationDialog.Show(owner, verb, items.Count, displayed,
                    _destinationHistory, Windows.Select(w => w._path).ToArray(),
                    _config.Jump, MissingConfig(L.T("jump"), "jump.txt", "Jump.json"), _history,
                    new ViewOptions(ShowHidden: _settings.ShowHidden,
                        Sort: _settings.Sort, Descending: _settings.Descending,
                        Settings: _settings), _baseDir,
                    initialText, destinationError, confirmMergeCheck,
                    _wildcardHistory, RecordWildcard,
                    // 行き先窓は主窓の設定そのものを表示しているので、
                    // そこで変えた並びも主窓と同じく display.txt へ残し、
                    // 主窓の一覧もその場でそろえる。書くのはこの1回だけ。
                    () => { var e = PersistSort(); Rebuild(); return e; },
                    // 行き先窓を普通の窓にほぼそろえるための、主窓側の
                    // 履歴・番号ジャンプ・開く判定への入口。別方式は作らない。
                    new PickerHost(_config, _searchHistory, RecordSearch,
                        RecordFolder, _numbered, () => Rebuild(),
                        OpenDecided,
                        (path, item, setMessage) => ViewFile(item, path, setMessage),
                        () => _operation is null ? null
                            : L.F("operationBusy", _operationVerb)));
                if (choice is null)
                {
                    notice(L.F("operationAbandoned", verb));
                    return;
                }
                var dest = DestinationTransfer.Normalize(choice.Path);
                string? preparationError = null;
                _notice.Clear();
                _message = L.T("checkingDestination");
                UpdateLabels();

                // 行き先の準備（作成を含む）から実転送までは、テストと
                // 同じ DestinationTransfer。操作ゲートの中、画面の外で
                // 行うので、明示されたUNCや切れたドライブでも固まらない。
                var result = await RunOperation(verb,
                    (p, t) => DestinationTransfer.Execute(items, choice, displayed,
                        move, p, t,
                        confirmMerge: ConfirmMerge,
                        confirmConflict: ConfirmConflict,
                        usableDestination: usable =>
                        {
                            try { BeginInvoke(() => RecordDestination(usable)); }
                            catch { }
                        },
                        preparationFailed: error => preparationError = error,
                        resolvedDestination: resolved => dest = resolved),
                    progressVerb: verb);
                if (IsDisposed) return;
                if (result is null)
                {
                    notice(L.F("anotherOperation", verb, dest));
                    return;
                }
                if (preparationError is not null)
                {
                    initialText = choice.Path;
                    destinationError = preparationError;
                    confirmMergeCheck = choice.ConfirmMerge;
                    continue;
                }
                finish(result, result.Summary(verb, dest));
                return;
            }
        }
        catch (Exception ex)
        {
            if (IsDisposed) return;
            notice(L.F("notPerformed", verb, FilerCore.ShortError(ex)));
        }
    }

    private void PackZip() => PackZipRun(Selected());

    private async void PackZipRun(IReadOnlyList<FileEntry> items)
    {
        var verb = L.T("pack");
        try
        {
            if (OperationBusy()) return;
            if (items.Count == 0)
            {
                _notice.Show(L.F("notPerformed", verb, L.T("noTarget")));
                UpdateLabels();
                return;
            }
            var initial = Archive.DefaultPackName(items, _path);
            var error = "";
            string name;
            while (true)
            {
                var text = TextPrompt.Show(this, verb,
                    (error.Length > 0 ? error + "  /  " : "") +
                    L.F("packLabel", items.Count), initial);
                if (text is null)
                {
                    _notice.Show(L.F("operationAbandoned", verb));
                    UpdateLabels();
                    return;
                }
                var normalized = Archive.NormalizePackName(text, _path);
                if (normalized.Name is { } ok) { name = ok; break; }
                initial = text;
                error = normalized.Error ?? L.T("nameEmpty");
            }
            var destination = Path.Combine(_path, name);
            _notice.Clear();
            var result = await RunOperation(verb,
                (p, t) => Archive.Pack(items, destination, p, t),
                progressVerb: verb);
            if (result is null || IsDisposed) return;
            ShowResult(result, result.Summary(verb, destination));
        }
        catch (Exception ex)
        {
            if (IsDisposed) return;
            _notice.Show(L.F("notPerformed", verb, FilerCore.ShortError(ex)));
            UpdateLabels();
        }
    }

    private void UnpackZip() => UnpackZipRun(Selected());

    private async void UnpackZipRun(IReadOnlyList<FileEntry> items)
    {
        var verb = L.T("unpack");
        try
        {
            if (OperationBusy()) return;
            if (!items.Any(x => !x.IsDirectory && Archive.IsZipName(x.Name)))
            {
                _notice.Show(L.F("notPerformed", verb, L.T("zipNoZipSelected")));
                UpdateLabels();
                return;
            }
            var initial = _path; // 既定は今表示しているフォルダ
            var error = "";
            string destination;
            while (true)
            {
                var text = TextPrompt.Show(this, verb,
                    (error.Length > 0 ? error + "  /  " : "") +
                    L.F("unpackLabel", items.Count), initial);
                if (text is null)
                {
                    _notice.Show(L.F("operationAbandoned", verb));
                    UpdateLabels();
                    return;
                }
                initial = text;
                var expanded = Environment.ExpandEnvironmentVariables(text.Trim());
                if (expanded.Length == 0)
                {
                    error = L.T("destinationMissing");
                    continue;
                }
                try { destination = Path.GetFullPath(expanded, _path); }
                catch (Exception ex)
                {
                    error = FilerCore.ShortError(ex);
                    continue;
                }
                if (File.Exists(destination))
                {
                    error = L.T("zipDestIsFile");
                    continue;
                }
                break;
            }
            _notice.Clear();
            var result = await RunOperation(verb,
                (p, t) => Archive.Unpack(items, destination, p, t,
                    confirmConflict: request =>
                        ConfirmConflict(request, "zipOverwriteHead")),
                progressVerb: verb);
            if (result is null || IsDisposed) return;
            ShowResult(result, result.Summary(verb, destination));
        }
        catch (Exception ex)
        {
            if (IsDisposed) return;
            _notice.Show(L.F("notPerformed", verb, FilerCore.ShortError(ex)));
            UpdateLabels();
        }
    }

    private void DeleteSelected() => DeleteItems(Selected());

    /// <summary>
    /// Dと自前メニューの削除。対象は呼び出し側で決めた一式で、
    /// 確認と削除本体は DeleteRun の既存のまま。
    /// </summary>
    private async void DeleteItems(IReadOnlyList<FileEntry> items)
    {
        if (items.Count == 0) return;
        var marked = items.Any(x => _display.Marks.Contains(x.FullPath));
        await DeleteRun(items, marked, this,
            notice: text => { _notice.Show(text); UpdateLabels(); },
            finish: (result, summary) => ShowResult(result, summary));
    }

    /// <summary>
    /// 検索結果窓からの削除。本体と同じ確認・同じ削除本体を使い、
    /// 親窓と知らせの行き先だけ結果窓へ替える。
    /// </summary>
    internal void SearchDelete(IReadOnlyList<FileEntry> items, bool marked,
        Form owner, Action<string> notice,
        Action<OperationResult> completed) =>
        _ = DeleteRun(items, marked, owner, notice,
            finish: (result, summary) =>
            {
                Reload();
                OperationProblemsWindow.ShowIfAny(owner, result);
                notice(summary);
                completed(result);
            });

    private async Task DeleteRun(IReadOnlyList<FileEntry> items, bool marked,
        Form owner, Action<string> notice,
        Action<OperationResult, string> finish)
    {
        if (_operation is not null)
        {
            if (ReferenceEquals(owner, this)) OperationBusy();
            else notice(L.F("operationBusy", _operationVerb));
            return;
        }
        // Dの次にY、という習慣のまま。Y完全削除、Rゴミ箱、Nキャンセル。
        var choice = DeletePrompt.Show(owner, items, marked);
        if (choice is DeleteChoice.Cancel or DeleteChoice.None) return;
        var result = await RunOperation(L.T("delete"), (p, t) =>
            choice == DeleteChoice.Permanent
                ? Deletion.DeletePermanently(items, p, t)
                : FileOps.DeleteToRecycleBin(items, p, t),
            progressVerb: L.T("delete"), deletionProgress: true);
        if (result is null || IsDisposed) return;
        finish(result, result.Summary(choice == DeleteChoice.Permanent ? L.T("permanentDelete") : L.T("recycleBin")));
    }

    private void RenameCurrent()
    {
        if (OperationBusy()) return;
        if (_display.Current is not { IsParent: false } item) return;
        var name = TextPrompt.Show(this, L.T("rename"), L.T("newName"), item.Name,
            RenameSelection.Length(item.Name, item.IsDirectory));
        var renamed = ItemRename.Rename(_path, item, name);
        // 理由は、読み直しでも消えない知らせ側へ出す。下の1行だけ
        // では見落として「できない」で終わる（2026-12-19実機報告）。
        if (renamed.Error is { } error) { _notice.Show(error); UpdateLabels(); }
        else if (renamed.Path is not null) Reload();
    }

    /// <summary>
    /// Gのショートカット作成。Explorerのメニューの項目に頼らず、
    /// 対象と同じフォルダへ本体が直接 .lnk を作る（Shortcut.cs）。
    /// メニューが出せない環境でも作れることが目的で、メニュー側の
    /// 「ショートカットの作成」と二重にあっても害は無い。
    /// </summary>
    private void CreateShortcuts() => CreateShortcutsRun(Selected());

    private async void CreateShortcutsRun(IReadOnlyList<FileEntry> items)
    {
        if (OperationBusy()) return;
        if (items.Count == 0)
        {
            _message = L.T("noTarget");
            UpdateLabels();
            return;
        }
        var result = await RunOperation(L.T("createShortcut"),
            (p, t) => ShortcutCreation.Create(items, p, t));
        if (result is null || IsDisposed) return;
        ShowResult(result, result.Summary(L.T("createShortcut")));
    }

    private void NewFolder()
    {
        if (OperationBusy()) return;
        var name = TextPrompt.Show(this, L.T("newFolder"), L.T("folderName"), "");
        var made = FolderCreation.Create(_path, name);
        if (made.Error is { } error) { _message = error; UpdateLabels(); }
        else if (made.Path is not null) Reload();
    }

    private void NewFile()
    {
        if (OperationBusy()) return;
        var name = TextPrompt.Show(this, L.T("newFile"), L.T("newFileLabel"), "");
        if (string.IsNullOrWhiteSpace(name)) return;
        Safe(() =>
        {
            var path = Path.Combine(_path, name.Trim());
            if (!File.Exists(path)) File.WriteAllText(path, "");
            FileOps.Start(_config.Editor, FileOps.Quote(path), _path);
            Reload();
        });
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
            return;
        }
        var answer = MessageBox.Show(this,
            L.F("unblockWithoutRun", text),
            L.T("attributes"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
            MessageBoxDefaultButton.Button2);
        if (answer != DialogResult.Yes) return;
        _message = FileOps.TryRemoveZoneIdentifier(item.FullPath, out error)
            ? L.F("unblocked", item.Name)
            : L.F("unblockFailed", error);
        UpdateLabels();
    }


    /// <summary>
    /// Alt+Enterとファイルメニューの「プロパティ」。どちらも同じで、
    /// Windows標準の窓を出す。対象は見えているマーク、無ければ
    /// カーソルの1件。親の行だけなら対象なし。複数マークは
    /// エクスプローラーと同じまとめた窓。出せなくても理由を下の行に
    /// 出すだけで、本体はそのまま続く。
    /// </summary>
    private void ShowProperties()
    {
        var plan = FilePropertiesRules.Plan(_display,
            path => File.Exists(path) || Directory.Exists(path));
        ShowPropertiesFor(plan.Paths, plan.Missing);
    }

    /// <summary>対象が決まっている側（自前メニュー）からのプロパティ。</summary>
    private void ShowPropertiesFor(IReadOnlyList<string> paths, int missing)
    {
        if (paths.Count == 0)
        {
            _message = missing > 0 ? L.T("propertiesGone") : L.T("noTarget");
            UpdateLabels();
            return;
        }
        if (!ShellProperties.TryShow(Handle, paths, out var error))
            _message = string.IsNullOrEmpty(error)
                ? L.T("propertiesFailed")
                : L.F("propertiesFailedReason", error);
        else if (missing > 0)
            _message = L.F("propertiesSkipped", missing);
        else
            _message = "";
        UpdateLabels();
    }


    /// <summary>
    /// REMUJP自前の右クリックメニュー。Explorerのシェルメニューを
    /// 別プロセスに出させる方式（v0.1.33〜v0.1.58）は実機で失敗し
    /// 続けたため、Pyxisと同じく自前の項目だけを出す（v0.1.59、
    /// 2026-12-19本人の決定）。メニューはキーを知らない人への入口
    /// で、項目は全部、既存のキー操作と同じ処理へつなぐ。対象は、
    /// 押した行がマーク済みなら見えているマーク一式、マーク外なら
    /// その1つだけ（マークは消さない）。これは Selected() の
    /// 「マークがあればマーク全部」とは違うので、集合で動く操作は
    /// 対象を明示して渡す。親の行と空き場所は、今のフォルダへの
    /// 最小限の背景メニュー。プロパティだけは従来どおりWindows
    /// 標準の窓（ShellProperties）。
    ///
    /// 表示はジャンプ／ランチャーと同じ標準ポップアップ
    /// （MenuPicker.ShowNested）。項目の文言もメニューバーと同じ
    /// キー併記のものを使い、メニュー自体がキーの案内になる。
    /// </summary>
    private void ShowContextMenu(int pressed, Point point)
    {
        if (_contextMenuOpen || OperationBusy()) return;
        var cursor = ContextMenuRules.CursorFor(_display, pressed);
        if (cursor >= 0) SetCursor(cursor);
        var folder = _path;
        var plan = ContextMenuRules.Plan(_display, folder, pressed,
            path => File.Exists(path) || Directory.Exists(path));
        if (plan.Paths.Count == 0)
        {
            _message = L.T("contextMenuGone");
            UpdateLabels();
            Reload();
            return;
        }
        if (plan.Missing > 0)
        {
            _message = L.F("contextMenuSkipped", plan.Missing);
            UpdateLabels();
        }

        IReadOnlyList<FileEntry> targets = Array.Empty<FileEntry>();
        IReadOnlyList<OwnMenuAction> actions;
        if (plan.Kind == ContextMenuKind.Items)
        {
            var chosen = new HashSet<string>(plan.Paths, FilerCore.PathComparer);
            targets = _display.Items
                .Where(x => !x.IsParent && chosen.Contains(x.FullPath)).ToArray();
            actions = ContextMenuRules.ItemsMenu(
                ContextMenuRules.Describe(targets));
        }
        else
        {
            actions = ContextMenuRules.BackgroundMenu(ClipboardHasFiles());
        }
        if (actions.Count == 0) return;
        var defs = actions
            .Select(a => new MenuDef("", MenuLabel(a), a.ToString())).ToArray();

        _contextMenuOpen = true;
        MenuDef? picked;
        try
        {
            picked = MenuPicker.ShowNested(this, L.T("menuFile"), defs,
                PointToClient(point));
        }
        finally { _contextMenuOpen = false; }
        if (IsDisposed || picked is null) return;
        // メニューの間に別のフォルダへ移っていたら、そちらの表示を触らない。
        if (!FilerCore.PathComparer.Equals(folder, _path)) return;
        if (Enum.TryParse<OwnMenuAction>(picked.Value, out var action))
            RunMenuAction(action, plan, targets);
        try { _list.Focus(); } catch { }
    }

    /// <summary>項目の文言。メニューバーと同じキー併記の言葉を使う。</summary>
    private static string MenuLabel(OwnMenuAction action) => L.T(action switch
    {
        OwnMenuAction.Open => "menuOpen",
        OwnMenuAction.Edit => "menuEdit",
        OwnMenuAction.View => "menuViewFile",
        OwnMenuAction.Copy => "menuCopy",
        OwnMenuAction.Move => "menuMove",
        OwnMenuAction.CreateShortcut => "menuShortcut",
        OwnMenuAction.Pack => "menuPack",
        OwnMenuAction.Unpack => "menuUnpack",
        OwnMenuAction.CopyName => "menuCopyName",
        OwnMenuAction.CopyFullPath => "menuCopyPath",
        OwnMenuAction.Rename => "menuRename",
        OwnMenuAction.Delete => "menuDelete",
        OwnMenuAction.Properties => "menuProperties",
        OwnMenuAction.NewFolder => "menuNewFolder",
        OwnMenuAction.Paste => "menuPaste",
        _ => "menuFile",
    });

    /// <summary>
    /// 選ばれた項目を、同じキーの処理へそのままつなぐ。開く・編集・
    /// 閲覧・名前変更はカーソル（＝押した行）の1件、集合の操作は
    /// メニューで決めた対象一式が対象。
    /// </summary>
    private void RunMenuAction(OwnMenuAction action, ContextMenuPlan plan,
        IReadOnlyList<FileEntry> targets)
    {
        switch (action)
        {
            case OwnMenuAction.Open: OpenCurrent("Enter"); break;
            case OwnMenuAction.Edit: EditCurrent(); break;
            case OwnMenuAction.View: OpenCurrent("V"); break;
            case OwnMenuAction.Copy: CopyMoveItems(false, targets); break;
            case OwnMenuAction.Move: CopyMoveItems(true, targets); break;
            case OwnMenuAction.CreateShortcut: CreateShortcutsRun(targets); break;
            case OwnMenuAction.Pack: PackZipRun(targets); break;
            case OwnMenuAction.Unpack: UnpackZipRun(targets); break;
            case OwnMenuAction.CopyName: ClipboardSelectionText(targets, false); break;
            case OwnMenuAction.CopyFullPath: ClipboardSelectionText(targets, true); break;
            case OwnMenuAction.Rename: RenameCurrent(); break;
            case OwnMenuAction.Delete: DeleteItems(targets); break;
            case OwnMenuAction.NewFolder: NewFolder(); break;
            case OwnMenuAction.Paste: PasteFiles(); break;
            case OwnMenuAction.Properties:
                ShowPropertiesFor(plan.Paths, plan.Missing);
                break;
        }
    }

    /// <summary>背景メニューの貼り付けを出すかどうか。読めなければ出さない。</summary>
    private static bool ClipboardHasFiles()
    {
        try { return Clipboard.ContainsFileDropList(); }
        catch { return false; }
    }

    private async void ChangeTimestamp()
    {
        if (OperationBusy()) return;
        var items = Selected();
        if (items.Count == 0)
        {
            _message = L.T("noTarget");
            UpdateLabels();
            return;
        }
        if (TimestampPrompt.Show(this, items) is not { } value) return;
        var verb = L.T("changeTimestamp");
        var result = await RunOperation(verb, (p, t) =>
            FileTimestamp.Change(items, value, p, t));
        if (result is null || IsDisposed) return;
        // 読み直してもRebuildがパスでカーソルを追い、残っているマークを保つ。
        ShowResult(result, result.Summary(verb));
    }

    private void ClipboardSelectionText(bool fullPath) =>
        ClipboardSelectionText(Selected(), fullPath);

    private void ClipboardSelectionText(IReadOnlyList<FileEntry> items, bool fullPath)
    {
        if (items.Count == 0)
        {
            _message = L.T("noTarget");
            UpdateLabels();
            return;
        }
        var content = SelectionText.ForItems(items, fullPath);
        bool success;
        try
        {
            Clipboard.SetText(content);
            success = true;
            _message = L.F(fullPath ? "clipboardPaths" : "clipboardNames",
                items.Count);
        }
        catch (Exception ex)
        {
            success = false;
            _message = L.F("clipboardFailed", FilerCore.ShortError(ex));
        }
        UpdateLabels();
        // 下の行だけでは切れて、されたのか分からない。結果は窓で出す。
        ClipboardNotice.Show(this, success, _message, content);
    }

    private void ClipboardFiles(bool cut)
    {
        var items = Selected();
        if (items.Count == 0) return;
        Safe(() =>
        {
            var list = new StringCollection();
            list.AddRange(items.Select(x => x.FullPath).ToArray());
            var data = new DataObject();
            data.SetFileDropList(list);
            // Explorer互換: 2=切り取り, 5=コピー
            data.SetData("Preferred DropEffect",
                new MemoryStream(BitConverter.GetBytes(cut ? 2 : 5)));
            Clipboard.SetDataObject(data, true);
            _message = L.F("clipboardCount", L.T(cut ? "cut" : "copy"), items.Count);
            UpdateLabels();
        });
    }

    private async void PasteFiles()
    {
        if (OperationBusy()) return;
        StringCollection? files = null;
        var move = false;
        try
        {
            if (!Clipboard.ContainsFileDropList()) return;
            files = Clipboard.GetFileDropList();
            if (Clipboard.GetData("Preferred DropEffect") is MemoryStream ms)
                move = BitConverter.ToInt32(ms.ToArray(), 0) == 2;
        }
        catch { return; }
        if (files is null || files.Count == 0) return;

        var items = files.Cast<string>()
            .Select(FilerCore.TryReadEntry).Where(x => x is not null)
            .Cast<FileEntry>().ToArray();
        var dest = _path;
        // 貼り付けもC／Mと同じ安全な経路（途中物、照合、同名は上書き確認）。
        var result = await RunOperation(L.T("paste"),
            (p, t) => FileTransfer.CopyOrMove(items, dest, move, p, t,
                confirmConflict: ConfirmConflict),
            progressVerb: L.T(move ? "move" : "copy"));
        if (result is null || IsDisposed) return;
        ShowResult(result, result.Summary(L.T("paste")));
    }

    private (string[] Paths, string Destination, DropAction Action)? DropPlan(
        DragEventArgs e)
    {
        if (_operation is not null || e.Data is null ||
            !e.Data.GetDataPresent(DataFormats.FileDrop) ||
            e.Data.GetData(DataFormats.FileDrop) is not string[] { Length: > 0 } paths)
            return null;
        var item = _list.ItemAt(_list.PointToClient(new Point(e.X, e.Y)));
        var destination = DragDropRules.Destination(_path, item);
        var action = DragDropRules.Action(paths, destination, e.KeyState,
            (int)e.AllowedEffect);
        return action == DropAction.None ? null : (paths, destination, action);
    }

    private void ListDragOver(object? sender, DragEventArgs e)
    {
        e.Effect = DropPlan(e)?.Action switch
        {
            DropAction.Copy => DragDropEffects.Copy,
            DropAction.Move => DragDropEffects.Move,
            _ => DragDropEffects.None,
        };
    }

    private void ListDragDrop(object? sender, DragEventArgs e)
    {
        if (DropPlan(e) is not { } plan)
        {
            e.Effect = DragDropEffects.None;
            return;
        }
        e.Effect = plan.Action == DropAction.Move
            ? DragDropEffects.Move : DragDropEffects.Copy;
        // ドラッグのモーダル処理を終わらせてから、通常の安全な操作へ回す。
        try { BeginInvoke(() => DropFiles(plan.Paths, plan.Destination, plan.Action)); }
        catch { }
    }

    // シェル方式のドロップ受信 (DragAcceptFiles + WM_DROPFILES)。
    // 一覧への OLE ドロップだけでは WS_EX_ACCEPTFILES が付かず、この窓が
    // ドロップオープン (Pyxis式。WS_EX_ACCEPTFILES を見て窓を列挙する) の
    // 一覧に出ない。シェル方式を併用してこの窓自身も一覧に出るようにし、
    // 届いたものは OLE ドロップと同じ判定 (落とし先・コピー／移動) を
    // 通して DropFiles へ回す。修飾キーは WM_DROPFILES に含まれないので、
    // 届いた時点のキー状態で代用する。
    [DllImport("shell32.dll")]
    private static extern void DragAcceptFiles(IntPtr hwnd, bool accept);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint DragQueryFile(IntPtr hDrop, uint index, StringBuilder? name, uint size);
    [DllImport("shell32.dll")]
    private static extern void DragFinish(IntPtr hDrop);
    [DllImport("shell32.dll")]
    private static extern bool DragQueryPoint(IntPtr hDrop, out Point point);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        try { DragAcceptFiles(Handle, true); } catch { }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0233) ShellDropFiles(m.WParam); // WM_DROPFILES
        base.WndProc(ref m);
    }

    private void ShellDropFiles(IntPtr hDrop)
    {
        string[] paths;
        var client = Point.Empty;
        bool hasPoint;
        try
        {
            var list = new List<string>();
            uint count = DragQueryFile(hDrop, 0xFFFFFFFF, null, 0);
            for (uint i = 0; i < count; i++)
            {
                uint len = DragQueryFile(hDrop, i, null, 0);
                if (len == 0) continue;
                var sb = new StringBuilder((int)len + 1);
                if (DragQueryFile(hDrop, i, sb, (uint)sb.Capacity) > 0)
                    list.Add(sb.ToString());
            }
            paths = list.ToArray();
            hasPoint = DragQueryPoint(hDrop, out client);
        }
        catch { return; }
        finally { try { DragFinish(hDrop); } catch { } }
        if (paths.Length == 0 || _operation is not null) return;
        var item = hasPoint
            ? _list.ItemAt(_list.PointToClient(PointToScreen(client)))
            : null;
        var destination = DragDropRules.Destination(_path, item);
        int keyState = (ModifierKeys & Keys.Shift) != 0 ? 4 : 0;
        if ((ModifierKeys & Keys.Control) != 0) keyState |= 8;
        var action = DragDropRules.Action(paths, destination, keyState,
            (int)(DragDropEffects.Copy | DragDropEffects.Move));
        if (action == DropAction.None) return;
        try { BeginInvoke(() => DropFiles(paths, destination, action)); }
        catch { }
    }

    private async void DropFiles(string[] paths, string destination, DropAction action)
    {
        var move = action == DropAction.Move;
        var verb = L.T(move ? "move" : "copy");
        try
        {
            if (OperationBusy()) return;
            var (items, missing) = await Task.Run(() => DragDropRules.ReadExisting(paths));
            if (IsDisposed) return;
            if (items.Count == 0)
            {
                _notice.Show(L.F("notPerformed", verb, L.T("errorFileMissing")));
                UpdateLabels();
                return;
            }
            // ドロップ専用の近道は作らない。C／Mと同じ途中物・照合・
            // フォルダ統合確認・同名確認・進捗・操作ゲートを通す。
            var result = await RunOperation(verb,
                (p, t) => FileTransfer.CopyOrMove(items, destination, move, p, t,
                    merge: FolderMerge.Confirm, confirmMerge: ConfirmMerge,
                    confirmConflict: ConfirmConflict),
                progressVerb: verb);
            if (result is null || IsDisposed) return;
            if (missing.Count > 0)
                result = result with
                {
                    Problems = result.Problems.Concat(missing.Select(x =>
                        L.F("itemProblem", x, L.T("errorFileMissing")))).ToArray(),
                };
            ShowResult(result, result.Summary(verb, destination));
        }
        catch (Exception ex)
        {
            if (IsDisposed) return;
            _notice.Show(L.F("notPerformed", verb, FilerCore.ShortError(ex)));
            UpdateLabels();
        }
    }

    private void ShowKeys() => KeyListDialog.Show(this);

    // ---------- キー ----------

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        try
        {
            if (HandleKey(keyData)) return true;
        }
        catch (Exception ex)
        {
            _message = FilerCore.ShortError(ex);
            UpdateLabels();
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
            return;
        }
    }

    private bool HandleKey(Keys keyData)
    {
        var key = keyData & Keys.KeyCode;
        var ctrl = (keyData & Keys.Control) != 0;
        var shift = (keyData & Keys.Shift) != 0;
        var alt = (keyData & Keys.Alt) != 0;

        // 操作中のEscは、絞り込み解除より中止が先。元は消えず、途中物は片付く。
        if (_operation is not null && key == Keys.Escape && !ctrl && !alt)
        {
            _operation.Cancel();
            _progressWindow?.SetCancelling();
            _searchProgressWindow?.SetCancelling();
            _operationText = L.F("operationCancelling", _operationVerb);
            UpdateLabels();
            return true;
        }

        // F1はヘルプメニューと同じキー一覧。検索中・操作中と
        // 修飾付きは奪わない。
        if (KeyListRules.IsKey(key == Keys.F1, ctrl, shift, alt,
                _searchMode, _operation is not null))
        {
            ShowKeys();
            return true;
        }

        if (_searchMode)
        {
            switch (key)
            {
                case Keys.Escape: ExitSearch(); return true;
                case Keys.Enter: ExitSearch(); return true;
                case Keys.Tab: IncrementalNext(); return true;
                case Keys.Back: IncrementalBack(); return true;
                // Zero実機で確認した挙動: カーソル移動のキーでは
                // 検索モードを抜けてから、その移動をする。
                // モードは続かず、起点も持ち越さない。
                case Keys.Up: ExitSearch(); MoveCursor(-1); return true;
                case Keys.Down: ExitSearch(); MoveCursor(1); return true;
                case Keys.Left: ExitSearch(); MoveCursorPage(-_list.ColumnStep); return true;
                case Keys.Right: ExitSearch(); MoveCursorPage(_list.ColumnStep); return true;
                case Keys.PageUp: ExitSearch(); MoveCursorPage(-_list.PageSize); return true;
                case Keys.PageDown: ExitSearch(); MoveCursorPage(_list.PageSize); return true;
                default: return false; // 文字は OnKeyPress へ（IMEも通す）
            }
        }

        // メニューキーと Shift+F10 は、カーソル行の自前メニュー。
        // サーチ中は上で返してあるので、ここへは来ない。
        // F10はシステムキーで、環境によっては ProcessCmdKey に届かない
        // ことがある。その受け口は FileListControl の WM_CONTEXTMENU
        // （キー由来）側にもあり、二重に開かないよう表示側で弾く。
        if (ContextMenuRules.IsKey(key == Keys.Apps, key == Keys.F10,
                ctrl, shift, alt, _searchMode))
        {
            ShowContextMenu(_display.Cursor, _list.CursorScreenPoint());
            return true;
        }

        if (alt)
        {
            // Alt+Enterだけがプロパティ。既存のAlt+←→／Homeとは
            // 重ならず、Ctrl／Shift付きは奪わない。サーチ中は上で
            // Enterを確定として返してあるので、ここへは来ない。
            if (FilePropertiesRules.IsKey(alt, ctrl, shift,
                    key == Keys.Enter, _searchMode))
            { ShowProperties(); return true; }
            if (key == Keys.Left) { GoBack(); return true; }
            if (key == Keys.Right) { GoForward(); return true; }
            if (key == Keys.Home) { GoRoot(); return true; } // 記号キーの国差によらないルート
            return false;
        }

        // 番号ジャンプ
        if (key is >= Keys.D1 and <= Keys.D9 && (ctrl || shift))
        {
            var n = key - Keys.D0;
            if (ctrl) { _numbered[n] = _path; _message = L.F("numberRemembered", n); UpdateLabels(); }
            else if (_numbered.TryGetValue(n, out var target)) Navigate(target);
            return true;
        }

        // 修飾キーなしの数字はドライブ移動（3=C、4=D）。テンキーも
        // 既存の割り当てと重ならないので同じにする。番号ジャンプは
        // 上で先に処理済みで、インクリメンタルサーチ中はもっと上で
        // 文字として返してある。文字入力ダイアログは別の窓なので、
        // そちらの数字がここへ来ることもない。0には対応を置かない。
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
                case Keys.A: SetMarks(FilerCore.ToggleVisibleMarks(_display, false, reverse: true)); return true;
                case Keys.V: if (_display.Current is { } i && !i.IsDirectory) ViewFile(i); return true;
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
                case Keys.A: SetMarks(FilerCore.ToggleVisibleMarks(_display, false)); return true;
                case Keys.B: ClipboardSelectionText(fullPath: true); return true;
                case Keys.T: ChangeTimestamp(); return true;
                case Keys.C: ClipboardFiles(cut: false); return true;
                case Keys.X: ClipboardFiles(cut: true); return true;
                case Keys.V: PasteFiles(); return true;
                case Keys.E: NewFile(); return true;
                case Keys.H:
                    RecordFolder(_path);
                    _message = L.T("historyAdded");
                    UpdateLabels();
                    return true;
                case Keys.K: WildMark(); return true;
                case Keys.L: InputPath(); return true; // ネットワークもUNCを直接書く
                case Keys.R: Reload(); return true;
                case Keys.W: NewWindow(); return true;
                case Keys.P: PackZip(); return true;
                case Keys.U: UnpackZip(); return true;
                default: return false;
            }
        }

        switch (key)
        {
            case Keys.Up: MoveCursor(-1); return true;
            case Keys.Down: MoveCursor(1); return true;
            case Keys.Left: MoveCursorPage(-_list.ColumnStep); return true; // 1列分
            case Keys.Right: MoveCursorPage(_list.ColumnStep); return true;
            case Keys.PageUp: MoveCursorPage(-_list.PageSize); return true;
            case Keys.PageDown: MoveCursorPage(_list.PageSize); return true;
            case Keys.Home:
                SetMarks(FilerCore.ToggleVisibleMarks(_display, true, reverse: shift));
                return true;
            case Keys.Space: ToggleMark(); return true;
            case Keys.Enter: OpenCurrent(shift ? "ShiftEnter" : "Enter"); return true;
            case Keys.Back: GoParent(); return true;
            case Keys.OemBackslash:
            case Keys.OemPipe: GoRoot(); return true;
            case Keys.Escape: ClearFilter(); return true;
            case Keys.Tab: SwitchWindow(shift ? -1 : 1); return true;
            case Keys.F2: SwitchWindow(shift ? -1 : 1); return true;
            case Keys.F3: ListWindows(); return true;
            case Keys.F5: SetSort(SortKind.Name); return true;
            case Keys.F6: SetSort(SortKind.Date); return true;
            case Keys.F7: SetSort(SortKind.Size); return true;
            case Keys.F8: ToggleHidden(); return true;
        }

        if (key is < Keys.A or > Keys.Z) return false;

        if (shift)
        {
            switch (key)
            {
                case Keys.J: JumpHistory(); return true;
                case Keys.C: CopyMove(false); return true;
                case Keys.M: CopyMove(true); return true;
                case Keys.B: ClipboardSelectionText(fullPath: true); return true;
                default: return true; // 未割り当てのShift+文字で余計なことをしない
            }
        }

        switch (key)
        {
            case Keys.A: ShowAttributes(); break;
            case Keys.B: ClipboardSelectionText(fullPath: false); break;
            case Keys.C: CopyMove(false); break;
            case Keys.D: DeleteSelected(); break;
            case Keys.E: EditCurrent(); break;
            case Keys.F: InputSearch(); break;
            case Keys.G: CreateShortcuts(); break;
            case Keys.H: InputPath(); break;
            case Keys.I: StartSearch(); break;
            case Keys.J: Jump(); break;
            case Keys.K: NewFolder(); break;
            case Keys.L: ChooseDrive(); break;
            case Keys.M: CopyMove(true); break;
            case Keys.N: RenameCurrent(); break;
            case Keys.O: DropOpen(); break;
            case Keys.P: PackZip(); break;
            case Keys.U: UnpackZip(); break;
            case Keys.Q: Close(); break;
            case Keys.R: RunWithWindows(); break;
            case Keys.S: ChooseSort(); break;
            case Keys.V: OpenCurrent("V"); break;
            case Keys.W: ToggleNameOnly(); break;
            case Keys.X: RunCommand(); break;
            case Keys.Y: InputWildcard(); break;
            case Keys.Z: Launch(); break;
            default: break; // T は既定表でも空き
        }
        return true;
    }
}
