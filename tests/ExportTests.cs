using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace ReplayLite.Tests
{
    static partial class Runner
    {
        static string Media(string ff, string name, double sec, string enc, string ext = "mp4", string pic = null, string extra = "")
        {
            string f = Path.Combine(Tmp, name + "." + ext); string o = Encoders.RunCapture(ff, $"-hide_banner -loglevel error -nostdin -y -f lavfi -i \"{pic ?? NumPic}\" -f lavfi -i \"aevalsrc='0.8*sin(2*PI*1000*t)*lt(mod(t\\,2)\\,0.1)':s=48000\" -t {Inv(sec)} {enc} -c:a aac -ac 2 {extra} \"{f}\"", 120000, out int code); if (code != 0) throw new Exception(name + ": " + o); return f;
        }
        static string Inv(double d) => d.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);
        /// <summary>파일의 화면 번호 · 삐가 화면과 맞는지 (삐는 번호가 60의 배수인 화면과 함께 나야 한다)</summary>
        static string Look(string ff, AppSettings s, string f, out List<int> n, bool sound = true)
        {
            n = Nums(ff, f); string e = Err(ff, f); if (e.Length > 0) return "풀기 오류 " + e.Split('\n')[0]; for (int i = 1; i < n.Count; i++) if (n[i] < n[i - 1] - 1 && !sound) return "순서";
            if (!sound) return "";
            double v0 = FirstVideo(ff, f); var bp = Beeps(Raw(ff, $"-i \"{f}\" -map 0:a:0 -af aresample=async=1:first_pts=0 -ac 1 -ar 8000 -f s16le")); double worst = 0;
            foreach (double b in bp) { int k = (int)Math.Round((b - v0) * 30); if (k < 0 || k >= n.Count) continue; int m = n[k] % 60; worst = Math.Max(worst, Math.Min(m, 60 - m)); }
            return worst > 3 ? $"소리가 {worst}프레임 어긋남" : bp.Count == 0 ? "소리 없음" : "";
        }

        /// <summary>자르기 · 내보내기의 결과: 고른 화면부터 고른 화면까지인가, 끝이 깨지지 않았는가, 소리가 맞는가</summary>
        static void T_Exports()
        {
            string ff = RealFf("Exports"); if (ff == null) return; var s = new AppSettings { FfmpegPath = ff, ProbeResult = "libx264|gfx,|8" };
            var files = new Dictionary<string, string> {
                ["h264"] = Media(ff, "x264", 16, "-c:v libx264 -preset ultrafast -bf 2 -g 60 -keyint_min 60"),
                ["hvc1"] = Media(ff, "x265", 16, "-c:v libx265 -preset ultrafast -x265-params log-level=error:keyint=60:min-keyint=60:open-gop=0 -tag:v hvc1"),
                ["opengop"] = Media(ff, "x265o", 16, "-c:v libx265 -preset ultrafast -x265-params log-level=error:keyint=60:min-keyint=60:open-gop=1:bframes=4 -tag:v hvc1"),
                ["ts"] = Media(ff, "ts", 16, "-c:v libx264 -preset ultrafast -bf 2 -g 60 -keyint_min 60", "ts"),
                ["tshevc"] = Media(ff, "tsh", 16, "-c:v libx265 -preset ultrafast -x265-params log-level=error:keyint=60:min-keyint=60:open-gop=0", "ts"),
                ["mkv"] = Media(ff, "mk", 16, "-c:v libx264 -preset ultrafast -bf 2 -g 60 -keyint_min 60", "mkv"),
            };
            // 화면 하나를 뽑는 것도 (.ts 에서 자리가 밀리던 문제)
            foreach (var k in new[] { "h264", "ts", "tshevc" }) { var im = new System.Drawing.Bitmap(ClipLibrary.FrameAt(s, files[k], 5.5, 320)); int l = im.GetPixel(80, 90).G, r = im.GetPixel(240, 90).G; im.Dispose(); int got = (int)Math.Round((16 + l * 219 / 255.0 - 20) / 4) * 50 + (int)Math.Round((16 + r * 219 / 255.0 - 20) / 4); Eq(true, Math.Abs(got - 165) <= 3, "그 자리의 화면 " + k + " " + got); }
            foreach (var kv in files)
            {
                foreach (var (a, b) in kv.Key == "mkv" || kv.Key == "tshevc" ? new[] { (5.0, 9.5) } : new[] { (5.0, 9.5), (6.0, 8.0), (3.9, 4.1), (13.2, 16.0) })
                {
                    string f = ClipLibrary.Trim(s, kv.Value, a, b, false).Result; string bad = Look(ff, s, f, out var n, b - a > 2); int k = (int)(Math.Floor(a / 2 + 0.001) * 60), end = (int)Math.Round(b * 30) - 1;
                    Eq("", bad, $"빠른 자르기 {kv.Key} {a}~{b}"); Eq(true, n.Count > 0 && n[0] <= Math.Ceiling(a * 30) && n[0] >= k - (kv.Key.StartsWith("ts") ? 61 : 1), $"빠른 자르기 {kv.Key} {a}~{b} 처음 {n.FirstOrDefault()} (키프레임 {k})"); Eq(true, n.Count > 0 && n.Max() >= end - 1 && n.Max() <= end + 6, $"빠른 자르기 {kv.Key} {a}~{b} 끝 {n.DefaultIfEmpty(-1).Max()} / {end}"); File.Delete(f);
                }
                { string f = ClipLibrary.Trim(s, kv.Value, 5.5, 9, true).Result; string bad = Look(ff, s, f, out var n); Eq("", bad, "정확히 " + kv.Key); Eq(true, Math.Abs(n[0] - 165) <= 1 && Math.Abs(n.Last() - 269) <= 1 && Math.Abs(n.Count - 105) <= 1, $"정확히 {kv.Key}: {n[0]}~{n.Last()} ({n.Count})"); }
                {
                    var x = new ExportSpec { Segments = new List<KeyValuePair<double, double>> { new KeyValuePair<double, double>(1.5, 4.5), new KeyValuePair<double, double>(9, 12.2) } }; string f = QuickShare.Export(s, kv.Value, x, null, CancellationToken.None).Result; string bad = Look(ff, s, f, out var n); Eq("", bad, "구간 " + kv.Key);
                    Eq(true, Math.Abs(n[0] - 45) <= 1 && Math.Abs(n.Last() - 365) <= 1 && Math.Abs(n.Count - 186) <= 2 && n.Zip(n.Skip(1), (p, q) => q - p).Count(d => d > 2) == 1, $"구간 {kv.Key}: {n[0]}~{n.Last()} ({n.Count})");
                }
            }
            Eq(0, Directory.GetFiles(Tmp, "*" + SafeSave.Part).Length, "남은 조각 없음");
        }

        /// <summary>용량 제한: 요란한 영상 · 긴 영상도 넘지 않는다. 넘을 수밖에 없으면 그렇다고 말한다</summary>
        static void T_SizeLimit()
        {
            string ff = RealFf("SizeLimit"); if (ff == null) return; var s = new AppSettings { FfmpegPath = ff, ProbeResult = "libx264|gfx,|8" }; string noise = "testsrc2=s=1280x720:r=30,noise=alls=70:allf=t";
            var shorts = Media(ff, "noisy", 6, "-c:v libx264 -preset ultrafast -crf 25 -pix_fmt yuv420p", "mp4", noise); var longs = Media(ff, "long", 240, "-c:v libx264 -preset ultrafast -crf 40 -pix_fmt yuv420p", "mp4", "testsrc2=s=320x180:r=15,noise=alls=40:allf=t");
            foreach (var make in new Func<object>[] { () => ClipLibrary.Compress(s, longs, 2).Result, () => QuickShare.Export(s, longs, new ExportSpec { TargetMB = 2, Segments = new List<KeyValuePair<double, double>> { new KeyValuePair<double, double>(0, 240) } }, null, CancellationToken.None).Result }) { string e = null; try { make(); } catch (AggregateException ex) { e = ex.InnerException.Message; } Eq(true, e != null && e.Contains("담을 수 없습니다"), "못 담으면 말한다 " + e); }
            foreach (var (f, mb) in new[] { (shorts, 1), (shorts, 3), (longs, 5), (longs, 8) })
            {
                string c = ClipLibrary.Compress(s, f, mb).Result; Eq(true, new FileInfo(c).Length <= mb * 1048576L, $"압축 {mb}MB → {new FileInfo(c).Length / 1048576.0:0.00}"); Eq(true, Math.Abs(Len(s, c) - Len(s, f)) < 0.3, "길이 그대로");
                double d = Len(s, f); var x = new ExportSpec { TargetMB = mb, MaxH = 1080, Segments = new List<KeyValuePair<double, double>> { new KeyValuePair<double, double>(0, d) } }; string q = QuickShare.Export(s, f, x, null, CancellationToken.None).Result; Eq(true, new FileInfo(q).Length <= mb * 1048576L, $"공유 {mb}MB → {new FileInfo(q).Length / 1048576.0:0.00}");
            }
        }
    }
}
