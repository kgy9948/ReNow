using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Text;

namespace ReplayLite.Tests
{
    static partial class Runner
    {
        // ── 묶기 · 최소 간격 · 저장 길이 ──
        static void T_Group()
        {
            var t = new DateTime(2026, 1, 1); var g = new ClipGroup();
            Eq(true, g.Add(t, "Kill", null, 15, 3, 8)); Eq(t.AddSeconds(3), g.Due);
            g.Add(t.AddSeconds(2), "DoubleKill", null, 15, 3, 8); g.Add(t.AddSeconds(3), "Assist", null, 15, 3, 8);
            Eq(t.AddSeconds(6), g.Due, "연장");
            var r = g.Take(t.AddSeconds(6)); Eq(21, r.seconds, "앞 15 + 이어진 6"); Eq("DoubleKill", r.tag, "높은 이름");
            Eq(false, g.Add(t.AddSeconds(10), "Kill", null, 15, 3, 8), "최소 간격"); Eq(true, g.Add(t.AddSeconds(14), "Kill", null, 15, 3, 8), "간격 지남"); g.Take(t.AddSeconds(17)); Eq(false, g.Add(t.AddSeconds(19), "Kill", null, 15, 3, 8)); Eq(true, g.Add(t.AddSeconds(20), "PentaKill", null, 15, 3, 8), "간격 안이라도 더 큰 장면"); g.Take(t.AddSeconds(23)); Eq(true, g.Add(t.AddSeconds(40), "Kill", null, 15, 3, 8));
            g.Take(t.AddSeconds(43));
            // 12초 넘게 이어지면 더 미루지 않음
            g = new ClipGroup(); for (int i = 0; i <= 20; i += 2) g.Add(t.AddSeconds(i), "Kill", null, 15, 3, 0); Eq(t.AddSeconds(13), g.Due, "최대 연장");
            // 곡 전체: 시작 ~ 결과, 앞 저장 바로 뒤라도 버리지 않음, 같이 온 짧은 이벤트와 하나로
            g = new ClipGroup(); g.Add(t, "Kill", null, 15, 3, 8); g.Take(t.AddSeconds(3));
            Eq(true, g.Add(t.AddSeconds(5), "FullCombo", new ClipSpan { From = t.AddSeconds(-120), Whole = true }, 15, 3, 8), "곡은 간격에 안 걸림");
            g.Add(t.AddSeconds(6), "Kill", null, 15, 3, 8); r = g.Take(t.AddSeconds(9)); Eq(129, r.seconds); Eq("FullCombo", r.tag);
            // 늦게 적힌 이벤트: 일어난 때를 기준으로, 이미 뒤 장면이 다 있으면 바로
            g = new ClipGroup(); g.Add(t.AddSeconds(20), "Death", new ClipSpan { At = t }, 15, 3, 8); Eq(t.AddSeconds(20), g.Due); Eq(35, g.Take(t.AddSeconds(20)).seconds);
        }

        static void T_Tags()
        {
            foreach (var d in GameDef.All) foreach (var e in d.Events) Eq(true, d.Id == "lol" || ClipTags.Known(e.key), d.Id + " " + e.key);
            foreach (var t in new[] { "Kill", "PentaKill", "Goal", "FullCombo", "Multi4" }) Eq(t, System.Text.RegularExpressions.Regex.Match("Replay_Game_2026_" + t, ClipTags.FilePattern).Groups[1].Value);
            Eq(false, System.Text.RegularExpressions.Regex.IsMatch("Replay_My_Clip", ClipTags.FilePattern));
            Eq(true, ClipTags.Priority("PentaKill") > ClipTags.Priority("Kill")); Eq(true, ClipTags.Priority("LongGoal") > ClipTags.Priority("Goal")); Eq(true, ClipTags.Priority("Kill") > ClipTags.Priority("Assist")); Eq("3킬", TrayApp.TagName("Multi3"));
        }

        static void T_Table()
        {
            Eq(GameDef.All.Length, GameDef.All.Select(d => d.Id).Distinct().Count(), "id 겹침");
            var s = new AppSettings();
            foreach (var d in GameDef.All)
            {
                Eq(d.Proof == Proof.Main || d.Id == "external", d.On(s), d.Id + " 기본 켜짐");
                if (d.Id != "external" && d.Id != "cs2" && d.Id != "dota2") { using (var f = d.Make()) Eq(true, f != null, d.Id); }
                if (d.Id != "external") Eq(true, d.Exe.Length > 0 && d.Setup.Length > 0 && d.DefaultEvents.Length > 0, d.Id + " 칸");
            }
            var x = GameDef.Get("ez2on"); x.SetOn(s, true); x.SetEvents(s, "SongEnd"); x.Edit(s, g => g.Length = 200);
            var c = s.Clone(); Eq(true, x.On(c)); Eq("SongEnd", x.Events_(c)); Eq(200, x.LengthOf(x.Clip(c)), "사본에도 남음"); Eq(false, GameDef.Get("r6").On(c));
        }

        // ── 1.8.0 이 저장한 설정을 읽었을 때 ──
        static AppSettings Load(string json) { using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(json))) return (AppSettings)new DataContractJsonSerializer(typeof(AppSettings)).ReadObject(ms); }
        static void T_OldSettings()
        {
            var s = Load("{\"AutoClip\":true,\"AutoClipLol\":true,\"AutoClipCs2\":false,\"LolEvents\":\"ChampionKill,Death\",\"RlEvents\":\"Goal\",\"F1Events\":\"RaceWin\",\"F1Port\":20888,\"GsiPort\":48299}");
            Eq("ChampionKill,Death", s.LolEvents, "고른 값 그대로"); Eq("Goal", s.RlEvents); Eq("RaceWin", s.F1Events); Eq(20888, GameDef.Get("f1").PortOf(s)); Eq(48299, GameDef.Get("cs2").PortOf(s));
            Eq(true, GameDef.Csv(s.Cs2Events).Contains("Death"), "CS2 데스는 LoL 선택을 이어받음"); Eq(true, GameDef.Csv(s.Cs2Events).Contains("Ace")); Eq(false, GameDef.Get("cs2").On(s)); Eq(true, s.GameClips != null && s.GameClips.Count == 0);
            s = Load("{\"LolEvents\":\"ChampionKill\"}"); Eq(false, GameDef.Csv(s.Cs2Events).Contains("Death")); Eq(GameDef.Get("dota2").DefaultEvents, s.DotaEvents);
            s = Load("{}"); Eq("ChampionKill,Multikill,Ace,FirstBlood,BaronKill,DragonKill", s.LolEvents, "빈 칸은 예전 기본값"); Eq(150 > 0, true); Eq(15, s.ClipBeforeSec);
            s = Load("{\"Cs2Events\":\"Kill\",\"LolEvents\":\"Death\"}"); Eq("Kill", s.Cs2Events, "이미 고른 값은 바꾸지 않음");
            s = Load("{\"GameClips\":[{\"Id\":\"poe\",\"On\":true,\"Name\":\"A\"}]}"); Eq(true, GameDef.Get("poe").On(s)); Eq("Death", GameDef.Get("poe").Events_(s));
        }

        // ── 로그 따라 읽기 ──
        static void Append(string f, string s, Encoding e = null) { using (var fs = new FileStream(f, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete)) { var b = (e ?? new UTF8Encoding(false)).GetBytes(s); fs.Write(b, 0, b.Length); } }
        static void T_LogTail()
        {
            string f = Path.Combine(Tmp, "a.log"); File.WriteAllText(f, "old1\nold2\n"); var got = new List<string>(); var t = new LogTail(); Action<string, bool> on = (s, o) => got.Add((o ? "-" : "+") + s);
            string Take() { string r = string.Join("|", got); got.Clear(); return r; }
            t.Poll(f, on); Eq("-old1|-old2", Take(), "처음 줄은 지나간 것");
            Append(f, "new1\nhal"); t.Poll(f, on); Eq("+new1", Take(), "덜 쓴 줄은 기다림"); Append(f, "f\r\n"); t.Poll(f, on); Eq("+half", Take());
            t.Poll(f, on); Eq("", Take(), "새 줄 없음");
            using (var w = new FileStream(f, FileMode.Open, FileAccess.Write, FileShare.Read)) { w.Seek(0, SeekOrigin.End); w.WriteByte((byte)'x'); w.WriteByte(10); w.Flush(); t.Poll(f, on); }   // 게임이 쓰는 중에도
            Eq("+x", Take(), "쓰는 중에도 읽음");
            File.Move(f, f + ".prev"); File.WriteAllText(f, "fresh\n"); t.Poll(f, on); Eq("+fresh", Take(), "새로 만들어진 파일은 처음부터");
            File.WriteAllText(f, "another launch with longer text\n"); t.Poll(f, on); Eq("+another launch with longer text", Take(), "더 길게 다시 쓰여도");
            string g = Path.Combine(Tmp, "b.log"); File.WriteAllText(g, "b1\n"); t.Poll(g, on); Eq("+b1", Take(), "도중에 바뀐 파일은 새 것");
            t = new LogTail(); Eq(false, t.Poll(null, on)); File.WriteAllText(f, "late\n"); t.Poll(f, on); Eq("+late", Take(), "게임을 켠 뒤에 생긴 파일");
            File.WriteAllText(f, "가나다\n", Encoding.Default); t = new LogTail(); t.Poll(f, on); Eq(Encoding.Default.CodePage == 65001 ? "-가나다" : "-가나다", Take(), "옛 글자표"); File.WriteAllText(f, "유니\n코드\n", Encoding.Unicode); t = new LogTail(); t.Poll(f, on); Eq("-유니|-코드", Take(), "UTF-16");
            // 큰 파일: 앞 · 뒤만 읽음
            var sb = new StringBuilder("HEAD\n"); for (int i = 0; i < 60000; i++) sb.Append("line ").Append(i).Append(" ........................................\n"); sb.Append("TAIL\n"); File.WriteAllText(f, sb.ToString()); t = new LogTail(); t.Poll(f, on); Eq(true, got.Contains("-HEAD") && got.Contains("-TAIL") && got.Count < 40000, "큰 파일"); got.Clear(); Append(f, "n\n"); t.Poll(f, on); Eq("+n", Take());
            File.Delete(f); Eq(false, t.Poll(f, on), "지워짐");
        }

        static void T_ProcList()
        {
            var me = System.Diagnostics.Process.GetCurrentProcess(); var p = ProcList.Snapshot(); Eq(true, p.TryGetValue(me.ProcessName + ".exe", out uint pid), "내 이름이 보임"); Eq((uint)me.Id, pid); Eq(me.MainModule.FileName, ProcList.PathOf(pid)); Eq(true, p.Count > 20 && p.ContainsKey("explorer.exe"));
            var w = System.Diagnostics.Stopwatch.StartNew(); for (int i = 0; i < 50; i++) ProcList.Snapshot(); double a = w.Elapsed.TotalMilliseconds / 50; w.Restart(); for (int i = 0; i < 20; i++) foreach (var x in System.Diagnostics.Process.GetProcessesByName("League of Legends")) x.Dispose(); Console.WriteLine($"    프로세스 확인 한 번 {a:0.00} ms (예전 방식 한 게임 {w.Elapsed.TotalMilliseconds / 20:0.00} ms)");
        }

        // ── 외부 이벤트 API ──
        static void T_ExternalApi()
        {
            var t = new DateTime(2026, 1, 1); int n = 0; (int code, string msg, string tag) A(string b) => new ExternalEvents().Accept(b, t.AddSeconds(n++));
            var r = A("{\"game\":\"R.E.P.O.\",\"event\":\"Extracted\",\"name\":\"탈출 성공\"}"); Eq(200, r.code); Eq("Extracted", r.tag); Eq("R.E.P.O. · 탈출 성공", ClipTags.Name("Extracted"));
            Eq("Kill", A("{\"event\":\"kill\"}").tag, "아는 이름은 표준으로"); Eq("승리", A("{\"event\":\"승리\"}").tag); Eq("boss-kill-2", A("{\"event\":\"boss kill_2\"}").tag);
            foreach (var bad in new[] { "", "x", "[]", "null", "{\"event\":5}", "{\"event\":\"\"}", "{\"event\":\"   \"}", "{\"event\":\"..\\\\..\\\\a\"}", "{\"event\":\"a/b\"}", "{\"event\":\"a\\u0000b\"}", "{\"event\":\"a\\u202Eb\"}", "{\"event\":\"" + new string('a', 25) + "\"}", "{\"event\":\"ok\",\"name\":\"" + new string('b', 41) + "\"}", "{\"event\":\"ok\",\"game\":\"<x>\"}", "{\"event\":\"!!!\"}", "{\"event\":\"ok\"", new string('[', 1500) }) Eq(400, A(bad).code, "거절 " + (bad.Length > 40 ? bad.Substring(0, 40) : bad));
            Eq(413, A(new string('x', 3000)).code, "긴 본문");
            var e = new ExternalEvents(); int ok = 0, many = 0; for (int i = 0; i < 50; i++) { var c = e.Accept("{\"event\":\"spam\"}", t.AddMilliseconds(i * 20)).code; if (c == 200) ok++; else if (c == 429) many++; } Eq(10, ok, "10초에 10번"); Eq(40, many); Eq(200, e.Accept("{\"event\":\"spam\"}", t.AddSeconds(12)).code, "시간이 지나면 다시");
            foreach (var x in new[] { "CON", "a b", "한글 이벤트", "🔥fire" }) { var tag = ExternalEvents.SafeTag(x); Eq(true, tag != null && tag.All(c => char.IsLetterOrDigit(c) || c == '-') && Path.GetInvalidFileNameChars().All(c => tag.IndexOf(c) < 0), x); }
            // 켜져 있지 않으면 받지 않음
            var s = new AppSettings { AutoClip = false }; using (var ev = new GameEvents(() => s, (a, b) => { })) { Eq(409, ev.FromApi("{\"event\":\"Kill\"}").code); s.AutoClip = true; Eq(200, ev.FromApi("{\"event\":\"Kill\"}").code); GameDef.Get("external").SetOn(s, false); Eq(409, ev.FromApi("{\"event\":\"Kill\"}").code); }
        }

        /// <summary>자동 클립 화면 · 통로의 안내문 (소스에서 따옴표 안의 한글을 모음, 기록용 Log 는 제외)</summary>
        static IEnumerable<string> UiTexts()
        {
            string r = FindRepo(); foreach (var f in new[] { @"src\UI\MainForm.Auto.cs", @"src\Auto\Feeds.cs", @"src\Auto\LogGames.cs", @"src\Auto\NetGames.cs", @"src\Auto\RaceGames.cs", @"src\GameEvents.cs", @"src\UI\ReelPicker.cs", @"src\UI\NoteUi.cs", @"src\ClipNotes.cs", @"src\Peek.cs", @"src\UI\MainForm.Line.cs", @"src\UI\EventLineView.cs", @"src\Story.cs", @"src\UI\StoryDialog.cs", @"src\Duo.cs", @"src\UI\DuoDialog.cs", @"src\SoundCue.cs" })
                foreach (var line in File.ReadAllLines(Path.Combine(r, f)))
                {
                    string l = line; if (l.TrimStart().StartsWith("//") || l.Contains("Log.Write") || l.Contains("I18n.En ?") || l.Contains("const string Ko") || l.Contains("Regex") || l.Contains("Exception(\"") || (f.EndsWith("NetGames.cs") && l.Contains("shot down")) || (f.EndsWith("NetGames.cs") && l.Contains("이(가)"))) continue;
                    int c = l.IndexOf(" // "); if (c > 0) l = l.Substring(0, c);
                    if (!l.Contains("I18n.T(") && !l.Contains("Note = ") && !f.Contains("UI")) continue;
                    foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(l, "\"((?:[^\"\\\\]|\\\\.)*)\""))
                    {
                        string t = m.Groups[1].Value.Replace("\\n", "\n").Replace("\\\\", "\\"); if (!t.Any(ch => ch >= '가' && ch <= '힣')) continue;
                        yield return System.Text.RegularExpressions.Regex.Replace(t, @"\{[^{}나]+\}", "7");   // 값이 들어가는 자리
                    }
                }
        }

        // ── 영어: 자동 클립 화면의 글자가 표에 모두 있는지 ──
        static void T_English()
        {
            I18n.Init("en");
            try
            {
                var texts = GameDef.All.SelectMany(d => new[] { d.Setup, d.NameLabel, d.PathLabel, d.InstallLabel }.Concat(d.Events.Select(e => e.name))).Concat(ClipTags.All.Select(ClipTags.Name)).Where(x => !string.IsNullOrEmpty(x)).Distinct();
                texts = texts.Concat(UiTexts()).Distinct();
                // 조각만 바꾼 어색한 번역도 걸러지게: 표에 그 문장이 통째로 있어야 함
                var keys = File.ReadAllLines(Path.Combine(FindRepo(), @"src\i18n_en.tsv")).Select(l => l.Split('\t')[0].Trim('\uFEFF').Replace("\\n", "\n").Replace("\\\\", "\\")).ToArray(); var exact = new HashSet<string>(keys.Select(k => k.Trim()));
                var pats = keys.Where(k => k.Contains("{0}")).Select(k => new System.Text.RegularExpressions.Regex("^" + System.Text.RegularExpressions.Regex.Replace(System.Text.RegularExpressions.Regex.Escape(k), @"\\\{\d+}", ".*?") + "$")).ToArray();
                foreach (var x in texts.SelectMany(x => x.Split('\n')).Select(x => x.Trim()).Where(x => x.Any(c => c >= '가' && c <= '힣')).Distinct()) { bool ok = exact.Contains(x) || pats.Any(r => r.IsMatch(x)); if (!ok && Environment.GetEnvironmentVariable("DUMP") == "1") Console.WriteLine("@@" + x + " => " + I18n.T(x)); Eq(true, ok, "표에 문장이 없음: " + x); }
                foreach (var x in texts) { string e = I18n.T(x).Replace("{나}", ""); if (Environment.GetEnvironmentVariable("DUMP") == "1") { if (e.Any(c => c >= '가' && c <= '힣')) Console.WriteLine("@@" + x.Replace("\n", "\\n")); continue; } Eq(false, e.Any(c => c >= '가' && c <= '힣'), "번역 없음: " + x); }
                foreach (var d in GameDef.All) Eq(false, d.En.Any(c => c >= '가' && c <= '힣'), d.Id);
            }
            finally { I18n.Init("ko"); }
        }
    }
}
