using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

// REMUJP_CUT: 再生して今の位置の数字を見て、残す区間を数字で指定して、
// 境界だけ作り直して速く1本出す。それだけ。
// 再生は同梱ffmpegの絵と音をこの窓の中で出す(Player.cs)。窓は消えない。
// ffplayは別窓が消えて出るのと、シークがキーフレームへ戻るので使わない。

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        // --language=de / --language de、環境変数の順で明示指定。
        // 無ければWindowsの表示言語、対応がなければ英語(ファイラーと同じ)。
        string? requested = null;
        var rest = new List<string>();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i].StartsWith("--language=", StringComparison.OrdinalIgnoreCase))
                requested = args[i]["--language=".Length..];
            else if (string.Equals(args[i], "--language", StringComparison.OrdinalIgnoreCase) &&
                     i + 1 < args.Length)
                requested = args[++i];
            else rest.Add(args[i]);
        }
        requested ??= Environment.GetEnvironmentVariable("REMUJP_CUT_LANGUAGE");
        L.Initialize(requested, CultureInfo.CurrentUICulture.Name);
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm(rest.ToArray()));
    }
}

class MainForm : Form
{
    readonly Label fileLabel, posLabel, timeLabel;
    readonly SeekBar bar;
    readonly VideoView view;
    readonly Player player;
    readonly TextBox gotoBox, startBox, endBox, log, targetBox;
    readonly ListBox list;
    readonly CheckBox volume;
    readonly RadioButton modeLevel, modeMastering;
    readonly CheckBox balanceCheck;
    readonly Label noteLabel, creditLabel;
    readonly Button playBtn;
    readonly ProgressBar prog;
    readonly Panel banner;
    readonly Label bannerTitle, bannerDetail;
    readonly System.Windows.Forms.Timer timer = new() { Interval = 16 };
    // マスタリングは長くかかるので、処理中バナーに経過時間を出し続ける
    // (進捗率ではなく「止まっていない」ことが分かるための表示)
    readonly System.Windows.Forms.Timer aliveTimer = new() { Interval = 500 };
    readonly Stopwatch aliveWatch = new();
    readonly Dictionary<Control, Rectangle> baseRect = new();
    readonly System.Windows.Forms.Timer resizeSettle = new() { Interval = 350 };

    Tools? tools;
    string? src;
    Info? info;
    double pos;                                   // 表示の数字(秒)。0=最初のフレーム
    readonly List<(double a, double b)> spans = new();
    bool busy, scrubWasPlaying;

    readonly Queue<(double a, double b)> queue = new();
    bool playing => player.Playing;

    static Button Btn(string t, int x, int y, int w = 110) => new()
    {
        Text = t, Location = new Point(x, y), Size = new Size(w, 34),
        BackColor = Color.FromArgb(32, 32, 32), ForeColor = Color.White, FlatStyle = FlatStyle.Flat,
    };
    static TextBox Box(int x, int y, int w = 150) => new()
    {
        Location = new Point(x, y), Size = new Size(w, 34),
        BackColor = Color.FromArgb(20, 20, 20), ForeColor = Color.White,
        BorderStyle = BorderStyle.FixedSingle, Font = new Font("Consolas", 14f),
        TextAlign = HorizontalAlignment.Center,
    };
    static Label Lab(string t, int x, int y, int w = 90) => new()
    { Text = t, Location = new Point(x, y + 5), Size = new Size(w, 26), ForeColor = Color.White };

    public MainForm(string[] args)
    {
        Text = "REMUJP_CUT";
        ClientSize = new Size(720, 1012);
        BackColor = Color.Black; ForeColor = Color.White;
        Font = new Font("Yu Gothic UI", 11f);
        AllowDrop = true;
        StartPosition = FormStartPosition.CenterScreen;

        fileLabel = new Label
        {
            Text = L.T("dropHint"),
            Location = new Point(16, 12), Size = new Size(540, 30), ForeColor = Color.Cyan,
            Font = new Font("Yu Gothic UI", 12f, FontStyle.Bold),
        };
        var pick = Btn(L.T("pickFile"), 580, 10, 140);
        view = new VideoView { Location = new Point(16, 46), Size = new Size(688, 360) };
        player = new Player(view, Say);
        player.Ended += () => { if (queue.Count > 0) Next(); else Show(player.To); };
        posLabel = new Label
        {
            Text = "1", Location = new Point(16, 408), Size = new Size(688, 58),
            Font = new Font("Consolas", 36f, FontStyle.Bold), ForeColor = Color.White,
            TextAlign = ContentAlignment.MiddleCenter,
        };
        timeLabel = new Label
        {
            Text = "", Location = new Point(16, 464), Size = new Size(688, 20),
            Font = new Font("Consolas", 13f), ForeColor = Color.Silver,
            TextAlign = ContentAlignment.MiddleCenter,
        };
        bar = new SeekBar { Location = new Point(16, 486), Size = new Size(688, 38) };
        playBtn = Btn(L.T("play"), 16, 530, 90);
        var b10 = Btn(L.T("secBack10"), 112, 530, 76); var b1 = Btn(L.T("secBack1"), 194, 530, 70);
        var f1 = Btn(L.T("secFwd1"), 270, 530, 70); var f10 = Btn(L.T("secFwd10"), 346, 530, 76);
        gotoBox = Box(436, 530, 150);
        var goBtn = Btn(L.T("goToNumber"), 592, 530, 112);

        startBox = Box(90, 580); endBox = Box(330, 580);
        var sBtn = Btn(L.T("setStart"), 90, 620, 150); var eBtn = Btn(L.T("setEnd"), 330, 620, 150);
        var addBtn = Btn(L.T("addSpan"), 500, 580, 150);
        var tryBtn = Btn(L.T("playSpan"), 500, 620, 150);

        list = new ListBox
        {
            Location = new Point(16, 670), Size = new Size(464, 112),
            BackColor = Color.Black, ForeColor = Color.White, Font = new Font("Consolas", 13f),
            BorderStyle = BorderStyle.FixedSingle,
        };
        var playSel = Btn(L.T("playSelected"), 500, 670, 180);
        var playAll = Btn(L.T("playAll"), 500, 710, 180);
        var delBtn = Btn(L.T("deleteSelected"), 500, 750, 180);
        volume = new CheckBox
        {
            Text = L.T("volumeAdjust"), Checked = true,
            Location = new Point(16, 796), Size = new Size(270, 28),
        };
        targetBox = Box(336, 793, 64);
        targetBox.Text = Settings.LoadTarget().ToString("0.0", CultureInfo.InvariantCulture);
        var outBtn = Btn(L.T("exportOne"), 500, 790, 180);
        outBtn.Font = new Font("Yu Gothic UI", 12f, FontStyle.Bold);
        outBtn.ForeColor = Color.Cyan;
        bool savedMastering = Settings.LoadMastering();
        modeLevel = new RadioButton
        {
            Text = L.T("modeLevel"), Checked = !savedMastering,
            Location = new Point(16, 826), Size = new Size(200, 26), ForeColor = Color.White,
        };
        modeMastering = new RadioButton
        {
            Text = L.T("modeMastering"), Checked = savedMastering,
            Location = new Point(224, 826), Size = new Size(208, 26), ForeColor = Color.White,
        };
        // マスタリング前に左右を合わせるか (既定ON、設定に保存)。マスタリングの
        // 時だけ意味があるので、それ以外では触れないようにする
        balanceCheck = new CheckBox
        {
            Text = L.T("balanceMastering"), Checked = Settings.LoadBalanceMastering(),
            Location = new Point(440, 826), Size = new Size(264, 26), ForeColor = Color.White,
        };
        balanceCheck.CheckedChanged += (_, _) =>
        { try { Settings.SaveBalanceMastering(balanceCheck.Checked); } catch { } };
        // モード連動の説明文 (音量調整=LUFSの説明、マスタリング=注意書き、
        // 音量オフ=そのまま出す旨)
        noteLabel = new Label
        {
            Text = "",
            Location = new Point(16, 856), Size = new Size(688, 30), ForeColor = Color.Silver,
            Font = new Font("Yu Gothic UI", 9.5f),
        };
        prog = new ProgressBar { Location = new Point(16, 892), Size = new Size(688, 16), Maximum = 100 };
        log = new TextBox
        {
            Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
            BackColor = Color.Black, ForeColor = Color.White, BorderStyle = BorderStyle.FixedSingle,
            Location = new Point(16, 916), Size = new Size(688, 60),
        };
        // マスタリングのエンジンは自作ではないので、窓の中にも明記する
        creditLabel = new Label
        {
            Text = L.T("engineCredit"),
            Location = new Point(16, 984), Size = new Size(688, 20), ForeColor = Color.Silver,
            Font = new Font("Yu Gothic UI", 9f),
        };
        Controls.AddRange(new Control[] { fileLabel, pick, view, posLabel, timeLabel, bar, playBtn, b10, b1, f1, f10,
            gotoBox, goBtn, Lab(L.T("fromLabel"), 16, 580, 72), startBox, Lab(L.T("toLabel"), 256, 580, 72), endBox,
            sBtn, eBtn, addBtn, tryBtn, list, playSel, playAll, delBtn, volume, modeLevel, modeMastering, balanceCheck,
            noteLabel, Lab(L.T("targetLabel"), 292, 796, 40), targetBox, Lab("LUFS", 404, 796, 40), outBtn, prog, log, creditLabel });

        // 完了・処理中・失敗は、ログの1行ではなく映像の上へ大きく色で出す(音は出さない)
        bannerTitle = new Label
        {
            Location = new Point(0, 6), Size = new Size(688, 72), ForeColor = Color.White,
            Font = new Font("Yu Gothic UI", 34f, FontStyle.Bold), TextAlign = ContentAlignment.MiddleCenter,
        };
        bannerDetail = new Label
        {
            Location = new Point(20, 82), Size = new Size(648, 78), ForeColor = Color.White,
            Font = new Font("Yu Gothic UI", 13f, FontStyle.Bold), TextAlign = ContentAlignment.TopCenter,
        };
        banner = new Panel
        {
            Location = new Point(16, 46), Size = new Size(688, 168), Visible = false,
            BorderStyle = BorderStyle.FixedSingle, AllowDrop = true,
        };
        banner.Controls.AddRange(new Control[] { bannerTitle, bannerDetail });
        Controls.Add(banner);
        banner.BringToFront();
        // 終わった表示は、次の操作(ボタン・バー・数字入力・選択)で元へ戻る。表示自体を押しても戻る
        foreach (var b in Controls.OfType<Button>()) b.Click += (_, _) => { if (!busy) HideBanner(); };
        volume.Click += (_, _) => { if (!busy) HideBanner(); };
        modeLevel.Click += (_, _) => { if (!busy) HideBanner(); };
        modeMastering.Click += (_, _) => { if (!busy) HideBanner(); };
        bar.MouseDown += (_, _) => { if (!busy) HideBanner(); };
        list.SelectedIndexChanged += (_, _) => { if (!busy) HideBanner(); };
        foreach (var t in new[] { gotoBox, startBox, endBox, targetBox }) t.KeyDown += (_, _) => { if (!busy) HideBanner(); };
        targetBox.Leave += (_, _) =>
        {
            if (Settings.TryParseTarget(targetBox.Text, out var v))
            {
                targetBox.Text = v.ToString("0.0", CultureInfo.InvariantCulture);
                try { Settings.SaveTarget(v); } catch { }
            }
        };
        // 処理モード (音量調整/マスタリング) はアプリ全体の設定として覚える。
        // 「音量も整える」が切れている間はモードも目標も触れない。
        void SyncModeControls()
        {
            modeLevel.Enabled = volume.Checked;
            modeMastering.Enabled = volume.Checked;
            targetBox.Enabled = volume.Checked && modeLevel.Checked;
            balanceCheck.Enabled = volume.Checked && modeMastering.Checked;
            noteLabel.Text = NoteText();
        }
        volume.CheckedChanged += (_, _) => SyncModeControls();
        modeLevel.CheckedChanged += (_, _) =>
        { if (modeLevel.Checked) { try { Settings.SaveMastering(false); } catch { } SyncModeControls(); } };
        modeMastering.CheckedChanged += (_, _) =>
        { if (modeMastering.Checked) { try { Settings.SaveMastering(true); } catch { } SyncModeControls(); } };
        SyncModeControls();
        foreach (Control c in new Control[] { banner, bannerTitle, bannerDetail })
            c.Click += (_, _) => { if (!busy) HideBanner(); };

        // 窓を広げたら、増えた分は再生窓と横幅に回す(最大化で黒枠だけ大きくならないように)
        MinimumSize = SizeFromClientSize(new Size(720, 1012));
        foreach (Control c in Controls) baseRect[c] = c.Bounds;
        Resize += (_, _) => { ApplyLayout(); resizeSettle.Stop(); resizeSettle.Start(); };
        resizeSettle.Tick += (_, _) =>
        {
            resizeSettle.Stop();
            if (info != null && src != null && tools != null && !playing && !busy) player.Still(tools, src, info, pos);
        };

        DragEnter += (_, e) => { if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true) e.Effect = DragDropEffects.Copy; };
        DragDrop += async (_, e) =>
        { if (e.Data?.GetData(DataFormats.FileDrop) is string[] f && f.Length > 0) await LoadFile(f[0]); };
        pick.Click += async (_, _) =>
        {
            using var d = new OpenFileDialog { Title = L.T("dialogTitle"), Filter = $"{L.T("filterRecordings")}|*.mp4;*.mkv;*.ts;*.m2ts;*.mov;*.avi;*.flv;*.wmv;*.m4v;*.mpg;*.mpeg|{L.T("filterAll")}|*.*" };
            if (d.ShowDialog() == DialogResult.OK) await LoadFile(d.FileName);
        };

        playBtn.Click += (_, _) => { if (playing) Stop(); else if (info != null) Play(new[] { (pos, info.Duration) }); };
        b10.Click += (_, _) => Seek(pos - 10); b1.Click += (_, _) => Seek(pos - 1);
        f1.Click += (_, _) => Seek(pos + 1); f10.Click += (_, _) => Seek(pos + 10);
        goBtn.Click += (_, _) => { if (TryRead(gotoBox.Text, false, out var t)) Seek(t); else Say(L.F("badNumber", gotoBox.Text)); };
        gotoBox.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { goBtn.PerformClick(); e.SuppressKeyPress = true; } };
        bar.MouseDown += (_, _) => scrubWasPlaying = playing;
        bar.Scrubbed += t => { if (info != null) Show(t); };
        bar.Seeked += t => { bool r = scrubWasPlaying || playing; scrubWasPlaying = false; Seek(t, r); };

        sBtn.Click += (_, _) => startBox.Text = FrameOf(pos).ToString();
        eBtn.Click += (_, _) => endBox.Text = FrameOf(pos).ToString();
        addBtn.Click += (_, _) =>
        {
            if (!ReadSpan(out var s)) return;
            var all = spans.Concat(new[] { s }).ToList();
            try { Core.ToFrames(info!, all); }
            catch (Exception ex) { Say(ex.Message); return; }
            spans.Clear(); spans.AddRange(all.OrderBy(x => x.a));
            RefreshList();
            list.SelectedIndex = spans.IndexOf(s);
            SaveSpans();
        };
        tryBtn.Click += (_, _) => { if (ReadSpan(out var s)) Play(new[] { s }); };
        playSel.Click += (_, _) => { if (list.SelectedIndex >= 0) Play(new[] { spans[list.SelectedIndex] }); };
        list.DoubleClick += (_, _) => { if (list.SelectedIndex >= 0) Play(new[] { spans[list.SelectedIndex] }); };
        playAll.Click += (_, _) => { if (spans.Count > 0) Play(spans); else Say(L.T("noSpans")); };
        delBtn.Click += (_, _) =>
        { if (list.SelectedIndex >= 0) { spans.RemoveAt(list.SelectedIndex); RefreshList(); SaveSpans(); } };
        list.SelectedIndexChanged += (_, _) =>
        {
            if (list.SelectedIndex < 0) return;
            startBox.Text = (info!.FrameAt(spans[list.SelectedIndex].a) + 1).ToString("0");
            endBox.Text = EndNumber(spans[list.SelectedIndex].b).ToString("0");
        };
        outBtn.Click += async (_, _) => await Export();
        timer.Tick += (_, _) =>
        {
            playBtn.Text = playing ? L.T("stop") : L.T("play");
            if (playing) { player.Tick(); if (playing && !bar.Scrubbing) Show(player.Pos); }
        };
        aliveTimer.Tick += (_, _) =>
        {
            if (aliveWatch.IsRunning)
                bannerDetail.Text = L.T("exportBusyDetail") + "\n" + L.F("elapsedLine", Mastering.FormatElapsed(aliveWatch.Elapsed));
        };
        timer.Start();
        FormClosing += (_, _) => Stop();
        if (args.Length > 0 && File.Exists(args[0])) Shown += async (_, _) => await LoadFile(args[0]);
    }

    // モード連動の説明文 (ドロップ欄の下ではなく、モード選択のすぐ下に出す)
    string NoteText() => !volume.Checked ? L.T("cautionNone")
        : modeMastering.Checked ? L.T("cautionMastering") : L.T("cautionLevel");

    // 終わったら、窓が手前に無い時だけタスクバーのボタンを点滅させて知らせる
    // (進み具合のパーセントは出さない。音も出さない)
    [DllImport("user32.dll")]
    static extern bool FlashWindowEx(ref FLASHWINFO pwfi);
    [StructLayout(LayoutKind.Sequential)]
    struct FLASHWINFO
    {
        public uint cbSize; public IntPtr hwnd; public uint dwFlags;
        public uint uCount; public uint dwTimeout;
    }
    void FlashIfInactive()
    {
        if (Form.ActiveForm == this) return;
        var fi = new FLASHWINFO
        {
            cbSize = (uint)Marshal.SizeOf<FLASHWINFO>(), hwnd = Handle,
            dwFlags = 2 /* FLASHW_TRAY */, uCount = 3, dwTimeout = 0,
        };
        try { FlashWindowEx(ref fi); } catch { }
    }

    // シェル方式のドロップ受信 (DragAcceptFiles + WM_DROPFILES)。
    // OLE の AllowDrop だけでは WS_EX_ACCEPTFILES が付かないため、ファイラーの
    // ドロップオープン (Pyxis式。WS_EX_ACCEPTFILES を見て窓を列挙する) の
    // 一覧に出ない。シェル方式を併用して一覧に出るようにし、届いたファイルは
    // OLE ドロップと同じく先頭の1本を開く (処理中は LoadFile 側で断る)。
    [DllImport("shell32.dll")]
    static extern void DragAcceptFiles(IntPtr hwnd, bool accept);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern uint DragQueryFile(IntPtr hDrop, uint index, StringBuilder? name, uint size);
    [DllImport("shell32.dll")]
    static extern void DragFinish(IntPtr hDrop);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        try { DragAcceptFiles(Handle, true); } catch { }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0233) // WM_DROPFILES
        {
            var files = ReadDropFiles(m.WParam);
            if (files.Length > 0) _ = LoadFile(files[0]);
        }
        base.WndProc(ref m);
    }

    static string[] ReadDropFiles(IntPtr hDrop)
    {
        var list = new List<string>();
        try
        {
            uint count = DragQueryFile(hDrop, 0xFFFFFFFF, null, 0);
            for (uint i = 0; i < count; i++)
            {
                uint len = DragQueryFile(hDrop, i, null, 0);
                if (len == 0) continue;
                var sb = new StringBuilder((int)len + 1);
                if (DragQueryFile(hDrop, i, sb, (uint)sb.Capacity) > 0)
                    list.Add(sb.ToString());
            }
        }
        catch { }
        finally { try { DragFinish(hDrop); } catch { } }
        return list.ToArray();
    }

    void Say(string s)
    {
        if (InvokeRequired) { BeginInvoke(() => Say(s)); return; }
        log.AppendText(s + Environment.NewLine);
    }
    void ShowBanner(string title, string detail, Color back)
    {
        if (InvokeRequired) { BeginInvoke(() => ShowBanner(title, detail, back)); return; }
        banner.BackColor = back;
        bannerTitle.Text = title;
        bannerDetail.Text = detail;
        banner.Visible = true;
        banner.BringToFront();
    }
    void HideBanner() => banner.Visible = false;
    // 基準(720x1012)より広がった分: 横は再生窓と横長の部品へ、高さは全部再生窓へ回す
    void ApplyLayout()
    {
        int extraW = Math.Max(0, ClientSize.Width - 720);
        int extraH = Math.Max(0, ClientSize.Height - 1012);
        foreach (var (c, r) in baseRect)
        {
            bool rightSide = r.Right >= 560 && r.Width < 600;
            int x = r.X + (rightSide ? extraW : 0);
            int y = r.Y + (r.Y >= 400 ? extraH : 0);
            int w = r.Width + (!rightSide && r.Width >= 400 ? extraW : 0);
            int h = r.Height + (c == view || c == banner ? extraH : 0);
            var b = new Rectangle(x, y, w, h);
            if (c.Bounds != b) c.Bounds = b;
        }
        bannerTitle.Width = banner.Width;
        bannerDetail.Width = Math.Max(0, banner.Width - 40);
    }
    static readonly Color DoneColor = Color.FromArgb(0, 105, 0);
    static readonly Color BusyColor = Color.FromArgb(0, 55, 120);
    static readonly Color FailColor = Color.FromArgb(145, 0, 0);
    // 数字は1から連続で上がるフレーム番号が主。:や.入りだけ時間として読む
    int FrameOf(double t) => info == null ? 1 : Math.Clamp(info.FrameAt(t) + 1, 1, info.Frames);
    double Snap(double t) => info == null ? t : Math.Clamp(info.RelFrame(info.FrameAt(t)), 0, info.Duration);
    bool TryRead(string text, bool end, out double t)
    {
        t = 0;
        if (info == null) return false;
        var x = text.Trim().Replace(",", "");
        if (x.Length > 0 && x.All(char.IsDigit) && long.TryParse(x, out var n))
        { t = info.RelFrame((int)Math.Clamp(end ? n : n - 1, 0, info.Frames)); return true; }   // どこまではそのフレームを含む
        return Core.TryParse(text, out t);
    }
    void Show(double t)
    {
        if (InvokeRequired) { BeginInvoke(() => Show(t)); return; }
        pos = info == null ? 0 : Math.Clamp(t, 0, info.Duration);
        posLabel.Text = FrameOf(pos).ToString();
        timeLabel.Text = info == null ? "" : L.F("timeLine", Core.Fmt(pos), Core.Fmt(info.Duration), info.Frames);
        bar.Value = pos;
    }
    // 区間の終わり(境界時刻)に対応する「どこまで」の数字 = 最後に含まれるフレームの番号
    int EndNumber(double b) => info == null ? 0 : b >= info.Duration ? info.Frames : info.FrameAt(b);
    void RefreshList()
    {
        list.Items.Clear();
        for (int i = 0; i < spans.Count; i++)
            list.Items.Add(L.F("spanItem", i + 1, info!.FrameAt(spans[i].a) + 1, EndNumber(spans[i].b), Core.Fmt(spans[i].b - spans[i].a)));
    }
    // 区間を変えたら、そのファイルの分として覚える (次に開いた時に復元される)
    void SaveSpans()
    {
        if (src == null) return;
        try { SpanStore.SaveFor(src, spans.ToList()); } catch { }
    }
    bool ReadSpan(out (double a, double b) s)
    {
        s = default;
        if (info == null) { Say(L.T("openFirst")); return false; }
        if (!TryRead(startBox.Text, false, out var a)) { Say(L.F("badFromNumber", startBox.Text)); return false; }
        if (!TryRead(endBox.Text, true, out var b)) { Say(L.F("badToNumber", endBox.Text)); return false; }
        s = (a, b);
        try { Core.ToFrames(info, new() { s }); } catch (Exception ex) { Say(ex.Message); return false; }
        return true;
    }

    async Task LoadFile(string path)
    {
        if (busy) return;
        HideBanner();
        Stop();
        try
        {
            Say(L.T("opening"));
            tools ??= await Task.Run(Engine.EnsureTools);
            var i = await Task.Run(() => Core.Probe(tools, path));
            src = path; info = i; spans.Clear();
            // 前回このファイルで決めた区間があれば復元する (サイズ・更新時刻が
            // 一致した時だけ SpanStore が返す。合わなければ何もしない)
            var saved = SpanStore.LoadFor(path);
            if (saved != null && saved.Count > 0)
            {
                try
                {
                    Core.ToFrames(i, saved);
                    spans.AddRange(saved.OrderBy(x => x.a));
                    Say(L.F("spansRestored", spans.Count));
                }
                catch { spans.Clear(); }
            }
            RefreshList();
            fileLabel.Text = Path.GetFileName(path);
            bar.Maximum = i.Duration;
            startBox.Text = "1"; endBox.Text = i.Frames.ToString(); gotoBox.Text = "1";
            Show(0);
            player.Still(tools, path, i, 0);
            Say(L.F("openedInfo", Core.Fmt(i.Duration), i.Width, i.Height, i.Fps));
        }
        catch (Exception ex) { Say(L.F("openFailed", ex.Message)); ShowBanner(L.T("bannerFailed"), ex.Message, FailColor); }
    }

    void Seek(double t) => Seek(t, playing);
    void Seek(double t, bool resume)
    {
        if (info == null || src == null || tools == null) return;
        queue.Clear();
        player.Stop();              // 絵は出したまま
        Show(Snap(t));
        if (resume && pos < info.Duration - 0.05) Play(new[] { (pos, info.Duration) });
        else player.Still(tools, src, info, pos);
    }

    // ---- 再生。同じ窓の中。区間は指定どおり頭から、終わりで止まる ----
    void Play(IEnumerable<(double a, double b)> spansToPlay)
    {
        if (info == null || src == null || tools == null || busy) return;
        queue.Clear();
        foreach (var s in spansToPlay) if (s.b > s.a) queue.Enqueue(s);
        Next();
    }

    void Next()
    {
        if (queue.Count == 0 || info == null || src == null || tools == null) return;
        var (a, b) = queue.Dequeue();
        Show(a);
        player.Play(tools, src, info, a, b);
    }

    void Stop()
    {
        queue.Clear();
        if (playing) pos = Snap(player.Pos);
        player.Stop();
        Show(pos);
    }

    async Task Export()
    {
        if (busy || info == null || src == null || tools == null) { if (info == null) Say(L.T("openFirst")); return; }
        if (spans.Count == 0) { Say(L.T("noSpansHint")); return; }
        if (!Settings.TryParseTarget(targetBox.Text, out var target)) { Say(L.F("badNumber", targetBox.Text)); return; }
        targetBox.Text = target.ToString("0.0", CultureInfo.InvariantCulture);
        try { Settings.SaveTarget(target); } catch { }
        // マスタリングモードなら、exe の隣のエンジンを使う。無ければ出さない
        MasteringEngine? engine = null;
        if (volume.Checked && modeMastering.Checked)
        {
            string baseDir = Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;
            engine = Mastering.Locate(baseDir);
            if (engine == null)
            {
                Say(L.T("engineMissing"));
                ShowBanner(L.T("bannerFailed"), L.T("engineMissing"), FailColor);
                return;
            }
        }
        SaveSpans();
        Stop();
        busy = true;
        prog.Value = 0;
        // 処理中はモードを変えられないようにし、表示も「いま何をしているか」に
        // 固定する (途中で切り替わって、何が走っているか分からなくならないように)
        volume.Enabled = false; modeLevel.Enabled = false; modeMastering.Enabled = false;
        balanceCheck.Enabled = false; targetBox.Enabled = false;
        string runningTitle = !volume.Checked ? L.T("bannerBusy")
            : L.T(modeMastering.Checked ? "runningMastering" : "runningLevel");
        noteLabel.Text = runningTitle;
        ShowBanner(runningTitle, L.T("exportBusyDetail"), BusyColor);
        // マスタリングの時だけ、経過時間の更新を始める (音量調整は従来どおり)
        if (engine != null) { aliveWatch.Restart(); aliveTimer.Start(); }
        try
        {
            var s = spans.ToList();
            bool balanceFirst = balanceCheck.Checked;
            string output = await Task.Run(() => Core.Cut(tools, src, info, s, volume.Checked, target, Say,
                f => BeginInvoke(() => prog.Value = Math.Clamp((int)(f * 100), 0, 100)), null, engine, balanceFirst));
            prog.Value = 100;
            ShowBanner(L.T("bannerDone"), L.F("outputTo", output), DoneColor);
        }
        catch (Exception ex) { Say(L.F("failedPrefix", ex.Message)); ShowBanner(L.T("bannerFailed"), ex.Message, FailColor); }
        finally
        {
            busy = false; aliveTimer.Stop(); aliveWatch.Stop();
            volume.Enabled = true;
            modeLevel.Enabled = volume.Checked;
            modeMastering.Enabled = volume.Checked;
            targetBox.Enabled = volume.Checked && modeLevel.Checked;
            balanceCheck.Enabled = volume.Checked && modeMastering.Checked;
            noteLabel.Text = NoteText();
        }
        FlashIfInactive();
    }
}

static class Engine
{
    public static Tools EnsureTools()
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "REMUJP_CUT");
        Directory.CreateDirectory(dir);
        var asm = Assembly.GetExecutingAssembly();
        string Extract(string name)
        {
            var exe = Path.Combine(dir, name);
            string res = asm.GetManifestResourceNames().First(n => n.EndsWith(name + ".gz"));
            using var s = asm.GetManifestResourceStream(res)!;
            if (File.Exists(exe))
            {
                s.Seek(-4, SeekOrigin.End);
                var b = new byte[4]; s.ReadExactly(b);
                if (new FileInfo(exe).Length == BitConverter.ToUInt32(b)) return exe;
                s.Seek(0, SeekOrigin.Begin);
            }
            var tmp = exe + ".tmp";
            using (var gz = new GZipStream(s, CompressionMode.Decompress))
            using (var o = File.Create(tmp)) gz.CopyTo(o);
            File.Move(tmp, exe, true);
            return exe;
        }
        var t = new Tools(Extract("ffmpeg.exe"), Extract("ffprobe.exe"), "");
        string lic = asm.GetManifestResourceNames().First(n => n.EndsWith("FFMPEG-LICENSE.txt"));
        using var ls = asm.GetManifestResourceStream(lic)!;
        using var lo = File.Create(Path.Combine(dir, "FFMPEG-LICENSE.txt"));
        ls.CopyTo(lo);
        return t;
    }
}
