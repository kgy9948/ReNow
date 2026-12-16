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
    /// 녹화 (시작 · 일시정지 · 다시 시작 · 정지).
    /// 리플레이 버퍼가 받는 스트림(이미 인코딩된 MPEG-TS)을 그대로 조각 파일로 쓰고,
    /// 정지하면 조각들을 ffmpeg concat(-c copy) 으로 하나의 파일로 잇는다 → 인코더를 하나 더 돌리지 않음.
    /// 일시정지한 동안은 쓰지 않고, 다시 시작하면 새 조각을 연다 (concat 이 시간을 이어 붙여 빈 구간이 없음).
    /// </summary>
    public sealed class Recorder
    {
        readonly ReplayEngine _eng;
        readonly List<string> _segments = new List<string>();
        string _dir;
        DateTime _segStart, _startedAt;
        TimeSpan _acc;
        string _target;

        public event Action StateChanged;
        public RecState State { get; private set; } = RecState.Off;
        public bool Active => State == RecState.On || State == RecState.Paused;
        /// <summary>녹화된 길이 (일시정지한 시간 빼고)</summary>
        public TimeSpan Elapsed => _acc + (State == RecState.On ? DateTime.Now - _segStart : TimeSpan.Zero);

        public Recorder(ReplayEngine eng) { _eng = eng; }

        static string TempRoot => Path.Combine(Path.GetTempPath(), "ReNow-rec");

        /// <summary>녹화 시작. 리플레이 버퍼가 돌고 있어야 한다 (TrayApp 이 필요하면 먼저 켬)</summary>
        public void Start()
        {
            if (State != RecState.Off) return;
            _dir = Path.Combine(TempRoot, DateTime.Now.ToString("yyyyMMdd_HHmmss") + "_" + Process.GetCurrentProcess().Id);
            Directory.CreateDirectory(_dir);
            _segments.Clear();
            _acc = TimeSpan.Zero;
            _startedAt = _segStart = DateTime.Now;
            _target = _eng.TargetName;
            _eng.Buffer.RecIsHevc = false;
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
            _acc += DateTime.Now - _segStart;
            State = RecState.Paused;
            Log.Write("녹화 일시정지");
            Changed();
        }

        public void Resume()
        {
            if (State != RecState.Paused) return;
            _segStart = DateTime.Now;
            _eng.Buffer.RecBegin(OpenSegment, preroll: false);
            State = RecState.On;
            Log.Write("녹화 다시 시작");
            Changed();
        }

        public void TogglePause() { if (State == RecState.On) Pause(); else if (State == RecState.Paused) Resume(); }

        /// <summary>정지하고 파일로 만든다. 결과는 SaveResult (Ok=false 면 Message 에 이유)</summary>
        public Task<SaveResult> StopAsync(AppSettings live)
        {
            if (!Active) return Task.FromResult(new SaveResult { Ok = false, Message = "녹화 중이 아닙니다" });
            if (State == RecState.On) _acc += DateTime.Now - _segStart;
            _eng.Buffer.RecEnd();
            string err = _eng.Buffer.RecError;
            bool hevc = _eng.Buffer.RecIsHevc;
            var s = live.Clone();
            var segs = new List<string>(_segments);
            string dir = _dir, target = _target;
            double secs = _acc.TotalSeconds;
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
            string tmp = path + ".part";
            var a = new StringBuilder("-hide_banner -loglevel error -y -f concat -safe 0 -i \"").Append(list).Append("\" -map 0:v:0 -map 0:a? -c copy ");
            if (ext == "mp4" || ext == "mov")
            {
                a.Append("-movflags +faststart ");
                if (hevc) a.Append("-tag:v hvc1 ");
            }
            a.Append("-avoid_negative_ts make_zero -f ").Append(fmt).Append(" \"").Append(tmp).Append('"');
            try
            {
                var psi = new ProcessStartInfo(ffmpeg, a.ToString()) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
                using (var p = Process.Start(psi))
                {
                    Native.AttachToKillJob(p.Handle);
                    var err = p.StandardError.ReadToEndAsync();
                    if (!p.WaitForExit(30 * 60 * 1000)) { try { p.Kill(); } catch { } return false; }
                    if (p.ExitCode != 0 || !File.Exists(tmp)) { Log.Write("녹화 잇기 실패: " + err.Result); try { File.Delete(tmp); } catch { } return false; }
                }
                File.Move(tmp, path);
                return true;
            }
            catch (Exception ex) { Log.Write("녹화 잇기 오류: " + ex.Message); try { File.Delete(tmp); } catch { } return false; }
        }

        static void TryDeleteDir(string d) { try { if (d != null && Directory.Exists(d)) Directory.Delete(d, true); } catch { } }

        /// <summary>앱을 끄다가 남은 녹화 조각(지난번 비정상 종료 포함)을 저장 폴더로 살려 둔다</summary>
        public static void RescueLeftovers(AppSettings s)
        {
            try
            {
                if (!Directory.Exists(TempRoot)) return;
                foreach (var d in Directory.GetDirectories(TempRoot))
                {
                    if (d.EndsWith("_" + Process.GetCurrentProcess().Id)) continue;
                    var segs = Directory.GetFiles(d, "seg*.ts");
                    if (segs.Length == 0) { TryDeleteDir(d); continue; }
                    string keep = Path.Combine(ReplayEngine.ClipRoot(s), "ReNow_녹화_복구_" + Path.GetFileName(d));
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
