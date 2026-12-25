using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace ReplayLite
{
    public sealed class ClipInfo
    {
        public string Id;          // 저장 폴더 기준 상대 경로를 base64url 로 인코딩
        public string Path;
        public string Name;
        public string Game;        // 하위 폴더 이름 (게임별 폴더) 또는 ""
        public long Size;
        public DateTime Created;
        public double Duration;    // 초 (알 수 없으면 0)
        public int Kills;          // 전체 녹화의 킬 책갈피 수
        public string Tag;         // 자동 클립 이벤트 (파일명 뒤 _PentaKill 등)
        public string Note = "";   // 한 줄 메모
        public int Color;          // 색 표시 (ClipNotes.Colors)
    }

    /// <summary>
    /// 클립 라이브러리: 목록/썸네일/길이 캐시 + FFmpeg 편집(다듬기·압축·GIF·세로 영상·음소거)
    /// Medal / Outplayed 의 클립 관리 기능에 해당.
    /// </summary>
    public static class ClipLibrary
    {
        static readonly string[] Exts = { ".mp4", ".mkv", ".mov", ".ts" };
        public static bool IsClip(string ext) => Array.IndexOf(Exts, ext.ToLowerInvariant()) >= 0;
        static readonly object Gate = new object();
        static Dictionary<string, double> _durations;

        public static string CacheDir
        {
            get { string d = Path.Combine(Log.LogDir, "thumbs"); Directory.CreateDirectory(d); return d; }
        }

        static string DurationCachePath => Path.Combine(CacheDir, "durations.json");

        public static string MakeId(string root, string path)
        {
            root = root.TrimEnd('\\'); if (!path.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase)) return null;   // 저장 폴더에 못 써서 다른 폴더에 저장한 것
            string rel = path.Substring(root.Length).TrimStart('\\');
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(rel)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }

        /// <summary>ID → 실제 경로. 저장 폴더 밖을 가리키면 null (경로 조작 방지)</summary>
        public static string PathFromId(AppSettings s, string id)
        {
            try
            {
                string b = id.Replace('-', '+').Replace('_', '/');
                b += new string('=', (4 - b.Length % 4) % 4);
                string rel = Encoding.UTF8.GetString(Convert.FromBase64String(b));
                string root = Path.GetFullPath(ReplayEngine.ClipRoot(s)).TrimEnd('\\') + "\\";
                string full = Path.GetFullPath(Path.Combine(root, rel));
                if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return null;
                return File.Exists(full) ? full : null;
            }
            catch { return null; }
        }

        public static List<ClipInfo> Scan(AppSettings s, int limit = 0)
        {
            string root = ReplayEngine.ClipRoot(s);
            var list = new List<ClipInfo>();
            if (!Directory.Exists(root)) return list;
            LoadDurations();
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories); }
            catch { return list; }
            foreach (var f in files)
            {
                string ext = Path.GetExtension(f).ToLowerInvariant();
                if (Array.IndexOf(Exts, ext) < 0 || f.IndexOf("\\.rewynd-", StringComparison.Ordinal) >= 0) continue;   // 저장 · 녹화 중인 조각
                try
                {
                    var fi = new FileInfo(f);
                    string relDir = Path.GetDirectoryName(f).Substring(root.TrimEnd('\\').Length).Trim('\\');
                    string game = relDir.Split('\\')[0];
                    string name = Path.GetFileNameWithoutExtension(f);
                    var c = new ClipInfo
                    {
                        Id = MakeId(root, f), Path = f, Name = fi.Name, Game = game, Size = fi.Length,
                        Created = fi.LastWriteTime
                    };
                    var m = Regex.Match(name, ClipTags.FilePattern);
                    if (m.Success) c.Tag = m.Groups[1].Value;
                    lock (Gate) if (_durations.TryGetValue(DurKey(fi), out double d)) c.Duration = d;
                    c.Kills = RecMarks.Kills(s, fi);
                    var note = ClipNotes.Get(fi); if (note != null) { c.Note = note.Text; c.Color = note.Color; }
                    list.Add(c);
                }
                catch { }
            }
            var sorted = list.OrderByDescending(c => c.Created);
            return (limit > 0 ? sorted.Take(limit) : sorted).ToList();
        }

        /// <summary>길이 표시: 1시간이 넘으면 시간까지</summary>
        public static string Clock(double sec) => TimeSpan.FromSeconds(Math.Max(0, sec)).ToString(sec >= 3600 ? @"h\:mm\:ss" : @"m\:ss");

        static string DurKey(FileInfo fi) => fi.FullName.ToLowerInvariant() + "|" + fi.Length + "|" + fi.LastWriteTimeUtc.Ticks;

        static void LoadDurations()
        {
            lock (Gate)
            {
                if (_durations != null) return;
                _durations = new Dictionary<string, double>();
                try
                {
                    if (File.Exists(DurationCachePath))
                        foreach (var kv in MiniJson.Obj(MiniJson.Parse(File.ReadAllText(DurationCachePath, Encoding.UTF8))) ?? new Dictionary<string, object>())
                            if (kv.Value is double d) _durations[kv.Key] = d;
                }
                catch { }
            }
        }

        static void SaveDurations()
        {
            lock (Gate)
            {
                try
                {
                    var o = _durations.ToDictionary(k => k.Key, k => (object)k.Value);
                    File.WriteAllText(DurationCachePath, MiniJson.Write(o), Encoding.UTF8);
                }
                catch { }
            }
        }

        static string Hash(string s)
        {
            using (var sha = SHA1.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(s))).Replace("-", "").Substring(0, 20);
        }

        /// <summary>썸네일 JPG 경로 (없으면 FFmpeg 로 만들고, 그 김에 길이도 기록)</summary>
        public static string Thumbnail(AppSettings s, ClipInfo c, int width = 320)
        {
            var fi = new FileInfo(c.Path);
            string key = DurKey(fi);
            string jpg = Path.Combine(CacheDir, Hash(key + "|" + width) + ".jpg");
            if (File.Exists(jpg))
            {
                if (c.Duration <= 0) c.Duration = ProbeDuration(s, c.Path);
                return jpg;
            }
            string ff = ReplayEngine.FindFfmpeg(s);
            if (ff == null) return null;
            double dur = ProbeDuration(s, c.Path);
            c.Duration = dur;
            double at = dur > 4 ? Math.Min(dur / 3, 5) : 0;
            string args = $"-hide_banner -loglevel error -y -ss {at.ToString("0.###", CultureInfo.InvariantCulture)} -i \"{Seekable(s, c.Path)}\" -frames:v 1 -vf \"scale={width}:-2\" -q:v 4 \"{jpg}\"";
            Encoders.RunCapture(ff, args, 15000, out int code);
            return code == 0 && File.Exists(jpg) ? jpg : null;
        }

        /// <summary>미디어 길이(초). ffmpeg -i 의 "Duration:" 을 읽는다 (ffprobe 없이도 동작).</summary>
        public static double ProbeDuration(AppSettings s, string path)
        {
            LoadDurations();
            FileInfo fi;
            try { fi = new FileInfo(path); } catch { return 0; }
            string key = DurKey(fi);
            lock (Gate) if (_durations.TryGetValue(key, out double cached)) return cached;
            string ff = ReplayEngine.FindFfmpeg(s);
            if (ff == null) return 0;
            string o = Encoders.RunCapture(ff, $"-hide_banner -i \"{path}\"", 10000, out _);
            var m = Regex.Match(o, @"Duration:\s*(\d+):(\d+):(\d+(?:\.\d+)?)");
            if (!m.Success) return 0;
            double d = int.Parse(m.Groups[1].Value) * 3600 + int.Parse(m.Groups[2].Value) * 60 + double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
            lock (Gate) _durations[key] = d;
            SaveDurations();
            return d;
        }

        /// <summary>지정 시점의 프레임 미리보기 (다듬기 창에서 사용)</summary>
        public static string FrameAt(AppSettings s, string path, double sec, int width = 360)
        {
            string ff = ReplayEngine.FindFfmpeg(s);
            if (ff == null) return null;
            string jpg = Path.Combine(CacheDir, "frame_" + Hash(path + "|" + sec.ToString("0.0", CultureInfo.InvariantCulture) + "|" + width) + ".jpg");
            if (File.Exists(jpg)) return jpg;
            Encoders.RunCapture(ff, $"-hide_banner -loglevel error -y -ss {sec.ToString("0.###", CultureInfo.InvariantCulture)} -i \"{Seekable(s, path)}\" -frames:v 1 -vf \"scale={width}:-2\" -q:v 5 \"{jpg}\"", 10000, out int code);
            return code == 0 && File.Exists(jpg) ? jpg : null;
        }

        // ─────────────────────────────────────────────────────────────
        //  편집 작업
        // ─────────────────────────────────────────────────────────────
        static string Inv(double d) => d.ToString("0.###", CultureInfo.InvariantCulture);

        static string NewPath(string src, string suffix, string ext = null)
        {
            string dir = Path.GetDirectoryName(src);
            string name = Path.GetFileNameWithoutExtension(src) + suffix;
            return FileNamer.MakeUnique(dir, name, (ext ?? Path.GetExtension(src)).TrimStart('.'));
        }

        /// <summary>H.264 재인코딩 인자 (하드웨어 우선). kbps 0 이면 품질 기준.</summary>
        internal static string H264Args(AppSettings s, int kbps)
        {
            var avail = Encoders.Parse(s.ProbeResult).Available;
            var e = Encoders.Resolve("auto", avail, "h264");
            string B(int k) => k.ToString(CultureInfo.InvariantCulture) + "k";
            switch (e.Family)
            {
                case EncoderFamily.Nvenc: return kbps > 0 ? $"-c:v h264_nvenc -preset p5 -rc vbr -b:v {B(kbps)} -maxrate {B(kbps * 3 / 2)} -bufsize {B(kbps * 2)} -pix_fmt yuv420p " : "-c:v h264_nvenc -preset p5 -rc vbr -cq 21 -b:v 0 -pix_fmt yuv420p ";
                case EncoderFamily.Amf: return kbps > 0 ? $"-c:v h264_amf -quality quality -rc vbr_peak -b:v {B(kbps)} -maxrate {B(kbps * 3 / 2)} -bufsize {B(kbps * 2)} -pix_fmt nv12 " : "-c:v h264_amf -quality quality -rc cqp -qp_i 20 -qp_p 22 -qp_b 24 -pix_fmt nv12 ";
                case EncoderFamily.Qsv: return kbps > 0 ? $"-c:v h264_qsv -preset slower -b:v {B(kbps)} -maxrate {B(kbps * 3 / 2)} -pix_fmt nv12 " : "-c:v h264_qsv -preset slower -global_quality 21 -pix_fmt nv12 ";
                default: return kbps > 0 ? $"-c:v libx264 -preset medium -b:v {B(kbps)} -maxrate {B(kbps * 3 / 2)} -bufsize {B(kbps * 2)} -pix_fmt yuv420p " : "-c:v libx264 -preset medium -crf 20 -pix_fmt yuv420p ";
            }
        }

        static readonly Dictionary<string, string> _easy = new Dictionary<string, string>(); static readonly object EasyGate = new object();
        /// <summary>자리를 찾아갈 수 있는 파일. .ts 에는 색인이 없어 FFmpeg 가 고른 자리보다 뒤의 키프레임으로 간다 → 자르기 · 내보내기의 앞부분이 최대 2초 빠지고 소리가 어긋났다.
        /// 그래서 .ts 는 화질 그대로 임시 mp4 로 옮긴 것을 쓴다 (원본은 그대로). 안 되면 원본</summary>
        public static string Seekable(AppSettings s, string path)
        {
            if (!string.Equals(Path.GetExtension(path), ".ts", StringComparison.OrdinalIgnoreCase)) return path;
            lock (EasyGate)
                try
                {
                    var fi = new FileInfo(path); string key = DurKey(fi); if (_easy.TryGetValue(key, out var got) && File.Exists(got)) return got;
                    string ff = ReplayEngine.FindFfmpeg(s), dir = Path.Combine(Path.GetTempPath(), "Rewynd-ts"), dst = Path.Combine(dir, Hash(key) + ".mp4"); if (ff == null) return path;
                    Directory.CreateDirectory(dir); foreach (var old in Directory.GetFiles(dir)) try { if (File.GetLastWriteTimeUtc(old) < DateTime.UtcNow.AddHours(-12)) File.Delete(old); } catch { }
                    if (!File.Exists(dst))
                    {
                        string tmp = dst + SafeSave.Part; bool hevc = Encoders.RunCapture(ff, $"-hide_banner -i \"{path}\"", 10000, out _).Contains("Video: hevc");
                        Encoders.RunCapture(ff, $"-hide_banner -loglevel error -y -i \"{path}\" -map 0:v:0 -map 0:a? -c copy {(hevc ? "-tag:v hvc1 " : "")}-avoid_negative_ts make_zero -f mp4 \"{tmp}\"", 600000, out int code);
                        if (code != 0) { SafeSave.TryDelete(tmp); Log.Write(".ts 를 옮기지 못해 원본으로 엽니다"); return path; }
                        File.Move(tmp, dst);
                    }
                    return _easy[key] = dst;
                }
                catch (Exception ex) { Log.Write(".ts 준비 실패: " + ex.Message); return path; }
        }

        /// <summary>파일 하나를 만든다 (args 는 "dst" 로 끝나야 함). 다 만들 때까지는 꼬리 이름이라, 도중에 꺼지거나 디스크가 차도 반쪽 영상이 클립처럼 보이지 않는다</summary>
        public static async Task<bool> RunTo(AppSettings s, string args, string dst, double duration, IProgress<double> progress, CancellationToken ct = default(CancellationToken))
        {
            string tail = "\"" + dst + "\"", tmp = dst + SafeSave.Part, ext = Path.GetExtension(dst).TrimStart('.').ToLowerInvariant(); if (!args.EndsWith(tail, StringComparison.Ordinal)) throw new ArgumentException("dst");
            string fmt = ext == "mkv" ? "matroska" : ext == "ts" ? "mpegts" : ext;
            try
            {
                if (!await RunFfmpeg(s, args.Substring(0, args.Length - tail.Length) + "-f " + fmt + " \"" + tmp + "\"", duration, progress, ct).ConfigureAwait(false) || !File.Exists(tmp)) return false;
                File.Move(tmp, dst); return true;
            }
            catch (IOException ex) { Log.Write("파일 만들기 실패: " + ex.Message); return false; }
            finally { SafeSave.TryDelete(tmp); FileNamer.Release(dst); }
        }

        /// <summary>FFmpeg 실행 + 진행률(0~1) 보고</summary>
        public static Task<bool> RunFfmpeg(AppSettings s, string args, double duration, IProgress<double> progress, CancellationToken ct = default(CancellationToken))
        {
            string ff = ReplayEngine.FindFfmpeg(s);
            if (ff == null) return Task.FromResult(false);
            return Task.Run(() =>
            {
                var psi = new ProcessStartInfo(ff, "-hide_banner -loglevel error -nostats -progress pipe:1 " + args)
                {
                    UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardOutput = true, RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
                };
                Log.Write("편집: ffmpeg " + args);
                using (var p = Process.Start(psi))
                {
                    Native.AttachToKillJob(p.Handle);
                    var err = p.StandardError.ReadToEndAsync();
                    string line;
                    while ((line = p.StandardOutput.ReadLine()) != null)
                    {
                        if (ct.IsCancellationRequested) { try { p.Kill(); } catch { } return false; }
                        if (line.StartsWith("out_time_us=") || line.StartsWith("out_time_ms="))
                        {
                            if (long.TryParse(line.Substring(line.IndexOf('=') + 1), out long us) && duration > 0)
                                progress?.Report(Math.Min(1, us / 1e6 / duration));
                        }
                    }
                    p.WaitForExit();
                    if (p.ExitCode != 0) Log.Write("편집 실패: " + err.Result);
                    progress?.Report(1);
                    return p.ExitCode == 0;
                }
            });
        }

        /// <summary>구간 자르기. precise=false 면 재인코딩 없이(키프레임 단위, 즉시), true 면 프레임 단위(재인코딩)</summary>
        public static async Task<string> Trim(AppSettings s, string src, double start, double end, bool precise, IProgress<double> progress = null)
        {
            if (end <= start) throw new ArgumentException("끝 시간이 시작 시간보다 커야 합니다");
            string ext = Path.GetExtension(src).ToLowerInvariant() == ".ts" ? "mp4" : null;
            string dst = NewPath(src, "_trim", ext); src = await Task.Run(() => Seekable(s, src));
            bool hevc = ext == "mp4" && !precise && (await Task.Run(() => Encoders.RunCapture(ReplayEngine.FindFfmpeg(s), $"-hide_banner -i \"{src}\"", 10000, out _))).Contains("Video: hevc");
            string a = precise
                ? $"-y -ss {Inv(start)} -i \"{src}\" -t {Inv(end - start)} -map 0:v:0 -map 0:a? {H264Args(s, 0)} -c:a aac -b:a 192k -movflags +faststart \"{dst}\""
                : $"-y -ss {Inv(start)} -i \"{src}\" -t {Inv(end - start)} -map 0 -c copy {(hevc ? "-tag:v hvc1 " : "")}-avoid_negative_ts make_zero -movflags +faststart \"{dst}\"";
            bool ok = await RunTo(s, a, dst, end - start, progress);
            if (!ok) { try { File.Delete(dst); } catch { } throw new IOException("자르기 실패 (로그 확인)"); }
            return dst;
        }

        internal static IOException TooLong(int mb) => new IOException(I18n.T($"이 길이의 영상은 {mb}MB 안에 담을 수 없습니다. {Math.Max(1, (int)(mb * 8192 * 0.92 / MinKbps / 60))}분보다 짧게 잘라 주세요."));
        const int MinKbps = 130;
        /// <summary>용량 · 길이에 맞춘 비트레이트(kbps)와 높이 제한. 알아볼 수 없을 만큼 낮아야 하면 만들지 않고 알린다 (전에는 하한에 걸려 용량을 넘긴 채 '완료' 라고 했다)</summary>
        internal static void Budget(int mb, double dur, double squeeze, out int video, out int audio, out int maxH)
        {
            int total = (int)(mb * 8192 * 0.92 / Math.Max(0.5, dur) * squeeze);
            if (total < MinKbps * 0.6 || squeeze == 1 && total < MinKbps) throw TooLong(mb);
            audio = total > 2000 ? 128 : total > 800 ? 96 : total > 300 ? 64 : 40; video = Math.Max(40, total - audio);
            maxH = video < 250 ? 240 : video < 600 ? 360 : video < 1500 ? 480 : video < 3500 ? 720 : video < 8000 ? 1080 : 0;
        }

        /// <summary>지정 용량(MB) 이하로 압축 (디스코드 업로드용). 비트레이트가 낮으면 해상도도 낮춘다.</summary>
        public static async Task<string> Compress(AppSettings s, string src, int targetMB, IProgress<double> progress = null)
        {
            double dur = ProbeDuration(s, src);
            if (dur <= 0) throw new IOException("영상 길이를 알 수 없습니다");
            string dst = NewPath(src, "_" + targetMB + "MB", "mp4"); double squeeze = 1;
            // 요란한 화면에서는 인코더가 비트레이트를 넘긴다 → 결과를 재 보고 넘었으면 넘은 만큼 줄여 다시
            for (int i = 0; ; i++)
            {
                Budget(targetMB, dur, squeeze, out int video, out int audio, out int maxH);
                string vf = string.Join(",", new[] { maxH > 0 ? $"scale=-2:'min({maxH},ih)'" : null, video < 400 ? "fps='min(source_fps,20)'" : null }.Where(x => x != null));
                string a = $"-y -i \"{src}\" -map 0:v:0 -map 0:a:0? " + (vf.Length > 0 ? $"-vf \"{vf}\" " : "") +
                           H264Args(s, video) + $"-c:a aac -b:a {audio}k -movflags +faststart \"{dst}\"";
                bool ok = await RunTo(s, a, dst, dur, progress);
                if (!ok) { try { File.Delete(dst); } catch { } throw new IOException("압축 실패 (로그 확인)"); }
                long size = new FileInfo(dst).Length, limit = targetMB * 1048576L; if (size <= limit) break;
                Log.Write($"압축: {size / 1048576.0:0.0}MB > {targetMB}MB → 더 작게 다시"); File.Delete(dst); squeeze *= limit / (double)size * 0.93;
                if (i == 3) throw TooLong(targetMB);
            }
            return dst;
        }

        /// <summary>GIF 만들기 (팔레트 생성으로 고화질)</summary>
        public static async Task<string> Gif(AppSettings s, string src, double start, double length, int width = 480, int fps = 15, IProgress<double> progress = null)
        {
            string dst = NewPath(src, "", "gif"); src = await Task.Run(() => Seekable(s, src));
            string a = $"-y -ss {Inv(start)} -t {Inv(length)} -i \"{src}\" -vf \"fps={fps},scale={width}:-1:flags=lanczos,split[a][b];[a]palettegen=stats_mode=diff[p];[b][p]paletteuse=dither=bayer:bayer_scale=4\" -loop 0 \"{dst}\"";
            bool ok = await RunTo(s, a, dst, length, progress);
            if (!ok) { try { File.Delete(dst); } catch { } throw new IOException("GIF 변환 실패"); }
            return dst;
        }

        /// <summary>세로 영상 (쇼츠/릴스 9:16, 가운데 자르기)</summary>
        public static async Task<string> Vertical(AppSettings s, string src, IProgress<double> progress = null)
        {
            double dur = ProbeDuration(s, src);
            string dst = NewPath(src, "_vertical", "mp4");
            string a = $"-y -i \"{src}\" -map 0:v:0 -map 0:a:0? -vf \"crop=ih*9/16:ih,scale=1080:1920\" {H264Args(s, 0)} -c:a aac -b:a 160k -movflags +faststart \"{dst}\"";
            bool ok = await RunTo(s, a, dst, dur, progress);
            if (!ok) { try { File.Delete(dst); } catch { } throw new IOException("세로 영상 변환 실패"); }
            return dst;
        }

        /// <summary>오디오 트랙 선택 내보내기: track=-1 이면 음소거, 그 외 해당 트랙만 (재인코딩 없음)</summary>
        public static async Task<string> AudioTrack(AppSettings s, string src, int track, IProgress<double> progress = null)
        {
            double dur = ProbeDuration(s, src);
            string dst = NewPath(src, track < 0 ? "_mute" : "_track" + (track + 1));
            string a = track < 0
                ? $"-y -i \"{src}\" -map 0:v -c copy -an \"{dst}\""
                : $"-y -i \"{src}\" -map 0:v -map 0:a:{track} -c copy \"{dst}\"";
            bool ok = await RunTo(s, a, dst, dur, progress);
            if (!ok) { try { File.Delete(dst); } catch { } throw new IOException("오디오 트랙 내보내기 실패"); }
            return dst;
        }

        public static int AudioTrackCount(AppSettings s, string path)
        {
            string ff = ReplayEngine.FindFfmpeg(s);
            if (ff == null) return 0;
            string o = Encoders.RunCapture(ff, $"-hide_banner -i \"{path}\"", 10000, out _);
            return Regex.Matches(o, @"Stream #0:\d+(\[\w+\])?(\(\w+\))?: Audio").Count;
        }

        /// <summary>휴지통으로 이동 (영구 삭제 아님)</summary>
        /// <remarks>휴지통에 넣을 수 없으면 지우지 않고 Bin.NoBinException</remarks>
        public static void Recycle(string path) => Bin.Recycle(path);

        public static string Rename(string path, string newName)
        {
            newName = FileNamer.Sanitize(Path.GetFileNameWithoutExtension(newName));
            if (newName.Length == 0) throw new ArgumentException("이름이 비어 있습니다");
            string dst = Path.Combine(Path.GetDirectoryName(path), newName + Path.GetExtension(path));
            if (File.Exists(dst)) throw new IOException("같은 이름의 파일이 있습니다");
            File.Move(path, dst);
            return dst;
        }
    }
}
