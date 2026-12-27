using System.Runtime.InteropServices;

namespace REMUJP;

/// <summary>
/// ショートカット（.lnk）の名前の決め方。Explorerの「ショートカット
/// の作成」と同じ形で、対象と同じフォルダに「名前 - ショートカット
/// .lnk」を作る。同名があれば (2), (3) と連番にして、既存のものを
/// 決して上書きしない。画面とCOMから分けて、合成テストで確かめる。
/// </summary>
public static class ShortcutRules
{
    public static string NewLinkPath(string folder, string targetName,
        bool isDirectory, Func<string, bool> exists)
    {
        var baseName = isDirectory ? targetName : StripExtension(targetName);
        if (baseName.Length == 0) baseName = targetName;
        var candidate = Path.Combine(folder, baseName + " - ショートカット.lnk");
        for (var n = 2; exists(candidate); n++)
            candidate = Path.Combine(folder,
                $"{baseName} - ショートカット ({n}).lnk");
        return candidate;
    }

    /// <summary>
    /// 末尾の拡張子を除く。「.gitignore」のようなドットで始まる名前は
    /// 拡張子ではなく名前そのものなので、そのまま返す。
    /// </summary>
    private static string StripExtension(string name)
    {
        var dot = name.LastIndexOf('.');
        return dot > 0 ? name[..dot] : name;
    }
}

/// <summary>
/// Gキーのショートカット作成。Explorerの右クリックメニューの
/// 「ショートカットの作成」はシェル側の項目で、メニュー自体が
/// 出せない環境では押す所が無い（2026-12-19実機: .batの
/// ショートカットを作ろうとしてメニュー構築が失敗した）。
/// Renameを本体へ横取りしているのと同じ考えで、作る所だけは
/// IShellLink で本体が直接作る。対象と同じフォルダに作り、
/// 作業フォルダもそこにする。失敗は止めずに集めて、終わってから
/// 一覧で出す（他の操作と同じ作法）。
/// </summary>
internal static class ShortcutCreation
{
    public static OperationResult Create(IReadOnlyList<FileEntry> items,
        Action<OperationProgress> progress, CancellationToken token)
    {
        var problems = new List<string>();
        var done = 0;
        for (var i = 0; i < items.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var item = items[i];
            progress(new OperationProgress(i + 1, items.Count, item.Name,
                null, 0, 0, 0, 0, false));
            if (item.IsParent)
            {
                problems.Add(L.F("itemProblem", item.Name,
                    L.T("parentRowReason")));
                continue;
            }
            try
            {
                var folder = Path.GetDirectoryName(item.FullPath) ?? "";
                var link = ShortcutRules.NewLinkPath(folder, item.Name,
                    item.IsDirectory,
                    p => File.Exists(p) || Directory.Exists(p));
                ShellLinkFile.Create(item.FullPath, link, folder);
                done++;
            }
            catch (Exception ex)
            {
                problems.Add(L.F("itemProblem", item.Name,
                    FileTransfer.Reason(ex)));
            }
        }
        return new OperationResult(done, problems);
    }
}

/// <summary>IShellLink で .lnk を書く薄い殻。COMはここに閉じる。</summary>
internal static class ShellLinkFile
{
    public static void Create(string targetPath, string linkPath,
        string workingDirectory)
    {
        object? link = null;
        try
        {
            var type = Type.GetTypeFromCLSID(
                new Guid("00021401-0000-0000-c000-000000000046"));
            link = Activator.CreateInstance(type!)
                ?? throw new InvalidOperationException("ShellLink");
            var shell = (IShellLinkW)link;
            Marshal.ThrowExceptionForHR(shell.SetPath(targetPath));
            if (workingDirectory.Length > 0)
                Marshal.ThrowExceptionForHR(
                    shell.SetWorkingDirectory(workingDirectory));
            Marshal.ThrowExceptionForHR(shell.SetShowCmd(1)); // SW_SHOWNORMAL
            var file = (IPersistFile)link;
            Marshal.ThrowExceptionForHR(file.Save(linkPath, true));
        }
        finally
        {
            if (link is not null)
            {
                try { Marshal.ReleaseComObject(link); } catch { }
            }
        }
    }

    [ComImport, Guid("000214f9-0000-0000-c000-000000000046"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        [PreserveSig] int GetPath(IntPtr file, int cch, IntPtr data, uint flags);
        [PreserveSig] int GetIDList(out IntPtr pidl);
        [PreserveSig] int SetIDList(IntPtr pidl);
        [PreserveSig] int GetDescription(IntPtr name, int cch);
        [PreserveSig] int SetDescription(string name);
        [PreserveSig] int GetWorkingDirectory(IntPtr dir, int cch);
        [PreserveSig] int SetWorkingDirectory(string dir);
        [PreserveSig] int GetArguments(IntPtr args, int cch);
        [PreserveSig] int SetArguments(string args);
        [PreserveSig] int GetHotkey(out short hotkey);
        [PreserveSig] int SetHotkey(short hotkey);
        [PreserveSig] int GetShowCmd(out int showCmd);
        [PreserveSig] int SetShowCmd(int showCmd);
        [PreserveSig] int GetIconLocation(IntPtr iconPath, int cch,
            out int iconIndex);
        [PreserveSig] int SetIconLocation(string iconPath, int iconIndex);
        [PreserveSig] int SetRelativePath(string relativePath, uint reserved);
        [PreserveSig] int Resolve(IntPtr hwnd, uint flags);
        [PreserveSig] int SetPath(string file);
    }

    [ComImport, Guid("0000010b-0000-0000-c000-000000000046"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPersistFile
    {
        [PreserveSig] int GetClassID(out Guid classId);
        [PreserveSig] int IsDirty();
        [PreserveSig] int Load(string fileName, uint mode);
        [PreserveSig] int Save(string fileName, bool remember);
        [PreserveSig] int SaveCompleted(string fileName);
        [PreserveSig] int GetCurFile(out IntPtr fileName);
    }
}
