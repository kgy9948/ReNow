using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace ReplayLite
{
    /// <summary>
    /// OBS 리플레이 버퍼와 같은 방식의 "메모리 링 버퍼".
    /// FFmpeg가 stdout으로 내보내는 MPEG-TS 스트림을 그대로 받아,
    /// 비디오 키프레임(랜덤 액세스 지점) 단위의 덩어리(GOP chunk)로 잘라 보관한다.
    /// 디코딩/재인코딩은 전혀 하지 않으므로 CPU 사용량이 거의 0에 가깝다.
    /// 플랫폼 독립 코드라 Linux에서도 테스트할 수 있다.
    /// </summary>
    public sealed class ReplayBuffer
    {
        public const int PacketSize = 188;
        const int BlockPackets = 348;                    // 65,424 바이트 (LOH 85KB 미만)
        const int BlockSize = PacketSize * BlockPackets;

        sealed class Session
        {
            public int Id;
            public byte[] Pat;
            public byte[] Pmt;
            public int PmtPid = -1;
            public int VideoPid = -1;
            public int VideoStreamType;
        }

        sealed class Chunk
        {
            public Session Session;
            public long StartMs;
            public long EndMs;
            public readonly List<byte[]> Blocks = new List<byte[]>(4);
            public int LastLen = BlockSize;              // 마지막 블록에 채워진 바이트 수
            public long Bytes;
        }

        public sealed class Snapshot
        {
            public byte[] Header;                         // PAT + PMT
            public List<ArraySegment<byte>> Data = new List<ArraySegment<byte>>();
            public double Seconds;
            public long Bytes;
            public bool IsHevc;

            public void WriteTo(Stream s)
            {
                if (Header != null) s.Write(Header, 0, Header.Length);
                foreach (var seg in Data) s.Write(seg.Array, seg.Offset, seg.Count);
                s.Flush();
            }
        }

        readonly object _lock = new object();
        readonly LinkedList<Chunk> _chunks = new LinkedList<Chunk>();
        readonly Func<long> _clock;
        readonly byte[] _carry = new byte[PacketSize];
        int _carryLen;
        int _sessionCounter;
        Session _session;
        Chunk _current;
        long _totalBytes;

        /// <summary>보관할 리플레이 길이(초)</summary>
        public int WindowSeconds { get; set; } = 30;
        /// <summary>메모리 상한(바이트). 0이면 무제한.</summary>
        public long MaxBytes { get; set; } = 1024L * 1024 * 1024;

        public ReplayBuffer(Func<long> clockMs = null)
        {
            _clock = clockMs ?? (() => Stopwatch.GetTimestamp() * 1000 / Stopwatch.Frequency);
        }

        public long TotalBytes { get { lock (_lock) return _totalBytes; } }

        /// <summary>현재 버퍼에 담긴 길이(초, 최신 세션 기준)</summary>
        public double BufferedSeconds
        {
            get
            {
                lock (_lock)
                {
                    if (_chunks.Count == 0) return 0;
                    var last = _chunks.Last.Value;
                    long first = last.StartMs;
                    for (var n = _chunks.Last; n != null && n.Value.Session == last.Session; n = n.Previous)
                        first = n.Value.StartMs;
                    long now = _clock();
                    long from = Math.Max(first, now - WindowSeconds * 1000L);
                    if (_cutMode && _cutMs != long.MinValue)
                    {
                        // 잘라 낸 뒤 첫 키프레임부터
                        long cf = long.MaxValue;
                        for (var n = _chunks.Last; n != null && n.Value.Session == last.Session && n.Value.StartMs >= _cutMs; n = n.Previous) cf = n.Value.StartMs;
                        if (cf == long.MaxValue) return 0;
                        from = Math.Max(from, cf);
                    }
                    return Math.Max(0, (last.EndMs - from) / 1000.0);
                }
            }
        }

        /// <summary>새 FFmpeg 프로세스가 시작될 때 호출 (타임스탬프 체계가 바뀌므로 세션을 분리)</summary>
        public void BeginSession()
        {
            lock (_lock)
            {
                RecCloseLocked();   // 녹화 중이면 새 조각으로 (타임스탬프 체계가 바뀜)
                _session = new Session { Id = ++_sessionCounter };
                _current = null;
                _carryLen = 0;
            }
        }

        public void EndSession()
        {
            lock (_lock)
            {
                _current = null;
                _carryLen = 0;
            }
        }

        /// <summary>저장 후 새로 시작(NVIDIA·ReLive 방식): 켜면 마지막 저장 뒤의 영상만 다음 저장에 들어간다</summary>
        public bool CutMode
        {
            get { lock (_lock) return _cutMode; }
            set { lock (_lock) { if (_cutMode != value) _cutMs = long.MinValue; _cutMode = value; } }
        }
        bool _cutMode;
        long _cutMs = long.MinValue;
        /// <summary>마지막으로 잘라 낸 시점 (없으면 MinValue)</summary>
        public void ResetCut() { lock (_lock) _cutMs = long.MinValue; }

        public void Clear()
        {
            lock (_lock)
            {
                _chunks.Clear();
                _current = null;
                _totalBytes = 0;
                _carryLen = 0;
                _cutMs = long.MinValue;
            }
        }

        public void Write(byte[] buf, int off, int count)
        {
            lock (_lock)
            {
                if (_session == null) return;
                long now = _clock();

                if (_carryLen > 0)
                {
                    int n = Math.Min(PacketSize - _carryLen, count);
                    Buffer.BlockCopy(buf, off, _carry, _carryLen, n);
                    _carryLen += n; off += n; count -= n;
                    if (_carryLen < PacketSize) return;
                    OnPacket(_carry, 0, now);
                    _carryLen = 0;
                }

                while (count >= PacketSize)
                {
                    if (buf[off] != 0x47)
                    {   // 동기 바이트 재정렬
                        int i = 1;
                        while (i < count && buf[off + i] != 0x47) i++;
                        off += i; count -= i;
                        continue;
                    }
                    OnPacket(buf, off, now);
                    off += PacketSize; count -= PacketSize;
                }

                if (count > 0 && buf[off] == 0x47)
                {
                    Buffer.BlockCopy(buf, off, _carry, 0, count);
                    _carryLen = count;
                }

                Evict(now);
            }
        }

        void OnPacket(byte[] p, int o, long now)
        {
            var s = _session;
            int pid = ((p[o + 1] & 0x1F) << 8) | p[o + 2];
            bool pusi = (p[o + 1] & 0x40) != 0;
            int afc = (p[o + 3] >> 4) & 3;

            if (pusi && pid == 0)
            {
                s.Pat = Copy(p, o);
                ParsePat(s, p, o, afc);
            }
            else if (pusi && pid == s.PmtPid)
            {
                s.Pmt = Copy(p, o);
                ParsePmt(s, p, o, afc);
            }

            bool key = pusi && pid == s.VideoPid && (afc & 2) != 0 && p[o + 4] > 0 && (p[o + 5] & 0x40) != 0;
            if (key)
            {
                _current = new Chunk { Session = s, StartMs = now, EndMs = now };
                _chunks.AddLast(_current);
            }

            if (_recOn) RecPacket(s, p, o, key, now);
            if (_current == null) return;     // 첫 키프레임 이전 데이터는 버림

            var c = _current;
            byte[] block;
            if (c.LastLen >= BlockSize)
            {
                block = new byte[BlockSize];
                c.Blocks.Add(block);
                c.LastLen = 0;
            }
            else block = c.Blocks[c.Blocks.Count - 1];

            Buffer.BlockCopy(p, o, block, c.LastLen, PacketSize);
            c.LastLen += PacketSize;
            c.Bytes += PacketSize;
            c.EndMs = now;
            _totalBytes += PacketSize;
        }

        // ── 녹화: 들어오는 스트림을 다시 인코딩하지 않고 그대로 파일(조각)에 씀 ──
        Func<Stream> _recOpen;
        Stream _recOut;
        Session _recSession;
        bool _recOn;
        long _recBytes;
        /// <summary>녹화 중 쓰기 오류 (없으면 null)</summary>
        public string RecError { get { lock (_lock) return _recError; } }
        string _recError;
        public long RecBytes { get { lock (_lock) return _recBytes; } }
        /// <summary>녹화한 영상이 HEVC 인지 (mp4 로 옮길 때 hvc1 태그)</summary>
        public bool RecIsHevc { get { lock (_lock) return _recHevc; } set { lock (_lock) _recHevc = value; } }
        bool _recHevc;
        /// <summary>지금 조각에 쓰는 중인지 (첫 키프레임을 기다리는 동안은 false)</summary>
        public bool RecWriting { get { lock (_lock) return _recOut != null; } }
        long _recMs, _recSegMs, _recLastMs;
        /// <summary>지금까지 파일에 쓴 길이 (초): 멈춘 동안 · 첫 키프레임을 기다린 동안은 세지 않아 결과 파일 길이와 같다</summary>
        public double RecSeconds { get { lock (_lock) return (_recMs + (_recOut != null ? Math.Max(0, _recLastMs - _recSegMs) : 0)) / 1000.0; } }
        readonly List<RecSpan> _recSpans = new List<RecSpan>();
        /// <summary>지금 여는 조각이 실제로 언제 시작했는지 적어 둔다 (경기가 끝난 뒤에 책갈피를 맞출 때 씀)</summary>
        void RecSpanLocked(long now) => _recSpans.Add(new RecSpan { Utc = RecMarks.UtcNow().AddMilliseconds(-Math.Max(0, now - _recSegMs)), At = _recMs / 1000.0 });
        /// <summary>파일의 각 구간이 실제로 언제였는지 (RecEnd 뒤에 부름)</summary>
        public List<RecSpan> RecSpans { get { lock (_lock) return _recSpans.Where(x => x.Len > 0).ToList(); } }
        public void RecReset() { lock (_lock) { RecCloseLocked(); _recSpans.Clear(); _recMs = 0; _recBytes = 0; _recHevc = false; } }

        /// <summary>녹화 시작 · 다시 시작: openSegment 가 연 새 조각에 씀.
        /// preroll = true(시작): 지금 GOP 부터 바로 / false(일시정지 뒤 다시 시작): 다음 키프레임부터 (멈춘 동안의 화면이 들어가지 않게)</summary>
        public void RecBegin(Func<Stream> openSegment, bool preroll = true)
        {
            lock (_lock)
            {
                RecCloseLocked(); _recOpen = openSegment; _recError = null; _recOn = true;
                // 지금 GOP(마지막 키프레임부터 지금까지)를 먼저 써서 누른 순간부터 빠짐없이 녹화 (앞에 최대 키프레임 간격만큼 더 들어감)
                var c = _current;
                if (!preroll || c == null || c.Session != _session || c.Blocks.Count == 0) return;
                try
                {
                    _recOut = _recOpen();
                    _recSession = c.Session;
                    _recSegMs = c.StartMs; _recLastMs = c.EndMs; RecSpanLocked(_clock());
                    if (c.Session.VideoStreamType == 0x24) _recHevc = true;
                    if (c.Session.Pat != null) _recOut.Write(c.Session.Pat, 0, PacketSize);
                    if (c.Session.Pmt != null) _recOut.Write(c.Session.Pmt, 0, PacketSize);
                    for (int i = 0; i < c.Blocks.Count; i++)
                    {
                        int len = i == c.Blocks.Count - 1 ? c.LastLen : BlockSize;
                        _recOut.Write(c.Blocks[i], 0, len); _recBytes += len;
                    }
                }
                catch (Exception ex) { _recError = ex.Message; _recOn = false; RecCloseLocked(); }
            }
        }

        /// <summary>일시정지 · 정지: 지금 조각을 닫고 그만 씀</summary>
        public void RecEnd()
        {
            lock (_lock) { _recOn = false; RecCloseLocked(); }
        }

        void RecCloseLocked()
        {
            if (_recOut != null) { try { _recOut.Dispose(); } catch { } _recOut = null; long ms = Math.Max(0, _recLastMs - _recSegMs); _recMs += ms; if (_recSpans.Count > 0) _recSpans[_recSpans.Count - 1].Len = ms / 1000.0; }
            _recSession = null;
        }

        void RecPacket(Session s, byte[] p, int o, bool key, long now)
        {
            if (_recOut != null && _recSession != s) RecCloseLocked();
            if (_recOut == null)
            {
                if (!key || _recOpen == null) return;            // 조각은 항상 키프레임에서 시작
                try
                {
                    _recOut = _recOpen();
                    _recSession = s;
                    _recSegMs = _recLastMs = now; RecSpanLocked(now);
                    if (s.VideoStreamType == 0x24) _recHevc = true;
                    if (s.Pat != null) _recOut.Write(s.Pat, 0, PacketSize);
                    if (s.Pmt != null) _recOut.Write(s.Pmt, 0, PacketSize);
                }
                catch (Exception ex) { _recError = ex.Message; _recOn = false; RecCloseLocked(); return; }
            }
            // 키프레임마다 디스크로 내보냄: 앱이 갑자기 끝나도 마지막 2초쯤만 잃는다
            try { if (key) _recOut.Flush(); _recOut.Write(p, o, PacketSize); _recBytes += PacketSize; _recLastMs = now; }
            catch (Exception ex) { _recError = ex.Message; _recOn = false; RecCloseLocked(); }
        }

        static byte[] Copy(byte[] p, int o)
        {
            var b = new byte[PacketSize];
            Buffer.BlockCopy(p, o, b, 0, PacketSize);
            return b;
        }

        static int SectionStart(byte[] p, int o, int afc)
        {
            if ((afc & 1) == 0) return -1;
            int ps = o + 4;
            if ((afc & 2) != 0) ps += 1 + p[o + 4];
            if (ps >= o + PacketSize) return -1;
            int sec = ps + 1 + p[ps];
            return sec < o + PacketSize - 3 ? sec : -1;
        }

        static void ParsePat(Session s, byte[] p, int o, int afc)
        {
            int sec = SectionStart(p, o, afc);
            if (sec < 0 || p[sec] != 0x00) return;
            int len = ((p[sec + 1] & 0x0F) << 8) | p[sec + 2];
            int end = Math.Min(sec + 3 + len - 4, o + PacketSize);
            for (int i = sec + 8; i + 4 <= end; i += 4)
            {
                int prog = (p[i] << 8) | p[i + 1];
                int pid = ((p[i + 2] & 0x1F) << 8) | p[i + 3];
                if (prog != 0) { s.PmtPid = pid; return; }
            }
        }

        static void ParsePmt(Session s, byte[] p, int o, int afc)
        {
            int sec = SectionStart(p, o, afc);
            if (sec < 0 || p[sec] != 0x02) return;
            int len = ((p[sec + 1] & 0x0F) << 8) | p[sec + 2];
            int end = Math.Min(sec + 3 + len - 4, o + PacketSize);
            if (sec + 12 > end) return;
            int pil = ((p[sec + 10] & 0x0F) << 8) | p[sec + 11];
            for (int i = sec + 12 + pil; i + 5 <= end;)
            {
                int type = p[i];
                int pid = ((p[i + 1] & 0x1F) << 8) | p[i + 2];
                int esl = ((p[i + 3] & 0x0F) << 8) | p[i + 4];
                if (type == 0x1B || type == 0x24 || type == 0x02 || type == 0x01 || type == 0x10)
                {
                    s.VideoPid = pid;
                    s.VideoStreamType = type;
                    return;
                }
                i += 5 + esl;
            }
        }

        void Evict(long now)
        {
            long cutoff = now - WindowSeconds * 1000L;
            while (_chunks.Count > 1)
            {
                var first = _chunks.First.Value;
                var second = _chunks.First.Next.Value;
                bool old = second.StartMs <= cutoff;                  // 두 번째 덩어리만으로도 구간을 다 덮음
                bool overMem = MaxBytes > 0 && _totalBytes > MaxBytes;
                if (!old && !overMem) break;
                if (first == _current) break;
                _totalBytes -= first.Bytes;
                _chunks.RemoveFirst();
            }
        }

        /// <summary>지금 버퍼에 있는 것(seconds &gt; 0 이면 최근 그만큼)을 조각의 줄로. 참조만 모으므로 즉시 끝나고, '저장 후 새로 시작' 의 자른 시점도 바꾸지 않는다</summary>
        public Reel TakeReel(int seconds = 0)
        {
            lock (_lock)
            {
                if (_chunks.Count == 0) return null;
                var ses = _chunks.Last.Value.Session; if (ses.Pat == null || ses.Pmt == null) return null;
                long now = _clock(), cutoff = seconds > 0 ? now - seconds * 1000L : long.MinValue;
                LinkedListNode<Chunk> start = null;
                for (var n = _chunks.Last; n != null && n.Value.Session == ses; n = n.Previous) { start = n; if (n.Value.StartMs <= cutoff) break; }
                var r = new Reel { Header = new byte[PacketSize * 2], IsHevc = ses.VideoStreamType == 0x24, VideoPid = ses.VideoPid, Utc = RecMarks.UtcNow().AddMilliseconds(-(now - start.Value.StartMs)) };
                Buffer.BlockCopy(ses.Pat, 0, r.Header, 0, PacketSize); Buffer.BlockCopy(ses.Pmt, 0, r.Header, PacketSize, PacketSize);
                for (var n = start; n != null; n = n.Next)
                {
                    var c = n.Value; var p = new Reel.Part { StartMs = c.StartMs, EndMs = c.EndMs, Bytes = c.Bytes };
                    for (int i = 0; i < c.Blocks.Count; i++) p.Data.Add(new ArraySegment<byte>(c.Blocks[i], 0, i == c.Blocks.Count - 1 ? c.LastLen : BlockSize));
                    if (p.Data.Count > 0) r.Parts.Add(p);
                }
                r.Place();
                return r.Parts.Count == 0 ? null : r;
            }
        }

        /// <summary>
        /// 최근 WindowSeconds 만큼을 키프레임에서 시작하도록 잘라 반환.
        /// 데이터 복사 없이 블록 참조만 모으므로 즉시 반환된다.
        /// </summary>
        /// <param name="peek">true = 보기만 (스크린샷 · '저장 후 새로 시작' 방식의 자른 시점을 바꾸지 않음)</param>
        public Snapshot TakeSnapshot(int seconds = 0, bool peek = false)
        {
            lock (_lock)
            {
                if (_chunks.Count == 0) return null;
                long now = _clock();
                int win = seconds > 0 ? Math.Min(seconds, WindowSeconds) : WindowSeconds;
                long cutoff = now - win * 1000L;
                var lastSession = _chunks.Last.Value.Session;

                LinkedListNode<Chunk> start = null;
                for (var n = _chunks.Last; n != null && n.Value.Session == lastSession; n = n.Previous)
                {
                    if (n.Value.EndMs < cutoff) break;
                    // 저장 후 새로 시작: 이미 저장한 구간(잘라 낸 시점 전에 시작한 조각)은 넣지 않는다
                    if (_cutMode && !peek && n.Value.StartMs < _cutMs) break;
                    start = n;
                    if (n.Value.StartMs <= cutoff) break;
                }
                if (start == null) return null;
                if (lastSession.Pat == null || lastSession.Pmt == null) return null;

                var snap = new Snapshot
                {
                    IsHevc = lastSession.VideoStreamType == 0x24,
                    Header = new byte[PacketSize * 2]
                };
                Buffer.BlockCopy(lastSession.Pat, 0, snap.Header, 0, PacketSize);
                Buffer.BlockCopy(lastSession.Pmt, 0, snap.Header, PacketSize, PacketSize);

                long endMs = start.Value.EndMs;
                for (var n = start; n != null; n = n.Next)
                {
                    var c = n.Value;
                    for (int i = 0; i < c.Blocks.Count; i++)
                    {
                        int len = i == c.Blocks.Count - 1 ? c.LastLen : BlockSize;
                        snap.Data.Add(new ArraySegment<byte>(c.Blocks[i], 0, len));
                        snap.Bytes += len;
                    }
                    endMs = c.EndMs;
                }
                snap.Seconds = Math.Max(0, (endMs - start.Value.StartMs) / 1000.0);
                if (_cutMode && !peek) _cutMs = endMs;   // 다음 저장은 여기 뒤부터
                return snap;
            }
        }
    }
}
