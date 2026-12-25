using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace ReplayLite
{
    /// <summary>
    /// 편집 창 미리 듣기: 따로 담긴 소리들을 FFmpeg 로 풀어 음량을 곱해 섞어 재생한다 (슬라이더를 움직이면 바로 들림).
    /// 화면은 Windows Media Player 가 소리 없이 틀고, 이쪽이 그 위치를 따라간다.
    /// </summary>
    public sealed class StemPlayer : IDisposable
    {
        const int Rate = 48000, Block = 960, Blocks = 6;          // 20ms × 6
        readonly string _ff; readonly EditTracks.Source _src; readonly int _n;
        readonly float[] _gain, _peak;
        readonly object _lock = new object();
        readonly Thread _thread;
        volatile bool _stop, _playing;

        // 풀어 둔 소리: 한 줄에 (소리 수 × 2) 샘플
        Decoder _dec;
        double _videoPos, _videoAt; int _videoSeq;
        int _bad;
        /// <summary>소리 장치를 열지 못함 (미리 듣기만 안 되고 만들기는 됨)</summary>
        public bool Failed { get; private set; }
        /// <summary>화면과 소리의 어긋남(ms, + = 소리가 앞섬) · 시험 기록용</summary>
        public double LastErrorMs { get; private set; }
        /// <summary>개발 시험용: 소리를 낼 장치 이름 조각 (사용자에게 시험 소리가 들리지 않게)</summary>
        public static string DevDevice;

        public StemPlayer(string ffmpeg, EditTracks.Source src)
        {
            _ff = ffmpeg; _src = src; _n = src.Tracks.Length;
            _gain = Enumerable.Repeat(1f, _n).ToArray(); _peak = new float[_n];
            _thread = new Thread(Run) { IsBackground = true, Name = "편집 소리", Priority = ThreadPriority.AboveNormal };
            _thread.Start();
        }

        public void SetGain(int i, float g) { _gain[i] = g; }
        public float Peak(int i) { float p = _peak[i]; _peak[i] = p * 0.8f; return p; }

        /// <summary>그 자리부터 미리 풀어 둔다 (멈춰 있을 때 자리를 옮기면)</summary>
        public void Seek(double pos) { lock (_lock) { _videoPos = pos; _videoAt = Now; _videoSeq++; StartDecoder(pos); } }
        public void Play() { _playing = true; }
        public void Pause() { _playing = false; }
        /// <summary>화면의 지금 위치 (편집 창이 0.04초마다 알려 줌)</summary>
        public void Video(double pos) { lock (_lock) { _videoPos = pos; _videoAt = Now; _videoSeq++; } }

        static double Now => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

        void StartDecoder(double pos) { _dec?.Dispose(); _dec = new Decoder(_ff, _src, Math.Max(0, pos)); }

        /// <summary>FFmpeg 하나: 소리 파일의 필요한 트랙을 pos 부터 풀어 준다</summary>
        sealed class Decoder : IDisposable
        {
            readonly Process _p; readonly Queue<float[]> _q = new Queue<float[]>();
            readonly int _ch; bool _end; volatile bool _dead;
            float[] _head; int _off;
            public double Pos;            // 다음에 꺼낼 샘플의 영상 위치(초)

            public Decoder(string ff, EditTracks.Source src, double pos)
            {
                int n = src.Tracks.Length; _ch = n * 2; Pos = pos;
                string fc = string.Join(";", src.Tracks.Select((t, i) => $"[0:a:{t}]aresample=48000:async=1:first_pts=0,aformat=sample_fmts=flt:channel_layouts=stereo[s{i}]"))
                          + (n > 1 ? ";" + string.Concat(Enumerable.Range(0, n).Select(i => "[s" + i + "]")) + "amerge=inputs=" + n + "[o]" : "");
                var psi = new ProcessStartInfo(ff, $"-hide_banner -nostdin -loglevel error -ss {pos.ToString("0.###", CultureInfo.InvariantCulture)} -i \"{src.File}\" -filter_complex \"{fc}\" -map \"[{(n > 1 ? "o" : "s0")}]\" -f f32le pipe:1")
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
                _p = Process.Start(psi);
                Native.AttachToKillJob(_p.Handle);
                new Thread(Read) { IsBackground = true, Name = "편집 소리 풀기" }.Start();
            }

            void Read()
            {
                try
                {
                    var s = _p.StandardOutput.BaseStream; var b = new byte[Block * _ch * 4];
                    while (!_dead)
                    {
                        int n = 0, r; while (n < b.Length && (r = s.Read(b, n, b.Length - n)) > 0) n += r;
                        if (n == 0) break;
                        var f = new float[n / 4]; Buffer.BlockCopy(b, 0, f, 0, f.Length * 4);
                        lock (_q) { while (_q.Count > 100 && !_dead) Monitor.Wait(_q, 200); _q.Enqueue(f); }
                        if (n < b.Length) break;
                    }
                }
                catch { }
                lock (_q) _end = true;
            }

            /// <summary>false = 아직 못 풀었음</summary>
            public bool Ready { get { lock (_q) return _head != null || _q.Count > 0 || _end; } }

            /// <summary>한 줄(프레임)씩 꺼낸다. 끝났으면 0</summary>
            public bool Next(float[] frame)
            {
                if (_head == null || _off >= _head.Length)
                    lock (_q) { if (_q.Count == 0) { Array.Clear(frame, 0, _ch); if (_end) Pos += 1.0 / Rate; return _end; } _head = _q.Dequeue(); _off = 0; Monitor.PulseAll(_q); }
                Array.Copy(_head, _off, frame, 0, _ch); _off += _ch; Pos += 1.0 / Rate;
                return true;
            }

            public void Dispose()
            {
                _dead = true; lock (_q) Monitor.PulseAll(_q);
                try { if (!_p.HasExited) _p.Kill(); } catch { }
                try { _p.Dispose(); } catch { }
            }
        }

        // ── 소리 내기 (waveOut) ──
        [StructLayout(LayoutKind.Sequential, Pack = 2)] struct WaveFormat { public short tag, ch; public int rate, bps; public short align, bits, cb; }
        [StructLayout(LayoutKind.Sequential)] struct WaveHdr { public IntPtr data; public int len, rec; public IntPtr user; public int flags, loops; public IntPtr next, res; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct WaveCaps { public short a, b; public int v; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string name; public int f; public short c, r; public int s; }
        [DllImport("winmm.dll")] static extern int waveOutOpen(out IntPtr h, int dev, ref WaveFormat f, IntPtr cb, IntPtr inst, int flags);
        [DllImport("winmm.dll")] static extern int waveOutPrepareHeader(IntPtr h, IntPtr hdr, int n);
        [DllImport("winmm.dll")] static extern int waveOutUnprepareHeader(IntPtr h, IntPtr hdr, int n);
        [DllImport("winmm.dll")] static extern int waveOutWrite(IntPtr h, IntPtr hdr, int n);
        [DllImport("winmm.dll")] static extern int waveOutReset(IntPtr h);
        [DllImport("winmm.dll")] static extern int waveOutClose(IntPtr h);
        [DllImport("winmm.dll")] static extern int waveOutGetNumDevs();
        [DllImport("winmm.dll", CharSet = CharSet.Unicode)] static extern int waveOutGetDevCapsW(IntPtr d, out WaveCaps c, int n);

        /// <summary>블록 몇 개를 돌려 쓰며 16비트 스테레오를 내는 가장 단순한 재생 (되감아 고르기)</summary>
        internal sealed class WaveOut : IDisposable
        {
            readonly int _size; readonly IntPtr[] _hdr, _data; static readonly int Hs = Marshal.SizeOf(typeof(WaveHdr)); IntPtr _h; bool _open; int _cur;
            public WaveOut(int blockBytes, int blocks) { _size = blockBytes; _hdr = new IntPtr[blocks]; _data = new IntPtr[blocks]; for (int i = 0; i < blocks; i++) { _hdr[i] = Marshal.AllocHGlobal(Hs); _data[i] = Marshal.AllocHGlobal(blockBytes); } }
            public bool Open()
            {
                var f = new WaveFormat { tag = 1, ch = 2, rate = Rate, bps = Rate * 4, align = 4, bits = 16 };
                if (waveOutOpen(out _h, Device(), ref f, IntPtr.Zero, IntPtr.Zero, 0) != 0) return false;
                for (int i = 0; i < _hdr.Length; i++) { Marshal.StructureToPtr(new WaveHdr { data = _data[i], len = _size }, _hdr[i], false); waveOutPrepareHeader(_h, _hdr[i], Hs); Marshal.WriteInt32(_hdr[i], FlagsAt, Marshal.ReadInt32(_hdr[i], FlagsAt) | 1); }
                return _open = true;
            }
            bool Is(int i) => (Marshal.ReadInt32(_hdr[i], FlagsAt) & 1) != 0;
            public bool Free => Is(_cur);
            public bool Busy => Enumerable.Range(0, _hdr.Length).Any(i => !Is(i));
            public void Write(byte[] b) { Marshal.Copy(b, 0, _data[_cur], _size); Marshal.WriteInt32(_hdr[_cur], FlagsAt, Marshal.ReadInt32(_hdr[_cur], FlagsAt) & ~1); waveOutWrite(_h, _hdr[_cur], Hs); _cur = (_cur + 1) % _hdr.Length; }
            public void Dispose()
            {
                if (_open) { waveOutReset(_h); foreach (var x in _hdr) waveOutUnprepareHeader(_h, x, Hs); waveOutClose(_h); _open = false; }
                foreach (var x in _hdr.Concat(_data)) Marshal.FreeHGlobal(x);
            }
        }

        static int Device()
        {
            if (DevDevice != null)
                for (int i = 0; i < waveOutGetNumDevs(); i++) { waveOutGetDevCapsW((IntPtr)i, out var c, Marshal.SizeOf(typeof(WaveCaps))); if ((c.name ?? "").Contains(DevDevice)) return i; }
            return -1;   // Windows 기본 장치
        }

        void Run()
        {
            var fmt = new WaveFormat { tag = 1, ch = 2, rate = Rate, bps = Rate * 4, align = 4, bits = 16 };
            IntPtr h = IntPtr.Zero; int hs = Marshal.SizeOf(typeof(WaveHdr));
            var hdr = new IntPtr[Blocks]; var data = new IntPtr[Blocks];
            var pcm = new short[Block * 2]; var frame = new float[_n * 2];
            for (int i = 0; i < Blocks; i++) { hdr[i] = Marshal.AllocHGlobal(hs); data[i] = Marshal.AllocHGlobal(Block * 4); }
            bool open = false; int cur = 0, fresh = 0;
            try
            {
                while (!_stop)
                {
                    bool ready; lock (_lock) ready = _dec != null && _dec.Ready;
                    if (!_playing || !ready)
                    {
                        if (open) { waveOutReset(h); for (int i = 0; i < Blocks; i++) waveOutUnprepareHeader(h, hdr[i], hs); waveOutClose(h); open = false; }
                        Thread.Sleep(5); continue;
                    }
                    if (!open)
                    {
                        if (waveOutOpen(out h, Device(), ref fmt, IntPtr.Zero, IntPtr.Zero, 0) != 0) { Failed = true; Log.Write("편집 소리: 출력 장치를 열지 못함"); return; }
                        for (int i = 0; i < Blocks; i++)
                        {
                            Marshal.StructureToPtr(new WaveHdr { data = data[i], len = Block * 4 }, hdr[i], false);
                            waveOutPrepareHeader(h, hdr[i], hs);
                            Marshal.WriteInt32(hdr[i], FlagsAt, Marshal.ReadInt32(hdr[i], FlagsAt) | 1);   // WHDR_DONE: 아직 안 넣음
                        }
                        open = true; cur = 0; fresh = 25;
                    }
                    if ((Marshal.ReadInt32(hdr[cur], FlagsAt) & 1) == 0) { Thread.Sleep(3); continue; }
                    int queued = 0; for (int i = 0; i < Blocks; i++) if ((Marshal.ReadInt32(hdr[i], FlagsAt) & 1) == 0) queued++;
                    int silence = 0;
                    lock (_lock)
                    {
                        // 이 조각이 들릴 때 화면은 어디인가 vs 이 조각의 위치
                        double want = _videoPos + (Now - _videoAt) + (queued * Block + Block / 2) / (double)Rate + OutLatency, err = _dec.Pos - want;
                        LastErrorMs = err * 1000;
                        double tol = fresh > 0 ? 0.02 : 0.07;
                        _bad = Math.Abs(err) > tol ? _bad + 1 : 0;
                        if (_bad >= (fresh > 0 ? 1 : 8) || Math.Abs(err) > 0.4)
                        {
                            _bad = 0;
                            if (err < -1.5 || err > 1.5) { StartDecoder(want); fresh = 25; continue; }
                            if (err < 0) { int skip = (int)(-err * Rate); while (skip-- > 0 && _dec.Next(frame)) { } }
                            else silence = (int)Math.Min(Block, err * Rate);
                        }
                        if (fresh > 0) fresh--;
                        for (int i = 0; i < Block; i++)
                        {
                            float l = 0, r = 0;
                            if (i >= silence && _dec.Next(frame))
                                for (int s = 0; s < _n; s++)
                                {
                                    float g = _gain[s], a = frame[s * 2] * g, b = frame[s * 2 + 1] * g; l += a; r += b;
                                    float p = Math.Max(Math.Abs(a), Math.Abs(b)); if (p > _peak[s]) _peak[s] = p;
                                }
                            pcm[i * 2] = (short)(Clip(l) * 32767); pcm[i * 2 + 1] = (short)(Clip(r) * 32767);
                        }
                    }
                    Marshal.Copy(pcm, 0, data[cur], pcm.Length);
                    Marshal.WriteInt32(hdr[cur], FlagsAt, Marshal.ReadInt32(hdr[cur], FlagsAt) & ~1);
                    waveOutWrite(h, hdr[cur], hs);
                    cur = (cur + 1) % Blocks;
                }
            }
            catch (Exception ex) { Failed = true; Log.Write("편집 소리 오류: " + ex.Message); }
            finally
            {
                if (open) { waveOutReset(h); for (int i = 0; i < Blocks; i++) waveOutUnprepareHeader(h, hdr[i], hs); waveOutClose(h); }
                for (int i = 0; i < Blocks; i++) { Marshal.FreeHGlobal(hdr[i]); Marshal.FreeHGlobal(data[i]); }
            }
        }

        const double OutLatency = 0.03;   // 넣은 뒤 Windows 믹서를 거쳐 들리기까지 (공유 모드 약 20~40ms)
        static readonly int FlagsAt = (int)Marshal.OffsetOf(typeof(WaveHdr), "flags");
        /// <summary>200% 까지 키울 때 넘치는 것을 부드럽게 누름 (0.8 넘는 곳부터)</summary>
        static float Clip(float x) { float a = Math.Abs(x); if (a <= 0.8f) return x; a = 0.8f + 0.2f * (float)Math.Tanh((a - 0.8f) / 0.2f); return x < 0 ? -a : a; }

        public void Dispose()
        {
            _stop = true; _playing = false;
            try { _thread.Join(1000); } catch { }
            lock (_lock) { _dec?.Dispose(); _dec = null; }
        }
    }
}
