using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace ReplayLite.Tests
{
    static partial class Runner
    {
        // 레이싱 자료는 공개 문서의 자리표대로 시험이 직접 만든 것이다 (실제 게임에서 받은 것이 아님)
        static void T_RaceWatch()
        {
            var w = new RaceWatch(); var t = new DateTime(2026, 1, 1); RaceState S(int pos, int laps = 1, double best = 0, bool fin = false, bool chq = false, double dmg = 0, bool pit = false, bool live = true, bool race = true) => new RaceState { Live = live, Race = race, Pos = pos, Laps = laps, Best = best, Finished = fin, Chequered = chq, Damage = dmg, Pit = pit, Session = "2" };
            string R(double sec, RaceState s) => string.Join(",", w.Step(s, t.AddSeconds(sec)));
            Eq("", R(0, S(8, 0))); Eq("", R(3, S(5, 0))); Eq("", R(5, S(5, 0)), "출발 직후의 뒤섞임"); R(12, S(5, 0)); Eq("", R(20, S(4))); Eq("", R(20.2, S(5)), "잠깐 튄 순위"); Eq("", R(21, S(4))); Eq("PosUp", R(22.1, S(4))); Eq("", R(23, S(4)));
            Eq("", R(30, S(7)), "밀려남"); Eq("", R(40, S(3, pit: true)), "피트"); Eq("", R(60, S(3, 2, 90))); Eq("", R(61, S(3, 2, 90)), "첫 랩 기록"); Eq("BestLap", R(150, S(3, 3, 88.5))); Eq("", R(151, S(3, 3, 88.5))); Eq("Collision", R(160, S(3, 3, 88.5, dmg: 0.2))); Eq("", R(161, S(3, 3, 88.5, dmg: 0.21)));
            Eq("", R(200, S(1, 3, 88.5, live: false)), "일시 정지"); Eq("", R(210, S(1, 3, 88.5, dmg: 0.21)), "돌아온 뒤 순위는 새 기준"); Eq("", R(230, S(1, 3, 88.5, chq: true, dmg: 0.21)), "체커기만"); Eq("RaceWin", R(231, S(1, 4, 88.5, chq: true, dmg: 0.21))); Eq("", R(232, S(1, 4, 88.5, fin: true, chq: true, dmg: 0.21)), "한 번만");
            w = new RaceWatch(); R(0, S(3, 5)); Eq("RaceWin", R(1, S(1, 6, chq: true)), "체커기와 랩이 같은 때"); w = new RaceWatch(); R(0, S(3, 5)); Eq("RaceEnd", R(1, S(3, 6, fin: true))); w = new RaceWatch(); Eq("", R(0, S(1, 6, fin: true)), "끝난 뒤에 붙음"); w = new RaceWatch(); R(0, S(3, 5, race: false)); Eq("", R(1, S(1, 5, fin: true, race: false)), "연습"); 
        }

        static void T_RaceReaders()
        {
            byte[] g = new byte[296], p = new byte[580]; Put(g, 4, 2); Put(g, 8, 2); Put(g, 132, 3); Put(g, 136, 2); Put(g, 148, 91234); Put(g, 172, 5); Put(p, 224, 12f); Put(p, 240, 8f); var s = AcFeed.Parse(g, p, false); Eq(true, s.Live && s.Race && !s.Finished); Eq(2, s.Pos); Eq(3, s.Laps); Eq(91.234, s.Best); Eq(true, Math.Abs(s.Damage - 0.2) < 1e-6); Put(g, 132, 5); Eq(true, AcFeed.Parse(g, p, false).Finished); Put(g, 4, 1); Eq(false, AcFeed.Parse(g, null, false).Live, "리플레이");
            g = new byte[1588]; Put(g, 4, 2); Put(g, 8, 2); Put(g, 136, 4); Put(g, 148, int.MaxValue); Put(g, 1524, 1); s = AcFeed.Parse(g, null, true); Eq(true, s.Chequered); Eq(0.0, s.Best, "기록 없음"); Eq(4, s.Pos);
            g = new byte[3200]; var st = new byte[64]; Put(st, 32, 1); Put(g, 4, 2); Put(g, 8, 7ul); Put(g, 24, 7ul); Put(g, 2384, 4); Put(g, 2388, 1); Put(g, 2400, 100500); Put(g, 2544, 5); s = AcEvoFeed.Parse(g, st); Eq(true, s.Live && s.Race); Eq(100.5, s.Best); Put(g, 8, 8ul); Eq(false, AcEvoFeed.Parse(g, st).Live, "다른 차를 보는 중"); Put(g, 2388, 12345678); Eq(null, AcEvoFeed.Parse(g, st), "자리가 바뀐 버전");
            foreach (var ver in new[] { 5, 9, 14 }) { int d = ver == 5 ? -4 : 0; var b = new byte[7324]; Put(b, 0, ver); Put(b, 8, 2); Put(b, 12, 5); Put(b, 16, 3); Put(b, 20, 2); int o = 28 + 200; Put(b, o + 84, 1); Put(b, o + 88, 6); Put(b, 6716 + d, 77.5f); Put(b, 7280 + d, 4); s = PcarsFeed.Parse(b, out uint crash); Eq(true, s.Live && s.Race && s.Finished, "pcars v" + ver); Eq(1, s.Pos); Eq(6, s.Laps); Eq(77.5, s.Best); Eq(4u, crash); if (ver != 5) { Put(b, 7320, 3); Eq(null, PcarsFeed.Parse(b, out _), "쓰는 중"); } }
            var r = new byte[2012]; Put(r, 0, 3); Put(r, 780, 2); Put(r, 988, 1); Put(r, 996, 1); Put(r, 1028, 9); Put(r, 1068, 66.6f); Put(r, 1992, 0.75f); s = RaceRoomFeed.Parse(r); Eq(true, s.Live && s.Race && s.Finished); Eq(9, s.Laps); Eq(0.25, s.Damage); Put(r, 28, 1); Eq(false, RaceRoomFeed.Parse(r).Live, "리플레이");
            foreach (var (info, cars, len) in new[] { (1632, 2192, 2192 + 104 * 584), (12, 560, 560 + 128 * 584) }) { var b = new byte[len]; Put(b, info + 64, 10); Put(b, info + 104, 2); b[info + 108] = 5; b[info + 115] = 1; int o = cars + 584; b[o + 196] = 1; b[o + 199] = 3; Put(b, o + 100, (short)7); Put(b, o + 144, 120.25); b[o + 103] = 1; s = RfFeed.Parse(b, info, cars); Eq(true, s.Live && s.Race && s.Finished); Eq(3, s.Pos); Eq(7, s.Laps); Eq(120.25, s.Best); b[o + 196] = 0; Eq(false, RfFeed.Parse(b, info, cars).Live, "내 차 없음"); Put(b, info + 104, 9999); Eq(null, RfFeed.Parse(b, info, cars)); }
            // iRacing: 변수 표를 게임이 알려 주는 모양
            var names = new[] { ("IsOnTrack", 1), ("IsReplayPlaying", 1), ("PlayerCarPosition", 2), ("LapCompleted", 2), ("LapBestLapTime", 4), ("SessionState", 2), ("SessionFlags", 3), ("SessionNum", 2), ("PlayerCarMyIncidentCount", 2), ("OnPitRoad", 1) }; string yaml = "SessionInfo:\n Sessions:\n - SessionNum: 0\n   SessionLaps: unlimited\n   SessionType: Practice\n - SessionNum: 1\n   SessionType: Race\n"; int vOff = 112 + yaml.Length, rOff = vOff + names.Length * 144; var m = new byte[rOff + 128]; Put(m, 0, 2); Put(m, 4, 1); Put(m, 16, yaml.Length); Put(m, 20, 112); Put(m, 24, names.Length); Put(m, 28, vOff); Put(m, 32, 2); Put(m, 36, 64); Put(m, 48, 5); Put(m, 52, rOff + 64); Put(m, 64, 9); Put(m, 68, rOff); Put(m, 112, yaml);
            for (int i = 0; i < names.Length; i++) { Put(m, vOff + i * 144, names[i].Item2); Put(m, vOff + i * 144 + 4, i * 4); Put(m, vOff + i * 144 + 16, names[i].Item1); } m[rOff] = 1; Put(m, rOff + 8, 2); Put(m, rOff + 12, 4); Put(m, rOff + 16, 81.5f); Put(m, rOff + 20, 5); Put(m, rOff + 28, 1); Put(m, rOff + 32, 9);
            s = IRacingFeed.Parse((o, n) => m.Skip((int)o).Take(n).ToArray()); Eq(true, s.Live && s.Race && s.Chequered); Eq(2, s.Pos); Eq(4, s.Laps); Eq(81.5, s.Best); Eq(2, s.Hits); Put(m, 4, 0); Eq(null, IRacingFeed.Parse((o, n) => m.Skip((int)o).Take(n).ToArray()), "끊김");
            var f = B("bms", new BmsFeed()); byte[] M(int coll, byte eject, byte ground, uint dmg, byte in3d = 1) { var b = new byte[52]; Put(b, 8, coll); b[14] = eject; b[15] = in3d; b[19] = ground; Put(b, 48, dmg); return b; } f.F.State(M(0, 0, 1, 0)); f.F.State(M(0, 0, 0, 0)); f.F.State(M(0, 0, 0, 55)); f.F.State(M(0, 0, 1, 55)); f.F.State(M(1, 0, 1, 55)); f.F.State(M(1, 1, 1, 55)); f.F.State(M(0, 0, 0, 0, 0)); f.F.State(M(5, 0, 1, 9)); Eq("Hit,Landing,Crash,Eject", f.Take());
            var e = B("ets2", new TruckFeed()); e.F.State(1, 0); e.F.State(0, 0); e.F.State(0, 1); e.F.State(0, 1); Eq("MissionDone,Collision", e.Take());
        }

        static void T_F1()
        {
            var b = B("f1", new F1Feed()); byte[] Ev(int fmt, int me, string code, params byte[] d) { int h = fmt == 2019 ? 23 : fmt <= 2022 ? 24 : 29; var p = new byte[h + 16]; Put(p, 0, (ushort)fmt); p[fmt >= 2023 ? 6 : 5] = 3; p[fmt >= 2023 ? 27 : 22] = (byte)me; Put(p, h, code); d.CopyTo(p, h + 4); return p; }
            // racehub-io/f1-telemetry-client 의 실제 패킷 앞부분 (F1 23, 10번 차가 8번을 추월, 나는 9번)
            var real = new byte[45]; new byte[] { 231, 7, 23, 1, 2, 1, 3, 24, 137, 123, 238, 14, 99, 59, 225, 18, 225, 25, 66, 214, 0, 0, 0, 214, 0, 0, 0, 9, 255, 79, 86, 84, 75, 10, 8 }.CopyTo(real, 0); b.F.Packet(real); Eq("", b.Take(), "남의 추월"); real[27] = 10; b.F.Packet(real); Eq("Overtake", b.Take());
            foreach (var y in new[] { 2019, 2020, 2021, 2022, 2023, 2024, 2025 }) { b.F.Packet(Ev(y, 5, "FTLP", 5)); b.F.Packet(Ev(y, 5, "RCWN", 5)); b.F.Packet(Ev(y, 5, "RCWN", 6)); Eq("FastestLap,RaceWin", b.Take(), y.ToString()); }
            b.F.Packet(Ev(2024, 3, "COLL", 1, 3)); b.F.Packet(Ev(2024, 3, "COLL", 1, 2)); Eq("Collision", b.Take()); b.F.Packet(Ev(2018, 5, "RCWN", 5)); b.F.Packet(new byte[10]); b.F.Packet(new byte[264]); b.F.Packet(Ev(2025, 5, "XXXX", 5)); Eq("", b.Take(), "모르는 것");
            // 추월 이벤트가 없던 형식: 순위로
            byte[] Lap(int fmt, int me, int pos, int lap, int res = 2) { int h = fmt == 2019 ? 23 : 24; var (st, a, l, r) = fmt == 2019 ? (41, 32, 33, 40) : fmt == 2020 ? (53, 44, 45, 52) : (43, 24, 25, 36); var p = new byte[h + st * 22]; Put(p, 0, (ushort)fmt); p[5] = 2; p[22] = (byte)me; int o = h + me * st; p[o + a] = (byte)pos; p[o + l] = (byte)lap; p[o + r] = (byte)res; return p; }
            foreach (var y in new[] { 2019, 2020, 2022 }) { b.F.Packet(Ev(y, 4, "SSTA")); b.F.Packet(Lap(y, 4, 9, 1)); b.F.Packet(Lap(y, 4, 6, 1)); b.F.Packet(Lap(y, 4, 6, 2)); b.F.Packet(Lap(y, 4, 5, 2)); Eq("", b.Take(), "첫 랩 · 잠깐"); b.Now = b.Now.AddSeconds(1.2); b.F.Packet(Lap(y, 4, 5, 2)); Eq("Overtake", b.Take(), y.ToString()); b.F.Packet(Lap(y, 4, 1, 3, 7)); b.Now = b.Now.AddSeconds(2); b.F.Packet(Lap(y, 4, 1, 3, 7)); Eq("", b.Take(), "리타이어 뒤"); }
        }

        static void T_UdpGames()
        {
            foreach (int len in new[] { 311, 324, 331 })
            {
                int d = len == 324 ? 12 : 0; var b = B("forza", new ForzaFeed()); void P(int pos, int lap, float last, float best, int on = 1) { b.Now = b.Now.AddSeconds(15); for (int i = 0; i < 2; i++) { var p = new byte[len]; Put(p, 0, on); Put(p, 212, 77); Put(p, 284 + d, best); Put(p, 288 + d, last); Put(p, 300 + d, (ushort)lap); p[302 + d] = (byte)pos; b.F.Packet(p); b.Now = b.Now.AddSeconds(1.1); } }
                P(0, 0, 0, 0); Eq("", b.Take(), "자유 주행"); P(5, 0, 0, 0); P(4, 0, 0, 0); P(3, 1, 90, 90); P(3, 2, 88, 88); Eq("PosUp,PosUp,BestLap", b.Take(), len + ""); P(1, 2, 87.5f, 87.5f); Eq("BestLap,RaceWin", string.Join(",", b.Take().Split(',').OrderBy(x => x)), len + " 결승"); P(1, 2, 87.5f, 87.5f, 0); b.F.Packet(new byte[232]); Eq("", b.Take());
            }
            var r = B("dirt", new DirtFeed()); void D(float v) { var p = new byte[264]; Put(p, 248, v); r.F.Packet(p); } D(200); D(0); D(0); D(231.5f); D(231.5f); Eq("RaceEnd", r.Take()); r.F.Packet(new byte[263]);
            var w = B("wrc", new WrcFeed()); void S(byte status, ulong id, string cc = "SESE") { var p = new byte[25]; Put(p, 0, cc); Put(p, 4, id); p[24] = status; w.F.Packet(p); } S(1, 1); S(1, 1); S(3, 2); S(4, 3); S(1, 4, "SESS"); Eq("RaceEnd,Crash", w.Take());
            string merged = WrcFeed.Merge("{\"schema\":2,\"udp\":{\"packets\":[{\"structure\":\"wrc\",\"packet\":\"session_update\",\"ip\":\"127.0.0.1\",\"port\":20777,\"frequencyHz\":-1,\"bEnabled\":false}]},\"lcd\":{\"bDisplayGears\":true}}", 20790); var j = J(merged); var ps = MiniJson.Arr(MiniJson.Get(j, "udp", "packets")); Eq(2, ps.Count); Eq(false, MiniJson.Bool(ps[0], true, "bEnabled")); Eq(true, MiniJson.Bool(j, false, "lcd", "bDisplayGears"), "다른 설정 그대로"); Eq(2, MiniJson.Arr(MiniJson.Get(J(WrcFeed.Merge(merged, 20791)), "udp", "packets")).Count, "두 번 눌러도 하나");
            var f = B("wreckfest2", new Wreckfest2Feed()); void K(byte st, byte pos, int wrecks, int frags, byte fl = 32) { var p = new byte[1218]; Put(p, 0, 1869769584u); p[5] = fl; p[16] = st; p[20] = pos; Put(p, 22, (ushort)wrecks); Put(p, 24, (ushort)frags); f.F.Packet(p); } K(2, 5, 1, 0); K(2, 4, 2, 0); K(2, 4, 2, 0); K(3, 1, 2, 0); K(3, 1, 2, 0); Eq("Wreck,RaceWin", f.Take()); K(2, 4, 0, 0, 0); K(2, 4, 0, 0); K(8, 9, 0, 0); K(2, 1, 5, 5, 34); K(3, 1, 9, 9, 36); Eq("Crash", f.Take(), "리플레이 · 관전 무시");
            var l = B("lfs", new LfsFeed()); byte[] I(int len, int type, int plid) { var p = new byte[len]; p[0] = (byte)(len / 4); p[1] = (byte)type; p[3] = (byte)plid; return p; } var me = I(76, 21, 7); l.F.Packet(me); var ai = I(76, 21, 8); ai[5] = 2; l.F.Packet(ai); var re = I(76, 21, 9); re[5] = 4; l.F.Packet(re); void L(int id, uint ms) { var p = I(20, 24, id); Put(p, 4, ms); l.F.Packet(p); } L(7, 90000); L(8, 50000); L(7, 89000); Eq("BestLap", l.Take()); var x = I(84, 35, 9); l.F.Packet(x); x = I(84, 35, 7); l.F.Packet(x); x[80] = 4; l.F.Packet(x); Eq("RaceWin,RaceEnd", l.Take()); var c = I(44, 50, 0); Put(c, 4, (ushort)120); c[12] = 7; c[28] = 8; l.F.Packet(c); Put(c, 4, (ushort)20); l.F.Packet(c); Eq("Collision", l.Take(), "살짝 닿은 것은 무시");
            var xp = B("xplane", new XPlaneFeed()); xp.F.Value(1); xp.F.Value(0); xp.F.Value(1); xp.F.Value(1); Eq("Crash", xp.Take());
        }
    }
}
