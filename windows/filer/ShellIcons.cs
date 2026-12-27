using System.Runtime.InteropServices;

namespace REMUJP;

/// <summary>
/// 名前の左の小さいアイコン。関連付けされたアプリのものが出る。
///
/// 基本は安定と速さが先で、ファイルそのものは見に行かない。
/// SHGetFileInfo に「実物は無いものとして」（USEFILEATTRIBUTES）
/// 拡張子だけを渡し、フォルダと拡張子ごとに1回だけ取って覚える。
/// だからネットワーク先でも大量ファイルでも一覧は止まらず、
/// サムネイルも作らない。
///
/// 例外はプログラムとショートカット。Zeroの一覧では exe の中の
/// アイコンがそのまま小さく出るので、ローカルにある時だけ実物を
/// 読んで固有の絵を出す（パス＋更新日時＋大きさで覚える）。
/// Zeroと同じく、最初は種類のアイコンで出し、裏で1つずつ
/// 読み込んでは置き換えていく。ネットワーク先では種類の
/// アイコンのままにして、一覧が引っかからない方を取る。
/// 取れなければ文字だけの一覧が普通に出る。
/// </summary>
internal static class ShellIcons
{
    private const int Limit = 512;
    private const int OwnLimit = 2048;
    private static readonly Dictionary<string, Image?> Cache = new();
    private static readonly Dictionary<string, Image?> OwnCache = new();
    private static readonly HashSet<string> OwnPending = new();
    private static readonly Queue<(string Key, string Path)> OwnQueue = new();
    private static readonly AutoResetEvent OwnSignal = new(false);
    private static Thread? _ownWorker;

    /// <summary>固有アイコンが1つ届いた時に起きる。一覧は描き直す。</summary>
    public static event Action? IconReady;

    public static Image? Of(FileEntry item)
    {
        if (FilerCore.HasOwnIcon(item) && IsLocal(item.FullPath))
        {
            if (OwnIcon(item) is { } own) return own;
            // まだ届いていない間は種類のアイコンで出す（Zeroと同じ）。
        }
        var key = FilerCore.IconKey(item);
        lock (Cache)
        {
            if (Cache.TryGetValue(key, out var cached)) return cached;
            if (Cache.Count >= Limit) return null;
            var image = Fetch(key);
            Cache[key] = image; // 取れなかったことも覚え、描画のたびに聞かない
            return image;
        }
    }

    private static Image? OwnIcon(FileEntry item)
    {
        var key = item.FullPath + "|" + item.Modified.Ticks + "|" + item.Size;
        lock (OwnCache)
        {
            if (OwnCache.TryGetValue(key, out var cached)) return cached;
            if (OwnCache.Count < OwnLimit && OwnPending.Add(key))
            {
                OwnQueue.Enqueue((key, item.FullPath));
                StartOwnWorker();
                OwnSignal.Set();
            }
            return null;
        }
    }

    private static void StartOwnWorker()
    {
        if (_ownWorker is not null) return;
        _ownWorker = new Thread(OwnLoop)
        { IsBackground = true, Name = "REMUJP own icons" };
        _ownWorker.Start();
    }

    private static void OwnLoop()
    {
        while (true)
        {
            (string Key, string Path) job;
            lock (OwnCache)
            {
                if (OwnQueue.Count == 0)
                {
                    // 待つ間はロックを離す。起きたら取り直す。
                    job = default;
                }
                else job = OwnQueue.Dequeue();
            }
            if (job.Key is null)
            {
                OwnSignal.WaitOne();
                continue;
            }
            var image = FetchOwn(job.Path);
            lock (OwnCache)
            {
                OwnCache[job.Key] = image; // 取れなかったことも覚える
                OwnPending.Remove(job.Key);
            }
            if (image is not null)
            {
                try { IconReady?.Invoke(); } catch { }
            }
        }
    }

    private static bool IsLocal(string path)
    {
        try
        {
            if (path.StartsWith(@"\\", StringComparison.Ordinal)) return false;
            var root = Path.GetPathRoot(path);
            return root is null || GetDriveTypeW(root) != 4; // 4 = DRIVE_REMOTE
        }
        catch { return false; }
    }

    private static Image? FetchOwn(string path)
    {
        var info = new ShFileInfo();
        IntPtr result;
        try
        {
            result = SHGetFileInfoW(path, FileAttributeNormal,
                ref info, (uint)Marshal.SizeOf<ShFileInfo>(),
                ShgfiIcon | ShgfiSmallIcon);
        }
        catch { return null; }
        if (result == IntPtr.Zero || info.hIcon == IntPtr.Zero) return null;
        try
        {
            using var icon = Icon.FromHandle(info.hIcon);
            return icon.ToBitmap();
        }
        catch { return null; }
        finally { DestroyIcon(info.hIcon); }
    }

    /// <summary>
    /// ドライブバーの種別アイコン。GetDriveTypeで種別だけを聞き、絵は
    /// SHGetStockIconInfoのWindows標準ストックアイコンを使う。実ルートの
    /// アイコン、容量、準備状態、切断状態、メディアの中身は探らないので、
    /// ネットワークや光学メディアで待たされない。種別ごとに1回だけ取り、
    /// 取れなかったことも覚える。失敗すればボタンは文字だけで動く。
    /// </summary>
    public static Image? Drive(string root)
    {
        DriveKind kind;
        try { kind = DriveIconMap.FromWindowsType(GetDriveTypeW(root)); }
        catch { kind = DriveKind.Unknown; }
        var key = "<drive:" + kind + ">";
        lock (Cache)
        {
            if (Cache.TryGetValue(key, out var cached)) return cached;
            var image = FetchStock(DriveIconMap.StockIconId(kind));
            Cache[key] = image;
            return image;
        }
    }

    private static Image? FetchStock(int id)
    {
        var info = new ShStockIconInfo
        {
            cbSize = (uint)Marshal.SizeOf<ShStockIconInfo>(),
            szPath = "",
        };
        int result;
        try { result = SHGetStockIconInfo(id, ShgsiIcon | ShgsiSmallIcon, ref info); }
        catch { return null; }
        if (result < 0 || info.hIcon == IntPtr.Zero) return null;
        try
        {
            using var icon = Icon.FromHandle(info.hIcon);
            return icon.ToBitmap();
        }
        catch { return null; }
        finally { DestroyIcon(info.hIcon); }
    }

    private static Image? Fetch(string key)
    {
        var isDir = key == "<dir>";
        var dummy = isDir ? "folder" : key == "<file>" ? "file" : "file" + key;
        var info = new ShFileInfo();
        IntPtr result;
        try
        {
            result = SHGetFileInfoW(dummy,
                isDir ? FileAttributeDirectory : FileAttributeNormal,
                ref info, (uint)Marshal.SizeOf<ShFileInfo>(),
                ShgfiIcon | ShgfiSmallIcon | ShgfiUseFileAttributes);
        }
        catch { return null; }
        if (result == IntPtr.Zero || info.hIcon == IntPtr.Zero) return null;
        try
        {
            using var icon = Icon.FromHandle(info.hIcon);
            return icon.ToBitmap(); // 写しを覚えるので、ハンドルはすぐ返せる
        }
        catch { return null; }
        finally { DestroyIcon(info.hIcon); }
    }

    private const uint ShgfiIcon = 0x00000100;
    private const uint ShgfiSmallIcon = 0x00000001;
    private const uint ShgfiUseFileAttributes = 0x00000010;
    private const uint FileAttributeDirectory = 0x00000010;
    private const uint FileAttributeNormal = 0x00000080;
    private const uint ShgsiIcon = 0x00000100;
    private const uint ShgsiSmallIcon = 0x00000001;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShStockIconInfo
    {
        public uint cbSize;
        public IntPtr hIcon;
        public int iSysImageIndex;
        public int iIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szPath;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileInfo
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string szTypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfoW(
        string path, uint fileAttributes, ref ShFileInfo info, uint size, uint flags);

    [DllImport("shell32.dll")]
    private static extern int SHGetStockIconInfo(
        int stockIconId, uint flags, ref ShStockIconInfo info);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern uint GetDriveTypeW(string root);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr icon);
}
