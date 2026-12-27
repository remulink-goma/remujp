using System.ComponentModel;
using System.Runtime.InteropServices;

namespace REMUJP;

/// <summary>
/// Windows標準のプロパティ窓。独自に作り直さず、エクスプローラーで
/// 右クリック→プロパティした時と同じ窓をシェルに出させる。動画の
/// 長さ等の詳細、セキュリティ、関連付けの変更まで、Windows側の
/// ものをそのまま使えるため。Aの属性表示（ブロックの印を含む
/// 短い確認）とは別。
///
/// 1件は ShellExecuteEx に動詞 "properties" を渡す。エクスプローラー
/// の右クリックメニューと同じ経路で、確実に窓が出る。
/// 以前使っていた SHObjectProperties は、対象種別の定数を
/// 取り違えていた（SHOP_FILEPATH は 0x2 のところ、0x1＝
/// SHOP_PRINTERNAME を渡していた）ため、パスがプリンター名として
/// 解釈され、実機では窓が一切出なかった（v0.1.61まで）。
///
/// 複数マークは SHMultiFileProperties でエクスプローラーと同じ
/// 「まとめた」窓にする。複数用のデータはシェルのIDリスト
/// （CFSTR_SHELLIDLIST）でなければならないので、パスからPIDLを
/// 作り、デスクトップを根にしたデータオブジェクトをシェル自身に
/// 作らせる。まとめた窓が出せなければ、1件ずつ ShellExecuteEx で
/// 出す（窓は分かれるが、何も出ないよりよい）。カーソルの1件で
/// ごまかしたりはしない。
///
/// 安定が先なので、失敗はすべて理由を返して終わるだけ。例外を
/// 外へ出さず、取ったPIDLとCOMオブジェクトは失敗の途中でも返す。
/// 呼び出し側は理由をステータス行に出すので、無言で終わらない。
/// ただしプロパティ窓そのものと、そこへ載るシェル拡張はWindows
/// 側の仕事で、実画面の確認はWindows実機でしかできない。
/// </summary>
internal static class ShellProperties
{
    /// <summary>1件の窓を出す操作。テストで差し替えられる形にしてある。</summary>
    internal delegate bool ShowOneOperation(IntPtr owner, string path,
        out string? error);

    /// <summary>複数をまとめた窓を出す操作。同上。</summary>
    internal delegate bool ShowMultiOperation(
        IReadOnlyList<string> paths, out string? error);

    /// <summary>出せたら true。出せなければ理由（分かれば）を error へ。</summary>
    public static bool TryShow(IntPtr owner, IReadOnlyList<string> paths,
        out string? error) =>
        TryShow(owner, paths, TryShowOneNative, TryShowMultiNative,
            out error);

    /// <summary>
    /// 進め方。1件はそのまま1件用へ。複数はまずまとめた窓を試し、
    /// 出せなければ1件ずつ出す。全件出れば成功。1件でも出なければ
    /// 失敗として、その理由を返す（出た窓はそのまま残る）。
    /// </summary>
    internal static bool TryShow(IntPtr owner, IReadOnlyList<string> paths,
        ShowOneOperation showOne, ShowMultiOperation showMulti,
        out string? error)
    {
        error = null;
        if (paths.Count == 0) return false;
        if (paths.Count == 1) return showOne(owner, paths[0], out error);
        if (showMulti(paths, out error)) return true;
        var combinedError = error;
        string? lastError = null;
        var shown = 0;
        foreach (var path in paths)
        {
            if (showOne(owner, path, out var oneError)) shown++;
            else if (oneError is not null) lastError = oneError;
        }
        if (shown == paths.Count) { error = null; return true; }
        error = lastError ?? combinedError;
        return false;
    }

    /// <summary>ShellExecuteEx（動詞 "properties"）で1件の窓を出す。</summary>
    private static bool TryShowOneNative(IntPtr owner, string path,
        out string? error)
    {
        error = null;
        try
        {
            var info = new ShellExecuteInfo
            {
                Size = Marshal.SizeOf<ShellExecuteInfo>(),
                Mask = SeeMaskInvokeIdList,
                Hwnd = owner,
                Verb = PropertiesVerb,
                File = path,
                Show = SwShowNormal,
            };
            if (ShellExecuteEx(ref info)) return true;
            var code = Marshal.GetLastWin32Error();
            if (code != 0) error = new Win32Exception(code).Message;
            return false;
        }
        catch (Exception ex)
        {
            error = FilerCore.ShortError(ex);
            return false;
        }
    }

    /// <summary>SHMultiFileProperties でまとめた窓を出す。</summary>
    private static bool TryShowMultiNative(IReadOnlyList<string> paths,
        out string? error)
    {
        error = null;
        var pidls = new IntPtr[paths.Count];
        var desktop = IntPtr.Zero;
        var data = IntPtr.Zero;
        try
        {
            for (var i = 0; i < paths.Count; i++)
            {
                pidls[i] = ILCreateFromPathW(paths[i]);
                // 消えた場所や長すぎるパスではPIDLが作れない。
                // 一部だけで黙って出さず、失敗として返す。
                if (pidls[i] == IntPtr.Zero)
                {
                    error = Reason(EFail);
                    return false;
                }
            }

            // デスクトップは空のIDリスト（終わりの印の2バイトだけ）。
            // 絶対PIDLはデスクトップからの相対でもあるので、別の
            // フォルダのものが混じっても同じ形で渡せる。
            desktop = Marshal.AllocHGlobal(2);
            Marshal.WriteInt16(desktop, 0);

            var iid = IidDataObject;
            var hr = SHCreateDataObject(desktop, (uint)pidls.Length, pidls,
                IntPtr.Zero, ref iid, out data);
            if (hr < 0 || data == IntPtr.Zero)
            {
                error = Reason(hr);
                return false;
            }
            hr = SHMultiFileProperties(data, 0);
            if (hr < 0) error = Reason(hr);
            return hr >= 0;
        }
        catch (Exception ex)
        {
            error = FilerCore.ShortError(ex);
            return false;
        }
        finally
        {
            if (data != IntPtr.Zero) Marshal.Release(data);
            if (desktop != IntPtr.Zero) Marshal.FreeHGlobal(desktop);
            foreach (var pidl in pidls)
                if (pidl != IntPtr.Zero) ILFree(pidl);
        }
    }

    private static string? Reason(int hr) =>
        hr < 0 ? Marshal.GetExceptionForHR(hr)?.Message : null;

    private const int EFail = unchecked((int)0x80004005);

    // ShellExecuteEx の動詞とマスク。相互運用の定数の取り違えが
    // 今回の不具合の元なので、テストでも値を固定してある。
    internal const string PropertiesVerb = "properties";
    internal const uint SeeMaskInvokeIdList = 0x0000000C;
    private const int SwShowNormal = 1;

    private static readonly Guid IidDataObject =
        new("0000010e-0000-0000-c000-000000000046");

    /// <summary>SHELLEXECUTEINFOW。並びと大きさが要（64ビットで112バイト）。</summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct ShellExecuteInfo
    {
        public int Size;
        public uint Mask;
        public IntPtr Hwnd;
        [MarshalAs(UnmanagedType.LPWStr)] public string? Verb;
        [MarshalAs(UnmanagedType.LPWStr)] public string? File;
        [MarshalAs(UnmanagedType.LPWStr)] public string? Parameters;
        [MarshalAs(UnmanagedType.LPWStr)] public string? Directory;
        public int Show;
        public IntPtr InstApp;
        public IntPtr IdList;
        [MarshalAs(UnmanagedType.LPWStr)] public string? Class;
        public IntPtr KeyClass;
        public uint HotKey;
        public IntPtr IconMonitor; // hIcon と hMonitor の共用体
        public IntPtr Process;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShellExecuteEx(ref ShellExecuteInfo info);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr ILCreateFromPathW(string path);

    [DllImport("shell32.dll")]
    private static extern void ILFree(IntPtr pidl);

    [DllImport("shell32.dll")]
    private static extern int SHCreateDataObject(
        IntPtr pidlFolder, uint cidl,
        [In] IntPtr[] apidl, IntPtr dataInner,
        ref Guid riid, out IntPtr ppv);

    [DllImport("shell32.dll")]
    private static extern int SHMultiFileProperties(
        IntPtr dataObject, uint flags);
}
