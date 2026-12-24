using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace ReplayLite
{
    /// <summary>
    /// 소스 하나(화면 · 카메라)를 FFmpeg 로 받아 '그려질 크기' 의 NV12 프레임으로 내놓는다.
    /// 자르기 · 크기 조절은 FFmpeg(화면은 GPU)가 하고, 여기서는 가장 최근 프레임만 갖고 있는다.
    /// </summary>
    sealed class SourceFeed : IDisposable
    {
        public readonly int W, H;
        public readonly object Gate = new object();
        /// <summary>가장 최근 프레임 (Gate 를 잡고 읽을 것) · 바뀔 때마다 늘어나는 번호</summary>
        public byte[] Frame;
        public long Seq;
        public volatile bool Ended;
        readonly string _name, _device;
        NamedPipeServerStream _pipe;
        PreviewPipe _pv;
        Process _p;
        volatile bool _stop;
        readonly Queue<string> _err = new Queue<string>();
        public string Error { get { lock (_err) return string.Join("\n", _err); } }

        /// <summary>지금 열려 있는 카메라의 작은 미리 보기 (장치는 한 곳에서만 열 수 있어 편집 화면이 이걸 같이 씀)</summary>
        public static readonly ConcurrentDictionary<string, byte[]> DevicePreview = new ConcurrentDictionary<string, byte[]>();

        /// <param name="args">{0} = 영상 출력 파이프, {1} = 미리 보기 파이프 (장치만)</param>
        SourceFeed(string ffmpeg, string name, string args, int w, int h, AppSettings s, string device, bool quiet = false)
        {
            W = w; H = h; _name = name; _device = device;
            _pipe = new NamedPipeServerStream(name, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.None, 1 << 22, 1 << 16);
            if (device != null) { DevicePreview[device] = null; _pv = new PreviewPipe(name + "_pv", j => { if (!_stop) DevicePreview[device] = j; }); _pv.Start(); }
            args = args.Replace("{0}", @"\\.\pipe\" + name).Replace("{1}", _pv?.Path ?? "");
            if (!quiet) Log.Write("레이아웃 소스: " + args);
            var psi = new ProcessStartInfo(ffmpeg, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, StandardErrorEncoding = Encoding.UTF8 };
            try
            {
                _p = Process.Start(psi);
                Native.AttachToKillJob(_p.Handle);
                ResourceLimits.ApplyEncoder(_p, s);
                _p.ErrorDataReceived += (o, e) => { if (e.Data == null) return; lock (_err) { _err.Enqueue(e.Data); while (_err.Count > 12) _err.Dequeue(); } };
                _p.EnableRaisingEvents = true;
                _p.Exited += (o, e) => { Ended = true; Unblock(); };
                _p.BeginErrorReadLine();
            }
            catch { Dispose(); throw; }
            new Thread(Loop) { IsBackground = true, Name = "Feed", Priority = ThreadPriority.AboveNormal }.Start();
        }

        const string Head = "-hide_banner -nostdin -nostats -loglevel warning -y ";
        // 스레드를 하나로: 기본값이면 스레드 수만큼 프레임이 쌓여야 첫 장이 나와서, 멈춘 화면은 영영 안 나오고 움직이는 화면도 그만큼 늦는다
        const string Raw = " -fps_mode passthrough -c:v rawvideo -threads 1 -pix_fmt nv12 -flush_packets 1 -f rawvideo \"{0}\"";
        /// <summary>녹화 색(BT.709 · 제한 범위)으로 맞춘 NV12</summary>
        const string ToNv12 = "out_color_matrix=bt709:out_range=tv,format=nv12";

        /// <summary>모니터 · 창: 자르기와 크기 조절을 캡처(GPU)에서 하고 필요한 크기만 내려받는다</summary>
        public static SourceFeed Screen(string ffmpeg, string name, AppSettings s, string src, int srcW, int srcH, LayoutItem it, Placement p)
        {
            var c = CultureInfo.InvariantCulture;
            var r = LayoutMath.SourceRect(it, p, srcW, srcH);
            int l = (int)Math.Round(r.Left), t = (int)Math.Round(r.Top), rr = (int)Math.Round(srcW - r.Right), b = (int)Math.Round(srcH - r.Bottom);
            var g = new StringBuilder("gfxcapture=").Append(src).Append(":capture_cursor=").Append(s.CaptureCursor ? "1" : "0")
                .Append(":max_framerate=").Append(s.Fps >= 10 ? s.FpsRational : "10");
            if (l > 0) g.Append(":crop_left=").Append(l.ToString(c));
            if (t > 0) g.Append(":crop_top=").Append(t.ToString(c));
            if (rr > 0) g.Append(":crop_right=").Append(rr.ToString(c));
            if (b > 0) g.Append(":crop_bottom=").Append(b.ToString(c));
            g.Append(":width=").Append(p.Dest.Width.ToString(c)).Append(":height=").Append(p.Dest.Height.ToString(c)).Append(":resize_mode=scale");
            string args = Head + "-filter_complex \"" + g + ",hwdownload,format=bgra,scale=" + ToNv12 + "[v]\" -map \"[v]\"" + Raw;
            return new SourceFeed(ffmpeg, name, args, p.Dest.Width, p.Dest.Height, s, null);
        }

        /// <summary>카메라 · 캡처보드</summary>
        public static SourceFeed Device(string ffmpeg, string name, AppSettings s, string device, string size, int fps, LayoutItem it, Placement p, bool quiet = false)
        {
            var f = new List<string>();
            string N(double v) => v.ToString("0.######", CultureInfo.InvariantCulture);
            // 장치의 실제 크기는 열어 봐야 알므로 식으로 쓴다
            if (it.Mode == LayoutItem.Fill) f.Add($"crop=w='min(iw,ih*{N(p.DrawAspect)})':h='min(ih,iw/{N(p.DrawAspect)})'");
            else if (it.Mode == LayoutItem.Keep) f.Add($"pad=w='max(iw,ceil(ih*{N(p.DrawAspect)}/2)*2)':h='max(ih,ceil(iw/{N(p.DrawAspect)}/2)*2)':x=(ow-iw)/2:y=(oh-ih)/2");
            if (p.U0 > 0 || p.V0 > 0 || p.U1 < 1 || p.V1 < 1) f.Add($"crop=w=iw*{N(p.U1 - p.U0)}:h=ih*{N(p.V1 - p.V0)}:x=iw*{N(p.U0)}:y=ih*{N(p.V0)}");
            f.Add($"scale={p.Dest.Width}:{p.Dest.Height}:" + ToNv12);
            string args = Head + VideoDevices.InputArgs(device, size, fps)
                + "-filter_complex \"[0:v]split=2[a][b];[a]" + string.Join(",", f) + "[v];[b]" + EditorPreview + "[pv]\" -map \"[v]\"" + Raw
                + " -map \"[pv]\" -c:v mjpeg -threads 1 -q:v 5 -f image2pipe \"{1}\"";
            return new SourceFeed(ffmpeg, name, args, p.Dest.Width, p.Dest.Height, s, device, quiet);
        }
        /// <summary>편집 화면에 보일 작은 그림 (원본 비율 그대로 · 초당 10장)</summary>
        public const string EditorPreview = "fps=10,scale=640:-2:flags=fast_bilinear,format=yuvj420p";

        void Loop()
        {
            var p = _pipe;
            int size = W * H * 3 / 2;
            var next = new byte[size];
            try
            {
                p.WaitForConnection();
                while (!_stop)
                {
                    int n = 0;
                    while (n < size) { int k = p.Read(next, n, size - n); if (k <= 0) return; n += k; }
                    lock (Gate) { var old = Frame; Frame = next; next = old ?? new byte[size]; Seq++; }
                }
            }
            catch { }
            finally { Ended = true; try { p.Dispose(); } catch { } }
        }

        void Unblock() { try { using (var c = new NamedPipeClientStream(".", _name, PipeDirection.Out)) c.Connect(20); } catch { } }

        public void Dispose()
        {
            _stop = true;
            try { if (_p != null && !_p.HasExited) { _p.Kill(); _p.WaitForExit(2000); } } catch { }
            Unblock();
            try { _pipe.Dispose(); } catch { }
            _pv?.Dispose();
            if (_device != null) DevicePreview.TryRemove(_device, out _);
            try { _p?.Dispose(); } catch { }
        }
    }

    /// <summary>
    /// 레이아웃 녹화의 합성기: 소스들의 최근 프레임을 결과 화면(NV12)에 놓고, 정해진 프레임 간격으로 인코더 FFmpeg 에 보낸다.
    /// 화면이 멈춰 있어도(캡처가 새 프레임을 안 줘도) 카메라는 계속 움직이고, 카메라가 빠져도 녹화는 끊기지 않는다.
    /// 프레임마다 시각을 적은 Matroska 로 보내므로 인코더가 밀리면 그 프레임만 건너뛰고 시간은 어긋나지 않는다.
    /// </summary>
    sealed class Compositor : IDisposable
    {
        sealed class Slot
        {
            public LayoutItem Item; public Placement Place; public SourceFeed Feed, Next;
            public Func<string, SourceFeed> Open; public bool Main; public long Seen, RetryAt; public int Fails;
        }

        readonly Size _size;
        readonly double _fps;
        readonly string _name;
        readonly List<Slot> _slots = new List<Slot>();
        readonly object _lock = new object();
        readonly byte[] _canvas;
        readonly NamedPipeServerStream _pipe;
        readonly string _ffmpeg; readonly AppSettings _s; string _src; int _srcW, _srcH;
        VideoClock _clock;
        volatile bool _stop;
        bool _redraw = true;
        int _feedNo;
        static long NowMs => Stopwatch.GetTimestamp() * 1000 / Stopwatch.Frequency;

        /// <summary>화면(게임 창 · 모니터) 캡처가 끝남 → 대상을 다시 찾아야 함</summary>
        public event Action MainEnded;

        public Compositor(string ffmpeg, string name, AppSettings s, Size size, string src, int srcW, int srcH)
        {
            _ffmpeg = ffmpeg; _name = name; _s = s; _size = size; _fps = Math.Max(10, s.ExactFps); _src = src; _srcW = srcW; _srcH = srcH;
            _canvas = new byte[size.Width * size.Height * 3 / 2];
            _pipe = new NamedPipeServerStream(name, PipeDirection.Out, 1, PipeTransmissionMode.Byte, PipeOptions.None, 1 << 16, 1 << 22);
            foreach (var it in s.Layout.Items)
            {
                if (it.Hidden) continue;
                bool main = it.Src == LayoutItem.Main;
                bool dev = main && s.Target == TargetKind.Device;
                // 같은 장치를 두 번 열 수는 없다
                if (!main && (string.IsNullOrEmpty(s.LayoutCam) || (s.Target == TargetKind.Device && s.LayoutCam == s.VideoDevice))) continue;
                double aspect = main && !dev ? srcW / (double)Math.Max(1, srcH) : it.Aspect > 0 ? it.Aspect : 16 / 9.0;
                if (!LayoutMath.Place(it, size, aspect, out var pl)) continue;
                var sl = new Slot { Item = it, Place = pl, Main = main };
                if (main && !dev) sl.Open = n => SourceFeed.Screen(_ffmpeg, n, _s, _src, _srcW, _srcH, sl.Item, sl.Place);
                else if (main) sl.Open = n => SourceFeed.Device(_ffmpeg, n, _s, _s.VideoDevice, _s.VideoDeviceSize, _s.VideoDeviceFps, sl.Item, sl.Place);
                else sl.Open = n => SourceFeed.Device(_ffmpeg, n, _s, _s.LayoutCam, _s.LayoutCamSize, _s.LayoutCamFps, sl.Item, sl.Place, sl.Fails > 0);
                _slots.Add(sl);
            }
            Clear();
        }

        string NextName() => _name + "_f" + (++_feedNo);

        /// <summary>FFmpeg 입력 인자 (오디오 파이프 다음)</summary>
        public string InputArgs => "-thread_queue_size 4 -analyzeduration 0 -probesize 32 -f matroska -i \"" + @"\\.\pipe\" + _name + "\" ";

        /// <summary>소스를 열고 화면의 첫 프레임을 기다린다. 화면을 못 받으면 예외 (이유)</summary>
        public void Open(Func<bool> stop)
        {
            foreach (var sl in _slots)
            {
                try { sl.Feed = sl.Open(NextName()); }
                catch (Exception ex) { if (sl.Main) throw; Log.Write("레이아웃 카메라 열기 실패: " + ex.Message); }
            }
            var m = _slots.Find(x => x.Main);
            if (m == null) return;
            long until = NowMs + 10000;
            while (!stop())
            {
                if (Interlocked.Read(ref m.Feed.Seq) > 0) return;
                if (m.Feed.Ended) { Thread.Sleep(100); throw new Exception(m.Feed.Error.Length > 0 ? m.Feed.Error : "화면 캡처가 바로 끝났습니다"); }
                if (NowMs > until) throw new Exception("화면을 받지 못했습니다 (창이 최소화되어 있으면 펼쳐 주세요)");
                Thread.Sleep(20);
            }
        }

        public void Start(VideoClock clock)
        {
            _clock = clock;
            new Thread(Loop) { IsBackground = true, Name = "Compositor", Priority = ThreadPriority.AboveNormal }.Start();
        }

        /// <summary>녹화 중 창 · 모니터 크기가 바뀜: 화면 소스만 새 크기로 다시 연다 (녹화는 안 끊김)</summary>
        public void ResizeMain(int w, int h)
        {
            lock (_lock)
            {
                if (_stop || w <= 0 || h <= 0 || (w == _srcW && h == _srcH)) return;
                var m = _slots.Find(x => x.Main); if (m == null) return;
                if (!LayoutMath.Place(m.Item, _size, w / (double)h, out var pl)) return;
                _srcW = w; _srcH = h;
                Log.Write($"레이아웃: 화면 크기 바뀜 → {w}×{h}");
                m.Place = pl;
                m.Next?.Dispose(); m.Next = null;
                try { m.Next = m.Open(NextName()); } catch (Exception ex) { Log.Write("레이아웃 화면 다시 열기 실패: " + ex.Message); }
            }
        }

        void Clear()
        {
            int y = _size.Width * _size.Height;
            for (int i = 0; i < y; i++) _canvas[i] = 16;
            for (int i = y; i < _canvas.Length; i++) _canvas[i] = 128;
        }

        /// <summary>바뀐 것이 있을 때만 뒤 → 앞 순서로 다시 놓는다 (NV12 줄 복사)</summary>
        void Compose()
        {
            lock (_lock)
            {
                long now = NowMs;
                bool changed = _redraw;
                foreach (var sl in _slots)
                {
                    if (sl.Next != null && Interlocked.Read(ref sl.Next.Seq) > 0) { var old = sl.Feed; sl.Feed = sl.Next; sl.Next = null; sl.Seen = 0; _redraw = true; ThreadPool.QueueUserWorkItem(_ => old?.Dispose()); }
                    if (sl.Next != null && sl.Next.Ended && Interlocked.Read(ref sl.Next.Seq) == 0) { var bad = sl.Next; sl.Next = null; ThreadPool.QueueUserWorkItem(_ => bad.Dispose()); }
                    if (sl.Feed == null || (sl.Feed.Ended && sl.Next == null))
                    {
                        if (sl.Main) { if (!_stop) { _stop = true; ThreadPool.QueueUserWorkItem(_ => MainEnded?.Invoke()); } return; }
                        // 카메라가 빠짐 · 다른 앱이 쓰는 중: 그 자리를 비우고 다시 시도
                        if (sl.Feed != null)
                        {
                            // 받던 카메라가 빠졌으면 처음부터 다시 세고, 계속 못 열면 간격을 늘린다 (3초 → 최대 30초, 기록은 한 번만)
                            sl.Fails = Interlocked.Read(ref sl.Feed.Seq) > 0 ? 1 : sl.Fails + 1;
                            if (sl.Fails == 1) Log.Write("레이아웃 카메라 끊김: " + sl.Feed.Error);
                            var f = sl.Feed; sl.Feed = null; ThreadPool.QueueUserWorkItem(_ => f.Dispose());
                            _redraw = true; sl.RetryAt = now + Math.Min(30000, 3000L * sl.Fails);
                        }
                        else if (now >= sl.RetryAt)
                        {
                            var t = sl; string nm = NextName();
                            // 여는 동안 프레임이 밀리지 않게 따로
                            sl.RetryAt = long.MaxValue;
                            ThreadPool.QueueUserWorkItem(_ =>
                            {
                                SourceFeed nf = null;
                                try { nf = t.Open(nm); } catch { }
                                lock (_lock) { if (_stop) ThreadPool.QueueUserWorkItem(__ => nf?.Dispose()); else { t.Feed = nf; t.Seen = 0; t.RetryAt = NowMs + 3000; } }
                            });
                        }
                    }
                    if (sl.Feed != null && Interlocked.Read(ref sl.Feed.Seq) != sl.Seen) changed = true;
                }
                if (!changed && !_redraw) return;
                if (_redraw) { Clear(); _redraw = false; }
                foreach (var sl in _slots)
                {
                    var f = sl.Feed; if (f == null) continue;
                    lock (f.Gate) { sl.Seen = f.Seq; if (f.Frame != null) Blit(f.Frame, f.W, f.H, sl.Place.Dest); }
                }
            }
        }

        void Blit(byte[] src, int w, int h, Rectangle d)
        {
            int cw = _size.Width, ch = _size.Height;
            if (w != d.Width || h != d.Height) return;   // 크기가 바뀌는 중의 옛 프레임
            if (w == cw && h == ch) { Buffer.BlockCopy(src, 0, _canvas, 0, _canvas.Length); return; }
            for (int y = 0; y < h; y++) Buffer.BlockCopy(src, y * w, _canvas, (d.Y + y) * cw + d.X, w);
            int so = w * h, o = cw * ch;
            for (int y = 0; y < h / 2; y++) Buffer.BlockCopy(src, so + y * w, _canvas, o + (d.Y / 2 + y) * cw + d.X, w);
        }

        void Loop()
        {
            using (var wait = new PreciseWait())
                try
                {
                    _pipe.WaitForConnection();
                    if (_stop) return;
                    var head = Mkv.Header(_size.Width, _size.Height, _fps);
                    Compose();
                    double origin = VideoClock.Now;
                    _clock?.SetOrigin(origin);
                    _pipe.Write(head, 0, head.Length);
                    long n = -1, skipped = 0; double logAt = origin + 600;
                    while (!_stop)
                    {
                        double now = VideoClock.Now;
                        long due = Math.Max(n + 1, (long)((now - origin) * _fps));
                        double at = origin + due / _fps;
                        if (at > now) { wait.Sleep(at - now); if (_stop) return; }
                        if (n >= 0) skipped += due - n - 1;
                        n = due;
                        Compose();
                        if (_stop) return;
                        var fh = Mkv.Frame((long)Math.Round(n * 1e6 / _fps), _canvas.Length);
                        _pipe.Write(fh, 0, fh.Length);
                        _pipe.Write(_canvas, 0, _canvas.Length);
                        if (now > logAt) { logAt = now + 600; Log.Write($"레이아웃 합성: 프레임 {n + 1} · 건너뜀 {skipped}"); }
                    }
                }
                catch (IOException) { }                // 인코더 종료
                catch (ObjectDisposedException) { }
                catch (Exception ex) { Log.Write("레이아웃 합성 오류: " + ex); MainEnded?.Invoke(); }
        }

        public void Dispose()
        {
            List<SourceFeed> all = new List<SourceFeed>();
            lock (_lock) { _stop = true; foreach (var s in _slots) { if (s.Feed != null) all.Add(s.Feed); if (s.Next != null) all.Add(s.Next); s.Feed = s.Next = null; } }
            foreach (var f in all) f.Dispose();
            try { using (var c = new NamedPipeClientStream(".", _name, PipeDirection.In)) c.Connect(20); } catch { }
            try { _pipe.Dispose(); } catch { }
        }

        /// <summary>1ms 안쪽으로 정확한 기다리기 (Windows 10 1803 이상 고해상도 타이머, 아니면 Sleep)</summary>
        sealed class PreciseWait : IDisposable
        {
            [DllImport("kernel32.dll")] static extern IntPtr CreateWaitableTimerExW(IntPtr a, IntPtr n, uint flags, uint access);
            [DllImport("kernel32.dll")] static extern bool SetWaitableTimer(IntPtr h, ref long due, int period, IntPtr cb, IntPtr arg, bool resume);
            [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr h, uint ms);
            readonly IntPtr _h = CreateWaitableTimerExW(IntPtr.Zero, IntPtr.Zero, 2, 0x1F0003);
            public void Sleep(double sec)
            {
                if (sec <= 0) return;
                if (_h == IntPtr.Zero) { Thread.Sleep(Math.Max(1, (int)(sec * 1000))); return; }
                long d = -(long)(sec * 1e7);
                if (SetWaitableTimer(_h, ref d, 0, IntPtr.Zero, IntPtr.Zero, false)) WaitForSingleObject(_h, 1000); else Thread.Sleep(1);
            }
            public void Dispose() { if (_h != IntPtr.Zero) Native.CloseHandle(_h); }
        }

        /// <summary>압축하지 않은 NV12 를 프레임 시각과 함께 담는 가장 작은 Matroska (프레임마다 클러스터 하나, 단위 1µs)</summary>
        static class Mkv
        {
            static byte[] El(uint id, params byte[][] body)
            {
                var ms = new MemoryStream(); Id(ms, id);
                long len = 0; foreach (var b in body) len += b.Length;
                Size(ms, len);
                foreach (var b in body) ms.Write(b, 0, b.Length);
                return ms.ToArray();
            }
            static void Id(Stream s, uint id) { for (int sh = 24; sh >= 0; sh -= 8) { byte b = (byte)(id >> sh); if (id >> sh != 0) s.WriteByte(b); } }
            static void Size(Stream s, long n) { s.WriteByte(1); for (int sh = 48; sh >= 0; sh -= 8) s.WriteByte((byte)(n >> sh)); }
            static byte[] U(long v) { var b = new byte[8]; for (int i = 7; i >= 0; i--) { b[i] = (byte)v; v >>= 8; } return b; }
            static byte[] S(string v) => Encoding.ASCII.GetBytes(v);

            public static byte[] Header(int w, int h, double fps)
            {
                var ms = new MemoryStream();
                void W(byte[] b) => ms.Write(b, 0, b.Length);
                W(El(0x1A45DFA3, El(0x4286, U(1)), El(0x42F7, U(1)), El(0x42F2, U(4)), El(0x42F3, U(8)), El(0x4282, S("matroska")), El(0x4287, U(4)), El(0x4285, U(2))));
                Id(ms, 0x18538067); W(new byte[] { 0x01, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF });   // 길이 모름 (실시간)
                W(El(0x1549A966, El(0x2AD7B1, U(1000)), El(0x4D80, S("Rewynd")), El(0x5741, S("Rewynd"))));
                W(El(0x1654AE6B, El(0xAE, El(0xD7, U(1)), El(0x73C5, U(1)), El(0x83, U(1)), El(0x9C, U(0)), El(0x86, S("V_UNCOMPRESSED")),
                    El(0x23E383, U((long)Math.Round(1e9 / fps))), El(0xE0, El(0xB0, U(w)), El(0xBA, U(h)), El(0x2EB524, S("NV12"))))));
                return ms.ToArray();
            }

            public static byte[] Frame(long us, int size)
            {
                var ms = new MemoryStream(40);
                var tc = El(0xE7, U(us));
                Id(ms, 0x1F43B675); Size(ms, tc.Length + 1 + 8 + 4 + size);
                ms.Write(tc, 0, tc.Length);
                Id(ms, 0xA3); Size(ms, 4 + size);
                ms.Write(new byte[] { 0x81, 0, 0, 0x80 }, 0, 4);
                return ms.ToArray();
            }
        }
    }
}
