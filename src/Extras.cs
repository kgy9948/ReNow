using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ReplayLite
{
    // ═════════════════════════════════════════════════════════════
    //  스크린샷: 리플레이 버퍼의 마지막 장면(지금 녹화되는 화면)을 그림 파일로
    //  버퍼가 꺼져 있으면 게임/창이 있는 모니터를 그대로 찍는다.
    // ═════════════════════════════════════════════════════════════
    public static class Screenshot
    {
        public static Task<SaveResult> TakeAsync(AppSettings live, ReplayEngine eng)
        {
            var s = live.Clone();
            var snap = eng.Running ? eng.Buffer.TakeSnapshot(2, peek: true) : null;
            string target = eng.Running ? eng.TargetName : "";
            int count = ++live.SaveCounter;
            var now = DateTime.Now;
            // 버퍼가 없을 때 찍을 모니터: 앞에 있는 창의 모니터 (UI 스레드에서 미리 정함)
            Rectangle screen = Screen.FromHandle(Native.GetForegroundWindow()).Bounds;
            if (string.IsNullOrEmpty(target))
            {
                try { var p = Process.GetProcessById(GetPid(Native.GetForegroundWindow())); target = p.ProcessName; } catch { target = ""; }
            }
            return Task.Run(() =>
            {
                try
                {
                    string fmt = s.ShotFormat == "jpg" ? "jpg" : "png";
                    string path = MakePath(s, target, now, count, fmt);
                    string ff = ReplayEngine.FindFfmpeg(s); FileNamer.Release(path);
                    if (snap != null && snap.Bytes > 0 && ff != null && FromBuffer(ff, snap, path, fmt))
                        return new SaveResult { Ok = true, Path = path, Target = target, Message = "녹화 화면" };
                    if (FromScreen(screen, path, fmt))
                        return new SaveResult { Ok = true, Path = path, Target = target, Message = "화면 캡처" };
                    return new SaveResult { Ok = false, Message = "스크린샷을 만들지 못했습니다" };
                }
                catch (Exception ex)
                {
                    Log.Write("스크린샷 실패: " + ex);
                    return new SaveResult { Ok = false, Message = "스크린샷 실패: " + ex.Message };
                }
            });
        }

        /// <summary>버퍼의 마지막 장면 (파일로 남기지 않음 · 없으면 null)</summary>
        public static Bitmap LastFrame(AppSettings s, ReplayEngine eng)
        {
            string tmp = Path.Combine(Path.GetTempPath(), "Rewynd-frame-" + Guid.NewGuid().ToString("N") + ".jpg");
            try
            {
                var snap = eng.Running ? eng.Buffer.TakeSnapshot(2, peek: true) : null;
                string ff = ReplayEngine.FindFfmpeg(s);
                if (snap == null || snap.Bytes == 0 || ff == null || !FromBuffer(ff, snap, tmp, "jpg")) return null;
                using (var im = Image.FromFile(tmp)) return new Bitmap(im);
            }
            catch (Exception ex) { Log.Write("마지막 장면 실패: " + ex.Message); return null; }
            finally { try { File.Delete(tmp); } catch { } }
        }

        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
        static int GetPid(IntPtr h) { GetWindowThreadProcessId(h, out int pid); return pid; }

        static string MakePath(AppSettings s, string target, DateTime now, int count, string ext)
        {
            string dir = ReplayEngine.ClipRoot(s);
            string safeTarget = FileNamer.Sanitize(target ?? "");
            if (s.SubfolderPerTarget && safeTarget.Length > 0) dir = Path.Combine(dir, safeTarget);
            Directory.CreateDirectory(dir);
            string rel = FileNamer.BuildRelativePath(s.FileNamePattern, s.FilePrefix, s.FileSuffix + "_스크린샷", safeTarget, now, count, 0, "");
            string relDir = Path.GetDirectoryName(rel);
            if (!string.IsNullOrEmpty(relDir)) { dir = Path.Combine(dir, relDir); Directory.CreateDirectory(dir); }
            return FileNamer.MakeUnique(dir, Path.GetFileName(rel), ext);
        }

        /// <summary>버퍼의 마지막 2초를 임시 파일로 쓰고 끝에서 0.3초 앞 프레임 하나를 그림으로</summary>
        static bool FromBuffer(string ffmpeg, ReplayBuffer.Snapshot snap, string path, string fmt)
        {
            string tmpDir = Path.Combine(Path.GetTempPath(), "Rewynd-shot");
            Directory.CreateDirectory(tmpDir);
            string ts = Path.Combine(tmpDir, Guid.NewGuid().ToString("N") + ".ts");
            try
            {
                using (var fs = File.Create(ts)) snap.WriteTo(fs);
                string q = fmt == "jpg" ? "-q:v 2 " : "";
                // TS 는 -sseof 가 안 됨 → 풀기만 하고 끝 0.3초 전 프레임 하나만 그림으로 (출력 쪽 -ss)
                string at = Math.Max(0, snap.Seconds - 0.3).ToString("0.###", CultureInfo.InvariantCulture);
                foreach (string seek in new[] { "-ss " + at + " -frames:v 1 ", "" })
                {
                    // 두 번째 시도: 처음부터 풀어 마지막 프레임까지 덮어씀
                    string a = $"-hide_banner -loglevel error -y -i \"{ts}\" -map 0:v:0 {seek}-update 1 " + q + "\"" + path + "\"";
                    string err = Run(ffmpeg, a, 20000, out int code);
                    if (code == 0 && File.Exists(path) && new FileInfo(path).Length > 0) return true;
                    Log.Write("스크린샷 (버퍼) 실패: " + err.Trim());
                    try { File.Delete(path); } catch { }
                }
                return false;
            }
            finally { try { File.Delete(ts); } catch { } }
        }

        static string Run(string exe, string args, int timeoutMs, out int code)
        {
            var psi = new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };
            using (var p = Process.Start(psi))
            {
                Native.AttachToKillJob(p.Handle);
                var err = p.StandardError.ReadToEndAsync();
                p.StandardOutput.ReadToEnd();
                if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } code = -1; return "시간 초과"; }
                code = p.ExitCode;
                return err.Result;
            }
        }

        static bool FromScreen(Rectangle r, string path, string fmt)
        {
            try
            {
                using (var bmp = new Bitmap(r.Width, r.Height, PixelFormat.Format24bppRgb))
                {
                    using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(r.Location, Point.Empty, r.Size);
                    if (fmt == "jpg")
                    {
                        var codec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
                        using (var ep = new EncoderParameters(1))
                        {
                            ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 92L);
                            bmp.Save(path, codec, ep);
                        }
                    }
                    else bmp.Save(path, ImageFormat.Png);
                }
                return true;
            }
            catch (Exception ex) { Log.Write("스크린샷 (화면) 실패: " + ex.Message); try { File.Delete(path); } catch { } return false; }
        }
    }

    // ═════════════════════════════════════════════════════════════
    //  저장 공간 관리: ReNow 가 저장한 파일만 기록해 두고(saved.txt),
    //  용량 · 기간을 넘으면 오래된 것부터 휴지통으로. 같은 폴더의 다른 파일은 건드리지 않는다.
    // ═════════════════════════════════════════════════════════════
    public static class Storage
    {
        static readonly object Gate = new object();
        static int _busy;
        static DateTime _lastLowWarn = DateTime.MinValue;
        static string LedgerPath => Path.Combine(AppSettings.AppDataDir, "saved.txt");

        public static bool Enabled(AppSettings s) => s.StorageMaxGB > 0 || s.StorageMaxDays > 0;

        /// <summary>ReNow 가 저장한 파일 기록 (정리 대상)</summary>
        public static void Remember(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            try { lock (Gate) File.AppendAllText(LedgerPath, path + Environment.NewLine, Encoding.UTF8); } catch { }
        }

        static List<string> ReadLedger()
        {
            try { lock (Gate) return File.Exists(LedgerPath) ? File.ReadAllLines(LedgerPath, Encoding.UTF8).Where(l => l.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList() : new List<string>(); }
            catch { return new List<string>(); }
        }

        /// <summary>정리할 파일 고르기 (지우지는 않음) · 설정 화면의 '지금 정리' 미리 보기에도 씀</summary>
        public static List<FileInfo> Plan(AppSettings s, out long totalBytes, out int tracked)
        {
            var files = new List<FileInfo>();
            foreach (var p in ReadLedger())
            {
                try { var fi = new FileInfo(p); if (fi.Exists) files.Add(fi); } catch { }
            }
            tracked = files.Count;
            totalBytes = files.Sum(f => f.Length);
            var remove = new List<FileInfo>();
            if (!Enabled(s)) return remove;
            var now = DateTime.Now;
            var cand = files.Where(f => (now - f.LastWriteTime).TotalMinutes > 10)                     // 방금 만든 것 · 쓰는 중인 것 제외
                            .Where(f => !(s.StorageKeepRecordings && f.Name.Contains("_녹화")))
                            .OrderBy(f => f.LastWriteTime).ToList();
            long total = totalBytes;
            if (s.StorageMaxDays > 0)
                foreach (var f in cand.Where(f => (now - f.LastWriteTime).TotalDays > s.StorageMaxDays).ToList())
                { remove.Add(f); total -= f.Length; cand.Remove(f); }
            long max = s.StorageMaxGB * 1024L * 1024 * 1024;
            if (s.StorageMaxGB > 0)
                foreach (var f in cand) { if (total <= max) break; remove.Add(f); total -= f.Length; }
            return remove;
        }

        /// <summary>정리 실행 → (옮긴 개수, 바이트). 이미 돌고 있으면 (0,0)</summary>
        public static (int count, long bytes) Cleanup(AppSettings s)
        {
            if (!Enabled(s) || Interlocked.Exchange(ref _busy, 1) == 1) return (0, 0);
            try
            {
                var remove = Plan(s, out _, out _);
                int n = 0; long bytes = 0;
                foreach (var f in remove)
                {
                    try { long len = f.Length; ClipLibrary.Recycle(f.FullName); n++; bytes += len; Log.Write("저장 공간 정리: 휴지통으로 " + f.FullName); }
                    catch (Exception ex) { Log.Write("저장 공간 정리 실패: " + f.FullName + " · " + ex.Message); }
                }
                // 없어진 파일은 기록에서 뺌
                lock (Gate)
                {
                    try
                    {
                        var keep = ReadLedger().Where(File.Exists).ToList();
                        File.WriteAllLines(LedgerPath, keep, Encoding.UTF8);
                    }
                    catch { }
                }
                return (n, bytes);
            }
            finally { Interlocked.Exchange(ref _busy, 0); }
        }

        /// <summary>저장한 드라이브의 여유 공간이 적으면 경고 글 (30분에 한 번), 아니면 null</summary>
        public static string LowDiskMessage(AppSettings s, string savedPath)
        {
            if (s.LowDiskGB <= 0 || string.IsNullOrEmpty(savedPath)) return null;
            try
            {
                var di = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(savedPath)));
                double gb = di.AvailableFreeSpace / 1073741824.0;
                if (gb >= s.LowDiskGB || (DateTime.Now - _lastLowWarn).TotalMinutes < 30) return null;
                _lastLowWarn = DateTime.Now;
                return string.Format(CultureInfo.InvariantCulture, "{0} 드라이브 여유 공간이 {1:0.0}GB 남았습니다. 오래된 클립을 지우거나 저장 공간 관리를 켜세요.", di.Name.TrimEnd('\\'), gb);
            }
            catch { return null; }
        }

        public static string Gb(long bytes) => (bytes / 1073741824.0).ToString("0.0#", CultureInfo.InvariantCulture) + "GB";
    }

    // ═════════════════════════════════════════════════════════════
    //  마이크 푸시 투 토크 / 푸시 투 뮤트: 키를 누르는 동안만 녹음(또는 음소거)
    //  녹음 믹서 음량에 0 을 곱하는 방식이라 버퍼를 다시 시작하지 않는다.
    // ═════════════════════════════════════════════════════════════
    public static class MicPtt
    {
        static System.Threading.Timer _timer;
        static Func<AppSettings> _get;
        static volatile bool _gated;
        static int _lastDown;
        static readonly object Lock = new object();

        /// <summary>지금 마이크를 막고 있는지 (RecMixer 가 음량 0 으로)</summary>
        public static bool Gated => _gated;

        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
        static bool Down(Keys k) => (GetAsyncKeyState((int)k) & 0x8000) != 0;

        /// <summary>설정이 바뀔 때마다 부름: 켜져 있을 때만 20ms 마다 키 상태를 봄</summary>
        public static void Update(Func<AppSettings> get)
        {
            lock (Lock)
            {
                _get = get;
                var s = get();
                bool on = s.PttMode != 0 && s.Microphone && (((Keys)s.PttKeys) & Keys.KeyCode) != Keys.None;
                if (on && _timer == null) { _lastDown = Environment.TickCount - 100000; _timer = new System.Threading.Timer(Tick, null, 0, 20); }
                else if (!on && _timer != null) { _timer.Dispose(); _timer = null; }
                if (!on) Set(false);
            }
        }

        public static void Stop() { lock (Lock) { _timer?.Dispose(); _timer = null; } Set(false); }

        static void Tick(object _)
        {
            try
            {
                var s = _get?.Invoke(); if (s == null) return;
                var keys = (Keys)s.PttKeys;
                bool down = Down(keys & Keys.KeyCode)
                    && ((keys & Keys.Control) == 0 || Down(Keys.ControlKey))
                    && ((keys & Keys.Alt) == 0 || Down(Keys.Menu))
                    && ((keys & Keys.Shift) == 0 || Down(Keys.ShiftKey));
                int now = Environment.TickCount;
                if (down) _lastDown = now;
                bool talking = down || unchecked(now - _lastDown) < Math.Max(0, s.PttTailMs);
                Set(s.PttMode == 1 ? !talking : down);
            }
            catch { }
        }

        static void Set(bool gated)
        {
            if (_gated == gated) return;
            _gated = gated;
            RecMixer.Apply();
        }
    }

    // ═════════════════════════════════════════════════════════════
    //  실험실 (Labs) — 기본 꺼짐. 꺼져 있으면 타이머도 돌지 않는다.
    // ═════════════════════════════════════════════════════════════

    /// <summary>🧪 큰 소리 자동 클립: 녹음 중인 소리(시스템 · 마이크)가 기준을 넘으면 그 앞뒤를 저장</summary>
    public sealed class LoudClip : IDisposable
    {
        readonly Func<AppSettings> _get;
        readonly Action<int, string> _save;
        System.Threading.Timer _timer, _pending;
        int _streak;
        DateTime _last = DateTime.MinValue;

        public LoudClip(Func<AppSettings> get, Action<int, string> save) { _get = get; _save = save; }

        public void Update()
        {
            bool on = _get().LabLoudClip;
            if (on && _timer == null) _timer = new System.Threading.Timer(Tick, null, 100, 100);
            else if (!on && _timer != null) { _timer.Dispose(); _timer = null; _streak = 0; }
        }

        void Tick(object _)
        {
            try
            {
                var s = _get();
                var live = RecMixer.LiveSources();
                float peak = live.Count == 0 ? 0f : live.Max(a => a.Peak);
                if (Math.Min(1f, peak) * 100f >= Math.Max(30, Math.Min(100, s.LabLoudLevel)) - 0.5f) _streak++; else _streak = 0;
                // 0.2초 넘게 이어진 큰 소리 · 쿨다운 30초 (자동 클립 쿨다운이 더 길면 그것)
                if (_streak < 2 || _pending != null || (DateTime.Now - _last).TotalSeconds < Math.Max(30, s.ClipCooldownSec)) return;
                _last = DateTime.Now;
                _streak = 0;
                int after = Math.Max(1, s.ClipAfterSec), before = Math.Max(3, s.ClipBeforeSec);
                Log.Write($"실험실: 큰 소리 감지 ({peak:0.00}) → {after}초 뒤 저장");
                _pending = new System.Threading.Timer(__ => { _pending?.Dispose(); _pending = null; _save(before + after + 1, "Loud"); }, null, after * 1000, Timeout.Infinite);
            }
            catch { }
        }

        public void Dispose() { _timer?.Dispose(); _timer = null; _pending?.Dispose(); _pending = null; }
    }

    /// <summary>🧪 자리 비움 감지: 입력(키보드 · 마우스)이 없으면 버퍼를 멈추고, 돌아오면 다시 켬</summary>
    public static class IdleInput
    {
        [StructLayout(LayoutKind.Sequential)] struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }
        [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);

        /// <summary>마지막 키보드 · 마우스 입력 뒤로 지난 시간(ms)</summary>
        public static long IdleMs()
        {
            var li = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf(typeof(LASTINPUTINFO)) };
            if (!GetLastInputInfo(ref li)) return 0;
            return unchecked((uint)Environment.TickCount - li.dwTime);
        }
    }

    /// <summary>🧪 슬로 모션 사본: 저장한 클립의 마지막 N초를 0.5배속 사본(_슬로.mp4)으로 하나 더 만든다</summary>
    public static class SlowMo
    {
        public static async Task<string> MakeAsync(AppSettings s, string src, double clipSeconds)
        {
            try
            {
                int sec = Math.Max(2, Math.Min(15, s.LabSlowSec));
                double start = Math.Max(0, clipSeconds - sec);
                string dst = FileNamer.MakeUnique(Path.GetDirectoryName(src), Path.GetFileNameWithoutExtension(src) + "_슬로", "mp4");
                src = ClipLibrary.Seekable(s, src);
                bool audio = ClipLibrary.AudioTrackCount(s, src) > 0;
                string inv(double d) => d.ToString("0.###", CultureInfo.InvariantCulture);
                string fc = audio ? "[0:v:0]setpts=2.0*PTS[v];[0:a:0]atempo=0.5[a]" : "[0:v:0]setpts=2.0*PTS[v]";
                string a = $"-y -ss {inv(start)} -i \"{src}\" -t {inv(sec)} -filter_complex \"{fc}\" -map \"[v]\" " + (audio ? "-map \"[a]\" -c:a aac -b:a 160k " : "")
                         + ClipLibrary.H264Args(s, 0) + $"-movflags +faststart \"{dst}\"";
                bool ok = await ClipLibrary.RunTo(s, a, dst, sec * 2, null).ConfigureAwait(false);
                if (ok && File.Exists(dst)) return dst;
                try { File.Delete(dst); } catch { }
            }
            catch (Exception ex) { Log.Write("슬로 모션 사본 실패: " + ex.Message); }
            return null;
        }
    }
}
