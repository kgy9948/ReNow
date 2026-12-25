using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ReplayLite
{
    public enum RecState { Off, On, Paused, Finishing }

    /// <summary>
    /// 녹화 (녹화 시작 · 일시정지 · 이어서 녹화 · 녹화 종료).
    /// 리플레이 버퍼가 받는 스트림(이미 인코딩된 MPEG-TS)을 그대로 조각 파일로 쓰고,
    /// 정지하면 조각들을 ffmpeg concat(-c copy) 으로 하나의 파일로 잇는다 → 인코더를 하나 더 돌리지 않음.
    /// 일시정지한 동안은 쓰지 않고, 다시 시작하면 새 조각을 연다 (concat 이 시간을 이어 붙여 빈 구간이 없음).
    /// </summary>
    public sealed class Recorder
    {
        readonly ReplayEngine _eng;
        readonly List<Seg> _segments = new List<Seg>();
        string _dir;
        DateTime _startedAt;
        string _target;

        public event Action StateChanged;
        /// <summary>파일을 만드는 중(Finishing)에도 새 녹화를 시작할 수 있다: 긴 녹화를 잇는 몇 분 동안 단축키를 눌러도 아무 일이 없던 문제</summary>
        public RecState State => _st != RecState.Off ? _st : _finishing > 0 ? RecState.Finishing : RecState.Off;
        RecState _st = RecState.Off; volatile int _finishing;
        public bool Active => State == RecState.On || State == RecState.Paused;
        /// <summary>파일에 실제로 쓴 길이 (일시정지한 시간 · 첫 화면을 기다린 시간 빼고)</summary>
        public TimeSpan Elapsed => State == RecState.Off ? TimeSpan.Zero : TimeSpan.FromSeconds(_eng.Buffer.RecSeconds);
        /// <summary>녹화 중인데 아직 쓰지 않는 중: 시작 · 이어서 녹화 직후 다음 키프레임(최대 2초)이나 녹화할 화면을 기다림</summary>
        public bool Waiting => State == RecState.On && !_eng.Buffer.RecWriting;
        public string Error => Active ? _eng.Buffer.RecError : null;

        public Recorder(ReplayEngine eng) { _eng = eng; }

        static string TempRoot => TempRootForTest ?? Path.Combine(Path.GetTempPath(), "ReNow-rec");   // 옛 이름 그대로: 업데이트 전에 비정상 종료로 남은 조각도 살림
        internal static string TempRootForTest;
        /// <summary>저장 폴더 안의 조각 자리 (임시 폴더가 있는 드라이브에 자리가 적을 때)</summary>
        internal const string NearDir = ".rewynd-rec";
        static string NearRoot(AppSettings s) => Path.Combine(ReplayEngine.ClipRoot(s), NearDir);
        static long Free(string path) { try { return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(path))).AvailableFreeSpace; } catch { return -1; } }
        /// <summary>지금 쓰고 있거나 잇고 있는 조각 폴더 (복구에서 건드리지 않음)</summary>
        static readonly HashSet<string> _live = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        static string PickRoot(AppSettings s)
        {
            try
            {
                string near = NearRoot(s); long here = Free(TempRoot), there = Free(near);
                if (here >= 20L << 30 || there <= here || new DriveInfo(Path.GetPathRoot(near)).DriveType != DriveType.Fixed) return TempRoot;
                Directory.CreateDirectory(near); try { new DirectoryInfo(near).Attributes |= FileAttributes.Hidden; } catch { }
                return near;
            }
            catch { return TempRoot; }
        }

        /// <summary>녹화 시작. 리플레이 버퍼가 돌고 있어야 한다 (TrayApp 이 필요하면 먼저 켬)</summary>
        public void Start(AppSettings s)
        {
            if (Active) return;
            string sub = DateTime.Now.ToString("yyyyMMdd_HHmmss") + "_" + Process.GetCurrentProcess().Id;
            string root = PickRoot(s); _dir = Path.Combine(root, sub);
            for (int i = 2; Directory.Exists(_dir); i++) _dir = Path.Combine(root, sub.Replace("_", "-" + i + "_"));   // 같은 초에 다시 시작
            Directory.CreateDirectory(_dir); lock (_live) _live.Add(_dir);
            lock (_segments) _segments.Clear();
            _startedAt = DateTime.Now;
            _target = _eng.TargetName;
            _eng.Buffer.RecReset();
            _eng.Buffer.RecBegin(OpenSegment);
            _st = RecState.On;
            Log.Write("녹화 시작: " + _dir);
            Changed();
        }

        Stream OpenSegment()
        {
            Seg x; string format = _eng.Buffer.Format;
            lock (_segments) { x = new Seg { Path = Path.Combine(_dir, $"seg{_segments.Count:000}.ts"), Format = format }; _segments.Add(x); }
            try { File.AppendAllText(Path.Combine(_dir, Formats), Path.GetFileName(x.Path) + "\t" + format + "\n"); } catch { }   // 갑자기 꺼졌을 때 어느 조각끼리 이을 수 있는지
            return new BufferedStream(new FileStream(x.Path, FileMode.Create, FileAccess.Write, FileShare.Read, 1 << 16), 1 << 20);
        }

        const string Formats = "formats.txt";

        public void Pause()
        {
            if (State != RecState.On) return;
            _eng.Buffer.RecEnd();
            _st = RecState.Paused;
            Log.Write("녹화 일시정지");
            Changed();
        }

        public void Resume()
        {
            if (State != RecState.Paused) return;
            _eng.Buffer.RecBegin(OpenSegment, preroll: false);
            _st = RecState.On;
            Log.Write("이어서 녹화");
            Changed();
        }

        public void TogglePause() { if (State == RecState.On) Pause(); else if (State == RecState.Paused) Resume(); }

        /// <summary>정지하고 파일로 만든다. 결과는 SaveResult (Ok=false 면 Message 에 이유)</summary>
        public Task<SaveResult> StopAsync(AppSettings live)
        {
            if (!Active) return Task.FromResult(new SaveResult { Ok = false, Message = "녹화 중이 아닙니다" });
            _eng.Buffer.RecEnd();
            string err = _eng.Buffer.RecError;
            bool hevc = _eng.Buffer.RecIsHevc;
            var s = live.Clone();
            var spans = _eng.Buffer.RecSpans; List<Seg> segs;
            lock (_segments) { for (int i = 0; i < _segments.Count && i < spans.Count; i++) _segments[i].Span = spans[i]; segs = new List<Seg>(_segments); }
            string dir = _dir, target = _target;
            var started = _startedAt;
            int count = ++live.SaveCounter;
            lock (_live) _finishing++;
            _st = RecState.Off;
            Changed();
            return Task.Run(() => SafeSave.Count(() =>
            {
                SaveResult r;
                try { r = Finish(s, segs, dir, target, started, count, hevc); }
                catch (Exception ex)
                {
                    Log.Write("녹화 저장 실패: " + ex); Left = true;
                    r = new SaveResult { Ok = false, Message = "녹화 저장 실패: " + ex.Message + "\n" + I18n.T("녹화한 영상은 지우지 않았습니다. 저장 공간이나 폴더를 확인해 두면 잠시 뒤 다시 저장합니다.") };
                }
                lock (_live) _live.Remove(dir);
                if (!string.IsNullOrEmpty(err)) r.Message = (r.Message ?? "") + (string.IsNullOrEmpty(r.Message) ? "" : "\n") + "녹화 중 쓰기 오류: " + err;
                r.Tag = "record"; r.Target = target;
                lock (_live) _finishing--;
                Changed();
                return r;
            }));
        }

        void Changed() { try { StateChanged?.Invoke(); } catch { } }

        /// <summary>녹화 조각 하나: 형식이 같은 것끼리 한 파일로 잇는다 (녹화 중에 화면 크기가 바뀌면 파일이 나뉜다)</summary>
        sealed class Seg { public string Path, Format = ""; public RecSpan Span; }

        static SaveResult Finish(AppSettings s, List<Seg> segs, string tmpDir, string target, DateTime started, int count, bool hevc)
        {
            segs.RemoveAll(p => !File.Exists(p.Path) || new FileInfo(p.Path).Length < ReplayBuffer.PacketSize * 4);
            if (segs.Count == 0)
            {
                TryDeleteDir(tmpDir);
                return new SaveResult { Ok = false, Message = "녹화된 영상이 없습니다 (화면을 받기 전에 정지함)" };
            }
            var groups = new List<List<Seg>>();
            foreach (var x in segs) { if (groups.Count == 0 || groups[groups.Count - 1][0].Format != x.Format) groups.Add(new List<Seg>()); groups[groups.Count - 1].Add(x); }

            string ext = (s.Extension ?? "mp4").Trim('.', ' ').ToLowerInvariant(), safeTarget = FileNamer.Sanitize(target), ffmpeg = ReplayEngine.FindFfmpeg(s), warn = null;
            if (ext != "mp4" && ext != "mkv" && ext != "mov" && ext != "ts") ext = "mp4";
            var done = new List<SaveResult>();
            foreach (var g in groups)
            {
                double secs = g.Sum(x => x.Span?.Len ?? 0); var at = done.Count == 0 || g[0].Span == null ? started : g[0].Span.Utc.ToLocalTime();
                var spans = new List<RecSpan>(); double pos = 0; foreach (var x in g) if (x.Span != null && x.Span.Len > 0) { spans.Add(new RecSpan { Utc = x.Span.Utc, At = pos, Len = x.Span.Len }); pos += x.Span.Len; }
                var r = SafeSave.InFolders(s, root =>
                {
                    string dir = s.SubfolderPerTarget && safeTarget.Length > 0 ? Path.Combine(root, safeTarget) : root;
                    string rel = FileNamer.BuildRelativePath(s.FileNamePattern, s.FilePrefix, s.FileSuffix + "_녹화", safeTarget, at, count, secs, "");
                    dir = Path.Combine(dir, Path.GetDirectoryName(rel) ?? ""); Directory.CreateDirectory(dir);
                    string name = Path.GetFileName(rel), path = FileNamer.MakeUnique(dir, name, ext);
                    try { if (ffmpeg != null && SafeSave.Concat(ffmpeg, g.Select(x => x.Path).ToList(), tmpDir, path, ext, IsHevc(g[0].Path) || hevc && groups.Count == 1)) return new SaveResult { Ok = true, Path = path, Seconds = secs }; }
                    finally { FileNamer.Release(path); }
                    // 잇기에 실패해도 영상은 잃지 않도록: 조각을 저장 폴더로 옮겨 둔다
                    return new SaveResult { Ok = true, Path = Keep(g.Select(x => x.Path), dir, name + "_조각"), Seconds = secs, Message = "파일 잇기에 실패해 조각(.ts)으로 저장했습니다" };
                }, out string note);
                foreach (var x in g) SafeSave.TryDelete(x.Path);   // 뒤 파일에서 실패해도 이 부분이 다시 저장되지 않게
                warn = warn ?? note; r.Marks = RecMarks.Register(s, r.Path, spans); done.Add(r);
            }
            TryDeleteDir(tmpDir);
            var main = done.OrderByDescending(x => x.Seconds).First(); done.Remove(main); main.More = done;
            if (done.Count > 0) main.Message = Join(main.Message, $"녹화 중에 화면 크기나 설정이 바뀌어 파일 {done.Count + 1}개로 나눠 저장했습니다");
            main.Message = Join(main.Message, warn); main.Warn = warn != null;
            return main;
        }
        internal static string Join(string a, string b) => string.IsNullOrEmpty(b) ? a : string.IsNullOrEmpty(a) ? b : a + "\n" + b;

        /// <summary>조각을 폴더로 옮긴다. 하나라도 못 옮기면 던진다 (남은 조각은 있던 자리에 그대로)</summary>
        static string Keep(IEnumerable<string> segs, string dir, string name)
        {
            string keep = Path.Combine(dir, name); for (int i = 2; Directory.Exists(keep); i++) keep = Path.Combine(dir, name + " (" + i + ")");
            Directory.CreateDirectory(keep);
            try { foreach (var p in segs) if (File.Exists(p)) File.Move(p, Path.Combine(keep, Path.GetFileName(p))); }
            catch { try { Directory.Delete(keep); } catch { } throw; }   // 빈 폴더만 지워진다
            return keep;
        }

        static void TryDeleteDir(string d) { try { if (d != null && Directory.Exists(d)) Directory.Delete(d, true); } catch { } }

        /// <summary>저장하지 못해 임시 폴더에 남겨 둔 녹화가 있음 → 앱이 켜져 있는 동안 가끔 다시 저장해 본다</summary>
        public static volatile bool Left;

        /// <summary>조각 폴더 이름 끝의 프로세스 번호가 아직 살아 있는 ReNow 인가 (Windows 를 다시 켜면 같은 번호를 다른 실행이 받을 수 있어 켠 시각도 본다)</summary>
        static bool OwnerAlive(string dir)
        {
            try
            {
                string n = Path.GetFileName(dir);
                if (!int.TryParse(n.Substring(n.LastIndexOf('_') + 1), out int pid)) return false;
                using (var p = Process.GetProcessById(pid)) return !p.HasExited && p.StartTime.ToUniversalTime() <= Directory.GetCreationTimeUtc(dir).AddSeconds(5) && (p.ProcessName.StartsWith("Rewynd", StringComparison.OrdinalIgnoreCase) || p.ProcessName.StartsWith("ReNow", StringComparison.OrdinalIgnoreCase));
            }
            catch { return false; }
        }

        /// <summary>TS 조각 앞쪽의 PMT 를 보고 HEVC 인지 (mp4 태그용)</summary>
        static bool IsHevc(string ts) => Head(ts, out _);
        /// <summary>강제로 꺼져 반쯤 쓰인 마지막 프레임을 잘라 낸다 (끝에 깨진 화면이 남지 않게)</summary>
        static void TrimTail(string ts)
        {
            try
            {
                const int P = ReplayBuffer.PacketSize; Head(ts, out int pid); if (pid <= 0) return;
                using (var f = new FileStream(ts, FileMode.Open, FileAccess.ReadWrite))
                {
                    long end = f.Length / P * P; int n = (int)Math.Min(end, P * 40000L); var b = new byte[n]; f.Position = end - n; int got = 0, r; while (got < n && (r = f.Read(b, got, n - got)) > 0) got += r;
                    for (int o = n - P; o >= 0; o -= P) if (b[o] == 0x47 && (b[o + 1] & 0x40) != 0 && ((b[o + 1] & 0x1F) << 8 | b[o + 2]) == pid) { if (end - n + o > P * 4) f.SetLength(end - n + o); return; }
                }
            }
            catch (Exception ex) { Log.Write("조각 끝 다듬기 실패: " + ex.Message); }
        }
        static bool Head(string ts, out int pid)
        {
            pid = 0;
            var b = new byte[ReplayBuffer.PacketSize * 2]; int n = 0, r;
            using (var f = File.OpenRead(ts)) while (n < b.Length && (r = f.Read(b, n, b.Length - n)) > 0) n += r;
            if (n < b.Length) return false;
            int o = ReplayBuffer.PacketSize, sec = o + 5 + b[o + 4];   // 둘째 패킷 = PMT (RecPacket 이 PAT · PMT 순서로 씀)
            if ((b[o + 3] & 0x20) != 0 || sec + 12 >= n || b[sec] != 0x02) return false;
            int i = sec + 12 + (((b[sec + 10] & 0x0F) << 8) | b[sec + 11]);
            if (i + 2 < n) pid = (b[i + 1] & 0x1F) << 8 | b[i + 2];
            return i < n && b[i] == 0x24;
        }

        static int _rescuing;
        /// <summary>앱을 끄다가 남은 녹화 조각(지난번 비정상 종료 포함)을 저장 폴더로 살려 둔다 → 살린 파일들. 저장할 곳이 없으면 조각을 그대로 두고 나중에 다시</summary>
        public static List<string> RescueLeftovers(AppSettings s)
        {
            var saved = new List<string>(); if (System.Threading.Interlocked.Exchange(ref _rescuing, 1) == 1) return saved;
            try
            {
                Left = false; int me = Process.GetCurrentProcess().Id;
                foreach (var d in new[] { TempRoot, NearRoot(s) }.Where(Directory.Exists).SelectMany(Directory.GetDirectories).ToList())
                {
                    bool live; lock (_live) live = _live.Contains(d);
                    if (live || !d.EndsWith("_" + me) && OwnerAlive(d)) continue;   // 지금 녹화 중인 것 · 다른 프로필의 것은 건드리지 않음
                    try { SafeSave.Count(() => { Rescue(s, d, saved); return 0; }); }
                    catch (Exception ex) { Left = true; Log.Write("녹화 조각 복구 오류: " + ex.Message); }
                }
            }
            catch (Exception ex) { Log.Write("녹화 조각 복구 오류: " + ex.Message); }
            finally { System.Threading.Interlocked.Exchange(ref _rescuing, 0); }
            return saved;
        }

        static void Rescue(AppSettings s, string d, List<string> saved)
        {
            var fmt = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try { foreach (var l in File.ReadAllLines(Path.Combine(d, Formats))) { int t = l.IndexOf('\t'); if (t > 0) fmt[l.Substring(0, t)] = l.Substring(t + 1); } } catch { }
            var segs = Directory.GetFiles(d, "seg*.ts").OrderBy(x => x, StringComparer.Ordinal).Where(p => new FileInfo(p).Length >= ReplayBuffer.PacketSize * 4).ToList();
            string ff = ReplayEngine.FindFfmpeg(s); int part = 0; foreach (var p in segs) TrimTail(p);
            while (segs.Count > 0)
            {
                string f0 = fmt.TryGetValue(Path.GetFileName(segs[0]), out var v) ? v : ""; var g = segs.TakeWhile(p => (fmt.TryGetValue(Path.GetFileName(p), out var w) ? w : "") == f0).ToList(); segs.RemoveRange(0, g.Count);
                string name = "Rewynd_녹화_복구_" + Path.GetFileName(d) + (++part > 1 ? "_" + part : "");
                string to = SafeSave.InFolders(s, root =>
                {
                    Directory.CreateDirectory(root); string path = FileNamer.MakeUnique(root, name, "mp4");
                    // 하나로 이어 바로 볼 수 있게. 안 되면 조각 그대로 옮긴다
                    try { if (ff != null && SafeSave.Concat(ff, g, d, path, "mp4", IsHevc(g[0]))) { foreach (var p in g) SafeSave.TryDelete(p); return path; } }
                    finally { FileNamer.Release(path); }
                    return Keep(g, root, name);
                }, out _);
                saved.Add(to); Log.Write("지난 녹화 복구: " + to);
            }
            TryDeleteDir(d);
        }
    }
}
