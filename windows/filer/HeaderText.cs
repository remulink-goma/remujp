using System.Globalization;

namespace REMUJP;

/// <summary>
/// 主画面の上部の並び。場所、選択中の名前、その詳細を同じ行へ
/// 詰め込むと、長い名前の後ろ（その２、解説、拡張子など）が
/// 真っ先に切れてしまう。名前には窓いっぱいの行を1つ渡し、
/// サイズ・日時・属性・マーク・件数・空きは次の行へ回す。
/// </summary>
internal static class HeaderLayout
{
    public const int RowCount = 3;
    public const int RowHeight = 26;
    public const int Height = RowCount * RowHeight;
    public const int PathRow = 0;
    public const int FileRow = 1;
    public const int DetailsRow = 2;
    // 場所と名前は、詳細行の列分けに邪魔されず窓いっぱいを使う。
    public const int FullWidthSpan = 3;
}

/// <summary>
/// 1行に入り切らない文字の中略。末尾を切る普通の省略では、
/// ファイル名で一番読みたい「その２」「解説」や拡張子、
/// パスで一番読みたい今のフォルダが消える。入り切らない時だけ
/// 真ん中を落とし、先頭と末尾を残す。測り方は画面側から渡すので、
/// ここはフォントや窓を持たずに確かめられる。
/// </summary>
internal static class HeaderText
{
    public const string Ellipsis = "…";

    public static string Fit(string? text, int maxWidth, Func<string, int> measure)
    {
        text ??= "";
        if (maxWidth <= 0 || text.Length == 0) return "";
        if (measure(text) <= maxWidth) return text;
        if (measure(Ellipsis) > maxWidth) return "";

        // サロゲートや結合文字の途中では切らない。
        var elements = new List<string>();
        var enumerator = StringInfo.GetTextElementEnumerator(text);
        while (enumerator.MoveNext()) elements.Add(enumerator.GetTextElement());
        if (elements.Count < 2) return Ellipsis;

        string Candidate(int head, int tail) =>
            string.Concat(elements.Take(head)) + Ellipsis +
            string.Concat(elements.Skip(elements.Count - tail));
        bool Fits(int head, int tail) =>
            head + tail < elements.Count && measure(Candidate(head, tail)) <= maxWidth;

        // まず先頭へ少し多めに幅を渡し、残りで末尾をできるだけ取る。
        // その後、測りの丸めで余った幅があれば末尾、先頭の順に足す。
        // 末尾は拡張子だけにならないよう、先に十分な分を確保する。
        var headBudget = Math.Max(0, (maxWidth - measure(Ellipsis)) * 11 / 20);
        var head = 0;
        while (head + 1 < elements.Count &&
               measure(string.Concat(elements.Take(head + 1))) <= headBudget)
            head++;
        var tail = 0;
        while (Fits(head, tail + 1)) tail++;
        while (Fits(head + 1, tail)) head++;

        // 極端に狭い窓でも、入るなら末尾の1文字は残す。
        if (tail == 0 && Fits(0, 1)) { head = 0; tail = 1; }
        return Candidate(head, tail);
    }
}
