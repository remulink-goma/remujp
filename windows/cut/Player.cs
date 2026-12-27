using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

// 窓の中の再生。ffmpegが絵(rawvideo)と音(pcm)をパイプで出し、
// 絵は同じ窓に自前描画、音はwaveOut。シークしても窓は消えず、
// 新しい絵が来るまで直前の絵を出したままにする。
// 時計は音の再生位置(waveOutGetPosition)。絵はその時刻に合うものを出す。

class VideoView : Control
{
    Bitmap? frame;
    public VideoView() { DoubleBuffered = true; BackColor = Color.FromArgb(12, 12, 12); }

    public void SetFrame(byte[] bgr, int w, int h)
    {
        if (InvokeRequired) { BeginInvoke(() => SetFrame(bgr, w, h)); return; }
        var bmp = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
        var d = bmp.LockBits(new Rectangle(0, 0, w, h),
            System.Drawing.Imaging.ImageLockMode.WriteOnly, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
        int row = w * 3;
        for (int y = 0; y < h; y++) Marshal.Copy(bgr, y * row, d.Scan0 + y * d.Stride, row);
        bmp.UnlockBits(d);
        var old = frame; frame = bmp; old?.Dispose();
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (frame == null)
        {
            using var b = new SolidBrush(Color.Gray);
            e.Graphics.DrawString(L.T("viewHint"), Font, b, 16, Height / 2 - 10);
            return;
        }
        double s = Math.Min((double)Width / frame.Width, (double)Height / frame.Height);
        int w = (int)(frame.Width * s), h = (int)(frame.Height * s);
        e.Graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.Bilinear;
        e.Graphics.DrawImage(frame, (Width - w) / 2, (Height - h) / 2, w, h);
    }
}

// クリックした場所へそのまま飛び、ドラッグに数字が追従するバー。
// 標準TrackBarは (1)バーをクリックしてもLargeChange(既定0.5秒)しか動かない
// (2)再生位置の更新がつまみを毎回引き戻す、ので使わない。
class SeekBar : Control
{
    public double Maximum = 1;
    double val;
    public bool Scrubbing { get; private set; }
    public event Action<double>? Scrubbed;    // ドラッグ中
    public event Action<double>? Seeked;      // 離した / キー
    const int Pad = 12;

    public SeekBar() { DoubleBuffered = true; TabStop = true; BackColor = Color.Black; Cursor = Cursors.Hand; }
    public double Value
    {
        get => val;
        set { double v = Math.Clamp(value, 0, Math.Max(0, Maximum)); if (Math.Abs(v - val) > 0.0005) { val = v; Invalidate(); } }
    }
    double FromX(int x) => Maximum * Math.Clamp((double)(x - Pad) / Math.Max(1, Width - 2 * Pad), 0, 1);

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);   // 再生中だったかを外側が先に控える
        if (e.Button != MouseButtons.Left) return;
        Focus(); Scrubbing = true; Capture = true;
        val = FromX(e.X); Invalidate(); Scrubbed?.Invoke(val);
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (!Scrubbing) return;
        val = FromX(e.X); Invalidate(); Scrubbed?.Invoke(val);
    }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (!Scrubbing) return;
        Scrubbing = false; Capture = false;
        val = FromX(e.X); Invalidate(); Seeked?.Invoke(val);
    }
    protected override bool IsInputKey(Keys k) => k is Keys.Left or Keys.Right or Keys.PageUp or Keys.PageDown || base.IsInputKey(k);
    protected override void OnKeyDown(KeyEventArgs e)
    {
        double d = e.KeyCode switch { Keys.Left => -1, Keys.Right => 1, Keys.PageDown => -10, Keys.PageUp => 10, _ => 0 };
        if (d != 0) { Value = val + d; Seeked?.Invoke(val); e.Handled = true; return; }
        base.OnKeyDown(e);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        int y = Height / 2, x0 = Pad, x1 = Width - Pad;
        using (var p = new Pen(Color.FromArgb(90, 90, 90), 6)) g.DrawLine(p, x0, y, x1, y);
        int x = x0 + (int)((x1 - x0) * (Maximum > 0 ? val / Maximum : 0));
        using (var p = new Pen(Color.Cyan, 6)) g.DrawLine(p, x0, y, x, y);
        using var b = new SolidBrush(Scrubbing ? Color.Yellow : Color.White);
        g.FillEllipse(b, x - 10, y - 10, 20, 20);
    }
}

class Player
{
    public const int SR = 48000;
    readonly VideoView view;
    readonly Action<string> say;
    int gen;
    Process? vff, aff;
    WaveOut? wave;
    Stopwatch? fallback;
    public bool Playing { get; private set; }
    public double From, To;
    public event Action? Ended;
    readonly Queue<(double t, byte[] b)> frames = new();
    int vw, vh;
    bool audioDone;

    public Player(VideoView v, Action<string> s) { view = v; say = s; }
    static string N(double x) => x.ToString("0.000000", CultureInfo.InvariantCulture);

    public double Clock => wave != null ? wave.PositionSeconds : fallback?.Elapsed.TotalSeconds ?? 0;
    public double Pos => Math.Min(To, From + Clock);

    static Process Start(string exe, IEnumerable<string> args)
    {
        var psi = new ProcessStartInfo(exe)
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        var p = Process.Start(psi)!;
        _ = Task.Run(() => { try { p.StandardError.ReadToEnd(); } catch { } });
        return p;
    }

    // 正確な開始: -copyts + 出力側の-ss(絶対pts)。普通の-ssはコンテナ開始時刻ぶんずれる
    static List<string> SeekArgs(Info info, string src, double a) => new()
    { "-v", "error", "-ss", N(Math.Max(0, info.Abs(a) - 2)), "-copyts", "-i", src, "-ss", N(info.Abs(a)) };

    void Size(Info info)
    {
        // 解像度は再生窓の大きさに追随する(窓を広げたら絵も大きく・細かく出す)
        double capW = Math.Clamp(view.Width, 640, 1920);
        double capH = Math.Clamp(view.Height, 360, 1080);
        double s = Math.Min(capW / info.Width, capH / info.Height);
        vw = Math.Max(2, (int)Math.Round(info.Width * s / 2) * 2);
        vh = Math.Max(2, (int)Math.Round(info.Height * s / 2) * 2);
    }

    public void Play(Tools tools, string src, Info info, double a, double b)
    {
        Stop(keepFrame: true);
        int g = ++gen;
        From = a; To = b; audioDone = false; Size(info);
        lock (frames) frames.Clear();
        try { wave = new WaveOut(SR); fallback = null; }
        catch (Exception ex) { wave = null; fallback = Stopwatch.StartNew(); say(L.F("noAudioOut", ex.Message)); }
        Playing = true;

        var va = SeekArgs(info, src, a);
        va.AddRange(new[] { "-t", N(b - a), "-map", "0:v:0", "-vf", $"scale={vw}:{vh}",
            "-pix_fmt", "bgr24", "-f", "rawvideo", "-" });
        vff = Start(tools.Ffmpeg, va);
        var vproc = vff; int fsize = vw * vh * 3;
        int startFrame = info.FrameFrom(a);
        // k番目に届く絵の、区間頭からの実時刻(フレームの実ptsから)
        double Tag(long k) => info.AbsFrame((int)Math.Min(startFrame + k, info.Frames)) - info.T0 - a;
        _ = Task.Run(() =>
        {
            var st = vproc.StandardOutput.BaseStream;
            long n = 0;
            try
            {
                while (g == gen)
                {
                    // 時計より先へ読みすぎない(パイプが詰まってffmpegが待つだけ)
                    while (g == gen && Tag(n) > Clock + 1.0) Thread.Sleep(20);
                    if (g != gen) break;
                    var buf = new byte[fsize]; int got = 0;
                    while (got < fsize) { int x = st.Read(buf, got, fsize - got); if (x == 0) break; got += x; }
                    if (got < fsize) break;
                    lock (frames) frames.Enqueue((Tag(n), buf));
                    n++;
                }
            }
            catch { }
        });

        if (wave != null)
        {
            var aa = SeekArgs(info, src, a);
            aa.AddRange(new[] { "-t", N(b - a), "-map", "0:a:0", "-ac", "2", "-ar", SR.ToString(),
                "-c:a", "pcm_s16le", "-f", "s16le", "-" });
            aff = Start(tools.Ffmpeg, aa);
            var aproc = aff; var w = wave;
            _ = Task.Run(() =>
            {
                var st = aproc.StandardOutput.BaseStream;
                try
                {
                    while (g == gen)
                    {
                        var buf = new byte[SR / 10 * 4]; int got = 0;   // 100ms
                        while (got < buf.Length) { int x = st.Read(buf, got, buf.Length - got); if (x == 0) break; got += x; }
                        if (got == 0) break;
                        if (got < buf.Length) Array.Resize(ref buf, got - got % 4);
                        while (g == gen && w.Pending >= 8) Thread.Sleep(10);
                        if (g != gen) break;
                        w.Queue(buf);
                        if (got < SR / 10 * 4) break;
                    }
                }
                catch { }
                if (g == gen) audioDone = true;
            });
        }
        else audioDone = false;
    }

    // UIタイマーから。時計に合う絵を出し、終わったら知らせる
    public void Tick()
    {
        if (!Playing) return;
        double t = Clock;
        (double t, byte[] b)? show = null;
        lock (frames)
            while (frames.Count > 0 && frames.Peek().t <= t + 0.02) show = frames.Dequeue();
        if (show != null) view.SetFrame(show.Value.b, vw, vh);
        bool ended = wave != null ? audioDone && wave.Pending == 0 : t >= To - From;
        if (ended) { Playing = false; Stop(keepFrame: true); Ended?.Invoke(); }
    }

    // 止まっている時の絵。来るまで直前の絵はそのまま
    public void Still(Tools tools, string src, Info info, double a)
    {
        int g = ++gen; Size(info);
        int w = vw, h = vh;
        _ = Task.Run(() =>
        {
            try
            {
                var args = SeekArgs(info, src, a);
                args.AddRange(new[] { "-map", "0:v:0", "-frames:v", "1", "-vf", $"scale={w}:{h}",
                    "-pix_fmt", "bgr24", "-f", "rawvideo", "-" });
                using var p = Start(tools.Ffmpeg, args);
                var buf = new byte[w * h * 3]; int got = 0; var st = p.StandardOutput.BaseStream;
                while (got < buf.Length) { int x = st.Read(buf, got, buf.Length - got); if (x == 0) break; got += x; }
                try { if (!p.HasExited) p.Kill(true); } catch { }
                if (got == buf.Length && g == gen && !Playing) view.SetFrame(buf, w, h);
            }
            catch { }
        });
    }

    public void Stop(bool keepFrame = true)
    {
        gen++;
        Playing = false;
        foreach (var p in new[] { vff, aff }) { try { if (p is { HasExited: false }) p.Kill(true); } catch { } }
        vff = aff = null;
        wave?.Dispose(); wave = null; fallback = null;
        lock (frames) frames.Clear();
    }
}

// winmm waveOut。バッファは100msずつ、位置は再生済みバイト数
class WaveOut : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    struct WAVEFORMATEX
    {
        public ushort wFormatTag, nChannels; public uint nSamplesPerSec, nAvgBytesPerSec;
        public ushort nBlockAlign, wBitsPerSample, cbSize;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct WAVEHDR
    {
        public IntPtr lpData; public uint dwBufferLength, dwBytesRecorded;
        public IntPtr dwUser; public uint dwFlags, dwLoops;
        public IntPtr lpNext; public IntPtr reserved;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct MMTIME { public uint wType; public uint u; public uint pad1, pad2; }

    [DllImport("winmm.dll")] static extern int waveOutOpen(out IntPtr h, int dev, ref WAVEFORMATEX f, IntPtr cb, IntPtr inst, uint flags);
    [DllImport("winmm.dll")] static extern int waveOutPrepareHeader(IntPtr h, IntPtr hdr, uint size);
    [DllImport("winmm.dll")] static extern int waveOutUnprepareHeader(IntPtr h, IntPtr hdr, uint size);
    [DllImport("winmm.dll")] static extern int waveOutWrite(IntPtr h, IntPtr hdr, uint size);
    [DllImport("winmm.dll")] static extern int waveOutGetPosition(IntPtr h, ref MMTIME t, uint size);
    [DllImport("winmm.dll")] static extern int waveOutReset(IntPtr h);
    [DllImport("winmm.dll")] static extern int waveOutClose(IntPtr h);

    const uint WHDR_DONE = 1, TIME_BYTES = 4;
    readonly IntPtr h;
    readonly int rate;
    readonly List<(IntPtr hdr, GCHandle pin)> live = new();
    readonly object gate = new();
    bool dead;

    public WaveOut(int sr)
    {
        rate = sr * 4;
        var f = new WAVEFORMATEX
        {
            wFormatTag = 1, nChannels = 2, nSamplesPerSec = (uint)sr,
            nAvgBytesPerSec = (uint)(sr * 4), nBlockAlign = 4, wBitsPerSample = 16, cbSize = 0,
        };
        int r = waveOutOpen(out h, -1, ref f, IntPtr.Zero, IntPtr.Zero, 0);
        if (r != 0) throw new Exception("waveOutOpen " + r);
    }

    public double PositionSeconds
    {
        get
        {
            var t = new MMTIME { wType = TIME_BYTES };
            return waveOutGetPosition(h, ref t, (uint)Marshal.SizeOf<MMTIME>()) == 0 ? (double)t.u / rate : 0;
        }
    }
    public int Pending { get { lock (gate) { Sweep(); return live.Count; } } }

    void Sweep()
    {
        for (int i = live.Count - 1; i >= 0; i--)
        {
            var hdr = Marshal.PtrToStructure<WAVEHDR>(live[i].hdr);
            if ((hdr.dwFlags & WHDR_DONE) == 0) continue;
            waveOutUnprepareHeader(h, live[i].hdr, (uint)Marshal.SizeOf<WAVEHDR>());
            Marshal.FreeHGlobal(live[i].hdr); live[i].pin.Free(); live.RemoveAt(i);
        }
    }

    public void Queue(byte[] buf)
    {
        lock (gate)
        {
            if (dead || buf.Length == 0) return;
            Sweep();
            var pin = GCHandle.Alloc(buf, GCHandleType.Pinned);
            var hdr = new WAVEHDR { lpData = pin.AddrOfPinnedObject(), dwBufferLength = (uint)buf.Length };
            IntPtr p = Marshal.AllocHGlobal(Marshal.SizeOf<WAVEHDR>());
            Marshal.StructureToPtr(hdr, p, false);
            waveOutPrepareHeader(h, p, (uint)Marshal.SizeOf<WAVEHDR>());
            waveOutWrite(h, p, (uint)Marshal.SizeOf<WAVEHDR>());
            live.Add((p, pin));
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (dead) return; dead = true;
            waveOutReset(h);
            foreach (var (hdr, pin) in live)
            { waveOutUnprepareHeader(h, hdr, (uint)Marshal.SizeOf<WAVEHDR>()); Marshal.FreeHGlobal(hdr); pin.Free(); }
            live.Clear();
            waveOutClose(h);
        }
    }
}
