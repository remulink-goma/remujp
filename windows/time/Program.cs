// REMUJP TIME: yt-dlp で落とした動画ファイルの日付 (作成・更新・アクセス) を、
// その動画の YouTube 公開日 (アップロード日) に書き換える小さな道具。
// ファイル名から動画IDを取り、同梱の yt-dlp.exe で公開日時を聞いて、
// ファイルの日時だけをそろえる。ファイルの中身は触らない。
// あわせて、タイトル・投稿日・説明文を書いたテキストファイル (動画と同じ名前の .txt) も
// 作れる (作るかどうかは窓のチェックで選び、選んだ状態は設定に覚える)。
// 作った .txt 自体のファイル日時も、動画と同じ公開日にそろえる。
// 情報は隣の .info.json があればそこから、無ければ yt-dlp で取りに行く。
// .info.json 自体を対象に渡した場合は、そのテキストだけを作る。
// 指定方法: ファイルを複数選ぶ / フォルダを指定 (直下のみ) / 窓へ落とす /
// 引数でファイルやフォルダを渡す (ファイラーの関連付け $F など) /
// 引数なしで実行するとカレントフォルダ直下が対象になる (コマンドライン的な使い方)。
// 対象が決まったら、窓に「対象は〜です。N本あります。実行していいですか」と出し、
// 本人が「実行する」を押して初めて書き換えを始める (自動では始めない)。

using System.Runtime.InteropServices;
using System.Text;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm(args));
    }

    /// <summary>窓・タスクバー用の専用アイコン。exe に埋め込んだ .ico から読み込む。</summary>
    public static class AppIcon
    {
        public static Icon? Load()
        {
            try
            {
                using var s = typeof(AppIcon).Assembly.GetManifestResourceStream("REMUJP_TIME.ico");
                if (s != null) return new Icon(s);
            }
            catch { }
            try { return Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch { return null; }
        }
    }

    /// <summary>同梱 yt-dlp.exe の場所。exe の隣が基本。環境変数で差し替え可 (開発用)。</summary>
    public static string YtDlpPath()
    {
        string? env = Environment.GetEnvironmentVariable("REMUJP_TIME_YTDLP");
        if (!string.IsNullOrWhiteSpace(env)) return env;
        return Path.Combine(AppContext.BaseDirectory, "yt-dlp.exe");
    }
}

class MainForm : Form
{
    readonly Label hint;
    readonly Button pickFiles, pickFolder;
    readonly Label progress;
    readonly CheckBox makeTextCheck;
    readonly Label confirmLabel;
    readonly Button runButton;
    readonly TextBox log;
    readonly StartupPlan startupPlan;
    readonly string settingsBaseDir = AppContext.BaseDirectory;
    List<string>? pendingFiles;
    string pendingDescription = "";
    bool busy;

    public MainForm(string[] args)
    {
        // 起動時点で対象が決まるか (引数 / 引数なしならカレントフォルダ) を先に決める
        startupPlan = StartupResolver.Resolve(args, Directory.GetCurrentDirectory());
        // 窓とタスクバーのアイコンを専用のものに明示する (exe のファイルアイコンだけでは
        // 起動後の窓・タスクバーに出ない環境があるため、埋め込んだ .ico を窓に設定する)
        var appIcon = Program.AppIcon.Load();
        if (appIcon != null) Icon = appIcon;
        Text = "REMUJP TIME";
        ClientSize = new Size(640, 460);
        BackColor = Color.Black;
        ForeColor = Color.White;
        Font = new Font("Yu Gothic UI", 11f);
        AllowDrop = true;
        StartPosition = FormStartPosition.CenterScreen;

        hint = new Label
        {
            Text = "動画ファイルを落とすか、下のボタンで選んでください。\r\n" +
                   "ファイルの日付 (作成・更新・アクセス) を、その動画の YouTube 公開日に書き換えます。\r\n" +
                   "タイトル・投稿日・説明文のテキスト (動画と同じ名前の .txt) は、下のチェックを入れたときだけ作ります。\r\n" +
                   "引数なしで起動すると、カレントフォルダ直下の動画ファイルが対象になります。",
            Location = new Point(16, 10),
            Size = new Size(608, 84),
            ForeColor = Color.Cyan,
        };
        Controls.Add(hint);

        pickFiles = new Button
        {
            Text = "ファイルを選ぶ",
            Location = new Point(16, 102),
            Size = new Size(160, 36),
            BackColor = Color.FromArgb(40, 40, 40),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
        };
        pickFiles.Click += (_, _) => PickFiles();
        Controls.Add(pickFiles);

        pickFolder = new Button
        {
            Text = "フォルダを選ぶ",
            Location = new Point(188, 102),
            Size = new Size(160, 36),
            BackColor = Color.FromArgb(40, 40, 40),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
        };
        pickFolder.Click += (_, _) => PickFolder();
        Controls.Add(pickFolder);

        progress = new Label
        {
            Text = "",
            Location = new Point(360, 110),
            Size = new Size(264, 24),
            TextAlign = ContentAlignment.MiddleRight,
        };
        Controls.Add(progress);

        makeTextCheck = new CheckBox
        {
            Text = "タイトルと説明文のテキストも作る",
            Location = new Point(16, 144),
            Size = new Size(440, 24),
            Checked = TimeSettings.LoadMakeText(settingsBaseDir),
            ForeColor = Color.White,
            BackColor = Color.Black,
        };
        makeTextCheck.CheckedChanged += (_, _) =>
        {
            TimeSettings.SaveMakeText(settingsBaseDir, makeTextCheck.Checked);
            RefreshConfirm();
        };
        Controls.Add(makeTextCheck);

        confirmLabel = new Label
        {
            Text = "",
            Location = new Point(16, 176),
            Size = new Size(440, 44),
            ForeColor = Color.Yellow,
        };
        Controls.Add(confirmLabel);

        runButton = new Button
        {
            Text = "実行する",
            Location = new Point(464, 176),
            Size = new Size(160, 44),
            BackColor = Color.FromArgb(20, 90, 50),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Enabled = false,
        };
        runButton.Click += (_, _) => RunPending();
        Controls.Add(runButton);

        log = new TextBox
        {
            Location = new Point(16, 230),
            Size = new Size(608, 214),
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            BackColor = Color.FromArgb(24, 24, 24),
            ForeColor = Color.White,
            Font = new Font("Yu Gothic UI", 10f),
            WordWrap = false,
        };
        Controls.Add(log);

        DragEnter += (_, e) =>
        {
            if (!busy && e.Data?.GetDataPresent(DataFormats.FileDrop) == true)
                e.Effect = DragDropEffects.Copy;
        };
        DragDrop += (_, e) =>
        {
            if (e.Data?.GetData(DataFormats.FileDrop) is string[] dropped)
                AcceptDropped(dropped);
        };

        // 起動時点で対象が決まっていても自動では始めない。
        // 窓が開いたら対象と本数を示して確認を出し、「実行する」が押されるのを待つ。
        // 引数なしでカレントフォルダに対象が無い場合は、その旨をログに出して待機する。
        Shown += (_, _) =>
        {
            switch (startupPlan.Kind)
            {
                case StartupKind.Args:
                    SetPending(startupPlan.Files, "対象は起動時に渡されたファイル／フォルダです。");
                    break;
                case StartupKind.CurrentFolder:
                    SetPending(startupPlan.Files, $"対象はこのフォルダ (カレントフォルダ) です: {startupPlan.Folder}");
                    break;
                case StartupKind.CurrentFolderEmpty:
                    AppendLog($"カレントフォルダ ({startupPlan.Folder}) に対象の動画ファイルがありませんでした。");
                    AppendLog("ファイルやフォルダを選んでください。");
                    break;
            }
        };
    }

    /// <summary>落とされたファイル／フォルダを対象として受け付ける (OLE・シェル共通の経路)。</summary>
    void AcceptDropped(string[] dropped)
    {
        if (busy) return;
        SetPending(TargetFiles.Expand(dropped), "対象は落とされたファイル／フォルダです。");
    }

    // シェル方式のドロップ受信 (DragAcceptFiles + WM_DROPFILES)。
    // OLE の AllowDrop だけでは WS_EX_ACCEPTFILES が付かないため、ファイラーの
    // ドロップオープン (Pyxis式。WS_EX_ACCEPTFILES を見て窓を列挙する) の
    // 一覧に出ない。シェル方式を併用して一覧に出るようにし、届いたものは
    // OLE ドロップと同じ AcceptDropped へ回す。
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
            if (files.Length > 0) AcceptDropped(files);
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

    void PickFiles()
    {
        if (busy) return;
        using var dlg = new OpenFileDialog
        {
            Title = "動画ファイルを選ぶ",
            Multiselect = true,
            Filter = "動画ファイル|*.mp4;*.mkv;*.webm;*.mov;*.avi;*.flv;*.wmv;*.m4v;*.mpg;*.mpeg;*.ts;*.m2ts;*.mp3;*.m4a;*.info.json|すべてのファイル|*.*",
        };
        if (dlg.ShowDialog(this) == DialogResult.OK)
            SetPending(new List<string>(dlg.FileNames), "対象は選択したファイルです。");
    }

    void PickFolder()
    {
        if (busy) return;
        using var dlg = new FolderBrowserDialog
        {
            Description = "フォルダを選ぶ (直下の動画ファイル全部が対象です)",
            UseDescriptionForTitle = true,
        };
        if (dlg.ShowDialog(this) == DialogResult.OK)
            SetPending(TargetFiles.FromFolder(dlg.SelectedPath), $"対象はこのフォルダです: {dlg.SelectedPath}");
    }

    /// <summary>
    /// 対象を確定し、確認 (対象の説明＋本数＋「実行していいですか」) を出して
    /// 「実行する」が押されるのを待つ。対象が0本ならログにその旨を出すだけ。
    /// </summary>
    void SetPending(List<string> files, string description)
    {
        if (busy) return;
        if (files.Count == 0)
        {
            pendingFiles = null;
            confirmLabel.Text = "";
            runButton.Enabled = false;
            AppendLog("対象の動画ファイルがありませんでした。");
            return;
        }
        pendingFiles = files;
        pendingDescription = description;
        RefreshConfirm();
        if (!runButton.Enabled)
            AppendLog("テキスト作成がオフのため、.info.json は対象になりませんでした。");
    }

    /// <summary>
    /// 保留中の対象とテキスト作成チェックの状態から、確認文 (本数) と実行可否を出し直す。
    /// チェックがオフのときは .info.json が数に入らない (日付書き換えだけの本数になる)。
    /// 対象が保留中でなければ何もしない。チェックを切り替えたときにも呼ばれる。
    /// </summary>
    void RefreshConfirm()
    {
        if (pendingFiles is null) return;
        var sel = TargetSelection.Select(pendingFiles, makeTextCheck.Checked);
        if (sel.Run.Count == 0)
        {
            confirmLabel.Text = "";
            runButton.Enabled = false;
            return;
        }
        confirmLabel.Text = pendingDescription + $"\r\n対象は {sel.Run.Count} 件あります。実行していいですか？";
        runButton.Enabled = true;
    }

    void RunPending()
    {
        if (busy || pendingFiles is null) return;
        var sel = TargetSelection.Select(pendingFiles, makeTextCheck.Checked);
        pendingFiles = null;
        confirmLabel.Text = "";
        runButton.Enabled = false;
        if (sel.Run.Count == 0) return;
        Start(sel, makeTextCheck.Checked);
    }

    void Start(RunTargets sel, bool makeText)
    {
        if (busy) return;
        busy = true;
        pickFiles.Enabled = false;
        pickFolder.Enabled = false;
        makeTextCheck.Enabled = false;
        string ytDlp = Program.YtDlpPath();
        var fetcher = new YtDlpTimestampFetcher(ytDlp);
        var infoFetcher = new YtDlpInfoFetcher(ytDlp);
        // 処理は「現在の日付が新しい順」に行う (未処理のものほど日付が新しいため、
        // 済んだものを後回しにできる)。確認の本数は振り分け時点で確定済みで変わらない。
        var ordered = new RunTargets(RunOrdering.NewestFirst(sel.Run), sel.SkippedInfoJson);
        _ = Task.Run(() => RunAll(ordered, fetcher, infoFetcher, makeText));
    }

    void RunAll(RunTargets sel, ITimestampFetcher fetcher, IVideoInfoFetcher infoFetcher, bool makeText)
    {
        // テキスト作成がオフで外された .info.json は、静かにログだけ出して飛ばす
        foreach (var s in sel.SkippedInfoJson)
            AppendLog($"スキップ: {Path.GetFileName(s)} — テキスト作成がオフのため");
        var files = sel.Run;
        int done = 0, skipped = 0;
        for (int i = 0; i < files.Count; i++)
        {
            string path = files[i];
            string name = Path.GetFileName(path);
            SetProgress($"{i + 1} / {files.Count} 件目を処理中…");
            // .info.json 自体が対象の場合は、日付ではなくテキスト作成だけを行う
            // (ここに来るのはテキスト作成がオンのときだけ)
            if (TargetFiles.IsInfoJson(path))
            {
                LogTextResult(InfoTextWriter.WriteForInfoJson(path), name);
                continue;
            }
            var r = FileProcessor.ProcessOne(path, fetcher);
            if (r.Outcome == ProcessOutcome.Done)
            {
                done++;
                string local = r.UploadUtc!.Value.ToLocalTime().ToString("yyyy/MM/dd HH:mm:ss");
                AppendLog($"済: {name} → {local}");
            }
            else
            {
                skipped++;
                AppendLog($"スキップ: {name} — {r.Reason}");
            }
            // テキスト作成は日付の成否と切り離す (失敗しても日付処理は済んだものとして扱う)。
            // 日付の書き換えが済んだ場合は、適用した投稿日時を渡して .txt の日時もそろえる。
            if (makeText)
                LogTextResult(InfoTextWriter.WriteForVideo(path, infoFetcher,
                    r.Outcome == ProcessOutcome.Done ? r.UploadUtc : null), name);
        }
        SetProgress("");
        AppendLog($"終わりました。処理 {done} 件、スキップ {skipped} 件。");
        BeginInvoke(() =>
        {
            busy = false;
            pickFiles.Enabled = true;
            pickFolder.Enabled = true;
            makeTextCheck.Enabled = true;
        });
    }

    /// <summary>テキスト作成の結果をログに出す。既に同じ内容がある場合は静かに済ませる。</summary>
    void LogTextResult(TextWriteResult r, string sourceName)
    {
        switch (r.Outcome)
        {
            case TextWriteOutcome.Written:
                AppendLog($"テキスト: {Path.GetFileName(r.TxtPath)} を作りました ({sourceName})" +
                          (r.Reason.Length > 0 ? $" — {r.Reason}" : ""));
                break;
            case TextWriteOutcome.Conflict:
                AppendLog($"注意: {Path.GetFileName(r.TxtPath)} — {r.Reason}");
                break;
            case TextWriteOutcome.Failed:
                AppendLog($"テキスト失敗: {sourceName} — {r.Reason}");
                break;
            case TextWriteOutcome.AlreadySame:
                break;
        }
    }

    void AppendLog(string line)
    {
        if (InvokeRequired) { BeginInvoke(() => AppendLog(line)); return; }
        log.AppendText(line + "\r\n");
    }

    void SetProgress(string text)
    {
        if (InvokeRequired) { BeginInvoke(() => SetProgress(text)); return; }
        progress.Text = text;
    }
}
