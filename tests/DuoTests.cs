using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace ReplayLite.Tests
{
    static partial class Runner
    {
        /// <summary>만든 게임 소리: 엔진 소리 + 아무 때나 나는 총소리 · 띵 소리. 어디에도 실제 소리는 쓰지 않는다</summary>
        static double[] World(int seed, double sec) { var r = new Random(seed); int n = (int)(sec * 8000); var x = new double[n]; double lp = 0; for (int i = 0; i < n; i++) { lp += ((r.NextDouble() - 0.5) - lp) * 0.05; x[i] = lp * 0.5 + 0.03 * Math.Sin(i * 0.04 + 3 * Math.Sin(i * 0.0004)); } for (double t = 0.3; t < sec - 0.5; t += 0.15 + r.NextDouble() * 1.7) { int o = (int)(t * 8000), k = r.Next(3); double a = 0.2 + r.NextDouble() * 0.7, f = 300 + r.NextDouble() * 2200; for (int i = 0; i < 2400 && o + i < n; i++) x[o + i] += a * Math.Exp(-i / (k == 0 ? 300.0 : 900)) * (k == 0 ? r.NextDouble() * 2 - 1 : Math.Sin(2 * Math.PI * f * i / 8000)); } return x; }
        /// <summary>한 사람이 들은 소리: 잘라 낸 구간 + 자기만의 소리(말소리 비슷한 것) + 잡음, 음량도 다르게</summary>
        static byte[] Hear(double[] w, double from, double len, double vol, double own, int seed) { var r = new Random(seed); int a = (int)(from * 8000), n = (int)(len * 8000); var b = new byte[n * 2]; double ph = 0; for (int i = 0; i < n; i++) { double v = (a + i < w.Length && a + i >= 0 ? w[a + i] : 0) * vol; double sp = Math.Max(0, Math.Sin(i / 8000.0 * 2.1 + seed)) * Math.Max(0, Math.Sin(i / 8000.0 * 23 + seed * 2)); ph += 0.12 + 0.05 * Math.Sin(i / 1500.0 + seed); v += own * sp * Math.Sin(ph) + (r.NextDouble() - 0.5) * 0.01; BitConverter.GetBytes((short)(Math.Max(-1, Math.Min(1, v)) * 32000)).CopyTo(b, i * 2); } return b; }

        static void T_DuoAlign()
        {
            int wrong = 0, sure = 0, n = 0; double worst = 0; var rnd = new Random(5);
            for (int k = 0; k < 14; k++)
            {
                var w = World(k + 1, 70); double fa = rnd.NextDouble() * 20, fb = rnd.NextDouble() * 20, la = 12 + rnd.NextDouble() * 25, lb = 12 + rnd.NextDouble() * 25; double off = fa - fb;     // 친구 시각 = 내 시각 + (fa - fb)
                if (Math.Min(fa + la, fb + lb) - Math.Max(fa, fb) < 5) continue; n++;
                var m = Duo.Align(Duo.Pattern(Hear(w, fa, la, 0.7, 0.25, k)), Duo.Pattern(Hear(w, fb, lb, 0.3, 0.2, k + 50))); double e = Math.Abs(m.Offset - off); if (e > 0.03) { wrong++; Console.WriteLine($"    {k}: 기대 {off:0.000} 결과 {m.Offset:0.000} {m.Sure} {m.Score:0.00}"); if (m.Sure == Duo.Sure.Yes) Eq("틀리면 확실하다고 하지 않음", "확실", k.ToString()); } else worst = Math.Max(worst, e); if (m.Sure == Duo.Sure.Yes) sure++;
            }
            Console.WriteLine($"    {n}쌍 중 틀림 {wrong} · 확실 {sure} · 가장 큰 어긋남 {worst * 1000:0}ms"); Eq(0, wrong, "맞춤"); Eq(true, sure >= n - 2, "확실하다고 한 것 " + sure); Eq(true, worst < 0.012, "한 장면(60fps) 안");
            int lie = 0; for (int k = 0; k < 14; k++) { var m = Duo.Align(Duo.Pattern(Hear(World(k + 1, 40), 2, 25, 0.7, 0.25, k)), Duo.Pattern(Hear(World(k + 100, 40), 5, 25, 0.5, 0.2, k + 50))); if (m.Sure == Duo.Sure.Yes) lie++; } Eq(0, lie, "다른 판끼리는 맞는다고 하지 않음");
            Eq(Duo.Sure.None, Duo.Align(Duo.Pattern(new byte[8000 * 2 * 10]), Duo.Pattern(new byte[8000 * 2 * 10])).Sure, "조용한 두 영상"); Eq(Duo.Sure.None, Duo.Align(Duo.Pattern(new byte[10]), Duo.Pattern(new byte[10])).Sure, "너무 짧음");
            Eq(true, Duo.Overlap(20, 30, 4, out double a, out double b) && a == 0 && b == 20); Eq(true, Duo.Overlap(20, 30, -4, out a, out b) && a == 4 && b == 20); Eq(false, Duo.Overlap(5, 5, 9, out a, out b));
        }

        static void T_DuoMake()
        {
            string ff = RealFf("Duo"); if (ff == null) return; string dir = Path.Combine(Tmp, "duo"); Directory.CreateDirectory(dir); var s = new AppSettings { SaveDirectory = dir, FfmpegPath = ff };
            // 같은 번호판을 두 사람이 다른 때부터 찍음: 나는 4초부터, 친구는 1.5초부터 (친구 시각 = 내 시각 + 2.5)
            var w = World(77, 30); string wav(double f, double l, double v, int seed, string n) { string p = Path.Combine(dir, n + ".raw"); File.WriteAllBytes(p, Hear(w, f, l, v, 0.2, seed)); return p; }
            string a = Path.Combine(dir, "me.mp4"), b = Path.Combine(dir, "friend 1.mkv"), long_ = Path.Combine(dir, "num.mp4"); Gen(ff, $"-f lavfi -i \"{NumPic}\" -t 20 -c:v libx264 -preset ultrafast -g 15", long_);
            Gen(ff, $"-ss 4 -t 12 -i \"{long_}\" -f s16le -ar 8000 -ac 1 -i \"{wav(4, 12, 0.7, 1, "a")}\" -map 0:v -map 1:a -c:v libx264 -preset ultrafast -c:a aac -ar 48000", a); Gen(ff, $"-ss 1.5 -t 10 -i \"{long_}\" -f s16le -ar 8000 -ac 1 -i \"{wav(1.5, 10, 0.3, 2, "b")}\" -map 0:v -map 1:a -c:v libx264 -preset ultrafast -c:a libopus -ar 48000", b);
            var m = Duo.Align(Duo.Pattern(ff, a), Duo.Pattern(ff, b)); Eq(true, Math.Abs(m.Offset - 2.5) < 0.03, "맞춘 자리 " + m.Offset); Eq(Duo.Sure.Yes, m.Sure, "확실");
            foreach (int lay in new[] { 0, 1, 2 })
            {
                string r = Duo.Make(s, a, b, m.Offset, lay, lay, null, CancellationToken.None).Result; var z = QuickShare.ProbeSize(s, r, out _); Eq(lay == 0 ? "2560x720" : lay == 1 ? "1280x1440" : "1920x1080", z.Width + "x" + z.Height); Eq(true, Math.Abs(ClipLibrary.ProbeDuration(s, r) - 7.5) < 0.1, "겹친 만큼 " + ClipLibrary.ProbeDuration(s, r));
                if (lay == 2) continue; string crop(int i) => lay == 0 ? $"crop=1280:720:{i * 1280}:0" : $"crop=1280:720:0:{i * 720}"; int[] nums(int i) { var raw = Raw(ff, $"-i \"{r}\" -vf \"{crop(i)},scale=320:180:flags=area\" -fps_mode passthrough -pix_fmt bgr24 -f rawvideo"); int k = 320 * 180 * 3; return Enumerable.Range(0, raw.Length / k).Select(q => Num(raw.Skip(q * k).Take(k).ToArray(), 320, 180)).ToArray(); }
                var x = nums(0); var y = nums(1); int off = Enumerable.Range(0, Math.Min(x.Length, y.Length)).Count(i => Math.Abs(x[i] - y[i]) > 1); Eq(true, x.Length > 200 && off <= 4, $"같은 순간이 나란히: {x[0]}/{y[0]} … {x[100]}/{y[100]} 어긋난 장 {off}");
            }
            var f = Duo.Frame(ff, a, 5, 320, 180); Eq(true, f != null && Math.Abs(Num(f, 320, 180) - 270) <= 1, "그 시각의 화면");
            try { Duo.Make(s, a, b, 50, 0, 0, null, CancellationToken.None).Wait(); Eq("겹치지 않음", "만듦"); } catch (AggregateException ex) { Eq(true, ex.InnerException is InvalidOperationException); }
        }
    }
}
