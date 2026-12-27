using System.Text;

namespace REMUJP;

/// <summary>テキスト表示用に読んだ結果。Binaryなら本文は無い。</summary>
public sealed record ViewerContent(
    string? Text, string EncodingName, bool Binary, bool Truncated);

/// <summary>
/// テキスト表示の中身だけ（窓なしでテストできる形）。昔のビューアーが
/// 別DLLで日本語コードを変換していた部分は、今の日常に要る形に絞る。
/// BOMがあればそれに従い、無ければ厳密なUTF-8を試し、だめなら表示言語の
/// 昔のコードページ（日本語ならCP932＝Shift_JIS）へ落とす。コードページの
/// 取り方は書庫の古い名前（Archive）と同じ仕組みを分け合う。
/// BOM無しUTF-16の推測はしない（NULがあるのでバイナリ扱いになる）。
/// 推測を増やすほど、普通のファイルで外す口が増えるため。
/// </summary>
public static class ViewerText
{
    /// <summary>
    /// 安全上限。日常のテキストは最後まで読める大きさで、表示部品が
    /// 固まるほど巨大なものだけ先頭で切って、その旨を本文の末尾に書く。
    /// 別プロセスなので、重くても本体は巻き込まれない。
    /// </summary>
    public const long LimitBytes = 32L * 1024 * 1024;

    public const string ViewArgument = "--view";

    /// <summary>
    /// 表示言語の昔のコードページ。書庫の古い名前とテキスト表示で
    /// 同じ取り方をし、言語に昔の表が無い時の落とし先だけ呼び側が決める
    /// （書庫は437、テキストは1252）。取れなければUTF-8。
    /// </summary>
    public static Encoding LegacyEncoding(int fallbackCodePage)
    {
        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(L.CurrentCode switch
            {
                "ja" => 932, "ko" => 949, "zh" => 936, _ => fallbackCodePage,
            });
        }
        catch { return Encoding.UTF8; }
    }

    private static string LegacyName => L.CurrentCode switch
    {
        "ja" => "Shift_JIS", "ko" => "CP949", "zh" => "GBK",
        _ => "Windows-1252",
    };

    /// <summary>ファイルを読む。読めない時は例外を呼び側へ（理由を出すため）。</summary>
    public static ViewerContent Read(string path, long limit = LimitBytes)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete);
        // 上限+1バイトまで読んで、切ったかどうかを実物で決める。
        // 読んでいる最中に伸び縮みしても、読めた分だけで判断する。
        var buffer = new byte[(int)Math.Min(limit + 1, Math.Max(0, fs.Length))];
        var read = 0;
        while (read < buffer.Length)
        {
            var n = fs.Read(buffer, read, buffer.Length - read);
            if (n == 0) break;
            read += n;
        }
        var truncated = read > limit;
        var bytes = buffer.AsSpan(0, (int)Math.Min(read, limit)).ToArray();
        // 長さが先に分からない相手でも、まだ続きがあるかは1バイトで分かる。
        if (!truncated && read == limit && fs.ReadByte() >= 0) truncated = true;
        return Decode(bytes, truncated);
    }

    public static ViewerContent Decode(byte[] bytes, bool truncated = false)
    {
        ViewerContent Done(string text, string name) =>
            text.Contains('\0')
                ? new(null, name, true, truncated)
                : new(Normalize(text), name, false, truncated);

        // BOMがあるものは宣言どおり。壊れたバイトは置換文字で残し、落とさない。
        if (bytes.AsSpan().StartsWith(new byte[] { 0xEF, 0xBB, 0xBF }))
            return Done(new UTF8Encoding(false).GetString(bytes, 3, bytes.Length - 3),
                "UTF-8");
        if (bytes.AsSpan().StartsWith(new byte[] { 0xFF, 0xFE, 0x00, 0x00 }))
            return Done(Encoding.UTF32.GetString(bytes, 4, Whole(bytes.Length - 4, 4)),
                "UTF-32");
        if (bytes.AsSpan().StartsWith(new byte[] { 0x00, 0x00, 0xFE, 0xFF }))
            return Done(new UTF32Encoding(true, false)
                .GetString(bytes, 4, Whole(bytes.Length - 4, 4)), "UTF-32");
        if (bytes.AsSpan().StartsWith(new byte[] { 0xFF, 0xFE }))
            return Done(Encoding.Unicode.GetString(bytes, 2, Whole(bytes.Length - 2, 2)),
                "UTF-16");
        if (bytes.AsSpan().StartsWith(new byte[] { 0xFE, 0xFF }))
            return Done(Encoding.BigEndianUnicode
                .GetString(bytes, 2, Whole(bytes.Length - 2, 2)), "UTF-16");

        if (bytes.Contains((byte)0)) return new(null, "", true, truncated);

        // 厳密なUTF-8で読めればUTF-8。上限で切った時に末尾の1文字が
        // 途中で切れているだけなら、その数バイトを捨てて読み直す。
        // ここを怠ると、大きいUTF-8が丸ごとShift_JIS扱いで化ける。
        var strict = new UTF8Encoding(false, throwOnInvalidBytes: true);
        for (var drop = 0; drop <= (truncated ? 3 : 0) && drop <= bytes.Length; drop++)
        {
            try
            {
                return Done(strict.GetString(bytes, 0, bytes.Length - drop), "UTF-8");
            }
            catch (DecoderFallbackException) { }
        }
        return Done(LegacyEncoding(1252).GetString(bytes), LegacyName);
    }

    private static int Whole(int length, int unit) =>
        Math.Max(0, length - length % unit);

    /// <summary>改行は表示部品の形に揃える。末尾の改行は足さない。</summary>
    public static string Normalize(string text) =>
        text.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", "\r\n");

    /// <summary>
    /// 大文字小文字を問わない検索。次は from から先、無ければ先頭へ回る。
    /// 前は from より前、無ければ末尾へ回る。どこにも無ければ-1。
    /// 正規表現や大小の区別は持たない（日常の表示には要らない）。
    /// </summary>
    public static int Find(string text, string query, int from, bool forward)
    {
        if (text.Length == 0 || query.Length == 0 || query.Length > text.Length)
            return -1;
        if (forward)
        {
            var start = Math.Clamp(from, 0, text.Length);
            var at = start < text.Length
                ? text.IndexOf(query, start, StringComparison.OrdinalIgnoreCase)
                : -1;
            return at >= 0 ? at
                : text.IndexOf(query, 0, StringComparison.OrdinalIgnoreCase);
        }
        var before = Math.Clamp(from, 0, text.Length);
        var hit = before > 0
            ? text.LastIndexOf(query, before - 1, before,
                StringComparison.OrdinalIgnoreCase)
            : -1;
        return hit >= 0 ? hit
            : text.LastIndexOf(query, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>1から数えた行の頭の位置。行き過ぎたら最後の行。</summary>
    public static int LineStart(string text, int line)
    {
        if (line <= 1 || text.Length == 0) return 0;
        var at = 0;
        for (var n = 1; n < line; n++)
        {
            var next = text.IndexOf('\n', at);
            if (next < 0) return at;
            at = next + 1;
        }
        return Math.Min(at, text.Length);
    }
}
