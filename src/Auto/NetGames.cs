using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace ReplayLite
{
    /// <summary>리그 오브 레전드: 라이브 클라이언트 API (https://127.0.0.1:2999)</summary>
    public sealed class LolFeed : Feed
    {
        public override int Every => 1000;
        double _last = -1; HashSet<string> _me;
        static bool _hook;
        static void HookCert()
        {
            if (_hook) return; _hook = true;
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var prev = ServicePointManager.ServerCertificateValidationCallback;
            // LoL 라이브 클라이언트(127.0.0.1:2999)는 Riot 자체 서명 인증서 → 그 주소에서만 허용
            ServicePointManager.ServerCertificateValidationCallback = (sender, cert, chain, err) =>
            {
                if (err == SslPolicyErrors.None) return true;
                if (sender is HttpWebRequest r && r.RequestUri.IsLoopback && r.RequestUri.Port == 2999) return true;
                return prev != null && prev(sender, cert, chain, err);
            };
        }

        const string Base = "https://127.0.0.1:2999/liveclientdata/";
        public override void Tick()
        {
            HookCert();
            try
            {
                if (_me == null)
                {
                    string n = MiniJson.Parse(HttpFeed.Get(Base + "activeplayername")) as string ?? "";
                    object list = null; try { list = MiniJson.Parse(HttpFeed.Get(Base + "playerlist")); } catch (WebException) { }
                    _me = Names(n, list);
                    Log.Write("LoL 연결");
                }
                var evs = MiniJson.Arr(MiniJson.Get(MiniJson.Parse(HttpFeed.Get(Base + "eventdata")), "Events")) ?? new List<object>();
                Connected = true;
                Events(evs);
            }
            catch (WebException) { Connected = false; }   // 로딩 화면 등
            catch (Exception ex) { Log.Write("LoL API 오류: " + ex.Message); }
        }

        /// <summary>내 이름의 여러 모양 (이름#태그 · 이름만 · 소환사 이름, 스트리머 모드의 챔피언 이름은 한 명일 때만)</summary>
        public static HashSet<string> Names(string active, object players)
        {
            var me = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(active)) return me;   // 관전 · 리플레이
            me.Add(active); int h = active.IndexOf('#'); if (h > 0) me.Add(active.Substring(0, h));
            var l = MiniJson.Arr(players); if (l == null) return me;
            var p = l.FirstOrDefault(x => new[] { "riotId", "summonerName", "riotIdGameName" }.Any(k => me.Contains(MiniJson.Str(x, k) ?? "")));
            if (p == null) return me;
            foreach (var k in new[] { "riotId", "riotIdGameName", "summonerName" }) if (!string.IsNullOrEmpty(MiniJson.Str(p, k))) me.Add(MiniJson.Str(p, k));
            string ch = MiniJson.Str(p, "championName");
            if (!string.IsNullOrEmpty(ch) && l.Count(x => MiniJson.Str(x, "championName") == ch) == 1) me.Add(ch);
            return me;
        }

        public void Events(List<object> evs)
        {
            double max = evs.Count > 0 ? evs.Max(e => MiniJson.Num(e, 0, "EventID")) : 0;
            // 연결 직전까지의 이벤트는 이미 지나간 장면이므로 건너뛴다. 번호가 뒤로 가면 새 판
            if (_last < 0) { _last = max; return; }
            if (max < _last) _last = -1;
            foreach (var ev in evs)
            {
                double id = MiniJson.Num(ev, -1, "EventID"); if (id <= _last) continue;
                _last = id;
                string tag = Tag(ev, _me ?? new HashSet<string>(), GameDef.Csv(C.App.LolEvents));
                if (tag != null) C.Send?.Invoke(tag, null);
            }
        }
        public void SetMe(HashSet<string> me) => _me = me;

        public static string Tag(object ev, HashSet<string> me, HashSet<string> wanted)
        {
            string name = MiniJson.Str(ev, "EventName") ?? "", killer = MiniJson.Str(ev, "KillerName");
            bool Me(string n) => !string.IsNullOrEmpty(n) && me.Contains(n);
            bool stolen = MiniJson.Bool(ev, false, "Stolen") || string.Equals(MiniJson.Str(ev, "Stolen"), "True", StringComparison.OrdinalIgnoreCase);
            string Obj(string t) => !Me(killer) ? null : stolen && wanted.Contains("Steal") ? "Steal" : wanted.Contains(t) ? t : null;
            switch (name)
            {
                case "ChampionKill":
                    if (Me(killer)) return wanted.Contains("ChampionKill") ? "Kill" : null;
                    if (Me(MiniJson.Str(ev, "VictimName"))) return wanted.Contains("Death") ? "Death" : null;
                    return wanted.Contains("Assist") && (MiniJson.Arr(MiniJson.Get(ev, "Assisters")) ?? new List<object>()).Any(a => Me(a as string)) ? "Assist" : null;
                case "Multikill":
                    if (!Me(killer) || !wanted.Contains("Multikill")) return null;
                    int k = (int)MiniJson.Num(ev, 2, "KillStreak");
                    return k >= 5 ? "PentaKill" : k == 4 ? "QuadraKill" : k == 3 ? "TripleKill" : "DoubleKill";
                case "Ace": return Me(MiniJson.Str(ev, "Acer")) && wanted.Contains("Ace") ? "Ace" : null;
                case "FirstBlood": return Me(MiniJson.Str(ev, "Recipient")) && wanted.Contains("FirstBlood") ? "FirstBlood" : null;
                case "DragonKill": case "BaronKill": case "HeraldKill": case "HordeKill": return Obj(name);
                case "TurretKilled": return Me(killer) && wanted.Contains("TurretKilled") ? "TurretKill" : null;
                case "InhibKilled": return Me(killer) && wanted.Contains("InhibKilled") ? "InhibKill" : null;
                case "GameEnd": return MiniJson.Str(ev, "Result") == "Win" && me.Count > 0 && wanted.Contains("Win") ? "Win" : null;
            }
            return null;
        }
        public override string Check() { try { HookCert(); HttpFeed.Get(Base + "gamestats"); return "✓ " + I18n.T("응답이 왔습니다"); } catch (Exception ex) { return "✗ " + I18n.T("응답이 없습니다 (게임 안에서만 연결됩니다)") + ": " + ex.Message; } }
    }

    /// <summary>로켓 리그: Psyonix 공식 Stats API (로컬 WebSocket · TAStatsAPI.ini 로 켬)</summary>
    public sealed class RlFeed : Feed
    {
        public override int Every => 3000;
        string _me, _err; int _team = -1; bool _replay; readonly HashSet<string> _unknown = new HashSet<string>();
        public override void Tick()
        {
            // 문서마다 WebSocket 포트가 다르게 적혀 있다 (WebPort 49124 / Port 49123) → 설정한 포트 먼저, 그다음 둘 다 시도
            foreach (int port in new[] { C.App.RlPort, 49124, 49123 }.Where(p => p > 0).Distinct())
            {
                if (Stop) return;
                try { Ws.Run($"ws://127.0.0.1:{port}", () => Stop, () => { Connected = true; Reset(); Log.Write("Rocket League Stats API 연결: 포트 " + port); }, Message); }
                catch (Exception ex) when (!(ex is ThreadAbortException))
                {
                    string msg = Ws.Err(ex);
                    if (Connected) Log.Write("Rocket League 연결 끊김: " + msg);
                    else if (msg != _err) { _err = msg; Log.Write($"Rocket League Stats API 연결 실패 (포트 {port}): " + msg); }
                }
                Connected = false;
            }
        }
        void Reset() { _me = null; _team = -1; _replay = false; }

        // StatfeedEvent 의 EventName (공개 목록) → 태그
        static readonly Dictionary<string, string> Stat = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "Save", "Save" }, { "EpicSave", "EpicSave" }, { "Demolish", "Demolish" }, { "Demolition", "Demolish" }, { "HatTrick", "HatTrick" }, { "AerialGoal", "AerialGoal" }, { "Shot", "Shot" }, { "ShotOnGoal", "Shot" },
            { "LongGoal", "LongGoal" }, { "BicycleGoal", "BicycleGoal" }, { "BackwardsGoal", "BackwardsGoal" }, { "TurtleGoal", "TurtleGoal" }, { "HoopsSwishGoal", "HoopsGoal" }, { "PoolShot", "PoolShot" }, { "OvertimeGoal", "OvertimeGoal" },
            { "OwnGoal", "OwnGoal" }, { "HighFive", "HighFive" }, { "LowFive", "LowFive" }, { "MVP", "MVP" }, { "Savior", "Savior" }, { "Playmaker", "Playmaker" },
            { "Goal", null }, { "Assist", null }, { "Win", null }, { "Center", null }, { "Clear", null }, { "FirstTouch", null }, { "BicycleHit", null }, { "FlipReset", null },   // GoalScored · MatchEnded 에서 잡거나 저장하지 않는 것
        };

        public void Message(string text)
        {
            var j = MiniJson.Parse(text);
            string ev = MiniJson.Str(j, "Event") ?? MiniJson.Str(j, "event");
            object data = MiniJson.Get(j, "Data") ?? MiniJson.Get(j, "data");
            if (data is string ds && ds.Length > 0 && (ds[0] == '{' || ds[0] == '[')) data = MiniJson.Parse(ds);   // Data 가 JSON 문자열로 오는 경우
            if (ev == null) return;
            if (ev == "GoalReplayStart") { _replay = true; return; }
            if (ev == "GoalReplayEnd" || ev == "RoundStarted" || ev == "CountdownBegin") { _replay = false; return; }
            if (data == null) return;
            bool Me(object p) => p != null && _me != null && string.Equals(MiniJson.Str(p, "Name"), _me, StringComparison.Ordinal) && (_team < 0 || (int)MiniJson.Num(p, 0, "TeamNum") == _team);
            switch (ev)
            {
                case "UpdateState":
                    // 직접 플레이할 때 카메라가 보는 차 = 나 (리플레이 · 관전 화면 전환은 무시)
                    if (MiniJson.Bool(data, false, "Game", "bReplay")) return;
                    string n = MiniJson.Str(data, "Game", "Target", "Name");
                    if (_me == null && !_replay && MiniJson.Bool(data, false, "Game", "bHasTarget") && !string.IsNullOrEmpty(n)) { _me = n; _team = (int)MiniJson.Num(data, 0, "Game", "Target", "TeamNum"); }
                    break;
                case "MatchCreated": case "MatchInitialized": case "MatchDestroyed": Reset(); break;
                case "GoalScored":
                    if (_replay) break;   // 골 장면 다시 보기에서 한 번 더 온다
                    if (Me(MiniJson.Get(data, "Scorer"))) C.Emit("Goal"); else if (Me(MiniJson.Get(data, "Assister"))) C.Emit("Assist");
                    break;
                case "StatfeedEvent":
                {
                    if (_replay || !Me(MiniJson.Get(data, "MainTarget"))) break;
                    string name = (MiniJson.Str(data, "EventName") ?? "").Replace(" ", "");
                    if (Stat.TryGetValue(name, out var tag)) { if (tag != null) C.Emit(tag); }
                    else if (_unknown.Count < 50 && _unknown.Add(name)) Log.Write("Rocket League: 처음 보는 이벤트 이름 " + name);
                    break;
                }
                case "MatchEnded":
                    _replay = false;
                    if (_team >= 0 && _me != null && (int)MiniJson.Num(data, 0, "WinnerTeamNum") == _team) C.Emit("Win");
                    break;
            }
        }
        public override string Check()
        {
            string f = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), @"My Games\Rocket League\TAGame\Config\TAStatsAPI.ini");
            return File.Exists(f) ? "✓ " + I18n.T("설정 파일이 있습니다") + ": " + f : "✗ " + I18n.T("Stats API 설정 파일이 없습니다. 아래 단추로 만드세요");
        }
    }

    /// <summary>워 썬더: http://127.0.0.1:8111/hudmsg 의 전투 기록</summary>
    sealed class WarThunderFeed : HttpFeed
    {
        public override int Every => 700;
        long _last = -1; string _mission; DateTime _missionAt;
        protected override string ProbeUrl => "http://127.0.0.1:8111/mission.json";
        protected override void Poll()
        {
            Note = C.Me.Length == 0 ? "내 이름을 적어야 구분할 수 있습니다" : "";
            Feed_(MiniJson.Parse(Get("http://127.0.0.1:8111/hudmsg?lastEvt=0&lastDmg=" + Math.Max(0, _last))));
            if ((C.Now - _missionAt).TotalSeconds < 3) return;
            _missionAt = C.Now; Mission(MiniJson.Str(MiniJson.Parse(Get(ProbeUrl)), "status"));
        }
        int _empty;
        public void Feed_(object j)
        {
            var dmg = MiniJson.Arr(MiniJson.Get(j, "damage")) ?? new List<object>();
            if (dmg.Count == 0)
            {
                // 새 전투에서 번호가 처음부터 다시 시작하는 경우: 20초마다 한 번 처음부터 물어본다
                if (_last < 0) _last = 0; else if (++_empty % 30 == 0 && _last > 0) { long m = MaxOf(MiniJson.Parse(Get("http://127.0.0.1:8111/hudmsg?lastEvt=0&lastDmg=0"))); if (m < _last) _last = m; }
                return;
            }
            _empty = 0;
            if (_last < 0) { _last = MaxOf(j); return; }   // 처음 연결: 이미 있던 기록은 건너뛴다
            long max = MaxOf(j); if (max < _last) _last = 0;
            foreach (var d in dmg.OrderBy(d => MiniJson.Num(d, 0, "id")))
            {
                long id = (long)MiniJson.Num(d, 0, "id"); if (id <= _last) continue; _last = id;
                foreach (var me in C.Me) { string t = Tag(MiniJson.Str(d, "msg"), me); if (t != null) { C.Emit(t); break; } }
            }
        }
        static long MaxOf(object j) => (MiniJson.Arr(MiniJson.Get(j, "damage")) ?? new List<object>()).Select(d => (long)MiniJson.Num(d, 0, "id")).DefaultIfEmpty(0).Max();
        public void Mission(string st) { if (_mission == "running" && st == "success") C.Emit("Win"); if (st != null) _mission = st; }

        // 게임 언어별 '격추 · 격파' (가해자가 항상 앞) 와 '추락 · 파괴됨' (게임의 언어 파일에 있는 말)
        static readonly string[] KillVerbs = {
            "shot down", "destroyed", "격추 ↓", "격파 ↓", "abattu", "détruit", "ha abbattuto", "ha distrutto", "abgeschossen", "zerstört", "ha derribado a", "ha destruido a", "сбил", "уничтожил", "zestrzelił", "zniszczył",
            "sestřelil", "zničil", "düşürdü:", "imha etti:", "击落了", "击毁了", "擊落了", "擊毀了", "abateu", "destruiu", "збив", "знищив", "oborio", "uništio", "lelőtte:", "megsemmisítette:", "збіў", "знішчыў", "l-a doborât pe", "l-a distrus pe", "bắn hạ", "đã phá huỷ" };
        static readonly string[] DieVerbs = {
            "shot down by air defense.", "대공포에 의해 격추당했습니다.", "has crashed.", "has been wrecked", "이(가) 추락했습니다", "이(가) 파괴되었습니다", "s'est écrasé.", "a été détruit", "si è schiantato.", "è stato distrutto", "ist abgestürzt.", "wurde zerstört",
            "se ha estrellado.", "ha sido destruido", "разбился", "выведен из строя", "rozbił się", "został rozbity", "havaroval", "byl zničen", "yere çakıldı.", "imha edildi", "已坠毁。", "已被摧毁", "已墜毀", "已被摧毀", "sofreu um acidente.", "foi destruido",
            "розбився.", "виведений з ладу", "se srušio.", "je uništen", "összetörte a gépét.", "járműve totálkáros lett.", "разбіўся", "быў разбіты", "s-a prăbușit.", "a fost distrusă", "bị rơi.", "đã bị hỏng" };

        public static string Norm(string s) => Regex.Replace((s ?? "").Replace("\u200B", "").Replace("\\t", " "), @"[\s\u00A0]+", " ").Trim();

        /// <summary>메시지 한 줄이 나의 킬 / 사망인지 (남의 것 · 피해만 준 것은 null)</summary>
        public static string Tag(string msg, string me)
        {
            string s = Norm(msg); if (s.Length == 0 || string.IsNullOrEmpty(me) || s.Contains("kd?NET_PLAYER")) return null;
            foreach (var v in DieVerbs) if (s.EndsWith(v, StringComparison.Ordinal)) return NameOf(s.Substring(0, s.Length - v.Length)) is string n && Same(n, me) ? "Death" : null;
            int at = -1; string verb = null;
            foreach (var v in KillVerbs) { int i = s.IndexOf(" " + v + " ", StringComparison.Ordinal); if (i > 0 && (at < 0 || i < at)) { at = i; verb = v; } }
            if (verb == null) return null;
            if (Same(NameOf(s.Substring(0, at)), me)) return "Kill";
            return Same(NameOf(s.Substring(at + verb.Length + 2)), me) ? "Death" : null;
        }
        static bool Same(string a, string b) => a != null && string.Equals(a, Norm(b).TrimStart('*', '^', '⋇'), StringComparison.OrdinalIgnoreCase);

        /// <summary>"[클랜] 이름 (차량)" 에서 이름만. 차량 괄호가 없으면 AI 라 null</summary>
        static string NameOf(string unit)
        {
            unit = unit.Trim(); if (!unit.EndsWith(")")) return null;
            int depth = 0, i = unit.Length - 1;
            for (; i >= 0; i--) { if (unit[i] == ')') depth++; else if (unit[i] == '(' && --depth == 0) break; }
            if (i <= 0) return null;
            string n = unit.Substring(0, i).Trim();
            if (n.StartsWith("⋇ ")) n = n.Substring(2);
            // 클랜 표시: 글자가 아닌 기호로 감싼 첫 낱말
            int sp = n.IndexOf(' ');
            if (sp > 2 && !char.IsLetterOrDigit(n[0]) && n[0] != '_' && !char.IsLetterOrDigit(n[sp - 1]) && n[sp - 1] != '_') n = n.Substring(sp + 1).Trim();
            return n.TrimStart('*', '^', '⋇').Trim();
        }
    }

    /// <summary>스타크래프트 II: 공식 클라이언트 API (http://localhost:6119/game) 의 승패</summary>
    sealed class Sc2Feed : HttpFeed
    {
        public override int Every => 1500; string _prev;
        protected override string ProbeUrl => "http://127.0.0.1:6119/game";
        protected override void Poll() => Game(MiniJson.Parse(Get(ProbeUrl)));
        public void Game(object j)
        {
            var ps = MiniJson.Arr(MiniJson.Get(j, "players")) ?? new List<object>(); if (MiniJson.Bool(j, false, "isReplay") || ps.Count == 0) { _prev = null; return; }
            var users = ps.Where(p => MiniJson.Str(p, "type") == "user").ToList();
            var me = users.FirstOrDefault(p => C.IsMe(MiniJson.Str(p, "name"))) ?? (users.Count == 1 ? users[0] : null);
            Note = me == null ? "내 이름을 적어야 구분할 수 있습니다" : ""; if (me == null) return;
            string r = MiniJson.Str(me, "result");
            if (_prev == "Undecided") { if (r == "Victory") C.Emit("Win"); else if (r == "Defeat") C.Emit("Lose"); }
            _prev = r;
        }
    }

    /// <summary>레전드 오브 룬테라: 공식 로컬 API 의 승패</summary>
    sealed class LorFeed : HttpFeed
    {
        public override int Every => 2000; double _id = double.NaN;
        protected override string ProbeUrl => "http://127.0.0.1:" + C.Def.PortOf(C.App) + "/game-result";
        protected override void Poll() => Result(MiniJson.Parse(Get(ProbeUrl)));
        public void Result(object j) { double id = MiniJson.Num(j, -1, "GameID"); if (!double.IsNaN(_id) && id != _id && id >= 0) C.Emit(MiniJson.Bool(j, false, "LocalPlayerWon") ? "Win" : "Lose"); _id = id; }
    }

    /// <summary>X-Plane 12.1.1 이상: 로컬 웹 API 의 추락 값</summary>
    sealed class XPlaneFeed : HttpFeed
    {
        double _id = -1; double _prev = double.NaN; string B => "http://127.0.0.1:" + C.Def.PortOf(C.App) + "/api/v3/datarefs";
        protected override string ProbeUrl => B + "?filter[name]=sim/flightmodel2/misc/has_crashed&fields=id,name,value_type";
        protected override void Poll()
        {
            if (_id < 0) { var d = MiniJson.Arr(MiniJson.Get(MiniJson.Parse(Get(ProbeUrl)), "data")); if (d == null || d.Count == 0) return; _id = MiniJson.Num(d[0], -1, "id"); }
            try { Value(MiniJson.Num(MiniJson.Parse(Get(B + "/" + _id.ToString("0") + "/value")), 0, "data")); } catch (WebException) { _id = -1; throw; }
        }
        public void Value(double v) { if (_prev == 0 && v != 0) C.Emit("Crash"); _prev = v; }
    }

    /// <summary>osu!: 사용자가 켜 둔 tosu 의 로컬 주소에서 결과를 받는다</summary>
    sealed class OsuFeed : HttpFeed
    {
        public override int Every => 700; double _st = -1; DateTime? _start; bool _failed; double _sb;
        protected override string ProbeUrl => "http://127.0.0.1:" + C.Def.PortOf(C.App) + "/json/v2";
        protected override void Poll() => State(MiniJson.Parse(Get(ProbeUrl)));
        public void State(object j)
        {
            double st = MiniJson.Num(j, -1, "state", "number"); if (st < 0) return;
            string me = MiniJson.Str(j, "profile", "name") ?? "", who = MiniJson.Str(j, st == 7 ? "resultsScreen" : "play", "playerName") ?? "";
            bool mine = who.Length == 0 || me.Length == 0 || string.Equals(who, me, StringComparison.OrdinalIgnoreCase);
            if (st == 2)
            {
                if (_st != 2) { _start = _st < 0 ? (DateTime?)null : C.Now; _failed = _st < 0; }
                _sb = MiniJson.Num(j, 0, "play", "hits", "sliderBreaks");
                if (MiniJson.Bool(j, false, "play", "failed") && !_failed && mine) { _failed = true; C.Emit("SongFail"); }
            }
            else if (st == 7 && _st == 2 && mine && !_failed)
            {
                var sp = C.Whole(_start); double miss = MiniJson.Num(j, -1, "resultsScreen", "hits", "0"), acc = MiniJson.Num(j, 0, "resultsScreen", "accuracy");
                C.EmitFirst(sp, acc >= 100 ? "Perfect" : null, miss == 0 && _sb == 0 ? "FullCombo" : null, "SongClear");
            }
            _st = st;
        }
    }

    /// <summary>비트 세이버: HTTP Status 또는 DataPuller 모드의 로컬 WebSocket</summary>
    sealed class BeatSaberFeed : Feed
    {
        public override int Every => 3000; DateTime? _start; Thread _live; volatile bool _fc; double _notes;
        public override void Tick()
        {
            try { Ws.Run("ws://127.0.0.1:6557/socket", () => Stop, () => Connected = true, HttpStatus); Connected = false; return; } catch (Exception ex) when (!(ex is ThreadAbortException)) { Connected = false; }
            if (Stop) return;
            try
            {
                if (_live == null || !_live.IsAlive) { _live = new Thread(() => { try { Ws.Run("ws://127.0.0.1:2946/BSDataPuller/LiveData", () => Stop, null, Live); } catch { } }) { IsBackground = true, Name = "Beat Saber live" }; _live.Start(); }
                Ws.Run("ws://127.0.0.1:2946/BSDataPuller/MapData", () => Stop, () => Connected = true, MapData);
            }
            catch (Exception ex) when (!(ex is ThreadAbortException)) { }
            Connected = false; Note = "모드(HTTP Status 또는 DataPuller)가 필요합니다";
        }
        public void HttpStatus(string t)
        {
            var j = MiniJson.Parse(t); Note = "";
            switch (MiniJson.Str(j, "event"))
            {
                case "songStart": _start = C.Now; _notes = MiniJson.Num(j, 0, "status", "beatmap", "notesCount"); break;
                case "failed": C.Emit("SongFail"); break;
                case "finished":
                    var p = MiniJson.Get(j, "status", "performance"); if (MiniJson.Bool(p, false, "softFailed")) break;
                    bool fc = MiniJson.Num(p, -1, "missedNotes") == 0 && MiniJson.Num(p, 0, "hitBombs") == 0 && (_notes <= 0 || MiniJson.Num(p, -1, "maxCombo") >= _notes);
                    C.EmitFirst(C.Whole(_start), fc ? "FullCombo" : null, "SongClear"); break;
            }
        }
        public void Live(string t) { var j = MiniJson.Parse(t); _fc = MiniJson.Bool(j, false, "FullCombo"); }
        bool _in, _fin, _fail, _init;
        public void MapData(string t)
        {
            var j = MiniJson.Parse(t); Note = "";
            bool inl = MiniJson.Bool(j, false, "InLevel"), fin = MiniJson.Bool(j, false, "LevelFinished"), fail = MiniJson.Bool(j, false, "LevelFailed");
            if (_init)
            {
                if (inl && !_in) _start = C.Now;
                if (fin && !_fin) C.EmitFirst(C.Whole(_start), _fc ? "FullCombo" : null, "SongClear"); else if (fail && !_fail) C.Emit("SongFail");
            }
            _init = true; _in = inl; _fin = fin; _fail = fail;
        }
    }

    /// <summary>DJMAX RESPECT V: 사용자가 켜 둔 Overmax 의 로컬 이벤트 (SSE)</summary>
    sealed class OvermaxFeed : Feed
    {
        public override int Every => 3000; DateTime? _start; string _scene; double _seq = -1;
        int Port()
        {
            var c = new List<string> { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Overmax\cache\ipc_endpoint.json") };
            if (Directory.Exists(C.Set.Path)) c.Insert(0, Path.Combine(C.Set.Path, @"cache\ipc_endpoint.json"));
            var ps = ProcList.Snapshot(); if (ps.TryGetValue("overmax.exe", out uint pid)) { string x = ProcList.PathOf(pid); if (x != null) c.Insert(0, Path.Combine(Path.GetDirectoryName(x), @"cache\ipc_endpoint.json")); }
            foreach (var f in c) try { if (File.Exists(f)) { double p = MiniJson.Num(MiniJson.Parse(File.ReadAllText(f, Encoding.UTF8).TrimStart('\uFEFF')), 0, "port"); if (p >= 1024 && p <= 65535) return (int)p; } } catch { }
            return C.Def.PortOf(C.App);
        }
        public override void Tick()
        {
            try
            {
                var req = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:" + Port() + "/events");
                req.Proxy = null; req.Timeout = 2000; req.ReadWriteTimeout = 20000; req.Accept = "text/event-stream"; req.AllowAutoRedirect = false;
                using (var resp = (HttpWebResponse)req.GetResponse()) using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    Connected = true; Note = ""; Log.Write("Overmax 연결"); _req = req; _seq = -1;
                    string line; var data = new StringBuilder();
                    while (!Stop && (line = sr.ReadLine()) != null)
                    {
                        if (line.StartsWith("data:")) { if (data.Length < 1 << 20) data.Append(line.Substring(5).TrimStart()); }
                        else if (line.Length == 0 && data.Length > 0) { string d = data.ToString(); data.Clear(); try { Event(d); } catch (Exception ex) { Log.Write("Overmax 메시지 오류: " + ex.Message); } }
                    }
                }
            }
            catch (Exception ex) when (ex is WebException || ex is IOException || ex is ObjectDisposedException) { }
            Connected = false; if (!Stop) Note = "Overmax 의 고급 설정에서 로컬 IPC 를 켜야 합니다";
        }
        HttpWebRequest _req;
        public override void Dispose() { base.Dispose(); try { _req?.Abort(); } catch { } }

        public void Event(string json)
        {
            var j = MiniJson.Parse(json); double seq = MiniJson.Num(j, -1, "seq"); if (seq >= 0 && seq <= _seq) return; if (seq >= 0) _seq = seq;
            var p = MiniJson.Get(j, "payload");
            switch (MiniJson.Str(j, "type"))
            {
                case "state_snapshot": _scene = MiniJson.Str(p, "scene"); _start = null; break;   // 도중에 붙으면 시작을 모름
                case "scene_detected":
                    string s = MiniJson.Str(p, "scene");
                    if (s == "Gameplay" && _scene != "Paused" && _scene != "Gameplay" && _scene != "Unknown") _start = C.Now;
                    else if (s == "Freestyle" || s == "Online") _start = null;
                    _scene = s; break;
                case "play_verified":
                    double rate = MiniJson.Num(p, 0, "rate"); double goal = C.Set.Goal > 0 ? C.Set.Goal : 99;
                    C.EmitFirst(C.Whole(_start), rate >= 100 ? "Perfect" : null, MiniJson.Bool(p, false, "is_max_combo") ? "FullCombo" : null, MiniJson.Bool(p, false, "is_pb") ? "NewRecord" : null, rate >= goal ? "HighRate" : null, "SongClear");
                    _start = null; break;
            }
        }
        public override string Check() { try { HttpFeed.Get("http://127.0.0.1:" + Port() + "/"); return "✓"; } catch (WebException ex) when (ex.Response != null) { return "✓ " + I18n.T("Overmax 가 응답합니다"); } catch (Exception) { return "✗ " + I18n.T("Overmax 가 응답하지 않습니다 (켜져 있고 고급 설정의 로컬 IPC 가 켜져 있어야 합니다)"); } }
    }

    /// <summary>라이브 포 스피드: 공식 InSim (TCP)</summary>
    sealed class LfsFeed : Feed
    {
        public override int Every => 3000; readonly HashSet<byte> _mine = new HashSet<byte>(); uint _best; TcpClient _tcp;
        public override void Tick()
        {
            try
            {
                using (var t = _tcp = new TcpClient())
                {
                    t.Connect(IPAddress.Loopback, C.Def.PortOf(C.App)); var st = t.GetStream(); st.ReadTimeout = 1000;
                    var isi = new byte[44]; isi[0] = 11; isi[1] = 1; isi[2] = 1; isi[6] = 4 | 0x40; isi[8] = 10; Encoding.ASCII.GetBytes("Rewynd").CopyTo(isi, 28);
                    st.Write(isi, 0, 44); st.Write(new byte[] { 1, 3, 1, 14 }, 0, 4);   // TINY_NPL: 지금 있는 선수 목록
                    Connected = true; Note = ""; var buf = new List<byte>(); var b = new byte[4096];
                    while (!Stop)
                    {
                        int n; try { n = st.Read(b, 0, b.Length); } catch (IOException ex) when (ex.InnerException is SocketException se && se.SocketErrorCode == SocketError.TimedOut) { continue; }
                        if (n <= 0) break; buf.AddRange(b.Take(n));
                        while (buf.Count > 0 && buf[0] > 0 && buf.Count >= buf[0] * 4) { var p = buf.GetRange(0, buf[0] * 4).ToArray(); buf.RemoveRange(0, p.Length); if (p[1] == 3 && p[3] == 0) st.Write(p, 0, 4); else Packet(p); }
                        if (buf.Count > 0 && buf[0] == 0) break;
                    }
                }
            }
            catch (Exception ex) when (ex is SocketException || ex is IOException || ex is ObjectDisposedException) { Note = "게임에서 /insim 포트 를 입력해야 합니다"; }
            Connected = false;
        }
        public override void Dispose() { base.Dispose(); try { _tcp?.Close(); } catch { } }
        public void Packet(byte[] p)
        {
            switch (p[1])
            {
                case 21: if (p.Length > 5) { if ((p[5] & 6) == 0) _mine.Add(p[3]); else _mine.Remove(p[3]); } break;   // AI(2) · 원격(4) 이 아니면 나
                case 17: _best = 0; break;   // 새 경주
                case 24: if (_mine.Contains(p[3]) && p.Length >= 8) { uint l = BitConverter.ToUInt32(p, 4); if (_best > 0 && l < _best) C.Emit("BestLap"); if (l > 0 && (_best == 0 || l < _best)) _best = l; } break;
                case 35: if (_mine.Contains(p[3]) && p.Length > 80 && p[80] != 255) C.EmitFirst(null, p[80] == 0 ? "RaceWin" : null, "RaceEnd"); break;
                case 50: if (p.Length > 28 && (_mine.Contains(p[12]) || _mine.Contains(p[28])) && (BitConverter.ToUInt16(p, 4) & 0xFFF) >= 80) C.Emit("Collision"); break;   // 초속 8m 넘게
            }
        }
    }
}
