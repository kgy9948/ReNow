using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace ReplayLite
{
    // 게임이 스스로 남기는 로그 · 기록 파일만 읽는다. 형식의 출처는 tests/samples.md 에 게임별로 적었다.

    /// <summary>마인크래프트 자바판: logs\latest.log 의 [CHAT] 줄 (사망 · 처치 · 발전 과제) + 사용자가 적은 규칙</summary>
    sealed class MinecraftFeed : LogFeed
    {
        string _me; bool _chatSeen; string _lastText; DateTime _lastAt;
        static readonly Regex Chat = new Regex(@"(?:^|\s|:)(?:\[(?:System|Not Secure)\] )?\[CHAT\] (.*)$", RegexOptions.Compiled);
        static readonly Regex User = new Regex(@"Setting user: ([A-Za-z0-9_]{1,16})\s*$", RegexOptions.Compiled);
        // 사망 문구의 핵심 말 (게임의 en_us · ko_kr 문구에서 뽑음)
        const string EnDie = @"(?:was (?:squashed|shot|pricked|squished|roasted|killed|blown up|skewered|fireballed|frozen|struck|smashed|slain|burned|obliterated|speared|impaled|stung|poked|pummeled|doomed)\b.*|walked into (?:a cactus|fire|the danger zone)\b.*|drowned\b.*|died\b.*|blew up|hit the ground too hard\b.*|went off with a bang\b.*|experienced kinetic energy\b.*|froze to death|discovered the floor was lava|went up in flames|suffocated in a wall\b.*|tried to swim in lava\b.*|burned to death|fell (?:out of the world|from a high place|off .+|while climbing|too far and was finished by .+)|didn't want to live in the same world as .+|left the confines of this world\b.*|starved to death\b.*|withered away\b.*)";
        const string EnKill = @"was (?:squashed|shot(?: by a skull from)?|killed|blown up|fireballed|frozen to death|smashed|slain|speared|impaled|stung to death|pummeled|doomed to fall|obliterated)(?: by)? ";
        const string KoDie = @"(?:죽었습니다|당했습니다|짓눌렸습니다|찔렸습니다|버렸습니다|구워졌습니다|익사했습니다|폭사했습니다|곤두박질쳤습니다|맞았습니다|경험했습니다|알아챘습니다|빠졌습니다|휩싸였습니다|질식했습니다|떨어졌습니다|없었습니다|벗어났습니다|말살됐습니다|사그라졌습니다|못했습니다|맞이했습니다)$";
        const string KoKill = @"(?:살해당했습니다|저격당했습니다|짓눌렸습니다|폭사했습니다|맞았습니다|당했습니다|찔렸습니다|찔려 죽었습니다|쏘여 죽었습니다|맞이했습니다|구워졌습니다|얼어 죽었습니다)$";

        protected override string Find()
        {
            var c = new List<string> { Roaming(@".minecraft\logs\latest.log"), Roaming(@".minecraft\logs\blclient\minecraft\latest.log") };
            void Inst(string root, params string[] subs) { if (Directory.Exists(root)) foreach (var d in Directory.GetDirectories(root)) foreach (var s in subs) c.Add(Path.Combine(d, s)); }
            Inst(Roaming(@"PrismLauncher\instances"), @".minecraft\logs\latest.log", @"minecraft\logs\latest.log");
            Inst(Roaming(@"PolyMC\instances"), @".minecraft\logs\latest.log", @"minecraft\logs\latest.log");
            Inst(Home(@"curseforge\minecraft\Instances"), @"logs\latest.log");
            Inst(Roaming(@"ModrinthApp\profiles"), @"logs\latest.log");
            Inst(Roaming(@"ATLauncher\instances"), @"logs\latest.log");
            Inst(Home(@".lunarclient\offline"), @"logs\latest.log");
            return c.Where(File.Exists).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
        }
        protected override string FindIn(string dir) => Exists(Path.Combine(dir, "latest.log"), Path.Combine(dir, "logs", "latest.log"), Path.Combine(dir, ".minecraft", "logs", "latest.log"));

        bool Mine(string n) => C.Me.Length > 0 ? C.IsMe(n) : _me != null && string.Equals(n, _me, StringComparison.OrdinalIgnoreCase);

        public override void Line(string s)
        {
            if (!_chatSeen) { var u = User.Match(s); if (u.Success) { _me = u.Groups[1].Value; return; } }
            var m = Chat.Match(s);
            if (!m.Success) { if (s.IndexOf("[CHAT]", StringComparison.Ordinal) < 0) UserRules(s); return; }
            _chatSeen = true;
            string t = Regex.Replace(m.Groups[1].Value, "§.", "").Trim();
            if (t.Length == 0 || t.Length > 400) return;
            if (t == _lastText && (C.Now - _lastAt).TotalSeconds < 2) return;   // 같은 줄이 두 번 적히는 경우
            _lastText = t; _lastAt = C.Now;
            UserRules(t);
            if (t[0] == '<' || t[0] == '[' || t[0] == '*') return;   // 다른 사람이 채팅으로 흉내 낸 문장
            var names = C.Me.Length > 0 ? C.Me : _me != null ? new[] { _me } : new string[0];
            foreach (var n in names)
            {
                string e = Regex.Escape(n);
                Match a;
                if ((a = Regex.Match(t, "^" + e + @" has (made the advancement|reached the goal|completed the challenge) \[.+\]$")).Success) { Emit(a.Groups[1].Value.StartsWith("completed") ? "Challenge" : "Advancement"); return; }
                if ((a = Regex.Match(t, "^" + e + @"이\(가\) \[.+\] (발전 과제를 달성|목표를 달성|도전을 완료)했습니다$")).Success) { Emit(a.Groups[1].Value.StartsWith("도전") ? "Challenge" : "Advancement"); return; }
                if (Regex.IsMatch(t, "^" + e + " " + EnDie + "$") || Regex.IsMatch(t, "^" + e + @"[이은]\([가는]\) .*" + KoDie)) { Emit("Death"); return; }
                // 처치: 다른 플레이어의 사망 문구에 내가 가해자로 나옴
                if (Regex.IsMatch(t, @"^[A-Za-z0-9_]{1,16} " + EnKill + e + @"(?: (?:using|with) .+)?$") ||
                    Regex.IsMatch(t, @"^[A-Za-z0-9_]{1,16}[이은]\([가는]\) (?:너무 높은 곳에서 떨어진 후, |.+을\(를\) 사용한 )?" + e + @"(?:에게|의|이\(가\)| 때문에) .*" + KoKill)) { Emit("Kill"); return; }
            }
        }

        List<(string find, string tag, string name)> _rules;
        void UserRules(string t)
        {
            if (_rules == null) _rules = ParseRules(C.Set.Rules);
            foreach (var r in _rules)
                if (t.IndexOf(r.find.Replace("{나}", C.Me.FirstOrDefault() ?? _me ?? "{나}").Replace("{me}", C.Me.FirstOrDefault() ?? _me ?? "{me}"), StringComparison.OrdinalIgnoreCase) >= 0)
                { if (Old) return; ClipTags.Label(r.tag, r.name); C.Send?.Invoke(r.tag, null); return; }
        }

        /// <summary>한 줄에 하나: 찾을 문구 => 이벤트 이름</summary>
        public static List<(string, string, string)> ParseRules(string text)
        {
            var l = new List<(string, string, string)>();
            foreach (var raw in (text ?? "").Split('\n'))
            {
                int i = raw.IndexOf("=>", StringComparison.Ordinal); if (i <= 0) continue;
                string f = raw.Substring(0, i).Trim(), n = raw.Substring(i + 2).Trim();
                string tag = ExternalEvents.SafeTag(n);
                if (f.Length >= 2 && f.Length <= 200 && tag != null && l.Count < 50) l.Add((f, ClipTags.Canon(tag) ?? tag, n));
            }
            return l;
        }
    }

    /// <summary>패스 오브 엑자일 1 · 2: logs\Client.txt (카카오: KakaoClient.txt)</summary>
    sealed class PoeFeed : LogFeed
    {
        static readonly Regex Body = new Regex(@"\[INFO Client \d+\] : (.+)$", RegexOptions.Compiled);
        static readonly Regex Die = new Regex(@"^(\S+) (?:has been slain\.|has committed suicide\.?)$|^(\S+) 님이 (?:사망했습니다\.?|스스로 목숨을 끊었습니다\.?)$", RegexOptions.Compiled);
        static readonly Regex Level = new Regex(@"^(\S+) \([^)]*\) is now level (\d+)$|^([^\s(]+)\([^)]*\) 님이 (\d+)레벨이 되었습니다\.?$", RegexOptions.Compiled);
        protected override string Find()
        {
            string d = Beside(0, "logs");
            var c = new List<string>();
            if (d != null) { c.Add(Path.Combine(d, "Client.txt")); c.Add(Path.Combine(d, "KakaoClient.txt")); }
            if (d == null || !c.Any(File.Exists))
                foreach (var g in new[] { "Path of Exile", "Path of Exile 2" }) { string s = InSteam(g + @"\logs\Client.txt"); if (s != null) c.Add(s); c.Add(@"C:\Program Files (x86)\Grinding Gear Games\" + g + @"\logs\Client.txt"); }
            return c.Where(File.Exists).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
        }
        protected override string FindIn(string dir) => Exists(Path.Combine(dir, "Client.txt"), Path.Combine(dir, "KakaoClient.txt"), Path.Combine(dir, "logs", "Client.txt"), Path.Combine(dir, "logs", "KakaoClient.txt"));
        public override void Line(string s)
        {
            var b = Body.Match(s); if (!b.Success) return;   // 채팅은 ': ' 로 시작하지 않는다
            string t = b.Groups[1].Value;
            var m = Die.Match(t);
            if (m.Success) { if (C.IsMe(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value)) Emit("Death"); return; }
            m = Level.Match(t);
            if (m.Success && C.IsMe(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[3].Value)) Emit("LevelUp");
        }
    }

    /// <summary>하스스톤: Logs\...\Power.log 의 승패 (log.config 로 켬)</summary>
    sealed class HearthstoneFeed : LogFeed
    {
        readonly Dictionary<string, string> _names = new Dictionary<string, string>(); string _mine; bool _done, _spectate;
        static readonly Regex Name = new Regex(@"GameState\.DebugPrintGame\(\) - PlayerID=(\d+), PlayerName=(.+?)\s*$", RegexOptions.Compiled);
        static readonly Regex Hand = new Regex(@"zone=HAND zonePos=\d+ cardId=(\S+) player=(\d+)\]|cardId=([^\s\]]+) type=\S+ zone=HAND zonePos=\d+ player=(\d+)\]", RegexOptions.Compiled);
        static readonly Regex Play = new Regex(@"GameState\.DebugPrintPower\(\) - TAG_CHANGE Entity=(.+?) tag=PLAYSTATE value=(WON|LOST|TIED)\s*$", RegexOptions.Compiled);
        protected override string Find()
        {
            var roots = new[] { Beside(0, "Logs"), @"C:\Program Files (x86)\Hearthstone\Logs" };
            foreach (var r in roots) { var p = FindIn(r); if (p != null) return p; }
            return null;
        }
        protected override string FindIn(string dir)
        {
            if (dir == null || !Directory.Exists(dir)) return null;
            var d = new DirectoryInfo(dir).GetDirectories("Hearthstone_*").OrderByDescending(x => x.Name, StringComparer.Ordinal).FirstOrDefault();
            return Exists(d == null ? null : Path.Combine(d.FullName, "Power.log"), Path.Combine(dir, "Power.log"));
        }
        public override void Line(string s)
        {
            if (s.IndexOf("Begin Spectating", StringComparison.Ordinal) >= 0 || s.IndexOf("Start Spectator", StringComparison.Ordinal) >= 0) { _spectate = true; return; }
            if (s.IndexOf("End Spectator", StringComparison.Ordinal) >= 0) { _spectate = false; return; }
            if (s.IndexOf("GameState.", StringComparison.Ordinal) < 0) return;
            if (s.EndsWith("CREATE_GAME", StringComparison.Ordinal)) { _names.Clear(); _mine = null; _done = false; return; }
            Match m;
            if ((m = Name.Match(s)).Success) { _names[m.Groups[1].Value] = m.Groups[2].Value; return; }
            // 상대 손패에는 카드 이름이 적히지 않는다 → 카드가 보이는 손패의 주인이 나
            if (_mine == null && s.IndexOf("zone=HAND", StringComparison.Ordinal) >= 0 && (m = Hand.Match(s)).Success) { _mine = m.Groups[2].Success ? m.Groups[2].Value : m.Groups[4].Value; return; }
            if (_done || _spectate || !(m = Play.Match(s)).Success) return;
            string me = _mine != null && _names.TryGetValue(_mine, out var n) ? n : null, who = m.Groups[1].Value, v = m.Groups[2].Value;
            if (C.Me.Length > 0 && C.IsMe(who.Split('#')[0])) me = who;
            if (me == null || who != me) return;
            _done = true;
            if (v == "WON") Emit("Win"); else if (v == "LOST") Emit("Lose");
        }

        /// <summary>log.config 에 [Power] 기록을 켠다 (다른 칸은 그대로)</summary>
        public static string Install()
        {
            string dir = Local(@"Blizzard\Hearthstone"), f = Path.Combine(dir, "log.config");
            Directory.CreateDirectory(dir);
            IniFile.Set(f, "[Power]", new[] { ("LogLevel", "1"), ("FilePrinting", "True"), ("ConsolePrinting", "False"), ("ScreenPrinting", "False"), ("Verbose", "True") });
            return f;
        }
    }

    /// <summary>매직 더 개더링 아레나: Player.log 의 경기 결과 (Detailed Logs)</summary>
    sealed class MtgaFeed : LogFeed
    {
        string _me; string _last;
        protected override string Find() => Exists(LocalLow(@"Wizards Of The Coast\MTGA\Player.log"));
        public override void Line(string s)
        {
            if (s.IndexOf("DETAILED LOGS: DISABLED", StringComparison.Ordinal) >= 0) { Log.Write("MTGA: Detailed Logs 가 꺼져 있음"); return; }
            var a = Regex.Match(s, "\"screenName\"\\s*:\\s*\"([^\"]+)\""); if (a.Success && s.IndexOf("authenticateResponse", StringComparison.Ordinal) >= 0) { _me = a.Groups[1].Value.Split('#')[0]; return; }
            if (s.IndexOf("MatchGameRoomStateType_MatchCompleted", StringComparison.Ordinal) < 0) return;
            int i = s.IndexOf('{'); if (i < 0) return;
            var info = MiniJson.Get(MiniJson.Parse(s.Substring(i)), "matchGameRoomStateChangedEvent", "gameRoomInfo");
            var res = MiniJson.Get(info, "finalMatchResult"); string id = MiniJson.Str(res, "matchId");
            if (res == null || id == _last) return;
            _last = id;
            string me = C.Me.Length > 0 ? C.Me[0].Split('#')[0] : _me; if (me == null) return;
            var mine = (MiniJson.Arr(MiniJson.Get(info, "gameRoomConfig", "reservedPlayers")) ?? new List<object>()).FirstOrDefault(p => string.Equals((MiniJson.Str(p, "playerName") ?? "").Split('#')[0], me, StringComparison.OrdinalIgnoreCase));
            var match = (MiniJson.Arr(MiniJson.Get(res, "resultList")) ?? new List<object>()).FirstOrDefault(r => MiniJson.Str(r, "scope") == "MatchScope_Match");
            if (mine == null || match == null || MiniJson.Str(match, "result") != "ResultType_WinLoss") return;
            Emit(MiniJson.Num(match, -1, "winningTeamId") == MiniJson.Num(mine, -2, "teamId") ? "Win" : "Lose");
        }
    }

    /// <summary>엘리트 데인저러스: 공식 저널 (한 줄에 JSON 하나, 모두 내 이야기)</summary>
    sealed class EliteFeed : LogFeed
    {
        protected override string Find() => Newest(Home(@"Saved Games\Frontier Developments\Elite Dangerous"), "Journal.*.log");
        protected override string FindIn(string dir) => Newest(dir, "Journal.*.log");
        public override void Line(string s)
        {
            if (s[0] != '{') return;
            switch (MiniJson.Str(MiniJson.Parse(s), "event"))
            {
                case "Died": Emit("Death"); break;
                case "PVPKill": Emit("Kill"); break;
                case "Bounty": Emit("Bounty"); break;
                case "MissionCompleted": Emit("MissionDone"); break;
                case "Promotion": Emit("LevelUp"); break;
            }
        }
    }

    /// <summary>이브 온라인: 게임 로그의 현상금 줄 (NPC 처치)</summary>
    sealed class EveFeed : LogFeed
    {
        static readonly Regex R = new Regex(@"^\[ [\d. :]+ \] \(bounty\) ", RegexOptions.Compiled);
        protected override string Find() => Newest(Docs(@"EVE\logs\Gamelogs"), "*.txt");
        protected override string FindIn(string dir) => Newest(dir, "*.txt");
        public override void Line(string s) { if (R.IsMatch(s)) Emit("Bounty"); }
    }

    /// <summary>워프레임: EE.log (늦게 써질 때가 있어 줄에 적힌 시각으로 구간을 잡음)</summary>
    sealed class WarframeFeed : LogFeed
    {
        DateTime? _zero; string _me; bool _test;
        static readonly Regex T = new Regex(@"^(\d+\.\d+) (.*)$", RegexOptions.Compiled);
        static readonly Regex Utc = new Regex(@"Current time: .*\[UTC: \w{3} (\w{3} +\d+ \d\d:\d\d:\d\d \d{4})\]", RegexOptions.Compiled);
        protected override string Find() => Exists(Local(@"Warframe\EE.log"));
        public override void Line(string s)
        {
            var m = T.Match(s); if (!m.Success) return;
            double sec = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture); string b = m.Groups[2].Value;
            var u = Utc.Match(b);
            if (u.Success)
            {
                if (DateTime.TryParseExact(Regex.Replace(u.Groups[1].Value, " +", " "), "MMM d HH:mm:ss yyyy", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t)) _zero = t.AddSeconds(-sec);
                return;
            }
            var l = Regex.Match(b, @"^Sys \[Info\]: Logged in (\S+)"); if (l.Success) { _me = Strip(l.Groups[1].Value); return; }
            if (b.IndexOf("Loading game rules:", StringComparison.Ordinal) >= 0) { _test = b.Contains("LotusRankUpGameRules"); return; }
            string tag = b.StartsWith("Script [Info]: EndOfMatch.lua: Mission Succeeded", StringComparison.Ordinal) ? (_test ? null : "MissionDone")
                       : b.StartsWith("Script [Info]: EndOfMatch.lua: Mission Failed", StringComparison.Ordinal) ? (_test ? null : "MissionFail") : null;
            if (tag == null)
            {
                var d = Regex.Match(b, @"^Game \[Info\]: (\S+) was killed by "); string me = C.Me.FirstOrDefault() ?? _me;
                if (d.Success && me != null && string.Equals(Strip(d.Groups[1].Value), me, StringComparison.OrdinalIgnoreCase)) tag = "Death";
            }
            if (tag != null) Emit(tag, new ClipSpan { At = _zero?.AddSeconds(sec) });
        }
        static string Strip(string n) => n.TrimEnd().TrimEnd('\uE000', '\uE001', '\uE002', '\uE003', '\uE004');
    }

    /// <summary>폴 가이즈: Player.log 의 라운드 통과 · 탈락 · 우승</summary>
    sealed class FallGuysFeed : LogFeed
    {
        string _id; readonly List<(string round, bool ok)> _ep = new List<(string, bool)>(); bool _in; string _round; bool _said;
        static readonly Regex Boot = new Regex(@"Handling bootstrap for local player FallGuy.*?playerID = (\d+)", RegexOptions.Compiled);
        static readonly Regex Prog = new Regex(@"HandleServerPlayerProgress PlayerId=(\d+) is succeeded=(True|False)", RegexOptions.Compiled);
        protected override string Find() => Exists(LocalLow(@"Mediatonic\FallGuys_client\Player.log"));
        public override void Line(string s)
        {
            Match m;
            if ((m = Boot.Match(s)).Success) { _id = m.Groups[1].Value; _said = false; return; }
            if ((m = Prog.Match(s)).Success) { if (_id != null && m.Groups[1].Value == _id && !_said) { _said = true; Emit(m.Groups[2].Value == "True" ? "Qualified" : "Eliminated"); } return; }
            if (s.Contains("== [CompletedEpisodeDto] ==")) { _in = true; _ep.Clear(); _round = null; return; }
            if (!_in) return;
            if ((m = Regex.Match(s, @"^\s*\[Round \d+\]\s*\((.+?)\)")).Success || (m = Regex.Match(s, @"^\s*\[Round \d+ \| (.+?)\]")).Success) { _round = m.Groups[1].Value; return; }
            if ((m = Regex.Match(s, @"^\s*> Qualified: (True|False)")).Success && _round != null)
            {
                _ep.Add((_round, m.Groups[1].Value == "True")); _round = null;
                // 마지막 라운드(이름에 final)가 '통과'면 우승
                var last = _ep[_ep.Count - 1];
                if (last.ok && last.round.IndexOf("final", StringComparison.OrdinalIgnoreCase) >= 0) { _in = false; Emit("Win", C.Whole()); }
                return;
            }
            if (s.Length > 0 && s[0] != ' ' && s[0] != '>' && s[0] != '[') _in = false;
        }
    }

    /// <summary>리매치: Runtime.log 의 내 골 · 어시스트 기록 (내 기록만 적힘)</summary>
    sealed class RematchFeed : LogFeed
    {
        static readonly Regex R = new Regex(@"LogSCAchievement: New value for Stat (Goals|Assists|Saves|MatchesWon) is \d+ for User ", RegexOptions.Compiled);
        protected override string Find() => Exists(Local(@"Runtime\Saved\Logs\Runtime.log"));
        public override void Line(string s)
        {
            var m = R.Match(s); if (!m.Success) return;
            switch (m.Groups[1].Value) { case "Goals": Emit("Goal"); break; case "Assists": Emit("Assist"); break; case "Saves": Emit("Save"); break; default: Emit("Win"); break; }
        }
    }

    /// <summary>팀 포트리스 2: -condebug 로 남는 console.log 의 킬 줄</summary>
    sealed class Tf2Feed : LogFeed
    {
        protected override string Find() => InSteam(@"Team Fortress 2\tf\console.log");
        public override void Line(string s)
        {
            if (s.IndexOf(" :  ", StringComparison.Ordinal) >= 0) return;   // 채팅
            foreach (var me in C.Me)
            {
                if (s == me + " suicided.") { Emit("Death"); return; }
                bool crit = s.EndsWith(". (crit)", StringComparison.Ordinal);
                if (!crit && !s.EndsWith(".", StringComparison.Ordinal)) continue;
                if (s.StartsWith(me + " killed ", StringComparison.Ordinal) && s.IndexOf(" with ", StringComparison.Ordinal) > 0) { if (crit) C_(crit); else Emit("Kill"); return; }
                int k = s.IndexOf(" killed " + me + " with ", StringComparison.Ordinal); if (k > 0) { Emit("Death"); return; }
            }
        }
        void C_(bool crit) { if (!Old) C.EmitFirst(null, "CritKill", "Kill"); }
    }

    /// <summary>에이지 오브 엠파이어 4: warnings.log 의 패배 줄 (1:1 이면 상대 패배 = 승리)</summary>
    sealed class Aoe4Feed : LogFeed
    {
        readonly HashSet<string> _humans = new HashSet<string>(StringComparer.OrdinalIgnoreCase); bool _done;
        protected override string Find() => Exists(Docs(@"My Games\Age of Empires IV\warnings.log"));
        public override void Line(string s)
        {
            var h = Regex.Match(s, @"GAME -- Human Player: \d+ (.+) \d+ -?\d+ \S+$");
            if (h.Success) { if (_done) { _humans.Clear(); _done = false; } _humans.Add(h.Groups[1].Value); return; }
            var m = Regex.Match(s, @"\]: Player \[(.+)\] killed on game tick \[\d+\] due to \[(.+)\]$"); if (!m.Success || _done) return;
            string who = m.Groups[1].Value, why = m.Groups[2].Value;
            if (why == "unused player") return;
            if (C.IsMe(who)) { _done = true; if (why == "loss") Emit("Lose", C.Whole()); }
            else if (_humans.Count == 2 && _humans.Contains(who) && _humans.Any(C.IsMe)) { _done = true; Emit("Win", C.Whole()); }
        }
    }

    /// <summary>스타워즈: 구 공화국: 공식 전투 기록 (번호는 언어와 상관없음)</summary>
    sealed class SwtorFeed : LogFeed
    {
        string _me;
        protected override string Find() => Newest(Docs(@"Star Wars - The Old Republic\CombatLogs"), "combat_*.txt");
        protected override string FindIn(string dir) => Newest(dir, "combat_*.txt");
        static readonly Regex Head = new Regex(@"^\[[\d:.]+\] \[([^\]]*)\] \[([^\]]*)\] ", RegexOptions.Compiled);
        static string Who(string f) => f.Split('|')[0];
        public override void Line(string s)
        {
            var m = Head.Match(s); if (!m.Success) return;
            string src = Who(m.Groups[1].Value), dst = Who(m.Groups[2].Value); if (dst == "=") dst = src;
            if (s.IndexOf("{836045448953664}", StringComparison.Ordinal) > 0 && src.StartsWith("@") && src.IndexOf('/') < 0) { _me = src; return; }   // AreaEntered 는 내 캐릭터만
            if (_me == null || s.IndexOf("{836045448945493}", StringComparison.Ordinal) < 0) return;   // Death
            if (dst == _me) Emit("Death");
            else if (src == _me) Emit("Kill");
        }
    }

    /// <summary>엘더스크롤 온라인: 공식 /encounterlog</summary>
    sealed class EsoFeed : LogFeed
    {
        string _me; readonly HashSet<string> _boss = new HashSet<string>(); DateTime _death;
        protected override string Find() => Exists(Docs(@"Elder Scrolls Online\live\Logs\Encounter.log"));
        public override void Line(string s)
        {
            var f = Csv.Split(s); if (f.Count < 3) return;
            switch (f[1])
            {
                case "BEGIN_LOG": _me = null; _boss.Clear(); break;
                case "UNIT_ADDED": if (f.Count > 7) { if (f[3] == "PLAYER" && f[4] == "T") _me = f[2]; else if (f[3] == "MONSTER" && f[7] == "T") _boss.Add(f[2]); } break;
                case "UNIT_REMOVED": _boss.Remove(f[2]); break;
                case "COMBAT_EVENT":
                    // actionResult(2) … abilityId(8), 가해자 10칸(9~18), 피해자(19~)
                    if (f.Count < 20) return;
                    string dst = f[19] == "*" ? f[9] : f[19];
                    if ((f[2] == "DIED" || f[2] == "KILLING_BLOW") && dst == _me && _me != null) { if ((C.Now - _death).TotalSeconds > 3) { _death = C.Now; Emit("Death"); } }
                    else if (f[2] == "DIED_XP" && _boss.Remove(dst)) Emit("BossKill");
                    break;
                case "END_TRIAL": if (f.Count > 4 && f[4] == "T") Emit("MissionDone", C.Whole()); break;
            }
        }
    }

    /// <summary>월드 오브 워크래프트: 공식 전투 기록 WoWCombatLog*.txt (전투가 끝난 뒤 한꺼번에 써질 수 있어 줄에 적힌 시각을 씀)</summary>
    sealed class WowFeed : LogFeed
    {
        protected override string Find()
        {
            string d = Beside(0, "Logs"); var p = d == null ? null : Newest(d, "WoWCombatLog*.txt"); if (p != null) return p;
            foreach (var r in new[] { @"C:\Program Files (x86)\World of Warcraft", @"C:\Program Files\World of Warcraft" }) if (Directory.Exists(r)) foreach (var s in Directory.GetDirectories(r, "_*_")) { p = Newest(Path.Combine(s, "Logs"), "WoWCombatLog*.txt"); if (p != null) return p; }
            return null;
        }
        protected override string FindIn(string dir) => Newest(dir, "WoWCombatLog*.txt") ?? Newest(Path.Combine(dir, "Logs"), "WoWCombatLog*.txt");
        static readonly Regex H = new Regex(@"^(\d+)/(\d+)(?:/(\d{4}))? (\d+):(\d+):(\d+)\.(\d+)(?:[+-]\d+)?  ([A-Z_]+),?(.*)$", RegexOptions.Compiled);
        static long Hex(string s) => s.StartsWith("0x") && long.TryParse(s.Substring(2), NumberStyles.HexNumber, null, out long v) ? v : 0;
        static bool Mine(string flags) { long v = Hex(flags); return (v & 0x1) != 0 && (v & 0x400) != 0; }
        public override void Line(string s)
        {
            var m = H.Match(s); if (!m.Success) return;
            string ev = m.Groups[8].Value; if (ev != "UNIT_DIED" && ev != "PARTY_KILL" && ev != "ENCOUNTER_END" && ev != "CHALLENGE_MODE_END") return;
            var f = Csv.Split(m.Groups[9].Value); string tag = null;
            switch (ev)
            {
                case "UNIT_DIED": if (f.Count >= 7 && Mine(f[6]) && f[4].StartsWith("Player-") && !(f.Count >= 9 && f[8] == "1")) tag = "Death"; break;
                case "PARTY_KILL": if (f.Count >= 5 && Mine(f[2]) && f[4].StartsWith("Player-")) tag = "Kill"; break;
                case "ENCOUNTER_END": if (f.Count >= 5 && f[4] == "1") tag = "BossKill"; break;
                case "CHALLENGE_MODE_END": if (f.Count >= 2 && f[1] == "1") tag = "MissionDone"; break;
            }
            if (tag == null) return;
            int G(int i) => int.Parse(m.Groups[i].Value);
            DateTime? at = null;
            try { at = new DateTime(m.Groups[3].Success ? G(3) : C.Now.Year, G(1), G(2), G(4), G(5), G(6), DateTimeKind.Local); } catch (ArgumentOutOfRangeException) { }
            Emit(tag, new ClipSpan { At = at });
        }
    }

    /// <summary>스타 시티즌: Game.log (요즘 빌드는 킬을 적지 않고 사망도 일부만)</summary>
    sealed class StarCitizenFeed : LogFeed
    {
        string _me; DateTime _death;
        protected override string Find() => Exists(Beside(1, "Game.log"), @"C:\Program Files\Roberts Space Industries\StarCitizen\LIVE\Game.log");
        public override void Line(string s)
        {
            var l = Regex.Match(s, @"User Login Success - Handle\[([^\]]+)\]"); if (l.Success) { _me = l.Groups[1].Value; return; }
            string me = C.Me.FirstOrDefault() ?? _me; if (me == null) return;
            var k = Regex.Match(s, @"<Actor Death> CActor::Kill: '([^']+)' \[\d+\].*? killed by '([^']+)' \[\d+\]");
            if (k.Success) { if (k.Groups[1].Value == me) Die(); else if (k.Groups[2].Value == me) Emit("Kill"); return; }
            if (s.Contains("<[ActorState] Dead>") && s.Contains("Actor '" + me + "'")) Die();
        }
        void Die() { if (!Old && (C.Now - _death).TotalSeconds > 5) { _death = C.Now; Emit("Death"); } }
    }

    /// <summary>IL-2 그레이트 배틀: 임무 기록 missionReport*.txt (startup.cfg 의 mission_text_log = 1)</summary>
    sealed class Il2Feed : LogFeed
    {
        readonly HashSet<string> _mine = new HashSet<string>();
        protected override string Find() => Newest(Beside(2, "data"), "missionReport*.txt") ?? Newest(InSteam(@"IL-2 Sturmovik Battle of Stalingrad\data"), "missionReport*.txt");
        protected override string FindIn(string dir) => Newest(dir, "missionReport*.txt");
        static string V(string s, string key) { var m = Regex.Match(s, @"(?:^| )" + key + @":(\S+)"); return m.Success ? m.Groups[1].Value : null; }
        public override void Line(string s)
        {
            switch (V(s, "AType"))
            {
                case "0": _mine.Clear(); break;
                case "10":
                    var n = Regex.Match(s, @" NAME:(.*?) TYPE:");
                    if (V(s, "ISPL") == "1" && n.Success && (C.Me.Length == 0 || C.IsMe(n.Groups[1].Value))) { _mine.Clear(); _mine.Add(V(s, "PLID")); _mine.Add(V(s, "PID")); _mine.Remove(null); _mine.Remove("-1"); }
                    break;
                case "3":
                    string a = V(s, "AID"), t = V(s, "TID");
                    if (_mine.Contains(t)) Emit("Death"); else if (_mine.Contains(a)) Emit("Kill");
                    break;
                case "6": if (_mine.Contains(V(s, "PID"))) Emit("Landing"); break;
            }
        }
    }

    /// <summary>이터널 리턴: Player.log 의 경기 연결 → 로비 복귀 (킬은 적히지 않음)</summary>
    sealed class EternalReturnFeed : LogFeed
    {
        bool _in; bool _result;
        protected override string Find() => Exists(LocalLow(@"NimbleNeuron\Eternal Return\Player.log"));
        public override void Line(string s)
        {
            if (s.Contains("[GameClient:InitTester:")) { _in = false; return; }   // 연습
            if (s.Contains("[GameClient:Init:")) { _in = true; _result = false; return; }
            if (!_in) return;
            if (!_result && s.Contains("[GameResultTeamPlayerSlot:")) { _result = true; Emit("MatchEnd", C.Whole()); return; }
            if (s.Contains("[LOADING][LOBBY]") || s.Contains("[LobbyClient:Start:")) { _in = false; if (!_result) Emit("MatchEnd", C.Whole()); }
        }
    }

    /// <summary>현재 곡 파일(currentsong.txt)이 채워지면 시작, 비면 끝 (YARG · 클론 히어로)</summary>
    sealed class SongFileFeed : Feed
    {
        public override bool Shared => true;
        readonly Func<string[]> _paths; DateTime? _start; bool _init;
        public SongFileFeed(Func<string[]> paths) { _paths = paths; }
        string P => File.Exists(C.Set.Path) ? C.Set.Path : _paths().Where(File.Exists).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
        public override void Tick()
        {
            string p = P; if (p == null) { Connected = false; Note = "기록 폴더를 찾지 못했습니다"; return; }
            Connected = true; Note = "";
            string t; try { using (var fs = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) using (var r = new StreamReader(fs)) t = r.ReadToEnd(); } catch (IOException) { return; }
            State(t.Trim().Length > 0);
        }
        public void State(bool playing)
        {
            if (!_init) { _init = true; if (playing) _start = null; _on = playing; return; }
            if (playing && !_on) _start = C.Now;
            if (!playing && _on && (_start == null || (C.Now - _start.Value).TotalSeconds > 20)) C.Emit("SongEnd", C.Whole(_start));
            if (!playing) _start = null;
            _on = playing;
        }
        bool _on;
        public override string Check() => P == null ? "✗ " + I18n.T("로그 파일을 찾지 못했습니다") : "✓ " + P;
    }

    /// <summary>정해진 문장이 나오면 이벤트로 보는 단순한 로그 게임</summary>
    sealed class RuleFeed : LogFeed
    {
        readonly Func<RuleFeed, string> _find; readonly (Regex re, string tag, bool whole)[] _rules; readonly Regex _arm; bool _armed;
        /// <param name="arm">이 줄이 나온 뒤에만 이벤트를 받고, 한 번 보내면 다시 기다린다 (경기 시작 → 끝)</param>
        public RuleFeed(Func<RuleFeed, string> find, string arm, params (string re, string tag, bool whole)[] rules)
        { _find = find; _arm = arm == null ? null : new Regex(arm); _rules = rules.Select(r => (new Regex(r.re), r.tag, r.whole)).ToArray(); }
        protected override string Find() => _find(this);
        public override void Line(string s)
        {
            if (_arm != null && _arm.IsMatch(s)) { _armed = true; return; }
            if (_arm != null && !_armed) return;
            foreach (var r in _rules) if (r.re.IsMatch(s)) { _armed = false; Emit(r.tag, r.whole ? C.Whole() : null); return; }
        }
        // 폴더 도우미를 표에서 쓰기 위한 통로
        public static string LL(string p) => Exists(LocalLow(p));
        public static string LA(string p) => Exists(Local(p));
        public static string Steam(string p) { var f = InSteam(p); return f != null && File.Exists(f) ? f : null; }
        public string By(int up, string p) => Beside(up, p);
        public static string New(string dir, string pat, bool sub = false) => Newest(dir, pat, sub);
        public static string LLDir(string p) => LocalLow(p);
    }

    // ─────────────────────────────────────────────
    //  새 기록 파일
    // ─────────────────────────────────────────────
    /// <summary>EZ2ON REBOOT : R: 곡이 끝나면 Replay 폴더에 파일이 생긴다. _0 = 최고 기록이 바뀜, _1 = 그 밖의 플레이 (이름과 시각만 봄, 내용은 읽지 않음)</summary>
    sealed class Ez2onFeed : DirFeed
    {
        protected override string Dir() { string d = C.ExePath == null ? null : Path.Combine(Path.GetDirectoryName(C.ExePath), "Replay"); return d != null && Directory.Exists(d) ? d : GameEvents.SteamLibraries().Select(l => Path.Combine(l, @"steamapps\common\EZ2ON REBOOT R\Replay")).FirstOrDefault(Directory.Exists); }
        protected override string Pattern => "*.ezr";
        protected override int SettleMs => 900;   // 한 판에 여러 파일이 0.2초 안에 써진다 → 한 번으로
        public override void Changed(string dir, List<string> names)
        {
            bool best = names.Any(n => n.EndsWith("_0.ezr", StringComparison.OrdinalIgnoreCase));
            C.EmitFirst(C.Whole(), best ? "NewRecord" : null, "SongEnd");
        }
    }

    /// <summary>레인보우 식스 시즈: 라운드가 끝날 때마다 MatchReplay 에 .rec 하나 (내용은 읽지 않음)</summary>
    sealed class SiegeFeed : DirFeed
    {
        protected override string Dir() { string d = C.ExePath == null ? null : Path.Combine(Path.GetDirectoryName(C.ExePath), "MatchReplay"); return d != null && Directory.Exists(d) ? d : GameEvents.SteamLibraries().Select(l => Path.Combine(l, @"steamapps\common\Tom Clancy's Rainbow Six Siege\MatchReplay")).FirstOrDefault(Directory.Exists); }
        protected override string Pattern => "*.rec"; protected override bool Deep => true;
        protected override int SettleMs => 1500;
        public override void Changed(string dir, List<string> names) => C.Emit("RoundEnd", C.Whole());
    }

    /// <summary>배틀그라운드: 경기에서 나오면 Demos 에 경기 폴더가 한꺼번에 생긴다 (킬은 경기 중에 알 수 없음)</summary>
    sealed class PubgFeed : DirFeed
    {
        protected override string Dir() => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"TslGame\Saved\Demos");
        protected override string Pattern => "match.*"; protected override bool Folders => true;
        public override void Changed(string dir, List<string> names) => C.Emit("MatchEnd", C.Whole());
    }

    /// <summary>슬레이 더 스파이어 1 · 2: 한 판이 끝나면 .run 파일 (JSON)</summary>
    sealed class SpireFeed : DirFeed
    {
        readonly bool _two; public SpireFeed(bool two) { _two = two; }
        protected override string Dir() => _two ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"SlayTheSpire2\steam")
            : new[] { C.ExePath == null ? null : Path.Combine(Path.GetDirectoryName(C.ExePath), "runs") }.Concat(GameEvents.SteamLibraries().Select(l => Path.Combine(l, @"steamapps\common\SlayTheSpire\runs"))).FirstOrDefault(d => d != null && Directory.Exists(d));
        protected override string Pattern => "*.run"; protected override bool Deep => true; protected override int SettleMs => 900;
        public override void Changed(string dir, List<string> names) { foreach (var n in names) Run(ReadText(Path.Combine(dir, n))); }
        public void Run(string json)
        {
            var j = MiniJson.Parse(json);
            if (MiniJson.Bool(j, false, "was_abandoned")) return;
            object w = MiniJson.Get(j, _two ? "win" : "victory"); if (!(w is bool win)) return;
            C.Emit(win ? "Win" : "Lose", C.Whole());
        }
    }

    /// <summary>리스크 오브 레인 2: 한 판이 끝나면 RunReports\History 에 xml</summary>
    sealed class Ror2Feed : DirFeed
    {
        protected override string Dir() => new[] { C.ExePath == null ? null : Path.GetDirectoryName(C.ExePath) }.Concat(GameEvents.SteamLibraries().Select(l => Path.Combine(l, @"steamapps\common\Risk of Rain 2"))).Where(d => d != null).Select(d => Path.Combine(d, @"Risk of Rain 2_Data\RunReports\History")).FirstOrDefault(Directory.Exists);
        protected override string Pattern => "*.xml"; protected override int SettleMs => 900;
        public override void Changed(string dir, List<string> names) { foreach (var n in names) Report(ReadText(Path.Combine(dir, n))); }
        public void Report(string xml)
        {
            var m = Regex.Match(xml, "<gameEnding>([^<]+)</gameEnding>"); if (!m.Success) return;
            C.Emit(m.Groups[1].Value == "StandardLoss" ? "Lose" : "Win", C.Whole());
        }
    }

    /// <summary>올드스쿨 룬스케이프: RuneLite 의 Screenshot 기능이 이벤트마다 남기는 그림 파일의 폴더 · 이름</summary>
    sealed class RuneLiteFeed : DirFeed
    {
        protected override string Dir() => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), @".runelite\screenshots");
        protected override string Pattern => "*.png"; protected override bool Deep => true;
        public override void Changed(string dir, List<string> names) { foreach (var n in names) File_(n); }
        public void File_(string rel)
        {
            var p = rel.Split('\\'); if (p.Length < 2) return;
            string f = p[p.Length - 1];
            switch (p[p.Length - 2])
            {
                case "Deaths": if (Regex.IsMatch(f, @"^Death \d{4}-\d\d-\d\d")) C.Emit("Death"); break;   // 친구의 죽음은 'Death 이름 날짜'
                case "PvP Kills": C.Emit("Kill"); break;
                case "Boss Kills": C.Emit("BossKill"); break;
                case "Levels": C.Emit("LevelUp"); break;
                case "Pets": C.Emit("Pet"); break;
                case "Valuable Drops": case "Untradeable Drops": case "Collection Log": C.Emit("Drop"); break;
                case "Quests": C.Emit("Quest"); break;
                case "Combat Achievements": C.Emit("Achievement"); break;
            }
        }
    }

    /// <summary>에테르나: 곡이 끝날 때마다 Save\ReplaysV2 에 파일</summary>
    sealed class EtternaFeed : DirFeed
    {
        protected override string Dir()
        {
            string d = C.ExePath == null ? null : Path.GetDirectoryName(C.ExePath);
            return new[] { d, d == null ? null : Path.GetDirectoryName(d), @"C:\Games\Etterna" }.Where(x => x != null).Select(x => Path.Combine(x, "Save", "ReplaysV2")).FirstOrDefault(Directory.Exists);
        }
        protected override int SettleMs => 900;
        public override void Changed(string dir, List<string> names) => C.Emit("SongEnd", C.Whole());
    }

    /// <summary>발라트로: save.jkr (압축만 된 글자) 의 승리 · 보스 블라인드 · 최고 점수</summary>
    sealed class BalatroFeed : DirFeed
    {
        protected override string Dir() => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Balatro");
        protected override string Pattern => "save.jkr"; protected override bool Deep => true;
        bool _has, _won; string _boss; double _hand, _ante;
        public override void Changed(string dir, List<string> names)
        {
            foreach (var n in names)
                using (var fs = new FileStream(Path.Combine(dir, n), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var z = new DeflateStream(fs, CompressionMode.Decompress)) using (var r = new StreamReader(z, Encoding.UTF8)) State(r.ReadToEnd());
        }
        public void State(string lua)
        {
            string V(string re) { var m = Regex.Match(lua, re); return m.Success ? m.Groups[1].Value : null; }
            bool won = V(@"\[""won""\]=(true|false)") == "true"; string boss = V(@"\[""Boss""\]=""(\w+)""");
            double D(string s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? d : 0;
            double hand = D(V(@"\[""hand""\]=\{[^{}]*\[""amt""\]=([\d.e+]+)")), ante = D(V(@"\[""ante""\]=(\d+)"));
            if (_has && ante >= _ante)
            {
                if (won && !_won) C.Emit("Win");
                else if (boss == "Defeated" && _boss != "Defeated") C.Emit("BossKill");
                else if (hand > _hand && _hand > 0) C.Emit("BestHand");
            }
            _has = true; _won = won; _boss = boss; _hand = hand; _ante = ante;
        }
    }

    /// <summary>스팀 업적: 지금 켜진 스팀 게임의 업적 기록 파일 (게임을 가리지 않음)</summary>
    sealed class SteamAchFeed : Feed
    {
        public override bool Shared => true; public override int Every => 1500;
        int _app; Dictionary<string, int> _seen; string _sig;
        internal static int Running() { try { return Convert.ToInt32(Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "RunningAppID", 0) ?? 0); } catch { return 0; } }
        static string StatsDir() { try { var p = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string; return p == null ? null : Path.Combine(p.Replace('/', '\\'), "appcache", "stats"); } catch { return null; } }
        public override void Tick()
        {
            int app = Running(); string dir = StatsDir(); Connected = app != 0 && dir != null; Note = "";
            if (app == 0 || dir == null) { _app = 0; _seen = null; _sig = null; return; }
            if (app != _app) { _app = app; _seen = null; _sig = null; }
            var files = Directory.Exists(dir) ? Directory.GetFiles(dir, "UserGameStats_*_" + app + ".bin") : new string[0];
            string sig = string.Join("|", files.Select(f => f + File.GetLastWriteTimeUtc(f).Ticks));
            if (sig == _sig && _seen != null) return;
            _sig = sig;
            var now = new Dictionary<string, int>();
            foreach (var f in files) try { foreach (var kv in Unlocks(File.ReadAllBytes(f))) now[Path.GetFileName(f) + "/" + kv.Key] = kv.Value; } catch (Exception ex) { Log.Write("스팀 업적 파일: " + ex.Message); return; }
            Compare(now);
        }
        public void Compare(Dictionary<string, int> now)
        {
            if (_seen != null)
            {
                var add = now.Where(k => k.Value > 0 && !_seen.ContainsKey(k.Key)).ToList();
                if (add.Count > 0 && add.Count < 20) C.Emit("Achievement", new ClipSpan { At = DateTimeOffset.FromUnixTimeSeconds(add.Max(a => a.Value)).LocalDateTime });
            }
            _seen = now;
        }
        /// <summary>이진 KeyValues 에서 AchievementTimes 아래의 (통계 번호/비트 → 달성 시각)</summary>
        public static Dictionary<string, int> Unlocks(byte[] b)
        {
            var r = new Dictionary<string, int>(); int i = 0;
            string Str() { int s = i; while (b[i] != 0) i++; return Encoding.UTF8.GetString(b, s, i++ - s); }
            void Node(string parent, string grand, int depth)
            {
                if (depth > 16) throw new FormatException("너무 깊음");
                while (i < b.Length)
                {
                    byte t = b[i++]; if (t == 8) return;
                    string k = Str();
                    switch (t)
                    {
                        case 0: Node(k, parent, depth + 1); break;
                        case 1: Str(); break;
                        case 2: case 3: case 4: case 6: int v = BitConverter.ToInt32(b, i); i += 4; if (parent == "AchievementTimes") r[grand + "/" + k] = v; break;
                        case 7: case 10: i += 8; break;
                        default: throw new FormatException("모르는 형식 " + t);
                    }
                }
            }
            Node(null, null, 0);
            return r;
        }
        public override string Check() { var d = StatsDir(); return d == null || !Directory.Exists(d) ? "✗ " + I18n.T("Steam 폴더를 찾지 못했습니다") : "✓ " + d; }
    }

    // ── 도우미 ──
    static class Csv
    {
        /// <summary>따옴표를 지키며 쉼표로 나눔</summary>
        public static List<string> Split(string s)
        {
            var l = new List<string>(); var sb = new StringBuilder(); bool q = false;
            foreach (char c in s) { if (c == '"') q = !q; else if (c == ',' && !q) { l.Add(sb.ToString()); sb.Clear(); } else sb.Append(c); }
            l.Add(sb.ToString()); return l;
        }
    }

    static class IniFile
    {
        /// <summary>한 구역의 값만 바꾸거나 더한다 (나머지는 그대로)</summary>
        public static void Set(string f, string sec, IEnumerable<(string key, string val)> want)
        {
            var enc = File.Exists(f) ? Detect(f) : new UTF8Encoding(false);
            var lines = File.Exists(f) ? File.ReadAllLines(f, enc).ToList() : new List<string>();
            int si = lines.FindIndex(l => l.Trim().Equals(sec, StringComparison.OrdinalIgnoreCase));
            if (si < 0) { if (lines.Count > 0 && lines[lines.Count - 1].Trim().Length > 0) lines.Add(""); lines.Add(sec); si = lines.Count - 1; }
            int end = si + 1;
            while (end < lines.Count && !lines[end].TrimStart().StartsWith("[")) end++;
            while (end > si + 1 && lines[end - 1].Trim().Length == 0) end--;
            foreach (var kv in want)
            {
                int k = -1;
                for (int i = si + 1; i < end; i++) if (lines[i].Split('=')[0].Trim().Equals(kv.key, StringComparison.OrdinalIgnoreCase)) { k = i; break; }
                if (k >= 0) lines[k] = kv.key + "=" + kv.val; else { lines.Insert(end, kv.key + "=" + kv.val); end++; }
            }
            File.WriteAllLines(f, lines, enc);
        }
        static Encoding Detect(string f)
        {
            var b = new byte[3]; int n; using (var fs = File.OpenRead(f)) n = fs.Read(b, 0, 3);
            if (n >= 2 && b[0] == 0xFF && b[1] == 0xFE) return Encoding.Unicode;
            return new UTF8Encoding(n >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF);
        }
    }
}
