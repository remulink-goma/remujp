using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace REMUJP;

/// <summary>
/// Windows側のファイル操作。コピー・移動の本体は Transfer.cs、
/// 完全削除は Deletion.cs（どちらも合成テストで確かめられる形）。
/// ここに残るのはゴミ箱、起動、関連付け、ブロックの印だけ。
/// </summary>
internal static class FileOps
{
    /// <summary>ゴミ箱へ。シェルに任せるので、リンクの先をたどることもない。</summary>
    public static OperationResult DeleteToRecycleBin(
        IReadOnlyList<FileEntry> items,
        Action<OperationProgress>? progress = null,
        CancellationToken token = default)
    {
        var problems = new List<string>();
        var done = 0;
        for (var i = 0; i < items.Count; i++)
        {
            if (token.IsCancellationRequested)
                return new OperationResult(done, problems, Cancelled: true);
            var item = items[i];
            try
            {
                progress?.Invoke(new OperationProgress(i + 1, items.Count,
                    item.Name, null, 0, 0, 0, 0, false,
                    SourcePath: item.FullPath));
            }
            catch { }
            if (item.IsParent)
            {
                problems.Add(L.F("itemProblem", item.Name, L.T("parentRowReason")));
                continue;
            }
            try
            {
                if (item.IsDirectory)
                    Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(
                        item.FullPath,
                        Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                        Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                else
                    Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(
                        item.FullPath,
                        Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                        Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                if (FileTransfer.Exists(item.FullPath))
                    problems.Add(L.F("itemProblem", item.Name, L.T("recycleRemains")));
                else done++;
            }
            catch (Exception ex)
            {
                problems.Add(L.F("itemProblem", item.Name, FileTransfer.Reason(ex)));
            }
        }
        return new OperationResult(done, problems, token.IsCancellationRequested);
    }

    /// <summary>$F=選択ファイル $P=表示中フォルダ $z=既存Zeroの場所 を開く。</summary>
    public static string Expand(string text, string? file, string folder, string? zeroDir)
    {
        var s = text;
        if (!string.IsNullOrEmpty(zeroDir))
            s = s.Replace("$z", zeroDir, StringComparison.OrdinalIgnoreCase);
        s = s.Replace("$P", Quote(folder), StringComparison.Ordinal);
        s = s.Replace("$F", file is null ? "" : Quote(file), StringComparison.Ordinal);
        s = s.Replace("%1", file is null ? "" : Quote(file), StringComparison.Ordinal);
        return s.Trim();
    }

    public static string Quote(string s) =>
        s.Contains(' ') || s.Contains('　') ? "\"" + s + "\"" : s;

    public static void Start(string command, string? args, string workDir)
    {
        var psi = new ProcessStartInfo
        {
            FileName = command.Trim().Trim('"'),
            Arguments = args ?? "",
            UseShellExecute = true,
        };
        try { if (Directory.Exists(workDir)) psi.WorkingDirectory = workDir; } catch { }
        Process.Start(psi);
    }

    public static void OpenWithWindows(string path, string workDir)
    {
        var psi = new ProcessStartInfo { FileName = path, UseShellExecute = true };
        try { if (Directory.Exists(workDir)) psi.WorkingDirectory = workDir; } catch { }
        Process.Start(psi);
    }

    /// <summary>Windowsの関連付けで開かせた結果。</summary>
    public enum WindowsOpen
    {
        Opened,
        /// <summary>Windowsに関連付けが無い。呼び側は内蔵表示等へ落としてよい。</summary>
        NoAssociation,
        /// <summary>関連付け以前の実エラー。落とさず理由を出す。</summary>
        Failed,
    }

    /// <summary>
    /// Windowsの既定アプリで開く。関連付けの有無をレジストリの推測で
    /// 判定せず、ShellExecuteExW に実際に開かせて結果で分ける。
    /// ユーザーごとの既定アプリ、ストアアプリ、動詞の違いまで含めて、
    /// エクスプローラーでダブルクリックした時と同じ判断をWindowsにさせるため。
    ///
    /// SEE_MASK_FLAG_NO_UI を付けるので、未知の拡張子でも「どのアプリで
    /// 開きますか」やエラーのダイアログで止まらず、関連付けなし
    /// （SE_ERR_NOASSOC / ERROR_NO_ASSOCIATION）が返るだけになる。
    /// 動詞は指定せず既定の動詞に任せる。
    /// </summary>
    public static WindowsOpen TryOpenWithWindowsAssociation(
        string path, string workDir, IntPtr owner, out string? error)
    {
        error = null;
        string? directory = null;
        try { if (Directory.Exists(workDir)) directory = workDir; } catch { }

        var info = new ShellExecuteInfo
        {
            cbSize = Marshal.SizeOf<ShellExecuteInfo>(),
            fMask = SeeMaskFlagNoUi | SeeMaskUnicode,
            hwnd = owner,
            lpVerb = null, // 既定の動詞
            lpFile = path,
            lpDirectory = directory,
            nShow = 1, // SW_SHOWNORMAL
        };
        try
        {
            if (ShellExecuteExW(ref info)) return WindowsOpen.Opened;
            var code = Marshal.GetLastWin32Error();
            if (code is 31 or 1155) return WindowsOpen.NoAssociation;
            error = new Win32Exception(code).Message;
            return WindowsOpen.Failed;
        }
        catch (Exception ex)
        {
            error = FilerCore.ShortError(ex);
            return WindowsOpen.Failed;
        }
    }

    private const uint SeeMaskFlagNoUi = 0x00000400;
    private const uint SeeMaskUnicode = 0x00004000;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShellExecuteInfo
    {
        public int cbSize;
        public uint fMask;
        public IntPtr hwnd;
        public string? lpVerb;
        public string? lpFile;
        public string? lpParameters;
        public string? lpDirectory;
        public int nShow;
        public IntPtr hInstApp;
        public IntPtr lpIDList;
        public string? lpClass;
        public IntPtr hkeyClass;
        public uint dwHotKey;
        public IntPtr hIconOrMonitor;
        public IntPtr hProcess;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShellExecuteExW(ref ShellExecuteInfo info);

    // ---------- インターネットから来た印（Zone.Identifier） ----------
    // 対象は常に本人が選んだ1ファイルの代替データストリームだけ。
    // Windowsのセキュリティ設定そのものには触らない。
    // ADSの実挙動はWindows実機でしか最終確認できない。

    /// <summary>印が無ければ text は null。読めなかった理由は error へ。</summary>
    public static bool TryReadZoneIdentifier(string path, out string? text, out string? error)
    {
        text = null;
        error = null;
        try
        {
            using var fs = new FileStream(MarkOfWeb.ZoneStreamPath(path),
                FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(fs);
            text = reader.ReadToEnd();
            return true;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException ||
                                   (ex.HResult & 0xFFFF) is 1 or 2 or 3 or 123)
        {
            return true; // 印なし（NTFSでない場所や、ストリームを持てない場所もここ）
        }
        catch (Exception ex)
        {
            error = FilerCore.ShortError(ex);
            return false;
        }
    }

    /// <summary>その1ファイルの Zone.Identifier ストリームだけを消す。</summary>
    public static bool TryRemoveZoneIdentifier(string path, out string? error)
    {
        error = null;
        try
        {
            if (DeleteFileW(MarkOfWeb.ZoneStreamPath(path))) return true;
            var code = Marshal.GetLastWin32Error();
            if (code is 2 or 3) return true; // もう無い
            error = new Win32Exception(code).Message;
            return false;
        }
        catch (Exception ex)
        {
            error = FilerCore.ShortError(ex);
            return false;
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteFileW(string path);
}
