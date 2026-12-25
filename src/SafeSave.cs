using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace ReplayLite
{
    /// <summary>
    /// 저장한 장면을 잃지 않게 하는 것들: 고른 폴더에 못 쓰면(드라이브 빠짐 · 가득 참 · 권한 없음) 다른 폴더에, 쓰는 중인 파일은 알아볼 수 있는 이름으로,
    /// 저장이 끝나기 전에는 앱을 끄지 않게 센다.
    /// </summary>
    public static class SafeSave
    {
        /// <summary>다 쓰기 전 파일의 꼬리. 다른 프로그램의 .part 와 헷갈리지 않아 다음 실행 때 지워도 안전하다</summary>
        public const string Part = ".rewynd.part";

        /// <summary>저장할 폴더 (고른 폴더, 안 되면 차례로)</summary>
        public static List<string> Roots(AppSettings s)
        {
            var r = new List<string> { ReplayEngine.ClipRoot(s) };
            if (Brand.PortableDir != null) r.Add(Path.Combine(Brand.PortableDir, "clips"));
            else { r.Add(Brand.VideosDir()); r.Add(Path.Combine(Log.LogDir, "clips")); }
            return r.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>f 를 폴더마다 해 본다. 고른 폴더가 아닌 곳에 저장했으면 note 에 알릴 말. 모두 안 되면 첫 번째 이유로 던진다</summary>
        public static T InFolders<T>(AppSettings s, Func<string, T> f, out string note)
        {
            Exception first = null; note = null; var roots = Roots(s);
            foreach (var root in roots)
            {
                try
                {
                    var r = f(root);
                    if (first != null) { note = I18n.T("저장 폴더에 쓸 수 없어 다른 폴더에 저장했습니다: ") + root + "\n" + first.Message; Log.Write("다른 폴더에 저장함: " + root); }
                    return r;
                }
                catch (Exception ex) { Log.Write("이 폴더에 저장하지 못함: " + root + " · " + ex.Message); first = first ?? ex; }
            }
            throw new IOException(first.Message, first);
        }

        /// <summary>파일을 새로 쓴다. 다 쓰기 전에는 꼬리 이름이고, 실패하면 반쯤 쓴 파일을 남기지 않는다</summary>
        public static void WriteWhole(string path, Action<Stream> write)
        {
            string tmp = path + Part;
            try { using (var fs = File.Create(tmp)) { write(fs); fs.Flush(); } File.Move(tmp, path); }
            catch { TryDelete(tmp); throw; }
        }

        public static void TryDelete(string f) { try { File.Delete(f); } catch { } }

        // ── 저장 중인 일 ──
        static int _busy; static readonly object Gate = new object();
        public static bool Busy { get { lock (Gate) return _busy > 0; } }
        public static T Count<T>(Func<T> f)
        {
            lock (Gate) _busy++;
            try { return f(); } finally { lock (Gate) { _busy--; System.Threading.Monitor.PulseAll(Gate); } }
        }
        /// <summary>저장 중인 것이 모두 끝날 때까지 (끝났으면 true)</summary>
        public static bool WaitIdle(int ms)
        {
            var w = Stopwatch.StartNew();
            lock (Gate) while (_busy > 0) { int left = ms - (int)w.ElapsedMilliseconds; if (left <= 0) return false; System.Threading.Monitor.Wait(Gate, left); }
            return true;
        }

        /// <summary>지난번에 저장하다 꺼져 남은 반쪽 파일을 지운다 (이 앱이 만든 이름만, 한 시간 넘게 그대로인 것만)</summary>
        public static void CleanParts(AppSettings s)
        {
            foreach (var root in Roots(s))
                try
                {
                    if (!Directory.Exists(root)) continue;
                    foreach (var f in Directory.EnumerateFiles(root, "*" + Part, SearchOption.AllDirectories).ToList())
                        if ((DateTime.UtcNow - File.GetLastWriteTimeUtc(f)).TotalHours > 1) { TryDelete(f); Log.Write("저장하다 만 파일을 지움: " + f); }
                }
                catch { }
        }

        /// <summary>.ts 조각을 어디까지 쓰고(초) 다음 조각을 어디에 붙일지(길이). 마지막 소리 묶음이 시작하는 곳까지 쓴다 (여러 트랙이면 가장 이른 것).
        /// 화면이 순서를 바꿔 담겨 있으면(B 프레임) 그만큼 띄워 앞 조각의 화면과 겹치지 않게 한다. 소리가 없거나 이상하면 false</summary>
        internal static bool SoundEnd(string ts, out double end, out double length)
        {
            end = length = 0;
            try
            {
                const int P = ReplayBuffer.PacketSize; var last = new Dictionary<int, long>(); long video = -1, order = 0, start = long.MaxValue;
                using (var f = new FileStream(ts, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    foreach (bool head in new[] { true, false })
                    {
                        long all = f.Length / P * P; int n = (int)Math.Min(all, P * (head ? 8000L : 40000L)), got = 0, r; var b = new byte[n]; f.Position = head ? 0 : all - n; while (got < n && (r = f.Read(b, got, n - got)) > 0) got += r;
                        long At(int o) => ((long)(b[o] & 0x0E) << 29) | ((long)b[o + 1] << 22) | ((long)(b[o + 2] & 0xFE) << 14) | ((long)b[o + 3] << 7) | ((long)b[o + 4] >> 1);
                        for (int o = 0; o + P <= n; o += P)
                        {
                            if (b[o] != 0x47 || (b[o + 1] & 0x40) == 0 || (b[o + 3] & 0x10) == 0) continue;
                            int q = o + 4 + ((b[o + 3] & 0x20) != 0 ? 1 + b[o + 4] : 0); if (q + 19 > o + P || b[q] != 0 || b[q + 1] != 0 || b[q + 2] != 1 || (b[q + 7] & 0x80) == 0) continue;
                            bool snd = (b[q + 3] & 0xE0) == 0xC0, pic = (b[q + 3] & 0xF0) == 0xE0; if (!snd && !pic) continue; long t = At(q + 9);
                            if (head) { start = Math.Min(start, t); continue; }
                            if (snd) last[(b[o + 1] & 0x1F) << 8 | b[o + 2]] = t; else { video = Math.Max(video, t); if ((b[q + 7] & 0x40) != 0) order = Math.Max(order, t - At(q + 14)); }
                        }
                    }
                if (last.Count == 0 || video < 0 || start == long.MaxValue) return false; long s = last.Values.Min(); double gap = (video - s) / 90000.0;
                if (gap <= -0.5 || gap >= 1.5 || s <= start || order > 45000) return false;   // 너무 다르면 (시각이 한 바퀴 돎 등) 그대로 잇는다
                end = s / 90000.0; length = (s - start + order) / 90000.0; return true;
            }
            catch { return false; }
        }

        /// <summary>조각들을 화질 그대로 한 파일로. 조각 형식이 모두 같아야 한다</summary>
        public static bool Concat(string ffmpeg, IList<string> segs, string tmpDir, string path, string ext, bool hevc)
        {
            string list = Path.Combine(tmpDir, "list.txt"), tmp = path + Part;
            try
            {
                var sb = new StringBuilder();
                for (int i = 0; i < segs.Count; i++)
                {
                    sb.Append("file '").Append(segs[i].Replace("\\", "/").Replace("'", "'\\''")).Append("'\n");
                    // 조각이 끊긴 자리에서는 소리가 화면보다 조금(~0.1초) 짧다 → 소리가 끝난 데까지만 써서, 이은 뒤의 소리가 화면보다 앞서지 않게
                    if (i + 1 < segs.Count && SoundEnd(segs[i], out double end, out double length)) sb.Append(string.Format(System.Globalization.CultureInfo.InvariantCulture, "duration {0:0.######}\noutpoint {1:0.######}\n", length, end));
                }
                File.WriteAllText(list, sb.ToString(), new UTF8Encoding(false));
                string fmt = ext == "mkv" ? "matroska" : ext == "ts" ? "mpegts" : ext;
                var a = new StringBuilder("-hide_banner -loglevel error -y -f concat -safe 0 -i \"").Append(list).Append("\" -map 0:v:0 -map 0:a? -c copy ");
                if (ext == "mp4" || ext == "mov") { a.Append("-movflags +faststart "); if (hevc) a.Append("-tag:v hvc1 "); }
                a.Append("-avoid_negative_ts make_zero -f ").Append(fmt).Append(" \"").Append(tmp).Append('"');
                var psi = new ProcessStartInfo(ffmpeg, a.ToString()) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
                using (var p = Process.Start(psi))
                {
                    Native.AttachToKillJob(p.Handle);
                    var err = p.StandardError.ReadToEndAsync();
                    if (!p.WaitForExit(30 * 60 * 1000)) { try { p.Kill(); p.WaitForExit(5000); } catch { } TryDelete(tmp); return false; }
                    if (p.ExitCode != 0 || !File.Exists(tmp)) { Log.Write("잇기 실패: " + err.Result); TryDelete(tmp); return false; }
                }
                File.Move(tmp, path);
                return true;
            }
            catch (Exception ex) { Log.Write("잇기 오류: " + ex.Message); TryDelete(tmp); return false; }
            finally { TryDelete(list); }
        }
    }
}
