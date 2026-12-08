using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Threading;

namespace ReplayLite
{
    /// <summary>
    /// 자동 클립 추가 게임:
    ///  - Rocket League: Psyonix 공식 Stats API (게임이 로컬 WebSocket 으로 이벤트를 보냄 · TAStatsAPI.ini 로 켬)
    ///  - F1 22 ~ F1 25: 게임의 UDP 텔레메트리 (게임 설정 › 텔레메트리 › UDP 켜기, 포트 20777)
    /// </summary>
    public sealed partial class GameEvents
    {
        public static readonly (string key, string name)[] RlEventList =
        {
            ("Goal", "골"), ("Assist", "어시스트"), ("Save", "세이브"), ("EpicSave", "에픽 세이브"), ("Demolish", "데몰리션"),
            ("HatTrick", "해트트릭"), ("AerialGoal", "공중 골"), ("Win", "승리"), ("Shot", "슈팅"),
        };
        public static readonly (string key, string name)[] F1EventList =
        {
            ("Overtake", "추월"), ("FastestLap", "최고 랩"), ("RaceWin", "우승"), ("Collision", "충돌"),
        };

        Thread _rlThread, _f1Thread;
        UdpClient _f1Udp;

        void StartMore(AppSettings s)
        {
            if (s.AutoClipRl) { _rlThread = new Thread(RlLoop) { IsBackground = true, Name = "Rocket League events" }; _rlThread.Start(); }
            if (s.AutoClipF1) { _f1Thread = new Thread(F1Loop) { IsBackground = true, Name = "F1 telemetry" }; _f1Thread.Start(); }
        }

        void StopMore()
        {
            try { _f1Udp?.Close(); } catch { }
            _f1Udp = null;
            _rlThread?.Join(2500); _rlThread = null;
            _f1Thread?.Join(2500); _f1Thread = null;
            _st.RlConnected = false; _st.F1Listening = false; _st.F1Receiving = false;
        }

        static HashSet<string> Wanted(string csv) => new HashSet<string>((csv ?? "").Split(',').Select(x => x.Trim()).Where(x => x.Length > 0), StringComparer.OrdinalIgnoreCase);

        // ─────────────────────────────────────────────
        //  Rocket League Stats API
        // ─────────────────────────────────────────────
        void RlLoop()
        {
            while (!_stop)
            {
                if (Process.GetProcessesByName("RocketLeague").Length == 0)
                {
                    _st.RlConnected = false;
                    for (int i = 0; i < 30 && !_stop; i++) Thread.Sleep(100);
                    continue;
                }
                var s = _settings();
                // 문서마다 WebSocket 포트가 다르게 적혀 있다 (WebPort 49124 / Port 49123) → 설정한 포트 먼저, 그다음 둘 다 시도
                foreach (int port in new[] { s.RlPort, 49124, 49123 }.Where(p => p > 0).Distinct())
                {
                    if (_stop) break;
                    try { RlSession(port); }
                    catch (Exception ex) when (!(ex is ThreadAbortException))
                    {
                        var e0 = ex is AggregateException ? ex.InnerException ?? ex : ex; string msg = (e0.InnerException ?? e0).Message;
                        if (_st.RlConnected) Log.Write("Rocket League 연결 끊김: " + msg);
                        else if (msg != _rlLastErr) { _rlLastErr = msg; Log.Write($"Rocket League Stats API 연결 실패 (포트 {port}): " + msg); }
                    }
                    _st.RlConnected = false;
                }
                for (int i = 0; i < 30 && !_stop; i++) Thread.Sleep(100);
            }
        }

        void RlSession(int port)
        {
            using (var ws = new ClientWebSocket())
            {
                var cts = new CancellationTokenSource(2000);
                ws.ConnectAsync(new Uri($"ws://127.0.0.1:{port}"), cts.Token).Wait();
                _st.RlConnected = true;
                Log.Write("Rocket League Stats API 연결: 포트 " + port);
                _rlMe = null; _rlTeam = -1;
                var buf = new byte[64 * 1024];
                var ms = new MemoryStream();
                while (!_stop && ws.State == WebSocketState.Open)
                {
                    var rt = ws.ReceiveAsync(new ArraySegment<byte>(buf), CancellationToken.None);
                    // 1초마다 끝낼지 확인 (경기 밖에서는 메시지가 거의 없다)
                    while (!rt.Wait(1000)) { if (_stop) { try { ws.Abort(); } catch { } return; } }
                    var r = rt.Result;
                    if (r.MessageType == WebSocketMessageType.Close) return;
                    ms.Write(buf, 0, r.Count);
                    if (!r.EndOfMessage) continue;
                    string text = Encoding.UTF8.GetString(ms.ToArray()); ms.SetLength(0);
                    try { RlMessage(text); } catch (Exception ex) { Log.Write("Rocket League 메시지 오류: " + ex.Message); }
                }
            }
        }

        string _rlMe, _rlLastErr; int _rlTeam = -1;   // 직접 플레이하는 차 (경기마다 다시 잡음)

        void RlMessage(string text)
        {
            var j = MiniJson.Parse(text);
            string ev = MiniJson.Str(j, "Event") ?? MiniJson.Str(j, "event");
            object data = MiniJson.Get(j, "Data") ?? MiniJson.Get(j, "data");
            if (data is string ds && ds.Length > 0 && (ds[0] == '{' || ds[0] == '[')) data = MiniJson.Parse(ds);   // Data 가 JSON 문자열로 오는 경우
            if (ev == null || data == null) return;
            var s = _settings();
            var want = Wanted(s.RlEvents);
            bool Me(object p) => p != null && _rlMe != null && string.Equals(MiniJson.Str(p, "Name"), _rlMe, StringComparison.Ordinal)
                                 && (_rlTeam < 0 || (int)MiniJson.Num(p, -1, "TeamNum") == _rlTeam);
            switch (ev)
            {
                case "UpdateState":
                    // 직접 플레이할 때 카메라가 보는 차 = 나 (리플레이 · 관전 화면 전환은 무시)
                    if (MiniJson.Bool(data, false, "Game", "bReplay")) return;
                    if (MiniJson.Bool(data, false, "Game", "bHasTarget"))
                    {
                        string n = MiniJson.Str(data, "Game", "Target", "Name");
                        if (!string.IsNullOrEmpty(n) && n != _rlMe && _rlMe == null) { _rlMe = n; _rlTeam = (int)MiniJson.Num(data, -1, "Game", "Target", "TeamNum"); Log.Write("Rocket League 플레이어: " + n); }
                    }
                    break;
                case "MatchCreated": case "MatchInitialized":
                    _rlMe = null; _rlTeam = -1;
                    break;
                case "GoalScored":
                    if (Me(MiniJson.Get(data, "Scorer")) && want.Contains("Goal")) Trigger("Goal");
                    else if (Me(MiniJson.Get(data, "Assister")) && want.Contains("Assist")) Trigger("Assist");
                    break;
                case "StatfeedEvent":
                {
                    if (!Me(MiniJson.Get(data, "MainTarget"))) break;
                    string name = (MiniJson.Str(data, "EventName") ?? "").Replace(" ", "");
                    string tag =
                        name.IndexOf("EpicSave", StringComparison.OrdinalIgnoreCase) >= 0 ? "EpicSave" :
                        name.IndexOf("Save", StringComparison.OrdinalIgnoreCase) >= 0 ? "Save" :
                        name.IndexOf("Demo", StringComparison.OrdinalIgnoreCase) >= 0 ? "Demolish" :
                        name.IndexOf("HatTrick", StringComparison.OrdinalIgnoreCase) >= 0 ? "HatTrick" :
                        name.IndexOf("Aerial", StringComparison.OrdinalIgnoreCase) >= 0 ? "AerialGoal" :
                        name.Equals("Shot", StringComparison.OrdinalIgnoreCase) || name.Equals("ShotOnGoal", StringComparison.OrdinalIgnoreCase) ? "Shot" : null;
                    // 골 · 어시스트는 GoalScored 에서 이미 잡는다
                    if (tag != null && want.Contains(tag)) Trigger(tag);
                    break;
                }
                case "MatchEnded":
                    if (_rlTeam >= 0 && (int)MiniJson.Num(data, -2, "WinnerTeamNum") == _rlTeam && want.Contains("Win")) Trigger("Win");
                    break;
                case "MatchDestroyed":
                    _rlMe = null; _rlTeam = -1;
                    break;
            }
        }

        /// <summary>문서\My Games\Rocket League\TAGame\Config\TAStatsAPI.ini 에 Stats API 를 켠다 (있는 값은 이 세 줄만 바꿈). 반환: 파일 경로</summary>
        public static string InstallRlConfig(int webPort)
        {
            string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            string root = Path.Combine(docs, "My Games", "Rocket League");
            if (!Directory.Exists(root)) throw new DirectoryNotFoundException(I18n.T("Rocket League 를 한 번 실행한 뒤 다시 누르세요 (문서\\My Games\\Rocket League 가 없음)."));
            string dir = Path.Combine(root, "TAGame", "Config");
            Directory.CreateDirectory(dir);
            string f = Path.Combine(dir, "TAStatsAPI.ini");
            var want = new Dictionary<string, string> { { "Port", "49123" }, { "WebPort", webPort > 0 ? webPort.ToString() : "49124" }, { "PacketSendRate", "10" } };
            var lines = File.Exists(f) ? File.ReadAllLines(f).ToList() : new List<string>();
            const string sec = "[TAGame.MatchStatsExporter_TA]";
            int si = lines.FindIndex(l => l.Trim().Equals(sec, StringComparison.OrdinalIgnoreCase));
            if (si < 0) { if (lines.Count > 0 && lines[lines.Count - 1].Trim().Length > 0) lines.Add(""); lines.Add(sec); si = lines.Count - 1; }
            int end = si + 1;
            while (end < lines.Count && !lines[end].TrimStart().StartsWith("[")) end++;
            foreach (var kv in want)
            {
                int k = -1;
                for (int i = si + 1; i < end; i++) if (lines[i].Split('=')[0].Trim().Equals(kv.Key, StringComparison.OrdinalIgnoreCase)) { k = i; break; }
                if (k >= 0) lines[k] = kv.Key + "=" + kv.Value;
                else { lines.Insert(end, kv.Key + "=" + kv.Value); end++; }
            }
            File.WriteAllLines(f, lines);
            return f;
        }

        // ─────────────────────────────────────────────
        //  F1 22 ~ 25 UDP 텔레메트리 (이벤트 패킷만 봄)
        // ─────────────────────────────────────────────
        void F1Loop()
        {
            var s0 = _settings();
            int port = s0.F1Port > 0 ? s0.F1Port : 20777;
            try
            {
                _f1Udp = new UdpClient();
                _f1Udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                _f1Udp.Client.Bind(new IPEndPoint(IPAddress.Any, port));
                _f1Udp.Client.ReceiveTimeout = 1000;
                _st.F1Listening = true;
            }
            catch (Exception ex) { Log.Write($"F1 텔레메트리 포트 {port} 열기 실패: " + ex.Message); _st.F1Listening = false; return; }
            var ep = new IPEndPoint(IPAddress.Any, 0);
            DateTime lastPacket = DateTime.MinValue;
            while (!_stop)
            {
                byte[] p;
                try { p = _f1Udp.Receive(ref ep); }
                catch (SocketException) { _st.F1Receiving = (DateTime.Now - lastPacket).TotalSeconds < 5; continue; }
                catch (ObjectDisposedException) { break; }
                lastPacket = DateTime.Now; _st.F1Receiving = true;
                try { F1Packet(p); } catch (Exception ex) { Log.Write("F1 패킷 오류: " + ex.Message); }
            }
            _st.F1Listening = false;
        }

        void F1Packet(byte[] p)
        {
            if (p.Length < 24) return;
            int fmt = p[0] | (p[1] << 8);
            if (fmt < 2021 || fmt > 2030) return;
            // 머리글: F1 23 부터 gameYear · overallFrameIdentifier 가 들어가 29바이트, 그 전은 24바이트
            bool big = fmt >= 2023;
            int hdr = big ? 29 : 24, idOff = big ? 6 : 5, carOff = hdr - 2;
            if (p.Length < hdr + 5 || p[idOff] != 3) return;        // 3 = 이벤트 패킷
            int me = p[carOff];
            string code = Encoding.ASCII.GetString(p, hdr, 4);
            int d = hdr + 4;
            var want = Wanted(_settings().F1Events);
            switch (code)
            {
                case "OVTK": if (p[d] == me && want.Contains("Overtake")) Trigger("Overtake"); break;
                case "FTLP": if (p[d] == me && want.Contains("FastestLap")) Trigger("FastestLap"); break;
                case "RCWN": if (p[d] == me && want.Contains("RaceWin")) Trigger("RaceWin"); break;
                case "COLL": if (p.Length > d + 1 && (p[d] == me || p[d + 1] == me) && want.Contains("Collision")) Trigger("Collision"); break;
            }
        }
    }
}
