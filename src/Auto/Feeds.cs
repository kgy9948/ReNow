using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace ReplayLite
{
    /// <summary>게임 하나와 이어지는 통로에 넘기는 것: 설정 · 실행 파일 위치 · 이벤트 보내기</summary>
    public sealed class FeedCtx
    {
        public GameDef Def;
        public GameClip Set;          // 이 게임의 설정 사본 (이름 · 폴더 · 포트 · 규칙)
        public AppSettings App;
        public string ExePath;        // 실행 중인 게임 파일 (모르면 null)
        public Action<string, ClipSpan> Send;
        public Func<DateTime> Clock = () => DateTime.Now;
        public DateTime Now => Clock();
        HashSet<string> _want;

        public bool Wants(string tag) => (_want ?? (_want = GameDef.Csv(Def.Events_(App)))).Contains(tag);
        public void Emit(string tag, ClipSpan sp = null) { if (tag != null && Wants(tag)) Send?.Invoke(tag, sp); }

        /// <summary>고른 이벤트 중 앞에 적은 것 하나만 (풀 콤보가 꺼져 있으면 클리어로)</summary>
        public void EmitFirst(ClipSpan sp, params string[] tags) { var t = tags.FirstOrDefault(x => x != null && Wants(x)); if (t != null) Send?.Invoke(t, sp); }

        /// <summary>경기 · 곡이 끝난 뒤에야 알 수 있는 이벤트: 시작을 알면 거기서부터, 모르면 정한 길이만큼</summary>
        public ClipSpan Whole(DateTime? start = null)
        {
            int len = Def.LengthOf(Set);
            if (start.HasValue && Now - start.Value > TimeSpan.FromMinutes(20)) start = null;
            return new ClipSpan { From = start?.AddSeconds(-2) ?? Now.AddSeconds(-len), Whole = true };
        }

        /// <summary>설정에 적은 내 이름들 (쉼표로 여러 개)</summary>
        public string[] Me => (Set.Name ?? "").Split(',').Select(x => x.Trim()).Where(x => x.Length > 0).ToArray();
        public bool IsMe(string name) => !string.IsNullOrEmpty(name) && Me.Any(m => string.Equals(m, name.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>게임이 켜져 있는 동안만 도는 통로. 게임이 꺼지면 버린다 (게임이 없을 때는 스레드도 없음)</summary>
    public abstract class Feed : IDisposable
    {
        public FeedCtx C;
        /// <summary>true = 로그 읽기처럼 가벼운 것끼리 한 스레드를 나눠 씀, false = 자기 스레드</summary>
        public virtual bool Shared => false;
        public virtual int Every => 500;
        /// <summary>게임과 실제로 이어졌는지 (자료를 받았는지)</summary>
        public volatile bool Connected;
        /// <summary>화면에 보일 문제 · 안내 (없으면 "")</summary>
        public volatile string Note = "";
        protected volatile bool Stop;
        public abstract void Tick();
        public virtual void Dispose() { Stop = true; }
        /// <summary>[연결 확인]: 게임이 꺼져 있어도 볼 수 있는 것 (파일이 있는지 등)</summary>
        public virtual string Check() => null;
        protected bool Nap(int ms) { for (int i = 0; i < ms && !Stop; i += 50) Thread.Sleep(50); return !Stop; }
    }

    // ─────────────────────────────────────────────
    //  실행 중인 프로세스 이름 (3초에 한 번, 스냅숏 한 번으로 모든 게임을 본다)
    // ─────────────────────────────────────────────
    static class ProcList
    {
        // SYSTEM_PROCESS_INFORMATION: 다음 칸까지의 거리 0, 이름(UNICODE_STRING) 56, 번호 80 (32비트는 68).
        // .NET 의 Process.GetProcessesByName 이 안에서 쓰는 것과 같은 호출이다. 프로세스마다 객체를 만들지 않아 가볍다 (3초마다 도는 일)
        [DllImport("ntdll.dll")] static extern int NtQuerySystemInformation(int cls, IntPtr buf, int len, out int need);
        static IntPtr _buf; static int _len = 1 << 20; static readonly object Gate = new object();
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageNameW(IntPtr h, uint flags, StringBuilder sb, ref int size);

        public static Dictionary<string, uint> Snapshot()
        {
            var d = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
            lock (Gate)
            {
                if (_buf == IntPtr.Zero) _buf = Marshal.AllocHGlobal(_len);
                for (int i = 0; i < 6; i++)
                {
                    int st = NtQuerySystemInformation(5, _buf, _len, out int need);
                    if (st == 0) break;
                    if (st != unchecked((int)0xC0000004) || i == 5) return d;   // 칸이 모자람 → 늘려서 다시
                    Marshal.FreeHGlobal(_buf); _len = Math.Max(_len, need) + (1 << 18); _buf = Marshal.AllocHGlobal(_len);
                }
                bool x64 = IntPtr.Size == 8;
                for (IntPtr p = _buf; ;)
                {
                    int n = Marshal.ReadInt16(p, 56) & 0xFFFF; IntPtr name = Marshal.ReadIntPtr(p, x64 ? 64 : 60);
                    if (n > 0 && name != IntPtr.Zero) d[Marshal.PtrToStringUni(name, n / 2)] = (uint)Marshal.ReadIntPtr(p, x64 ? 80 : 68).ToInt64();
                    int next = Marshal.ReadInt32(p); if (next == 0) break; p += next;
                }
            }
            return d;
        }

        /// <summary>실행 파일의 전체 경로 (게임 폴더의 로그를 찾는 데만 씀. 게임 메모리는 건드리지 않음)</summary>
        public static string PathOf(uint pid)
        {
            IntPtr h = OpenProcess(0x1000, false, pid);   // PROCESS_QUERY_LIMITED_INFORMATION
            if (h == IntPtr.Zero) return null;
            try { var sb = new StringBuilder(1024); int n = sb.Capacity; return QueryFullProcessImageNameW(h, 0, sb, ref n) ? sb.ToString() : null; }
            finally { CloseHandle(h); }
        }
    }

    // ─────────────────────────────────────────────
    //  로그 따라 읽기
    // ─────────────────────────────────────────────
    /// <summary>
    /// 계속 자라는 로그 파일의 새 줄만 읽는다. 읽을 때마다 짧게 열었다 닫고(FileShare.ReadWrite|Delete) 게임의 쓰기 · 이름 바꾸기를 막지 않는다.
    /// 처음 붙을 때 이미 있던 줄은 old=true 로 넘긴다 (내 이름 같은 것만 알아내고 클립은 만들지 않음).
    /// </summary>
    public sealed class LogTail
    {
        const int Head = 256 * 1024, Tail = 1024 * 1024, Step = 4 * 1024 * 1024;
        public string Path { get; private set; }
        long _pos; bool _started; byte[] _sig; byte[] _rest = new byte[0]; Encoding _enc;
        static readonly Encoding Utf8Strict = new UTF8Encoding(false, true);

        /// <returns>파일을 읽을 수 있었는지</returns>
        public bool Poll(string path, Action<string, bool> line)
        {
            bool first = !_started; _started = true;
            if (string.IsNullOrEmpty(path)) return false;
            if (!string.Equals(path, Path, StringComparison.OrdinalIgnoreCase)) { bool attach = first; Path = path; _pos = 0; _rest = new byte[0]; _sig = null; _enc = null; if (attach) return Attach(line); }
            try
            {
                using (var fs = Open(path))
                {
                    long len = fs.Length;
                    if (len < _pos || (_sig != null && len > _pos && !SameHead(fs))) { _pos = 0; _rest = new byte[0]; _sig = null; _enc = null; }   // 새로 만들어짐
                    if (_sig == null || _sig.Length < 64) TakeHead(fs);
                    if (len == _pos) return true;
                    if (len - _pos > 2L * Step) { _pos = len - Step; _rest = new byte[0]; SkipToLine(fs); }
                    Read(fs, len, line, false);
                    return true;
                }
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        static FileStream Open(string p) => new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16);

        bool Attach(Action<string, bool> line)
        {
            try
            {
                using (var fs = Open(Path))
                {
                    long len = fs.Length;
                    TakeHead(fs);
                    if (len > Head + Tail)
                    {
                        _pos = 0; Read(fs, Head, line, true); _rest = new byte[0];
                        _pos = len - Tail; SkipToLine(fs);
                    }
                    Read(fs, len, line, true);
                    return true;
                }
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        void SkipToLine(FileStream fs) { fs.Position = _pos; int b; while ((b = fs.ReadByte()) >= 0) { _pos++; if (b == '\n') break; } }

        void TakeHead(FileStream fs)
        {
            fs.Position = 0; var b = new byte[64]; int n = fs.Read(b, 0, 64); Array.Resize(ref b, n); _sig = b;
            if (_enc == null && n >= 2 && b[0] == 0xFF && b[1] == 0xFE) _enc = Encoding.Unicode;
        }
        bool SameHead(FileStream fs) { fs.Position = 0; var b = new byte[_sig.Length]; int n = fs.Read(b, 0, b.Length); return n == b.Length && b.SequenceEqual(_sig); }

        void Read(FileStream fs, long until, Action<string, bool> line, bool old)
        {
            fs.Position = _pos;
            var buf = new byte[1 << 16];
            while (_pos < until && _pos < fs.Length)
            {
                int n = fs.Read(buf, 0, (int)Math.Min(buf.Length, until - _pos)); if (n <= 0) break;
                _pos += n;
                var all = new byte[_rest.Length + n]; Buffer.BlockCopy(_rest, 0, all, 0, _rest.Length); Buffer.BlockCopy(buf, 0, all, _rest.Length, n);
                int s = 0, w = _enc == Encoding.Unicode ? 2 : 1;
                for (int i = 0; i + w <= all.Length; i += w)
                {
                    if (all[i] != '\n' || (w == 2 && all[i + 1] != 0)) continue;
                    Emit(all, s, i - s, line, old); s = i + w;
                }
                _rest = all.Length - s > 1 << 20 ? new byte[0] : all.Skip(s).ToArray();   // 끝나지 않은 줄은 다음에
            }
        }

        void Emit(byte[] b, int s, int n, Action<string, bool> line, bool old)
        {
            if (n <= 0 || n > 1 << 20) return;
            string t;
            if (_enc != null) t = _enc.GetString(b, s, n);
            else try { t = Utf8Strict.GetString(b, s, n); } catch (DecoderFallbackException) { t = Encoding.Default.GetString(b, s, n); }   // 옛 자바 · 옛 게임: Windows 글자표
            t = t.Trim('\r', '\uFEFF');
            if (t.Length == 0) return;
            try { line(t, old); } catch (Exception ex) { Log.Write("로그 줄 처리 오류: " + ex.Message); }
        }
    }

    /// <summary>로그로 이벤트를 아는 게임. Line 에서 상태를 갱신하고 이벤트를 보낸다 (old 줄의 이벤트는 여기서 막음)</summary>
    public abstract class LogFeed : Feed
    {
        public override bool Shared => true;
        readonly LogTail _tail = new LogTail();
        string _path; DateTime _next;
        bool _old;

        /// <summary>읽을 로그 파일 (여러 후보면 가장 최근에 쓰인 것). 없으면 null</summary>
        protected abstract string Find();
        public abstract void Line(string s);
        /// <summary>이미 지나간 줄을 읽는 중</summary>
        protected bool Old => _old;
        protected void Emit(string tag, ClipSpan sp = null) { if (!_old) C.Emit(tag, sp); }

        public override void Tick()
        {
            var now = DateTime.UtcNow;
            if (now >= _next) { _next = now.AddSeconds(_path == null ? 2 : 5); _path = Path_() ?? _path; }
            Connected = _tail.Poll(_path, Feed_);
            Note = _path == null ? "로그 파일을 찾지 못했습니다" : NameNote();
        }

        protected string Path_()
        {
            string p = C.Set.Path;
            if (!string.IsNullOrWhiteSpace(p))
            {
                try { if (File.Exists(p)) return p; if (Directory.Exists(p)) return FindIn(p) ?? Find(); } catch { }
            }
            try { return Find(); } catch { return null; }
        }
        /// <summary>사용자가 폴더를 골랐을 때</summary>
        protected virtual string FindIn(string dir) => null;
        string NameNote() => C.Def.NameLabel != null && !C.Def.NameOptional && C.Me.Length == 0 ? "내 이름을 적어야 구분할 수 있습니다" : "";

        int _bad;
        void Feed_(string s, bool old)
        {
            _old = old;
            try { Line(s); }
            catch (Exception ex) when (ex is FormatException || ex is IndexOutOfRangeException || ex is ArgumentException || ex is OverflowException) { if (_bad++ < 5) Log.Write(C.Def.Ko + " 로그에 모르는 줄: " + ex.Message); }   // 깨진 줄 하나 때문에 멈추지 않게
            finally { _old = false; }
        }
        /// <summary>시험용: 파일 없이 줄을 넣는다</summary>
        public void Test(string s, bool old = false) => Feed_(s, old);

        public override string Check()
        {
            string p = Path_();
            return p == null ? "✗ " + I18n.T("로그 파일을 찾지 못했습니다") : "✓ " + I18n.T("로그 파일") + ": " + p + " (" + File.GetLastWriteTime(p).ToString("yyyy-MM-dd HH:mm") + ")";
        }

        // ── 자주 쓰는 폴더 ──
        protected static string Local(string p) => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), p);
        protected static string Roaming(string p) => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), p);
        protected static string LocalLow(string p) => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "LocalLow", p);
        protected static string Docs(string p) => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), p);
        protected static string Home(string p) => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), p);
        /// <summary>실행 파일에서 위로 up 칸 올라간 폴더 아래</summary>
        protected string Beside(int up, string p)
        {
            string d = C.ExePath == null ? null : System.IO.Path.GetDirectoryName(C.ExePath);
            for (int i = 0; i < up && d != null; i++) d = System.IO.Path.GetDirectoryName(d);
            return d == null ? null : System.IO.Path.Combine(d, p);
        }
        protected static string InSteam(string p) => GameEvents.SteamLibraries().Select(l => System.IO.Path.Combine(l, "steamapps", "common", p)).FirstOrDefault(x => File.Exists(x) || Directory.Exists(x));
        protected static string Exists(params string[] ps) => ps.FirstOrDefault(p => p != null && File.Exists(p));
        protected static string Newest(string dir, string pattern, bool sub = false)
        {
            if (dir == null || !Directory.Exists(dir)) return null;
            return new DirectoryInfo(dir).EnumerateFiles(pattern, sub ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly).OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault()?.FullName;
        }
    }

    // ─────────────────────────────────────────────
    //  새 파일이 생기거나 다시 쓰인 것을 신호로 쓰는 게임 (내용을 풀거나 해독하지 않음)
    // ─────────────────────────────────────────────
    public abstract class DirFeed : Feed
    {
        public override bool Shared => true;
        public override int Every => 1000;
        Dictionary<string, DateTime> _seen; string _dir; DateTime _next;
        protected abstract string Dir();
        protected virtual string Pattern => "*";
        protected virtual bool Deep => false;
        protected virtual bool Folders => false;
        /// <summary>한 번에 생긴 것들 (이름은 폴더 기준 상대 경로)</summary>
        public abstract void Changed(string dir, List<string> names);
        /// <summary>쓰는 중일 수 있는 파일: 이만큼 조용해진 뒤에 알린다</summary>
        protected virtual int SettleMs => 0;
        readonly Dictionary<string, DateTime> _wait = new Dictionary<string, DateTime>();

        string Where() { string p = C.Set.Path; try { if (!string.IsNullOrWhiteSpace(p) && Directory.Exists(p)) return p; return Dir(); } catch { return null; } }

        public override void Tick()
        {
            var now = DateTime.UtcNow;
            if (_dir == null || now >= _next) { _next = now.AddSeconds(5); var d = Where(); if (d != _dir) { _dir = d; } }
            if (_dir == null || !Directory.Exists(_dir)) { Connected = false; Note = "기록 폴더를 찾지 못했습니다"; if (_seen == null) _seen = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase); return; }
            Connected = true; Note = "";
            Scan(_dir, now);
        }

        public void Scan(string dir, DateTime now)
        {
            var cur = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var di = new DirectoryInfo(dir); int root = di.FullName.TrimEnd('\\').Length + 1;
                var opt = Deep ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
                foreach (var f in Folders ? di.EnumerateDirectories(Pattern, opt).Cast<FileSystemInfo>() : di.EnumerateFiles(Pattern, opt)) cur[f.FullName.Substring(root)] = Folders ? f.CreationTimeUtc : f.LastWriteTimeUtc;
            }
            catch (IOException) { return; }
            catch (UnauthorizedAccessException) { return; }
            if (_seen == null) { _seen = cur; return; }   // 처음: 이미 있던 것은 지나간 기록
            foreach (var kv in cur) if (!_seen.TryGetValue(kv.Key, out var t) || t != kv.Value) _wait[kv.Key] = now;
            _seen = cur;
            var ready = _wait.Where(w => (now - w.Value).TotalMilliseconds >= SettleMs).Select(w => w.Key).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
            if (ready.Count == 0) return;
            foreach (var r in ready) _wait.Remove(r);
            try { Changed(dir, ready); } catch (Exception ex) { Log.Write("기록 폴더 처리 오류: " + ex.Message); }
        }

        public override string Check() { string d = Where(); return d == null || !Directory.Exists(d) ? "✗ " + I18n.T("기록 폴더를 찾지 못했습니다") : "✓ " + I18n.T("기록 폴더") + ": " + d; }
        protected static string ReadText(string p) { using (var fs = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) using (var sr = new StreamReader(fs, Encoding.UTF8)) return sr.ReadToEnd(); }
    }

    // ─────────────────────────────────────────────
    //  게임이 다른 프로그램용으로 공개한 공유 메모리 (이름 있는 파일 매핑, 읽기 전용)
    // ─────────────────────────────────────────────
    public abstract class MapFeed : Feed
    {
        public override int Every => 200;
        readonly Dictionary<string, MemoryMappedFile> _maps = new Dictionary<string, MemoryMappedFile>();

        /// <returns>필요한 만큼의 사본 (매핑이 없으면 null)</returns>
        protected byte[] Map(string name, int size, long offset = 0)
        {
            try
            {
                if (!_maps.TryGetValue(name, out var m)) _maps[name] = m = MemoryMappedFile.OpenExisting(name, MemoryMappedFileRights.Read);
                using (var v = m.CreateViewStream(0, 0, MemoryMappedFileAccess.Read))
                {
                    if (v.Length < offset + 4) return null;
                    v.Position = offset;
                    var b = new byte[(int)Math.Min(size, v.Length - offset)]; int n = 0, r;
                    while (n < b.Length && (r = v.Read(b, n, b.Length - n)) > 0) n += r;
                    return b;
                }
            }
            catch (FileNotFoundException) { return null; }
            catch (IOException) { Drop(name); return null; }
            catch (UnauthorizedAccessException) { Drop(name); return null; }
        }
        void Drop(string name) { if (_maps.TryGetValue(name, out var m)) { m.Dispose(); _maps.Remove(name); } }
        public override void Dispose() { base.Dispose(); foreach (var m in _maps.Values) m.Dispose(); _maps.Clear(); }
    }

    // ─────────────────────────────────────────────
    //  UDP: 게임이 켜져 있을 때만 포트를 연다
    // ─────────────────────────────────────────────
    public abstract class UdpFeed : Feed
    {
        UdpClient _udp; DateTime _last = DateTime.MinValue; int _port;
        /// <summary>F1 은 콘솔 · 다른 PC 에서 보내는 것도 받는다. 나머지는 이 PC 안에서만 (방화벽 창이 뜨지 않게)</summary>
        protected virtual IPAddress Bind => IPAddress.Loopback;
        public abstract void Packet(byte[] p);
        public bool Listening => _udp != null;

        public override void Tick()
        {
            if (_udp == null)
            {
                _port = C.Def.PortOf(C.App);
                try
                {
                    var u = new UdpClient();
                    u.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                    u.Client.Bind(new IPEndPoint(Bind, _port));
                    u.Client.ReceiveTimeout = 1000;
                    _udp = u; Note = "";
                }
                catch (SocketException ex)
                {
                    string msg = "포트 " + _port + " 를 다른 프로그램이 쓰고 있습니다 (포트를 바꾸거나 그 프로그램의 포워딩을 쓰세요)";
                    if (Note != msg) { Note = msg; Log.Write($"{C.Def.Ko}: 포트 {_port} 열기 실패: {ex.Message}"); }
                    Nap(5000); return;
                }
            }
            var ep = new IPEndPoint(IPAddress.Any, 0);
            byte[] p;
            try { p = _udp.Receive(ref ep); }
            catch (SocketException) { Connected = (DateTime.Now - _last).TotalSeconds < 5; return; }
            catch (ObjectDisposedException) { return; }
            _last = DateTime.Now; Connected = true;
            try { Packet(p); } catch (Exception ex) { Log.Write(C.Def.Ko + " 패킷 오류: " + ex.Message); }
        }
        public override int Every => 0;
        public override void Dispose() { base.Dispose(); try { _udp?.Close(); } catch { } }

        public override string Check()
        {
            int port = C.Def.PortOf(C.App);
            try { using (var u = new UdpClient()) { u.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true); u.Client.Bind(new IPEndPoint(Bind, port)); } return "✓ " + I18n.T($"포트 {port} 를 열 수 있습니다 (게임이 자료를 보내면 '연결됨'으로 바뀝니다)"); }
            catch (SocketException) { return "✗ " + I18n.T($"포트 {port} 를 다른 프로그램이 쓰고 있습니다 (포트를 바꾸거나 그 프로그램의 포워딩을 쓰세요)"); }
        }
    }

    // ─────────────────────────────────────────────
    //  이 PC 안의 HTTP · WebSocket
    // ─────────────────────────────────────────────
    public abstract class HttpFeed : Feed
    {
        string _lastErr;
        protected abstract void Poll();
        protected abstract string ProbeUrl { get; }

        public override void Tick()
        {
            try { Poll(); Connected = true; _lastErr = null; }
            catch (WebException ex)
            {
                Connected = false;
                if (ex.Status.ToString() != _lastErr) { _lastErr = ex.Status.ToString(); Log.Write(C.Def.Ko + " 연결 대기: " + ex.Message); }
            }
        }

        public static string Get(string url, int timeout = 1500)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Timeout = timeout; req.ReadWriteTimeout = timeout; req.Proxy = null; req.AllowAutoRedirect = false;
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) return sr.ReadToEnd();
        }

        public override string Check()
        {
            try { Get(ProbeUrl); return "✓ " + I18n.T("응답이 왔습니다") + ": " + ProbeUrl.Split('?')[0]; }
            catch (Exception ex) { return "✗ " + I18n.T("응답이 없습니다 (게임 · 프로그램이 켜져 있어야 합니다)") + ": " + ex.Message; }
        }
    }

    public static class Ws
    {
        /// <summary>연결해서 끝날 때까지 메시지를 넘긴다. 못 붙으면 예외</summary>
        public static void Run(string url, Func<bool> stop, Action open, Action<string> msg)
        {
            using (var ws = new ClientWebSocket())
            using (var cts = new CancellationTokenSource(2000))
            {
                ws.ConnectAsync(new Uri(url), cts.Token).Wait();
                open?.Invoke();
                var buf = new byte[64 * 1024]; var ms = new MemoryStream();
                while (!stop() && ws.State == WebSocketState.Open)
                {
                    var rt = ws.ReceiveAsync(new ArraySegment<byte>(buf), CancellationToken.None);
                    while (!rt.Wait(1000)) if (stop()) { try { ws.Abort(); } catch { } return; }   // 경기 밖에서는 메시지가 거의 없다
                    var r = rt.Result;
                    if (r.MessageType == WebSocketMessageType.Close) return;
                    ms.Write(buf, 0, r.Count);
                    if (ms.Length > 16 << 20) return;
                    if (!r.EndOfMessage) continue;
                    string text = Encoding.UTF8.GetString(ms.ToArray()); ms.SetLength(0);
                    try { msg(text); } catch (Exception ex) { Log.Write("메시지 처리 오류: " + ex.Message); }
                }
            }
        }
        public static string Err(Exception ex) { var e = ex is AggregateException ? ex.InnerException ?? ex : ex; return (e.InnerException ?? e).Message; }
    }
}
