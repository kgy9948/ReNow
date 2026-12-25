using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

namespace ReplayLite.Tests
{
    static partial class Runner
    {
        /// <summary>화면에 프레임 번호를 밝기로, 소리에 2초마다 삐를 넣은 영상 (왼쪽 = 번호/50, 오른쪽 = 번호%50)</summary>
        const string NumPic = "color=c=black:s=320x180:r=30,format=yuv420p,geq=lum='if(lt(X,W/2),20+4*floor(N/50),20+4*mod(N,50))':cb=128:cr=128";
        static int Num(byte[] bgr, int w, int h) { int K(int x) { int v = bgr[(h / 2 * w + x) * 3 + 1]; return (int)Math.Round((16 + v * 219 / 255.0 - 20) / 4); } return K(w / 4) * 50 + K(w * 3 / 4); }
        static string RealFf(string name) { string ff = Environment.GetEnvironmentVariable("REAL_FFMPEG"); if (string.IsNullOrEmpty(ff)) { Console.WriteLine("    (REAL_FFMPEG 없음 → 건너뜀)"); return null; } return ff; }

        /// <summary>만든 영상을 버퍼에 흘려 넣는다 (speed 배 빠르게)</summary>
        static ReplayEngine FeedBuffer(string ff, double sec, int window, string audio = "aevalsrc='0.8*sin(2*PI*1000*t)*lt(mod(t\\,2)\\,0.1)':s=48000", string codec = "libx264 -preset ultrafast -bf 2")
        {
            const int Speed = 4; var sw = Stopwatch.StartNew(); var eng = new ReplayEngine();
            typeof(ReplayBuffer).GetField("_clock", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).SetValue(eng.Buffer, (Func<long>)(() => (long)(sw.Elapsed.TotalMilliseconds * Speed)));
            eng.Buffer.WindowSeconds = window; eng.Buffer.BeginSession();
            var psi = new ProcessStartInfo(ff, $"-hide_banner -loglevel error -nostdin -readrate {Speed} -f lavfi -i \"{NumPic}\" " + (audio == null ? "" : $"-readrate {Speed} -f lavfi -i \"{audio}\" ") + $"-t {sec} -c:v {codec} -g 60 -keyint_min 60 -c:a aac -ac 2 -max_interleave_delta 500000 -flush_packets 1 -muxdelay 0 -muxpreload 0 -f mpegts pipe:1") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
            using (var p = Process.Start(psi)) { var b = new byte[4096]; int n; while ((n = p.StandardOutput.BaseStream.Read(b, 0, b.Length)) > 0) eng.Buffer.Write(b, 0, n); p.WaitForExit(); }
            sw.Stop(); return eng;
        }
        static byte[] Raw(string ff, string args) { using (var p = Process.Start(new ProcessStartInfo(ff, "-hide_banner -loglevel error -nostdin " + args + " pipe:1") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })) { var m = new MemoryStream(); p.StandardOutput.BaseStream.CopyTo(m); p.WaitForExit(); return m.ToArray(); } }
        static List<int> Nums(string ff, string file) { var b = Raw(ff, $"-i \"{file}\" -map 0:v:0 -fps_mode passthrough -pix_fmt bgr24 -f rawvideo"); int n = 320 * 180 * 3; var one = new byte[n]; return Enumerable.Range(0, b.Length / n).Select(i => { Buffer.BlockCopy(b, i * n, one, 0, n); return Num(one, 320, 180); }).ToList(); }
        /// <summary>삐가 시작하는 시각들 (초)</summary>
        static List<double> Beeps(byte[] s16mono8k) { var r = new List<double>(); int quiet = 9999; for (int i = 0; i + 1 < s16mono8k.Length; i += 2) { bool on = Math.Abs((int)BitConverter.ToInt16(s16mono8k, i)) > 6000; if (on) { if (quiet > 2000) r.Add(i / 2 / 8000.0); quiet = 0; } else quiet++; } return r; }

        static void T_Reel()
        {
            string ff = RealFf("Reel"); if (ff == null) return;
            string dir = Path.Combine(Tmp, "reel"); Directory.CreateDirectory(dir); var s = new AppSettings { SaveDirectory = dir, FfmpegPath = ff, FileNamePattern = "{prefix}_{count}" };
            var eng = FeedBuffer(ff, 15, 60); var h = eng.Hold(); var r = h.Reel;
            Eq(8, r.Parts.Count, "2초마다 한 조각"); Eq("0,2,4,6,8,10,12,14", string.Join(",", r.Parts.Select(p => Math.Round(p.At, 2))), "조각 자리"); Eq(true, Math.Abs(r.Seconds - 15) < 0.7, "길이 " + r.Seconds);
            // 고른 자리의 화면이 맞는가
            foreach (double t in new[] { 0, 0.5, 3.9, 4, 7.3, 13.1 }) { var f = ReelScan.Frame(ff, r, t, 320, 180); int want = (int)Math.Ceiling(t * 30 - 0.01), got = f == null ? -1 : Num(f, 320, 180); Eq(true, Math.Abs(got - want) <= 1, $"{t}초 화면: 기대 {want} 결과 {got}"); }
            Eq(true, ReelScan.Frame(ff, r, 999, 320, 180) != null, "끝을 넘으면 마지막 화면");
            var th = new int[8]; ReelScan.Thumbs(ff, r, 320, 180, (i, b) => th[i] = Num(b, 320, 180), () => false); Eq("0,60,120,180,240,300,360,420", string.Join(",", th), "장면 그림");
            var loud = ReelScan.Loudness(ff, r); foreach (int t in new[] { 2, 6, 12 }) { Eq(true, loud[t * 20] > 0.3 || loud[t * 20 + 1] > 0.3, t + "초 삐"); Eq(true, loud[t * 20 + 20] < 0.05, t + "초 뒤 조용"); }
            // 그대로 저장: 앞 키프레임부터 끝은 고른 곳까지
            var a = eng.SaveReelAsync(s, h, 5, 9.5, false).Result; Eq(true, a.Ok, a.Message); var n = Nums(ff, a.Path); Eq(120, n.First(), "앞 키프레임부터"); Eq(true, n.Last() >= 284 && n.Last() <= 289, "끝 " + n.Last()); Eq(true, Math.Abs(a.Seconds - 5.5) < 0.05, "길이 " + a.Seconds);
            var bp = Beeps(Raw(ff, $"-i \"{a.Path}\" -map 0:a:0 -af aresample=async=1:first_pts=0 -ac 1 -ar 8000 -f s16le")); double v0 = FirstVideo(ff, a.Path); Eq("0,2,4", string.Join(",", bp.Select(x => Math.Round(x - v0, 1))), "소리 자리"); foreach (var x in bp) Eq(true, Math.Abs((x - v0) % 2) < 0.06 || Math.Abs((x - v0) % 2) > 1.94, "소리 싱크 " + (x - v0).ToString("0.000"));
            // 정확히: 고른 화면부터 고른 화면까지
            var c = eng.SaveReelAsync(s, h, 5, 9.5, true).Result; Eq(true, c.Ok, c.Message); n = Nums(ff, c.Path); Eq(true, Math.Abs(n.First() - 150) <= 1, "처음 " + n.First()); Eq(true, Math.Abs(n.Last() - 284) <= 1, "끝 " + n.Last()); Eq(true, Math.Abs(n.Count - 135) <= 1, "장수 " + n.Count);
            bp = Beeps(Raw(ff, $"-i \"{c.Path}\" -map 0:a:0 -af aresample=async=1:first_pts=0 -ac 1 -ar 8000 -f s16le")); v0 = FirstVideo(ff, c.Path); Eq("1,3", string.Join(",", bp.Select(x => Math.Round(x - v0, 1))), "소리 자리(정확히) " + string.Join(" ", bp));
            foreach (var x in bp) Eq(true, Math.Abs((x - v0 + 1) % 2) < 0.05 || Math.Abs((x - v0 + 1) % 2) > 1.95, "소리 싱크(정확히) " + (x - v0).ToString("0.000"));
            s.Extension = "ts"; var d = eng.SaveReelAsync(s, h, 4, 6, false).Result; Eq(true, d.Ok && d.Path.EndsWith(".ts")); n = Nums(ff, d.Path); Eq(120, n.First()); Eq(true, n.Last() >= 179 && n.Last() <= 184, "ts 끝 " + n.Last()); s.Extension = "mp4";
            // 버퍼는 그대로: 평소 저장도 되고, 자른 시점도 안 바뀜
            var snap = eng.Buffer.TakeSnapshot(); Eq(true, snap.Seconds > 14, "버퍼 그대로");
            eng.Buffer.CutMode = true; eng.Buffer.TakeReel(); Eq(true, eng.Buffer.TakeSnapshot().Seconds > 14, "'저장 후 새로 시작' 에도 영향 없음");
            // 재생: 그림의 번호와 알려 주는 자리가 같고, 느리게도
            foreach (double sp in new[] { 1, 0.5 })
            {
                var heard = new MemoryStream(); PcmOut.DevTap = x => heard.Write(x, 0, x.Length);
                using (var p = new ReelPlayer(ff, r, 5, 7, 320, 180, 30, sp, sp == 1))
                {
                    var sw = Stopwatch.StartNew(); var got = new List<int>(); double off = 0, t0 = -1; while (!p.Ended && sw.ElapsedMilliseconds < 12000) { var f = p.Take(); if (f != null) { if (t0 < 0) t0 = sw.Elapsed.TotalSeconds; int k = Num(f, 320, 180); got.Add(k); off = Math.Max(off, Math.Abs(k - p.Pos * 30)); } Thread.Sleep(5); }
                    double took = sw.Elapsed.TotalSeconds - t0; Eq(true, got.Count > 30 && Math.Abs(got[0] - 150) <= 1 && Math.Abs(got.Last() - 209) <= 1, $"재생 {sp}배: {got.FirstOrDefault()}~{got.LastOrDefault()} ({got.Count}장)"); Eq(true, off <= 1.6, "자리 어긋남 " + off); Eq(true, Math.Abs(took - 2 / sp) < 0.35, $"걸린 시간 {took:0.00}");
                }
                PcmOut.DevTap = null; if (sp == 1) { var pcm = heard.ToArray(); int on = -1; for (int i = 0; i + 3 < pcm.Length; i += 4) if (Math.Abs((int)BitConverter.ToInt16(pcm, i)) > 6000) { on = i / 4; break; } Eq(true, Math.Abs(on / 48000.0 - 1) < 0.05, "재생 소리의 삐 " + on / 48000.0); } else Eq(0L, heard.Length, "느리게는 소리 없음");
            }
            // 끝까지 틀면 스스로 끝난다 (방금 것 다시)
            using (var p = new ReelPlayer(ff, r, r.Seconds - 2, r.Seconds, 320, 180)) { var sw = Stopwatch.StartNew(); int last = 0; while (!p.Ended && sw.ElapsedMilliseconds < 6000) { var f = p.Take(); if (f != null) last = Num(f, 320, 180); Thread.Sleep(5); } Eq(true, p.Ended, "끝남 " + p.DevState); Eq(true, last >= (r.Seconds - 0.15) * 30, "마지막 화면까지 " + last); }
            // 소리 없는 녹화 · HEVC
            eng = FeedBuffer(ff, 7, 60, null, "libx265 -preset ultrafast -x265-params log-level=error:keyint=60:min-keyint=60:scenecut=0"); h = eng.Hold(); Eq(0, ReelScan.Loudness(ff, h.Reel).Length, "소리 없음"); Eq(true, h.Reel.IsHevc);
            foreach (bool ex in new[] { false, true }) { c = eng.SaveReelAsync(s, h, 3, 6, ex).Result; Eq(true, c.Ok, c.Message); n = Nums(ff, c.Path); Eq(true, Math.Abs(n.First() - (ex ? 90 : 60)) <= 1 && n.Last() >= 178 && n.Last() <= (ex ? 180 : 186), $"HEVC {n.First()}~{n.Last()}"); }
            // 빈 버퍼
            Eq(null, new ReplayEngine().Hold(), "빈 버퍼");
        }
        static double FirstVideo(string ff, string file) { string o = Encoders.RunCapture(ff, $"-hide_banner -i \"{file}\" -map 0:v:0 -vf showinfo -frames:v 1 -f null -", 20000, out _); var m = System.Text.RegularExpressions.Regex.Match(o, @"pts_time:([\d.\-]+)"); return m.Success ? double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : -1; }

        static void T_PeekPlace()
        {
            foreach (var wa in new[] { new System.Drawing.Rectangle(0, 0, 1920, 1040), new System.Drawing.Rectangle(-1080, 0, 1080, 1880), new System.Drawing.Rectangle(1920, 200, 3440, 1400), new System.Drawing.Rectangle(0, 0, 1280, 680) })
                for (int pos = -1; pos < 10; pos++) for (int size = -1; size < 4; size++) { var r = ReplayPeek.Place(wa, pos, size); if (!wa.Contains(r) || r.Width % 2 != 0 || r.Height % 2 != 0 || Math.Abs(r.Width / (double)r.Height - 16 / 9.0) > 0.03) Eq("화면 안", r.ToString(), wa + " " + pos + " " + size); }
            Eq(true, ReplayPeek.Place(new System.Drawing.Rectangle(0, 0, 1920, 1040), 6, 1).Left < 60, "왼쪽 아래"); Eq(true, ReplayPeek.Place(new System.Drawing.Rectangle(0, 0, 1920, 1040), 2, 0).Right > 1860, "오른쪽 위");
        }

        static void T_Notes()
        {
            ClipNotes.ResetForTest(); string dir = Path.Combine(Tmp, "notes"); Directory.CreateDirectory(dir); string f = Path.Combine(dir, "a.mp4"); File.WriteAllText(f, "clip-a");
            Eq(null, ClipNotes.Get(f)); Eq(true, ClipNotes.Set(f, "  마지막\r\n한 명 \t잡음 ", 3)); var n = ClipNotes.Get(f); Eq("마지막 한 명 잡음", n.Text, "한 줄로"); Eq(3, n.Color);
            string g = Path.Combine(dir, "sub", "b.mp4"); Directory.CreateDirectory(Path.GetDirectoryName(g)); File.Move(f, g); ClipNotes.ResetForTest(); Eq("마지막 한 명 잡음", ClipNotes.Get(g)?.Text, "옮기고 다시 켜도");
            Eq(false, ClipNotes.Set(f, "x", 1), "없는 파일"); Eq(80, ClipNotes.Clean(new string('가', 200)).Length); Eq(79, ClipNotes.Clean(new string('a', 79) + "😀b").Length, "이모지를 자르지 않음"); ClipNotes.Set(g, "ok", 99); Eq(0, ClipNotes.Get(g).Color, "모르는 색");
            var c = new ClipInfo { Name = "Replay_VALORANT_1.mp4", Game = "VALORANT", Note = "마지막 한 명", Color = 1, Tag = "Ace" };
            Eq(true, ClipNotes.Match(c, "한 valorant")); Eq(true, ClipNotes.Match(c, "빨강")); Eq(false, ClipNotes.Match(c, "초록")); Eq(true, ClipNotes.Match(c, " ")); Eq(true, ClipNotes.Match(c, "ace 마지막")); Eq(false, ClipNotes.Match(c, "마지막 두")); c.Color = 0; Eq(false, ClipNotes.Match(c, "표시 없음"));
            Eq(true, ClipNotes.Set(g, "", 0), "지우기"); Eq(null, ClipNotes.Get(g)); ClipNotes.ResetForTest(); Eq(null, ClipNotes.Get(g));
            string file = Path.Combine(AppSettings.AppDataDir, "notes.json"); File.WriteAllText(file, "{ 깨진"); ClipNotes.ResetForTest(); Eq(null, ClipNotes.Get(g)); ClipNotes.Set(g, "새로", 0); Eq(true, File.Exists(file + ".bad"), "못 읽은 파일은 남겨 둠"); File.Delete(file); File.Delete(file + ".bad"); ClipNotes.ResetForTest();
        }
    }
}
