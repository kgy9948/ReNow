using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;

namespace ReplayLite.Tests
{
    static partial class Runner
    {
        /// <summary>만든 소리: 영상의 0초부터 5초마다 0.4초 삐. 장치 시계가 빠르거나 느리고, 도중에 빠지고, 잠깐 멎는다</summary>
        sealed class FakeSound : ISoundIn
        {
            readonly double _rate; readonly Func<double> _origin; double _at = VideoClock.Now; long _n; readonly double _born = VideoClock.Now, _dies; readonly bool _mic;
            public static int Made; public string Name => "만든 소리";
            public FakeSound(bool mic, double ppm, Func<double> origin, double dies) { _mic = mic; _rate = 48000 * (1 + ppm / 1e6); _origin = origin; _dies = dies; Made++; }
            public int Read(Action<float[], int, double> sink)
            {
                double now = VideoClock.Now; if (now - _born > _dies) throw new InvalidOperationException("장치가 빠짐"); int total = 0;
                while (true)
                {
                    double t = _at + _n / _rate; if (t + 480 / _rate > now) return total;
                    var b = new float[960]; double o = _origin(); for (int i = 0; i < 480; i++) { double x = t + i / _rate - o; float v = !double.IsNaN(o) && x >= 0 && x % 5 < 0.4 ? (float)(0.6 * Math.Sin(2 * Math.PI * (_mic ? 1500 : 900) * x)) : 0; b[i * 2] = b[i * 2 + 1] = v; }
                    sink(b, 480, t); _n += 480; total += 480;
                }
            }
            public bool SourceChanged() => false; public void Dispose() { }
        }

        /// <summary>소리와 화면이 끝까지 맞는가: 실제 엔진 · 만든 화면과 소리. SYNC_SHIM=화면을 만들어 주는 ffmpeg 대역 (SYNC_SEC 초, 기본 40). 실제 화면 · 소리는 녹화하지 않는다</summary>
        static void T_SoundSync()
        {
            string shim = Environment.GetEnvironmentVariable("SYNC_SHIM"), ff = RealFf("SoundSync"); if (string.IsNullOrEmpty(shim) || ff == null) { Console.WriteLine("    (SYNC_SHIM 없음 → 건너뜀)"); return; }
            double sec = double.TryParse(Environment.GetEnvironmentVariable("SYNC_SEC"), out double q) ? q : 40; string dir = Path.Combine(Tmp, "sync"); Directory.CreateDirectory(dir);
            var s = new AppSettings { FfmpegPath = shim, SaveDirectory = dir, Target = TargetKind.Monitor, Encoder = "libx264", Preset = SpeedPreset.Performance, ZeroCopy = false, DesktopAudio = true, Microphone = true, MultiTrack = true, ReplaySeconds = (int)sec + 60, ResMode = "off", Preview = false, FileNamePattern = "{count}" };
            Environment.SetEnvironmentVariable("SHIM_AUDIO", "0"); Environment.SetEnvironmentVariable("SHIM_PIC", "testsrc2=s=320x180:r=30,drawbox=x=0:y=0:w=100:h=100:color=black:t=fill,drawbox=x=0:y=0:w=100:h=100:color=white:t=fill:enable='lt(mod(t\\,5)\\,0.4)',realtime");
            var real = AudioPipeSource.Open; var eng = new ReplayEngine(); FakeSound.Made = 0;
            Func<double> origin = () => { foreach (var a in RecMixer.LiveSources()) if (a.Clock != null) return a.Clock.Origin; return double.NaN; };
            AudioPipeSource.Open = sp => new FakeSound(sp.IsMic, sp.IsMic ? -300 : 400, origin, sp.IsMic ? 12 : 1e9);
            try
            {
                eng.UpdateProbe(new Encoders.ProbeResult { HasGfxCapture = true, Version = "8", Available = new HashSet<string> { "libx264" } }); eng.Start(s); var w = System.Diagnostics.Stopwatch.StartNew();
                while (eng.State != EngineState.Buffering && w.Elapsed.TotalSeconds < 30) Thread.Sleep(50); Eq(EngineState.Buffering, eng.State, eng.LastError); Thread.Sleep((int)(sec * 1000));
                var r = eng.SaveAsync(s).Result; Eq(true, r.Ok, r.Message); Eq(true, FakeSound.Made > 3, "마이크가 빠졌다 다시 연결됨 " + FakeSound.Made);
                double len = Len(s, r.Path); var fl = Flashes(ff, r.Path).Where(x => x < len - 1).ToList(); Eq(true, fl.Count >= (int)(sec / 5) - 1, "번쩍임 " + fl.Count);
                for (int tr = 0; tr < 3; tr++)
                {
                    var bp = Beeps(Raw(ff, $"-i \"{r.Path}\" -map 0:a:{tr} -af aresample=async=1:first_pts=0 -ac 1 -ar 8000 -f s16le")); var off = fl.Where(x => x > 0.3).Select(x => bp.Count == 0 ? 9 : bp.OrderBy(b => Math.Abs(b - x)).First() - x).ToList();
                    Console.WriteLine($"    트랙 {tr + 1}: " + string.Join(" ", off.Select(x => (x * 1000).ToString("0")))); Eq(true, off.Count > 0 && off.Count(x => Math.Abs(x) > 0.06) <= (tr == 1 ? 0 : (int)(sec / 12)), "소리와 화면의 차이 60ms 안쪽, 트랙 " + (tr + 1));
                }
            }
            finally { eng.Stop(); AudioPipeSource.Open = real; }
        }
        static List<double> Flashes(string ff, string f)
        {
            string o = Encoders.RunCapture(ff, $"-hide_banner -nostdin -i \"{f}\" -map 0:v:0 -fps_mode passthrough -vf crop=32:32:0:0,scale=1:1,format=gray,showinfo -f null -", 120000, out _); var r = new List<double>(); bool was = true;
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(o, @"pts_time:\s*([\d.\-]+).*?mean:\[(\d+)")) { bool on = int.Parse(m.Groups[2].Value) > 200; if (on && !was) r.Add(double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)); was = on; }
            return r;
        }
    }
}
