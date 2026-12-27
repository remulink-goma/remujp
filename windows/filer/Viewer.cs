namespace REMUJP;

/// <summary>
/// テキスト表示。別exeは増やさず、同じREMUJP.exeを --view で別プロセスに
/// 開く。昔の付属ビューアーが別実行ファイルだったのと同じ分け方で、
/// 大きいテキストで重くなっても、表示で何かあっても本体は巻き込まれず、
/// 本体は表示中もそのまま使える。設定は本体と同じものを読むだけで、
/// ビューアー独自の設定ファイルは持たない（窓の表示位置だけは、
/// 全部の窓で覚える原則に合わせ、本体と同じ window-*.txt の流儀で
/// REMUJP_config へ残す）。エディターも本体の
/// Shift+Enterと同じ判定（FilerConfig.DecideOpen）を通る。
///
/// 入れたのは日常のテキスト表示に要る分だけ。折り返しは設定の既定＋Rでその場だけ切替、
/// 下のバーの「テキスト表示」ボタン（Sキーでも）ではビューアー専用の
/// 小さい設定（フォント名・大きさ・折り返し）を開き、本体と同じ
/// display.txtへ残す（同じ項目を本体の設定からも触れる）。
/// Return／Esc／Qで即閉じる、Shift+Returnでエディター、検索と次／前、
/// 行ジャンプ、選択してコピー（表示部品の標準）。画像・書庫・バイナリ、
/// 行番号の常時表示、タブ幅の設定、複数ファイルの行き来は入れない。
/// 画像は本人が関連付けで選んだ外部アプリの仕事で、ここへは来ない。
/// </summary>
internal static class Viewer
{
    /// <summary>本体側。同じexeを別プロセスで開くだけで、待たない。</summary>
    public static void Launch(string path, string folder)
    {
        var exe = Environment.ProcessPath ?? Application.ExecutablePath;
        var start = new System.Diagnostics.ProcessStartInfo(exe)
        {
            UseShellExecute = false,
        };
        // 本体が --language で開かれていても言葉がずれないよう渡す。
        // パスは引数リストで渡すので、空白や引用符で割れない。
        start.ArgumentList.Add("--language=" + L.CurrentCode);
        start.ArgumentList.Add(ViewerText.ViewArgument);
        start.ArgumentList.Add(path);
        try
        {
            if (Directory.Exists(folder)) start.WorkingDirectory = folder;
        }
        catch { }
        System.Diagnostics.Process.Start(start);
    }

    /// <summary>ビューアーのプロセス側。設定も履歴も書かない
    /// （窓の表示位置だけは WindowMemory が残す）。</summary>
    public static void Run(FilerConfig config, string path)
    {
        ViewerContent content;
        try { content = ViewerText.Read(path); }
        catch (Exception ex)
        {
            MessageBox.Show(FilerCore.ShortError(ex), "REMUJP",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (content.Binary || content.Text is null)
        {
            MessageBox.Show(L.T("binaryNotShown"), "REMUJP",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var text = content.Text;
        if (content.Truncated)
            text += "\r\n\r\n" + L.F("viewerFirstOnly",
                ViewerText.LimitBytes / (1024 * 1024));

        using var form = new Form
        {
            Text = Path.GetFileName(path),
            BackColor = Theme.Back,
            ForeColor = Theme.Fore,
            Font = Theme.Mono(11f),
            Width = 980,
            Height = 700,
            StartPosition = FormStartPosition.CenterScreen,
            KeyPreview = true,
            ImeMode = ImeMode.Disable,
        };
        Theme.ApplyLanguage(form);
        Theme.ApplyIcon(form);
        // 窓の場所だけは本体と同じ流儀で覚える（全部の窓の原則）。
        WindowMemory.Attach(form, "window-viewer.txt", rememberSize: true);

        var bar = new Panel
        {
            Dock = DockStyle.Bottom, Height = 30, BackColor = Theme.BarBack,
        };
        var status = new Label
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.BarBack, ForeColor = Theme.Gray,
            Padding = new Padding(10, 6, 10, 0), AutoEllipsis = true,
        };
        // 設定の入口はキー（S）だけだと画面のどこにも残らず「無い」と
        // 見える。バーの右端にボタンとして置き、押せばSと同じ
        // ビューアー専用の小さい設定が開く。
        var settingsButton = new Button
        {
            Text = L.T("settingsViewer"), Dock = DockStyle.Right,
            Width = Theme.ButtonWidth(L.T("settingsViewer"), 96),
            BackColor = Theme.BarBack, ForeColor = Theme.Fore,
            FlatStyle = FlatStyle.Flat, Font = Theme.Mono(11f),
            TabStop = false,
        };
        bar.Controls.Add(status);
        bar.Controls.Add(settingsButton);
        void ShowStatus(string? extra = null) => status.Text =
            (extra is null ? "" : extra + "    ") +
            content.EncodingName + "    " + L.T("viewerKeys");
        ShowStatus();

        var box = new TextBox
        {
            Dock = DockStyle.Fill, Multiline = true, ReadOnly = true,
            ScrollBars = ScrollBars.Both,
            // 折り返しは設定（既定オン）で決まる。Rでその場だけ
            // 切り替えられ、切ると1行に戻って横スクロールできる。
            WordWrap = config.Display.ViewerWrap,
            MaxLength = 0, HideSelection = false,
            BackColor = Theme.Back, ForeColor = Theme.Fore,
            BorderStyle = BorderStyle.None,
            Font = ViewerFont(config.Display),
            ImeMode = ImeMode.Disable,
            Text = text,
        };
        form.Controls.Add(box);
        form.Controls.Add(bar);

        var query = "";
        void Go(int at, int length)
        {
            box.Select(Math.Clamp(at, 0, box.TextLength),
                Math.Clamp(length, 0, Math.Max(0, box.TextLength - at)));
            box.ScrollToCaret();
        }
        void Find(bool forward, int from)
        {
            if (query.Length == 0) return;
            var at = ViewerText.Find(box.Text, query, from, forward);
            if (at < 0) { ShowStatus(L.F("viewerNotFound", query)); return; }
            ShowStatus();
            Go(at, query.Length);
        }
        void Search()
        {
            var input = TextPrompt.Show(form, L.T("search"),
                L.T("viewerSearchLabel"), query);
            if (string.IsNullOrEmpty(input)) return;
            query = input;
            Find(true, box.SelectionStart);
        }
        void GoLine()
        {
            var input = TextPrompt.Show(form, L.T("jump"),
                L.T("viewerLineLabel"), "");
            if (int.TryParse(input?.Trim(), out var line))
                Go(ViewerText.LineStart(box.Text, line), 0);
        }
        void ToggleWrap()
        {
            var at = box.SelectionStart;
            var length = box.SelectionLength;
            box.WordWrap = !box.WordWrap;
            Go(at, length); // 切替で読んでいた所を見失わない
        }
        void OpenSettings()
        {
            if (!ViewerSettingsDialog.Show(form, config.Display)) return;
            // 決めた瞬間に今の表示へ反映する。
            var oldFont = box.Font;
            box.Font = ViewerFont(config.Display);
            oldFont.Dispose();
            if (box.WordWrap != config.Display.ViewerWrap)
            {
                var at = box.SelectionStart;
                var length = box.SelectionLength;
                box.WordWrap = config.Display.ViewerWrap;
                Go(at, length);
            }
            // 保存先は本体と同じdisplay.txt。ただし丸ごと書き直すと、
            // ビューアーを開いた後に本体で変えた並び等を古い値へ
            // 戻してしまう。今のファイルへ3項目だけを移して残す。
            // 書けなければ理由だけ下に出し、表示は続ける。
            try
            {
                var displayPath = ConfigFiles.PathFor(
                    AppContext.BaseDirectory, "display.txt");
                var fresh = File.Exists(displayPath)
                    ? DisplaySettings.Parse(FilerConfig.ReadText(displayPath))
                    : config.Display;
                fresh.ViewerFont = config.Display.ViewerFont;
                fresh.ViewerFontSize = config.Display.ViewerFontSize;
                fresh.ViewerWrap = config.Display.ViewerWrap;
                fresh.Save(displayPath);
            }
            catch (Exception ex) { ShowStatus(FilerCore.ShortError(ex)); }
        }
        settingsButton.Click += (_, _) =>
        {
            OpenSettings();
            box.Focus(); // 閉じた後はキー操作の受け先を表示へ戻す
        };

        form.KeyDown += (_, e) =>
        {
            void Done() { e.Handled = true; e.SuppressKeyPress = true; }
            if (e.Alt) return;
            if (e.KeyCode == Keys.Escape) { Done(); form.Close(); return; }
            if (e.KeyCode == Keys.Enter)
            {
                Done();
                // Shift+Returnはエディターへ渡して閉じる。開けなかった
                // 時だけ、理由を下に出して表示に残る。
                if (!e.Shift) form.Close();
                else if (OpenEditor(config, path, out var error)) form.Close();
                else ShowStatus(error);
                return;
            }
            if (e.KeyCode == Keys.F3)
            {
                Done();
                Find(!e.Shift, e.Shift ? box.SelectionStart
                    : box.SelectionStart + 1);
                return;
            }
            if (e.Control)
            {
                // Ctrl+C／A／Home／End等は表示部品の標準に任せる。
                if (e.KeyCode == Keys.F) { Done(); Search(); }
                else if (e.KeyCode == Keys.G) { Done(); GoLine(); }
                return;
            }
            switch (e.KeyCode)
            {
                case Keys.Q: Done(); form.Close(); break;
                case Keys.R: Done(); ToggleWrap(); break;
                case Keys.S: Done(); OpenSettings(); break;
                case Keys.F: Done(); Search(); break;
                case Keys.G: Done(); GoLine(); break;
                case Keys.N:
                    Done();
                    Find(!e.Shift, e.Shift ? box.SelectionStart
                        : box.SelectionStart + 1);
                    break;
            }
        };
        form.Shown += (_, _) => { box.Focus(); Go(0, 0); };
        Application.Run(form);
    }

    /// <summary>
    /// 指定のフォント。空、またはそのPCに無い名前なら言語ごとの既定へ
    /// 落とす（Theme.Monoと同じ見分け方。Windowsは無い名前でも別の
    /// フォントを黙って返すので、返ってきた名前で確かめる）。
    /// </summary>
    private static Font ViewerFont(DisplaySettings settings)
    {
        var size = (float)Math.Clamp(settings.ViewerFontSize, 6, 48);
        var name = settings.ViewerFont.Trim();
        if (name.Length > 0)
        {
            try
            {
                var font = new Font(name, size);
                if (string.Equals(font.Name, name,
                        StringComparison.OrdinalIgnoreCase))
                    return font;
                font.Dispose();
            }
            catch { }
        }
        return Theme.Mono(size);
    }

    /// <summary>
    /// 本体のShift+Enterと同じ経路。判定はDecideOpen 1か所で、個別指定や
    /// * の指定があればそれ、無ければ（@view等の内蔵指定でも）本体設定の
    /// エディター。ビューアー側に別のエディター設定は作らない。
    /// 行番号は渡さない（本体のShift+Enterも渡しておらず、置換記号を
    /// ここで発明しない）。
    /// </summary>
    private static bool OpenEditor(FilerConfig config, string path,
        out string? error)
    {
        error = null;
        var folder = Directory.Exists(Environment.CurrentDirectory)
            ? Environment.CurrentDirectory
            : Path.GetDirectoryName(path) ?? "";
        try
        {
            var decision = config.DecideOpen(Path.GetFileName(path),
                "ShiftEnter", windowsHasAssociation: true);
            if (decision.Assoc is { } assoc &&
                decision.Route is OpenRoute.SpecificAssoc
                    or OpenRoute.FallbackAssoc)
            {
                if (assoc.Command is "$C" or "$F")
                    FileOps.OpenWithWindows(path, folder);
                else
                {
                    var command = FileOps.Expand(assoc.Command, path, folder,
                        config.ZeroDir);
                    var args = string.IsNullOrWhiteSpace(assoc.Args)
                        ? FileOps.Quote(path)
                        : FileOps.Expand(assoc.Args!, path, folder,
                            config.ZeroDir);
                    FileOps.Start(command, args, folder);
                }
            }
            else
                FileOps.Start(config.Editor, FileOps.Quote(path), folder);
            return true;
        }
        catch (Exception ex)
        {
            error = FilerCore.ShortError(ex);
            return false;
        }
    }
}
