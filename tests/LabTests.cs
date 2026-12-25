using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ReplayLite.Tests
{
    static partial class Runner
    {
        // 만든 소리들 (48kHz): 승리 음악 비슷한 것 · 다른 띵 소리들 · 잡음 · 말소리 비슷한 것
        static float[] Tune(double[] hz, double each, double vol) { int n = (int)(each * 48000); var x = new float[n * hz.Length]; for (int k = 0; k < hz.Length; k++) for (int i = 0; i < n; i++) x[k * n + i] = (float)(vol * Math.Exp(-i / (n * 0.8)) * (Math.Sin(2 * Math.PI * hz[k] * i / 48000) + 0.4 * Math.Sin(4 * Math.PI * hz[k] * i / 48000))); return x; }
        static float[] Bed(double sec, int seed, double vol) { var r = new Random(seed); int n = (int)(sec * 48000); var x = new float[n]; double lp = 0, ph = 0; for (int i = 0; i < n; i++) { lp += ((r.NextDouble() - 0.5) - lp) * 0.08; ph += 2 * Math.PI * (130 + 60 * Math.Sin(i / 9000.0 + seed) + 25 * Math.Sin(i / 2100.0)) / 48000; double syl = Math.Max(0, Math.Sin(i / 48000.0 * 19 + seed)) * Math.Max(0, Math.Sin(i / 48000.0 * 1.7 + seed)); double v = 0; for (int h = 1; h < 9; h++) v += Math.Sin(ph * h) / h; x[i] = (float)(vol * (lp * 1.5 + 0.5 * syl * v)); if (r.Next(60000) == 0) for (int j = 0; j < 4000 && i + j < n; j++) x[i + j] += (float)(vol * 1.2 * Math.Exp(-j / 700.0) * (r.NextDouble() * 2 - 1)); } return x; }
        static float[] Mix(float[] a, float[] b, double at) { var r = (float[])a.Clone(); int o = (int)(at * 48000); for (int i = 0; i < b.Length && o + i < r.Length; i++) r[o + i] += b[i]; return r; }
        static List<double> Hits(CueTemplate t, float[] x, int level, bool mic = false) { var r = new List<double>(); int at = 0; var t0 = new DateTime(2026, 1, 1); var c = new SoundCue(t, level, s => r.Add(at / 48000.0), () => t0.AddSeconds(at / 48000.0)); var st = new float[960]; for (int i = 0; i + 480 <= x.Length; i += 480) { for (int k = 0; k < 480; k++) st[k * 2] = st[k * 2 + 1] = x[i + k]; at = i + 480; c.Hear(mic, st, 480); } return r; }

        static void T_SoundCue()
        {
            var win = Tune(new[] { 523.0, 659, 784, 1047 }, 0.22, 0.4); var t = CueTemplate.From(Mix(Bed(1.4, 3, 0.01), win, 0.3)); Eq(true, t != null && Math.Abs(t.Seconds - 0.88) < 0.25, "조용한 앞뒤는 뗌 " + t?.Seconds);
            // 게임 소리 위에서, 다른 음량으로
            foreach (double vol in new[] { 1.0, 0.45 }) { var x = Mix(Mix(Bed(60, 11, 0.06), win.Select(v => (float)(v * vol)).ToArray(), 14), win.Select(v => (float)(v * vol)).ToArray(), 41.3); var h = Hits(t, x, 1); Eq("15,42", string.Join(",", h.Select(v => Math.Round(v))), $"음량 {vol}"); }
            // 다른 소리에는 반응하지 않음: 말소리 · 잡음 · 총소리 · 다른 음악
            int lie = 0; for (int k = 0; k < 6; k++) lie += Hits(t, Bed(60, 20 + k, 0.25), 1).Count; Eq(0, lie, "6분 동안 잘못 알아들은 수");
            foreach (var other in new[] { new[] { 1047.0, 784, 659, 523 }, new[] { 440.0, 440, 440, 440 }, new[] { 880.0 }, new[] { 392.0, 523, 392, 330 } }) Eq(0, Hits(t, Mix(Bed(10, 5, 0.03), Tune(other, 0.22, 0.4), 4), 1).Count, "다른 가락 " + other[0]);
            Eq(0, Hits(t, new float[48000 * 5], 2).Count, "무음"); Eq(1, Hits(t, Mix(Mix(Bed(12, 1, 0.02), win, 2), win, 6), 1, true).Count, "10초에 한 번까지 (마이크 쪽)");
            Eq(null, CueTemplate.From(new float[48000]), "조용한 소리는 기억하지 않음"); Eq(null, CueTemplate.From(new float[100]));
            SoundCue.Save(t); var u = SoundCue.Load(); Eq(t.Frames.Length, u.Frames.Length); Eq(1, Hits(u, Mix(Bed(8, 2, 0.05), win, 3), 1).Count, "저장했다 읽어도"); SoundCue.Forget(); Eq(null, SoundCue.Load());
            File.WriteAllText(Path.Combine(AppSettings.AppDataDir, "cue.json"), "{\"frames\":[[1]]}"); Eq(null, SoundCue.Load(), "망가진 파일"); SoundCue.Forget();
            var sw = System.Diagnostics.Stopwatch.StartNew(); Hits(t, Bed(60, 9, 0.2), 1); Console.WriteLine($"    1분 듣는 데 {sw.ElapsedMilliseconds}ms ({sw.ElapsedMilliseconds / 600.0:0.0}% of a core)");
        }

        static void T_QuietCut()
        {
            double[] L(params (double sec, double db)[] p) { var r = new Random(1); return p.SelectMany(x => Enumerable.Range(0, (int)(x.sec * 10)).Select(_ => x.db + r.NextDouble() * 3)).ToArray(); }
            string S(List<(double a, double b)> l) => string.Join(" ", l.Select(x => $"{x.a:0.0}-{x.b:0.0}"));
            Eq("10.7-19.3", S(QuietCut.Find(L((10, -20), (10, -50), (10, -20)))), "가운데 조용한 곳"); Eq("", S(QuietCut.Find(L((30, -30)))), "크기가 비슷하면 없음"); Eq(0, QuietCut.Find(L((10, -20), (2.5, -50), (10, -20), (2.5, -50), (5, -20))).Count, "3초 미만은 두기");
            Eq("0.0-9.3", S(QuietCut.Find(L((10, -55), (20, -20)))), "처음부터 조용하면 처음까지"); Eq("20.7-30.0", S(QuietCut.Find(L((20, -20), (10, -55)))), "끝까지"); Eq(0, QuietCut.Find(new double[3]).Count);
            var seg = new List<(double a, double b, bool keep)> { (0, 15, true), (15, 18, false), (18, 30, true) }; Eq("0-10+ 10-15- 15-18- 18-19- 19-30+", string.Join(" ", QuietCut.Subtract(seg, new List<(double, double)> { (10, 19) }).Select(x => $"{x.a}-{x.b}{(x.keep ? "+" : "-")}")), "이미 뺀 곳은 그대로"); Eq(seg, QuietCut.Subtract(seg, new List<(double, double)> { (0, 30) }), "다 사라지면 그만둠"); Eq("0-5- 5-15+ 15-18- 18-30+", string.Join(" ", QuietCut.Subtract(seg, new List<(double, double)> { (0, 5) }).Select(x => $"{x.a}-{x.b}{(x.keep ? "+" : "-")}")));
            string ff = RealFf("Quiet"); if (ff == null) return; string f = Path.Combine(Tmp, "quiet.mp4"); Gen(ff, "-f lavfi -i color=c=gray:s=160x90:r=10 -f lavfi -i \"aevalsrc='if(between(t\\,8\\,16)\\,0.004\\,0.4)*sin(2*PI*300*t)':s=48000\" -t 24 -c:v libx264 -preset ultrafast -c:a aac", f); var c = QuietCut.Find(QuietCut.Levels(ff, f)); Eq(1, c.Count); Eq(true, Math.Abs(c[0].a - 8.7) < 0.2 && Math.Abs(c[0].b - 15.3) < 0.2, S(c));
        }
    }
}
