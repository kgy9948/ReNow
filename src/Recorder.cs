using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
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
        readonly List<string> _segments = new List<string>();
        string _dir;
        DateTime _startedAt;
        string _target;

        public event Action StateChanged;
        public RecState State { get; private set; } = RecState.Off;
        public bool Active => State == RecState.On || State == RecState.Paused;
        /// <summary>파일에 실제로 쓴 길이 (일시정지한 시간 · 첫 화면을 기다린 시간 빼고)</summary>
        public TimeSpan Elapsed => State == RecState.Off ? TimeSpan.Zero : TimeSpan.FromSeconds(_eng.Buffer.RecSeconds);
        /// <summary>녹화 중인데 아직 쓰지 않는 중: 시작 · 이어서 녹화 직후 다음 키프레임(최대 2초)이나 녹화할 화면을 기다림</summary>
        public bool Waiting => State == RecState.On && !_eng.Buffer.RecWriting;
        public string Error => Active ? _eng.Buffer.RecError : null;

        public Recorder(ReplayEngine eng) { _eng = eng; }

        static string TempRoot => Path.Combine(Path.GetTempPath(), "ReNow-rec");

        /// <summary>녹화 시작. 리플레이 버퍼가 돌고 있어야 한다 (TrayApp 이 필요하면 먼저 켬)</summary>
        public void Start()
        {
            if (State != RecState.Off) return;
            _dir = Path.Combine(TempRoot, DateTime.Now.ToString("yyyyMMdd_HHmmss") + "_" + Process.GetCurrentProcess().Id);
            Directory.CreateDirectory(_dir);
            _segments.Clear();
            _startedAt = DateTime.Now;
            _target = _eng.TargetName;
            _eng.Buffer.RecReset();
            _eng.Buffer.RecBegin(OpenSegment);
            State = RecState.On;
            Log.Write("녹화 시작: " + _dir);
            Changed();
        }

        Stream OpenSegment()
        {
            string p;
            lock (_segments) { p = Path.Combine(_dir, $"seg{_segments.Count:000}.ts"); _segments.Add(p); }
            return new BufferedStream(new FileStream(p, FileMode.Create, FileAccess.Write, FileShare.Read, 1 << 16), 1 << 20);
        }

        public void Pause()
        {
            if (State != RecState.On) return;
            _eng.Buffer.RecEnd();
            State = RecState.Paused;
            Log.Write("녹화 일시정지");
            Changed();
        }

        public void Resume()
        {
            if (State != RecState.Paused) return;
            _eng.Buffer.RecBegin(OpenSegment, preroll: false);
            State = RecState.On;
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
            var segs = new List<string>(_segments);
            string dir = _dir, target = _target;
            double secs = _eng.Buffer.RecSeconds;
            var spans = _eng.Buffer.RecSpans;
            var started = _startedAt;
            int count = ++live.SaveCounter;
            State = RecState.Finishing;
            Changed();
            return Task.Run(() =>
            {
                SaveResult r;
                try { r = Finish(s, segs, dir, target, secs, started, count, hevc); }
                catch (Exception ex) { Log.Write("녹화 저장 실패: " + ex); r = new SaveResult { Ok = false, Message = "녹화 저장 실패: " + ex.Message }; }
                if (!string.IsNullOrEmpty(err)) r.Message = (r.Message ?? "") + (string.IsNullOrEmpty(r.Message) ? "" : "\n") + "녹화 중 쓰기 오류: " + err;
                r.Tag = "record"; r.Target = target;
                if (r.Ok) r.Marks = RecMarks.Register(s, r.Path, spans);
                State = RecState.Off;
                Changed();
                return r;
            });
        }

        void Changed() { try { StateChanged?.Invoke(); } catch { } }

        static SaveResult Finish(AppSettings s, List<string> segs, string tmpDir, string target, double secs, DateTime started, int count, bool hevc)
        {
            segs.RemoveAll(p => !File.Exists(p) || new FileInfo(p).Length < ReplayBuffer.PacketSize * 4);
            if (segs.Count == 0)
            {
                TryDeleteDir(tmpDir);
                return new SaveResult { Ok = false, Message = "녹화된 영상이 없습니다 (화면을 받기 전에 정지함)" };
            }

            string dir = ReplayEngine.ClipRoot(s);
            string safeTarget = FileNamer.Sanitize(target);
            if (s.SubfolderPerTarget && safeTarget.Length > 0) dir = Path.Combine(dir, safeTarget);
            Directory.CreateDirectory(dir);
            string ext = (s.Extension ?? "mp4").Trim('.', ' ').ToLowerInvariant();
            if (ext != "mp4" && ext != "mkv" && ext != "mov" && ext != "ts") ext = "mp4";
            string rel = FileNamer.BuildRelativePath(s.FileNamePattern, s.FilePrefix, s.FileSuffix + "_녹화", safeTarget, started, count, secs, "");
            string relDir = Path.GetDirectoryName(rel);
            if (!string.IsNullOrEmpty(relDir)) { dir = Path.Combine(dir, relDir); Directory.CreateDirectory(dir); }
            string name = Path.GetFileName(rel);
            string path = FileNamer.MakeUnique(dir, name, ext == "ts" ? "ts" : ext);

            string ffmpeg = ReplayEngine.FindFfmpeg(s);
            if (ffmpeg != null && Concat(ffmpeg, segs, tmpDir, path, ext, hevc))
            {
                TryDeleteDir(tmpDir);
                return new SaveResult { Ok = true, Path = path, Seconds = secs };
            }

            // 잇기에 실패해도 영상은 잃지 않도록: 조각을 저장 폴더로 옮겨 둔다
            string keep = Path.Combine(dir, name + "_조각");
            Directory.CreateDirectory(keep);
            foreach (var p in segs) try { File.Move(p, Path.Combine(keep, Path.GetFileName(p))); } catch { }
            TryDeleteDir(tmpDir);
            return new SaveResult { Ok = true, Path = keep, Seconds = secs, Message = "파일 잇기에 실패해 조각(.ts)으로 저장했습니다" };
        }

        static bool Concat(string ffmpeg, List<string> segs, string tmpDir, string path, string ext, bool hevc)
        {
            string list = Path.Combine(tmpDir, "list.txt");
            var sb = new StringBuilder();
            foreach (var p in segs) sb.Append("file '").Append(p.Replace("\\", "/").Replace("'", "'\\''")).Append("'\n");
            File.WriteAllText(list, sb.ToString(), new UTF8Encoding(false));
            string fmt = ext == "mkv" ? "matroska" : ext == "ts" ? "mpegts" : ext;
            string tmp = path + ".part", stems = path + ".audio.part";
            // 녹화 도중 소리 설정이 바뀌어 조각마다 트랙 구성이 다르면 모두에 있는 첫 트랙(전체 믹스)만 잇는다
            var codes = EditTracks.CodesOf(segs[0]);
            bool same = segs.TrueForAll(p => string.Join(",", EditTracks.CodesOf(p)) == string.Join(",", codes));
            var a = new StringBuilder("-hide_banner -loglevel error -y -f concat -safe 0 -i \"").Append(list).Append("\" ").Append(same ? EditTracks.MapVisible(codes) : "-map 0:v:0 -map 0:a:0? ").Append("-c copy ");
            if (ext == "mp4" || ext == "mov")
            {
                a.Append("-movflags +faststart ");
                if (hevc) a.Append("-tag:v hvc1 ");
            }
            a.Append("-avoid_negative_ts make_zero -f ").Append(fmt).Append(" \"").Append(tmp).Append('"');
            if (same && ext != "ts") a.Append(EditTracks.HiddenOutput(codes, stems));
            try
            {
                var psi = new ProcessStartInfo(ffmpeg, a.ToString()) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
                using (var p = Process.Start(psi))
                {
                    Native.AttachToKillJob(p.Handle);
                    var err = p.StandardError.ReadToEndAsync();
                    if (!p.WaitForExit(30 * 60 * 1000)) { try { p.Kill(); } catch { } return false; }
                    if (p.ExitCode != 0 || !File.Exists(tmp)) { Log.Write("녹화 잇기 실패: " + err.Result); try { File.Delete(tmp); File.Delete(stems); } catch { } return false; }
                }
                if (File.Exists(stems)) EditTracks.Append(tmp, ext, stems, codes);
                File.Move(tmp, path);
                return true;
            }
            catch (Exception ex) { Log.Write("녹화 잇기 오류: " + ex.Message); try { File.Delete(tmp); } catch { } return false; }
        }

        static void TryDeleteDir(string d) { try { if (d != null && Directory.Exists(d)) Directory.Delete(d, true); } catch { } }

        /// <summary>조각 폴더 이름 끝의 프로세스 번호가 아직 살아 있는 ReNow 인가</summary>
        static bool OwnerAlive(string dir)
        {
            try
            {
                string n = Path.GetFileName(dir);
                if (!int.TryParse(n.Substring(n.LastIndexOf('_') + 1), out int pid)) return false;
                using (var p = Process.GetProcessById(pid)) return !p.HasExited && p.ProcessName.StartsWith("ReNow", StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        /// <summary>TS 조각 앞쪽의 PMT 를 보고 HEVC 인지 (mp4 태그용)</summary>
        static bool IsHevc(string ts)
        {
            var b = new byte[ReplayBuffer.PacketSize * 2]; int n = 0, r;
            using (var f = File.OpenRead(ts)) while (n < b.Length && (r = f.Read(b, n, b.Length - n)) > 0) n += r;
            if (n < b.Length) return false;
            int o = ReplayBuffer.PacketSize, sec = o + 5 + b[o + 4];   // 둘째 패킷 = PMT (RecPacket 이 PAT · PMT 순서로 씀)
            if ((b[o + 3] & 0x20) != 0 || sec + 12 >= n || b[sec] != 0x02) return false;
            int i = sec + 12 + (((b[sec + 10] & 0x0F) << 8) | b[sec + 11]);
            return i < n && b[i] == 0x24;
        }

        /// <summary>앱을 끄다가 남은 녹화 조각(지난번 비정상 종료 포함)을 저장 폴더로 살려 둔다</summary>
        public static void RescueLeftovers(AppSettings s)
        {
            try
            {
                if (!Directory.Exists(TempRoot)) return;
                foreach (var d in Directory.GetDirectories(TempRoot))
                {
                    if (d.EndsWith("_" + Process.GetCurrentProcess().Id) || OwnerAlive(d)) continue;   // 지금 녹화 중인 (다른 프로필) ReNow 것은 건드리지 않음
                    var segs = Directory.GetFiles(d, "seg*.ts");
                    if (segs.Length == 0) { TryDeleteDir(d); continue; }
                    Array.Sort(segs, StringComparer.Ordinal);
                    string keep = Path.Combine(ReplayEngine.ClipRoot(s), "ReNow_녹화_복구_" + Path.GetFileName(d));
                    // 하나로 이어 바로 볼 수 있게. 안 되면 조각 그대로 옮긴다
                    string ff = ReplayEngine.FindFfmpeg(s);
                    var good = new List<string>(segs); good.RemoveAll(p => new FileInfo(p).Length < ReplayBuffer.PacketSize * 4);
                    if (good.Count == 0) { TryDeleteDir(d); continue; }
                    Directory.CreateDirectory(ReplayEngine.ClipRoot(s));
                    if (ff != null && !File.Exists(keep + ".mp4") && Concat(ff, good, d, keep + ".mp4", "mp4", IsHevc(good[0])))
                    {
                        TryDeleteDir(d);
                        Log.Write("지난 녹화 복구: " + keep + ".mp4");
                        continue;
                    }
                    Directory.CreateDirectory(keep);
                    foreach (var p in segs) try { File.Move(p, Path.Combine(keep, Path.GetFileName(p))); } catch { }
                    TryDeleteDir(d);
                    Log.Write("지난 녹화 조각 복구: " + keep);
                }
            }
            catch (Exception ex) { Log.Write("녹화 조각 복구 오류: " + ex.Message); }
        }
    }
}
