using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

namespace ReplayLite
{
    /// <summary>
    /// 게임 이벤트 자동 클립 (Medal / Outplayed / ShadowPlay 하이라이트에 해당)
    ///  - League of Legends: 라이브 클라이언트 API (https://127.0.0.1:2999) 폴링
    ///  - CS2 / Dota 2: Game State Integration (게임이 이 프로그램으로 상태를 POST)
    /// 이벤트가 나면 ClipAfterSec 만큼 기다렸다가(연속 킬은 묶어서) 최근 구간을 저장한다.
    /// </summary>
    public sealed partial class GameEvents : IDisposable
    {
        public sealed class Status
        {
            public bool LolConnected, GsiListening, RlConnected, F1Listening, F1Receiving;
            public string LastEvent = "";
            public DateTime LastEventTime;
            public int ClipsToday;
        }

        readonly Func<AppSettings> _settings;
        readonly Action<int, string> _save;     // (seconds, tag)
        readonly Status _st = new Status();
        Thread _lolThread;
        HttpListener _gsi;
        volatile bool _stop;

        // 묶음 처리
        readonly object _gate = new object();
        Timer _pending;
        string _pendingTag;
        int _pendingPrio;
        DateTime _firstEvent, _lastSave = DateTime.MinValue;

        public Status State => _st;
        public event Action<string> EventDetected;

        public GameEvents(Func<AppSettings> settings, Action<int, string> save)
        {
            _settings = settings;
            _save = save;
        }

        public void Restart()
        {
            Stop();
            var s = _settings();
            if (!s.AutoClip) return;
            _stop = false;
            if (s.AutoClipLol)
            {
                _lolThread = new Thread(LolLoop) { IsBackground = true, Name = "LoL events" };
                _lolThread.Start();
            }
            if (s.AutoClipCs2 || s.AutoClipDota) StartGsi(s.GsiPort);
            StartMore(s);
        }

        public void Stop()
        {
            _stop = true;
            try { _gsi?.Close(); } catch { }
            _gsi = null;
            _st.GsiListening = false;
            _lolThread?.Join(2000);
            _lolThread = null;
            _st.LolConnected = false;
            StopMore();
        }

        public void Dispose() => Stop();

        // ─────────────────────────────────────────────
        //  이벤트 → 클립 (연속 이벤트 묶기)
        // ─────────────────────────────────────────────
        static int Priority(string tag)
        {
            switch (tag)
            {
                case "PentaKill": case "Ace": case "RaceWin": return 9;
                case "HatTrick": return 8;
                case "Goal": case "AerialGoal": return 7;
                case "EpicSave": case "Win": return 6;
                case "FastestLap": return 5;
                case "Assist": case "Save": case "Demolish": case "Overtake": return 4;
                case "Shot": case "Collision": return 1;
                case "QuadraKill": return 8;
                case "BaronKill": return 7;
                case "TripleKill": return 6;
                case "MVP": return 6;
                case "DoubleKill": return 5;
                case "DragonKill": case "HeraldKill": return 4;
                case "FirstBlood": return 4;
                case "InhibKill": case "TurretKill": return 3;
                case "Kill": return 2;
                case "RoundWin": return 2;
                case "Death": return 1;
                default: return 2;
            }
        }

        public void Trigger(string tag)
        {
            var s = _settings();
            _st.LastEvent = tag;
            _st.LastEventTime = DateTime.Now;
            try { EventDetected?.Invoke(tag); } catch { }
            Log.Write("게임 이벤트: " + tag);
            lock (_gate)
            {
                if ((DateTime.Now - _lastSave).TotalSeconds < s.ClipCooldownSec && _pending == null) return;
                int prio = Priority(tag);
                if (_pending == null)
                {
                    _firstEvent = DateTime.Now;
                    _pendingTag = tag; _pendingPrio = prio;
                    _pending = new Timer(_ => Fire(), null, Math.Max(1, s.ClipAfterSec) * 1000, Timeout.Infinite);
                }
                else
                {
                    if (prio >= _pendingPrio) { _pendingTag = tag; _pendingPrio = prio; }
                    // 연속 킬: 최대 12초까지 대기 연장
                    if ((DateTime.Now - _firstEvent).TotalSeconds < 12)
                        _pending.Change(Math.Max(1, s.ClipAfterSec) * 1000, Timeout.Infinite);
                }
            }
        }

        void Fire()
        {
            string tag; int seconds;
            var s = _settings();
            lock (_gate)
            {
                tag = _pendingTag;
                seconds = (int)Math.Ceiling((DateTime.Now - _firstEvent).TotalSeconds) + Math.Max(3, s.ClipBeforeSec);
                _pending?.Dispose(); _pending = null;
                _lastSave = DateTime.Now;
            }
            _st.ClipsToday++;
            try { _save(seconds, tag); } catch (Exception ex) { Log.Write("자동 클립 저장 오류: " + ex.Message); }
        }

        // ─────────────────────────────────────────────
        //  League of Legends Live Client Data API
        // ─────────────────────────────────────────────
        static bool _certHook;
        static void HookCert()
        {
            if (_certHook) return;
            _certHook = true;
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

        static string Get(string url, int timeout = 1500)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Timeout = timeout; req.ReadWriteTimeout = timeout;
            req.Proxy = null;
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                return sr.ReadToEnd();
        }

        void LolLoop()
        {
            HookCert();
            double lastId = -1;
            string me = null;
            while (!_stop)
            {
                bool running = Process.GetProcessesByName("League of Legends").Length > 0;
                if (!running)
                {
                    _st.LolConnected = false; lastId = -1; me = null;
                    for (int i = 0; i < 30 && !_stop; i++) Thread.Sleep(100);
                    continue;
                }
                try
                {
                    if (me == null)
                    {
                        me = (MiniJson.Parse(Get("https://127.0.0.1:2999/liveclientdata/activeplayername")) as string) ?? "";
                        Log.Write("LoL 연결: " + me);
                    }
                    var data = MiniJson.Parse(Get("https://127.0.0.1:2999/liveclientdata/eventdata"));
                    _st.LolConnected = true;
                    var events = MiniJson.Arr(MiniJson.Get(data, "Events")) ?? new List<object>();
                    var s = _settings();
                    var wanted = new HashSet<string>((s.LolEvents ?? "").Split(','), StringComparer.OrdinalIgnoreCase);
                    if (lastId < 0)
                    {
                        // 연결 직전까지의 이벤트는 이미 지나간 장면이므로 건너뛴다
                        lastId = events.Count > 0 ? events.Max(e => MiniJson.Num(e, 0, "EventID")) : 0;
                    }
                    else
                    {
                        foreach (var ev in events)
                        {
                            double id = MiniJson.Num(ev, -1, "EventID");
                            if (id <= lastId) continue;
                            lastId = id;
                            string tag = LolTag(ev, me, wanted);
                            if (tag != null) Trigger(tag);
                        }
                    }
                }
                catch (WebException) { _st.LolConnected = false; }   // 로딩 화면 등
                catch (Exception ex) { Log.Write("LoL API 오류: " + ex.Message); }
                for (int i = 0; i < 10 && !_stop; i++) Thread.Sleep(100);
            }
        }

        static bool IsMe(string name, string me)
        {
            if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(me)) return false;
            if (string.Equals(name, me, StringComparison.OrdinalIgnoreCase)) return true;
            int h = me.IndexOf('#');
            return h > 0 && string.Equals(name, me.Substring(0, h), StringComparison.OrdinalIgnoreCase);
        }

        public static string LolTag(object ev, string me, HashSet<string> wanted)
        {
            string name = MiniJson.Str(ev, "EventName") ?? "";
            string killer = MiniJson.Str(ev, "KillerName");
            switch (name)
            {
                case "ChampionKill":
                    if (IsMe(killer, me) && wanted.Contains("ChampionKill")) return "Kill";
                    if (IsMe(MiniJson.Str(ev, "VictimName"), me) && wanted.Contains("Death")) return "Death";
                    return null;
                case "Multikill":
                    if (!IsMe(killer, me) || !wanted.Contains("Multikill")) return null;
                    int k = (int)MiniJson.Num(ev, 2, "KillStreak");
                    return k >= 5 ? "PentaKill" : k == 4 ? "QuadraKill" : k == 3 ? "TripleKill" : "DoubleKill";
                case "Ace":
                    return IsMe(MiniJson.Str(ev, "Acer"), me) && wanted.Contains("Ace") ? "Ace" : null;
                case "FirstBlood":
                    return IsMe(MiniJson.Str(ev, "Recipient"), me) && wanted.Contains("FirstBlood") ? "FirstBlood" : null;
                case "DragonKill": return IsMe(killer, me) && wanted.Contains("DragonKill") ? "DragonKill" : null;
                case "BaronKill": return IsMe(killer, me) && wanted.Contains("BaronKill") ? "BaronKill" : null;
                case "HeraldKill": return IsMe(killer, me) && wanted.Contains("HeraldKill") ? "HeraldKill" : null;
                case "TurretKilled": return IsMe(killer, me) && wanted.Contains("TurretKilled") ? "TurretKill" : null;
                case "InhibKilled": return IsMe(killer, me) && wanted.Contains("InhibKilled") ? "InhibKill" : null;
            }
            return null;
        }

        // ─────────────────────────────────────────────
        //  CS2 / Dota 2 Game State Integration
        // ─────────────────────────────────────────────
        public const string GsiToken = "replaylite";
        readonly Dictionary<string, double> _gsiPrev = new Dictionary<string, double>();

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
            lock (_gsiPrev)
            {
                bool had = _gsiPrev.TryGetValue(key, out double prev);
                _gsiPrev[key] = now;
                return had ? now - prev : 0;
            }
        }

        public void HandleGsi(object j)
        {
            if (MiniJson.Str(j, "auth", "token") != GsiToken) return;
            var s = _settings();
            string game = MiniJson.Str(j, "provider", "name") ?? "";
            if (game.IndexOf("Counter-Strike", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                if (!s.AutoClipCs2) return;
                // 관전 중인 다른 플레이어 데이터는 무시
                if (MiniJson.Str(j, "player", "steamid") != MiniJson.Str(j, "provider", "steamid")) return;
                double rk = MiniJson.Num(j, -1, "player", "state", "round_kills");
                double mvps = MiniJson.Num(j, -1, "player", "match_stats", "mvps");
                double hp = MiniJson.Num(j, -1, "player", "state", "health");
                if (rk >= 0)
                {
                    double d = Delta("cs.rk", rk);
                    if (d > 0) Trigger(rk >= 5 ? "Ace" : rk >= 3 ? "Multi" + (int)rk : "Kill");
                }
                if (mvps >= 0 && Delta("cs.mvp", mvps) > 0) Trigger("MVP");
                if (hp >= 0)
                {
                    double d = Delta("cs.hp", hp);
                    if (hp == 0 && d < 0 && (s.LolEvents ?? "").Contains("Death")) Trigger("Death");
                }
            }
            else if (game.IndexOf("Dota", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                if (!s.AutoClipDota) return;
                double kills = MiniJson.Num(j, -1, "player", "kills");
                if (kills >= 0 && Delta("dota.k", kills) > 0)
                {
                    double streak = MiniJson.Num(j, 0, "player", "kill_streak");
                    Trigger(streak >= 5 ? "Multi5" : streak >= 3 ? "Multi" + (int)streak : "Kill");
                }
            }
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
                sb.AppendLine("    \"player\" \"1\"");
                sb.AppendLine("    \"hero\" \"1\"");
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
    }
}
