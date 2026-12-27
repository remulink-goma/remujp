namespace REMUJP;

/// <summary>
/// 一覧の複数列の計算だけ。画面もフォントも知らず、測り終えた
/// ピクセル数を受け取るので、合成テストでそのまま確かめられる。
///
/// 並びは列優先（上から下へ埋めて次列。親の行も1件）。列幅は
/// 列ごとに、その列に入る項目の表示名の最長で決める（フォルダー
/// 全体の最長に全列を合わせると、長い名前のない列まで右側に
/// 隙間が空くため）。列の構成は表示のたびに固定計算し、横
/// スクロールでは幅は変わらない。窓幅へは引き伸ばさない。次列は
/// 完全に収まる時だけではなく、途中まででも窓に掛かっていれば
/// 描く対象に入り、窓端で切れる。横スクロールはピクセル単位
/// なので、窓より広い列でも名前を縮めず、右の詳細まで届く。
///
/// 均一幅の Compute（幅を1つ渡す形）は従来どおり残してある。
/// </summary>
public sealed class ListLayout
{
    private readonly int[]? _pitches;     // 列ごとモード: 列ごとのピッチ
    private readonly int[]? _nameWidths;  // 列ごとモード: 列ごとの名前幅
    private readonly int[]? _sizeWidths;  // 列ごとモード: 列ごとの容量欄の幅
    private readonly long[]? _starts;     // 列ごとモード: 列左端の累積

    private ListLayout(int clientWidth, int clientHeight, int rowHeight,
        int scrollBarHeight, int count, int columnWidth, int rows,
        bool needsScrollBar, int totalColumns, int fullColumns,
        long contentWidth, int[]? pitches, int[]? nameWidths,
        int[]? sizeWidths, long[]? starts)
    {
        ClientWidth = clientWidth;
        ClientHeight = clientHeight;
        RowHeight = rowHeight;
        ScrollBarHeight = scrollBarHeight;
        Count = count;
        ColumnWidth = columnWidth;
        Rows = rows;
        NeedsScrollBar = needsScrollBar;
        TotalColumns = totalColumns;
        FullColumns = fullColumns;
        ContentWidth = contentWidth;
        _pitches = pitches;
        _nameWidths = nameWidths;
        _sizeWidths = sizeWidths;
        _starts = starts;
    }

    public int ClientWidth { get; }
    public int ClientHeight { get; }
    public int RowHeight { get; }
    public int ScrollBarHeight { get; }
    public int Count { get; }

    /// <summary>
    /// 列間隔まで含んだ列のピッチ。均一幅モードではこれが全列の幅。
    /// 列ごとモードでは先頭列の幅で、列ごとの幅は PitchAt で読む。
    /// </summary>
    public int ColumnWidth { get; }
    public int Rows { get; }
    public bool NeedsScrollBar { get; }

    public int TotalColumns { get; }

    /// <summary>
    /// 完全に収まる列数。窓より広い列でも最低1列（ページ移動と
    /// カーソル追随が0列で止まらないため）。途中まで見える列は
    /// ここには数えない。列ごとモードでは先頭から順に完全に
    /// 収まる列の数。
    /// </summary>
    public int FullColumns { get; }

    /// <summary>1ページの項目数。完全に収まる列数分だけ。</summary>
    public int PageItems => (int)Math.Min(int.MaxValue, (long)Rows * FullColumns);

    public long ContentWidth { get; }

    /// <summary>最大まで送れば最後の列の右端（詳細まで）が窓に入る。</summary>
    public int MaxScroll => (int)Math.Clamp(ContentWidth - ClientWidth,
        0, int.MaxValue);

    /// <summary>列ごとに幅が違うモードかどうか。</summary>
    public bool PerColumn => _pitches is not null;

    /// <summary>その列のピッチ（列間隔まで含む）。</summary>
    public int PitchAt(int column)
    {
        if (_pitches is null) return ColumnWidth;
        if (_pitches.Length == 0) return ColumnWidth;
        return _pitches[Math.Clamp(column, 0, _pitches.Length - 1)];
    }

    /// <summary>
    /// その列の名前幅（余白込み）。列ごとモード専用で、均一幅
    /// モードでは 0（そちらは呼び出し側がフォルダー全体の名前幅を
    /// 持っている）。
    /// </summary>
    public int NameWidthAt(int column)
    {
        if (_nameWidths is null || _nameWidths.Length == 0) return 0;
        return _nameWidths[Math.Clamp(column, 0, _nameWidths.Length - 1)];
    }

    /// <summary>
    /// その列の容量欄の幅（余白込み）。列ごとモードで容量欄が
    /// ある時だけ。容量は桁数が大きく変わる唯一の欄なので、名前と
    /// 同じく列の中の最長で決める。日付・時刻・属性は桁が固定
    /// なので計算せず、フォルダー全体で共通の固定幅のまま。
    /// </summary>
    public int SizeWidthAt(int column)
    {
        if (_sizeWidths is null || _sizeWidths.Length == 0) return 0;
        return _sizeWidths[Math.Clamp(column, 0, _sizeWidths.Length - 1)];
    }

    /// <summary>その列の左端の、内容全体の中での位置。</summary>
    public long ColumnStart(int column)
    {
        column = Math.Clamp(column, 0, TotalColumns);
        if (_starts is not null) return _starts[column];
        return (long)column * ColumnWidth;
    }

    /// <summary>
    /// 列幅の決め方1か所。前置き（マーク＋アイコン）＋名前の必要幅＋
    /// 拡張子＋右の情報列の合計＋列間隔。窓幅は受け取らないので、
    /// 窓へ引き伸ばしたり、詳細を収めるために名前を縮めたりしない。
    /// </summary>
    public static int ColumnPitch(int prefix, int name, int extension,
        int details, int gap) =>
        Math.Max(1, Math.Max(0, prefix) + Math.Max(0, name) +
            Math.Max(0, extension) + Math.Max(0, details) + Math.Max(0, gap));

    /// <summary>
    /// 実測した表示文字列の必要幅。最大をそのまま採り、長いものが
    /// 1件だけでも外れ値として捨てない。空なら最低幅。
    /// </summary>
    public static int RequiredWidth(IEnumerable<int> measured,
        int padding = 0, int minimum = 0)
    {
        var longest = 0;
        foreach (var width in measured) longest = Math.Max(longest, width);
        return Math.Max(minimum, longest + Math.Max(0, padding));
    }

    public static ListLayout Compute(int clientWidth, int clientHeight,
        int rowHeight, int scrollBarHeight, int count, int columnWidth)
    {
        clientWidth = Math.Max(1, clientWidth);
        clientHeight = Math.Max(1, clientHeight);
        rowHeight = Math.Max(1, rowHeight);
        scrollBarHeight = Math.Clamp(scrollBarHeight, 0, clientHeight);
        count = Math.Max(0, count);
        columnWidth = Math.Max(1, columnWidth);

        int RowsFor(int height) => Math.Max(1, height / rowHeight);
        bool Needs(int rows) => count > 0 &&
            (long)((count + rows - 1) / rows) * columnWidth > clientWidth;

        // 横バーが出ると行数が減り、列は増えるだけ。バーなしで
        // 要ると分かったら、バーの高さを引いて一度だけ計算し直す
        // （出たり消えたりの往復は起きない）。
        var rows = RowsFor(clientHeight);
        var bar = Needs(rows);
        if (bar) rows = RowsFor(clientHeight - scrollBarHeight);
        var totalColumns = count == 0 ? 0 : (count + rows - 1) / rows;
        return new ListLayout(clientWidth, clientHeight, rowHeight,
            scrollBarHeight, count, columnWidth, rows, bar,
            totalColumns, Math.Max(1, clientWidth / columnWidth),
            (long)totalColumns * columnWidth, null, null, null, null);
    }

    /// <summary>
    /// 列ごとモード。項目ごとの表示名の実測幅（字数上限で切った後の
    /// 表示文字列を測ったもの）を受け取り、列ごとに、その列の
    /// 最長の名前で幅を決める。列の構成はこの計算で固定し、
    /// スクロールでは変わらない。読み込み・再読み込み・リサイズの
    /// たびに呼び直せば、その時点の項目と窓で計算し直される。
    /// 拡張子はフォルダー全体で共通。右の情報列のうち容量だけが
    /// 桁数の変わる欄なので、容量欄も列ごとに、その列の最長の
    /// 容量で決める（itemSizeWidths が null なら容量欄なし）。
    /// 日付・時刻・属性は桁が固定なので、fixedDetails として
    /// フォルダー全体で共通の固定幅のまま受け取る。
    /// </summary>
    public static ListLayout Compute(int clientWidth, int clientHeight,
        int rowHeight, int scrollBarHeight,
        IReadOnlyList<int> itemNameWidths, int prefix, int extension,
        int fixedDetails, IReadOnlyList<int>? itemSizeWidths, int gap,
        int namePadding = 8, int nameMinimum = 40,
        int sizePadding = 8, int sizeMinimum = 48)
    {
        clientWidth = Math.Max(1, clientWidth);
        clientHeight = Math.Max(1, clientHeight);
        rowHeight = Math.Max(1, rowHeight);
        scrollBarHeight = Math.Clamp(scrollBarHeight, 0, clientHeight);
        var count = itemNameWidths.Count;

        (int[] Pitches, int[] Names, int[] Sizes) Build(int rows)
        {
            var columns = count == 0 ? 0 : (count + rows - 1) / rows;
            var pitches = new int[columns];
            var names = new int[columns];
            var sizes = new int[columns];
            for (var c = 0; c < columns; c++)
            {
                var from = c * rows;
                var to = Math.Min(from + rows, count);
                var longest = 0;
                for (var i = from; i < to; i++)
                    longest = Math.Max(longest, Math.Max(0, itemNameWidths[i]));
                var name = Math.Max(nameMinimum,
                    longest + Math.Max(0, namePadding));
                names[c] = name;
                var size = 0;
                if (itemSizeWidths is not null)
                {
                    var longestSize = 0;
                    for (var i = from; i < to; i++)
                        longestSize = Math.Max(longestSize,
                            Math.Max(0, itemSizeWidths[i]));
                    size = Math.Max(sizeMinimum,
                        longestSize + Math.Max(0, sizePadding));
                }
                sizes[c] = size;
                pitches[c] = ColumnPitch(prefix, name, extension,
                    fixedDetails + size, gap);
            }
            return (pitches, names, sizes);
        }
        static long Total(int[] pitches)
        {
            long total = 0;
            foreach (var pitch in pitches) total += pitch;
            return total;
        }

        int RowsFor(int height) => Math.Max(1, height / rowHeight);
        // 均一幅と同じ段取り。バーが出ると行数が減って列は増える
        // だけなので、一度だけ計算し直せば往復は起きない。
        var rows = RowsFor(clientHeight);
        var (pitches, names, sizes) = Build(rows);
        var bar = count > 0 && Total(pitches) > clientWidth;
        if (bar)
        {
            rows = RowsFor(clientHeight - scrollBarHeight);
            (pitches, names, sizes) = Build(rows);
        }

        var starts = new long[pitches.Length + 1];
        for (var c = 0; c < pitches.Length; c++)
            starts[c + 1] = starts[c] + pitches[c];
        var full = 1;
        if (pitches.Length > 0)
        {
            full = 0;
            while (full < pitches.Length &&
                starts[full] + pitches[full] <= clientWidth)
                full++;
            full = Math.Max(1, full);
        }
        return new ListLayout(clientWidth, clientHeight, rowHeight,
            scrollBarHeight, count,
            pitches.Length > 0 ? pitches[0] : 1, rows, bar,
            pitches.Length, full, starts[pitches.Length],
            pitches, names, sizes, starts);
    }

    public int ClampScroll(int scroll) => Math.Clamp(scroll, 0, MaxScroll);
    public int ColumnOf(int index) => Math.Max(0, index) / Rows;
    public int RowOf(int index) => Math.Max(0, index) % Rows;

    /// <summary>
    /// 内容の横位置がどの列か。列の左端ちょうどの位置はその列。
    /// 内容の右端より先は最後の列より大きい値を返しうる。
    /// </summary>
    private long ColumnAtOffset(long offset)
    {
        if (_starts is null)
            return ColumnWidth > 0 ? offset / ColumnWidth : 0;
        if (TotalColumns == 0 || offset < 0) return 0;
        int lo = 0, hi = TotalColumns - 1;
        while (lo < hi)
        {
            var mid = (lo + hi + 1) / 2;
            if (_starts[mid] <= offset) lo = mid; else hi = mid - 1;
        }
        return lo;
    }

    /// <summary>列の左端の、窓の中での位置。左へはみ出していれば負。</summary>
    public int ColumnX(int column, int scroll) =>
        (int)Math.Clamp(ColumnStart(column) - ClampScroll(scroll),
            int.MinValue, int.MaxValue);

    /// <summary>
    /// 描く列の範囲（両端含む）。空なら (0, -1)。途中までしか
    /// 見えない列も、横送りで左が切れた列も、窓に掛かっていれば入る。
    /// </summary>
    public (int First, int Last) VisibleColumns(int scroll)
    {
        if (TotalColumns == 0) return (0, -1);
        scroll = ClampScroll(scroll);
        var first = (int)Math.Min(ColumnAtOffset(scroll), TotalColumns - 1);
        var last = (int)Math.Min(
            ColumnAtOffset((long)scroll + ClientWidth - 1), TotalColumns - 1);
        return (first, last);
    }

    /// <summary>
    /// カーソルが見える横スクロール量。
    ///
    /// 列が窓に収まる幅なら、カーソルの列が完全に見える所まで
    /// ずらす。途中までしか見えない列へ入ると、ページ切替ではなく
    /// 少しだけずれる手触りになる（均一幅ではちょうど1列分）。
    /// 既に完全に見えていれば、手で送った位置はピクセル単位の
    /// まま触らない。
    ///
    /// 列が窓より広いなら、完全には見えない。その列が窓に掛かって
    /// いれば手動の横スクロールを壊さず、掛かっていなければ
    /// その列の頭へ行く（右キーで次列が左端に来る）。
    /// </summary>
    public int ScrollToShow(int cursor, int scroll)
    {
        scroll = ClampScroll(scroll);
        if (cursor < 0 || Count == 0) return Count == 0 ? 0 : scroll;
        var column = ColumnOf(Math.Min(cursor, Count - 1));
        var start = ColumnStart(column);
        var pitch = PitchAt(column);
        var end = start + pitch;
        if (pitch > ClientWidth)
            return start < (long)scroll + ClientWidth && end > scroll
                ? scroll
                : ClampScroll((int)Math.Min(start, int.MaxValue));
        if (start >= scroll && end <= (long)scroll + ClientWidth)
            return scroll;
        if (start < scroll)
            return ClampScroll((int)Math.Clamp(start, 0, int.MaxValue));
        // 右へ出ていたら、カーソルの列が完全に収まる最後の列になる
        // 列境界へ。届く範囲で手前の列も一緒に入る所まで戻す。
        var first = column;
        while (first > 0 && end - ColumnStart(first - 1) <= ClientWidth)
            first--;
        return ClampScroll(
            (int)Math.Clamp(ColumnStart(first), 0, int.MaxValue));
    }

    /// <summary>
    /// 座標の項目。窓の外、下端の行高未満の余り、最後の列の
    /// 空きセル、最後の列より右は -1。
    /// </summary>
    public int IndexAt(int x, int y, int scroll)
    {
        if (x < 0 || x >= ClientWidth || y < 0 || y >= Rows * RowHeight)
            return -1;
        var column = ColumnAtOffset((long)ClampScroll(scroll) + x);
        if (column >= TotalColumns) return -1;
        var index = column * Rows + y / RowHeight;
        return index < Count ? (int)index : -1;
    }
}
