using System.Runtime.InteropServices;
using System.Text;

namespace REMUJP;

/// <summary>ドロップ先として選ばれた、動作中のアプリの窓。</summary>
public sealed record DropTargetWindow(IntPtr Handle, string Title);

/// <summary>
/// 動作中の窓の列挙と、選ばれた窓への WM_DROPFILES 送信。
/// ここだけがWin32を触る。判定は DropOpenRules 側。
/// </summary>
public static class DropOpenWindows
{
    private const int GwlExStyle = -20;
    private const int WsExAcceptFiles = 0x00000010;
    private const int WmDropFiles = 0x0233;
    private const uint GmemMoveable = 0x0002;
    private const uint GmemZeroInit = 0x0040;

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc proc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hwnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextW(IntPtr hwnd, StringBuilder text, int maxCount);

    [DllImport("user32.dll")]
    private static extern int GetWindowTextLengthW(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern int GetWindowLongW(IntPtr hwnd, int index);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool PostMessageW(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GlobalLock(IntPtr memory);

    [DllImport("kernel32.dll")]
    private static extern bool GlobalUnlock(IntPtr memory);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GlobalFree(IntPtr memory);

    /// <summary>ドロップを受け付ける他アプリの窓を、画面の重なり順に。</summary>
    public static IReadOnlyList<DropTargetWindow> Enumerate()
    {
        var own = (uint)Environment.ProcessId;
        var found = new List<DropTargetWindow>();
        EnumWindows((hwnd, _) =>
        {
            GetWindowThreadProcessId(hwnd, out var pid);
            var length = 0;
            string title = "";
            try { length = GetWindowTextLengthW(hwnd); } catch { }
            if (length > 0)
            {
                var sb = new StringBuilder(length + 1);
                if (GetWindowTextW(hwnd, sb, sb.Capacity) > 0) title = sb.ToString();
            }
            var info = new DropOpenRules.WindowInfo(
                title,
                IsWindowVisible(hwnd),
                (GetWindowLongW(hwnd, GwlExStyle) & WsExAcceptFiles) != 0,
                pid == own);
            if (DropOpenRules.Include(info))
                found.Add(new DropTargetWindow(hwnd, title));
            return true;
        }, IntPtr.Zero);
        return found;
    }

    /// <summary>
    /// 選ばれた窓へ対象パス一式をドロップとして送る。届けられなければ
    /// false（窓が消えた等）。メモリは相手が解放するのが WM_DROPFILES
    /// の約束なので、PostMessage が成功したらこちらでは触らない。
    /// </summary>
    public static bool Send(IntPtr hwnd, IReadOnlyList<string> paths)
    {
        if (hwnd == IntPtr.Zero || paths.Count == 0) return false;
        var data = DropOpenRules.BuildDropFiles(paths);
        var memory = GlobalAlloc(GmemMoveable | GmemZeroInit, (UIntPtr)data.Length);
        if (memory == IntPtr.Zero) return false;
        var locked = GlobalLock(memory);
        if (locked == IntPtr.Zero) { GlobalFree(memory); return false; }
        try { Marshal.Copy(data, 0, locked, data.Length); }
        finally { GlobalUnlock(memory); }
        if (PostMessageW(hwnd, WmDropFiles, memory, IntPtr.Zero)) return true;
        GlobalFree(memory);
        return false;
    }
}

/// <summary>
/// ドロップオープンの選択窓。Pyxisの実物に合わせ、説明1行と
/// アプリ名の一覧、OK／キャンセルだけの小さい窓にする。
/// Enter（とダブルクリック）がOK、Escがキャンセル。一覧が空でも
/// 窓は開き、選ぶものが無ければOKは何もしない（Pyxisと同じ）。
/// </summary>
internal static class DropOpenDialog
{
    public static DropTargetWindow? Show(
        IWin32Window owner, IReadOnlyList<DropTargetWindow> windows)
    {
        using var form = Theme.DarkForm(L.T("dropOpenTitle"), 680, 440);
        WindowMemory.Attach(form, "window-dropopen.txt", rememberSize: true);
        form.ImeMode = ImeMode.Disable;
        form.AcceptButton = null;
        form.CancelButton = null;

        var caption = new Label
        {
            Text = L.T("dropOpenLabel"),
            Dock = DockStyle.Fill, ForeColor = Theme.Fore,
            Padding = new Padding(10, 8, 10, 0),
        };
        var list = new ListBox
        {
            Dock = DockStyle.Fill, BackColor = Theme.Back, ForeColor = Theme.Fore,
            Font = Theme.Mono(12f), BorderStyle = BorderStyle.None,
            IntegralHeight = false, HorizontalScrollbar = true,
        };
        foreach (var window in windows) list.Items.Add(window.Title);
        if (windows.Count > 0) list.SelectedIndex = 0;

        DropTargetWindow? result = null;
        void Choose()
        {
            var i = list.SelectedIndex;
            if (i < 0 || i >= windows.Count)
            {
                // 選ぶものが無い時のOKは、黙って閉じるだけ（Pyxis実測）。
                form.DialogResult = DialogResult.Cancel;
                return;
            }
            result = windows[i];
            form.DialogResult = DialogResult.OK;
        }

        Button Make(string text, int width, Action click)
        {
            var b = new Button
            {
                Text = text, Width = Theme.ButtonWidth(text, width), Height = 38,
                TabStop = false,
                BackColor = Theme.BarBack, ForeColor = Theme.Fore,
                FlatStyle = FlatStyle.Flat, Font = Theme.Mono(11f),
                Margin = new Padding(10, 6, 0, 6),
            };
            b.Click += (_, _) => click();
            return b;
        }
        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft,
            BackColor = Theme.Back, Margin = new Padding(0), Padding = new Padding(0, 0, 10, 0),
        };
        buttons.Controls.Add(Make(L.T("cancel"), 150,
            () => form.DialogResult = DialogResult.Cancel));
        buttons.Controls.Add(Make(L.T("ok"), 150, Choose));

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3,
            BackColor = Theme.Back, Margin = new Padding(0), Padding = new Padding(0),
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));
        layout.Controls.Add(caption, 0, 0);
        layout.Controls.Add(list, 0, 1);
        layout.Controls.Add(buttons, 0, 2);
        form.Controls.Add(layout);

        form.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { Choose(); e.Handled = e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.Escape)
            {
                form.DialogResult = DialogResult.Cancel;
                e.Handled = e.SuppressKeyPress = true;
            }
        };
        list.DoubleClick += (_, _) => Choose();
        form.Shown += (_, _) => list.Focus();
        return form.ShowDialog(owner) == DialogResult.OK ? result : null;
    }
}
