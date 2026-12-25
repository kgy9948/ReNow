using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace ReplayLite
{
    /// <summary>소리를 0.02초마다 16개 음역의 크기(dB)로. 48kHz 모노를 받는다</summary>
    sealed class CueBands
    {
        public const int Bands = 16, Hop = 320, Win = 512; const int Rate = 16000;
        readonly float[] _buf = new float[Win]; int _have, _n3; float _s3; readonly double[] _re = new double[Win], _im = new double[Win]; readonly Action<float[]> _out; static readonly double[] W = Enumerable.Range(0, Win).Select(i => 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / Win)).ToArray(); static readonly int[] Edge = Edges();
        public CueBands(Action<float[]> onFrame) { _out = onFrame; }
        static int[] Edges() { var e = Enumerable.Range(0, Bands + 1).Select(i => (int)Math.Round(150 * Math.Pow(6500 / 150.0, i / (double)Bands) / (Rate / (double)Win))).ToArray(); for (int i = 1; i <= Bands; i++) if (e[i] <= e[i - 1]) e[i] = e[i - 1] + 1; return e; }

        public void Push(float mono)
        {
            _s3 += mono; if (++_n3 < 3) return; _buf[_have++] = _s3 / 3; _s3 = 0; _n3 = 0; if (_have < Win) return;
            for (int i = 0; i < Win; i++) { _re[i] = _buf[i] * W[i]; _im[i] = 0; } Fft.Run(_re, _im);
            var f = new float[Bands]; for (int b = 0; b < Bands; b++) { double e = 0; for (int k = Edge[b]; k < Edge[b + 1]; k++) e += _re[k] * _re[k] + _im[k] * _im[k]; f[b] = (float)Math.Max(-90, 10 * Math.Log10(e / (Edge[b + 1] - Edge[b]) / 16384 + 1e-12)); }
            Array.Copy(_buf, Hop, _buf, 0, Win - Hop); _have = Win - Hop; _out(f);
        }
    }

    /// <summary>기억한 소리 하나. 소리 자체가 아니라 음역별 크기만 들고 있어 다시 들을 수 없다</summary>
    public sealed class CueTemplate
    {
        public float[][] Frames; public DateTime Made; public double Seconds => Frames.Length * 0.02;
        const double Floor = 45;      // 가장 큰 곳보다 이만큼 작으면 모두 같은 '조용함'
        internal double[] Norm;

        public static CueTemplate From(IEnumerable<float> mono48k)
        {
            var l = new List<float[]>(); var b = new CueBands(l.Add); foreach (var x in mono48k) b.Push(x);
            // 앞뒤의 조용한 곳은 뗀다
            if (l.Count == 0) return null; double top = l.Max(f => f.Max()); if (top < -60) return null; int a = l.FindIndex(f => f.Max() > top - 25), z = l.FindLastIndex(f => f.Max() > top - 25); if (z - a + 1 < 10) return null;
            var t = new CueTemplate { Frames = l.GetRange(a, Math.Min(150, z - a + 1)).ToArray(), Made = DateTime.Now }; t.Ready(); return t;
        }
        internal void Ready() { Norm = Unit(Frames, 0, Frames.Length, out _); }

        /// <summary>평균을 빼고 길이를 1로 (음량이 달라도 같은 무늬면 같게)</summary>
        internal static double[] Unit(IReadOnlyList<float[]> f, int at, int n, out double top)
        {
            top = -200; for (int i = 0; i < n; i++) foreach (var v in f[at + i]) if (v > top) top = v;
            var r = new double[n * CueBands.Bands]; double m = 0; for (int i = 0; i < n; i++) for (int b = 0; b < CueBands.Bands; b++) m += r[i * CueBands.Bands + b] = Math.Max(0, f[at + i][b] - top + Floor);
            m /= r.Length; double e = 0; for (int i = 0; i < r.Length; i++) { r[i] -= m; e += r[i] * r[i]; } e = Math.Sqrt(e); if (e < 1e-6) return null; for (int i = 0; i < r.Length; i++) r[i] /= e; return r;
        }
    }

    /// <summary>🧪 소리 신호: 기억한 소리와 같은 소리가 녹음 중인 소리(게임 · 마이크)에 나면 알려 준다. 꺼져 있으면 아무 일도 하지 않는다</summary>
    public sealed class SoundCue
    {
        /// <summary>엄격 · 보통 · 느슨</summary>
        public static readonly double[] Levels = { 0.9, 0.84, 0.78 };
        sealed class Ear { public CueBands B; public readonly List<float[]> L = new List<float[]>(); }
        readonly CueTemplate _t; readonly double _need; readonly Action<double> _hit; readonly Ear[] _ears = { new Ear(), new Ear() }; DateTime _last = DateTime.MinValue; readonly Func<DateTime> _now;
        internal double Best;

        public SoundCue(CueTemplate t, int level, Action<double> hit, Func<DateTime> now = null)
        {
            _t = t; _need = Levels[Math.Max(0, Math.Min(2, level))]; _hit = hit; _now = now ?? (() => DateTime.UtcNow);
            foreach (var e in _ears) { var ear = e; e.B = new CueBands(f => Frame(ear, f)); }
        }

        /// <summary>녹음 스레드에서 부름: 스테레오 48kHz</summary>
        public void Hear(bool mic, float[] stereo, int frames) { var b = _ears[mic ? 1 : 0].B; for (int i = 0; i < frames; i++) b.Push((stereo[i * 2] + stereo[i * 2 + 1]) * 0.5f); }

        void Frame(Ear e, float[] f)
        {
            int n = _t.Frames.Length; e.L.Add(f); if (e.L.Count > n + 50) e.L.RemoveRange(0, e.L.Count - n); if (e.L.Count < n || (_now() - _last).TotalSeconds < 10) return;
            var u = CueTemplate.Unit(e.L, e.L.Count - n, n, out double top); if (u == null || top < -58) return; double s = 0; for (int i = 0; i < u.Length; i++) s += u[i] * _t.Norm[i];
            if (s > Best) Best = s; if (s < _need) return; _last = _now(); _hit(s);
        }

        // ── 기억하기 · 잊기 ──
        static string FilePath => Path.Combine(AppSettings.AppDataDir, "cue.json");
        public static CueTemplate Load()
        {
            try
            {
                if (!File.Exists(FilePath)) return null; var o = MiniJson.Parse(File.ReadAllText(FilePath, Encoding.UTF8)); var rows = MiniJson.Arr(MiniJson.Get(o, "frames")); if (rows == null || rows.Count < 10 || rows.Count > 150) return null;
                var t = new CueTemplate { Made = RecMarks.Epoch.AddMilliseconds(MiniJson.Num(o, 0, "made")).ToLocalTime(), Frames = rows.Select(r => MiniJson.Arr(r).Select(v => (float)(double)v).ToArray()).ToArray() }; if (t.Frames.Any(f => f.Length != CueBands.Bands)) return null; t.Ready(); return t.Norm == null ? null : t;
            }
            catch (Exception ex) { Log.Write("소리 신호를 읽지 못함: " + ex.Message); return null; }
        }
        public static void Save(CueTemplate t) => File.WriteAllText(FilePath, MiniJson.Write(MiniJson.O("made", Math.Round((t.Made.ToUniversalTime() - RecMarks.Epoch).TotalMilliseconds), "frames", t.Frames.Select(f => (object)f.Select(v => (object)Math.Round((double)v, 1)).ToList()).ToList())), new UTF8Encoding(false));
        public static void Forget() { try { File.Delete(FilePath); } catch { } }
    }

    /// <summary>🧪 조용한 곳 빼기: 소리가 작게 이어지는 곳을 찾는다</summary>
    public static class QuietCut
    {
        /// <summary>0.1초마다의 크기(dB)</summary>
        public static double[] Levels(string ff, string path)
        {
            var l = new List<double>(); var b = new byte[1600]; int n, have = 0;
            using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(ff, $"-hide_banner -nostdin -loglevel error -i \"{path}\" -map 0:a:0 -vn -af aresample=async=1:first_pts=0 -ac 1 -ar 8000 -f s16le pipe:1") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true }))
            {
                Native.AttachToKillJob(p.Handle); var o = p.StandardOutput.BaseStream;
                while ((n = o.Read(b, have, b.Length - have)) > 0) { have += n; if (have < b.Length) continue; double e = 0; for (int i = 0; i < b.Length; i += 2) { double v = BitConverter.ToInt16(b, i) / 32768.0; e += v * v; } l.Add(10 * Math.Log10(e / 800 + 1e-9)); have = 0; }
            }
            return l.ToArray();
        }

        /// <summary>뺄 만한 곳들. 3초 넘게 조용한 곳만, 앞뒤 0.7초는 남긴다. 처음부터 끝까지 크기가 비슷하면 비어 있다</summary>
        public static List<(double a, double b)> Find(double[] db, double min = 3, double pad = 0.7)
        {
            var r = new List<(double, double)>(); if (db.Length < 50) return r; var s = db.OrderBy(x => x).ToArray(); double lo = s[s.Length / 5], hi = s[s.Length * 95 / 100]; if (hi - lo < 9) return r;
            double cut = lo + (hi - lo) * 0.35; int from = -1;
            for (int i = 0; i <= db.Length; i++)
            {
                // 잠깐(0.3초 미만) 튀는 소리 하나로는 끊지 않는다
                bool quiet = i < db.Length && (db[i] < cut || i + 2 < db.Length && i > 0 && db[i - 1] < cut && (db[i + 1] < cut || db[i + 2] < cut) && db[i] < cut + 6);
                if (quiet) { if (from < 0) from = i; continue; }
                if (from >= 0) { double a = from == 0 ? 0 : from * 0.1 + pad, b = i == db.Length ? i * 0.1 : i * 0.1 - pad; if ((i - from) * 0.1 >= min && b - a >= 1) r.Add((a, b)); from = -1; }
            }
            return r;
        }

        /// <summary>구간들에서 cuts 를 뺀다 (이미 뺀 곳은 그대로). 남는 것이 1초도 안 되면 원래대로 돌려준다</summary>
        public static List<(double a, double b, bool keep)> Subtract(List<(double a, double b, bool keep)> segs, List<(double a, double b)> cuts)
        {
            var r = new List<(double a, double b, bool keep)>();
            foreach (var s in segs)
            {
                if (!s.keep) { r.Add(s); continue; } double at = s.a;
                foreach (var c in cuts.Where(c => c.b > s.a && c.a < s.b)) { double a = Math.Max(s.a, c.a), b = Math.Min(s.b, c.b); if (b - a < 0.3) continue; if (a - at > 0.05) r.Add((at, a, true)); else a = at; r.Add((a, b, false)); at = b; }
                if (s.b - at > 0.05) r.Add((at, s.b, true)); else if (r.Count > 0) r[r.Count - 1] = (r[r.Count - 1].a, s.b, r[r.Count - 1].keep);
            }
            return r.Where(x => x.keep).Sum(x => x.b - x.a) < 1 ? segs : r;
        }
    }
}
