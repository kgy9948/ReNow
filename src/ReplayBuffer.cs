using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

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

        /// <summary>
        /// 최근 WindowSeconds 만큼을 키프레임에서 시작하도록 잘라 반환.
        /// 데이터 복사 없이 블록 참조만 모으므로 즉시 반환된다.
        /// </summary>
        public Snapshot TakeSnapshot(int seconds = 0)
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
                    if (_cutMode && n.Value.StartMs < _cutMs) break;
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
                if (_cutMode) _cutMs = endMs;   // 다음 저장은 여기 뒤부터
                return snap;
            }
        }
    }
}
