using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;

namespace ReplayLite.Tests
{
    static partial class Runner
    {
        static void Gen(string ff, string args, string file) { Encoders.RunCapture(ff, "-hide_banner -loglevel error -y " + args + $" \"{file}\"", 60000, out int code); Eq(0, code, "시험 영상 " + Path.GetFileName(file)); }

        static void T_Story()
        {
            Eq(new Size(1920, 1080), Story.SizeFor(new Size(1920, 1080), 0)); Eq(new Size(1280, 720), Story.SizeFor(new Size(1920, 1080), 720)); Eq(new Size(1280, 720), Story.SizeFor(new Size(1280, 720), 1080), "키우지 않음"); Eq(new Size(720, 1280), Story.SizeFor(new Size(1080, 1920), 720), "세로"); Eq(new Size(1920, 1080), Story.SizeFor(Size.Empty, 0)); Eq(true, Story.SizeFor(new Size(3441, 1441), 0).Width % 2 == 0);
            Eq(0.0, Story.GainFor(null)); Eq(4.0, Story.GainFor(-20)); Eq(12.0, Story.GainFor(-50)); Eq(-6.0, Story.GainFor(-10));
            var sp = new StorySpec { Tail = 10, Clips = { new StoryClip { Seconds = 30 }, new StoryClip { Seconds = 8 }, new StoryClip { Seconds = 10.3 } } }; Eq(28.3, Math.Round(sp.Total, 1));
            foreach (var z in new[] { new Size(1280, 720), new Size(608, 1080), new Size(320, 180) }) using (var b = Story.TitleImage("아주 긴 제목이라 한 줄에 다 들어가지 않아서 여러 줄로 접히거나 끝을 줄여야 하는 그런 제목입니다 Long long title", z, Color.Red))
                { bool edge = false; for (int y = 0; y < z.Height; y++) edge |= b.GetPixel(z.Width - 1, y).A != 0 || b.GetPixel(0, y).A != 0; Eq(false, edge, "제목이 화면 밖으로 " + z); }
            string ff = RealFf("Story"); if (ff == null) return;
            string dir = Path.Combine(Tmp, "story"); Directory.CreateDirectory(dir); var s = new AppSettings { SaveDirectory = dir, FfmpegPath = ff }; string a = Path.Combine(dir, "a & b.mp4"), q = Path.Combine(dir, "조용한.mp4"), n = Path.Combine(dir, "n.mp4");
            Gen(ff, $"-f lavfi -i \"{NumPic}\" -f lavfi -i \"aevalsrc='0.8*sin(2*PI*1000*t)*lt(mod(t\\,2)\\,0.1)+0.25*sin(2*PI*300*t)':s=48000\" -t 8 -c:v libx264 -preset ultrafast -c:a aac -ac 2", a);
            Gen(ff, "-f lavfi -i color=c=green:s=180x320:r=60 -f lavfi -i \"aevalsrc=0.03*sin(2*PI*300*t):s=44100\" -t 5 -c:v libx264 -preset ultrafast -c:a aac", q); Gen(ff, "-f lavfi -i color=c=blue:s=640x360:r=25 -t 2 -c:v libx264 -preset ultrafast", n);
            var x = new StorySpec { Tail = 3, Clips = { new StoryClip { Path = a, Title = "첫 장면" }, new StoryClip { Path = q }, new StoryClip { Path = n, Title = "끝" } } }; var log = new List<double>();
            string r = Story.Make(s, x, Color.Red, (w, v) => { lock (log) log.Add(v); }, CancellationToken.None).Result;
            Eq(true, File.Exists(r)); Eq(8.0, Math.Round(ClipLibrary.ProbeDuration(s, r), 1), "길이 3+3+2"); Eq(new Size(320, 180), QuickShare.ProbeSize(s, r, out _)); Eq(true, log.Last() == 1 && log.Zip(log.Skip(1), (i, j) => j >= i - 1e-9).All(k => k), "진행률은 뒤로 가지 않음");
            var v0 = Raw(ff, $"-i \"{r}\" -map 0:v:0 -fps_mode passthrough -pix_fmt bgr24 -f rawvideo"); int fr = 320 * 180 * 3; Eq(240, v0.Length / fr, "장수");
            int At(int f, int px, int py, int c) => v0[f * fr + (py * 320 + px) * 3 + c]; Eq(true, Math.Abs(Num(v0.Skip(80 * fr).Take(fr).ToArray(), 320, 180) - 230) <= 1, "마지막 3초부터"); Eq(true, At(100, 160, 90, 1) > 90 && At(100, 160, 90, 0) < 60 && At(100, 5, 90, 1) < 30, "세로 클립은 옆을 비움"); Eq(true, At(200, 160, 90, 0) > 150, "소리 없는 클립");
            Eq(true, Enumerable.Range(15, 100).Any(i => At(45, i, 155, 2) > 180), "제목이 보임"); Eq(false, Enumerable.Range(15, 40).Any(i => At(100, i + 80, 155, 2) > 180), "제목 없는 클립");
            double? la = Story.Loudness(ff, r, 0, 2.9), lq = Story.Loudness(ff, r, 3.1, 2.8); Eq(true, la != null && lq != null && Math.Abs(la.Value - lq.Value) < 12.5, $"소리 크기 {la:0.0} / {lq:0.0}"); double? raw = Story.Loudness(ff, q, 0, 5); Eq(true, lq - raw > 10, $"조용한 클립을 키움 {raw:0.0}→{lq:0.0}"); Eq(null, Story.Loudness(ff, n, 0, 2), "소리 없음");
            // 삐(6초 → 결과 1초)가 그대로 맞는가
            var pcm = Raw(ff, $"-i \"{r}\" -map 0:a:0 -af highpass=f=800,highpass=f=800 -ac 1 -ar 8000 -f s16le"); int on = -1; for (int i = 4000; i + 1 < pcm.Length; i += 2) if (Math.Abs((int)BitConverter.ToInt16(pcm, i)) > 9000) { on = i / 2; break; } Eq(true, Math.Abs(on / 8000.0 - 1) < 0.05, "삐 " + on / 8000.0);
            Eq(false, Directory.Exists(Path.Combine(Path.GetTempPath(), "Rewynd-story")) && Directory.GetDirectories(Path.Combine(Path.GetTempPath(), "Rewynd-story")).Length > 0, "임시 파일 정리");
            int before = Directory.GetFiles(dir).Length; var cts = new CancellationTokenSource(); cts.Cancel(); try { Story.Make(s, x, Color.Red, (w, v) => { }, cts.Token).Wait(); Eq("취소", "만듦"); } catch (AggregateException ex) { Eq(true, ex.InnerException is OperationCanceledException, "취소"); } Eq(before, Directory.GetFiles(dir).Length, "취소하면 아무것도 남지 않음");
        }
    }
}
