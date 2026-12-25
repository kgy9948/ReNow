using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using ReplayLite.UI;

namespace ReplayLite.Tests
{
    static partial class Runner
    {
        // 이름 · 번호는 지어낸 것. 파일 모양은 이 PC 의 실제 경기 폴더와 같다 (앞에 길이 4바이트 + JSON, data 는 base64)
        static void Framed(string p, string json) { Directory.CreateDirectory(Path.GetDirectoryName(p)); var b = Encoding.UTF8.GetBytes(json); File.WriteAllBytes(p, BitConverter.GetBytes(b.Length).Concat(b).ToArray()); }

        static void PubgMatch(string demos, string name, DateTime start, int seconds, params (string file, int sec, string who, string victim, string weapon, string cat, string reason)[] ev)
        {
            string d = Path.Combine(demos, name);
            foreach (var e in ev)
                Framed(Path.Combine(d, "events", e.file), MiniJson.Write(MiniJson.O("group", "kill", "time1", e.sec * 1000.0, "data",
                    Convert.ToBase64String(Encoding.UTF8.GetBytes(MiniJson.Write(MiniJson.O("instigatorNetId", "n." + e.who, "instigatorName", e.who, "victimNetId", "n." + e.victim, "victimName", e.victim, "damageCauseClassName", e.weapon, "damageTypeCategory", e.cat, "damageReason", e.reason)))))));
            Framed(Path.Combine(d, "PUBG.replayinfo"), MiniJson.Write(MiniJson.O("Timestamp", (start - RecMarks.Epoch).TotalMilliseconds, "LengthInMS", seconds * 1000.0, "RecordUserId", "0123", "RecordUserNickName", "Me_1")));
            File.SetLastWriteTimeUtc(Path.Combine(d, "PUBG.replayinfo"), start.AddSeconds(seconds));
        }

        static void T_Bookmarks()
        {
            const string gun = "Damage_Gun"; var t0 = new DateTime(2026, 12, 20, 10, 0, 0, DateTimeKind.Utc); var now = t0; RecMarks.UtcNow = () => now;
            string bm = Path.Combine(AppSettings.AppDataDir, "bookmarks.json"); if (File.Exists(bm)) File.Delete(bm); RecMarks.ResetForTest();
            string demos = Path.Combine(Tmp, "Demos2"); Directory.CreateDirectory(demos);
            var s = new AppSettings(); GameDef.Get("pubg").Edit(s, c => c.Path = demos);
            string Clip(string n, int size) { string p = Path.Combine(Tmp, n); File.WriteAllBytes(p, new byte[size]); return p; }
            string Show(IEnumerable<RecMark> m) => string.Join(",", m.Select(x => (x.Knock ? "k" : "") + Math.Round(x.T, 1) + ":" + x.Weapon + (x.Head ? "!" : "")));
            int waits = 0;

            // 60초 녹화 → 40초 멈춤 → 200초 녹화
            var spans = new List<RecSpan> { new RecSpan { Utc = t0, At = 0, Len = 60 }, new RecSpan { Utc = t0.AddSeconds(100), At = 60, Len = 200 } };
            Eq(30.0, RecMarks.At(spans, t0.AddSeconds(30))); Eq(null, RecMarks.At(spans, t0.AddSeconds(80)), "멈춘 동안"); Eq(70.0, RecMarks.At(spans, t0.AddSeconds(110))); Eq(null, RecMarks.At(spans, t0.AddSeconds(301))); Eq(null, RecMarks.At(spans, t0.AddSeconds(-1)));

            PubgMatch(demos, "match.old", t0.AddSeconds(-600), 500, ("kill1", 10, "Me_1", "a", "WeapAK47_C", gun, "None"));
            PubgMatch(demos, "match.one", t0.AddSeconds(-20), 180,
                ("kill1", 50, "[CLAN] Me_1", "a", "WeapHK416_C", gun, "HeadShot"), ("DBNO2", 45, "Me_1", "a", "WeapHK416_C", gun, "ArmShot"), ("kill3", 90, "Me_1", "b", "WeapUMP_C", gun, "None"),
                ("kill4", 140, "Me_1", "c", "PlayerFemale_A_C", "Damage_DBNO", "None"), ("kill5", 55, "Friend", "d", "WeapM24_C", gun, "HeadShot"), ("kill6", 150, "e", "[CLAN] Me_1", "WeapM24_C", gun, "None"), ("kill7", 151, "Me_1", "Me_1", "ProjGrenade_C", "Damage_Explosion_Grenade", "None"),
                ("Etc8", 40, "Me_1", "z", "WeapM24_C", gun, "None"));
            now = t0.AddSeconds(300); string v = Clip("rec_녹화.mp4", 1000);
            Eq(2, RecMarks.Register(s, v, spans), "킬 수 (멈춘 동안의 킬 · 남의 킬 · 자살은 뺌)");
            Eq("30:M416!,80:", Show(RecMarks.For(s, v)));
            s.RecMarks = "all"; Eq("k25:M416,30:M416!,80:", Show(RecMarks.For(s, v))); s.RecMarks = "off"; Eq("", Show(RecMarks.For(s, v))); s.RecMarks = null;

            // 녹화를 먼저 끝내고 경기에서 나온 경우: 폴더가 생긴 뒤 (쓰는 중 3초는 기다림)
            var got = new List<string>(); Action<string, int> on = (p, n) => got.Add(Path.GetFileName(p) + "=" + n); RecMarks.Added += on;
            PubgMatch(demos, "match.two", t0.AddSeconds(200), 400, ("kill1", 20, "Me_1", "a", "WeapMk47Mutant_C", gun, "None"), ("kill2", 300, "Me_1", "b", "WeapAK47_C", gun, "None"));
            now = t0.AddSeconds(601); RecMarks.TickNow(() => s); Eq("", string.Join(",", got), "쓰는 중"); now = t0.AddSeconds(604); RecMarks.TickNow(() => s); Eq("rec_녹화.mp4=3", string.Join(",", got)); RecMarks.TickNow(() => s); Eq(1, got.Count, "한 번만");
            Eq("30:M416!,80:,180:Mk47 Mutant", Show(RecMarks.For(s, v)), "녹화 뒤의 킬은 뺌");
            RecMarks.Added -= on; waits++;

            // 다시 켜도 · 이름을 바꿔도 · 옮겨도 그대로
            RecMarks.ResetForTest(); string sub = Path.Combine(Tmp, "moved"); Directory.CreateDirectory(sub); string v2 = Path.Combine(sub, "x.mp4"); File.Move(v, v2);
            Eq("30:M416!,80:,180:Mk47 Mutant", Show(RecMarks.For(s, v2))); Eq(3, RecMarks.Kills(s, new FileInfo(v2))); Eq(0, RecMarks.Kills(s, new FileInfo(Clip("other.mp4", 7))));
            Eq(false, File.ReadAllText(bm).Contains("Me_1") || File.ReadAllText(bm).Contains("Friend"), "이름을 저장하지 않음");

            // 깨진 경기 폴더가 있어도 나머지는 됨 · 폴더가 없으면 조용히
            Directory.CreateDirectory(Path.Combine(demos, "match.bad")); File.WriteAllText(Path.Combine(demos, "match.bad", "PUBG.replayinfo"), "xx"); File.SetLastWriteTimeUtc(Path.Combine(demos, "match.bad", "PUBG.replayinfo"), t0.AddSeconds(10));
            Eq(2, RecMarks.Register(s, Clip("again.mp4", 1001), spans.Take(1).Concat(new[] { new RecSpan { Utc = t0.AddSeconds(100), At = 60, Len = 90 } }).ToList())); GameDef.Get("pubg").Edit(s, c => c.Path = Path.Combine(Tmp, "none")); Eq(0, PubgReplay.Matches(Path.Combine(Tmp, "none"), t0, now).Count);
            RecMarks.UtcNow = () => DateTime.UtcNow; RecMarks.ResetForTest();

            Eq("M416|AKM|Kar98k|수류탄||Vector|G36C", string.Join("|", PubgReplay.Weapon("WeapHK416_C", gun), PubgReplay.Weapon("WeapAK47_C", gun), PubgReplay.Weapon("WeapKar98k_C", gun), PubgReplay.Weapon("ProjGrenade_C", "Damage_Explosion_Grenade"), PubgReplay.Weapon("PlayerMale_A_C", "Damage_DBNO"), PubgReplay.Weapon("/Game/x.WeapVector_C", gun), PubgReplay.Weapon("WeapG36C_C", gun)));
            string K(double[] at, double dur) => string.Join(" ", ClipEditor.KeepAround(at, 10, 5, dur).Select(x => (x.keep ? "+" : "-") + x.a + "~" + x.b));
            Eq("-0~20 +20~50 -50~90 +90~105 -105~200", K(new[] { 30.0, 45, 100 }, 200), "겹치면 하나로"); Eq("+0~8 -8~100", K(new[] { 3.0 }, 100)); Eq("-0~88 +88~100", K(new[] { 98.0 }, 100)); Eq("+0~100", K(new double[0], 100));
            Eq("59:59|1:00:05", ClipLibrary.Clock(3599) + "|" + ClipLibrary.Clock(3605));
        }

        /// <summary>녹화 구간 기록: 시작 전 GOP · 일시정지 · 인코더 다시 시작</summary>
        static void T_RecSpans()
        {
            long ms = 0; var t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc); RecMarks.UtcNow = () => t0.AddMilliseconds(ms);
            var b = new ReplayBuffer(() => ms); b.BeginSession();
            byte[] Pk(int pid, bool start, bool key, byte[] body) { var p = new byte[188]; for (int i = 0; i < 188; i++) p[i] = 0xFF; p[0] = 0x47; p[1] = (byte)((start ? 0x40 : 0) | pid >> 8); p[2] = (byte)pid; int o = 4; if (key) { p[3] = 0x30; p[4] = 1; p[5] = 0x40; o = 6; } else p[3] = 0x10; Buffer.BlockCopy(body, 0, p, o, body.Length); return p; }
            var pat = Pk(0, true, false, new byte[] { 0, 0, 0xB0, 13, 0, 1, 0xC1, 0, 0, 0, 1, 0xF0, 0x00, 0, 0, 0, 0 }); var pmt = Pk(0x1000, true, false, new byte[] { 0, 2, 0xB0, 18, 0, 1, 0xC1, 0, 0, 0xE1, 0, 0xF0, 0, 0x1B, 0xE1, 0, 0xF0, 0, 0, 0, 0, 0 });
            void Feed(byte[] p) => b.Write(p, 0, p.Length); void Run(int sec) { for (int i = 0; i < sec * 10; i++) { if (ms % 2000 == 0) { Feed(pat); Feed(pmt); Feed(Pk(0x100, true, true, new byte[] { 0, 0, 1, 0xE0 })); } else Feed(Pk(0x100, true, false, new byte[] { 0, 0, 1, 0xE0 })); ms += 100; } }
            Run(5); b.RecReset(); b.RecBegin(() => new MemoryStream()); Run(6); b.RecEnd(); double one = b.RecSeconds; Run(9); b.RecBegin(() => new MemoryStream(), false); Run(10); b.RecEnd();
            var sp = b.RecSpans; Eq(2, sp.Count);
            Eq(4.0, Math.Round((sp[0].Utc - t0).TotalSeconds, 1), "누르기 전 키프레임부터"); Eq(0.0, sp[0].At); Eq(Math.Round(one, 2), Math.Round(sp[0].Len, 2));
            Eq(20.0, Math.Round((sp[1].Utc - t0).TotalSeconds, 1), "다시 시작 뒤 키프레임부터"); Eq(Math.Round(one, 2), Math.Round(sp[1].At, 2), "앞 조각 뒤에 이어짐"); Eq(Math.Round(b.RecSeconds, 2), Math.Round(sp[1].At + sp[1].Len, 2), "끝 = 파일 길이");
            b.RecReset(); Eq(0, b.RecSpans.Count); RecMarks.UtcNow = () => DateTime.UtcNow;
        }

        /// <summary>실제 ffmpeg 로 시계가 찍힌 영상을 녹화해 책갈피 자리의 화면을 뽑는다: REAL_FFMPEG=ffmpeg 경로 (약 30초)</summary>
        static void T_RealRecord()
        {
            string ff = Environment.GetEnvironmentVariable("REAL_FFMPEG"); if (string.IsNullOrEmpty(ff)) return;
            string dir = Path.Combine(Tmp, "rec"), demos = Path.Combine(Tmp, "Demos3"); Directory.CreateDirectory(dir); Directory.CreateDirectory(demos); RecMarks.ResetForTest();
            var s = new AppSettings { SaveDirectory = dir, FfmpegPath = ff }; GameDef.Get("pubg").Edit(s, c => c.Path = demos);
            var eng = new ReplayEngine(); var rec = new Recorder(eng); eng.Buffer.BeginSession();
            var psi = new System.Diagnostics.ProcessStartInfo(ff, "-hide_banner -loglevel error -re -f lavfi -i testsrc2=s=1280x720:r=30 -re -f lavfi -i sine=440 -vf \"drawtext=fontfile=C\\\\:/Windows/Fonts/consola.ttf:fontsize=120:fontcolor=white:box=1:boxcolor=black:x=200:y=300:text='%{localtime\\:%H\\\\\\:%M\\\\\\:%S}'\" -c:v libx264 -preset ultrafast -tune zerolatency -g 60 -pix_fmt yuv420p -c:a aac -f mpegts -flush_packets 1 -") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
            using (var p = System.Diagnostics.Process.Start(psi))
            {
                var th = new System.Threading.Thread(() => { var b = new byte[65536]; int n; try { while ((n = p.StandardOutput.BaseStream.Read(b, 0, b.Length)) > 0) eng.Buffer.Write(b, 0, n); } catch { } }) { IsBackground = true }; th.Start();
                var t0 = DateTime.UtcNow; void Until(double x) { while ((DateTime.UtcNow - t0).TotalSeconds < x) System.Threading.Thread.Sleep(20); }
                Until(5); rec.Start(s); Until(12); rec.Pause(); Until(17); rec.Resume(); Until(28);
                var st = new DateTime(t0.Ticks / 10000000 * 10000000, DateTimeKind.Utc);   // 초 단위로 맞춤 → 화면의 시계와 바로 견줄 수 있음
                PubgMatch(demos, "match.real", st, 26, ("kill1", 9, "Me_1", "a", "WeapHK416_C", "Damage_Gun", "HeadShot"), ("kill2", 14, "Me_1", "b", "WeapAK47_C", "Damage_Gun", "None"), ("DBNO3", 22, "Me_1", "c", "WeapUMP_C", "Damage_Gun", "None"), ("kill4", 25, "Me_1", "c", "WeapUMP_C", "Damage_Gun", "None"));
                File.SetLastWriteTimeUtc(Path.Combine(demos, "match.real", "PUBG.replayinfo"), DateTime.UtcNow.AddSeconds(-4));
                var r = rec.StopAsync(s).Result; try { p.Kill(); } catch { }
                Eq(true, r.Ok); Eq(2, r.Marks, "멈춘 동안의 킬은 뺌"); s.RecMarks = "all"; var m = RecMarks.For(s, r.Path);
                Console.WriteLine("    " + r.Path + " " + r.Seconds.ToString("0.00") + "s / 실제 " + ClipLibrary.ProbeDuration(s, r.Path).ToString("0.00"));
                foreach (var x in m) Console.WriteLine("    " + x.T.ToString("0.00") + " " + x.Label);
                foreach (int k in new[] { 9, 22, 25 }) Console.WriteLine("    시계 " + st.AddSeconds(k).ToLocalTime().ToString("HH:mm:ss"));
            }
        }

        /// <summary>이 PC 의 실제 경기 기록 (있을 때만 · 읽기 전용 · 이름은 찍지 않음): REAL_PUBG=1</summary>
        static void T_RealPubg()
        {
            if (Environment.GetEnvironmentVariable("REAL_PUBG") != "1") return;
            var sw = System.Diagnostics.Stopwatch.StartNew(); var all = PubgReplay.Matches(PubgReplay.DefaultDir, DateTime.MinValue, DateTime.UtcNow); int k = 0, d = 0;
            foreach (var m in all) { var x = m.Kills().OrderBy(y => y.utc).ToList(); k += x.Count(y => !y.knock); d += x.Count(y => y.knock); if (x.Count > 0) Console.WriteLine("    " + (int)(m.End - m.Start).TotalSeconds + "s  " + string.Join("  ", x.Select(y => (y.knock ? "기절 " : "킬 ") + (int)(y.utc - m.Start).TotalSeconds + " " + y.weapon + (y.head ? " HS" : "")))); }
            Console.WriteLine($"    경기 {all.Count} · 킬 {k} · 기절 {d} · {sw.ElapsedMilliseconds}ms");
        }
    }
}
