using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

// REMUJP_VOL: 録画ファイルを落とす/選ぶだけで、左右バランスを合わせて
// 目標LUFS(既定-14、変更できて保存される)にそろえた
// WAV(+映像コピー、元の形式のまま)を同じフォルダに作る。映像は再エンコードしない。
// 左右バランスは48kHzステレオ、100msブロックで合成RMS>-50dBFSの部分の
// 左右RMSから決める。全体の音量は loudnorm(BS.1770)の integrated LUFS と
// トゥルーピークで測り、ゲインは目標との差分。トゥルーピークが-1dBTPを
// 超える分は先にゲインを抑え、それでもピークが-1dBFSを超える時だけ
// ffmpeg alimiter(先読み、遅延補償)。
// 元ファイルは触らない。出力が既にあれば (1) 等を付ける。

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
        requested ??= Environment.GetEnvironmentVariable("REMUJP_VOL_LANGUAGE");
        L.Initialize(requested, CultureInfo.CurrentUICulture.Name);
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm(rest.ToArray()));
    }
}

class MainForm : Form
{
    readonly Label drop;
    readonly CheckBox makeMp4;
    readonly Button pick;
    readonly RadioButton modeLevel, modeMastering;
    readonly Label targetLabel, targetUnit;
    readonly NumericUpDown targetBox;
    readonly CheckBox balanceBox;
    readonly Label noteLabel, creditLabel;
    readonly TextBox log;
    readonly ProgressBar bar;
    // マスタリングは長くかかるので、処理中バナーに経過時間を出し続ける
    // (進捗率ではなく「止まっていない」ことが分かるための表示)
    readonly System.Windows.Forms.Timer aliveTimer = new() { Interval = 500 };
    readonly Stopwatch aliveWatch = new();
    string aliveBase = "";
    readonly Panel banner;
    readonly Label bannerTitle, bannerDetail;
    readonly string settingsBaseDir;
    double targetLufs;
    bool mastering;
    bool balanceMastering;
    bool busy;

    public MainForm(string[] args)
    {
        Text = "REMUJP_VOL";
        ClientSize = new Size(560, 482);
        BackColor = Color.Black;
        ForeColor = Color.White;
        Font = new Font("Yu Gothic UI", 11f);
        AllowDrop = true;
        StartPosition = FormStartPosition.CenterScreen;

        drop = new Label
        {
            Text = L.T("dropHint"),
            TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font("Yu Gothic UI", 16f, FontStyle.Bold),
            ForeColor = Color.Cyan,
            BorderStyle = BorderStyle.FixedSingle,
            Location = new Point(16, 16), Size = new Size(528, 130),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
        };
        pick = new Button
        {
            Text = L.T("pickFile"), Location = new Point(16, 158), Size = new Size(150, 36),
            BackColor = Color.FromArgb(32, 32, 32), ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
        };
        makeMp4 = new CheckBox
        {
            Text = L.T("makeMp4Also"), Checked = true,
            Location = new Point(184, 164), Size = new Size(360, 28), ForeColor = Color.White,
        };
        // 目標レベルと処理モードは exe の隣の設定ファイルに覚えておく（無ければ既定）
        settingsBaseDir = Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;
        targetLufs = AppSettings.LoadTargetLufs(settingsBaseDir);
        mastering = AppSettings.LoadMastering(settingsBaseDir);
        modeLevel = new RadioButton
        {
            Text = L.T("modeLevel"), Checked = !mastering,
            Location = new Point(16, 202), Size = new Size(200, 28), ForeColor = Color.White,
        };
        modeMastering = new RadioButton
        {
            Text = L.T("modeMastering"), Checked = mastering,
            Location = new Point(224, 202), Size = new Size(320, 28), ForeColor = Color.White,
        };
        targetLabel = new Label
        {
            Text = L.T("targetLabel"),
            Location = new Point(16, 240), Size = new Size(150, 28), ForeColor = Color.White,
            TextAlign = ContentAlignment.MiddleLeft,
        };
        targetBox = new NumericUpDown
        {
            Location = new Point(170, 238), Size = new Size(90, 28),
            Minimum = (decimal)Level.MinTargetLufs, Maximum = (decimal)Level.MaxTargetLufs,
            DecimalPlaces = 1, Increment = 0.5m,
            BackColor = Color.FromArgb(32, 32, 32), ForeColor = Color.White,
            Value = (decimal)targetLufs,
            Enabled = !mastering,
        };
        targetUnit = new Label
        {
            Text = "LUFS",
            Location = new Point(266, 240), Size = new Size(60, 28), ForeColor = Color.White,
            TextAlign = ContentAlignment.MiddleLeft,
        };
        // マスタリング前に左右を合わせるか (既定ON、設定に保存)。マスタリングの
        // 時だけ意味があるので、音量調整モードでは触れないようにする
        balanceMastering = AppSettings.LoadBalanceMastering(settingsBaseDir);
        balanceBox = new CheckBox
        {
            Text = L.T("balanceMastering"), Checked = balanceMastering,
            Location = new Point(332, 238), Size = new Size(212, 28), ForeColor = Color.White,
            Enabled = mastering,
        };
        balanceBox.CheckedChanged += (_, _) =>
        {
            balanceMastering = balanceBox.Checked;
            AppSettings.SaveBalanceMastering(settingsBaseDir, balanceMastering);
        };
        // モード連動の説明文。音量調整の時は LUFS の説明を出す (マスタリングの
        // 注意書きは落とす場所の文の中に既にある)
        noteLabel = new Label
        {
            Text = "",
            Location = new Point(16, 272), Size = new Size(528, 30), ForeColor = Color.Silver,
            Font = new Font("Yu Gothic UI", 9.5f),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
        };
        // マスタリングのエンジンは自作ではないので、窓の中にも明記する
        creditLabel = new Label
        {
            Text = L.T("engineCredit"),
            Location = new Point(16, 450), Size = new Size(528, 20), ForeColor = Color.Silver,
            Font = new Font("Yu Gothic UI", 9f),
            Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
        };
        targetBox.ValueChanged += (_, _) =>
        {
            targetLufs = Level.SanitizeTarget((double)targetBox.Value);
            AppSettings.SaveTargetLufs(settingsBaseDir, targetLufs);
        };
        void ModeChanged()
        {
            mastering = modeMastering.Checked;
            targetBox.Enabled = !mastering;
            balanceBox.Enabled = mastering;
            noteLabel.Text = mastering ? "" : L.T("cautionLevel");
            // 落とす場所の文もモードで替える。音量の文のままでは、
            // マスタリングでもLUFSで揃えるように読めてしまう。
            drop.Text = L.T(mastering ? "dropHintMastering" : "dropHint");
            AppSettings.SaveMastering(settingsBaseDir, mastering);
        }
        modeLevel.CheckedChanged += (_, _) => { if (modeLevel.Checked) ModeChanged(); };
        modeMastering.CheckedChanged += (_, _) => { if (modeMastering.Checked) ModeChanged(); };
        ModeChanged(); // 起動時も、覚えていたモードに合わせて文と入力欄をそろえる
        bar = new ProgressBar
        {
            Location = new Point(16, 308), Size = new Size(528, 18),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            Minimum = 0, Maximum = 100,
        };
        log = new TextBox
        {
            Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
            BackColor = Color.Black, ForeColor = Color.White, BorderStyle = BorderStyle.FixedSingle,
            Location = new Point(16, 336), Size = new Size(528, 100),
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
        };
        Controls.AddRange(new Control[] { drop, pick, makeMp4, modeLevel, modeMastering, targetLabel, targetBox, targetUnit, balanceBox, noteLabel, bar, log, creditLabel });

        // 完了・処理中・失敗は、ログの1行ではなく上部へ大きく色で出す(音は出さない)
        bannerTitle = new Label
        {
            Location = new Point(0, 2), Size = new Size(528, 56), ForeColor = Color.White,
            Font = new Font("Yu Gothic UI", 28f, FontStyle.Bold), TextAlign = ContentAlignment.MiddleCenter,
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
        };
        bannerDetail = new Label
        {
            Location = new Point(14, 58), Size = new Size(500, 78), ForeColor = Color.White,
            Font = new Font("Yu Gothic UI", 10f, FontStyle.Bold), TextAlign = ContentAlignment.TopCenter,
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
        };
        banner = new Panel
        {
            Location = new Point(16, 16), Size = new Size(528, 138), Visible = false,
            BorderStyle = BorderStyle.FixedSingle, AllowDrop = true,
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
        };
        banner.Controls.AddRange(new Control[] { bannerTitle, bannerDetail });
        Controls.Add(banner);
        banner.BringToFront();
        aliveTimer.Tick += (_, _) =>
        {
            if (aliveWatch.IsRunning)
                bannerDetail.Text = aliveBase + "\n" + L.F("elapsedLine", Mastering.FormatElapsed(aliveWatch.Elapsed));
        };
        // 終わった表示は次の操作で元へ戻る。表示自体を押しても戻る
        makeMp4.Click += (_, _) => { if (!busy) HideBanner(); };
        foreach (Control c in new Control[] { banner, bannerTitle, bannerDetail })
            c.Click += (_, _) => { if (!busy) HideBanner(); };

        DragEnter += (_, e) => { if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true) e.Effect = DragDropEffects.Copy; };
        DragDrop += async (_, e) =>
        {
            if (e.Data?.GetData(DataFormats.FileDrop) is string[] files) await ProcessAll(files);
        };
        banner.DragEnter += (_, e) => { if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true) e.Effect = DragDropEffects.Copy; };
        banner.DragDrop += async (_, e) =>
        {
            if (e.Data?.GetData(DataFormats.FileDrop) is string[] files) await ProcessAll(files);
        };
        pick.Click += async (_, _) =>
        {
            if (!busy) HideBanner();
            using var d = new OpenFileDialog
            {
                Title = L.T("dialogTitle"), Multiselect = true,
                Filter = $"{L.T("filterMedia")}|*.mkv;*.mp4;*.mov;*.avi;*.webm;*.wav;*.m4a;*.mp3|{L.T("filterAll")}|*.*",
            };
            if (d.ShowDialog() == DialogResult.OK) await ProcessAll(d.FileNames);
        };
        if (args.Length > 0)
            Shown += async (_, _) => await ProcessAll(args.Where(File.Exists).ToArray());
    }

    // シェル方式のドロップ受信 (DragAcceptFiles + WM_DROPFILES)。
    // OLE の AllowDrop だけでは WS_EX_ACCEPTFILES が付かないため、ファイラーの
    // ドロップオープン (Pyxis式。WS_EX_ACCEPTFILES を見て窓を列挙する) の
    // 一覧に出ない。シェル方式を併用して一覧に出るようにし、届いたファイルは
    // OLE ドロップと同じ ProcessAll へ回す (処理中は ProcessAll 側で断る)。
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
            if (files.Length > 0) _ = ProcessAll(files);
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
    static readonly Color DoneColor = Color.FromArgb(0, 105, 0);
    static readonly Color BusyColor = Color.FromArgb(0, 55, 120);
    static readonly Color FailColor = Color.FromArgb(145, 0, 0);
    void Progress(double f)
    {
        if (InvokeRequired) { BeginInvoke(() => Progress(f)); return; }
        bar.Value = Math.Clamp((int)(f * 100), 0, 100);
    }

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

    async Task ProcessAll(string[] files)
    {
        if (busy || files.Length == 0) return;
        busy = true; pick.Enabled = false; targetBox.Enabled = false;
        modeLevel.Enabled = false; modeMastering.Enabled = false; balanceBox.Enabled = false; Progress(0);
        // 処理中のバナーは「いま何をしているか」を固定で出す。モード切替は
        // 処理中は無効にしてあるので、この表示が途中で変わることはない
        string runningTitle = L.T(mastering ? "runningMastering" : "runningLevel");
        ShowBanner(runningTitle, files.Length == 1 ? Path.GetFileName(files[0]) : L.F("busyMany", files.Length), BusyColor);
        var outputs = new List<string>();
        var problems = new List<string>();
        try
        {
            string ffmpeg = await Task.Run(Engine.EnsureFfmpeg);
            bool useMastering = mastering;
            bool balanceFirst = balanceMastering;
            string baseDir = settingsBaseDir;
            for (int i = 0; i < files.Length; i++)
            {
                var f = files[i];
                try
                {
                    if (useMastering)
                    {
                        // 何本目かとファイル名を出し、経過時間をタイマーで更新する
                        aliveBase = files.Length > 1
                            ? $"{i + 1} / {files.Length}  {Path.GetFileName(f)}"
                            : Path.GetFileName(f);
                        ShowBanner(runningTitle, aliveBase, BusyColor);
                        aliveWatch.Restart();
                        aliveTimer.Start();
                    }
                    var (made, problem) = await Task.Run(() => useMastering
                        ? Engine.ProcessFileMastering(ffmpeg, baseDir, f, makeMp4.Checked, balanceFirst, Say, Progress)
                        : Engine.ProcessFile(ffmpeg, f, makeMp4.Checked, targetLufs, Say, Progress));
                    outputs.AddRange(made);
                    if (problem != null) problems.Add(problem);
                }
                catch (Exception ex) { Say(L.F("failedPrefix", ex.Message)); problems.Add(Path.GetFileName(f) + ": " + ex.Message); }
            }
        }
        catch (Exception ex) { Say(L.F("failedPrefix", ex.Message)); problems.Add(ex.Message); }
        finally
        {
            aliveTimer.Stop(); aliveWatch.Stop();
            busy = false; pick.Enabled = true; targetBox.Enabled = !mastering;
            modeLevel.Enabled = true; modeMastering.Enabled = true; balanceBox.Enabled = mastering;
        }
        if (problems.Count == 0)
        {
            Progress(1);
            ShowBanner(L.T("bannerDone"), L.F("outputTo", string.Join("\n", outputs)), DoneColor);
        }
        else if (outputs.Count > 0)
            ShowBanner(L.T("bannerPartial"), L.F("outputTo", string.Join("\n", outputs)) + "\n" + string.Join("\n", problems), FailColor);
        else
            ShowBanner(L.T("bannerFailed"), string.Join("\n", problems), FailColor);
        FlashIfInactive();
    }
}

static class Engine
{
    const int SR = 48000, BLOCK = 4800;
    const double CeilDb = -1.0, GateDb = -50.0;
    static double Db(double x) => x > 0 ? 20 * Math.Log10(x) : -999;
    static string F1(double x) => x.ToString("0.0", CultureInfo.InvariantCulture);
    static string G(double x) => x.ToString("0.00000000", CultureInfo.InvariantCulture);

    public static string EnsureFfmpeg()
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "REMUJP_VOL");
        Directory.CreateDirectory(dir);
        var exe = Path.Combine(dir, "ffmpeg.exe");
        var asm = Assembly.GetExecutingAssembly();
        string res = asm.GetManifestResourceNames().First(n => n.EndsWith("ffmpeg.exe.gz"));
        using var s = asm.GetManifestResourceStream(res)!;
        // 展開済みが同じ大きさならそのまま使う(gzip末尾4バイト=元サイズ)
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
        string lic = asm.GetManifestResourceNames().First(n => n.EndsWith("FFMPEG-LICENSE.txt"));
        using var ls = asm.GetManifestResourceStream(lic)!;
        using var lo = File.Create(Path.Combine(dir, "FFMPEG-LICENSE.txt"));
        ls.CopyTo(lo);
        return exe;
    }

    static Process Start(string ffmpeg, IEnumerable<string> args, bool stdout = true)
    {
        var psi = new ProcessStartInfo(ffmpeg)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = stdout, RedirectStandardError = true,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        return Process.Start(psi)!;
    }

    static (double[] rms, double[] peak, double active, double total) Measure(string ffmpeg, string src)
    {
        using var p = Start(ffmpeg, new[] { "-v", "error", "-i", src, "-map", "0:a:0", "-ac", "2", "-ar", SR.ToString(), "-f", "f32le", "-" });
        var err = p.StandardError.ReadToEndAsync();
        double[] ss = { 0, 0 }, peak = { 0, 0 };
        long n = 0, total = 0;
        double gate = Math.Pow(10, GateDb / 20);
        var buf = new byte[BLOCK * 8];
        var stream = p.StandardOutput.BaseStream;
        while (true)
        {
            int got = 0;
            while (got < buf.Length)
            {
                int r = stream.Read(buf, got, buf.Length - got);
                if (r == 0) break;
                got += r;
            }
            if (got < buf.Length) break; // 末尾100ms未満は測定に入れない
            var a = MemoryMarshal.Cast<byte, float>(buf);
            double s0 = 0, s1 = 0;
            for (int i = 0; i < a.Length; i += 2)
            {
                double l = a[i], r = a[i + 1];
                s0 += l * l; s1 += r * r;
                if (Math.Abs(l) > peak[0]) peak[0] = Math.Abs(l);
                if (Math.Abs(r) > peak[1]) peak[1] = Math.Abs(r);
            }
            total += BLOCK;
            if (Math.Sqrt((s0 + s1) / (2.0 * BLOCK)) > gate) { ss[0] += s0; ss[1] += s1; n += BLOCK; }
        }
        p.WaitForExit();
        if (p.ExitCode != 0 || n == 0) throw new Exception(L.F("measureFailed", err.Result.Trim()));
        return (new[] { Math.Sqrt(ss[0] / n), Math.Sqrt(ss[1] / n) }, peak, (double)n / SR, (double)total / SR);
    }

    static void Run(string ffmpeg, string[] args, double totalSec, Action<double> progress)
    {
        var all = new List<string> { "-v", "error", "-progress", "pipe:1", "-nostats" };
        all.AddRange(args);
        using var p = Start(ffmpeg, all);
        var err = p.StandardError.ReadToEndAsync();
        string? line;
        while ((line = p.StandardOutput.ReadLine()) != null)
        {
            if (line.StartsWith("out_time_us=") && long.TryParse(line[12..], out var us) && totalSec > 0)
                progress(us / 1e6 / totalSec);
        }
        p.WaitForExit();
        if (p.ExitCode != 0) throw new Exception(err.Result.Trim());
    }

    static string Unique(string path)
    {
        if (!File.Exists(path)) return path;
        string dir = Path.GetDirectoryName(path)!, stem = Path.GetFileNameWithoutExtension(path), ext = Path.GetExtension(path);
        for (int i = 1; ; i++)
        {
            var q = Path.Combine(dir, $"{stem} ({i}){ext}");
            if (!File.Exists(q)) return q;
        }
    }

    static bool HasVideo(string ffmpeg, string src)
    {
        using var p = Start(ffmpeg, new[] { "-hide_banner", "-i", src });
        string e = p.StandardError.ReadToEnd();
        p.WaitForExit();
        return e.Contains("Video:");
    }

    /// <summary>
    /// 映像付き出力の拡張子は元のファイルに合わせる (WebM は WebM のまま。
    /// VP9 の映像が「MP4」と名乗るような食い違いを作らない)。
    /// 入れ物がはっきりしているものだけにし、それ以外は従来どおり MP4。
    /// </summary>
    public static string VideoOutExtension(string src) =>
        Path.GetExtension(src).ToLowerInvariant() switch
        {
            ".webm" => ".webm",
            ".mkv" => ".mkv",
            ".mov" => ".mov",
            ".mp4" => ".mp4",
            _ => ".mp4",
        };

    /// <summary>
    /// 映像コピー＋音だけ差し替えの mux 引数。WebM には AAC を入れられない
    /// ので、WebM の時だけ音声は Opus にする (他は従来どおり AAC 320k)。
    /// 同梱 ffmpeg の opus エンコーダは実験扱いなので -strict -2 が要る
    /// (無いとエンコーダが開けない。320k はそのまま通る)。
    /// </summary>
    static string[] MuxArgs(string src, string wav, string dst) =>
        dst.EndsWith(".webm", StringComparison.OrdinalIgnoreCase)
            ? new[] { "-n", "-i", src, "-i", wav, "-map", "0:v:0", "-map", "1:a:0",
                "-c:v", "copy", "-c:a", "opus", "-b:a", "320k", "-strict", "-2", "-shortest", dst }
            : new[] { "-n", "-i", src, "-i", wav, "-map", "0:v:0", "-map", "1:a:0",
                "-c:v", "copy", "-c:a", "aac", "-b:a", "320k", "-shortest", dst };

    public static (List<string> outputs, string? problem) ProcessFile(string ffmpeg, string src, bool makeMp4, double targetLufs, Action<string> say, Action<double> progress)
    {
        var sw = Stopwatch.StartNew();
        say(Path.GetFileName(src));
        say(L.T("measuring"));
        var (rms, peak, active, total) = Measure(ffmpeg, src);
        var (balL, balR) = Level.Balance(rms[0], rms[1]);
        // 全体の音量は、バランス補正後の信号を loudnorm(BS.1770) で測る
        double lufs, truePeak;
        try { (lufs, truePeak) = Level.MeasureLoudness(ffmpeg, src, balL, balR); }
        catch (Exception ex) { throw new Exception(L.F("measureFailed", ex.Message.Trim())); }
        if (!double.IsFinite(lufs)) throw new Exception(L.F("measureFailed", "LUFS"));
        var (gl, gr, _, capped) = Level.ComputeGains(rms[0], rms[1], lufs, truePeak, targetLufs);
        double[] g = { gl, gr };
        say(L.F("lengthLine", total / 60, active / 60));
        say(L.F("beforeLine", F1(lufs), F1(truePeak)));
        say(L.F("gainLine", Db(g[0]), Db(g[1]), targetLufs));
        if (capped) say(L.T("peakCapNote"));
        string af = Level.PanFilter(g[0], g[1]);
        if (Math.Max(peak[0] * g[0], peak[1] * g[1]) > Math.Pow(10, CeilDb / 20))
        {
            af += $",alimiter=limit={G(Math.Pow(10, CeilDb / 20))}:level=false:latency=true:attack=5:release=50";
            say(L.T("limiterNote"));
        }
        string dir = Path.GetDirectoryName(Path.GetFullPath(src))!;
        string stem = Path.GetFileNameWithoutExtension(src);
        string wav = Unique(Path.Combine(dir, stem + "_level.wav"));
        Run(ffmpeg, new[] { "-n", "-i", src, "-map", "0:a:0", "-ac", "2", "-ar", SR.ToString(), "-af", af, "-c:a", "pcm_s16le", wav },
            total, f => progress(f * (makeMp4 ? 0.5 : 1.0)));
        say(L.F("wavDone", sw.Elapsed.TotalSeconds, Path.GetFileName(wav)));
        var outputs = new List<string> { wav };
        string? problem = null;
        if (makeMp4 && HasVideo(ffmpeg, src))
        {
            string vid = Unique(Path.Combine(dir, stem + "_level" + VideoOutExtension(src)));
            try
            {
                Run(ffmpeg, MuxArgs(src, wav, vid),
                    total, f => progress(0.5 + f * 0.5));
                say(L.F("mp4Done", sw.Elapsed.TotalSeconds, Path.GetFileName(vid)));
                outputs.Add(vid);
            }
            catch (Exception ex)
            {
                if (File.Exists(vid)) File.Delete(vid);
                say(L.F("mp4Failed", ex.Message));
                problem = L.F("mp4Failed", ex.Message);
            }
        }
        say("");
        return (outputs, problem);
    }

    // マスタリングモード: 音圧爆上げ君エンジン (phaselimiter、mastering5) に
    // 通して、そのままのWAV (+映像コピー、元の形式のまま) を作る。音量調整モードと違い、
    // こちらでは音量の計測もゲイン計算もしない (エンジンが全部やる)。
    // ログ用に処理前後の LUFS/TP だけ測って出す。
    // balanceFirst の時は、エンジンに左右バランスを整える工程が無いので、
    // 先に左右 RMS を測ってパン補正した中間 WAV (44.1kHz) を作り、それを
    // エンジンへ渡す。OFF の時は従来どおり素材をそのまま渡す。
    public static (List<string> outputs, string? problem) ProcessFileMastering(
        string ffmpeg, string engineBase, string src, bool makeMp4, bool balanceFirst,
        Action<string> say, Action<double> progress)
    {
        var sw = Stopwatch.StartNew();
        say(Path.GetFileName(src));
        if (!Mastering.Available(engineBase)) throw new Exception(L.T("engineMissing"));
        try
        {
            var (l0, t0) = Level.MeasureLoudness(ffmpeg, src, 1, 1);
            say(L.F("beforeLine", F1(l0), F1(t0)));
        }
        catch { /* 測れなくてもマスタリング自体は続ける */ }
        say(L.T("masteringBusy"));
        string work = Path.Combine(Path.GetTempPath(), "REMUJP_VOL-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(work);
        try
        {
            string engineInput = src;
            if (balanceFirst)
            {
                try
                {
                    var (rms, _, _, totalSec) = Measure(ffmpeg, src);
                    string balanced = Path.Combine(work, "balanced.wav");
                    Run(ffmpeg, new[] { "-n", "-i", src, "-map", "0:a:0", "-ac", "2", "-ar", "44100",
                        "-af", Level.BalancePanFilter(rms[0], rms[1]), "-c:a", "pcm_s16le", balanced },
                        totalSec, _ => { });
                    engineInput = balanced;
                }
                catch { /* バランスが取れなければ素材のままエンジンへ渡す */ }
            }
            string tmpWav = Path.Combine(work, "mastered.wav");
            Mastering.Run(engineBase, ffmpeg, engineInput, tmpWav, say, f => progress(f * (makeMp4 ? 0.7 : 1.0)));
            try
            {
                var (l1, t1) = Level.MeasureLoudness(ffmpeg, tmpWav, 1, 1);
                say(L.F("afterLine", F1(l1), F1(t1)));
            }
            catch { /* 同上 */ }
            string dir = Path.GetDirectoryName(Path.GetFullPath(src))!;
            string stem = Path.GetFileNameWithoutExtension(src);
            string wav = Unique(Path.Combine(dir, stem + "_mastered.wav"));
            File.Copy(tmpWav, wav);
            say(L.F("wavDone", sw.Elapsed.TotalSeconds, Path.GetFileName(wav)));
            var outputs = new List<string> { wav };
            string? problem = null;
            if (makeMp4 && HasVideo(ffmpeg, src))
            {
                string vid = Unique(Path.Combine(dir, stem + "_mastered" + VideoOutExtension(src)));
                // 長さは元ファイルから (進捗表示用)。取れなければ 0 でよい
                double total = 0;
                try { total = Measure(ffmpeg, src).total; } catch { }
                try
                {
                    Run(ffmpeg, MuxArgs(src, wav, vid),
                        total, f => progress(0.7 + f * 0.3));
                    say(L.F("mp4Done", sw.Elapsed.TotalSeconds, Path.GetFileName(vid)));
                    outputs.Add(vid);
                }
                catch (Exception ex)
                {
                    if (File.Exists(vid)) File.Delete(vid);
                    say(L.F("mp4Failed", ex.Message));
                    problem = L.F("mp4Failed", ex.Message);
                }
            }
            say("");
            return (outputs, problem);
        }
        finally { try { Directory.Delete(work, true); } catch { } }
    }
}
