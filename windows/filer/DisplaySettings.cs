using System.Drawing;
using System.Text;

namespace REMUJP;

public enum CategoryPlace { Front, Back, Off }

/// <summary>名前の右に並ぶ1列。主一覧と設定窓の見本で同じものを使う。</summary>
public sealed record DisplayColumn(
    string Id, int Width, bool Right, Func<FileEntry, string> Text);
public enum AttributeOrder { SystemHiddenFirst, DirectoryFirst }

/// <summary>並べ方と色を一緒に決める1分類。</summary>
public sealed class SortCategory
{
    public required string Id { get; init; }
    public CategoryPlace Place { get; set; } = CategoryPlace.Front;
    public Color Color { get; set; } = Color.White;
    public List<string> Extensions { get; set; } = new();

    public SortCategory Clone() => new()
    {
        Id = Id, Place = Place, Color = Color,
        Extensions = Extensions.ToList(),
    };
}

/// <summary>
/// 並べ方・分類・色・列の設定。窓で変えても、裏では人が読める
/// display.txt 1枚に残す。設定の分け方と既定の手触りは、長く使われた
/// キーボードファイラーの考え方を基準にするが、文言・画面・素材は
/// REMUJP自身のもの。壊れた行は行番号を知らせて、その行だけ捨てる。
///
/// 両スイッチがオンの既定では、属性の枠は並べ替えより先に決まる。上からシステム（紫）、隠しのみ
/// （青）、読み取り専用（緑）、通常フォルダ（シアン）、ファイル。
/// 名前・日時・サイズ・拡張子・分類のみ・なしのどれでも、昇順でも
/// 降順でも枠の順は変えず、選んだ並びは枠の中だけで効かせる。
/// ファイル枠の中では書庫・プログラム等の拡張子分類を保ち、TMP類は
/// 後方。属性枠の相対順は設定で動かせないが、色は移行後に変えられる。
/// </summary>
public sealed class DisplaySettings
{
    public SortKind Sort { get; set; } = SortKind.Name;
    public bool Descending { get; set; }
    // 旧display.txtを読むためだけに残す。現在の枠順には使わない。
    public AttributeOrder AttributeOrder { get; set; } = AttributeOrder.SystemHiddenFirst;
    private int _frameOrderVersion;
    public bool NameByFullPath { get; set; }
    // フォルダを先に置くかと、分類の枠を使うかは独立した2つの
    // スイッチで、どちらも既定はオン。フォルダだけ切ると通常フォルダは
    // 通常ファイルと同じ場所で選んだ並びに混ざるが、プログラムや
    // 読み取り専用などの枠は残る。分類だけ切ると枠は無くなり、
    // フォルダ優先だけが残る。両方切って初めて枠なしの並びになる。
    // 「分類のみ」は分類そのものを見る方法なので、分類スイッチに
    // かかわらず枠を使う。どの場合も色は変えない。
    public bool FolderFirst { get; set; } = true;
    public bool Classification { get; set; } = true;

    // Wキーの「名前だけで並べる」。入っている間は並び・フォルダ優先・
    // 分類を上書きし、切る時は Saved* に退避した元の並びへ戻る。
    public bool NameOnly { get; set; }
    public SortKind SavedSort { get; set; } = SortKind.Name;
    public bool SavedDescending { get; set; }
    public bool SavedFolderFirst { get; set; } = true;
    public bool SavedClassification { get; set; } = true;
    public bool ShowHidden { get; set; } = true;
    public bool ShowSystem { get; set; } = true;
    public bool ColumnSize { get; set; } = true;
    public bool ModifiedDate { get; set; } = true;
    public bool ModifiedTime { get; set; } = true;
    public bool CreatedDate { get; set; }
    public bool CreatedTime { get; set; }
    public bool AccessedDate { get; set; }
    public bool AccessedTime { get; set; }
    public bool ColumnAttributes { get; set; }
    public bool SeparateExtension { get; set; } = true;
    // 列幅を内容に合わせて自動調整するかどうか（2026-12-21 本人の
    // 指示で、この1つの設定が列幅計算の入／切を担う形に意味を統一）。
    // オン（既定）では複数列で、名前・拡張子・容量を全項目実測し、
    // 列ごとにその列の最長へ幅を合わせる。オフではテキスト計測を
    // 一切せず従来の1列表示になり、容量は SizeWidth（既定138）、
    // 拡張子は ExtensionWidth、日付・時刻・属性は各設定幅のままの
    // 固定幅で、名前は残りの幅を使い NameMax 字で切る。項目数が
    // 多いフォルダで実測がもたつく低速なマシン向けの切り替え。
    // キーは従来の auto_adjust のままなので、既存の display.txt は
    // そのまま読める（行が無ければオン）。
    public bool AutoAdjust { get; set; } = true;
    public int NameMax { get; set; } = 200;
    public int ExtensionMax { get; set; } = 200;
    // 既定はv0.1.24までの固定幅と書式そのまま。右の列を詰めた分だけ、複数列では列が
    // 細くなり、1列では名前が広がる。
    public bool CompactSize { get; set; }
    public bool CompactDate { get; set; }
    public bool CompactTime { get; set; }
    public int SizeWidth { get; set; } = 138;
    public int DateWidth { get; set; } = 108;
    public int TimeWidth { get; set; } = 86;
    public int AttributesWidth { get; set; } = 76;
    public int ExtensionWidth { get; set; } = 90;
    // テキスト表示のフォント。名前が空なら言語ごとの既定。書かれた
    // フォントがそのPCに無くても既定へ落とすだけで、表示は止めない。
    // 行が無い古いdisplay.txtは既定のまま読める。
    public string ViewerFont { get; set; } = "";
    public int ViewerFontSize { get; set; } = 12;
    // ビューアーの折り返しの既定。Rキーの切り替えはその場限りで、
    // ここへは書き戻さない（変えるのは設定窓だけ）。
    public bool ViewerWrap { get; set; } = true;
    // 主一覧の文字の大きさ。フォント名は従来の等幅のまま固定で、
    // 大きさだけを選べる。行の高さはフォントの高さから決まるので、
    // 大きくしても列の組み方は崩れない。
    public int FontSize { get; set; } = 12;
    public List<SortCategory> Categories { get; private set; } = DefaultCategories();

    public static IReadOnlyList<string> CategoryIds { get; } =
        new[] { "system", "hidden", "readonly", "directory", "file", "list",
                "archive", "executable" }
            .Concat(Enumerable.Range(1, 12).Select(i => "user" + i)).ToArray();

    private static SortCategory C(string id, Color color, string extensions = "",
        CategoryPlace place = CategoryPlace.Front) => new()
    {
        Id = id, Color = color, Place = place,
        Extensions = NormalizeExtensions(extensions) ?? new List<string>(),
    };

    private static List<SortCategory> DefaultCategories()
    {
        var list = new List<SortCategory>
        {
            // 黒地で紫／青／緑／シアンが一目で分かれる明るさ。
            // 書庫の薄い青紫とも、紫は赤みと鮮やかさで分ける。
            C("system", Color.FromArgb(205, 110, 255)),
            C("hidden", Color.Blue),
            C("readonly", Color.Lime),
            C("directory", Color.Aqua),
            C("file", Color.White),
            // リストファイルの拡張子は確認できていない。勝手に広げず
            // LSTだけを既定にし、窓／テキストで足せるようにする。
            C("list", Color.FromArgb(150, 235, 170), "LST"),
            // 色は書庫一般（Zero実機の実測 160,160,255）。
            // ただしUで解凍できるのはZIPだけ。
            C("archive", Color.FromArgb(160, 160, 255),
                "LZH;ZIP;JAR;ARJ;TAR;GZ;Z;TGZ;TAZ;BZ2;RPM;DEB;CAB;RAR;7Z"),
            C("executable", Color.Yellow, "EXE;COM;CMD;PIF;BAT;PS1;MSI"),
        };
        var palette = new[]
        {
            Color.FromArgb(255, 150, 200), Color.FromArgb(255, 190, 120),
            Color.FromArgb(220, 220, 140), Color.FromArgb(170, 230, 150),
            Color.FromArgb(140, 220, 200), Color.FromArgb(140, 200, 255),
            Color.FromArgb(180, 170, 255), Color.FromArgb(230, 160, 255),
            Color.FromArgb(255, 160, 160), Color.FromArgb(200, 200, 200),
            Color.FromArgb(170, 210, 180), Color.Gray,
        };
        for (var i = 1; i <= 12; i++)
            list.Add(C("user" + i, palette[i - 1],
                i == 1 ? "HLP" : i == 12 ? "TMP;TEMP;BAK" : "",
                i == 12 ? CategoryPlace.Back : CategoryPlace.Front));
        return list;
    }

    /// <summary>
    /// Sの次の一文字。主窓と行き先窓で同じ判定を使う。方法のキーは
    /// 順を勝手に反転せず、F／Bで昇順／降順をはっきり選ぶ。
    /// キャンセルや知らない文字では何も変えず false。
    /// </summary>
    public bool ApplySortKey(char? key)
    {
        switch (key)
        {
            case 'N': Sort = SortKind.Name; break;
            case 'E': Sort = SortKind.Extension; break;
            case 'D': Sort = SortKind.Date; break;
            case 'S': Sort = SortKind.Size; break;
            case 'A': Sort = SortKind.Attributes; break;
            case 'C': Sort = SortKind.None; break;
            case 'F': Descending = false; break;
            case 'B': Descending = true; break;
            default: return false;
        }
        return true;
    }

    /// <summary>F5／F6／F7。同じ方法なら逆順、別なら昇順。</summary>
    public void ToggleSort(SortKind kind)
    {
        if (Sort == kind) Descending = !Descending;
        else { Sort = kind; Descending = false; }
    }

    public DisplaySettings Clone()
    {
        var c = (DisplaySettings)MemberwiseClone();
        c.Categories = Categories.Select(x => x.Clone()).ToList();
        return c;
    }

    public SortCategory Category(string id) =>
        Categories.First(x => x.Id == id);

    private SortCategory? Enabled(string id)
    {
        var c = Category(id);
        return c.Place == CategoryPlace.Off ? null : c;
    }

    /// <summary>
    /// 1項目の分類。属性枠が拡張子より先で、システム、隠しのみ、
    /// 読み取り専用、通常フォルダの順。読み取り専用はフォルダも
    /// ファイルも同じ緑枠にする（属性で探す枠を、拡張子やフォルダ
    /// かどうかで割らないため）。その後だけ、ユーザー1〜12、書庫、
    /// プログラム、リスト、通常ファイル。属性枠と通常ファイルは
    /// 旧設定の前方／後方／切では動かさない。
    /// </summary>
    public SortCategory? Classify(FileEntry item)
    {
        if ((item.Attributes & FileAttributes.System) != 0) return Category("system");
        if ((item.Attributes & FileAttributes.Hidden) != 0) return Category("hidden");
        if ((item.Attributes & FileAttributes.ReadOnly) != 0) return Category("readonly");
        if (item.IsDirectory) return Category("directory");
        var ext = Path.GetExtension(item.Name).TrimStart('.');
        if (ext.Length > 0)
        {
            foreach (var id in Enumerable.Range(1, 12).Select(i => "user" + i)
                         .Concat(new[] { "archive", "executable", "list" }))
                if (Enabled(id) is { } c && c.Extensions.Any(x =>
                        string.Equals(x, ext, StringComparison.OrdinalIgnoreCase)))
                    return c;
        }
        return Category("file");
    }

    public Color ColorOf(FileEntry item) =>
        Classify(item)?.Color ?? Color.White;

    private static int Sequence(string id) => id switch
    {
        "system" => 0,
        "hidden" => 1,
        "readonly" => 2,
        "directory" => 3,
        "archive" => 10,
        "executable" => 11,
        "list" => 12,
        "file" => 50,
        _ when id.StartsWith("user", StringComparison.Ordinal) &&
               int.TryParse(id[4..], out var n) => 20 + n,
        _ => 60,
    };

    internal static bool IsFixedFrame(string id) =>
        id is "system" or "hidden" or "readonly" or "directory";

    private static int CategoryRank(SortCategory c) =>
        IsFixedFrame(c.Id)
            ? Sequence(c.Id)
            : (c.Place == CategoryPlace.Back ? 2000 : 100) + Sequence(c.Id);

    /// <summary>
    /// 並び替えの枠。両スイッチがオンなら従来どおり、属性枠は
    /// 紫・青・緑・シアンの順で、拡張子分類は通常フォルダより前へ
    /// 出ない。フォルダ優先だけオフでは通常フォルダを通常ファイルと
    /// 同じ枠へ入れて混ぜ、ほかの分類枠は残す。分類オフでは属性や
    /// 拡張子の枠を全部外し、フォルダ優先がオンならフォルダか
    /// どうかだけで分ける。両方オフなら全項目が同じ枠。降順でも
    /// ここで決まる枠の順は反転せず、反転は枠の中だけに効く。
    /// 「分類のみ」は分類スイッチがオフでも分類を使う。
    /// </summary>
    public int Rank(FileEntry item)
    {
        if (!Classification && Sort != SortKind.Attributes)
            return FolderFirst && !item.IsDirectory ? 1 : 0;
        var c = Classify(item)!;
        return c.Id == "directory" && !FolderFirst
            ? CategoryRank(Category("file"))
            : CategoryRank(c);
    }

    /// <summary>
    /// Wキー: 名前だけで並べる状態の入り切り。入れる時は今の並び
    /// （方法・向き・フォルダ優先・分類）を Saved* へ退避し、並びは
    /// 名前の昇順だけにする（フォルダ優先も分類の枠も外れるので、
    /// 名前以外の要素は順序に一切入らない）。切る時は退避した
    /// 並びへそのまま戻る。
    /// </summary>
    public void ToggleNameOnly()
    {
        if (!NameOnly)
        {
            SavedSort = Sort; SavedDescending = Descending;
            SavedFolderFirst = FolderFirst; SavedClassification = Classification;
            Sort = SortKind.Name; Descending = false;
            FolderFirst = false; Classification = false;
            NameOnly = true;
        }
        else
        {
            Sort = SavedSort; Descending = SavedDescending;
            FolderFirst = SavedFolderFirst; Classification = SavedClassification;
            NameOnly = false;
        }
    }

    public (string Name, string Extension) NameParts(FileEntry item)
    {
        static string Cut(string s, int max) =>
            s.Length <= Math.Max(1, max) ? s : s[..Math.Max(1, max)];
        if (item.IsParent) return ("<..>", "");
        if (item.IsDirectory)
            return (Cut(item.Name, NameMax), "");
        var ext = Path.GetExtension(item.Name);
        if (!SeparateExtension || ext.Length <= 1 ||
            ext.Length >= item.Name.Length)
            return (Cut(item.Name, NameMax), "");
        return (Cut(item.Name[..^ext.Length], NameMax),
            Cut(ext[1..], ExtensionMax));
    }

    /// <summary>
    /// インクリメンタルサーチでヒットした名前の、入力に一致する
    /// 先頭部分の文字数。表示が名前側と拡張子側に分かれているので、
    /// それぞれの表示文字列の中で何文字が一致部分かを返す。
    /// 一致しなければ (0, 0)。反転表示の範囲を画面なしで決める。
    /// </summary>
    public (int NameChars, int ExtensionChars) SearchHighlight(
        FileEntry item, string search)
    {
        if (string.IsNullOrEmpty(search) || item.IsParent ||
            !item.Name.StartsWith(search, StringComparison.OrdinalIgnoreCase))
            return (0, 0);
        var (name, extension) = NameParts(item);
        var nameChars = Math.Min(search.Length, name.Length);
        var extensionChars = 0;
        if (extension.Length > 0)
        {
            // 拡張子側は、名前側と「.」を越えた残りだけ。
            var stem = item.Name.Length - Path.GetExtension(item.Name).Length;
            extensionChars = Math.Clamp(
                search.Length - stem - 1, 0, extension.Length);
        }
        return (nameChars, extensionChars);
    }


    public static string FormatSize(long bytes, bool compact) => compact
        ? FilerCore.FormatHeaderBytes(bytes)
        : bytes.ToString("N0", L.Culture);

    public static string FormatDate(DateTime x, bool compact) =>
        x == DateTime.MinValue ? "" : x.ToString(
            compact ? "yy-MM-dd" : "yyyy-MM-dd",
            System.Globalization.CultureInfo.InvariantCulture);

    public static string FormatTime(DateTime x, bool compact) =>
        x == DateTime.MinValue ? "" : x.ToString(
            compact ? "HH:mm" : "HH:mm:ss",
            System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// 一つ押せば名前が広くなる組み合わせ。サイズは上部と同じ10進の
    /// 切り捨て単位、日付は2桁年、時刻は分まで。正確なバイト数と秒は
    /// カーソル項目の上部表示に残る。拡張子の幅は勝手に変えない。
    /// </summary>
    public void ApplyCompactColumns()
    {
        CompactSize = CompactDate = CompactTime = true;
        SizeWidth = 96;
        DateWidth = 88;
        TimeWidth = 58;
        AttributesWidth = 58;
    }

    public void ApplyStandardColumns()
    {
        CompactSize = CompactDate = CompactTime = false;
        SizeWidth = 138;
        DateWidth = 108;
        TimeWidth = 86;
        AttributesWidth = 76;
        ExtensionWidth = 90;
    }

    public IReadOnlyList<DisplayColumn> Columns()
    {
        var columns = new List<DisplayColumn>();
        if (ColumnSize) columns.Add(new("size", SizeWidth, true, item =>
            item.IsDirectory && !item.IsParent ? L.T("dirMarker")
                : FormatSize(item.Size, CompactSize)));
        if (ModifiedDate) columns.Add(new("modifiedDate", DateWidth, false,
            x => FormatDate(x.Modified, CompactDate)));
        if (ModifiedTime) columns.Add(new("modifiedTime", TimeWidth, false,
            x => FormatTime(x.Modified, CompactTime)));
        if (CreatedDate) columns.Add(new("createdDate", DateWidth, false,
            x => FormatDate(x.Created, CompactDate)));
        if (CreatedTime) columns.Add(new("createdTime", TimeWidth, false,
            x => FormatTime(x.Created, CompactTime)));
        if (AccessedDate) columns.Add(new("accessedDate", DateWidth, false,
            x => FormatDate(x.Accessed, CompactDate)));
        if (AccessedTime) columns.Add(new("accessedTime", TimeWidth, false,
            x => FormatTime(x.Accessed, CompactTime)));
        if (ColumnAttributes) columns.Add(new("attributes", AttributesWidth, false,
            x => x.Attributes == 0 ? "" : FilerCore.AttributeText(x.Attributes)));
        return columns;
    }

    /// <summary>1列表示の名前幅。右の列を引いた残りを全部使う。</summary>
    public int NameWidth(int totalWidth, int nameX, int extensionWidth) =>
        Math.Max(80, totalWidth - nameX - extensionWidth -
            Columns().Sum(x => x.Width) - 8);

    public static List<string>? NormalizeExtensions(string? text)
    {
        var result = new List<string>();
        foreach (var raw in (text ?? "").Split(new[] { ';', ',', ' ' },
                     StringSplitOptions.RemoveEmptyEntries))
        {
            var ext = raw.Trim().TrimStart('.').ToUpperInvariant();
            if (ext.Length is 0 or > 32 ||
                ext.Any(ch => !(char.IsLetterOrDigit(ch) || ch is '_' or '-' or '+')))
                return null;
            if (!result.Contains(ext)) result.Add(ext);
        }
        return result;
    }

    public static bool TryParseColor(string? text, out Color color)
    {
        color = Color.White;
        var p = (text ?? "").Split(',');
        if (p.Length != 3 || !p.All(x => int.TryParse(x.Trim(), out _)))
            return false;
        var n = p.Select(x => int.Parse(x.Trim())).ToArray();
        if (n.Any(x => x is < 0 or > 255)) return false;
        color = Color.FromArgb(n[0], n[1], n[2]);
        return true;
    }

    public string Serialize()
    {
        static string B(bool x) => x ? "true" : "false";
        var s = new StringBuilder();
        s.AppendLine("# REMUJP display.txt");
        s.AppendLine("# The settings window writes this same file.");
        s.AppendLine("sort=" + Sort.ToString().ToLowerInvariant());
        s.AppendLine("order=" + (Descending ? "descending" : "ascending"));
        s.AppendLine("frame_order=2");
        s.AppendLine("folder_first=" + B(FolderFirst));
        s.AppendLine("classification=" + B(Classification));
        s.AppendLine("name_only=" + B(NameOnly));
        s.AppendLine("saved_sort=" + SavedSort.ToString().ToLowerInvariant());
        s.AppendLine("saved_order=" + (SavedDescending ? "descending" : "ascending"));
        s.AppendLine("saved_folder_first=" + B(SavedFolderFirst));
        s.AppendLine("saved_classification=" + B(SavedClassification));
        s.AppendLine("name_by=" + (NameByFullPath ? "full_path" : "filename"));
        s.AppendLine("show_hidden=" + B(ShowHidden));
        s.AppendLine("show_system=" + B(ShowSystem));
        s.AppendLine("column_size=" + B(ColumnSize));
        s.AppendLine("column_modified_date=" + B(ModifiedDate));
        s.AppendLine("column_modified_time=" + B(ModifiedTime));
        s.AppendLine("column_created_date=" + B(CreatedDate));
        s.AppendLine("column_created_time=" + B(CreatedTime));
        s.AppendLine("column_accessed_date=" + B(AccessedDate));
        s.AppendLine("column_accessed_time=" + B(AccessedTime));
        s.AppendLine("column_attributes=" + B(ColumnAttributes));
        s.AppendLine("separate_extension=" + B(SeparateExtension));
        s.AppendLine("auto_adjust=" + B(AutoAdjust));
        s.AppendLine("name_max=" + NameMax);
        s.AppendLine("extension_max=" + ExtensionMax);
        s.AppendLine("size_format=" + (CompactSize ? "compact" : "full"));
        s.AppendLine("date_format=" + (CompactDate ? "compact" : "full"));
        s.AppendLine("time_format=" + (CompactTime ? "compact" : "full"));
        s.AppendLine("size_width=" + SizeWidth);
        s.AppendLine("date_width=" + DateWidth);
        s.AppendLine("time_width=" + TimeWidth);
        s.AppendLine("attributes_width=" + AttributesWidth);
        s.AppendLine("extension_width=" + ExtensionWidth);
        s.AppendLine("viewer_font=" + ViewerFont);
        s.AppendLine("viewer_font_size=" + ViewerFontSize);
        s.AppendLine("viewer_wrap=" + B(ViewerWrap));
        s.AppendLine("font_size=" + FontSize);
        foreach (var c in Categories)
            s.AppendLine($"category.{c.Id}={c.Place.ToString().ToLowerInvariant()} | " +
                $"{c.Color.R},{c.Color.G},{c.Color.B} | {string.Join(";", c.Extensions)}");
        return s.ToString();
    }

    public static DisplaySettings Parse(string text, ICollection<string>? notes = null)
    {
        var d = new DisplaySettings();
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        for (var n = 0; n < lines.Length; n++)
        {
            var line = lines[n].Trim();
            if (line.Length == 0 || line.StartsWith('#') || line.StartsWith(';'))
                continue;
            var at = line.IndexOf('=');
            var ok = at > 0;
            if (ok)
            {
                var key = line[..at].Trim().ToLowerInvariant();
                var value = line[(at + 1)..].Trim();
                ok = d.Apply(key, value);
            }
            if (!ok)
                notes?.Add(L.F("configLineError", ConfigFiles.DisplayName("display.txt"), n + 1,
                    L.T("configReasonSetting")));
        }
        if (d._frameOrderVersion < 2)
        {
            // v0.1.26以前は読み取り専用フォルダが通常フォルダに負け、
            // 先頭分類や前方／後方／切でも枠が崩れた。古いファイルが
            // 残っていても一度だけ属性枠の色と場所を現在の既定へ戻す。
            // 次の保存でframe_order=2が付き、その後の色変更は尊重する。
            var defaults = DefaultCategories();
            foreach (var id in new[] { "system", "hidden", "readonly", "directory" })
            {
                var from = defaults.First(x => x.Id == id);
                var to = d.Category(id);
                to.Place = from.Place;
                to.Color = from.Color;
                to.Extensions = from.Extensions.ToList();
            }
            d.AttributeOrder = AttributeOrder.SystemHiddenFirst;
            d._frameOrderVersion = 2;
        }
        return d;
    }

    private bool Apply(string key, string value)
    {
        bool? Bool() => value.ToLowerInvariant() switch
        {
            "1" or "true" or "yes" or "on" => true,
            "0" or "false" or "no" or "off" => false,
            _ => null,
        };
        bool SetBool(Action<bool> set)
        {
            if (Bool() is not { } b) return false;
            set(b);
            return true;
        }

        bool SetFormat(Action<bool> set)
        {
            if (value.Equals("full", StringComparison.OrdinalIgnoreCase)) set(false);
            else if (value.Equals("compact", StringComparison.OrdinalIgnoreCase)) set(true);
            else return false;
            return true;
        }
        bool SetWidth(Action<int> set)
        {
            if (!int.TryParse(value, out var width) || width is < 24 or > 500)
                return false;
            set(width);
            return true;
        }

        if (key.StartsWith("category.", StringComparison.Ordinal))
        {
            var id = key[9..];
            if (!CategoryIds.Contains(id)) return false;
            var p = value.Split('|').Select(x => x.Trim()).ToArray();
            if (p.Length != 3 ||
                !Enum.TryParse<CategoryPlace>(p[0], true, out var place) ||
                !TryParseColor(p[1], out var color) ||
                NormalizeExtensions(p[2]) is not { } extensions)
                return false;
            var c = Category(id);
            c.Place = place;
            c.Color = color;
            c.Extensions = extensions;
            return true;
        }

        switch (key)
        {
            case "sort":
                if (!Enum.TryParse<SortKind>(value, true, out var sort)) return false;
                Sort = sort; return true;
            case "order":
                if (value.Equals("ascending", StringComparison.OrdinalIgnoreCase))
                    Descending = false;
                else if (value.Equals("descending", StringComparison.OrdinalIgnoreCase))
                    Descending = true;
                else return false;
                return true;
            case "frame_order":
                if (!int.TryParse(value, out var frameOrder) || frameOrder < 0)
                    return false;
                _frameOrderVersion = frameOrder; return true;
            case "attribute_order":
                if (value == "system_hidden") AttributeOrder = AttributeOrder.SystemHiddenFirst;
                else if (value == "directory") AttributeOrder = AttributeOrder.DirectoryFirst;
                else return false;
                return true;
            case "name_by":
                if (value == "filename") NameByFullPath = false;
                else if (value == "full_path") NameByFullPath = true;
                else return false;
                return true;
            case "folder_first": return SetBool(x => FolderFirst = x);
            case "classification": return SetBool(x => Classification = x);
            case "name_only": return SetBool(x => NameOnly = x);
            case "saved_sort":
                if (!Enum.TryParse<SortKind>(value, true, out var savedSort)) return false;
                SavedSort = savedSort; return true;
            case "saved_order":
                if (value.Equals("ascending", StringComparison.OrdinalIgnoreCase))
                    SavedDescending = false;
                else if (value.Equals("descending", StringComparison.OrdinalIgnoreCase))
                    SavedDescending = true;
                else return false;
                return true;
            case "saved_folder_first": return SetBool(x => SavedFolderFirst = x);
            case "saved_classification": return SetBool(x => SavedClassification = x);
            case "show_hidden": return SetBool(x => ShowHidden = x);
            case "show_system": return SetBool(x => ShowSystem = x);
            case "column_size": return SetBool(x => ColumnSize = x);
            case "column_modified_date": return SetBool(x => ModifiedDate = x);
            case "column_modified_time": return SetBool(x => ModifiedTime = x);
            case "column_created_date": return SetBool(x => CreatedDate = x);
            case "column_created_time": return SetBool(x => CreatedTime = x);
            case "column_accessed_date": return SetBool(x => AccessedDate = x);
            case "column_accessed_time": return SetBool(x => AccessedTime = x);
            case "column_attributes": return SetBool(x => ColumnAttributes = x);
            case "separate_extension": return SetBool(x => SeparateExtension = x);
            case "auto_adjust": return SetBool(x => AutoAdjust = x);
            case "name_max":
                if (!int.TryParse(value, out var nameMax) || nameMax is < 1 or > 1000)
                    return false;
                NameMax = nameMax; return true;
            case "extension_max":
                if (!int.TryParse(value, out var extMax) || extMax is < 1 or > 1000)
                    return false;
                ExtensionMax = extMax; return true;
            case "size_format": return SetFormat(x => CompactSize = x);
            case "date_format": return SetFormat(x => CompactDate = x);
            case "time_format": return SetFormat(x => CompactTime = x);
            case "size_width": return SetWidth(x => SizeWidth = x);
            case "date_width": return SetWidth(x => DateWidth = x);
            case "time_width": return SetWidth(x => TimeWidth = x);
            case "attributes_width": return SetWidth(x => AttributesWidth = x);
            case "extension_width": return SetWidth(x => ExtensionWidth = x);
            case "viewer_font":
                if (value.Length > 100 || value.Any(char.IsControl)) return false;
                ViewerFont = value; return true;
            case "viewer_font_size":
                if (!int.TryParse(value, out var fontSize) ||
                    fontSize is < 6 or > 48)
                    return false;
                ViewerFontSize = fontSize; return true;
            case "viewer_wrap": return SetBool(x => ViewerWrap = x);
            case "font_size":
                if (!int.TryParse(value, out var mainFontSize) ||
                    mainFontSize is < 8 or > 32)
                    return false;
                FontSize = mainFontSize; return true;
            case "folder_suffix":
                // v0.1.22までの既定ハイフンを含め、廃止した項目は
                // 既存display.txtに残っていても黙って無視する。
                // フォルダは色とアイコンで分かる。次の保存でこの行も消える。
                return true;
            default: return false;
        }
    }

    // ---------- 並びだけの保存 ----------
    // SやF5／F6／F7で変えた並びは、その窓の記憶だけで終わらせない。
    // 以前はここが無く、display.txt へ書くのは設定窓だけだったため、
    // 終了して起動し直すと（新しい窓も）ファイルに残っていた名前順へ
    // 戻っていた。フォルダ移動そのものは窓の設定を触らない。
    // 書き換えるのは sort と order の行だけで、手で書いた他の行・
    // コメント・順序や、別の窓で決めた色や列は触らない。窓ごとに
    // 別々の並びにはできるままで、ファイルに残るのは最後に変えたもの。

    public static string RewriteSort(string? existing, SortKind sort,
        bool descending)
    {
        var sortLine = "sort=" + sort.ToString().ToLowerInvariant();
        var orderLine = "order=" + (descending ? "descending" : "ascending");
        if (string.IsNullOrWhiteSpace(existing))
            return "# REMUJP display.txt\r\n" +
                   "# The settings window writes this same file.\r\n" +
                   sortLine + "\r\n" + orderLine + "\r\nframe_order=2\r\n";
        var lines = new List<string>();
        var placedSort = false;
        var placedOrder = false;
        foreach (var raw in existing.Replace("\r\n", "\n")
                     .Replace('\r', '\n').Split('\n'))
        {
            if (IsSettingLine(raw, "sort"))
            {
                if (!placedSort) lines.Add(sortLine);
                placedSort = true; // 重なった行は最初の場所へ1つだけ
                continue;
            }
            if (IsSettingLine(raw, "order"))
            {
                if (!placedOrder) lines.Add(orderLine);
                placedOrder = true;
                continue;
            }
            lines.Add(raw);
        }
        while (lines.Count > 0 && lines[^1].Length == 0)
            lines.RemoveAt(lines.Count - 1);
        if (!placedSort) lines.Add(sortLine);
        if (!placedOrder) lines.Add(orderLine);
        return string.Join("\r\n", lines) + "\r\n";
    }

    private static bool IsSettingLine(string raw, string key)
    {
        var line = raw.Trim();
        if (line.Length == 0 || line[0] is '#' or ';') return false;
        var i = line.IndexOf('=');
        return i > 0 && line[..i].Trim()
            .Equals(key, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 今の並びだけを display.txt へ残す。一時ファイルへ書いてから
    /// 置く。書けない場所でも例外を外へ出さず、理由を返すだけ。
    /// </summary>
    public bool SaveSort(string path, out string? error)
    {
        error = null;
        string? temp = null;
        try
        {
            var folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
            Directory.CreateDirectory(folder);
            temp = Path.Combine(folder,
                ".display-" + Guid.NewGuid().ToString("N") + ".tmp");
            var existing = File.Exists(path) ? FilerConfig.ReadText(path) : null;
            File.WriteAllText(temp, RewriteSort(existing, Sort, Descending),
                new UTF8Encoding(false));
            File.Move(temp, path, overwrite: true);
            return true;
        }
        catch (Exception ex)
        {
            error = FilerCore.ShortError(ex);
            return false;
        }
        finally
        {
            try { if (temp is not null && File.Exists(temp)) File.Delete(temp); }
            catch { }
        }
    }

    // ---------- フォルダ優先だけの保存 ----------
    // Wキーで切り替えたフォルダ優先も、並びと同じくその場で
    // display.txt へ残す。書き換えるのは folder_first の行だけ。

    public static string RewriteFolderFirst(string? existing, bool folderFirst)
    {
        var line = "folder_first=" + (folderFirst ? "true" : "false");
        if (string.IsNullOrWhiteSpace(existing))
            return "# REMUJP display.txt\r\n" +
                   "# The settings window writes this same file.\r\n" +
                   line + "\r\n";
        var lines = new List<string>();
        var placed = false;
        foreach (var raw in existing.Replace("\r\n", "\n")
                     .Replace('\r', '\n').Split('\n'))
        {
            if (IsSettingLine(raw, "folder_first"))
            {
                if (!placed) lines.Add(line);
                placed = true; // 重なった行は最初の場所へ1つだけ
                continue;
            }
            lines.Add(raw);
        }
        while (lines.Count > 0 && lines[^1].Length == 0)
            lines.RemoveAt(lines.Count - 1);
        if (!placed) lines.Add(line);
        return string.Join("\r\n", lines) + "\r\n";
    }

    /// <summary>今のフォルダ優先だけを display.txt へ残す。SaveSort と同じ作り。</summary>
    public bool SaveFolderFirst(string path, out string? error)
    {
        error = null;
        string? temp = null;
        try
        {
            var folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
            Directory.CreateDirectory(folder);
            temp = Path.Combine(folder,
                ".display-" + Guid.NewGuid().ToString("N") + ".tmp");
            var existing = File.Exists(path) ? FilerConfig.ReadText(path) : null;
            File.WriteAllText(temp, RewriteFolderFirst(existing, FolderFirst),
                new UTF8Encoding(false));
            File.Move(temp, path, overwrite: true);
            return true;
        }
        catch (Exception ex)
        {
            error = FilerCore.ShortError(ex);
            return false;
        }
        finally
        {
            try { if (temp is not null && File.Exists(temp)) File.Delete(temp); }
            catch { }
        }
    }

    /// <summary>途中物へ書いてから付け替える。書いている最中に落ちても半分にしない。</summary>
    public void Save(string path)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(folder);
        var temp = Path.Combine(folder,
            ".display-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            File.WriteAllText(temp, Serialize(), new UTF8Encoding(false));
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { }
        }
    }
}
