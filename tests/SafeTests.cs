using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ReplayLite.Tests
{
    /// <summary>저장한 장면을 잃거나 깨뜨리지 않는가 (1.12.2 버그 찾기에서 나온 것들)</summary>
    static partial class Runner
    {
        static string Err(string ff, string file) { using (var p = Process.Start(new ProcessStartInfo(ff, $"-hide_banner -loglevel error -nostdin -i \"{file}\" -map 0 -f null -") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true })) { string e = p.StandardError.ReadToEnd(); p.WaitForExit(); return e.Trim(); } }

        /// <summary>어느 순간에 저장해도 마지막 화면이 반쯤 잘려 있지 않다 (큰 화면 · 높은 비트레이트에서 프레임 하나가 여러 번에 나뉘어 들어올 때)</summary>
        static void T_WholeLastFrame()
        {
            string ff = RealFf("WholeLastFrame"); if (ff == null) return; string dir = Path.Combine(Tmp, "whole"); Directory.CreateDirectory(dir);
            foreach (var codec in new[] { "libx264 -preset ultrafast -bf 2", "libx264 -preset ultrafast -bf 0", "libx265 -preset ultrafast -x265-params log-level=error" })
            {
                string src = Path.Combine(dir, "a.ts"); Encoders.RunCapture(ff, $"-hide_banner -loglevel error -nostdin -y -f lavfi -i \"testsrc2=s=1280x720:r=30,noise=alls=20:allf=t\" -f lavfi -i \"sine=440:sample_rate=48000\" -t 3 -c:v {codec} -g 30 -b:v 40M -c:a aac -max_interleave_delta 500000 -muxdelay 0 -muxpreload 0 -f mpegts \"{src}\"", 60000, out _);
                var ts = File.ReadAllBytes(src); int bad = 0; string first = null; long clock = 0; var buf = new ReplayBuffer(() => clock) { WindowSeconds = 60 }; buf.BeginSession(); int step = 188 * 97, k = 0;
                for (int o = 0; o < ts.Length; o += step)
                {
                    buf.Write(ts, o, Math.Min(step, ts.Length - o)); clock += 3; if (++k % 173 != 0) continue;
                    var snap = buf.TakeSnapshot(1, true); if (snap == null) continue; string f = Path.Combine(dir, "s.ts"); using (var fs = File.Create(f)) snap.WriteTo(fs); string e = Err(ff, f); if (e.Length > 0 && (snap.HasSound || !e.Contains("channel"))) { bad++; first = first ?? e; }
                }
                Eq(0, bad, codec.Split(' ')[0] + " 깨진 저장 (" + k / 173 + "번 가운데) " + first?.Split('\n')[0]);
            }
        }

        /// <summary>같은 순간에 여러 번 저장해도 파일마다 온전하다 (이름을 정한 뒤 다 쓰기 전까지 같은 이름이 또 나가던 문제)</summary>
        static void T_SaveBurst()
        {
            string ff = RealFf("SaveBurst"); if (ff == null) return; string dir = Path.Combine(Tmp, "burst"); Directory.CreateDirectory(dir);
            var s = new AppSettings { SaveDirectory = dir, FfmpegPath = ff, FileNamePattern = "{prefix}" }; var eng = FeedBuffer(ff, 6, 60);
            var all = Enumerable.Range(0, 6).Select(i => eng.SaveAsync(s, i % 2 == 0 ? 0 : 3)).ToArray(); Task.WaitAll(all);
            Eq(6, all.Select(t => t.Result.Path).Distinct().Count(), "파일 여섯 개"); foreach (var t in all) { Eq(true, t.Result.Ok && t.Result.Path.EndsWith(".mp4"), t.Result.Path + " " + t.Result.Message); Eq("", Err(ff, t.Result.Path), Path.GetFileName(t.Result.Path)); }
            Eq(0, Directory.GetFiles(dir, "*.part").Length, "남은 조각 없음");
        }

        static byte[] Ts(string ff, double sec, string size, int hz) { string f = Path.Combine(Tmp, Guid.NewGuid().ToString("N") + ".ts"); Encoders.RunCapture(ff, $"-hide_banner -loglevel error -nostdin -y -f lavfi -i \"testsrc2=s={size}:r=30\" -f lavfi -i \"sine={hz}:sample_rate=48000\" -t {sec.ToString(System.Globalization.CultureInfo.InvariantCulture)} -c:v libx264 -preset ultrafast -bf 2 -g 60 -c:a aac -ac 2 -max_interleave_delta 500000 -muxdelay 0 -muxpreload 0 -f mpegts \"{f}\"", 60000, out _); var b = File.ReadAllBytes(f); File.Delete(f); return b; }
        static double Len(AppSettings s, string f) => ClipLibrary.ProbeDuration(s, f);

        /// <summary>녹화가 다시 시작된 뒤(해상도 · 게임 · 설정이 바뀜) 저장해도 그 앞 장면이 함께 남는다</summary>
        static void T_AcrossRestart()
        {
            string ff = RealFf("AcrossRestart"); if (ff == null) return; string dir = Path.Combine(Tmp, "across"); Directory.CreateDirectory(dir);
            var s = new AppSettings { SaveDirectory = dir, FfmpegPath = ff, FileNamePattern = "{target}_{count}" }; long ms = 0; var eng = new ReplayEngine();
            typeof(ReplayBuffer).GetField("_clock", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).SetValue(eng.Buffer, (Func<long>)(() => ms)); eng.Buffer.WindowSeconds = 30;
            void Feed(byte[] ts, double sec, string fmt, string target) { eng.Buffer.BeginSession(fmt, target, "x"); int n = ts.Length / 188, sent = 0; long t0 = ms; for (int k = 1; k <= 200; k++) { int to = (int)((long)n * k / 200); ms = t0 + (long)(sec * 1000 * k / 200); eng.Buffer.Write(ts, sent * 188, (to - sent) * 188); sent = to; } eng.Buffer.EndSession(); ms += 1500; }
            byte[] a = Ts(ff, 6, "640x360", 440), b = Ts(ff, 4, "320x240", 880);
            // 같은 형식이 두 번: 한 파일로
            Feed(a, 6, "f1", "GameA"); Feed(a, 6, "f1", "GameA"); Eq(true, Math.Abs(eng.Buffer.BufferedSeconds - 12) < 0.3, "보이는 길이 " + eng.Buffer.BufferedSeconds);
            var r = eng.SaveAsync(s).Result; Eq(true, r.Ok && r.Path.EndsWith(".mp4") && r.More.Count == 0, r.Path + " " + r.Message); Eq(true, Math.Abs(Len(s, r.Path) - 12) < 0.4, "이은 길이 " + Len(s, r.Path)); Eq("", Err(ff, r.Path), "이은 파일");
            // 크기가 바뀜: 파일 두 개, 둘 다 온전
            Feed(b, 4, "f2", "GameB"); r = eng.SaveAsync(s).Result; Eq(true, r.Ok, r.Message); Eq(1, r.More.Count, "나뉜 파일"); Eq(true, Path.GetFileName(r.Path).Contains("GameA"), "긴 쪽이 앞 " + r.Path); Eq(true, Path.GetFileName(r.More[0].Path).Contains("GameB"), r.More[0].Path);
            Eq(true, Math.Abs(Len(s, r.Path) - 12) < 0.4 && Math.Abs(Len(s, r.More[0].Path) - 4) < 0.4, "길이 " + Len(s, r.Path) + " " + Len(s, r.More[0].Path)); foreach (var f in new[] { r.Path, r.More[0].Path }) Eq("", Err(ff, f), Path.GetFileName(f));
            Eq(2, eng.HoldAll().Count(h => h.Target == "GameA"), "잡아 두기도 앞 장면까지"); Eq("GameB", eng.Hold().Target);
            // 멈춘 지 오래돼도 마지막 장면은 저장된다 (게임이 꺼진 직후)
            ms += 60000; r = eng.SaveAsync(s, 3).Result; Eq(true, r.Ok && r.Target == "GameB", r.Message);
            // 저장 후 새로 시작: 두 번째는 비어 있고, 새로 1초 넘게 모이면 빈틈 없이
            eng.Buffer.CutMode = true; Eq(true, eng.SaveAsync(s).Result.Ok); Eq(false, eng.SaveAsync(s).Result.Ok, "이미 저장한 곳뿐");
            var buf = new ReplayBuffer(() => ms) { WindowSeconds = 30, CutMode = true }; buf.BeginSession(); int m = a.Length / 188, at = 0; long z = ms; void To(double t) { int to = (int)(m * t / 6); ms = z + (long)(t * 1000); buf.Write(a, at * 188, (to - at) * 188); at = to; }
            for (double t = 0.1; t < 3.45; t += 0.1) To(t); double one = buf.TakeSnapshot().Seconds; Eq(null, buf.TakeSnapshot(), "바로 다시"); for (double t = 3.5; t < 5.7; t += 0.1) To(t); double two = buf.TakeSnapshot().Seconds; Eq(true, one + two >= 5.4 && one + two < 7.8, $"빈틈 없음 {one:0.0} + {two:0.0}");
        }

        /// <summary>고른 폴더에 쓸 수 없으면 다른 폴더에, 모두 안 되면 장면을 붙들어 둔다</summary>
        static void T_SaveElsewhere()
        {
            string ff = RealFf("SaveElsewhere"); if (ff == null) return; string dir = Path.Combine(Tmp, "gone"); Directory.CreateDirectory(dir); string wall = Path.Combine(dir, "file"); File.WriteAllText(wall, "x");
            var s = new AppSettings { SaveDirectory = Path.Combine(wall, "clips"), FfmpegPath = ff, FileNamePattern = "{prefix}_{count}" }; string other = Path.Combine(Brand.PortableDir, "clips"); if (Directory.Exists(other)) Directory.Delete(other, true); if (File.Exists(other)) File.Delete(other);
            var eng = FeedBuffer(ff, 6, 60); var r = eng.SaveAsync(s).Result; Eq(true, r.Ok && r.Warn, r.Message); Eq(true, r.Path.StartsWith(other), r.Path); Eq("", Err(ff, r.Path)); Eq(null, r.Kept);
            foreach (string e in new[] { "ts", "mkv", "mov" }) { s.Extension = e; r = eng.SaveAsync(s).Result; Eq(true, r.Ok && r.Path.EndsWith("." + e), r.Path); Eq("", Err(ff, r.Path), e); } s.Extension = "mp4";
            Directory.Delete(other, true); File.WriteAllText(other, "x");
            r = eng.SaveAsync(s).Result; Eq(false, r.Ok); Eq(1, r.Kept?.Count, "붙들어 둠 " + r.Message); Eq(true, r.Kept[0].Reel.Seconds > 5.5);
            File.Delete(other); s.SaveDirectory = dir; r = eng.SaveReelAsync(s, r.Kept[0], 0, r.Kept[0].Reel.Seconds, false).Result; Eq(true, r.Ok && Len(s, r.Path) > 5.5, "나중에 다시 저장 " + r.Message);
            eng.Buffer.CutMode = true; s.SaveDirectory = Path.Combine(wall, "c"); File.WriteAllText(other, "x"); Eq(false, eng.SaveAsync(s).Result.Ok); s.SaveDirectory = dir; r = eng.SaveAsync(s).Result; Eq(true, r.Ok && Len(s, r.Path) > 5.5, "저장 후 새로 시작: 실패한 장면은 다음 저장에 " + r.Message); File.Delete(other);
        }

        /// <summary>녹화: 도중에 크기가 바뀌면 파일을 나누고, 저장할 곳이 없으면 조각을 지우지 않는다</summary>
        static void T_RecordSafe()
        {
            string ff = RealFf("RecordSafe"); if (ff == null) return; string dir = Path.Combine(Tmp, "recsafe"); Directory.CreateDirectory(dir); Recorder.TempRootForTest = Path.Combine(dir, "tmp"); string wall = Path.Combine(dir, "file"), other = Path.Combine(Brand.PortableDir, "clips"); File.WriteAllText(wall, "x"); if (Directory.Exists(other)) Directory.Delete(other, true);
            try
            {
                var s = new AppSettings { SaveDirectory = Path.Combine(dir, "out"), FfmpegPath = ff, FileNamePattern = "{prefix}_{count}" }; byte[] a = Ts(ff, 6, "640x360", 440), b = Ts(ff, 4, "320x240", 880);
                var eng = new ReplayEngine(); var rec = new Recorder(eng); long ms = 0; typeof(ReplayBuffer).GetField("_clock", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).SetValue(eng.Buffer, (Func<long>)(() => ms));
                void Feed(byte[] ts, double sec, string fmt, double stop = 1) { eng.Buffer.BeginSession(fmt, "G", "x"); int n = ts.Length / 188, sent = 0; long t0 = ms; for (int k = 1; k <= 200 * stop; k++) { int to = (int)((long)n * k / 200); ms = t0 + (long)(sec * 1000 * k / 200); eng.Buffer.Write(ts, sent * 188, (to - sent) * 188); sent = to; } }
                rec.Start(s); Feed(a, 6, "f1"); Feed(a, 6, "f1"); Feed(b, 4, "f2", 0.77); var r = rec.StopAsync(s).Result;
                Eq(true, r.Ok, r.Message); Eq(1, r.More.Count, "나뉜 파일"); Eq(true, Math.Abs(Len(s, r.Path) - 12) < 0.4, "앞 " + Len(s, r.Path)); Eq(true, Math.Abs(Len(s, r.More[0].Path) - 3.08) < 0.3, "뒤 " + Len(s, r.More[0].Path)); foreach (var f in new[] { r.Path, r.More[0].Path }) Eq("", Err(ff, f), Path.GetFileName(f));
                Eq(0, Directory.GetDirectories(Recorder.TempRootForTest).Length, "조각 정리"); Eq(RecState.Off, rec.State);
                // 어디에도 못 씀 → 조각 그대로, 나중에 다시
                s.SaveDirectory = Path.Combine(wall, "c"); File.WriteAllText(other, "x"); eng.Buffer.EndSession(); rec.Start(s); Feed(a, 6, "f1"); r = rec.StopAsync(s).Result; Eq(false, r.Ok); Eq(true, Recorder.Left); Eq(1, Directory.GetFiles(Recorder.TempRootForTest, "seg*.ts", SearchOption.AllDirectories).Length, "조각 남김");
                Eq(0, Recorder.RescueLeftovers(s).Count, "아직 못 씀"); Eq(1, Directory.GetFiles(Recorder.TempRootForTest, "seg*.ts", SearchOption.AllDirectories).Length, "여전히 남김"); Eq(true, Recorder.Left);
                s.SaveDirectory = Path.Combine(dir, "out2"); var got = Recorder.RescueLeftovers(s); Eq(1, got.Count, "살림"); Eq(true, Len(s, got[0]) > 5.5); Eq("", Err(ff, got[0])); Eq(0, Directory.GetDirectories(Recorder.TempRootForTest).Length); Eq(false, Recorder.Left); File.Delete(other);
                // 잇는 동안에도 새 녹화를 시작할 수 있다
                eng.Buffer.EndSession(); rec.Start(s); Feed(a, 6, "f1"); var t = rec.StopAsync(s); eng.Buffer.EndSession(); rec.Start(s); Eq(RecState.On, rec.State); Feed(b, 4, "f2"); var t2 = rec.StopAsync(s); Eq(true, t.Result.Ok && t2.Result.Ok, t.Result.Message + t2.Result.Message); Eq(true, Math.Abs(Len(s, t.Result.Path) - 6) < 0.4 && Math.Abs(Len(s, t2.Result.Path) - 4) < 0.4, Len(s, t.Result.Path) + " " + Len(s, t2.Result.Path)); Eq(RecState.Off, rec.State);
                // 강제로 꺼짐: 반쯤 쓰인 마지막 프레임은 빼고 살린다 (형식이 다른 조각은 따로)
                string dead = Path.Combine(Recorder.TempRootForTest, "20260101_000000_999999"); Directory.CreateDirectory(dead); File.WriteAllBytes(Path.Combine(dead, "seg000.ts"), Cut(a, 0.7)); File.WriteAllBytes(Path.Combine(dead, "seg001.ts"), Cut(b, 0.61)); File.WriteAllText(Path.Combine(dead, "formats.txt"), "seg000.ts\tf1\nseg001.ts\tf2\n");
                got = Recorder.RescueLeftovers(s); Eq(2, got.Count, "두 크기는 두 파일"); foreach (var f in got) Eq("", Err(ff, f), Path.GetFileName(f)); Eq(false, Directory.Exists(dead));
                // 쓰다가 디스크가 가득 참: 오류가 보이고, 그때까지는 온전
                eng.Buffer.RecReset(); eng.Buffer.BeginSession("f1"); eng.Buffer.RecBegin(() => new Full(400000)); int m = a.Length / 188; for (int k = 0; k < m; k += 50) eng.Buffer.Write(a, k * 188, Math.Min(50, m - k) * 188); Eq(true, eng.Buffer.RecError != null, "쓰기 오류가 보임");
                eng.Buffer.RecReset(); eng.Buffer.BeginSession("f1"); eng.Buffer.RecBegin(() => new BufferedStream(new Full(1000), 1 << 20)); eng.Buffer.Write(a, 0, 188 * 900); eng.Buffer.RecEnd(); Eq(true, eng.Buffer.RecError != null, "닫을 때의 오류도");
            }
            finally { Recorder.TempRootForTest = null; if (File.Exists(other)) File.Delete(other); }
        }
        /// <summary>PAT · PMT 로 시작하고 프레임 한가운데에서 끝나는 조각</summary>
        static byte[] Cut(byte[] ts, double part) { int o = 0; while ((ts[o + 1] & 0x1F) != 0 || ts[o + 2] != 0) o += 188; int e = (int)(ts.Length / 188 * part); while ((ts[e * 188 + 1] & 0x5F) != 1 || ts[e * 188 + 2] != 0) e++; var b = new byte[(e + 1) * 188 - o + 77]; Buffer.BlockCopy(ts, o, b, 0, b.Length); return b; }
        sealed class Full : MemoryStream { readonly int _max; public Full(int max) { _max = max; } public override void Write(byte[] b, int o, int n) { if (Length + n > _max) throw new IOException("디스크 공간이 부족합니다"); base.Write(b, o, n); } }

        /// <summary>설정: 녹화와 상관없는 것만 바뀌면 녹화를 끊지 않는다 · 깨진 파일은 앞 사본으로 · 상태를 묻는 명령은 '실행 중' 으로 세지 않는다</summary>
        static void T_SettingsKeep()
        {
            var a = new AppSettings(); string k = a.CaptureKey(); void Same(bool want, Action<AppSettings> f, string what) { var b = a.Clone(); f(b); Eq(want, b.CaptureKey() == k, what); }
            Same(true, s => { s.HotkeyKeys = 5; s.Theme = "x"; s.ReplaySeconds = 90; s.SaveDirectory = "D:\\x"; s.MicVolume = 40; s.LabSlowMo = true; s.PanelKeys = 3; s.SaveCounter = 9; s.Language = "en"; s.Level = UiLevel.Expert; }, "녹화와 상관없음");
            foreach (var x in new Action<AppSettings>[] { s => s.Fps = 30, s => s.Target = TargetKind.Window, s => s.Microphone = !s.Microphone, s => s.Codec = "hevc", s => s.BitrateKbps++, s => s.MultiTrack = !s.MultiTrack, s => s.ResMode = "off", s => s.MicDeviceId = "m", s => s.FfmpegPath = "z", s => { s.Level = UiLevel.Expert; s.ExtraEncoderArgs = "-x"; }, s => s.LayoutOn = !s.LayoutOn, s => s.Preview = !s.Preview, s => s.MaxMemoryMB += 64 }) Same(false, x, "녹화가 달라짐");
            string f = AppSettings.SettingsPath; foreach (var x in new[] { f, f + ".bak" }) File.Delete(x);
            Eq(false, AppSettings.Exists); a.FilePrefix = "one"; a.Save(); a.FilePrefix = "two"; a.Save(); Eq("two", AppSettings.Load().FilePrefix);
            foreach (var bad in new[] { "", "{ \"FilePre", "null", new string('\0', 4000) }) { File.WriteAllText(f, bad); Eq("one", AppSettings.Load().FilePrefix, "깨진 파일 → 앞 사본"); }
            File.Delete(f); Eq(true, AppSettings.Exists); Eq("one", AppSettings.Load().FilePrefix, "사라진 파일"); a.Save(); Eq("two", AppSettings.Load().FilePrefix); File.Delete(f); File.Delete(f + ".bak");
            File.WriteAllText(f, "{\"Codec\":\"av1\",\"Encoder\":\"av1_nvenc\"}"); var o = AppSettings.Load(); Eq("hevc auto", o.Codec + " " + o.Encoder); File.Delete(f); Eq("hevc_amf", Encoders.Resolve("av1_amf", new[] { "h264_amf", "hevc_amf" }, "av1").Id);
            InstanceGuard.Verbs = Commands.Verbs; Eq("True True False False False", string.Join(" ", new[] { "\"C:\\a b\\Rewynd.exe\" status --json", "Rewynd.exe clip save", "\"C:\\clip save\\Rewynd.exe\" --tray", "Rewynd.exe", "\"C:\\x\\Rewynd.exe\"" }.Select(InstanceGuard.IsCommand)));
        }

        /// <summary>휴지통이 있으면 거기로, 없는 자리면 지우지 않는다: NOBIN_DIR=휴지통 없는 폴더 (예: \\\\wsl.localhost\\...)</summary>
        static void T_Bin()
        {
            string f = Path.Combine(Tmp, "Rewynd bin test.mp4"); File.WriteAllText(f, "x"); Bin.Recycle(f, out string where); Eq(false, File.Exists(f)); Eq(true, where != null && where.IndexOf("$Recycle.Bin", StringComparison.OrdinalIgnoreCase) >= 0 && File.Exists(where), "휴지통 안 " + where);
            if (where != null && Path.GetFileName(where).StartsWith("$R")) { File.Delete(where); File.Delete(Path.Combine(Path.GetDirectoryName(where), "$I" + Path.GetFileName(where).Substring(2))); }   // 시험 파일만 치움
            File.WriteAllText(f, "x"); using (File.Open(f, FileMode.Open, FileAccess.Read, FileShare.Read)) { string e = null; try { Bin.Recycle(f); } catch (IOException ex) { e = ex.Message; } Eq(true, e != null && File.Exists(f), "쓰는 중이면 그대로"); } File.Delete(f);
            string no = Environment.GetEnvironmentVariable("NOBIN_DIR"); if (string.IsNullOrEmpty(no)) return; f = Path.Combine(no, "rewynd-nobin.mp4"); File.WriteAllText(f, "x"); bool thrown = false; try { Bin.Recycle(f); } catch (Bin.NoBinException) { thrown = true; } Eq(true, thrown && File.Exists(f), "휴지통 없는 자리"); File.Delete(f);
        }

        /// <summary>하던 편집을 기억한다 · 클립보드가 막혀 있어도 앱이 꺼지지 않는다</summary>
        static void T_EditMemory()
        {
            string f = Path.Combine(Tmp, "edit.mp4"); File.WriteAllText(f, "clip"); Eq(null, EditMemory.Get(f, 20));
            var st = new EditMemory.State { Segs = { (0, 5.25, false), (5.25, 12, true), (12, 20, false) }, Crop = new System.Drawing.Rectangle(10, 20, 640, 360), Vol = new[] { 100, 40 }, Mute = new[] { true, false } }; EditMemory.Set(f, st);
            var g = EditMemory.Get(f, 20); Eq("0-5.25 False 5.25-12 True 12-20 False", string.Join(" ", g.Segs.Select(x => x.a + "-" + x.b + " " + x.keep))); Eq(st.Crop, g.Crop); Eq("100,40 True,False", string.Join(",", g.Vol) + " " + string.Join(",", g.Mute));
            Eq(null, EditMemory.Get(f, 31), "길이가 다른 영상"); EditMemory.Set(f, new EditMemory.State { Segs = { (0, 20, true) } }); Eq(null, EditMemory.Get(f, 20), "처음 상태면 잊음");
            for (int i = 0; i < 70; i++) { string h = Path.Combine(Tmp, "e" + i); File.WriteAllText(h, new string('x', i + 1)); EditMemory.Set(h, st); } Eq(null, EditMemory.Get(Path.Combine(Tmp, "e3"), 20), "오래된 것은 버림"); Eq(true, EditMemory.Get(Path.Combine(Tmp, "e69"), 20) != null);
            File.WriteAllText(Path.Combine(AppSettings.AppDataDir, "edits.json"), "{ 깨"); Eq(null, EditMemory.Get(f, 20)); EditMemory.Set(f, st); Eq(true, EditMemory.Get(f, 20) != null, "깨진 파일 뒤에도");
            var real = Share.SetClipboard; try { Share.SetClipboard = c => { throw new System.Runtime.InteropServices.ExternalException("클립보드 열기 실패"); }; bool io = false; try { Share.CopyFileToClipboard(f); } catch (IOException) { io = true; } Eq(true, io, "앱이 꺼지지 않고 알려 줌"); string got = null; Share.SetClipboard = c => got = c[0]; Share.CopyFileToClipboard(f); Eq(f, got); } finally { Share.SetClipboard = real; }
        }

        /// <summary>클립 5000개: 목록을 읽는 시간 · 저장 공간 정리가 오래된 것부터, 녹화와 방금 것은 빼고</summary>
        static void T_BigLibrary()
        {
            string dir = Path.Combine(Tmp, "big"); var s = new AppSettings { SaveDirectory = dir }; for (int g = 0; g < 10; g++) Directory.CreateDirectory(Path.Combine(dir, "Game " + g)); var t = DateTime.Now.AddDays(-100); var all = new List<string>();
            for (int i = 0; i < 5000; i++) { string f = Path.Combine(dir, "Game " + i % 10, $"Replay_{i:0000}{(i % 50 == 0 ? "_녹화" : i % 7 == 0 ? "_Ace" : "")}.mp4"); File.WriteAllBytes(f, new byte[i % 300 + 1]); File.SetLastWriteTime(f, t.AddMinutes(i * 20)); all.Add(f); }
            for (int i = 0; i < 300; i++) ClipNotes.Set(all[i * 16], "메모 " + i, 1 + i % 5);
            ClipLibrary.Scan(s); var w = Stopwatch.StartNew(); var l = ClipLibrary.Scan(s); long ms = w.ElapsedMilliseconds; Console.WriteLine($"    5000개 목록 {ms}ms"); Eq(5000, l.Count); Eq("Replay_4999.mp4", l[0].Name); Eq(true, ms < 6000, "목록 " + ms + "ms"); Eq(true, l.Count(c => c.Note.Length > 0) >= 290, "메모 " + l.Count(c => c.Note.Length > 0));
            foreach (var f in all) Storage.Remember(f); s.StorageMaxDays = 60; w.Restart(); var plan = Storage.Plan(s, out _, out int n); Console.WriteLine($"    정리 고르기 {w.ElapsedMilliseconds}ms"); Eq(5000, n); Eq(true, plan.Count > 2000 && plan.All(f => (DateTime.Now - f.LastWriteTime).TotalDays > 60 && !f.Name.Contains("_녹화")), "정리 " + plan.Count); File.Delete(Path.Combine(AppSettings.AppDataDir, "saved.txt")); ClipNotes.ResetForTest(); File.Delete(Path.Combine(AppSettings.AppDataDir, "notes.json"));
        }

        /// <summary>영어: 알림 · 저장 결과 · 편집 창의 말에 한글이 남지 않는다</summary>
        static void T_EnglishNotes()
        {
            I18n.Init("en");
            try
            {
                string r = FindRepo(); var seen = new HashSet<string>();
                foreach (var f in new[] { @"src\TrayApp.cs", @"src\Recorder.cs", @"src\ReplayEngine.cs", @"src\SafeSave.cs", @"src\Bin.cs", @"src\Share.cs", @"src\ClipLibrary.cs", @"src\QuickShare.cs", @"src\Extras.cs", @"src\Overlay.cs", @"src\UI\ClipEditor.cs", @"src\UI\ClipsPage.cs" })
                    foreach (var line in File.ReadAllLines(Path.Combine(r, f)))
                    {
                        if (line.TrimStart().StartsWith("//") || line.Contains("Log.Write") || line.Contains("I18n.En ?") || line.Contains("Set(st") || line.Contains("Switch(") || line.Contains("백그라운드에서 녹화 대기") || line.Contains("시간 초과") || line.Contains("Dev") || line.Contains("StartsWith(")) continue;
                        int c = line.IndexOf("// "); string l = c > 0 ? line.Substring(0, c) : line;
                        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(l, "\"((?:[^\"\\\\]|\\\\.)*)\""))
                        {
                            string t = m.Groups[1].Value.Replace("\\n", "\n"); if (t.StartsWith("_") || t.StartsWith(" 를") || t.Contains("_복구_") || !t.Any(ch => ch >= '가' && ch <= '힣')) continue;
                            t = System.Text.RegularExpressions.Regex.Replace(t, @"\{[^{}]*\}", "7"); if (!seen.Add(t)) continue; string e = I18n.T(t); if (e.Any(ch => ch >= '가' && ch <= '힣')) Eq("", e, Path.GetFileName(f) + " [" + t + "]");
                        }
                    }
                Eq(true, seen.Count > 200, "찾은 말 " + seen.Count);
            }
            finally { I18n.Init("ko"); }
        }

        /// <summary>끊긴 조각을 이은 뒤에도 소리와 화면이 맞는가: 조각마다 소리가 화면보다 짧게 끝나도 (틈을 무시하고 이어 트는 재생기에서도)</summary>
        static void T_JoinSync()
        {
            string ff = RealFf("JoinSync"); if (ff == null) return; string dir = Path.Combine(Tmp, "join"); Directory.CreateDirectory(dir); var s = new AppSettings { FfmpegPath = ff };
            string src = Media(ff, "joinsrc", 7, "-c:v libx264 -preset ultrafast -bf 2 -g 60 -keyint_min 60 -max_interleave_delta 500000 -muxdelay 0 -muxpreload 0", "ts"); var ts = File.ReadAllBytes(src); var segs = new List<string>();
            // 마지막 소리 묶음 몇 개를 뺀 조각 셋 (6초 남짓에서 끊김)
            for (int k = 0; k < 3; k++)
            {
                var m = new MemoryStream(); int stop = (int)(ts.Length / 188 * (0.9 + k * 0.02)); while ((ts[stop * 188 + 1] & 0x5F) != 0x41 || ts[stop * 188 + 2] != 0) stop++; int audio = 0; for (int o = 0; o < stop * 188; o += 188) if (((ts[o + 1] & 0x1F) << 8 | ts[o + 2]) == 0x101 && (ts[o + 1] & 0x40) != 0) audio++;
                int a = 0; for (int o = 0; o < stop * 188; o += 188) { bool snd = ((ts[o + 1] & 0x1F) << 8 | ts[o + 2]) == 0x101; if (snd && (ts[o + 1] & 0x40) != 0) a++; if (!snd || a <= audio - 2) m.Write(ts, o, 188); }
                string f = Path.Combine(dir, k + ".ts"); File.WriteAllBytes(f, m.ToArray()); segs.Add(f);
            }
            string dst = Path.Combine(dir, "all.mp4"); Eq(true, SafeSave.Concat(ff, segs, dir, dst, "mp4", false)); Eq("", Err(ff, dst)); var n = Nums(ff, dst); double fps = 30, v0 = FirstVideo(ff, dst);
            var bp = Beeps(Raw(ff, $"-i \"{dst}\" -map 0:a:0 -ac 1 -ar 8000 -f s16le")); Eq(true, bp.Count >= 9, "삐 " + bp.Count); var off = bp.Select(b => { int k = Math.Max(0, Math.Min(n.Count - 1, (int)Math.Round((b - v0) * fps))); int m = n[k] % 60; return m > 30 ? m - 60 : m; }).ToList();
            Console.WriteLine("    소리와 화면 (프레임): " + string.Join(" ", off)); Eq(true, off.Skip(1).All(x => Math.Abs(x) <= 2), "이은 뒤에도 2프레임 안쪽");
        }
    }
}
