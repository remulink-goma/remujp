using System.Globalization;

namespace REMUJP;

/// <summary>
/// 画面の言葉。翻訳は Strings.言語.cs に言語ごと一か所へまとめ、
/// 単一exeへ埋め込む。設定ファイル由来の表示名、ファイル名、パス、
/// コマンドはここを通さない（その人の書いたもののまま）。
///
/// 既定はWindowsの表示言語。対応がなければ英語。filer.txt の
/// language、環境変数 REMUJP_LANGUAGE、起動時の --language で明示も
/// できる。設定GUIは増やさない。Programが初期化する前の既定は日本語
/// （合成テストと、初期化前に起きた問題の表示のため）。
/// </summary>
public static class L
{
    public static readonly string[] Codes =
        { "ja", "en", "ko", "zh", "es", "pt", "fr", "de", "it", "nl", "hi", "ar", "id" };

    private static readonly Dictionary<string, string> Cultures = new()
    {
        ["ja"] = "ja-JP", ["en"] = "en-US", ["ko"] = "ko-KR", ["zh"] = "zh-CN",
        ["es"] = "es-ES", ["pt"] = "pt-BR", ["fr"] = "fr-FR", ["de"] = "de-DE",
        ["it"] = "it-IT", ["nl"] = "nl-NL", ["hi"] = "hi-IN", ["ar"] = "ar-SA",
        ["id"] = "id-ID",
    };

    private static readonly Dictionary<string, IReadOnlyDictionary<string, string>> Catalogs =
        new()
        {
            ["ja"] = StringsJa.Table, ["en"] = StringsEn.Table,
            ["ko"] = StringsKo.Table, ["zh"] = StringsZh.Table,
            ["es"] = StringsEs.Table, ["pt"] = StringsPt.Table,
            ["fr"] = StringsFr.Table, ["de"] = StringsDe.Table,
            ["it"] = StringsIt.Table, ["nl"] = StringsNl.Table,
            ["hi"] = StringsHi.Table, ["ar"] = StringsAr.Table,
            ["id"] = StringsId.Table,
        };

    public static string CurrentCode { get; private set; } = "ja";
    public static CultureInfo Culture { get; private set; } =
        CultureInfo.GetCultureInfo("ja-JP");
    public static bool IsRightToLeft => CurrentCode == "ar";

    public static IReadOnlyDictionary<string, string> Catalog(string code) =>
        Catalogs[Resolve(code, null)];

    /// <summary>
    /// 明示指定があればそれ（不明なら英語）、無ければ表示言語
    /// （対応がなければ英語）。zh-TW等も簡体字の表へ寄せる。
    /// </summary>
    public static string Resolve(string? requested, string? uiCulture)
    {
        static string? Supported(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            var primary = value.Trim().ToLowerInvariant()
                .Replace('_', '-').Split('-')[0];
            primary = primary switch
            {
                "jp" => "ja",
                "cn" => "zh",
                "in" => "id", // インドネシア語の旧コード
                _ => primary,
            };
            return Codes.Contains(primary) ? primary : null;
        }

        if (!string.IsNullOrWhiteSpace(requested))
            return Supported(requested) ?? "en";
        return Supported(uiCulture) ?? "en";
    }

    public static void Initialize(string? requested, string? uiCulture) =>
        Use(Resolve(requested, uiCulture));

    public static void Use(string code)
    {
        CurrentCode = Codes.Contains(code) ? code : "en";
        try { Culture = CultureInfo.GetCultureInfo(Cultures[CurrentCode]); }
        catch { Culture = CultureInfo.InvariantCulture; }
    }

    public static string T(string key) =>
        Catalogs[CurrentCode].TryGetValue(key, out var text) ? text
        : Catalogs["ja"].TryGetValue(key, out var ja) ? ja
        : key;

    /// <summary>件数・パス・理由の差し込み。順序は言語ごとの文が決める。</summary>
    public static string F(string key, params object?[] args)
    {
        try { return string.Format(Culture, T(key), args); }
        catch { return T(key); }
    }
}
