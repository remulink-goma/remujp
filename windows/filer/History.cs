using System.Text;

namespace REMUJP;

/// <summary>
/// 入力履歴の種類。H（フォルダ）、Y（ワイルドカード）、F（検索）、
/// コピー・移動の行き先はそれぞれ別の履歴を持つ。コピーと移動の
/// 行き先は同じ履歴を分け合い、実際に使えた行き先だけはHの先頭にも入る。
/// </summary>
public enum InputHistoryKind
{
    Folder,
    Wildcard,
    Search,
    Destination,
}

/// <summary>
/// REMUJP自身の入力履歴。1行1件、新しい順のただのテキストで、
/// exeの隣の REMUJP_config の中に置く。既存ファイラーの設定や履歴には触らない。
///
/// 読めない・壊れている・書けない場合は、履歴なしとして本体を続ける。
/// 履歴は便利なだけで、起動や入力を止める理由にはしない。
/// </summary>
public static class InputHistory
{
    public const int Limit = 100;

    public static string FileName(InputHistoryKind kind) => kind switch
    {
        // フォルダ履歴は v0.1.3 までの history.txt をそのまま使う。
        InputHistoryKind.Folder => "history.txt",
        InputHistoryKind.Wildcard => "history-wildcard.txt",
        InputHistoryKind.Search => "history-search.txt",
        InputHistoryKind.Destination => "history-destination.txt",
        _ => "history.txt",
    };

    public static string PathFor(string baseDir, InputHistoryKind kind) =>
        ConfigFiles.PathFor(baseDir, FileName(kind));

    /// <summary>
    /// 保存された履歴を読む。空行、重複、NUL等の混じった半端な保存でも
    /// 例外にせず、使える行だけを新しい順のまま返す。
    /// 前後の空白はここでは落とさない（検索語では意味があることがある。
    /// フォルダとワイルドカードは、実行する側が先に整える）。
    /// </summary>
    public static IReadOnlyList<string> Parse(string? text, int limit = Limit)
    {
        if (string.IsNullOrEmpty(text) || limit <= 0) return Array.Empty<string>();
        var result = new List<string>();
        foreach (var raw in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            var line = raw.Replace("\0", "");
            if (string.IsNullOrWhiteSpace(line)) continue;
            if (result.Any(x => FilerCore.PathComparer.Equals(x, line))) continue;
            result.Add(line);
            if (result.Count >= limit) break;
        }
        return result;
    }

    public static string Format(IEnumerable<string> history) =>
        string.Join("\r\n", Parse(string.Join("\n", history)));

    /// <summary>
    /// 実行した入力を先頭へ足す。空や空白だけの入力は入れない。
    /// 同じものが既にあれば古い位置から消して先頭へ寄せ、上限で切るので、
    /// 履歴が無限に膨らまない。
    /// </summary>
    public static IReadOnlyList<string> Record(
        IEnumerable<string> history, string? value, int limit = Limit)
    {
        var clean = (value ?? "").Replace("\r", "").Replace("\n", "").Replace("\0", "");
        return string.IsNullOrWhiteSpace(clean)
            ? Parse(string.Join("\n", history), limit)
            : FilerCore.PushHistory(Parse(string.Join("\n", history), limit), clean, limit);
    }

    /// <summary>
    /// コピー・移動で実際に使えた行き先。行き先専用の履歴に加えて、
    /// Hの通常履歴の先頭にも入れる（コピーした先へHでそのまま
    /// 移動できるように）。重複はどちらの履歴でも先頭へ寄る。
    /// 呼ぶ時点は行き先が準備できた時で、行き先専用履歴と食い違わせ
    /// ない。キャンセルや、作れなかった・使えなかった行き先では
    /// 呼ばれない。全件スキップや転送の途中中止でも、行き先自体は
    /// 実際に使えた場所なので、専用履歴と同じく残る。
    /// </summary>
    public static (IReadOnlyList<string> Folder, IReadOnlyList<string> Destination)
        RecordDestination(IReadOnlyList<string> folder,
            IReadOnlyList<string> destination, string? path) =>
        (Record(folder, path), Record(destination, path));

    /// <summary>
    /// 読み込みが済んだ現在地をHの履歴へ入れるかどうかの判定。
    ///
    /// 前にこの窓で記録した場所と同じなら入れ直さない。コピー後の
    /// 読み直しや監視の更新で現在地が先頭へ戻ると、Hの先頭が
    /// コピー先でなくなってしまうため。別の場所へ移って戻って
    /// きた時は、前に記録した場所と違うので改めて先頭へ入る。
    /// 開けなかった場所（usable=false）は履歴へ入れないが、前に
    /// 見た場所としては覚えるので、そこから戻れば元の場所が入る。
    /// 履歴が変わらない時は渡された一覧そのものを返す。
    /// </summary>
    public static (IReadOnlyList<string> History, string? LastCurrent)
        RecordCurrent(IReadOnlyList<string> history, string? path,
            string? lastCurrent, bool usable = true)
    {
        if (string.IsNullOrWhiteSpace(path)) return (history, lastCurrent);
        if (lastCurrent is not null &&
            FilerCore.PathComparer.Equals(lastCurrent, path))
            return (history, lastCurrent);
        return (usable ? Record(history, path) : history, path);
    }

    public static IReadOnlyList<string> Load(string baseDir, InputHistoryKind kind)
    {
        try
        {
            var path = PathFor(baseDir, kind);
            if (!File.Exists(path)) return Array.Empty<string>();
            // 壊れたバイト列でも置換文字にして読み、例外にしない。
            return Parse(new UTF8Encoding(false).GetString(File.ReadAllBytes(path))
                .TrimStart('﻿'));
        }
        catch { return Array.Empty<string>(); }
    }

    /// <summary>
    /// 一時ファイルへ書いてから置き換える。書いている途中で落ちたり、
    /// 別プロセスと重なったりしても、半端な履歴を残しにくい。
    /// 書けなくても false を返すだけで、本体は止めない。
    /// </summary>
    public static bool Save(string baseDir, InputHistoryKind kind,
        IEnumerable<string> history)
    {
        var tmp = Path.Combine(ConfigFiles.DirectoryFor(baseDir),
            $".{FileName(kind)}.{Environment.ProcessId}.tmp");
        try
        {
            ConfigFiles.Ensure(baseDir);
            File.WriteAllText(tmp, Format(history), new UTF8Encoding(false));
            File.Move(tmp, PathFor(baseDir, kind), overwrite: true);
            return true;
        }
        catch
        {
            try { File.Delete(tmp); } catch { }
            return false;
        }
    }
}

/// <summary>
/// 入力欄と履歴一覧の間の位置だけを持つ。-1 は「自分で書いている文字」、
/// 0以上は履歴の何件目か（0が一番新しい）。
///
/// 下で履歴へ入り、上下で選ぶ。一番新しい履歴から上へ戻ると、
/// 書いていた文字がそのまま返る。履歴を呼び出してから書き換えたら、
/// それはもう自分の文字として扱うので、上下で書き換えを失わない。
/// </summary>
public sealed class HistoryCursor
{
    private readonly IReadOnlyList<string> _items;

    public HistoryCursor(IReadOnlyList<string> items, string draft = "")
    {
        _items = items;
        Draft = draft;
    }

    public string Draft { get; private set; }
    public int Index { get; private set; } = -1;

    /// <summary>自分で書き換えた。以後はその文字が下書きになる。</summary>
    public void Edited(string text)
    {
        Draft = text;
        Index = -1;
    }

    public string Move(int delta, string currentText)
    {
        if (_items.Count == 0)
        {
            Draft = currentText;
            Index = -1;
            return currentText;
        }
        if (Index < 0) Draft = currentText;
        Index = Math.Clamp(Index + delta, -1, _items.Count - 1);
        return Index < 0 ? Draft : _items[Index];
    }

    /// <summary>一覧を直接選んだ時。範囲外なら今の文字のまま。</summary>
    public string Select(int index, string currentText)
    {
        if (index < 0 || index >= _items.Count) return currentText;
        if (Index < 0) Draft = currentText;
        Index = index;
        return _items[Index];
    }
}
