namespace REMUJP;

/// <summary>
/// コピー・移動・削除の進捗窓。本人が選んだPyxis式で、ファイル数、今の元と先、
/// ファイル単体・全体・ディスク使用率の3本のバー、処理情報を出す。
/// 転送は画面の外で動き、ここは最新値だけを100msごとに描くので、
/// 速いドライブでも画面更新でコピーを引っ張らない。400msで終わる
/// 短い操作では窓自体を出さない。確認窓が出る時だけ先に出し、
/// 確認窓がこの窓の前に来るようにする。
///
/// 削除（deletion: true）は行き先もバイト量も無いので、先と
/// ディスクの行は出さず、項目数と、今消している項目、終わった
/// 項目の割合のバー、処理情報だけの同じ形の窓にする。下の行だけ
/// では大きなフォルダを消している間「今削除してます」が一目で
/// 分からなかった（2026-12-22本人の頼み）。
/// </summary>
internal sealed class OperationProgressWindow : Form
{
    private readonly Form _owner;
    private readonly string _verb;
    private readonly Action _cancel;
    private readonly bool _deletion;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 100 };
    private readonly long _started = Environment.TickCount64;
    private readonly Label _count = new();
    private readonly Label _source = new();
    private readonly Label _destination = new();
    private readonly Label _fileText = new();
    private readonly Label _overallText = new();
    private readonly Label _diskText = new();
    private readonly Label _status = new();
    private readonly ProgressStrip _fileBar = new();
    private readonly ProgressStrip _overallBar = new();
    private readonly ProgressStrip _diskBar = new();
    private readonly Button _stop = new();
    private OperationProgress? _latest;
    private OperationProgress? _shown;
    private bool _finished;
    private bool _cancelling;

    public OperationProgressWindow(Form owner, string verb, Action cancel,
        bool deletion = false)
    {
        _owner = owner;
        _verb = verb;
        _cancel = cancel;
        _deletion = deletion;
        Text = L.F("progressTitle", verb);
        Theme.ApplyIcon(this);
        BackColor = Theme.Back;
        ForeColor = Theme.Fore;
        Font = Theme.Mono(11f);
        Width = L.CurrentCode == "ja" ? 980 : 1180;
        // 高さはレイアウト構築後に ClientSize で決める（下記）。
        Theme.ApplyLanguage(this);
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        KeyPreview = true;
        ImeMode = ImeMode.Disable;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        // 固定大きさの窓なので、場所だけ前回を覚える。
        WindowMemory.Attach(this, "window-progress.txt", rememberSize: false);

        Label Caption(string text, bool gray = false) => new()
        {
            Text = text, Dock = DockStyle.Fill,
            ForeColor = gray ? Theme.Gray : Theme.Fore,
            Font = Theme.Mono(11f), Padding = new Padding(12, 7, 12, 0),
            AutoEllipsis = true,
        };
        void Style(Label label, bool yellow = false)
        {
            label.Dock = DockStyle.Fill;
            label.ForeColor = yellow ? Theme.Exec : Theme.Fore;
            label.Font = Theme.Mono(11f);
            label.Padding = new Padding(12, 5, 12, 0);
            label.AutoEllipsis = true;
        }
        _source.RightToLeft = RightToLeft.No; // パスは左から右
        _destination.RightToLeft = RightToLeft.No;
        Style(_count, yellow: true); Style(_source); Style(_destination);
        Style(_fileText); Style(_overallText); Style(_diskText); Style(_status);
        _count.Text = _deletion ? L.F("itemCount", 0, 0) : L.T("fileCountUnknown");
        _status.Text = L.T("processing");

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, BackColor = Theme.Back,
            Margin = new Padding(0), Padding = new Padding(8),
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        void Row(Control control, int height)
        {
            layout.RowCount++;
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            layout.Controls.Add(control, 0, layout.RowCount - 1);
        }
        Row(_count, 30);
        Row(Caption(L.F("progressSource", _verb), gray: true), 24);
        Row(_source, 28);
        if (!_deletion)
        {
            Row(Caption(L.F("progressDestination", _verb), gray: true), 24);
            Row(_destination, 28);
            Row(Caption(L.T("fileProgress")), 26); Row(_fileBar, 24); Row(_fileText, 28);
        }
        Row(Caption(L.T("overallProgress")), 26); Row(_overallBar, 24); Row(_overallText, 28);
        if (!_deletion)
        {
            Row(Caption(L.T("diskUsage")), 26); Row(_diskBar, 24); Row(_diskText, 28);
        }
        var info = new GroupBox
        {
            Text = L.T("processingInfo"), Dock = DockStyle.Fill, ForeColor = Theme.Fore,
            BackColor = Theme.Back, Font = Theme.Mono(11f), Margin = new Padding(8, 4, 8, 4),
        };
        info.Controls.Add(_status);
        Row(info, 62);
        _stop.Text = L.T("stop");
        _stop.Width = Theme.ButtonWidth(_stop.Text, 170); _stop.Height = 40; _stop.TabStop = false;
        _stop.BackColor = Theme.BarBack; _stop.ForeColor = Theme.Fore;
        _stop.FlatStyle = FlatStyle.Flat; _stop.Font = Theme.Mono(11f);
        _stop.ImeMode = ImeMode.Disable; _stop.Margin = new Padding(12, 6, 0, 6);
        _stop.Click += (_, _) => RequestCancel();
        var bottom = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, BackColor = Theme.Back,
            Margin = new Padding(0), Padding = new Padding(0),
        };
        bottom.Controls.Add(_stop);
        bottom.Controls.Add(new Label
        {
            // 削除には「元は消えず」が当てはまらないので、短い方の文を使う。
            Text = L.T(_deletion ? "searchStopHint" : "progressStopHint"),
            AutoSize = true, ForeColor = Theme.Gray, Font = Theme.Mono(11f),
            Margin = new Padding(16, 17, 0, 6),
        });
        Row(bottom, 56);
        Controls.Add(layout);
        // 高さは行の高さの合計＋レイアウトの上下余白からクライアント領域で
        // 確保する。外形の Height で決めると、タイトルバーと枠の分だけ
        // 中身が詰まって最下行（中止ボタン）が切れて見えた（実機報告）。
        var clientHeight = layout.Padding.Vertical;
        foreach (RowStyle style in layout.RowStyles)
            clientHeight += (int)style.Height;
        ClientSize = new Size(ClientSize.Width, clientHeight);

        KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Escape) return;
            e.Handled = e.SuppressKeyPress = true;
            RequestCancel();
        };
        FormClosing += (_, e) =>
        {
            if (_finished) return;
            e.Cancel = true; // ×も中止。片付けが終わるまで窓は残す
            RequestCancel();
        };
        _timer.Tick += (_, _) =>
        {
            if (_finished) return;
            if (!Visible && Environment.TickCount64 - _started >= 400) ShowNow();
            if (Visible) ApplyLatest();
        };
        _timer.Start();
    }

    public void Update(OperationProgress progress)
    {
        lock (this) _latest = progress; // 転送側は置くだけ。描画を待たない
    }

    public void ShowNow()
    {
        if (_finished || IsDisposed) return;
        try
        {
            if (!Visible) Show(_owner);
            ApplyLatest(force: true);
        }
        catch { }
    }

    public void SetCancelling()
    {
        _cancelling = true;
        _status.Text = L.T("cancelling");
        _stop.Enabled = false;
    }

    public void Finish()
    {
        _finished = true;
        _timer.Stop();
        try { Close(); } catch { }
        Dispose();
    }

    private void RequestCancel()
    {
        if (_cancelling) return;
        SetCancelling();
        _cancel();
    }

    private void ApplyLatest(bool force = false)
    {
        OperationProgress? p;
        lock (this) p = _latest;
        if (p is null || (!force && ReferenceEquals(p, _shown))) return;
        _shown = p;
        if (_deletion) { ApplyDelete(p); return; }
        _count.Text = p.FilesTotal > 0
            ? L.F("fileCount", Math.Max(p.FileIndex, p.FilesDone), p.FilesTotal)
            : L.F("fileCount", 0, 0);
        _source.Text = ProgressMath.ShortenPath(p.SourcePath, 88);
        _destination.Text = ProgressMath.ShortenPath(p.DestinationPath, 88);
        var filePercent = p.Scanning ? 0 :
            ProgressMath.Percent(p.CurrentBytesDone, p.CurrentBytesTotal);
        var overallPercent = p.Scanning ? 0 :
            ProgressMath.Percent(p.BytesDone, p.BytesTotal);
        _fileBar.Percent = filePercent;
        _overallBar.Percent = overallPercent;
        _fileText.Text =
            $"{ProgressMath.Kilobytes(p.CurrentBytesDone)} / " +
            $"{ProgressMath.Kilobytes(p.CurrentBytesTotal)}　{filePercent} %";
        _overallText.Text =
            $"{ProgressMath.Kilobytes(p.BytesDone)} / " +
            $"{ProgressMath.Kilobytes(p.BytesTotal)}　{overallPercent} %";
        if (p.DiskUsed is { } used && p.DiskTotal is { } total && total > 0)
        {
            _diskBar.Percent = ProgressMath.Percent(used, total);
            _diskText.Text =
                $"{ProgressMath.Kilobytes(used)} / {ProgressMath.Kilobytes(total)}";
        }
        else
        {
            _diskBar.Percent = 0;
            _diskText.Text = "—"; // UNC等で取れなくても操作はそのまま
        }
        _status.Text = _cancelling ? L.T("cancelling")
            : p.Status.Length > 0 ? p.Status : L.T("processing");
    }

    /// <summary>
    /// 削除の表示。項目数、今消している項目の場所、終わった項目の
    /// 割合。完全削除でフォルダの中を消している間は、その中で
    /// 消えたファイル数も一緒に出して、進んでいることを見せる。
    /// </summary>
    private void ApplyDelete(OperationProgress p)
    {
        _count.Text = p.ItemCount > 0
            ? L.F("itemCount", Math.Clamp(p.ItemIndex, 0, p.ItemCount), p.ItemCount)
            : L.F("itemCount", 0, 0);
        _source.Text = ProgressMath.ShortenPath(p.SourcePath ?? p.ItemName, 88);
        var percent = ProgressMath.DeletePercent(p.ItemIndex, p.ItemCount);
        _overallBar.Percent = percent;
        _overallText.Text = p.FilesDone > 0
            ? $"{L.F("progressFilesOnly", p.FilesDone)}　{percent} %"
            : $"{percent} %";
        _status.Text = _cancelling ? L.T("cancelling")
            : p.Status.Length > 0 ? p.Status : L.T("processing");
    }

    private sealed class ProgressStrip : Control
    {
        private int _percent;
        public ProgressStrip()
        {
            Dock = DockStyle.Fill;
            Margin = new Padding(12, 2, 12, 2);
            BackColor = Theme.Back;
            DoubleBuffered = true;
        }
        public int Percent
        {
            get => _percent;
            set
            {
                value = Math.Clamp(value, 0, 100);
                if (_percent == value) return;
                _percent = value;
                Invalidate();
            }
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var r = ClientRectangle;
            r.Width = Math.Max(0, r.Width - 1);
            r.Height = Math.Max(0, r.Height - 1);
            e.Graphics.FillRectangle(Brushes.Black, r);
            var fill = (int)((long)Math.Max(0, r.Width - 1) * _percent / 100);
            if (fill > 0)
                e.Graphics.FillRectangle(Brushes.DarkCyan, 1, 1, fill, Math.Max(0, r.Height - 1));
            e.Graphics.DrawRectangle(Pens.Gray, r);
        }
    }
}

/// <summary>
/// F検索の進捗ダイアログ。Pyxisの「検索中 : N Dirs / Files」の流儀で、
/// 今たどっているフォルダと、たどったフォルダ数・見つかった件数を
/// 小さな窓で出す（v0.1.51までは本体の下の行だけだったので、何が
/// 起きているか分かりにくかった）。走査は画面の外で動き、ここは
/// 最新値だけを100msごとに描く。コピーの進捗窓と同じく、400msで
/// 終わる短い検索では窓自体を出さない。Escとボタンで中止できる。
/// </summary>
internal sealed class SearchProgressWindow : Form
{
    private readonly Form _owner;
    private readonly Action _cancel;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 100 };
    private readonly long _started = Environment.TickCount64;
    private readonly Label _counts = new();
    private readonly Label _current = new();
    private readonly Button _stop = new();
    private FilerCore.SearchProgress? _latest;
    private FilerCore.SearchProgress? _shown;
    private bool _finished;
    private bool _cancelling;

    public SearchProgressWindow(Form owner, Action cancel)
    {
        _owner = owner;
        _cancel = cancel;
        Text = L.F("progressTitle", L.T("search"));
        Theme.ApplyIcon(this);
        BackColor = Theme.Back;
        ForeColor = Theme.Fore;
        Font = Theme.Mono(11f);
        Width = 760;
        Height = 210;
        Theme.ApplyLanguage(this);
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        KeyPreview = true;
        ImeMode = ImeMode.Disable;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        // 実機 v0.1.53: 毎回画面の左端に出て、動かしても覚えなかった。
        // 固定大きさの窓なので、場所だけ前回を覚える。
        WindowMemory.Attach(this, "window-search-progress.txt",
            rememberSize: false);

        _counts.Dock = DockStyle.Fill;
        _counts.ForeColor = Theme.Exec;
        _counts.Font = Theme.Mono(11f);
        _counts.Padding = new Padding(12, 7, 12, 0);
        _counts.AutoEllipsis = true;
        _counts.Text = L.F("searchProgress", 0, 0);
        _current.Dock = DockStyle.Fill;
        _current.ForeColor = Theme.Fore;
        _current.Font = Theme.Mono(11f);
        _current.Padding = new Padding(12, 5, 12, 0);
        _current.AutoEllipsis = true;
        _current.RightToLeft = RightToLeft.No; // パスは左から右

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, BackColor = Theme.Back,
            Margin = new Padding(0), Padding = new Padding(8),
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        void Row(Control control, int height)
        {
            layout.RowCount++;
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            layout.Controls.Add(control, 0, layout.RowCount - 1);
        }
        Row(_counts, 30);
        Row(_current, 30);
        _stop.Text = L.T("stop");
        _stop.Width = Theme.ButtonWidth(_stop.Text, 170); _stop.Height = 40; _stop.TabStop = false;
        _stop.BackColor = Theme.BarBack; _stop.ForeColor = Theme.Fore;
        _stop.FlatStyle = FlatStyle.Flat; _stop.Font = Theme.Mono(11f);
        _stop.ImeMode = ImeMode.Disable; _stop.Margin = new Padding(12, 6, 0, 6);
        _stop.Click += (_, _) => RequestCancel();
        var bottom = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, BackColor = Theme.Back,
            Margin = new Padding(0), Padding = new Padding(0),
        };
        bottom.Controls.Add(_stop);
        bottom.Controls.Add(new Label
        {
            Text = L.T("searchStopHint"),
            AutoSize = true, ForeColor = Theme.Gray, Font = Theme.Mono(11f),
            Margin = new Padding(16, 17, 0, 6),
        });
        Row(bottom, 56);
        Controls.Add(layout);

        KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Escape) return;
            e.Handled = e.SuppressKeyPress = true;
            RequestCancel();
        };
        FormClosing += (_, e) =>
        {
            if (_finished) return;
            e.Cancel = true; // ×も中止。片付けが終わるまで窓は残す
            RequestCancel();
        };
        _timer.Tick += (_, _) =>
        {
            if (_finished) return;
            if (!Visible && Environment.TickCount64 - _started >= 400) ShowNow();
            if (Visible) ApplyLatest();
        };
        _timer.Start();
    }

    public void Update(FilerCore.SearchProgress progress)
    {
        lock (this) _latest = progress; // 走査側は置くだけ。描画を待たない
    }

    public void ShowNow()
    {
        if (_finished || IsDisposed) return;
        try
        {
            if (!Visible) Show(_owner);
            ApplyLatest(force: true);
        }
        catch { }
    }

    public void SetCancelling()
    {
        _cancelling = true;
        _counts.Text = L.T("cancelling");
        _stop.Enabled = false;
    }

    public void Finish()
    {
        _finished = true;
        _timer.Stop();
        try { Close(); } catch { }
        Dispose();
    }

    private void RequestCancel()
    {
        if (_cancelling) return;
        SetCancelling();
        _cancel();
    }

    private void ApplyLatest(bool force = false)
    {
        FilerCore.SearchProgress? p;
        lock (this) p = _latest;
        if (p is null || (!force && ReferenceEquals(p, _shown))) return;
        _shown = p;
        if (!_cancelling)
            _counts.Text = L.F("searchProgress", p.Found, p.Directories);
        _current.Text = ProgressMath.ShortenPath(p.CurrentDirectory, 88);
    }
}
