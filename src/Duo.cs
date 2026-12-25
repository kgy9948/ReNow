using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ReplayLite
{
    /// <summary>제자리 푸리에 변환 (길이는 2의 거듭제곱)</summary>
    static class Fft
    {
        public static void Run(double[] re, double[] im, bool inverse = false)
        {
            int n = re.Length;
            for (int i = 1, j = 0; i < n; i++) { int b = n >> 1; for (; (j & b) != 0; b >>= 1) j ^= b; j ^= b; if (i < j) { double t = re[i]; re[i] = re[j]; re[j] = t; t = im[i]; im[i] = im[j]; im[j] = t; } }
            for (int len = 2; len <= n; len <<= 1)
            {
                int h = len / 2; var (cs, sn) = Table(len); double sg = inverse ? 1 : -1;
                for (int i = 0; i < n; i += len)
                    for (int k = 0; k < h; k++) { double wr = cs[k], wi = sg * sn[k], xr = re[i + k + h] * wr - im[i + k + h] * wi, xi = re[i + k + h] * wi + im[i + k + h] * wr; re[i + k + h] = re[i + k] - xr; im[i + k + h] = im[i + k] - xi; re[i + k] += xr; im[i + k] += xi; }
            }
            if (inverse) for (int i = 0; i < n; i++) { re[i] /= n; im[i] /= n; }
        }
        [ThreadStatic] static Dictionary<int, (double[], double[])> _tab;
        static (double[], double[]) Table(int len) { if (_tab == null) _tab = new Dictionary<int, (double[], double[])>(); if (!_tab.TryGetValue(len, out var t)) { int h = len / 2; var c = new double[h]; var s = new double[h]; for (int i = 0; i < h; i++) { c[i] = Math.Cos(2 * Math.PI * i / len); s[i] = Math.Sin(2 * Math.PI * i / len); } _tab[len] = t = (c, s); } return t; }
        /// <summary>긴 변환을 마친 뒤 표를 돌려준다</summary>
        public static void Free() => _tab = null;
    }

    /// <summary>
    /// 두 시점: 같은 순간을 담은 두 클립(나 · 친구)을 소리로 맞춰 한 화면에 놓는다.
    /// 두 영상의 소리에서 '갑자기 커지는 곳'의 무늬만 뽑아 서로 밀어 보며 가장 잘 맞는 자리를 찾는다 (음량 · 마이크가 달라도 됨). 모두 이 PC 에서.
    /// </summary>
    public static class Duo
    {
        public const int Fps = 100, Bands = 8; const int Rate = 8000, Win = 256; const int MaxSec = 600;
        public enum Sure { None, Maybe, Yes }
        public sealed class Match { /// <summary>친구 영상의 시각 = 내 영상의 시각 + Offset</summary>
            public double Offset, Score; public Sure Sure; }

        static string Inv(double d) => d.ToString("0.####", CultureInfo.InvariantCulture);

        static byte[] Read(string ff, string args, int limit)
        {
            using (var p = Process.Start(new ProcessStartInfo(ff, "-hide_banner -nostdin -loglevel error " + args + " pipe:1") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true }))
            {
                Native.AttachToKillJob(p.Handle); var m = new MemoryStream(); var b = new byte[65536]; int n; var o = p.StandardOutput.BaseStream;
                while ((n = o.Read(b, 0, b.Length)) > 0 && m.Length < limit) m.Write(b, 0, n);
                if (!p.WaitForExit(200)) try { p.Kill(); } catch { }
                return m.ToArray();
            }
        }

        /// <summary>그 시각의 화면 (BGR). 없으면 null</summary>
        public static byte[] Frame(string ff, string path, double t, int w, int h) { int n = w * h * 3; var b = Read(ff, $"-ss {Inv(Math.Max(0, t))} -i \"{path}\" -map 0:v:0 -frames:v 1 -vf \"{ReelScan.Fit(w, h)}\" -pix_fmt bgr24 -f rawvideo", n); return b.Length >= n ? b : null; }

        /// <summary>소리의 무늬: 0.01초마다 여덟 음역이 얼마나 갑자기 커졌는지</summary>
        public static float[][] Pattern(string ff, string path) => Pattern(Read(ff, $"-t {MaxSec} -i \"{path}\" -map 0:a:0 -vn -af aresample=async=1:first_pts=0 -ac 1 -ar {Rate} -f s16le", MaxSec * Rate * 2));
        public static float[][] Pattern(byte[] s16)
        {
            int hop = Rate / Fps, n = Math.Max(0, (s16.Length / 2 - Win) / hop + 1); var r = new float[Bands][]; for (int b = 0; b < Bands; b++) r[b] = new float[n];
            var win = new double[Win]; for (int i = 0; i < Win; i++) win[i] = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / Win); var re = new double[Win]; var im = new double[Win]; var last = new double[Bands];
            // 100 ~ 3800Hz 를 고르게 들리는 폭으로 나눔
            var edge = Enumerable.Range(0, Bands + 1).Select(i => Math.Max(3, (int)Math.Round(100 * Math.Pow(38, i / (double)Bands) / (Rate / (double)Win)))).ToArray(); for (int i = 1; i <= Bands; i++) if (edge[i] <= edge[i - 1]) edge[i] = edge[i - 1] + 1;
            for (int f = 0; f < n; f++)
            {
                for (int i = 0; i < Win; i++) { int o = (f * hop + i) * 2; re[i] = BitConverter.ToInt16(s16, o) / 32768.0 * win[i]; im[i] = 0; }
                Fft.Run(re, im);
                for (int b = 0; b < Bands; b++) { double e = 1e-7; for (int k = edge[b]; k < edge[b + 1] && k < Win / 2; k++) e += re[k] * re[k] + im[k] * im[k]; double l = Math.Log(e); r[b][f] = f == 0 ? 0 : (float)Math.Max(0, l - last[b]); last[b] = l; }
            }
            foreach (var b in r)
            {
                if (n == 0) break; double mean = b.Average(), sd = Math.Sqrt(b.Average(v => (v - mean) * (v - mean))); if (sd < 1e-6) { Array.Clear(b, 0, n); continue; }
                for (int i = 0; i < n; i++) b[i] = (float)Math.Min(6, (b[i] - mean) / sd);
            }
            return r;
        }

        /// <summary>가장 잘 맞는 자리. 겹치는 길이가 3초는 되어야 한다</summary>
        public static Match Align(float[][] a, float[][] b)
        {
            int na = a[0].Length, nb = b[0].Length, min = 3 * Fps; if (na < min || nb < min) return new Match();
            int n = 1; while (n < na + nb) n <<= 1; var sr = new double[n]; var si = new double[n];
            for (int k = 0; k < Bands; k++)
            {
                var ar = new double[n]; var ai = new double[n]; var br = new double[n]; var bi = new double[n]; for (int i = 0; i < na; i++) ar[i] = a[k][i]; for (int i = 0; i < nb; i++) br[i] = b[k][i];
                Fft.Run(ar, ai); Fft.Run(br, bi); for (int i = 0; i < n; i++) { sr[i] += br[i] * ar[i] + bi[i] * ai[i]; si[i] += bi[i] * ar[i] - br[i] * ai[i]; }
            }
            Fft.Run(sr, si, true); Fft.Free();
            // 겹친 부분의 힘으로 나눠 길이가 달라도 견줄 수 있게
            double[] Sum(float[][] x, int len) { var s = new double[len + 1]; for (int i = 0; i < len; i++) { double e = 0; for (int k = 0; k < Bands; k++) e += x[k][i] * x[k][i]; s[i + 1] = s[i] + e; } return s; }
            var ea = Sum(a, na); var eb = Sum(b, nb); int lo = -(na - min), hi = nb - min; var sc = new double[hi - lo + 1]; double mean = 0, sq = 0;
            for (int d = lo; d <= hi; d++)
            {
                int s0 = Math.Max(0, -d), s1 = Math.Min(na, nb - d); double e = Math.Sqrt(Math.Max(1e-9, (ea[s1] - ea[s0]) * (eb[s1 + d] - eb[s0 + d]))), v = sr[(d + n) % n] / e;
                // 조금만 겹치면 우연히 맞기 쉽다 → 짧게 겹친 자리는 조금 깎는다
                v *= Math.Min(1, 0.55 + 0.45 * Math.Sqrt((s1 - s0) / (double)Math.Min(Math.Min(na, nb), 20 * Fps))); sc[d - lo] = v; mean += v; sq += v * v;
            }
            mean /= sc.Length; double sd = Math.Sqrt(Math.Max(1e-12, sq / sc.Length - mean * mean)); int best = 0; for (int i = 1; i < sc.Length; i++) if (sc[i] > sc[best]) best = i;
            double second = 0; for (int i = 0; i < sc.Length; i++) if (Math.Abs(i - best) > Fps / 4 && sc[i] > second) second = sc[i];
            double off = best + lo; if (best > 0 && best < sc.Length - 1) { double l = sc[best - 1], c = sc[best], r = sc[best + 1], q = l - 2 * c + r; if (q < 0) off += Math.Max(-0.5, Math.Min(0.5, 0.5 * (l - r) / q)); }
            double z = (sc[best] - mean) / sd, lead = sc[best] / Math.Max(1e-6, second);
            return new Match { Offset = off / Fps, Score = sc[best], Sure = z > 9 && lead > 1.6 && sc[best] > 0.12 ? Sure.Yes : z > 6 && lead > 1.2 && sc[best] > 0.06 ? Sure.Maybe : Sure.None, };
        }

        /// <summary>둘 다 있는 구간 (내 영상의 시각)</summary>
        public static bool Overlap(double durA, double durB, double off, out double from, out double to) { from = Math.Max(0, -off); to = Math.Min(durA, durB - off); return to - from >= 0.5; }

        /// <param name="layout">0 나란히 · 1 위아래 · 2 친구를 구석에 작게</param>
        /// <param name="sound">0 내 소리 · 1 친구 소리 · 2 둘 다</param>
        public static async Task<string> Make(AppSettings s, string mine, string friend, double off, int layout, int sound, IProgress<double> prog, CancellationToken ct)
        {
            double da = ClipLibrary.ProbeDuration(s, mine), db = ClipLibrary.ProbeDuration(s, friend); if (!Overlap(da, db, off, out double from, out double to)) throw new InvalidOperationException(I18n.T("이 자리에서는 두 영상이 겹치지 않습니다"));
            bool aa = ClipLibrary.AudioTrackCount(s, mine) > 0, ab = ClipLibrary.AudioTrackCount(s, friend) > 0; QuickShare.ProbeSize(s, mine, out double fps); string len = Inv(to - from), rate = fps > 45 ? "60" : "30";
            string V(int i, int w, int h) => $"[{i}:v:0]setpts=PTS-STARTPTS,fps={rate},scale={w}:{h}:force_original_aspect_ratio=decrease:flags=lanczos,pad={w}:{h}:(ow-iw)/2:(oh-ih)/2:black,setsar=1";
            string fc = layout == 2 ? V(0, 1920, 1080) + "[a];" + V(1, 576, 324) + ",pad=iw+6:ih+6:3:3:white[b];[a][b]overlay=W-w-32:32,format=yuv420p[v]"
                      : V(0, 1280, 720) + "[a];" + V(1, 1280, 720) + "[b];[a][b]" + (layout == 1 ? "vstack" : "hstack") + "=inputs=2,format=yuv420p[v]";
            var use = new List<int>(); if (sound != 1 && aa) use.Add(0); if (sound != 0 && ab) use.Add(1); if (use.Count == 0 && (aa || ab)) use.Add(aa ? 0 : 1);
            foreach (int i in use) fc += $";[{i}:a:0]asetpts=PTS-STARTPTS,aresample=48000:async=1:first_pts=0,aformat=channel_layouts=stereo[s{i}]";
            if (use.Count == 2) fc += ";[s0][s1]amix=inputs=2:duration=longest:normalize=0,alimiter=limit=0.95:level=0:latency=1,"; else if (use.Count == 1) fc += $";[s{use[0]}]"; if (use.Count > 0) fc += $"apad,atrim=0:{len}[o]";
            string dst = FileNamer.MakeUnique(Path.GetDirectoryName(mine), Path.GetFileNameWithoutExtension(mine) + "_" + I18n.T("두시점"), "mp4");
            mine = await Task.Run(() => ClipLibrary.Seekable(s, mine)); friend = await Task.Run(() => ClipLibrary.Seekable(s, friend));
            string args = $"-y -ss {Inv(from)} -t {len} -i \"{mine}\" -ss {Inv(from + off)} -t {len} -i \"{friend}\" -filter_complex \"{fc}\" -map \"[v]\" " + (use.Count > 0 ? "-map \"[o]\" -c:a aac -b:a 192k " : "") + ClipLibrary.H264Args(s, 0) + $"-t {len} -movflags +faststart \"{dst}\"";
            if (await ClipLibrary.RunTo(s, args, dst, to - from, prog, ct)) { Log.Write($"두 시점: {to - from:0.0}초 · 어긋남 {off:0.00}초"); return dst; }
            try { File.Delete(dst); } catch { } ct.ThrowIfCancellationRequested(); throw new IOException(I18n.T("만들기 실패 (로그 확인)"));
        }
    }
}
