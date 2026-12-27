using System.Collections.Specialized;

namespace REMUJP;

/// <summary>
/// 一覧の描画だけをする部品。表示する配列は外から渡された不変のものだけで、
/// 自分でファイルを読んだり並べ替えたりしない。
/// 仮想ListViewのように「件数と中身がずれる」状態を作らないための自前描画。
///
/// 列幅の自動調整（内容に合わせる）が入っていれば複数列。列幅は列ごとに、その列で
/// 実際に必要な名前の幅（字数上限で切った後の実測最大。長いものが
/// 1件だけでも無視しない）で決まり、容量欄の幅も列ごとに、その列の
/// 最長の容量で決まる（容量だけが桁数の変わる欄。日付・時刻・属性
/// は桁が固定なので設定の幅のまま）。
/// 窓幅へ引き伸ばさないので、
/// 短い名前の列では空白ではなく次列が寄って出る。次列は途中まで
/// でも描いて窓端で切り、横バーはピクセル単位で送れるので、窓より
/// 広い列でも名前は最後まで出て、詳細にも届く。計算そのものは
/// ListLayout（画面なしでテストできる形）。
///
/// 自動調整を切った時と設定窓の見本は、従来の1列（名前が残り全部）。
/// 見本は列の入／切と幅が読めることが役目なので、複数列にしない。
/// </summary>
internal sealed class FileListControl : Control
{
    private const int IconX = 26;
    private const int ColumnGap = 16;

    private DisplayState _state = new(Array.Empty<FileEntry>(), -1, new HashSet<string>());
    private int _top;      // 1列表示の先頭項目
    private int _scrollX;  // 複数列の横スクロール（ピクセル）
    private DisplaySettings _settings = new();
    // 横バーは自前描画（v0.1.72）。標準のスクロールバーは白地に灰色で
    // 黒い画面では今どこにいるか分かりにくい、と本人の指摘があった。
    private ListLayout? _barLayout; // バーが必要な時のレイアウト
    private bool _barDrag;
    private int _barGrab;           // つまみの中で掴んだ位置（左端からの差）

    public DisplaySettings Settings
    {
        get => _settings;
        set
        {
            _settings = value;
            // 一覧の文字の大きさは設定から。行の高さはフォントの
            // 高さから決まる（RowHeight）ので、大きくしても行間や
            // 列の組み方は崩れない。フォント名は従来の等幅のまま。
            var size = (float)Math.Clamp(value.FontSize, 8, 32);
            if (Math.Abs(Font.Size - size) > 0.01f)
            {
                var old = Font;
                Font = Theme.Mono(size);
                old.Dispose();
            }
            // 設定が変われば列幅も変わる。前回見せた位置の記録は
            // 捨てて、カーソルの列から見せ直す。
            _shownItems = null;
            _shownCursor = -1;
            EnsureCursorVisible();
            Invalidate();
        }
    }

    /// <summary>設定窓の見本だけ。列設定が読めるよう従来の1列に固定する。</summary>
    public bool SingleColumnOnly { get; set; }

    /// <summary>主画面だけ。行き先ピッカーでは移動操作を増やさない。</summary>
    public bool EnableFileDrag { get; set; }

    /// <summary>主画面だけ。行き先ピッカーでは右クリックメニューも出さない。</summary>
    public bool EnableContextMenu { get; set; }
    private Point? _dragStart;
    private int _dragIndex = -1;
    private int _rightIndex = -1;
    private bool _holdScroll;
    // 前回カーソルを見せた時の一覧と位置。カーソルが別の列へ
    // 移ったかどうかを判定する（EnsureCursorVisible）。
    private object? _shownItems;
    private int _shownCursor = -1;

    public event Action<int>? ItemClicked;
    public event Action<int>? ItemDoubleClicked;

    /// <summary>行（空き場所は -1）と、画面上の位置。</summary>
    public event Action<int, Point>? ContextMenuRequested;

    public FileListControl()
    {
        BackColor = Theme.Back;
        ForeColor = Theme.Fore;
        Font = Theme.Mono(12f);
        DoubleBuffered = true;
        TabStop = true;
        // 横バーは下端に自前で描く。列吸着ではなくピクセル単位で
        // 送れるので、窓より広い列の詳細にも届く。送るだけでは
        // カーソルを動かさない。
        // 固有アイコンが裏で届いたら描き直す（Zeroと同じ置き換わり）。
        ShellIcons.IconReady += OnIconReady;
    }

    private void OnIconReady()
    {
        if (IsDisposed || !IsHandleCreated) return;
        try { BeginInvoke(new Action(Invalidate)); } catch { }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) ShellIcons.IconReady -= OnIconReady;
        base.Dispose(disposing);
    }

    public DisplayState State
    {
        get => _state;
        set
        {
            _state = value;
            EnsureCursorVisible();
            Invalidate();
        }
    }

    private bool _searchMode;

    /// <summary>
    /// インクリメンタルサーチ中か。モード中はカーソル行を面で塗らず
    /// 下線で示す（Zeroの手つき）。普段と違うモードに入っていることが
    /// 選択の見た目そのもので分かるようにするため。
    /// </summary>
    public bool SearchMode
    {
        get => _searchMode;
        set
        {
            if (_searchMode == value) return;
            _searchMode = value;
            Invalidate();
        }
    }

    private string _searchText = "";

    /// <summary>
    /// インクリメンタルサーチの入力（画面側がモードに合わせて入れる）。
    /// カーソル行の名前で、入力と一致する先頭部分を反転して見せる。
    /// 空なら何もしない。
    /// </summary>
    public string SearchText
    {
        get => _searchText;
        set
        {
            if (_searchText == value) return;
            _searchText = value;
            Invalidate();
        }
    }

    private int RowHeight => Math.Max(18, Font.Height + 3);
    private int NameX => IconX + Math.Max(24, RowHeight);
    private int VisibleRows => Math.Max(1, ClientSize.Height / RowHeight);
    private bool SingleColumn => SingleColumnOnly || !_settings.AutoAdjust;

    // ---------- 列幅の実測（一覧が変わった時に1回だけ） ----------

    private sealed record Metrics(IReadOnlyList<int> ItemNameWidths,
        int ExtensionWidth, IReadOnlyList<DisplayColumn> Columns,
        IReadOnlyList<int>? ItemSizeWidths, int FixedDetails);

    private object? _cachedItems;
    private string _cachedKey = "";
    private Metrics? _cachedMetrics;

    private Metrics GetMetrics(Graphics? paintGraphics = null)
    {
        var columns = _settings.Columns();
        // カーソル移動では Items の参照が同じなので、参照と、幅に
        // 効く設定とフォントの指紋でキャッシュできる。描画のたびに
        // 全件の名前を測り直さない。
        var key = string.Join("|", SingleColumnOnly, _settings.AutoAdjust,
            _settings.SeparateExtension, _settings.NameMax,
            _settings.ExtensionMax, _settings.ExtensionWidth, NameX,
            Font.Name, Font.Size, Font.Style, Font.Unit,
            string.Join(",", columns.Select(x => x.Id + ":" + x.Width)));
        if (_cachedMetrics is { } cached &&
            ReferenceEquals(_cachedItems, _state.Items) && _cachedKey == key)
            return cached;

        var itemNames = new List<int>();
        var extensionW = 0;
        IReadOnlyList<int>? itemSizes = null;
        // 容量以外の詳細欄は桁が固定なので、設定の幅の合計のまま。
        // 自動調整で容量欄がある時だけ、容量分を除いて列ごとに測る。
        var fixedDetails = columns.Sum(x => x.Width);
        if (_settings.AutoAdjust)
        {
            // DPIでずれないよう Graphics 付きで測る。字数上限
            // （name_max）で切った後の表示文字列が対象で、上限
            // そのものは無効化しない。外れ値除去もしない。
            // 列幅は列ごとに決まるので、名前は項目ごとの実測を
            // そのまま渡し、最大を取るのは ListLayout の列の中。
            using var own = paintGraphics is null ? CreateGraphics() : null;
            var g = paintGraphics ?? own!;
            int Measure(string text) => text.Length == 0 ? 0 :
                TextRenderer.MeasureText(g, text, Font, Size.Empty,
                    TextFormatFlags.Left | TextFormatFlags.NoPrefix).Width;
            var extensions = new List<int>(_state.Items.Count);
            foreach (var item in _state.Items)
            {
                var (name, extension) = _settings.NameParts(item);
                itemNames.Add(Measure(name));
                extensions.Add(Measure(extension));
            }
            if (_settings.SeparateExtension)
                extensionW = Math.Clamp(
                    ListLayout.RequiredWidth(extensions, padding: 14), 54, 180);
            // 容量だけは桁数が大きく変わる欄なので、名前と同じく
            // 項目ごとに実測して渡し、列の中で最長に合わせて列
            // ごとに決める（計算は ListLayout）。日付・時刻・属性
            // は桁が固定なので、設定の幅のまま計算しない。
            if (columns.FirstOrDefault(x => x.Id == "size") is { } sizeColumn)
            {
                var sizes = new List<int>(_state.Items.Count);
                foreach (var item in _state.Items)
                    sizes.Add(Measure(sizeColumn.Text(item)));
                itemSizes = sizes;
                fixedDetails -= sizeColumn.Width;
            }
        }
        else if (_settings.SeparateExtension)
        {
            extensionW = _settings.ExtensionWidth;
        }

        var metrics = new Metrics(itemNames, extensionW, columns,
            itemSizes, fixedDetails);
        _cachedItems = _state.Items;
        _cachedKey = key;
        _cachedMetrics = metrics;
        return metrics;
    }

    private ListLayout? _cachedLayout;
    private Metrics? _cachedLayoutMetrics;
    private int _cachedLayoutWidth;
    private int _cachedLayoutHeight;
    private int _cachedLayoutRowHeight;
    private int _cachedLayoutBarHeight;

    private ListLayout CurrentLayout(Graphics? g = null)
    {
        var metrics = GetMetrics(g);
        // レイアウトは項目の実測と窓の大きさとフォントだけで決まる。
        // マークやカーソルだけの変更では実測の参照が変わらないので、
        // 計算済みを使い回す。打鍵ごとに全項目を走査して列を作り
        // 直すと、キーリピートの連続マークが追いつかなくなる。
        var barHeight = SystemInformation.HorizontalScrollBarHeight;
        if (_cachedLayout is { } cached &&
            ReferenceEquals(_cachedLayoutMetrics, metrics) &&
            _cachedLayoutWidth == ClientSize.Width &&
            _cachedLayoutHeight == ClientSize.Height &&
            _cachedLayoutRowHeight == RowHeight &&
            _cachedLayoutBarHeight == barHeight)
            return cached;
        var layout = ListLayout.Compute(
            ClientSize.Width, ClientSize.Height, RowHeight,
            barHeight,
            metrics.ItemNameWidths, NameX, metrics.ExtensionWidth,
            metrics.FixedDetails, metrics.ItemSizeWidths, ColumnGap);
        _cachedLayout = layout;
        _cachedLayoutMetrics = metrics;
        _cachedLayoutWidth = ClientSize.Width;
        _cachedLayoutHeight = ClientSize.Height;
        _cachedLayoutRowHeight = RowHeight;
        _cachedLayoutBarHeight = barHeight;
        return layout;
    }

    private void UpdateScrollBar(ListLayout? layout)
    {
        // バーの要否と位置は描画側（OnPaint）がレイアウトから決める。
        // ここではマウスの当たり判定用に、最新のレイアウトを覚えるだけ。
        _barLayout = layout is { NeedsScrollBar: true } ? layout : null;
        if (_barLayout is not null) _scrollX = _barLayout.ClampScroll(_scrollX);
    }

    private int BarHeight => SystemInformation.HorizontalScrollBarHeight;

    private Rectangle BarStrip => new(0,
        Math.Max(0, ClientSize.Height - BarHeight), ClientSize.Width, BarHeight);

    /// <summary>バーの溝。両端に少し余白を取り、帯の中で上下中央。</summary>
    private Rectangle BarTrack
    {
        get
        {
            var strip = BarStrip;
            var h = Math.Max(6, strip.Height - 8);
            return new Rectangle(4, strip.Y + (strip.Height - h) / 2,
                Math.Max(0, strip.Width - 8), h);
        }
    }

    /// <summary>つまみ。今見えている割合がそのまま幅になり、位置が進み具合。</summary>
    private Rectangle ThumbRect(ListLayout layout)
    {
        var track = BarTrack;
        var total = Math.Max(1L, layout.ContentWidth);
        var w = (int)Math.Clamp(track.Width * (double)ClientSize.Width / total,
            Math.Min(48, track.Width), track.Width);
        var travel = Math.Max(0, track.Width - w);
        var x = track.X + (layout.MaxScroll > 0
            ? (int)(travel * (double)layout.ClampScroll(_scrollX) / layout.MaxScroll)
            : 0);
        return new Rectangle(x, track.Y, w, track.Height);
    }

    private void DrawScrollBar(Graphics g, ListLayout layout)
    {
        var strip = BarStrip;
        using (var stripBrush = new SolidBrush(Theme.BarBack))
            g.FillRectangle(stripBrush, strip);
        var track = BarTrack;
        using (var trackBrush = new SolidBrush(Theme.Back))
            g.FillRectangle(trackBrush, track);
        using (var pen = new Pen(MenuTheme.Separator))
            g.DrawRectangle(pen, track.X, track.Y, track.Width - 1, track.Height - 1);
        // つまみはシアンの暗めで塗る。色の経緯: v0.1.72水色（明るい）
        // → v0.1.74黄色 → v0.1.75金色と試した末、本人の結論は
        // 「黄色じゃなくてシアンの暗め」（2026-12-20 15:12）。
        // 白地に灰色の標準バーと違い、位置と割合が一目で分かる。
        using var thumbBrush = new SolidBrush(Color.FromArgb(0, 148, 158));
        g.FillRectangle(thumbBrush, ThumbRect(layout));
    }

    private bool InBar(Point p) =>
        _barLayout is not null && BarStrip.Contains(p);

    public void EnsureCursorVisible()
    {
        if (_state.Items.Count == 0)
        {
            _top = 0;
            _scrollX = 0;
            _shownItems = _state.Items;
            _shownCursor = -1;
            UpdateScrollBar(null);
            return;
        }
        if (SingleColumn)
        {
            _scrollX = 0;
            UpdateScrollBar(null);
            _shownItems = _state.Items;
            _shownCursor = _state.Cursor;
            if (_state.Cursor < 0) { _top = 0; return; }
            if (_state.Cursor < _top) _top = _state.Cursor;
            else if (_state.Cursor >= _top + VisibleRows)
                _top = _state.Cursor - VisibleRows + 1;
            _top = Math.Clamp(_top, 0, Math.Max(0, _state.Items.Count - 1));
            return;
        }
        var layout = CurrentLayout();
        // マウスで押した項目は既に見えている。途中列を押した瞬間に
        // 画面をずらすと、離した場所や二度押しが別項目になってしまう。
        if (_holdScroll)
        {
            _scrollX = layout.ClampScroll(_scrollX);
        }
        else if (_state.Cursor >= 0 && CursorColumnChanged(layout) &&
            layout.PitchAt(layout.ColumnOf(_state.Cursor)) > ClientSize.Width)
        {
            // 窓より広い列へカーソルが移ったら、その列の左端を
            // 窓の左端に合わせ、名前の頭から見えるようにする。
            // ScrollToShow の広い列の分岐は「列が窓に少しでも
            // 掛かっていれば手動位置のまま」なので、前の列の
            // 詳細側を見ていた位置から移ると、列は掛かって
            // いても名前が画面の外に残り、選択が見えなくなる
            // （2026-12-20 実機報告: 41thフォルダーで矢印・
            // PgUp で前のページに戻れない）。同じ列の中の
            // 移動では従来どおり手動位置を壊さない。
            _scrollX = layout.ClampScroll((int)Math.Min(
                layout.ColumnStart(layout.ColumnOf(_state.Cursor)),
                int.MaxValue));
        }
        else
        {
            _scrollX = layout.ScrollToShow(_state.Cursor, _scrollX);
        }
        _holdScroll = false;
        _shownItems = _state.Items;
        _shownCursor = _state.Cursor;
        UpdateScrollBar(layout);
    }

    /// <summary>一覧が替わったか、カーソルが別の列へ移ったか。</summary>
    private bool CursorColumnChanged(ListLayout layout)
    {
        if (!ReferenceEquals(_shownItems, _state.Items)) return true;
        if (_shownCursor < 0 || _state.Cursor < 0) return true;
        return layout.ColumnOf(_shownCursor) != layout.ColumnOf(_state.Cursor);
    }

    /// <summary>←→の1列分。1列表示では従来どおり1ページ分。</summary>
    public int ColumnStep =>
        SingleColumn || _state.Items.Count == 0 ? VisibleRows : CurrentLayout().Rows;

    /// <summary>PgUp／PgDn。途中列を含めず完全に収まる列数分（最低1列）。</summary>
    public int PageSize =>
        SingleColumn || _state.Items.Count == 0 ? VisibleRows : CurrentLayout().PageItems;

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        EnsureCursorVisible(); // リサイズで再計算し、カーソルを見える所へ
        Invalidate();
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        EnsureCursorVisible();
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.Clear(Theme.Back);

        if (_state.Items.Count == 0)
        {
            TextRenderer.DrawText(g, L.T("emptyList"), Font,
                new Point(16, 10), Theme.Gray);
            return;
        }

        var metrics = GetMetrics(g);
        if (SingleColumn)
        {
            // 従来の1列。名前が残りを全部使い、選んだ列は右側に並ぶ。
            // 設定窓の見本もこの部品そのものなので、見本と本物で
            // 列の計算がずれない。
            var nameW = _settings.NameWidth(ClientSize.Width, NameX,
                metrics.ExtensionWidth);
            for (var row = 0; row < VisibleRows; row++)
            {
                var i = _top + row;
                if (i >= _state.Items.Count) break;
                DrawItem(g, i, 0, row * RowHeight, nameW, metrics,
                    ClientSize.Width, ellipsis: true, sizeWidth: null);
            }
            return;
        }

        var layout = CurrentLayout(g);
        _scrollX = layout.ClampScroll(_scrollX);
        var (first, last) = layout.VisibleColumns(_scrollX);
        for (var column = first; column <= last; column++)
        {
            // 途中までしか見えない列も描き、窓端のクリップに任せる。
            var baseX = layout.ColumnX(column, _scrollX);
            for (var row = 0; row < layout.Rows; row++)
            {
                var i = column * layout.Rows + row;
                if (i >= _state.Items.Count) break;
                DrawItem(g, i, baseX, row * RowHeight,
                    layout.NameWidthAt(column), metrics,
                    layout.PitchAt(column), ellipsis: false,
                    sizeWidth: metrics.ItemSizeWidths is null
                        ? null : layout.SizeWidthAt(column));
            }
        }
        _barLayout = layout.NeedsScrollBar ? layout : null;
        if (layout.NeedsScrollBar) DrawScrollBar(g, layout);
    }

    private void DrawItem(Graphics g, int i, int baseX, int y, int nameW,
        Metrics metrics, int cursorWidth, bool ellipsis, int? sizeWidth)
    {
        var item = _state.Items[i];
        // カーソルの面と検索の下線は、Zero実機の実測どおりアイコンの
        // 位置から始める。左端のマークの帯は塗らずに残し、マークの
        // 「＞」はカーソル行でも常に黄色で見えるようにする。
        // 色は固定ではなく、その項目の種類の色（フォルダはシアン、
        // プログラムは黄色、通常ファイルは白、書庫は薄い青紫）で、
        // 文字は黒。Zeroで拡張子ごとに確かめた挙動。
        if (i == _state.Cursor && !_searchMode)
        {
            using var brush = new SolidBrush(_settings.ColorOf(item));
            g.FillRectangle(brush, new Rectangle(baseX + IconX, y,
                cursorWidth - IconX, RowHeight));
        }
        else if (i == _state.Cursor)
        {
            // 検索中はZero実機の実測どおり、行の下端に1ピクセルの
            // 線を引く（面は塗らない）。線の色も項目の種類の色。
            // 一致部分の反転と合わせて「普段と違うモード」と分かる。
            using var brush = new SolidBrush(_settings.ColorOf(item));
            g.FillRectangle(brush, new Rectangle(baseX + IconX,
                y + RowHeight - 1, cursorWidth - IconX, 1));
        }
        if (_state.Marks.Contains(item.FullPath))
            TextRenderer.DrawText(g, "＞", Font, new Point(baseX + 2, y + 1),
                Theme.Mark);
        if (ShellIcons.Of(item) is { } icon)
        {
            var side = Math.Min(icon.Width, RowHeight - 2);
            try
            {
                g.DrawImage(icon, new Rectangle(
                    baseX + IconX, y + (RowHeight - side) / 2, side, side));
            }
            catch { }
        }

        var color = _settings.ColorOf(item);
        // カーソル行はZeroと同じく、シアンの地に黒文字で描く。
        if (i == _state.Cursor && !_searchMode) color = Theme.CursorFore;
        var (name, extension) = _settings.NameParts(item);
        // 複数列では名前の実測で列幅を決めてあるので、省略記号で
        // 切らない（字数上限で切った後の名前が最後まで出る）。
        var nameFlags = TextFormatFlags.Left | TextFormatFlags.NoPrefix |
            (ellipsis ? TextFormatFlags.EndEllipsis : 0);
        TextRenderer.DrawText(g, name, Font,
            new Rectangle(baseX + NameX, y + 1, nameW, RowHeight), color, nameFlags);
        var x = baseX + NameX + nameW;
        var extensionX = x;
        if (metrics.ExtensionWidth > 0)
        {
            TextRenderer.DrawText(g, extension, Font,
                new Rectangle(x, y + 1, metrics.ExtensionWidth, RowHeight), color,
                TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            x += metrics.ExtensionWidth;
        }
        // インクリメンタルサーチのヒットは、Zeroと同じく名前の
        // 一致部分だけを反転して見せる。対象はカーソル行だけ。
        if (i == _state.Cursor && _searchText.Length > 0)
        {
            var (nameChars, extensionChars) =
                _settings.SearchHighlight(item, _searchText);
            if (nameChars > 0)
                DrawSearchMatch(g, name[..nameChars],
                    baseX + NameX, y, nameW, color);
            if (extensionChars > 0)
                DrawSearchMatch(g, extension[..extensionChars],
                    extensionX, y, metrics.ExtensionWidth, color);
        }
        foreach (var column in metrics.Columns)
        {
            // 容量欄だけは列ごとに決めた幅（複数列の時）。他は設定の幅。
            var width = column.Id == "size" && sizeWidth is { } sw
                ? sw : column.Width;
            TextRenderer.DrawText(g, column.Text(item), Font,
                new Rectangle(x, y + 1, width, RowHeight), color,
                (column.Right ? TextFormatFlags.Right : TextFormatFlags.Left) |
                TextFormatFlags.NoPrefix);
            x += width;
        }
    }

    /// <summary>
    /// 検索の一致部分の反転。Zero実機の実測どおり、地はその項目の
    /// 種類の色（引数の color）、文字は黒。フォルダならシアン、
    /// 通常ファイルなら白になる。
    /// </summary>
    private void DrawSearchMatch(Graphics g, string text, int x, int y,
        int maxWidth, Color color)
    {
        var width = Math.Min(maxWidth, TextRenderer.MeasureText(g, text, Font,
            Size.Empty, TextFormatFlags.Left | TextFormatFlags.NoPrefix).Width);
        if (width <= 0) return;
        using var brush = new SolidBrush(color);
        g.FillRectangle(brush, new Rectangle(x, y, width, RowHeight));
        TextRenderer.DrawText(g, text, Font, new Point(x, y + 1),
            Theme.CursorFore,
            TextFormatFlags.Left | TextFormatFlags.NoPrefix);
    }

    private int IndexAt(Point point)
    {
        if (_state.Items.Count == 0) return -1;
        if (!SingleColumn) return CurrentLayout().IndexAt(point.X, point.Y, _scrollX);
        if (point.X < 0 || point.X >= ClientSize.Width || point.Y < 0 ||
            point.Y >= VisibleRows * RowHeight)
            return -1;
        var i = _top + point.Y / RowHeight;
        return i >= 0 && i < _state.Items.Count ? i : -1;
    }

    public FileEntry? ItemAt(Point point)
    {
        var i = IndexAt(point);
        return i >= 0 ? _state.Items[i] : null;
    }

    /// <summary>メニューキーで出す位置。カーソル項目が見えていればその下。</summary>
    public Point CursorScreenPoint()
    {
        EnsureCursorVisible();
        if (SingleColumn || _state.Items.Count == 0 || _state.Cursor < 0)
        {
            var row = _state.Cursor - _top;
            var y = row >= 0 && row < VisibleRows ? (row + 1) * RowHeight : RowHeight;
            return PointToScreen(new Point(40, y));
        }
        var layout = CurrentLayout();
        var x = layout.ColumnX(layout.ColumnOf(_state.Cursor), _scrollX) + 40;
        return PointToScreen(new Point(
            Math.Clamp(x, 0, Math.Max(0, ClientSize.Width - 1)),
            (layout.RowOf(_state.Cursor) + 1) * RowHeight));
    }

    protected override void WndProc(ref Message m)
    {
        // WM_CONTEXTMENU。右クリック由来は lParam に画面座標が入り、
        // そちらは OnMouseUp で処理済み。キー由来（メニューキー／
        // Shift+F10）は lParam が -1 で、カーソル行のメニューとして
        // 上げる。Shift+F10 はシステムキーで ProcessCmdKey に届かない
        // 環境がある（実機で「効かない」になった）ための受け口で、
        // 本体側のキー処理と二重に開かないよう表示側で弾いている。
        if (m.Msg == 0x007B && m.LParam == -1 && EnableContextMenu)
        {
            ContextMenuRequested?.Invoke(_state.Cursor, CursorScreenPoint());
            return;
        }
        base.WndProc(ref m);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        if (e.Button == MouseButtons.Left && _barLayout is { } bar && InBar(e.Location))
        {
            var thumb = ThumbRect(bar);
            if (thumb.Contains(e.Location))
            {
                _barDrag = true;
                _barGrab = e.Location.X - thumb.X;
                Capture = true;
            }
            else
            {
                // 溝のクリックは、その側へ1画面分送る。
                var page = Math.Max(1, ClientSize.Width);
                _scrollX = bar.ClampScroll(_scrollX +
                    (e.Location.X < thumb.X ? -page : page));
                Invalidate();
            }
            return;
        }
        var i = IndexAt(e.Location);
        if (i >= 0)
        {
            _holdScroll = true;
            try { ItemClicked?.Invoke(i); } finally { _holdScroll = false; }
        }
        _dragStart = EnableFileDrag && e.Button == MouseButtons.Left && i >= 0
            ? e.Location : null;
        _dragIndex = i;
        // 右クリックは押した時に行を覚え、離した時に出す
        // （Explorerと同じ）。カーソルは上で既にその行へ移っている。
        _rightIndex = e.Button == MouseButtons.Right ? i : -1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_barDrag && _barLayout is { } bar)
        {
            var track = BarTrack;
            var thumb = ThumbRect(bar);
            var travel = Math.Max(1, track.Width - thumb.Width);
            var x = Math.Clamp(e.Location.X - _barGrab,
                track.X, track.X + travel);
            _scrollX = bar.ClampScroll(
                (int)((x - track.X) * (double)bar.MaxScroll / travel));
            Invalidate();
            return;
        }
        if (_dragStart is not { } start || e.Button != MouseButtons.Left ||
            !DragDropRules.ShouldStart(start, e.Location, SystemInformation.DragSize))
            return;
        var items = DragDropRules.Items(_state, _dragIndex);
        _dragStart = null; // DoDragDropの間や戻った直後に二度始めない
        _dragIndex = -1;
        if (items.Count == 0) return;
        var files = new StringCollection();
        files.AddRange(items.Select(x => x.FullPath).ToArray());
        var data = new DataObject();
        data.SetFileDropList(files);
        try { DoDragDrop(data, DragDropEffects.Copy | DragDropEffects.Move); }
        catch { /* 受け側やOLEの都合で一覧を落とさない */ }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_barDrag)
        {
            _barDrag = false;
            Capture = false;
            return;
        }
        _dragStart = null;
        _dragIndex = -1;
        if (e.Button != MouseButtons.Right) return;
        var pressed = _rightIndex;
        _rightIndex = -1;
        // 押した場所と離した場所が違う項目なら、誤操作として出さない。
        if (EnableContextMenu && IndexAt(e.Location) == pressed)
            ContextMenuRequested?.Invoke(pressed, PointToScreen(e.Location));
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (e.Button != MouseButtons.Left) return; // 右の二度押しで開かない
        var i = IndexAt(e.Location);
        if (i >= 0) ItemDoubleClicked?.Invoke(i);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (_state.Items.Count == 0) return;
        if ((ModifierKeys & Keys.Shift) != 0)
        {
            // Shift+ホイールは横送りだけ。カーソルは動かさない。
            if (SingleColumn) return;
            var layout = CurrentLayout();
            if (!layout.NeedsScrollBar) return;
            _scrollX = layout.ClampScroll(_scrollX - e.Delta);
            UpdateScrollBar(layout);
            Invalidate();
            return;
        }
        var delta = e.Delta > 0 ? -3 : 3;
        var next = Math.Clamp(_state.Cursor + delta, 0, _state.Items.Count - 1);
        ItemClicked?.Invoke(next);
    }
}
