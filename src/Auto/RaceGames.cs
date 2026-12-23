using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace ReplayLite
{
    /// <summary>레이싱 게임이 알려 주는 내 차의 상태 (게임마다 다른 자리에서 같은 모양으로 옮겨 담음)</summary>
    public sealed class RaceState
    {
        public bool Live;            // 내가 직접 달리는 중 (메뉴 · 리플레이 · 관전 아님)
        public bool Race;            // 경주 (연습 · 예선 아님)
        public int Pos;              // 전체 순위 (0 = 모름)
        public int Laps;             // 끝낸 랩
        public double Best;          // 내 최고 랩 (초 · 0 이하 = 없음)
        public bool Finished;        // 결승선을 지남 (게임이 알려 주는 경우)
        public bool Chequered;       // 체커기 (그다음 랩을 끝내면 완주)
        public bool Pit;
        public double Damage = -1;   // 0~1, 늘어나면 충돌 (-1 = 모름)
        public int Hits = -1;        // 충돌 횟수 (늘어나면 충돌, -1 = 모름)
        public string Session = "";  // 바뀌면 처음부터 다시 봄
    }

    /// <summary>상태의 변화 → 이벤트. 출발 직후의 뒤섞임 · 순위가 잠깐 튀는 것은 거른다</summary>
    public sealed class RaceWatch
    {
        const double Settle = 10, Hold = 1;   // 출발 뒤 기다리는 시간 · 순위가 유지돼야 하는 시간(초)
        RaceState _p; DateTime _start, _cand; int _pos; double _best; bool _done; int _chqLap = -1;

        public List<string> Step(RaceState s, DateTime now)
        {
            var r = new List<string>();
            if (!s.Live) { if (_p != null) _p.Live = false; return r; }
            if (_p == null || _p.Session != s.Session || s.Laps < _p.Laps || s.Race != _p.Race)
            {
                _start = now; _pos = s.Pos; _cand = DateTime.MinValue; _best = s.Best > 0 ? s.Best : 0; _done = s.Finished; _chqLap = -1; _p = s; return r;
            }
            if (!_p.Live) { _pos = s.Pos; _cand = DateTime.MinValue; _start = now; }   // 일시 정지 · 메뉴에서 돌아옴

            // 완주
            bool fin = s.Finished;
            if (s.Chequered && !_p.Chequered) _chqLap = _p.Laps;
            if (s.Chequered && _chqLap >= 0 && s.Laps > _chqLap) fin = true;
            if (fin && !_done && s.Race) { _done = true; r.Add(s.Pos == 1 ? "RaceWin" : "RaceEnd"); }

            // 최고 랩 (첫 기록은 이벤트가 아님)
            if (s.Best > 0 && s.Best < 1e5)
            {
                if (_best > 0 && s.Best < _best - 0.0005) r.Add("BestLap");
                if (_best <= 0 || s.Best < _best) _best = s.Best;
            }

            // 순위 상승: 1초 넘게 유지될 때만
            if (s.Race && !_done && s.Pos > 0)
            {
                if (_pos <= 0 || s.Pos > _pos || s.Pit || (now - _start).TotalSeconds < Settle) { _pos = s.Pos; _cand = DateTime.MinValue; }
                else if (s.Pos < _pos)
                {
                    if (_cand == DateTime.MinValue) _cand = now;
                    else if ((now - _cand).TotalSeconds >= Hold) { _pos = s.Pos; _cand = DateTime.MinValue; r.Add("PosUp"); }
                }
                else _cand = DateTime.MinValue;
            }

            if ((s.Damage >= 0 && _p.Damage >= 0 && s.Damage - _p.Damage >= 0.05) || (s.Hits >= 0 && _p.Hits >= 0 && s.Hits > _p.Hits)) r.Add("Collision");
            _p = s;
            return r;
        }
    }

    /// <summary>공유 메모리로 자료를 내주는 레이싱 게임</summary>
    abstract class RaceMapFeed : MapFeed
    {
        readonly RaceWatch _w = new RaceWatch();
        protected abstract RaceState Read();
        public override void Tick()
        {
            RaceState s;
            try { s = Read(); } catch (ArgumentException) { s = null; }
            Connected = s != null;
            if (s != null) Step(s);
        }
        public void Step(RaceState s) { foreach (var t in _w.Step(s, C.Now)) C.Emit(t); }
        protected static int I(byte[] b, int o) => BitConverter.ToInt32(b, o);
        protected static float F(byte[] b, int o) => BitConverter.ToSingle(b, o);
        protected static double D(byte[] b, int o) => BitConverter.ToDouble(b, o);
        protected static double Ms(int v) => v <= 0 || v == int.MaxValue ? 0 : v / 1000.0;
    }

    /// <summary>아세토 코르사 · 컴페티치오네: 게임이 공개한 공유 메모리 (앞 252바이트가 같음)</summary>
    sealed class AcFeed : RaceMapFeed
    {
        readonly bool _acc; public AcFeed(bool acc) { _acc = acc; }
        protected override RaceState Read()
        {
            var g = Map(@"Local\acpmf_graphics", _acc ? 1588 : 296); var p = Map(@"Local\acpmf_physics", 580);
            return g == null || g.Length < (_acc ? 1528 : 280) ? null : Parse(g, p, _acc);
        }
        public static RaceState Parse(byte[] g, byte[] p, bool acc)
        {
            int laps = I(g, 132), total = I(g, 172), session = I(g, 8);
            var s = new RaceState
            {
                Live = I(g, 4) == 2, Race = session == 2, Pos = I(g, 136), Laps = laps, Best = Ms(I(g, 148)), Session = session.ToString(),
                Pit = I(g, 160) != 0 || I(g, acc ? 1236 : 276) != 0,
                Chequered = acc ? I(g, 1524) != 0 || I(g, 1224) == 5 : I(g, 268) == 5,
                Finished = !acc && total > 0 && laps >= total,
            };
            if (p != null && p.Length >= 244) { double d = 0; for (int i = 0; i < 5; i++) d += Math.Max(0, F(p, 224 + i * 4)); s.Damage = Math.Min(1, d / 100); }   // 부위별 피해를 더함
            return s;
        }
    }

    /// <summary>아세토 코르사 EVO</summary>
    sealed class AcEvoFeed : RaceMapFeed
    {
        protected override RaceState Read()
        {
            var g = Map(@"Local\acevo_pmf_graphics", 3200); var st = Map(@"Local\acevo_pmf_static", 64);
            return g == null || g.Length < 3122 || st == null || st.Length < 36 ? null : Parse(g, st);
        }
        public static RaceState Parse(byte[] g, byte[] st)
        {
            bool me = BitConverter.ToUInt64(g, 8) == BitConverter.ToUInt64(g, 24) && BitConverter.ToUInt64(g, 16) == BitConverter.ToUInt64(g, 32);
            int laps = I(g, 2384), total = I(g, 2544), session = I(st, 32); double dmg = 0; for (int i = 0; i < 5; i++) dmg += Math.Max(0, F(g, 1260 + i * 4));
            if (laps < 0 || laps > 10000 || I(g, 2388) < 0 || I(g, 2388) > 200) return null;   // 자리가 바뀐 새 버전
            return new RaceState { Live = I(g, 4) == 2 && me, Race = session == 1, Pos = I(g, 2388), Laps = laps, Best = Ms(I(g, 2400)), Chequered = I(g, 2404) == 8 || I(g, 2408) == 8, Finished = total > 0 && laps >= total, Pit = g[3119] != 0 || g[3120] != 0, Damage = Math.Min(1, dmg), Session = session.ToString() };
        }
    }

    /// <summary>iRacing: 공식 SDK 의 공유 메모리 (변수 이름과 자리를 게임이 직접 알려 줌)</summary>
    sealed class IRacingFeed : RaceMapFeed
    {
        protected override RaceState Read() { var h = Map(@"Local\IRSDKMemMapFileName", 112); return h == null || h.Length < 112 ? null : Parse((o, n) => Map(@"Local\IRSDKMemMapFileName", n, o)); }
        public static RaceState Parse(Func<long, int, byte[]> at)
        {
            var h = at(0, 112); if ((I(h, 4) & 1) == 0) return null;
            int nVars = I(h, 24), vOff = I(h, 28), nBuf = Math.Min(4, I(h, 32)), len = I(h, 36);
            if (nVars <= 0 || nVars > 4096 || len <= 0 || len > 1 << 20) return null;
            int best = 0; for (int i = 1; i < nBuf; i++) if (I(h, 48 + i * 16) > I(h, 48 + best * 16)) best = i;
            var vars = at(vOff, nVars * 144); var row = at(I(h, 48 + best * 16 + 4), len);
            if (vars == null || row == null || vars.Length < nVars * 144) return null;
            var map = new Dictionary<string, (int type, int off)>();
            for (int i = 0; i < nVars; i++) { int o = i * 144, e = o + 16; int n = 0; while (n < 32 && vars[e + n] != 0) n++; map[Encoding.ASCII.GetString(vars, e, n)] = (I(vars, o), I(vars, o + 4)); }
            double V(string k, double def = 0)
            {
                if (!map.TryGetValue(k, out var v) || v.off < 0 || v.off + 8 > row.Length + 7) return def;
                switch (v.type) { case 0: case 1: return row[v.off]; case 2: case 3: return I(row, v.off); case 4: return F(row, v.off); case 5: return D(row, v.off); default: return def; }
            }
            var info = at(I(h, 20), I(h, 16)); string yaml = info == null ? "" : Encoding.GetEncoding(28591).GetString(info);
            int num = (int)V("SessionNum"), state = (int)V("SessionState");
            var m = Regex.Match(yaml, @"SessionNum: " + num + @"\b[\s\S]{0,400}?SessionType: ([^\r\n]+)");
            return new RaceState
            {
                Live = V("IsOnTrack") != 0 && V("IsReplayPlaying") == 0, Race = m.Success && m.Groups[1].Value.Trim() == "Race", Pos = (int)V("PlayerCarPosition"), Laps = Math.Max(0, (int)V("LapCompleted")),
                Best = V("LapBestLapTime"), Chequered = state >= 5 || (((int)V("SessionFlags")) & 1) != 0, Pit = V("OnPitRoad") != 0,
                Hits = map.ContainsKey("PlayerCarMyIncidentCount") ? (int)V("PlayerCarMyIncidentCount") / 4 : -1, Session = num.ToString()
            };
        }
    }

    /// <summary>르망 얼티밋(공식 공유 메모리) · rFactor 2(공유 메모리 플러그인이 있을 때)</summary>
    sealed class RfFeed : RaceMapFeed
    {
        readonly bool _lmu; public RfFeed(bool lmu) { _lmu = lmu; }
        protected override RaceState Read()
        {
            var b = _lmu ? Map("LMU_Data", 2192 + 104 * 584) : Map("$rFactor2SMMP_Scoring$", 560 + 128 * 584);
            if (b == null || b.Length < 3000) return null;
            if (!_lmu && I(b, 0) != I(b, 4)) return null;   // 쓰는 중
            return _lmu ? Parse(b, 1632, 2192) : Parse(b, 12, 560);
        }
        public static RaceState Parse(byte[] b, int info, int cars)
        {
            int session = I(b, info + 64), n = I(b, info + 104); byte phase = b[info + 108];
            if (n < 0 || n > 128) return null;
            for (int i = 0; i < n; i++)
            {
                int o = cars + i * 584; if (o + 584 > b.Length || b[o + 196] == 0) continue;
                return new RaceState { Live = b[info + 115] != 0 && (sbyte)b[o + 197] == 0 && phase != 9, Race = session >= 10 && session <= 13, Pos = b[o + 199], Laps = BitConverter.ToInt16(b, o + 100), Best = D(b, o + 144), Finished = b[o + 103] == 1, Pit = b[o + 198] != 0, Session = session.ToString() };
            }
            return new RaceState { Session = session.ToString() };
        }
    }

    /// <summary>오토모빌리스타 2 · 프로젝트 카스 1 · 2 · 3: 게임이 공개한 공유 메모리</summary>
    sealed class PcarsFeed : RaceMapFeed
    {
        protected override RaceState Read() { var b = Map("$pcars2$", 7324) ?? Map("$pcars$", 7316); if (b == null || b.Length < 7284) return null; var s = Parse(b, out uint crash); if (s == null) return null; if (crash != _crash) { if (crash == 2 || crash == 4) _hits++; _crash = crash; } s.Hits = _hits; return s; }
        int _hits; uint _crash;
        public static RaceState Parse(byte[] b, out uint crash)
        {
            crash = 0; int ver = I(b, 0); if (ver < 5 || ver > 30) return null;
            int d = ver < 8 ? -4 : 0;   // 옛 판(프로젝트 카스 1)은 뒤쪽 칸이 4바이트 앞
            if (d == 0 && b.Length >= 7324 && (I(b, 7320) & 1) != 0) return null;   // 쓰는 중
            int i = I(b, 20), session = I(b, 12); if (i < 0 || i >= 64) return new RaceState { Session = session.ToString() };
            int o = 28 + i * 100; crash = (uint)I(b, 7280 + d);
            return new RaceState { Live = I(b, 8) == 2, Race = session == 5, Pos = I(b, o + 84), Laps = I(b, o + 88), Best = F(b, 6716 + d), Finished = I(b, 16) == 3, Session = session.ToString() };
        }
    }

    /// <summary>레이스룸: 공개 도메인 공유 메모리 API (3.x)</summary>
    sealed class RaceRoomFeed : RaceMapFeed
    {
        protected override RaceState Read() { var b = Map("$R3E", 2012); if (b == null || b.Length < 2012) return null; if (I(b, 0) != 3) { Note = "게임의 공유 메모리 버전이 다릅니다"; return null; } Note = ""; return Parse(b); }
        public static RaceState Parse(byte[] b) => new RaceState
        {
            Live = I(b, 20) == 0 && I(b, 24) == 0 && I(b, 28) == 0 && I(b, 1388) == 0, Race = I(b, 780) == 2, Pos = I(b, 988), Laps = Math.Max(0, I(b, 1028)), Best = F(b, 1068), Finished = I(b, 996) == 1, Session = I(b, 780).ToString(),
            Damage = F(b, 1992) >= 0 ? 1 - Math.Min(1, F(b, 1992)) : -1
        };
    }

    /// <summary>팰컨 BMS: 공개된 공유 메모리 (피격 · 충돌 · 탈출 · 착륙)</summary>
    sealed class BmsFeed : MapFeed
    {
        bool _has, _ground, _eject; int _coll; uint _dmg;
        public override void Tick() { var b = Map("FalconIntellivibeSharedMemoryArea", 52); Connected = b != null && b.Length >= 52; if (Connected) State(b); }
        public void State(byte[] b)
        {
            bool in3d = b[15] != 0, paused = b[16] != 0, ground = b[19] != 0, eject = b[14] != 0; int coll = BitConverter.ToInt32(b, 8); uint dmg = BitConverter.ToUInt32(b, 48);
            if (!in3d || paused) { _has = false; return; }
            if (_has)
            {
                if (eject && !_eject) C.Emit("Eject"); else if (coll > _coll) C.Emit("Crash"); else if (dmg != _dmg) C.Emit("Hit"); else if (ground && !_ground) C.Emit("Landing");
            }
            _has = true; _ground = ground; _eject = eject; _coll = coll; _dmg = dmg;
        }
    }

    /// <summary>유로 트럭 2 · 아메리칸 트럭: SCS 텔레메트리 플러그인(사용자가 설치)의 공유 메모리</summary>
    sealed class TruckFeed : MapFeed
    {
        int _del = -1, _fine = -1;
        public override void Tick() { var b = Map(@"Local\SCSTelemetry", 8, 4300); Connected = b != null && b.Length >= 5; Note = Connected ? "" : "텔레메트리 플러그인이 필요합니다"; if (Connected) State(b[3], b[4]); }
        public void State(byte delivered, byte fined)
        {
            if (_del >= 0) { if (delivered != _del) C.Emit("MissionDone"); if (fined != _fine) C.Emit("Collision"); }   // 값이 뒤집힐 때마다 한 번
            _del = delivered; _fine = fined;
        }
    }

    // ─────────────────────────────────────────────
    //  UDP 텔레메트리
    // ─────────────────────────────────────────────
    /// <summary>F1 2019 ~ F1 25: 이벤트 패킷 + (추월 이벤트가 없던 2019~22 형식은) 랩 자료의 순위</summary>
    public sealed class F1Feed : UdpFeed
    {
        protected override IPAddress Bind => IPAddress.Any;   // 콘솔 · 다른 PC 에서 보내는 것도
        int _pos; DateTime _cand;
        public override void Packet(byte[] p)
        {
            if (p.Length < 25) return;
            int fmt = p[0] | (p[1] << 8);
            if (fmt < 2019 || fmt > 2030) return;
            // 머리글 길이: 2019 = 23, 2020~22 = 24, 2023~ = 29 (gameYear · overallFrameIdentifier 가 늘어남)
            int hdr = fmt == 2019 ? 23 : fmt <= 2022 ? 24 : 29, id = p[fmt >= 2023 ? 6 : 5], me = p[fmt >= 2023 ? 27 : 22];
            if (id == 2 && fmt <= 2022) { Laps(p, fmt, hdr, me); return; }
            if (id != 3 || p.Length < hdr + 5) return;
            string code = Encoding.ASCII.GetString(p, hdr, 4); int d = hdr + 4;
            switch (code)
            {
                case "SSTA": _pos = 0; break;
                case "OVTK": if (p[d] == me) C.Emit("Overtake"); break;
                case "FTLP": if (p[d] == me) C.Emit("FastestLap"); break;
                case "RCWN": if (p[d] == me) C.Emit("RaceWin"); break;
                case "COLL": if (p.Length > d + 1 && (p[d] == me || p[d + 1] == me)) C.Emit("Collision"); break;
            }
        }
        void Laps(byte[] p, int fmt, int hdr, int me)
        {
            (int stride, int pos, int lap, int res) = fmt == 2019 ? (41, 32, 33, 40) : fmt == 2020 ? (53, 44, 45, 52) : (43, 24, 25, 36);
            int o = hdr + me * stride; if (o + stride > p.Length) return;
            int now = p[o + pos], lapNo = p[o + lap]; if (p[o + res] != 2 || lapNo < 2 || now == 0) { _pos = now; _cand = DateTime.MinValue; return; }
            if (_pos == 0 || now >= _pos) { _pos = now; _cand = DateTime.MinValue; return; }
            if (_cand == DateTime.MinValue) _cand = C.Now; else if ((C.Now - _cand).TotalSeconds >= 1) { _pos = now; _cand = DateTime.MinValue; C.Emit("Overtake"); }
        }
    }

    /// <summary>포르자 호라이즌 4 · 5 · 6, 모터스포츠: Data Out</summary>
    sealed class ForzaFeed : UdpFeed
    {
        readonly RaceWatch _w = new RaceWatch(); float _last = -1; int _lap = -1; bool _fin; string _key = "";
        public override void Packet(byte[] p)
        {
            int d = p.Length == 311 || p.Length == 331 ? 0 : p.Length == 324 ? 12 : -1; if (d < 0) return;
            float best = BitConverter.ToSingle(p, 284 + d), last = BitConverter.ToSingle(p, 288 + d), dist = BitConverter.ToSingle(p, 280 + d); int lap = BitConverter.ToUInt16(p, 300 + d), pos = p[302 + d];
            bool on = BitConverter.ToInt32(p, 0) == 1, race = on && pos > 0;
            string key = BitConverter.ToInt32(p, 212) + (race ? "r" : "f");
            if (key != _key || lap < _lap) { _key = key; _fin = false; _last = last; }
            // 결승: 랩 번호는 그대로인데 마지막 랩 기록이 바뀜 (게임이 '끝'을 따로 알려 주지 않음)
            else if (race && lap == _lap && last > 0 && _last >= 0 && last != _last) _fin = true;
            _last = last; _lap = lap;
            foreach (var t in _w.Step(new RaceState { Live = on, Race = race, Pos = pos, Laps = lap, Best = best, Finished = _fin, Session = key }, C.Now)) C.Emit(t);
        }
    }

    /// <summary>더트 랠리 1 · 2, 더트 4: 264바이트 UDP (스테이지 끝)</summary>
    sealed class DirtFeed : UdpFeed
    {
        float _last = -1;
        public override void Packet(byte[] p)
        {
            if (p.Length != 264) return;
            float last = BitConverter.ToSingle(p, 62 * 4);
            if (_last == 0 && last > 0) C.Emit("RaceEnd");
            _last = last;
        }
    }

    /// <summary>EA SPORTS WRC: 게임이 지원하는 사용자 정의 패킷 (스테이지 결과)</summary>
    sealed class WrcFeed : UdpFeed
    {
        ulong _uid;
        // 순서: packet_4cc(4) packet_uid(8) stage_current_time(4) stage_result_time(4) stage_result_time_penalty(4) stage_result_status(1)
        public override void Packet(byte[] p)
        {
            if (p.Length != 25 || Encoding.ASCII.GetString(p, 0, 4) != "SESE") return;
            ulong uid = BitConverter.ToUInt64(p, 4); if (uid == _uid && uid != 0) return; _uid = uid;
            if (p[24] == 1) C.Emit("RaceEnd"); else if (p[24] == 3) C.Emit("Crash");
        }

        /// <summary>게임 설정에 ReNow 항목을 더한다 (있던 것은 그대로, 원본은 .renow.bak)</summary>
        public static string Install(int port)
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), @"My Games\WRC\telemetry"), f = Path.Combine(dir, "config.json");
            if (!File.Exists(f)) throw new FileNotFoundException(I18n.T("게임을 한 번 실행한 뒤 다시 누르세요") + " (" + f + ")");
            string outp = Merge(File.ReadAllText(f, Encoding.UTF8).TrimStart('\uFEFF'), port);
            if (!File.Exists(f + ".renow.bak")) File.Copy(f, f + ".renow.bak");
            Directory.CreateDirectory(Path.Combine(dir, "udp"));
            File.WriteAllText(Path.Combine(dir, "udp", "renow.json"), "{\r\n  \"versions\": { \"schema\": 1, \"data\": 3 },\r\n  \"id\": \"renow\",\r\n  \"header\": { \"channels\": [ \"packet_4cc\", \"packet_uid\" ] },\r\n  \"packets\": [ { \"id\": \"session_end\", \"channels\": [ \"stage_current_time\", \"stage_result_time\", \"stage_result_time_penalty\", \"stage_result_status\" ] } ]\r\n}\r\n", new UTF8Encoding(false));
            File.WriteAllText(f, outp, new UTF8Encoding(false));
            return f;
        }
        public static string Merge(string json, int port)
        {
            var root = MiniJson.Obj(MiniJson.Parse(json)); var udp = MiniJson.Obj(MiniJson.Get(root, "udp")); var list = MiniJson.Arr(MiniJson.Get(udp, "packets"));
            if (list == null) throw new InvalidDataException(I18n.T("게임 설정 파일의 모양이 예상과 달라 바꾸지 않았습니다"));
            list.RemoveAll(p => MiniJson.Str(p, "structure") == "renow");
            list.Add(MiniJson.O("structure", "renow", "packet", "session_end", "ip", "127.0.0.1", "port", (double)port, "frequencyHz", 0.0, "bEnabled", true));
            return MiniJson.Write(root);
        }
    }

    /// <summary>렉페스트 2: 공식 텔레메트리 (내 상태 · 대파시킨 수 · 순위)</summary>
    sealed class Wreckfest2Feed : UdpFeed
    {
        int _status = -1, _wrecks, _frags;
        public override void Packet(byte[] p)
        {
            if (p.Length < 64 || BitConverter.ToUInt32(p, 0) != 1869769584 || p[4] != 0) return;
            byte fl = p[5]; if ((fl & (2 | 4)) != 0 || (fl & 32) == 0) { _status = -1; return; }   // 리플레이 · 관전 · 경기 밖
            int st = p[16], pos = p[20], wrecks = BitConverter.ToUInt16(p, 22), frags = BitConverter.ToUInt16(p, 24);
            if (_status >= 0)
            {
                if (st == 3 && _status != 3) C.EmitFirst(null, pos == 1 ? "RaceWin" : null, "RaceEnd");
                else if (st == 8 && _status != 8) C.Emit("Crash");
                if (wrecks > _wrecks || frags > _frags) C.Emit("Wreck");
            }
            _status = st; _wrecks = wrecks; _frags = frags;
        }
    }
}
