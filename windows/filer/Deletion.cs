namespace REMUJP;

internal enum DeleteChoice { None, Permanent, RecycleBin, Cancel }

/// <summary>
/// Dの削除確認と完全削除。
///
/// 既存Zeroの手触りそのまま: Dで確認が出て、Yが完全削除、
/// Rがゴミ箱へ、N（とEsc）がキャンセル。本人はDの次にYを押すのが
/// 習慣になっているので、確認の形を勝手に安全側へ変えない。
/// その代わり、完全削除は本人がYと明示した時だけにし、
/// ジャンクション／シンボリックリンクの先はたどらず、
/// できなかったものは残して理由を報告する。
/// </summary>
internal static class Deletion
{
    /// <summary>確認画面の一文字。IMEを切った窓で受けるので素のキーが来る。</summary>
    public static DeleteChoice FromKey(char key) => char.ToUpperInvariant(key) switch
    {
        'Y' => DeleteChoice.Permanent,
        'R' => DeleteChoice.RecycleBin,
        'N' or '\x1b' => DeleteChoice.Cancel,
        _ => DeleteChoice.None,
    };

    public static OperationResult DeletePermanently(
        IReadOnlyList<FileEntry> items,
        Action<OperationProgress>? progress = null,
        CancellationToken token = default,
        FileOpHooks? hooks = null)
    {
        var problems = new List<string>();
        var done = 0;
        for (var i = 0; i < items.Count; i++)
        {
            if (token.IsCancellationRequested)
                return new OperationResult(done, problems, Cancelled: true);
            var item = items[i];
            var files = 0;
            void Report()
            {
                try
                {
                    progress?.Invoke(new OperationProgress(i + 1, items.Count,
                        item.Name, null, 0, 0, files, 0, false,
                        SourcePath: item.FullPath));
                }
                catch { }
            }
            Report();
            if (item.IsParent)
            {
                problems.Add(L.F("itemProblem", item.Name, L.T("parentRowReason")));
                continue;
            }
            var failures = new List<string>();
            try
            {
                DeleteOne(item.FullPath, failures, token, hooks,
                    () => { files++; if (files % 50 == 0) Report(); });
            }
            catch (OperationCanceledException)
            {
                return new OperationResult(done, problems, Cancelled: true);
            }
            catch (Exception ex)
            {
                failures.Add(FileTransfer.Reason(ex));
            }
            // 一部でも残ったら成功に数えない。残ったことは理由で分かる。
            if (failures.Count == 0 && !FileTransfer.Exists(item.FullPath)) done++;
            else
                problems.Add(L.F("itemProblem", item.Name,
                    (failures.Count > 0 ? failures[0] : L.T("stillRemains")) +
                    (failures.Count > 1 ? L.F("moreCountSuffix", failures.Count - 1) : "")));
        }
        return new OperationResult(done, problems, token.IsCancellationRequested);
    }

    private static void DeleteOne(
        string path, List<string> failures, CancellationToken token,
        FileOpHooks? hooks, Action deleted)
    {
        token.ThrowIfCancellationRequested();
        FileAttributes attrs;
        try { attrs = File.GetAttributes(path); }
        catch (Exception ex) { failures.Add(FileTransfer.Reason(ex)); return; }
        var isDir = (attrs & FileAttributes.Directory) != 0;
        var isLink = (attrs & FileAttributes.ReparsePoint) != 0;

        if (isDir && !isLink)
        {
            string[] children;
            try { children = Directory.GetFileSystemEntries(path); }
            catch (Exception ex) { failures.Add(FileTransfer.Reason(ex)); return; }
            foreach (var child in children)
                DeleteOne(child, failures, token, hooks, deleted);
            // 中が残っていれば、ここは空ではないので残る（それでよい）。
            try
            {
                if (hooks?.FailDelete?.Invoke(Path.GetFileName(path)) == true)
                    throw new IOException(L.T("couldNotDelete"));
                FileTransfer.ClearReadOnly(path);
                Directory.Delete(path, recursive: false);
            }
            catch (Exception ex)
            {
                if (Directory.Exists(path) && failures.Count == 0)
                    failures.Add(FileTransfer.Reason(ex));
            }
            return;
        }

        // ファイルと、リンク自体。リンクの先へは決して入らない。
        try
        {
            if (hooks?.FailDelete?.Invoke(Path.GetFileName(path)) == true)
                throw new IOException(L.T("couldNotDelete"));
            if (isDir) Directory.Delete(path, recursive: false); // ジャンクション自体
            else
            {
                try { File.Delete(path); }
                catch (UnauthorizedAccessException)
                {
                    // 読み取り専用だけは、本人がYと言った削除なので外して消す。
                    // アクセス権を取りに行ったり、使用中を強制解除したりはしない。
                    FileTransfer.ClearReadOnly(path);
                    File.Delete(path);
                }
            }
            deleted();
        }
        catch (Exception ex)
        {
            failures.Add(Path.GetFileName(path) + ": " + FileTransfer.Reason(ex));
        }
    }
}
