using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;

namespace ReplayLite
{
    /// <summary>
    /// 버퍼의 한순간: 키프레임부터 시작하는 조각들의 줄. 영상 자료는 복사하지 않고 버퍼의 블록을 함께 쓴다
    /// (버퍼가 앞으로 나아가면서 버린 블록만 이 객체가 붙들고 있게 된다 → 놓으면 메모리도 돌아감).
    /// </summary>
    public sealed class Reel
    {
        public sealed class Part
        {
            internal readonly List<ArraySegment<byte>> Data = new List<ArraySegment<byte>>();
            /// <summary>처음 조각의 첫 화면을 0초로 한 시각 · 길이(초)</summary>
            public double At, Len;
            public long Bytes;
            internal long StartMs, EndMs;
        }

        public byte[] Header;
        public bool IsHevc;
        internal int VideoPid;
        public string Target = "", Encoder = "";
        public readonly List<Part> Parts = new List<Part>();
        /// <summary>0초가 실제로 언제였는지</summary>
        public DateTime Utc;
        public double Seconds => Parts.Count == 0 ? 0 : Parts[Parts.Count - 1].At + Parts[Parts.Count - 1].Len;
        public long Bytes => Parts.Sum(p => p.Bytes);

        /// <summary>조각마다 첫 화면의 시각(PTS)을 읽어 자리를 정한다 (못 읽으면 받은 시각으로)</summary>
        internal void Place()
        {
            if (Parts.Count == 0) return;
            long t0 = Parts[0].StartMs, p0 = Pts(First(Parts[0]), VideoPid);
            bool ok = p0 >= 0;
            foreach (var p in Parts)
            {
                double ms = (p.StartMs - t0) / 1000.0; long v = ok ? Pts(First(p), VideoPid) : -1;
                double d = v < 0 ? ms : Wrap(v - p0) / 90000.0;
                p.At = Math.Abs(d - ms) > 5 ? ms : d;      // 시각이 튀면 받은 시각을 믿는다
            }
            for (int i = 0; i < Parts.Count; i++)
                Parts[i].Len = Math.Max(0, i + 1 < Parts.Count ? Parts[i + 1].At - Parts[i].At : (Parts[i].EndMs - Parts[i].StartMs) / 1000.0);
        }

        static ArraySegment<byte> First(Part p) => p.Data.Count > 0 ? p.Data[0] : new ArraySegment<byte>(new byte[0]);
        const long Turn = 1L << 33;
        static long Wrap(long d) { d %= Turn; return d < -Turn / 2 ? d + Turn : d > Turn / 2 ? d - Turn : d; }

        internal static bool HasSound(IEnumerable<ArraySegment<byte>> data) => Pts(data, -1, 0) >= 0;
        /// <summary>pid 의 첫 PES 시각 (90kHz). pid &lt; 0 이면 영상이 아닌 첫 소리</summary>
        static long Pts(ArraySegment<byte> seg, int pid) => Pts(new[] { seg }, pid, 0);
        static long Pts(IEnumerable<ArraySegment<byte>> segs, int pid, int notPid)
        {
            foreach (var s in segs)
                for (int o = s.Offset; o + ReplayBuffer.PacketSize <= s.Offset + s.Count; o += ReplayBuffer.PacketSize)
                {
                    var b = s.Array;
                    if (b[o] != 0x47 || (b[o + 1] & 0x40) == 0 || (b[o + 3] & 0x10) == 0) continue;
                    int id = ((b[o + 1] & 0x1F) << 8) | b[o + 2];
                    if (pid >= 0 ? id != pid : id == notPid) continue;
                    int q = o + 4 + ((b[o + 3] & 0x20) != 0 ? 1 + b[o + 4] : 0);
                    if (q + 14 > o + ReplayBuffer.PacketSize || b[q] != 0 || b[q + 1] != 0 || b[q + 2] != 1) continue;
                    if (pid < 0 && (b[q + 3] & 0xE0) != 0xC0) continue;           // 소리 (110x xxxx)
                    if ((b[q + 7] & 0x80) == 0) continue;
                    return ((long)(b[q + 9] & 0x0E) << 29) | ((long)b[q + 10] << 22) | ((long)(b[q + 11] & 0xFE) << 14) | ((long)b[q + 12] << 7) | ((long)b[q + 13] >> 1);
                }
            return -1;
        }

        /// <summary>
        /// a 번 조각의 첫 화면이 첫 소리보다 얼마나 뒤인지 (초 · 소리가 늦으면 음수 · 소리가 없으면 0).
        /// FFmpeg 는 '쓰는 트랙' 가운데 가장 이른 것을 0초로 본다 → 화면만 풀면 0 이 첫 화면, 소리만 풀면 첫 소리, 함께 옮기면 둘 중 이른 쪽.
        /// </summary>
        public double Lead(int a)
        {
            var d = Parts[a].Data; long v = Pts(d, VideoPid, 0), s = Pts(d, -1, VideoPid);
            if (v < 0 || s < 0) return 0;
            double x = Wrap(v - s) / 90000.0; return Math.Abs(x) < 5 ? x : 0;
        }

        /// <summary>t 초가 들어 있는 조각</summary>
        public int IndexAt(double t)
        {
            int i = Parts.FindLastIndex(p => p.At <= t + 0.0005);
            return Math.Max(0, i);
        }

        /// <summary>from ~ to 를 덮는 조각들 (a ≤ i ≤ b)</summary>
        public void Range(double from, double to, out int a, out int b)
        {
            a = IndexAt(from); b = Parts.FindLastIndex(p => p.At < to - 0.0005); if (b < a) b = a;
            // 화면보다 늦게 섞인 소리까지 담기도록 하나 더 (길이는 -t 로 자른다)
            if (b + 1 < Parts.Count) b++;
        }

        public void WriteTo(Stream s, int a, int b)
        {
            s.Write(Header, 0, Header.Length);
            for (int i = a; i <= b; i++) foreach (var x in Parts[i].Data) s.Write(x.Array, x.Offset, x.Count);
            s.Flush();
        }

        internal ReplayBuffer.Snapshot Snap(int a, int b, double seconds)
        {
            var r = new ReplayBuffer.Snapshot { Header = Header, IsHevc = IsHevc, Seconds = seconds };
            for (int i = a; i <= b; i++) { r.Data.AddRange(Parts[i].Data); r.Bytes += Parts[i].Bytes; }
            return r;
        }
    }

    /// <summary>메모리에 있는 영상을 FFmpeg 로 풀어 읽는다 (디스크에 쓰지 않음 · 게임을 방해하지 않게 낮은 우선순위)</summary>
    public sealed class ReelPipe : IDisposable
    {
        readonly Process _p;
        public readonly Stream Out;

        public ReelPipe(string ff, Reel reel, int a, int b, string before, string after)
        {
            var psi = new ProcessStartInfo(ff, "-hide_banner -nostdin -loglevel error " + before + "-f mpegts -i pipe:0 " + after + " pipe:1")
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true };
            _p = Process.Start(psi);
            Native.AttachToKillJob(_p.Handle);
            try { _p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
            Out = _p.StandardOutput.BaseStream;
            new Thread(() =>
            {
                try { reel.WriteTo(_p.StandardInput.BaseStream, a, b); } catch { }
                try { _p.StandardInput.Close(); } catch { }
            }) { IsBackground = true, Name = "되감기 읽기" }.Start();
        }

        /// <summary>buf 를 가득 채우면 true (끝이면 false)</summary>
        public bool Fill(byte[] buf)
        {
            int n = 0, r;
            try { while (n < buf.Length && (r = Out.Read(buf, n, buf.Length - n)) > 0) n += r; } catch { return false; }
            return n == buf.Length;
        }

        public void Dispose()
        {
            try { if (!_p.HasExited) _p.Kill(); } catch { }
            try { _p.Dispose(); } catch { }
        }
    }

    /// <summary>되감아 고르기 창이 쓰는 그림 · 소리 크기</summary>
    public static class ReelScan
    {
        static string Inv(double d) => d.ToString("0.####", CultureInfo.InvariantCulture);
        /// <summary>자를 자리를 아주 조금 앞으로: 딱 그 시각의 화면이 반올림 때문에 빠지지 않게</summary>
        internal const double Slack = 0.002;
        public static string Fit(int w, int h) => $"scale={w}:{h}:force_original_aspect_ratio=decrease:flags=fast_bilinear,pad={w}:{h}:(ow-iw)/2:(oh-ih)/2:black,setsar=1";

        /// <summary>조각마다 첫 화면 한 장 (키프레임만 풀어서 가볍다). got(번호, BGR 그림)</summary>
        public static void Thumbs(string ff, Reel r, int w, int h, Action<int, byte[]> got, Func<bool> stop)
        {
            using (var p = new ReelPipe(ff, r, 0, r.Parts.Count - 1, "-skip_frame nokey ", $"-map 0:v:0 -an -fps_mode passthrough -vf \"{Fit(w, h)}\" -pix_fmt bgr24 -f rawvideo"))
                for (int i = 0; i < r.Parts.Count && !stop(); i++)
                {
                    var b = new byte[w * h * 3]; if (!p.Fill(b)) break;
                    got(i, b);
                }
        }

        /// <summary>0.05초마다 가장 큰 소리 (0~1). 소리가 없으면 빈 배열</summary>
        public static float[] Loudness(string ff, Reel r)
        {
            const int Rate = 8000, Hop = Rate / 20;
            var list = new List<float>(); var b = new byte[Hop * 2]; int skip = (int)Math.Round(r.Lead(0) * 20);
            for (; skip < 0; skip++) list.Add(0);      // 소리가 늦게 시작하면 앞은 조용함
            using (var p = new ReelPipe(ff, r, 0, r.Parts.Count - 1, "", "-map 0:a:0? -vn -ac 1 -ar 8000 -af aresample=async=1:first_pts=0 -f s16le"))
                while (p.Fill(b))
                {
                    int m = 0; for (int i = 0; i < b.Length; i += 2) m = Math.Max(m, Math.Abs((int)BitConverter.ToInt16(b, i)));
                    list.Add(m / 32768f);
                }
            return list.Skip(skip).ToArray();
        }

        /// <summary>from ~ to 의 소리 (48kHz 모노)</summary>
        public static List<float> Sound(string ff, Reel r, double from, double to)
        {
            r.Range(from, to, out int a, out int z); double at = from - r.Parts[a].At + r.Lead(a); var l = new List<float>(); var b = new byte[9600];
            using (var p = new ReelPipe(ff, r, a, z, "", $"-map 0:a:0? -vn -af \"aresample=48000:async=1:first_pts=0,atrim=start={Inv(Math.Max(0, at))}:duration={Inv(to - from)}\" -ac 1 -ar 48000 -f f32le")) while (p.Fill(b)) for (int i = 0; i < b.Length; i += 4) l.Add(BitConverter.ToSingle(b, i));
            return l;
        }

        /// <summary>t 초의 화면 한 장. 못 뽑으면 null</summary>
        public static byte[] Frame(string ff, Reel r, double t, int w, int h)
        {
            t = Math.Min(t, r.Seconds); int a = r.IndexAt(t); double at = Math.Max(0, t - r.Parts[a].At) - Slack;
            foreach (double back in new[] { 0, 0.1, 0.5, 60 })      // 맨 끝을 가리키면 그 바로 앞 화면으로
                using (var p = new ReelPipe(ff, r, a, a, "", $"-map 0:v:0 -an -ss {Inv(Math.Max(0, at - back))} -frames:v 1 -vf \"{Fit(w, h)}\" -pix_fmt bgr24 -f rawvideo"))
                { var b = new byte[w * h * 3]; if (p.Fill(b)) return b; }
            return null;
        }
    }

    /// <summary>
    /// 메모리의 한 구간을 바로 틀어 본다. 그림은 부르는 쪽이 Take 로 가져가 그리고, 소리는 따로 풀어 스피커로 낸다.
    /// </summary>
    public sealed class ReelPlayer : IDisposable
    {
        readonly ReelPipe _v; readonly PcmOut _snd; readonly Queue<byte[]> _q = new Queue<byte[]>(); readonly Stack<byte[]> _free = new Stack<byte[]>();
        readonly double _from, _len, _fps, _src; readonly int _size;
        volatile bool _dead; bool _end; long _shown = -1, _read; double _t0 = double.NaN; byte[] _cur;
        public readonly int W, H;
        static double Now => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

        /// <param name="sound">false = 소리 없이. 느리게(speed &lt; 1) 틀 때는 늘 소리 없음</param>
        public ReelPlayer(string ff, Reel r, double from, double to, int w, int h, int fps = 30, double speed = 1, bool sound = false)
        {
            W = w; H = h; _size = w * h * 3; _from = from; _len = Math.Max(0.05, to - from); _fps = fps; _src = fps / speed;      // 느리게: 그만큼 더 촘촘히 풀어 같은 빠르기로 넘긴다
            r.Range(from, to, out int a, out int b); double skip = from - r.Parts[a].At, say = skip + r.Lead(a); var inv = CultureInfo.InvariantCulture; string N(double d) => d.ToString("0.####", inv);
            _v = new ReelPipe(ff, r, a, b, "-threads 2 ", $"-map 0:v:0 -an -vf \"trim=start={N(Math.Max(0, skip - ReelScan.Slack))}:duration={N(_len)},setpts=PTS-STARTPTS,fps={N(_src)},{ReelScan.Fit(w, h)}\" -pix_fmt bgr24 -f rawvideo");
            if (sound && speed == 1)
                _snd = new PcmOut(new ReelPipe(ff, r, a, b, "", $"-map 0:a:0? -vn -af \"aresample=48000:async=1:first_pts=0,{(say < 0 ? $"adelay={(int)(-say * 1000)}:all=1," : "")}atrim=start={N(Math.Max(0, say))}:duration={N(_len)},asetpts=PTS-STARTPTS\" -ac 2 -ar 48000 -f s16le"));
            new Thread(Read) { IsBackground = true, Name = "되감기 화면" }.Start();
        }

        void Read()
        {
            while (!_dead)
            {
                byte[] b; lock (_q) b = _free.Count > 0 ? _free.Pop() : new byte[_size];
                if (!_v.Fill(b)) break;
                lock (_q) { while (_q.Count >= 10 && !_dead) Monitor.Wait(_q, 200); _q.Enqueue(b); _read++; }
            }
            lock (_q) _end = true;
        }

        public bool Muted { get => _snd == null || _snd.Muted; set { if (_snd != null) _snd.Muted = value; } }
        /// <summary>지금 보이는 곳 (되감기 줄의 초)</summary>
        public double Pos { get { lock (_q) return _from + Math.Min(_len, Math.Max(0, _shown) / _src); } }
        public double Done => Math.Max(0, Math.Min(1, (Pos - _from) / _len));
        public bool Ended { get { lock (_q) return _end && _q.Count == 0 && (_shown >= 0 || _read == 0) && (double.IsNaN(_t0) || Now - _t0 > (_shown + 1) / _fps); } }
        internal string DevState { get { lock (_q) return $"end={_end} q={_q.Count} shown={_shown} read={_read}"; } }
        /// <summary>한 장도 풀지 못하고 끝남</summary>
        public bool Failed { get { lock (_q) return _end && _read == 0; } }

        /// <summary>보일 때가 된 새 그림 (없으면 null). 돌려받은 배열은 다음 Take 까지만 쓴다</summary>
        public byte[] Take()
        {
            lock (_q)
            {
                if (_q.Count == 0) return null;
                if (double.IsNaN(_t0))
                {
                    if (_snd != null && !_snd.Ready) return null;          // 소리와 함께 시작
                    if (_q.Count < 3 && !_end) return null;
                    _t0 = Now + (_snd != null ? 0.03 : 0); _snd?.Go();
                }
                long due = (long)((Now - _t0) * _fps); byte[] got = null;
                while (_q.Count > 0 && _shown < due) { if (got != null) _free.Push(got); got = _q.Dequeue(); _shown++; }
                if (got == null) return null;
                Monitor.PulseAll(_q);
                if (_cur != null) _free.Push(_cur);
                return _cur = got;
            }
        }

        public void Dispose() { _dead = true; lock (_q) Monitor.PulseAll(_q); _v.Dispose(); _snd?.Dispose(); }
    }

    /// <summary>풀어 둔 소리(16비트 · 48kHz · 스테레오)를 기본 스피커로 낸다</summary>
    sealed class PcmOut : IDisposable
    {
        const int Block = 960 * 4, Blocks = 6;
        readonly ReelPipe _src; volatile bool _stop, _go, _ready; public volatile bool Muted;
        public bool Ready => _ready;
        /// <summary>시험용: 스피커 대신 받는 곳 (장치를 열지 않음)</summary>
        internal static Action<byte[]> DevTap;

        public PcmOut(ReelPipe src) { _src = src; new Thread(Run) { IsBackground = true, Name = "되감기 소리", Priority = ThreadPriority.AboveNormal }.Start(); }
        public void Go() => _go = true;
        public void Dispose() { _stop = true; _src.Dispose(); }

        void Run()
        {
            var b = new byte[Block]; bool more = _src.Fill(b); _ready = true;
            while (!_go && !_stop) Thread.Sleep(3);
            if (!more || _stop) return;
            if (DevTap != null || StemPlayer.DevDevice == "none") { while (more && !_stop) { DevTap?.Invoke(Muted ? new byte[Block] : b); Thread.Sleep(18); more = _src.Fill(b); } return; }
            var w = new StemPlayer.WaveOut(Block, Blocks);
            try
            {
                if (!w.Open()) { Log.Write("되감기 소리: 출력 장치를 열지 못함"); return; }
                while (more && !_stop) { if (!w.Free) { Thread.Sleep(3); continue; } if (Muted) Array.Clear(b, 0, b.Length); w.Write(b); more = _src.Fill(b); }
                while (!_stop && w.Busy) Thread.Sleep(5);
            }
            catch (Exception ex) { Log.Write("되감기 소리 오류: " + ex.Message); }
            finally { w.Dispose(); }
        }
    }
}
