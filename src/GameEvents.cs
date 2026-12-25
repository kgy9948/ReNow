using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

namespace ReplayLite
{
    /// <summary>
    /// 게임 이벤트 자동 클립. 게임별 내용은 src/Auto (GameDef 표 + 게임마다 작은 통로) 에 있고, 여기는
    ///  - 3초에 한 번 켜진 프로그램을 보고 그 게임의 통로를 열고 닫기 (게임이 없으면 아무것도 돌지 않음)
    ///  - CS2 · Dota 2 가 보내는 상태(GSI) 받기
    ///  - 이벤트를 묶어 저장하기
    /// 게임 메모리 읽기 · 주입 · 패킷 가로채기는 하지 않는다.
    /// </summary>
    public sealed class GameEvents : IDisposable
    {
        public enum Link { Off, Waiting, Running, Connected, Problem }
        public sealed class Status
        {
            public bool LolConnected, GsiListening;
            public string LastEvent = "";
            public DateTime LastEventTime;
            public int ClipsToday;
        }

        readonly Func<AppSettings> _settings;
        readonly Action<int, string> _save;     // (seconds, tag)
        readonly Status _st = new Status();
        HttpListener _gsi;
        volatile bool _stop = true;

        public Status State => _st;
        public event Action<string, DateTime> EventDetected;
        public readonly ExternalEvents External = new ExternalEvents();

        public GameEvents(Func<AppSettings> settings, Action<int, string> save)
        {
            _settings = settings;
            _save = save;
        }

        // ─────────────────────────────────────────────
        //  게임별 통로 열고 닫기
        // ─────────────────────────────────────────────
        sealed class Live { public Feed Feed; public Thread Own; public uint Pid; public DateTime Next; }
        readonly Dictionary<string, Live> _live = new Dictionary<string, Live>();
        Thread _watch, _shared; readonly AutoResetEvent _wake = new AutoResetEvent(false);
        readonly object _feeds = new object();

        public void Restart()
        {
            Stop();
            var s = _settings();
            if (!s.AutoClip) return;
            _stop = false;
            if (s.AutoClipCs2 || s.AutoClipDota) StartGsi(s.GsiPort);
            var on = GameDef.All.Where(d => d.Make != null && d.On(s)).ToArray();
            if (on.Length == 0) return;
            _wake.Reset();
            _watch = new Thread(() => WatchLoop(on)) { IsBackground = true, Name = "Game watch" };
            _watch.Start();
        }

        public void Stop()
        {
            _stop = true;
            _wake.Set();
            try { _gsi?.Close(); } catch { }
            _gsi = null;
            _st.GsiListening = false;
            List<Live> all; lock (_feeds) { all = _live.Values.ToList(); _live.Clear(); }
            foreach (var l in all) l.Feed.Dispose();
            foreach (var l in all) l.Own?.Join(2500);
            _watch?.Join(2500); _watch = null;
            _shared?.Join(2500); _shared = null;
            _st.LolConnected = false;
            Fire();   // 뒤 장면을 기다리던 이벤트: 버리지 않고 지금까지를 저장 (설정을 적용하는 순간에 걸린 클립이 사라졌다)
            lock (_gate) { _group.Clear(); _pending?.Dispose(); _pending = null; }
        }

        public void Dispose() => Stop();

        void WatchLoop(GameDef[] on)
        {
            while (!_stop)
            {
                try { Look(on, ProcList.Snapshot()); } catch (Exception ex) { Log.Write("게임 확인 오류: " + ex.Message); }
                _wake.WaitOne(3000);
            }
        }

        void Look(GameDef[] on, Dictionary<string, uint> procs)
        {
            var s = _settings();
            foreach (var d in on)
            {
                uint pid = 0;
                foreach (var x in d.Exe) if (procs.TryGetValue(x, out pid)) break;
                // F1 은 콘솔을 캡처보드로 녹화할 때도 (게임이 이 PC 에 없음)
                bool run = pid != 0 || (d.Id == "f1" && s.Target == TargetKind.Device);
                if (d.Id == "steam" && run) run = SteamAchFeed.Running() != 0;   // 스팀만 켜져 있고 게임이 없으면 아무것도 하지 않음
                Live l; lock (_feeds) _live.TryGetValue(d.Id, out l);
                if (l != null && (!run || l.Pid != pid))
                {
                    lock (_feeds) _live.Remove(d.Id);
                    l.Feed.Dispose(); l = null;
                    Log.Write("자동 클립: " + d.Ko + " 종료");
                }
                if (!run || l != null || _stop) continue;
                var f = d.Make(); f.C = new FeedCtx { Def = d, Set = d.Clip(s), App = s, ExePath = pid == 0 || d.AnyGame ? null : ProcList.PathOf(pid), Send = Trigger };
                l = new Live { Feed = f, Pid = pid };
                lock (_feeds) { if (_stop) { f.Dispose(); return; } _live[d.Id] = l; }
                Log.Write("자동 클립: " + d.Ko + " 시작");
                if (f.Shared) { if (_shared == null || !_shared.IsAlive) { _shared = new Thread(SharedLoop) { IsBackground = true, Name = "Game logs" }; _shared.Start(); } }
                else { l.Own = new Thread(() => OwnLoop(f, d)) { IsBackground = true, Name = "Game " + d.Id }; l.Own.Start(); }
            }
            lock (_feeds) _st.LolConnected = _live.TryGetValue("lol", out var lol) && lol.Feed.Connected;
        }

        void OwnLoop(Feed f, GameDef d)
        {
            bool Alive() { lock (_feeds) return !_stop && _live.TryGetValue(d.Id, out var l) && l.Feed == f; }
            while (Alive())
            {
                try { f.Tick(); } catch (Exception ex) when (!(ex is ThreadAbortException)) { Log.Write(d.Ko + " 이벤트 오류: " + ex.Message); Thread.Sleep(1000); }
                for (int left = f.Every; left > 0 && Alive(); left -= 200) Thread.Sleep(Math.Min(200, left));
            }
        }

        /// <summary>로그 · 기록 폴더를 보는 게임들이 함께 쓰는 스레드. 볼 게임이 없으면 끝난다</summary>
        void SharedLoop()
        {
            while (!_stop)
            {
                Live[] now; lock (_feeds) { now = _live.Values.Where(l => l.Feed.Shared).ToArray(); if (now.Length == 0) { _shared = null; return; } }
                foreach (var l in now)
                {
                    if (DateTime.UtcNow < l.Next) continue;
                    try { l.Feed.Tick(); } catch (Exception ex) when (!(ex is ThreadAbortException)) { Log.Write(l.Feed.C.Def.Ko + " 이벤트 오류: " + ex.Message); }
                    l.Next = DateTime.UtcNow.AddMilliseconds(l.Feed.Every);
                }
                Thread.Sleep(250);
            }
        }

        /// <summary>설정 화면에 보일 상태</summary>
        public (Link link, string note) LinkOf(GameDef d)
        {
            var s = _settings();
            if (d.Proof == Proof.Sample) return (Link.Off, "");
            if (!s.AutoClip || !d.On(s)) return (Link.Off, "");
            if (d.Id == "external") return s.ApiEnabled ? (Link.Connected, "") : (Link.Problem, "로컬 API 가 꺼져 있습니다");
            if (d.Id == "cs2" || d.Id == "dota2")
            {
                if (!_st.GsiListening) return (Link.Problem, "포트 " + s.GsiPort + " 를 열지 못했습니다");
                var last = d.Id == "cs2" ? _csAt : _dotaAt;
                if ((DateTime.Now - last).TotalSeconds < 45) return (Link.Connected, "");
                return (Link.Waiting, "");
            }
            Live l; lock (_feeds) _live.TryGetValue(d.Id, out l);
            if (l == null) return (Link.Waiting, "");
            return l.Feed.Note.Length > 0 ? (Link.Problem, l.Feed.Note) : (l.Feed.Connected ? Link.Connected : Link.Running, "");
        }

        /// <summary>[연결 확인]: 지금 설정(적용 전 값 포함)으로 볼 수 있는 것을 바로 확인</summary>
        public static string CheckNow(GameDef d, AppSettings s)
        {
            var sb = new StringBuilder(); uint pid = 0; var procs = ProcList.Snapshot();
            if (!d.AnyGame) { foreach (var x in d.Exe) if (procs.TryGetValue(x, out pid)) break; sb.AppendLine(pid != 0 ? "✓ " + I18n.T("게임이 켜져 있습니다") : "○ " + I18n.T("게임이 꺼져 있습니다")); }
            if (d.Id == "cs2" || d.Id == "dota2") sb.AppendLine(GsiCheck(d.Id == "cs2", s.GsiPort));
            else if (d.Id == "external") sb.AppendLine(s.ApiEnabled ? "✓ http://127.0.0.1:" + s.ApiPort + "/api/event" : "✗ " + I18n.T("로컬 API 가 꺼져 있습니다"));
            else if (d.Make != null)
                using (var f = d.Make())
                {
                    f.C = new FeedCtx { Def = d, Set = d.Clip(s), App = s, ExePath = pid == 0 || d.AnyGame ? null : ProcList.PathOf(pid) };
                    string r; try { r = f.Check(); } catch (Exception ex) { r = "✗ " + ex.Message; }
                    if (r != null) sb.AppendLine(r); else if (pid == 0) sb.AppendLine(I18n.T("게임을 켜면 자동으로 연결합니다"));
                    if (d.NameLabel != null && !d.NameOptional && f.C.Me.Length == 0) sb.AppendLine("✗ " + I18n.T("내 이름을 적어야 구분할 수 있습니다"));
                }
            return sb.ToString().TrimEnd();
        }

        // ─────────────────────────────────────────────
        //  이벤트 → 클립 (연속 이벤트 묶기)
        // ─────────────────────────────────────────────
        readonly object _gate = new object();
        readonly ClipGroup _group = new ClipGroup();
        Timer _pending;

        public void Trigger(string tag) => Trigger(tag, null);

        public void Trigger(string tag, ClipSpan sp)
        {
            var s = _settings(); var now = DateTime.Now;
            if (sp?.At != null && (now - sp.At.Value).TotalSeconds > Math.Max(5, s.ReplaySeconds)) { Log.Write($"게임 이벤트: {tag} — 이미 지나간 장면이라 저장하지 않음 ({(now - sp.At.Value).TotalSeconds:0}초 전)"); return; }
            _st.LastEvent = tag;
            _st.LastEventTime = now;
            try { EventDetected?.Invoke(tag, sp?.At ?? now); } catch { }
            Log.Write("게임 이벤트: " + tag);
            lock (_gate)
            {
                if (!_group.Add(now, tag, sp, s.ClipBeforeSec, s.ClipAfterSec, s.ClipCooldownSec)) return;
                int wait = Math.Max(0, (int)(_group.Due - now).TotalMilliseconds);
                if (_pending == null) _pending = new Timer(_ => Fire(), null, wait, Timeout.Infinite); else _pending.Change(wait, Timeout.Infinite);
            }
        }

        /// <summary>앱을 끌 때: 뒤 장면을 기다리던 이벤트 (없으면 0)</summary>
        public (int seconds, string tag) TakePending() { lock (_gate) { if (!_group.Pending) return (0, null); _pending?.Dispose(); _pending = null; return _group.Take(DateTime.Now); } }

        void Fire()
        {
            int seconds; string tag;
            lock (_gate)
            {
                if (!_group.Pending) return;
                (seconds, tag) = _group.Take(DateTime.Now);
                _pending?.Dispose(); _pending = null;
            }
            _st.ClipsToday++;
            try { _save(seconds, tag); } catch (Exception ex) { Log.Write("자동 클립 저장 오류: " + ex.Message); }
        }

        /// <summary>외부 이벤트 API. 반환: (HTTP 상태, 이유)</summary>
        public (int code, string msg) FromApi(string body)
        {
            var s = _settings();
            if (!s.AutoClip || !GameDef.Get("external").On(s)) return (409, "auto clip or external events are off");
            var (code, msg, tag) = External.Accept(body, DateTime.Now);
            if (code == 200) Trigger(tag);
            return (code, msg);
        }

        // ─────────────────────────────────────────────
        //  CS2 / Dota 2 Game State Integration
        // ─────────────────────────────────────────────
        public const string GsiToken = "replaylite";
        readonly Dictionary<string, double> _gsiPrev = new Dictionary<string, double>();
        DateTime _csAt, _dotaAt;

        void StartGsi(int port)
        {
            try
            {
                _gsi = new HttpListener();
                _gsi.Prefixes.Add($"http://127.0.0.1:{port}/");
                _gsi.Start();
                _st.GsiListening = true;
                _gsi.BeginGetContext(OnGsi, _gsi);
                Log.Write("GSI 수신 대기: " + port);
            }
            catch (Exception ex)
            {
                Log.Write("GSI 수신 시작 실패: " + ex.Message);
                _st.GsiListening = false;
                try { _gsi?.Close(); } catch { }
                _gsi = null;
            }
        }

        void OnGsi(IAsyncResult ar)
        {
            var l = (HttpListener)ar.AsyncState;
            HttpListenerContext ctx;
            try { ctx = l.EndGetContext(ar); } catch { return; }
            try { l.BeginGetContext(OnGsi, l); } catch { }
            try
            {
                string body;
                using (var sr = new StreamReader(ctx.Request.InputStream, Encoding.UTF8)) body = sr.ReadToEnd();
                ctx.Response.StatusCode = 200;
                ctx.Response.Close();
                HandleGsi(MiniJson.Parse(body));
            }
            catch (Exception ex) { Log.Write("GSI 처리 오류: " + ex.Message); try { ctx.Response.Abort(); } catch { } }
        }

        double Delta(string key, double now)
        {
            bool had = _gsiPrev.TryGetValue(key, out double prev);
            _gsiPrev[key] = now;
            return had ? now - prev : 0;
        }

        /// <summary>시험할 때 이벤트를 저장 대신 여기로</summary>
        public Action<string> GsiSink;
        void Gsi(HashSet<string> want, params string[] tags) { var t = tags.FirstOrDefault(x => x != null && want.Contains(x)); if (t == null) return; if (GsiSink != null) GsiSink(t); else Trigger(t); }

        public void HandleGsi(object j)
        {
            if (MiniJson.Str(j, "auth", "token") != GsiToken) return;
            var s = _settings();
            string game = MiniJson.Str(j, "provider", "name") ?? "";
            lock (_gsiPrev)
            {
                if (game.IndexOf("Counter-Strike", StringComparison.OrdinalIgnoreCase) >= 0) { _csAt = DateTime.Now; if (s.AutoClipCs2) Cs(j, GameDef.Csv(s.Cs2Events)); }
                else if (game.IndexOf("Dota", StringComparison.OrdinalIgnoreCase) >= 0) { _dotaAt = DateTime.Now; if (s.AutoClipDota) Dota(j, GameDef.Csv(s.DotaEvents)); }
            }
        }

        void Cs(object j, HashSet<string> want)
        {
            // 관전 중인 다른 플레이어 데이터는 무시
            if (MiniJson.Str(j, "player", "steamid") != MiniJson.Str(j, "provider", "steamid")) return;
            double rk = MiniJson.Num(j, -1, "player", "state", "round_kills"), hs = MiniJson.Num(j, -1, "player", "state", "round_killhs"), hp = MiniJson.Num(j, -1, "player", "state", "health");
            double mvps = MiniJson.Num(j, -1, "player", "match_stats", "mvps"), assists = MiniJson.Num(j, -1, "player", "match_stats", "assists");
            double dh = hs >= 0 ? Delta("cs.hs", hs) : 0;
            if (rk >= 0 && Delta("cs.rk", rk) > 0)
            {
                // 이번 라운드의 몇 번째 킬인지 → 그 이름이 꺼져 있으면 헤드샷 · 킬로
                string multi = rk >= 5 ? "Ace" : rk >= 3 ? "Multi" + (int)rk : rk == 2 ? "DoubleKill" : null;
                Gsi(want, multi, dh > 0 ? "Headshot" : null, "Kill");
            }
            if (assists >= 0 && Delta("cs.as", assists) > 0) Gsi(want, "Assist");
            if (mvps >= 0 && Delta("cs.mvp", mvps) > 0) Gsi(want, "MVP");
            if (hp >= 0) { double d = Delta("cs.hp", hp); if (hp == 0 && d < 0) Gsi(want, "Death"); }
            string win = MiniJson.Str(j, "round", "win_team"), team = MiniJson.Str(j, "player", "team");
            if (Delta("cs.win", win != null && win == team ? 1 : 0) > 0) Gsi(want, "RoundWin");
        }

        readonly List<double> _dotaKills = new List<double>();
        string _dotaMatch; bool _dotaAegis, _dotaItems;

        void Dota(object j, HashSet<string> want)
        {
            double kills = MiniJson.Num(j, -1, "player", "kills"); if (kills < 0) return;   // 관전 · 메뉴
            string match = MiniJson.Str(j, "map", "matchid");
            if (match != _dotaMatch) { _dotaMatch = match; _dotaKills.Clear(); _dotaItems = false; foreach (var k in _gsiPrev.Keys.Where(k => k.StartsWith("dota.")).ToList()) _gsiPrev.Remove(k); }
            double t = MiniJson.Num(j, -1, "map", "game_time"); if (t < 0) t = (DateTime.UtcNow - new DateTime(2020, 1, 1)).TotalSeconds;
            double dk = Delta("dota.k", kills);
            if (dk > 0)
            {
                // 더블 ~ 램페이지: 앞 킬에서 18초 안에 이어진 킬 (게임 규칙). kill_streak 는 죽지 않고 이어 간 킬이라 쓰지 않는다
                if (_dotaKills.Count > 0 && t - _dotaKills[_dotaKills.Count - 1] > 18) _dotaKills.Clear();
                for (int i = 0; i < dk && i < 5; i++) _dotaKills.Add(t);
                int n = _dotaKills.Count;
                Gsi(want, n >= 5 ? "Rampage" : n == 4 ? "UltraKill" : n == 3 ? "TripleKill" : n == 2 ? "DoubleKill" : null, "Kill");
            }
            double deaths = MiniJson.Num(j, -1, "player", "deaths"), assists = MiniJson.Num(j, -1, "player", "assists");
            if (deaths >= 0 && Delta("dota.d", deaths) > 0) Gsi(want, "Death");
            if (assists >= 0 && Delta("dota.a", assists) > 0) Gsi(want, "Assist");
            var items = MiniJson.Obj(MiniJson.Get(j, "items"));
            if (items != null && items.Count > 0)
            {
                bool has = items.Any(i => i.Key.StartsWith("slot") && MiniJson.Str(i.Value, "name") == "item_aegis");
                if (_dotaItems && has && !_dotaAegis) Gsi(want, "Aegis");
                _dotaItems = true; _dotaAegis = has;
            }
            string win = MiniJson.Str(j, "map", "win_team"), team = MiniJson.Str(j, "player", "team_name");
            if (win != null && Delta("dota.w", win == team ? 1 : 0) > 0) Gsi(want, "Win");
        }

        // ─────────────────────────────────────────────
        //  GSI 설정 파일 설치
        // ─────────────────────────────────────────────
        public static List<string> SteamLibraries()
        {
            var libs = new List<string>();
            try
            {
                string steam = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
                if (string.IsNullOrEmpty(steam)) return libs;
                steam = steam.Replace('/', '\\');
                libs.Add(steam);
                string vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
                if (File.Exists(vdf))
                    foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                    {
                        string p = m.Groups[1].Value.Replace("\\\\", "\\");
                        if (!libs.Any(x => string.Equals(x.TrimEnd('\\'), p.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))) libs.Add(p);
                    }
            }
            catch { }
            return libs;
        }

        // 이름은 옛 앱 이름 그대로: 이미 게임에 설치한 파일과 글자까지 같아야 다시 설치하라고 하지 않음
        static string CfgText(string name, int port, bool cs)
        {
            var sb = new StringBuilder();
            sb.AppendLine("\"" + name + "\"");
            sb.AppendLine("{");
            sb.AppendLine($"  \"uri\" \"http://127.0.0.1:{port}/\"");
            sb.AppendLine("  \"timeout\" \"2.0\"");
            sb.AppendLine("  \"buffer\" \"0.1\"");
            sb.AppendLine("  \"throttle\" \"0.5\"");
            sb.AppendLine("  \"heartbeat\" \"30.0\"");
            sb.AppendLine($"  \"auth\" {{ \"token\" \"{GsiToken}\" }}");
            sb.AppendLine("  \"data\"");
            sb.AppendLine("  {");
            sb.AppendLine("    \"provider\" \"1\"");
            if (cs)
            {
                sb.AppendLine("    \"player_id\" \"1\"");
                sb.AppendLine("    \"player_state\" \"1\"");
                sb.AppendLine("    \"player_match_stats\" \"1\"");
                sb.AppendLine("    \"round\" \"1\"");
            }
            else
            {
                sb.AppendLine("    \"map\" \"1\"");
                sb.AppendLine("    \"player\" \"1\"");
                sb.AppendLine("    \"hero\" \"1\"");
                sb.AppendLine("    \"items\" \"1\"");   // 이지스 획득
            }
            sb.AppendLine("  }");
            sb.AppendLine("}");
            return sb.ToString();
        }

        /// <summary>CS2 / Dota 2 설치 폴더에 GSI cfg 를 쓴다. 반환: 설치한 경로 목록</summary>
        public static List<string> InstallGsiConfigs(int port)
        {
            var done = new List<string>();
            foreach (var lib in SteamLibraries())
            {
                string cs = Path.Combine(lib, "steamapps", "common", "Counter-Strike Global Offensive", "game", "csgo", "cfg");
                if (Directory.Exists(cs))
                {
                    string f = Path.Combine(cs, "gamestate_integration_replaylite.cfg");
                    File.WriteAllText(f, CfgText("ReNow CS2", port, true));
                    done.Add(f);
                }
                string dota = Path.Combine(lib, "steamapps", "common", "dota 2 beta", "game", "dota", "cfg");
                if (Directory.Exists(dota))
                {
                    string d = Path.Combine(dota, "gamestate_integration");
                    Directory.CreateDirectory(d);
                    string f = Path.Combine(d, "gamestate_integration_replaylite.cfg");
                    File.WriteAllText(f, CfgText("ReNow Dota2", port, false));
                    done.Add(f);
                }
            }
            return done;
        }

        /// <summary>설치한 설정 파일이 지금 버전 · 포트와 같은지</summary>
        static string GsiCheck(bool cs, int port)
        {
            foreach (var lib in SteamLibraries())
            {
                string dir = cs ? Path.Combine(lib, @"steamapps\common\Counter-Strike Global Offensive\game\csgo\cfg") : Path.Combine(lib, @"steamapps\common\dota 2 beta\game\dota\cfg");
                if (!Directory.Exists(dir)) continue;
                string f = Path.Combine(dir, cs ? "gamestate_integration_replaylite.cfg" : @"gamestate_integration\gamestate_integration_replaylite.cfg");
                if (!File.Exists(f)) return "✗ " + I18n.T("설정 파일이 없습니다. 아래 단추로 설치하세요");
                return File.ReadAllText(f) == CfgText(cs ? "ReNow CS2" : "ReNow Dota2", port, cs) ? "✓ " + I18n.T("설정 파일이 있습니다") + ": " + f : "✗ " + I18n.T("설정 파일이 예전 것입니다. 다시 설치하고 게임을 다시 시작하세요");
            }
            return "✗ " + I18n.T("Steam 라이브러리에서 게임을 찾지 못했습니다");
        }

        /// <summary>문서\My Games\Rocket League\TAGame\Config\TAStatsAPI.ini 에 Stats API 를 켠다 (있는 값은 이 세 줄만 바꿈). 반환: 파일 경로</summary>
        public static string InstallRlConfig(int webPort)
        {
            string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "My Games", "Rocket League");
            if (!Directory.Exists(root)) throw new DirectoryNotFoundException(I18n.T("Rocket League 를 한 번 실행한 뒤 다시 누르세요 (문서\\My Games\\Rocket League 가 없음)."));
            string dir = Path.Combine(root, "TAGame", "Config");
            Directory.CreateDirectory(dir);
            string f = Path.Combine(dir, "TAStatsAPI.ini");
            IniFile.Set(f, "[TAGame.MatchStatsExporter_TA]", new[] { ("Port", "49123"), ("WebPort", webPort > 0 ? webPort.ToString() : "49124"), ("PacketSendRate", "10") });
            return f;
        }
    }
}
