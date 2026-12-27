using System.Globalization;

namespace REMUJP;

/// <summary>
/// 一覧に出ている更新日時だけを変える。作成・アクセス日時は触らず、
/// フォルダの中へも入らない。リンクは他の操作と同じく先をたどらない。
/// 読み取り専用を勝手に外すこともせず、OSに断られた理由を項目ごとに残す。
/// </summary>
internal static class FileTimestamp
{
    private static readonly string[] Formats =
    {
        "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd HH:mm",
        "yyyy/MM/dd HH:mm:ss", "yyyy/MM/dd HH:mm",
        "yyyy-M-d H:m:s", "yyyy-M-d H:m",
        "yyyy/M/d H:m:s", "yyyy/M/d H:m",
    };

    public static string FormatInput(DateTime value) =>
        value.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    /// <summary>
    /// 書いた通りの地元日時だけを受ける。国や表示言語で年月日の順が
    /// 変わる解釈はしない。存在しない日、24時、Windowsのファイル日時より
    /// 前の年は、窓を開いたまま直せるよう、ここで不正にする。
    /// </summary>
    public static bool TryParse(string? text, out DateTime value)
    {
        value = default;
        if (!DateTime.TryParseExact((text ?? "").Trim(), Formats,
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed) ||
            parsed.Year < 1601)
            return false;
        value = DateTime.SpecifyKind(parsed, DateTimeKind.Local);
        return true;
    }

    /// <summary>分かれた欄へ流し込む値。年・月・日・時・分・秒・ミリ秒。</summary>
    public static string[] Fields(DateTime value) => new[]
    {
        value.Year.ToString(CultureInfo.InvariantCulture),
        value.Month.ToString(CultureInfo.InvariantCulture),
        value.Day.ToString(CultureInfo.InvariantCulture),
        value.Hour.ToString(CultureInfo.InvariantCulture),
        value.Minute.ToString(CultureInfo.InvariantCulture),
        value.Second.ToString(CultureInfo.InvariantCulture),
        value.Millisecond.ToString("000", CultureInfo.InvariantCulture),
    };

    /// <summary>
    /// 分かれた欄から組み立てる。直したい欄だけ打てば、他は初期値の
    /// まま残る。不正なら badField にその欄を返し、窓は閉じずに
    /// その欄へ戻れる。2月30日は日、24時は時、1601年未満は年。
    /// </summary>
    public static bool TryAssemble(IReadOnlyList<string?>? fields,
        out DateTime value, out int badField)
    {
        value = default;
        badField = 0;
        if (fields is null || fields.Count != 7) return false;
        var limits = new[] { (1601, 9999), (1, 12), (1, 31),
            (0, 23), (0, 59), (0, 59), (0, 999) };
        var n = new int[7];
        for (var i = 0; i < 7; i++)
        {
            var text = (fields[i] ?? "").Trim();
            if (text.Length == 0 || !text.All(char.IsAsciiDigit) ||
                !int.TryParse(text, NumberStyles.None,
                    CultureInfo.InvariantCulture, out n[i]) ||
                n[i] < limits[i].Item1 || n[i] > limits[i].Item2)
            {
                badField = i;
                return false;
            }
        }
        if (n[2] > DateTime.DaysInMonth(n[0], n[1]))
        {
            badField = 2;
            return false;
        }
        value = new DateTime(n[0], n[1], n[2], n[3], n[4], n[5], n[6],
            DateTimeKind.Local);
        return true;
    }

    public static OperationResult Change(
        IReadOnlyList<FileEntry> selected, DateTime localTime,
        Action<OperationProgress> progress, CancellationToken token,
        Action<string, bool, DateTime>? setTime = null)
    {
        var items = selected.Where(x => !x.IsParent).ToArray();
        var problems = new List<string>();
        var done = 0;
        setTime ??= static (path, isDirectory, value) =>
        {
            if (isDirectory) Directory.SetLastWriteTime(path, value);
            else File.SetLastWriteTime(path, value);
        };

        for (var i = 0; i < items.Length; i++)
        {
            if (token.IsCancellationRequested)
                return new OperationResult(done, problems, Cancelled: true,
                    Unprocessed: items.Length - i);
            var item = items[i];
            progress(new OperationProgress(
                i + 1, items.Length, item.Name, null, 0, 0, 0, 0, false));
            try
            {
                // 一覧の古い種別ではなく、今の実物を見る。消えていれば
                // ここで理由になり、残りの対象はそのまま続ける。
                var attributes = File.GetAttributes(item.FullPath);
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                {
                    problems.Add(L.F("itemProblem", item.Name,
                        L.T("timestampLink")));
                    continue;
                }
                setTime(item.FullPath,
                    (attributes & FileAttributes.Directory) != 0, localTime);
                done++;
            }
            catch (Exception ex)
            {
                problems.Add(L.F("itemProblem", item.Name,
                    FileTransfer.Reason(ex)));
            }
        }
        return new OperationResult(done, problems,
            Cancelled: token.IsCancellationRequested);
    }
}

/// <summary>B／Ctrl+Bでクリップボードへ入れる文字。複数は1行1件。</summary>
internal static class SelectionText
{
    public static string ForItems(
        IEnumerable<FileEntry> items, bool fullPath) =>
        string.Join("\r\n", items.Where(x => !x.IsParent)
            .Select(x => fullPath ? x.FullPath : x.Name));
}

/// <summary>クリップボード完了窓を閉じるキー。音は出さない。</summary>
internal static class ClipboardNoticeRules
{
    public static bool ClosesWith(char key) =>
        key is '\r' or '\n' or '\x1b' or ' ';
}

/// <summary>
/// 下の行の並び。操作結果や失敗理由を先に置き、並び替えのような
/// 常時表示は最後にする。幅が足りない時に切れるのは常時表示の方で、
/// 「入れました」等の結果が後ろへ押し出されて見えなくならない。
/// </summary>
internal static class StatusLine
{
    public static string Compose(string operation, string notice, string message,
        string config, IEnumerable<string> filters, string sort) =>
        string.Join("    ", new[] { operation, notice, message, config }
            .Concat(filters).Append(sort)
            .Where(x => !string.IsNullOrEmpty(x)));

    /// <summary>結果・理由が出ている間は、上部にもある集計を右下から下げる。</summary>
    public static bool ShowSummary(string operation, string notice,
        string message, string config) =>
        string.IsNullOrEmpty(operation) && string.IsNullOrEmpty(notice) &&
        string.IsNullOrEmpty(message) && string.IsNullOrEmpty(config);
}
