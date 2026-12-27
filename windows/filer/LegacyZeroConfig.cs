using System.Text;
using System.Text.Json;

namespace REMUJP;

/// <summary>
/// 移行期間だけの予備: 既存ファイラーのJSON設定を読む所を、このファイルへ
/// まとめてある。REMUJP自身の正式な設定は txt で、txtがあればこちらは
/// 使わない。公開用ではこのファイルと、Config.cs の予備への呼び出し
/// （FindZeroConfigDir / ZeroFile / ParseZero* / ReadZeroEditor）を外す。
/// コンバーターはexeに入っていない。
/// </summary>
public sealed partial class FilerConfig
{
    private static readonly string[] ZeroFileNames =
        { "Jump.json", "Launcher.json", "Ext.json", "Zero.json" };

    /// <summary>
    /// 既存Zero設定のあるフォルダを探す。ネットワークは探さず、
    /// exeの近くと、任意の filer.txt が指した場所だけを見る。
    /// </summary>
    public static string? FindZeroConfigDir(string baseDir, string? hint = null)
    {
        var candidates = new List<string>();
        void Add(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            try
            {
                var full = Path.TrimEndingDirectorySeparator(
                    Environment.ExpandEnvironmentVariables(path.Trim()));
                if (full.Length > 0 &&
                    !candidates.Contains(full, StringComparer.OrdinalIgnoreCase))
                    candidates.Add(full);
            }
            catch { /* 変なパス1つで起動を止めない */ }
        }

        string? parent = null;
        try
        {
            parent = Directory.GetParent(Path.TrimEndingDirectorySeparator(baseDir))?.FullName;
        }
        catch { }

        Add(Path.Combine(baseDir, "config"));   // exeをZeroと同じ場所に置いた場合
        Add(baseDir);                            // 設定がexeと同居している場合
        if (parent is not null)
        {
            Add(Path.Combine(parent, "config")); // exeが1つ下のフォルダにある場合
            Add(parent);
        }
        Add(hint);
        if (!string.IsNullOrWhiteSpace(hint)) Add(Path.Combine(hint!, "config"));

        foreach (var dir in candidates)
        {
            try
            {
                if (ZeroFileNames.Any(name => File.Exists(Path.Combine(dir, name))))
                    return dir;
            }
            catch { /* 読めない候補は飛ばす */ }
        }
        return null;
    }

    private string? ZeroFile(string name)
    {
        if (string.IsNullOrWhiteSpace(ZeroConfigDir)) return null;
        try
        {
            var p = Path.Combine(ZeroConfigDir!, name);
            return File.Exists(p) ? p : null;
        }
        catch { return null; }
    }

    private static readonly JsonDocumentOptions JsonOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
    };

    /// <summary>
    /// 既存Zero設定を、Zero自身と同じくらい緩く読むための下ごしらえ。
    ///
    /// 実物の設定には、パス中の <c>\0</c> のような、厳密なJSONでは不正な
    /// エスケープが混じっていることがある。System.Text.Json にそのまま
    /// 渡すとファイル全体が読めなくなるので、文字列の中だけを1文字ずつ
    /// 走査し、有効なエスケープ（<c>\" \\ \/ \b \f \n \r \t \uXXXX</c>）は
    /// ペアのまま素通りさせ、それ以外の円マークは <c>\\</c> に直して
    /// リテラルな円マークとして読ませる。
    ///
    /// 正規表現で一括置換しないのは、<c>\\</c> のペアの後ろ半分を
    /// 次の文字と誤って組にして壊すから。コメント（// と /* */）の中の
    /// 引用符で文字列に入ったつもりにならないよう、コメントも見分ける。
    /// 文字列の外は1文字も触らない。末尾カンマとコメントは
    /// JsonDocumentOptions 側が受ける。
    /// </summary>
    public static string RelaxZeroJson(string json)
    {
        var sb = new StringBuilder(json.Length + 16);
        var i = 0;
        while (i < json.Length)
        {
            var c = json[i];

            // コメントはそのまま写す。中の引用符や円マークに反応しない。
            if (c == '/' && i + 1 < json.Length && json[i + 1] is '/' or '*')
            {
                var start = i;
                if (json[i + 1] == '/')
                {
                    i += 2;
                    while (i < json.Length && json[i] is not ('\n' or '\r')) i++;
                }
                else
                {
                    i += 2;
                    while (i < json.Length &&
                           !(json[i] == '*' && i + 1 < json.Length && json[i + 1] == '/')) i++;
                    i = Math.Min(json.Length, i + 2);
                }
                sb.Append(json, start, i - start);
                continue;
            }

            if (c != '"') { sb.Append(c); i++; continue; }

            // 文字列の中。
            sb.Append(c);
            i++;
            while (i < json.Length)
            {
                c = json[i];
                if (c == '"') { sb.Append(c); i++; break; }
                if (c != '\\') { sb.Append(c); i++; continue; }

                if (i + 1 >= json.Length)
                {
                    sb.Append(@"\\"); // 末尾の円マークもリテラルに
                    i++;
                    break;
                }

                var next = json[i + 1];
                if (next is '"' or '\\' or '/' or 'b' or 'f' or 'n' or 'r' or 't')
                {
                    sb.Append(json, i, 2); // 有効なペアはそのまま
                    i += 2;
                }
                else if (next == 'u' && i + 5 < json.Length &&
                         json.AsSpan(i + 2, 4).IndexOfAnyExcept(
                             "0123456789abcdefABCDEF") < 0)
                {
                    sb.Append(json, i, 6); // \uXXXX
                    i += 6;
                }
                else
                {
                    // \0 のような不正なエスケープ。円マークだけを
                    // リテラルにし、次の文字は普通の文字として残す。
                    sb.Append(@"\\");
                    i++;
                }
            }
        }
        return sb.ToString();
    }

    private static JsonDocument ParseZeroJson(string json) =>
        JsonDocument.Parse(RelaxZeroJson(json), JsonOptions);

    /// <summary>
    /// 既存Zeroの Jump.json / Launcher.json。
    /// [キー, 表示名, パス] か、3番目が配列なら束。末尾カンマも受ける。
    /// </summary>
    public static IReadOnlyList<MenuDef> ParseZeroMenu(string json, bool launcher)
    {
        using var doc = ParseZeroJson(json);
        return doc.RootElement.ValueKind == JsonValueKind.Array
            ? ParseZeroItems(doc.RootElement, launcher)
            : Array.Empty<MenuDef>();
    }

    private static IReadOnlyList<MenuDef> ParseZeroItems(JsonElement array, bool launcher)
    {
        var result = new List<MenuDef>();
        foreach (var el in array.EnumerateArray())
        {
            if (el.ValueKind != JsonValueKind.Array || el.GetArrayLength() < 2) continue;
            var key = Str(el, 0);
            var label = Str(el, 1);
            if (string.IsNullOrWhiteSpace(label)) continue;

            if (el.GetArrayLength() > 2 && el[2].ValueKind == JsonValueKind.Array)
            {
                result.Add(new MenuDef(key, label, Children: ParseZeroItems(el[2], launcher)));
                continue;
            }

            var value = Str(el, 2);
            if (string.IsNullOrWhiteSpace(value)) continue;
            result.Add(launcher
                ? new MenuDef(key, label, value, NullIfEmpty(Str(el, 3)), NullIfEmpty(Str(el, 4)))
                : new MenuDef(key, label, value));
        }
        return result;
    }

    /// <summary>既存Zeroの Ext.json。@view のような内蔵指定はそのまま残し、実行側で判断する。</summary>
    public static IReadOnlyList<AssocDef> ParseZeroExt(string json)
    {
        var result = new List<AssocDef>();
        using var doc = ParseZeroJson(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return result;

        foreach (var el in doc.RootElement.EnumerateArray())
        {
            if (el.ValueKind != JsonValueKind.Object) continue;
            if (!el.TryGetProperty("Ext", out var extEl)) continue;
            var ext = extEl.GetString() ?? "";
            foreach (var (jsonName, action) in new[]
                     { ("Enter", "Enter"), ("V", "V"), ("E", "E"), ("S_Enter", "ShiftEnter") })
            {
                if (!el.TryGetProperty(jsonName, out var a) || a.ValueKind != JsonValueKind.Array)
                    continue;
                var command = Str(a, 0);
                if (string.IsNullOrWhiteSpace(command)) continue;
                result.Add(new AssocDef(ext, action, command, NullIfEmpty(Str(a, 1))));
            }
        }
        return result;
    }

    public static string? ReadZeroEditor(string json)
    {
        using var doc = ParseZeroJson(json);
        if (doc.RootElement.TryGetProperty("Common", out var common) &&
            common.TryGetProperty("Edit", out var edit))
            return edit.GetString();
        return null;
    }

    private static string Str(JsonElement array, int i) =>
        i < array.GetArrayLength() && array[i].ValueKind == JsonValueKind.String
            ? array[i].GetString() ?? ""
            : "";

    private static string? NullIfEmpty(string s) => string.IsNullOrWhiteSpace(s) ? null : s;

}
