namespace REMUJP;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        // 常時出ている道具なので、想定外の例外でも本体は落とさない。
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) =>
        {
            try
            {
                MessageBox.Show(L.F("unexpectedError", e.Exception.Message),
                    "REMUJP", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            catch { }
        };
        TaskScheduler.UnobservedTaskException += (_, e) => e.SetObserved();

        ApplicationConfiguration.Initialize();

        var baseDir = AppContext.BaseDirectory;
        // 設定と状態は exeの隣の REMUJP_config にまとめる。無ければ作り、
        // 旧置き場所（exeの隣に直接）のREMUJP自身のものだけを写す。
        // 書けない場所でも起動は止めない（ConfigFiles.Prepare）。
        // テキスト表示の別プロセスは設定を読むだけ。下ごしらえも
        // フォルダの記録もしないので、本体の状態を触らない。
        var viewMode = args.Contains(ViewerText.ViewArgument);
        if (!viewMode) ConfigFiles.Prepare(baseDir);
        // --language=de / --language de、環境変数、filer.txt の順で明示指定。
        // 無ければWindowsの表示言語、対応がなければ英語。
        string? requested = null;
        string? viewPath = null;
        var rest = new List<string>();
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i].StartsWith("--language=", StringComparison.OrdinalIgnoreCase))
                requested = args[i]["--language=".Length..];
            else if (string.Equals(args[i], "--language", StringComparison.OrdinalIgnoreCase) &&
                     i + 1 < args.Length)
                requested = args[++i];
            else if (args[i] == ViewerText.ViewArgument && i + 1 < args.Length)
                viewPath = args[++i]; // 次の1つはパスそのもの
            else rest.Add(args[i]);
        }
        requested ??= Environment.GetEnvironmentVariable("REMUJP_LANGUAGE");
        requested ??= FilerConfig.PeekLanguage(baseDir);
        L.Initialize(requested,
            System.Globalization.CultureInfo.CurrentUICulture.Name);
        var config = FilerConfig.Load(baseDir);
        if (viewMode)
        {
            if (!string.IsNullOrEmpty(viewPath)) Viewer.Run(config, viewPath);
            return;
        }
        // 明示された引数が先。普段は前回閉じたフォルダで、その記録が
        // 無い・開けない時だけ設定した開始フォルダ、最後にユーザー
        // フォルダ。開けない候補は次の候補へ落とし、理由を下の行に
        // 残す。UNCの確認には短い上限があるので、応答しない相手で
        // 起動が止まることはない。前回のパスは表示していた実物なので、
        // 環境変数としてほどいたりせず、そのまま確かめる。
        var choice = StartFolder.ChooseStartup(
            StartFolder.Normalize(
                rest.FirstOrDefault(a => !string.IsNullOrWhiteSpace(a)),
                Environment.CurrentDirectory),
            config.LastPath,
            StartFolder.Normalize(config.StartPath, baseDir),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

        // 窓の位置と大きさを覚えるのはこの主窓だけ。フォルダの記録は
        // どの窓も閉じた時に残し、最後に閉じた窓が次回に残る。
        new MainForm(config, baseDir, choice.Path, rememberWindow: true,
            startNotice: choice.Rejected is { } rejected
                ? L.F(choice.RejectedSource == StartFolder.Source.Last
                    ? "lastFolderFailed" : "startFolderFailed", rejected)
                : null).Show();
        Application.Run();
    }
}
