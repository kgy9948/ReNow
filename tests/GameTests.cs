using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace ReplayLite.Tests
{
    static partial class Runner
    {
        // ── LoL ──
        static void T_Lol()
        {
            var me = LolFeed.Names("Riot Tuxedo#KR1", J("[{\"riotId\":\"Riot Tuxedo#KR1\",\"riotIdGameName\":\"Riot Tuxedo\",\"summonerName\":\"Riot Tuxedo\",\"championName\":\"Annie\"},{\"riotId\":\"Riot Gene#NA1\",\"championName\":\"Ashe\"},{\"error\":\"x\"}]"));
            Eq(true, me.Contains("Annie") && me.Contains("Riot Tuxedo"), "이름 모양"); Eq(0, LolFeed.Names("", J("[]")).Count, "관전 = 나 없음");
            Eq(false, LolFeed.Names("A#1", J("[{\"riotId\":\"A#1\",\"championName\":\"Ashe\"},{\"riotId\":\"B#1\",\"championName\":\"Ashe\"}]")).Contains("Ashe"), "같은 챔피언 둘");
            var all = new HashSet<string>(GameDef.Get("lol").Events.Select(e => e.key)); string T(string j, HashSet<string> w = null, HashSet<string> m = null) => LolFeed.Tag(J(j), m ?? me, w ?? all);
            Eq("Kill", T("{\"EventID\":0,\"EventName\":\"ChampionKill\",\"EventTime\":0.0,\"VictimName\":\"Riot Gene\",\"KillerName\":\"Riot Tuxedo\",\"Assisters\":[\"Player 1\"]}"));
            Eq("Death", T("{\"EventName\":\"ChampionKill\",\"VictimName\":\"Riot Tuxedo\",\"KillerName\":\"Riot Gene\",\"Assisters\":[]}"));
            Eq("Assist", T("{\"EventName\":\"ChampionKill\",\"VictimName\":\"Riot Gene\",\"KillerName\":\"Player 1\",\"Assisters\":[\"Riot Tuxedo\"]}"));
            Eq(null, T("{\"EventName\":\"ChampionKill\",\"VictimName\":\"Riot Gene\",\"KillerName\":\"Player 1\",\"Assisters\":[\"Player 2\"]}"), "남의 킬"); Eq(null, T("{\"EventName\":\"ChampionKill\",\"VictimName\":\"Riot Gene\",\"KillerName\":\"Riot Tuxedo\"}", null, new HashSet<string>()), "관전");
            Eq("DragonKill", T("{\"EventName\":\"DragonKill\",\"DragonType\":\"Elder\",\"Stolen\":\"False\",\"KillerName\":\"Riot Tuxedo\",\"Assisters\":[]}")); Eq("Steal", T("{\"EventName\":\"DragonKill\",\"Stolen\":\"True\",\"KillerName\":\"Riot Tuxedo\"}")); Eq("Steal", T("{\"EventName\":\"BaronKill\",\"Stolen\":true,\"KillerName\":\"Riot Tuxedo\"}"), "불 값");
            Eq("BaronKill", T("{\"EventName\":\"BaronKill\",\"Stolen\":\"True\",\"KillerName\":\"Riot Tuxedo\"}", new HashSet<string> { "BaronKill" }), "스틸을 끄면 바론"); Eq(null, T("{\"EventName\":\"BaronKill\",\"Stolen\":\"True\",\"KillerName\":\"Riot Gene\"}"), "남이 뺏음");
            Eq("HordeKill", T("{\"Assisters\":[],\"EventID\":9,\"EventName\":\"HordeKill\",\"EventTime\":375.3779296875,\"KillerName\":\"Riot Tuxedo\",\"Stolen\":\"False\"}"));
            for (int i = 2; i <= 5; i++) Eq(new[] { "DoubleKill", "TripleKill", "QuadraKill", "PentaKill" }[i - 2], T("{\"EventName\":\"Multikill\",\"KillerName\":\"Riot Tuxedo\",\"KillStreak\":" + i + "}"));
            Eq("Ace", T("{\"EventName\":\"Ace\",\"Acer\":\"Riot Tuxedo\",\"AcingTeam\":\"ORDER\"}")); Eq("FirstBlood", T("{\"EventName\":\"FirstBlood\",\"Recipient\":\"Riot Tuxedo\"}")); Eq("TurretKill", T("{\"EventName\":\"TurretKilled\",\"TurretKilled\":\"Turret_T2_L_03_A\",\"KillerName\":\"Riot Tuxedo\"}")); Eq("Win", T("{\"EventName\":\"GameEnd\",\"Result\":\"Win\"}")); Eq(null, T("{\"EventName\":\"GameEnd\",\"Result\":\"Lose\"}")); Eq(null, T("{\"EventName\":\"MinionsSpawning\"}")); Eq(null, T("{}"));
            // 붙기 전 이벤트 · 같은 이벤트 반복 · 새 판
            var b = B("lol", new LolFeed()); b.F.SetMe(me); string K(int id) => "{\"EventID\":" + id + ",\"EventName\":\"ChampionKill\",\"VictimName\":\"x\",\"KillerName\":\"Riot Tuxedo\"}"; List<object> E(params int[] ids) => MiniJson.Arr(J("[" + string.Join(",", ids.Select(K)) + "]"));
            b.F.Events(E(0, 1, 2)); Eq("", b.Take(), "붙기 전"); b.F.Events(E(0, 1, 2, 3)); Eq("Kill", b.Take()); b.F.Events(E(0, 1, 2, 3)); Eq("", b.Take(), "반복"); b.F.Events(E(0)); Eq("Kill", b.Take(), "새 판");
        }

        // ── CS2 · Dota 2 ──
        static (GameEvents ev, List<string> o, AppSettings s) Gsi() { var s = new AppSettings { AutoClip = true }; foreach (var id in new[] { "cs2", "dota2" }) { var d = GameDef.Get(id); d.SetEvents(s, string.Join(",", d.Events.Select(e => e.key))); } var o = new List<string>(); return (new GameEvents(() => s, (a, b) => { }) { GsiSink = o.Add }, o, s); }
        static void T_Cs2()
        {
            var (ev, o, s) = Gsi(); string Take() { var r = string.Join(",", o); o.Clear(); return r; }
            object P(int k, int hs, int hp, int a = 0, int mvp = 0, string who = "76561198000000001", string round = "\"phase\":\"live\"", string tok = "replaylite") => J("{\"provider\":{\"name\":\"Counter-Strike: Global Offensive\",\"appid\":730,\"steamid\":\"76561198000000001\"},\"round\":{" + round + "},\"player\":{\"steamid\":\"" + who + "\",\"name\":\"owner\",\"team\":\"CT\",\"activity\":\"playing\",\"state\":{\"health\":" + hp + ",\"round_kills\":" + k + ",\"round_killhs\":" + hs + "},\"match_stats\":{\"kills\":11,\"assists\":" + a + ",\"deaths\":6,\"mvps\":" + mvp + ",\"score\":24}},\"auth\":{\"token\":\"" + tok + "\"}}");
            ev.HandleGsi(P(2, 1, 100, 3, 1)); Eq("", Take(), "처음 받은 값"); ev.HandleGsi(P(0, 0, 100, 3, 1)); Eq("", Take(), "새 라운드");
            ev.HandleGsi(P(1, 0, 80, 3, 1)); Eq("Kill", Take()); ev.HandleGsi(P(1, 0, 80, 3, 1)); Eq("", Take(), "반복"); ev.HandleGsi(P(2, 1, 80, 3, 1)); Eq("DoubleKill", Take()); ev.HandleGsi(P(3, 1, 80, 3, 1)); Eq("Multi3", Take()); ev.HandleGsi(P(5, 2, 80, 4, 1)); Eq("Ace,Assist", Take());
            ev.HandleGsi(P(4, 4, 90, 9, 9, "76561198000000002")); Eq("", Take(), "관전 중인 다른 사람"); ev.HandleGsi(P(5, 2, 0, 4, 1)); Eq("Death", Take()); ev.HandleGsi(P(5, 2, 0, 4, 2, round: "\"phase\":\"over\",\"win_team\":\"CT\"")); Eq("MVP,RoundWin", Take()); ev.HandleGsi(P(5, 2, 0, 4, 2, round: "\"phase\":\"over\",\"win_team\":\"CT\"")); Eq("", Take());
            ev.HandleGsi(P(0, 0, 100, 4, 2)); ev.HandleGsi(P(1, 1, 100, 4, 2)); Eq("Headshot", Take()); s.Cs2Events = "Kill"; ev.HandleGsi(P(2, 2, 100, 4, 2)); Eq("Kill", Take(), "더블 · 헤드샷을 끄면 킬"); ev.HandleGsi(P(3, 2, 100, 4, 2, tok: "x")); Eq("", Take(), "다른 토큰"); ev.HandleGsi(J("{}")); ev.HandleGsi(J("[]")); s.AutoClipCs2 = false; ev.HandleGsi(P(4, 2, 100)); Eq("", Take());
        }
        static void T_Dota()
        {
            var (ev, o, s) = Gsi(); string Take() { var r = string.Join(",", o); o.Clear(); return r; }
            object P(int t, int k, int d = 0, int a = 0, string item = "item_ghost", string win = "none", string match = "1") => J("{\"provider\":{\"name\":\"Dota 2\",\"appid\":570,\"version\":48,\"timestamp\":1741381927},\"map\":{\"name\":\"start\",\"matchid\":\"" + match + "\",\"game_time\":" + t + ",\"game_state\":\"DOTA_GAMERULES_STATE_GAME_IN_PROGRESS\",\"win_team\":\"" + win + "\"},\"player\":{\"steamid\":\"1\",\"name\":\"Demo\",\"activity\":\"playing\",\"kills\":" + k + ",\"deaths\":" + d + ",\"assists\":" + a + ",\"kill_streak\":9,\"team_name\":\"radiant\"},\"items\":{\"slot0\":{\"name\":\"" + item + "\"},\"slot1\":{\"name\":\"empty\"}},\"auth\":{\"token\":\"replaylite\"}}");
            ev.HandleGsi(P(100, 5, 1, 1)); Eq("", Take(), "처음 값"); ev.HandleGsi(P(110, 6, 1, 1)); Eq("Kill", Take(), "kill_streak 9 여도 킬 하나"); ev.HandleGsi(P(120, 7, 1, 1)); Eq("DoubleKill", Take()); ev.HandleGsi(P(137, 8, 1, 1)); Eq("TripleKill", Take()); ev.HandleGsi(P(150, 9, 1, 1)); Eq("UltraKill", Take()); ev.HandleGsi(P(160, 10, 1, 1)); Eq("Rampage", Take());
            ev.HandleGsi(P(300, 11, 1, 1)); Eq("Kill", Take(), "18초 지나면 다시"); ev.HandleGsi(P(301, 13, 1, 1)); Eq("TripleKill", Take(), "한꺼번에 둘"); ev.HandleGsi(P(400, 13, 2, 2)); Eq("Death,Assist", Take());
            ev.HandleGsi(P(500, 13, 2, 2, "item_aegis")); Eq("Aegis", Take()); ev.HandleGsi(P(501, 13, 2, 2, "item_aegis")); Eq("", Take()); ev.HandleGsi(P(600, 13, 2, 2, "item_ghost", "radiant")); Eq("Win", Take());
            ev.HandleGsi(P(5, 0, 0, 0, "item_aegis", "none", "2")); Eq("", Take(), "새 경기"); ev.HandleGsi(P(9, 1, 0, 0, "item_aegis", "none", "2")); Eq("Kill", Take()); ev.HandleGsi(J("{\"provider\":{\"name\":\"Dota 2\"},\"auth\":{\"token\":\"replaylite\"},\"player\":{\"team2\":{\"player0\":{\"kills\":9}}}}")); Eq("", Take(), "관전");
        }

        // ── 로켓 리그 ──
        static void T_RocketLeague()
        {
            var b = B("rl", new RlFeed()); void M(string s) => b.F.Message(s);
            string St(string name, string who = "PlayerA", int team = 0) => "{\"Event\":\"StatfeedEvent\",\"Data\":{\"MatchGuid\":\"A1B2\",\"EventName\":\"" + name + "\",\"Type\":\"x\",\"MainTarget\":{\"Name\":\"" + who + "\",\"Shortcut\":1,\"TeamNum\":" + team + "},\"SecondaryTarget\":{\"Name\":\"PlayerB\",\"Shortcut\":2,\"TeamNum\":1}}}";
            string Goal(string who, string asst = "PlayerC") => "{\"Event\":\"GoalScored\",\"Data\":{\"MatchGuid\":\"A1B2\",\"GoalSpeed\":87.3,\"Scorer\":{\"Name\":\"" + who + "\",\"Shortcut\":1,\"TeamNum\":0},\"Assister\":{\"Name\":\"" + asst + "\",\"Shortcut\":3,\"TeamNum\":0}}}";
            M(Goal("PlayerA")); Eq("", b.Take(), "내가 누군지 모를 때"); M("{\"Event\":\"UpdateState\",\"Data\":{\"Game\":{\"bReplay\":true,\"bHasTarget\":true,\"Target\":{\"Name\":\"PlayerB\",\"TeamNum\":1}}}}"); M("{\"Event\":\"UpdateState\",\"Data\":{\"Game\":{\"bHasTarget\":true,\"Target\":{\"Name\":\"PlayerA\",\"Shortcut\":1}}}}");
            M(Goal("PlayerA")); M(St("LongGoal")); Eq("Goal,LongGoal", b.Take()); M("{\"Event\":\"GoalReplayStart\",\"Data\":{}}"); M(Goal("PlayerA")); M(St("LongGoal")); M("{\"Event\":\"GoalReplayEnd\",\"Data\":{}}"); Eq("", b.Take(), "골 다시 보기"); M(Goal("PlayerB", "PlayerA")); Eq("Assist", b.Take()); M(Goal("PlayerB")); Eq("", b.Take(), "남의 골");
            foreach (var (n, t) in new[] { ("BicycleGoal", "BicycleGoal"), ("BackwardsGoal", "BackwardsGoal"), ("TurtleGoal", "TurtleGoal"), ("HoopsSwishGoal", "HoopsGoal"), ("PoolShot", "PoolShot"), ("OwnGoal", "OwnGoal"), ("OvertimeGoal", "OvertimeGoal"), ("HighFive", "HighFive"), ("LowFive", "LowFive"), ("Demolish", "Demolish"), ("EpicSave", "EpicSave"), ("Save", "Save"), ("Savior", "Savior"), ("HatTrick", "HatTrick"), ("Shot", "Shot"), ("Goal", ""), ("NewThing", "") }) { M(St(n)); Eq(t, b.Take(), n); }
            M(St("Demolish", "PlayerB", 1)); M(St("Demolish", "PlayerA", 1)); Eq("", b.Take(), "남 · 같은 이름 다른 팀");
            M("{\"Event\":\"MatchEnded\",\"Data\":\"{\\\"MatchGuid\\\":\\\"A1B2\\\",\\\"WinnerTeamNum\\\":0}\"}"); Eq("Win", b.Take(), "Data 가 글자로 와도"); M("{\"Event\":\"MatchEnded\",\"Data\":{\"WinnerTeamNum\":1}}"); M("{\"Event\":\"MatchEnded\",\"Data\":{\"WinnerTeamNum\":-1}}"); Eq("", b.Take()); M("{\"Event\":\"MatchDestroyed\",\"Data\":{}}"); M(Goal("PlayerA")); M("{}"); Eq("", b.Take(), "경기 밖");
            // 한 골의 두 이벤트는 클립 하나
            var g = new ClipGroup(); var t0 = DateTime.Now; g.Add(t0, "Goal", null, 15, 3, 8); g.Add(t0.AddMilliseconds(40), "LongGoal", null, 15, 3, 8); Eq("LongGoal", g.Take(t0.AddSeconds(3)).tag); Eq(false, g.Pending);
        }

        // ── 워 썬더 ──
        static void T_WarThunder()
        {
            string T(string m, string me) => WarThunderFeed.Tag(m, me);
            // 실제 메시지 (samples.md)
            Eq("Kill", T("[Wied] Zhukov2019 (F4U-4) shot down =HOMEY= 四舍五入我有两米多高 (▄P-63C)", "Zhukov2019")); Eq("Death", T("[Wied] Zhukov2019 (F4U-4) shot down =HOMEY= 四舍五入我有两米多高 (▄P-63C)", "四舍五入我有两米多高")); Eq(null, T("[Wied] Zhukov2019 (F4U-4) shot down =HOMEY= 四舍五入我有两米多高 (▄P-63C)", "Zhukov"), "이름 일부");
            Eq("Death", T("╜BofSs╜ CoomingOf_Christ (Leopard 2 (PzBtl 123)) destroyed ╊P1KE╋ RepearZz (T-80B)", "RepearZz")); Eq("Kill", T("╜BofSs╜ CoomingOf_Christ (Leopard 2 (PzBtl 123)) destroyed ╊P1KE╋ RepearZz (T-80B)", "coomingof_christ")); Eq("Death", T("╊P1KE╋ RepearZz (Т-90А) destroyed -FELH- ⋇DICUZOOUU192 (T-72AV (TURMS-T))", "DICUZOOUU192"));
            Eq("Kill", T("╊P1KE╋ Sugar Me Daddy (2S38) destroyed [ai] Recon Micro", "Sugar Me Daddy")); Eq("Death", T("AAA shot down Cerifix (Yak-1)", "Cerifix")); Eq("Kill", T("-Emily- ChicBerbatov (A21A-3) destroyed Light Pillbox", "ChicBerbatov")); Eq("Kill", T("PlayerOne (Fox) destroyed ZSU-23-4V", "PlayerOne"));
            Eq("Death", T("╊P1KE╋ Radcki (A129CBT) has crashed.", "Radcki")); Eq("Death", T("[F4WRD] biotoxik1 (Pantsir-S1) has been wrecked", "biotoxik1")); Eq(null, T("[F4WRD] biotoxik1 (Pantsir-S1) has been wrecked", "Radcki"), "남의 추락");
            foreach (var m in new[] { "╊P1KE╋ Expo017_PR (F-5E) critically damaged ╜BofSs╜ SamueIP (F-5E)", "╊P1KE╋ Expo017_PR (F-5E) severely damaged ╜BofSs╜ SamueIP (F-5E)", "Expo017_PR (Spitfire) set afire *shino_rs (Spitfire)", "Expo017_PR (I-185) has achieved \"Double strike!\"", "Expo017_PR (Ar 234 B) performed a soft landing", "Expo017_PR has disconnected from the game.", "Expo017_PRtd! kd?NET_PLAYER_DISCONNECT_FROM_GAME", "The enemy is attacking the kb7missions/airfield_spawntd% base", "", null }) Eq(null, T(m, "Expo017_PR"), "킬 아님 " + m);
            Eq("Death", T("Expo017_PR (F-5E) shot down by air defense.", "Expo017_PR"));
            // 한국어: 언어 파일의 말 + 같은 순서 (실제 화면의 원문은 아직 못 구함)
            Eq("Kill", T("=TAG= 홍길동 (T-34) 격파  ↓ -ABC- 이순신 (티거 II)", "홍길동")); Eq("Death", T("=TAG= 홍길동 (T-34) 격파  ↓ -ABC- 이순신 (티거 II)", "이순신")); Eq("Kill", T("홍길동 (F-5E) 격추 ↓ 이순신 (Bf\u00A0109\u00A0F)", "홍길동")); Eq("Death", T("홍길동 (F-5E) 이(가) 추락했습니다", "홍길동")); Eq(null, T("홍길동 (F-5E) 치명타  ↓ 이순신 (F-5E)", "홍길동"));
            Eq("Kill", T("^DFCN^ ACCvTARDISdevice (F-4J) 击\u200B毁\u200B了 AI米格-15bis", "ACCvTARDISdevice"), "중국어 (폭 없는 글자)");
            // 처음 붙음 · 반복 · 번호가 처음부터
            var b = B("warthunder", new WarThunderFeed(), "Me"); object H(params int[] ids) => J("{\"events\":[],\"damage\":[" + string.Join(",", ids.Select(i => "{\"id\":" + i + ",\"msg\":\"Me (Fox) destroyed Bot\",\"sender\":\"\",\"enemy\":false,\"mode\":\"\",\"time\":6}")) + "]}");
            b.F.Feed_(H(1, 2, 3)); Eq("", b.Take(), "붙기 전 기록"); b.F.Feed_(H(4)); Eq("Kill", b.Take()); b.F.Feed_(H(3, 4)); Eq("", b.Take(), "반복"); b.F.Feed_(H(1)); Eq("Kill", b.Take(), "새 전투"); b.F.Mission("running"); b.F.Mission("success"); b.F.Mission("success"); Eq("Win", b.Take()); b.F.Mission("running"); b.F.Mission("fail"); Eq("", b.Take());
        }

        // ── 마인크래프트 ──
        static void T_Minecraft()
        {
            var b = B("minecraft", new MinecraftFeed(), null, true, g => g.Rules = "{나}님이 승리 => 승리\nBED DESTRUCTION > {me} => 침대 파괴\n짧=>x"); void C(string t) { b.Now = b.Now.AddSeconds(5); b.F.Test("[18:58:11] [Render thread/INFO]: [System] [CHAT] " + t); }
            b.F.Test("[18:50:00] [Render thread/INFO]: Setting user: player", true); b.F.Test("[18:50:01] [Render thread/INFO]: [CHAT] player drowned", true); Eq("", b.Take(), "붙기 전 사망");
            C("player has made the advancement [Ice Bucket Challenge]"); Eq("Advancement", b.Take()); C("Uxiii joined the game"); C("sybau14 has made the advancement [Enchanter]"); Eq("", b.Take(), "남의 것"); C("player has completed the challenge [Return to Sender]"); Eq("Challenge", b.Take());
            foreach (var d in new[] { "was slain by Zombie", "was shot by Skeleton using [Bow]", "drowned", "fell from a high place", "blew up", "hit the ground too hard", "tried to swim in lava to escape Creeper", "didn't want to live in the same world as Steve", "withered away", "fell too far and was finished by Steve", "was doomed to fall", "froze to death", "discovered the floor was lava" }) { C("player " + d); Eq("Death", b.Take(), d); }
            foreach (var k in new[] { "Steve was slain by player", "Steve was slain by player using [Sword]", "Steve was shot by player", "Steve was blown up by player", "Steve was impaled by player with [Trident]", "Steve was killed by player using magic", "Steve was doomed to fall by player" }) { C(k); Eq(k.EndsWith("magic") ? "Kill" : "Kill", b.Take(), k); }
            foreach (var k in new[] { "이(가) 좀비에게 살해당했습니다", "이(가) 익사했습니다", "이(가) 높은 곳에서 떨어졌습니다", "이(가) 용암에 빠졌습니다", "은(는) 추락을 피하지 못했습니다", "이(가) 폭파당했습니다", "이(가) 사그라졌습니다" }) { C("player" + k); Eq("Death", b.Take(), k); }
            foreach (var k in new[] { "Steve이(가) player에게 살해당했습니다", "Steve이(가) player에게 [검](으)로 살해당했습니다", "Steve이(가) player에게 저격당했습니다", "Steve이(가) player 때문에 폭사했습니다", "Steve이(가) player의 마법에 당했습니다" }) { C(k); Eq("Kill", b.Take(), k); }
            C("player이(가) [얼음물 샤워 챌린지] 발전 과제를 달성했습니다"); Eq("Advancement", b.Take()); C("player이(가) [돌려보내기] 도전을 완료했습니다"); Eq("Challenge", b.Take());
            foreach (var x in new[] { "<Steve> player drowned", "<player> Steve was slain by player", "[VIP] DontShare joined your lobby.", "Steve was slain by player2", "player2 drowned", "Steve drowned", "Steve was slain by Zombie", "player likes cake", "" }) { C(x); Eq("", b.Take(), "아님: " + x); }
            C("player이(가) 익사했습니다"); b.F.Test("[18:58:11] [Server thread/INFO]: [CHAT] player이(가) 익사했습니다"); Eq("Death", b.Take(), "같은 줄 두 번");
            b.F.Test("[04May2026 00:06:15.922] [Render thread/INFO] [net.minecraft.client.gui.components.ChatComponent/]: [CHAT] player has made the advancement [Enchanter]"); Eq("Advancement", b.Take(), "NeoForge"); b.Now = b.Now.AddSeconds(5); b.F.Test("[16:58:09] [Client thread/INFO] [net.minecraft.client.gui.GuiNewChat]: [CHAT] player has made the advancement [Stone Age]"); Eq("Advancement", b.Take(), "1.12");
            C("우리 팀 player님이 승리했습니다!"); Eq("승리", b.Take(), "내 규칙"); C("BED DESTRUCTION > player"); Eq("침대-파괴", b.Take());
        }

        static void T_Poe()
        {
            string P = "2026/01/02 03:04:05 123456789 1a2b3c4d [INFO Client 4242] "; var b = B("poe", new PoeFeed(), "ExileOne, 두번째"); void L(string s) => b.F.Test(P + s);
            L(": ExileOne has been slain."); Eq("Death", b.Take()); L(": 두번째 님이 사망했습니다."); Eq("Death", b.Take()); L(": ExileOne (Smith of Kitava) is now level 12"); Eq("LevelUp", b.Take()); L(": 두번째(워브링어) 님이 12레벨이 되었습니다."); Eq("LevelUp", b.Take()); L(": ExileOne has committed suicide."); Eq("Death", b.Take());
            foreach (var x in new[] { ": Friend has been slain.", "Friend: ExileOne has been slain.", "#ExileOne: : ExileOne has been slain.", "@From Bad: ExileOne has been slain.", ": You have entered Clearfell.", "[SCENE] Set Source [Clearfell]", ": ExileOneX has been slain." }) { L(x); Eq("", b.Take(), x); }
            b = B("poe", new PoeFeed()); L(": ExileOne has been slain."); Eq("", b.Take(), "이름을 안 적으면 저장 안 함");
        }

        static void T_Hearthstone()
        {
            // HearthSim/hsreplay-test-data (CC0) 의 실제 줄. 이름은 자료에 있던 그대로
            const string start = @"D 13:59:18.4388879 GameState.DebugPrintPower() - CREATE_GAME
D 13:59:18.4388879 GameState.DebugPrintPower() -     Player EntityID=2 PlayerID=1 GameAccountId=[hi=144115193835963207 lo=130951313]
D 13:59:18.4603867 GameState.DebugPrintGame() - PlayerID=1, PlayerName=StrafeMaster#11778
D 13:59:18.4603867 GameState.DebugPrintGame() - PlayerID=2, PlayerName=The Innkeeper
D 13:59:19.7196424 GameState.DebugPrintOptions() -   option 1 type=POWER mainEntity=[entityName=Forbidden Healing id=15 zone=HAND zonePos=1 cardId=OG_198 player=1] error=NONE errorParam=";
            const string lose = @"D 14:00:26.0875549 GameState.DebugPrintPower() - TAG_CHANGE Entity=StrafeMaster#11778 tag=PLAYSTATE value=CONCEDED
D 14:00:26.0875549 GameState.DebugPrintPower() - TAG_CHANGE Entity=StrafeMaster#11778 tag=PLAYSTATE value=LOST
D 14:00:26.0875549 PowerTaskList.DebugPrintPower() - TAG_CHANGE Entity=StrafeMaster#11778 tag=PLAYSTATE value=LOST
D 14:00:26.0875549 GameState.DebugPrintPower() - TAG_CHANGE Entity=The Innkeeper tag=PLAYSTATE value=WON
D 14:00:26.0880886 GameState.DebugPrintPower() - TAG_CHANGE Entity=GameEntity tag=STATE value=COMPLETE";
            var b = B("hearthstone", new HearthstoneFeed()); Lines(b.F, start); Lines(b.F, lose); Eq("Lose", b.Take()); Lines(b.F, start); Lines(b.F, lose.Replace("StrafeMaster#11778", "#").Replace("The Innkeeper", "StrafeMaster#11778").Replace("Entity=#", "Entity=The Innkeeper")); Eq("Win", b.Take());
            Lines(b.F, start.Replace("cardId=OG_198 player=1", "cardId= player=2")); Lines(b.F, lose); Eq("", b.Take(), "내가 누군지 모르면 저장 안 함"); Lines(b.F, "================== Begin Spectating 1st player =================="); Lines(b.F, start); Lines(b.F, lose); Eq("", b.Take(), "관전"); Lines(b.F, "================== End Spectator Mode =================="); Lines(b.F, start); Lines(b.F, lose, true); Eq("", b.Take(), "붙기 전");
        }

        static void T_Mtga()
        {
            const string end = "{\"matchGameRoomStateChangedEvent\":{\"gameRoomInfo\":{\"stateType\":\"MatchGameRoomStateType_MatchCompleted\",\"gameRoomConfig\":{\"matchId\":\"abc123-match-id\",\"eventId\":\"Ladder\",\"reservedPlayers\":[{\"userId\":\"user-001\",\"playerName\":\"Player1#12345\",\"systemSeatId\":1,\"teamId\":1},{\"userId\":\"user-002\",\"playerName\":\"Player2#67890\",\"systemSeatId\":2,\"teamId\":2}]},\"finalMatchResult\":{\"matchId\":\"abc123-match-id\",\"matchCompletedReason\":\"MatchCompletedReasonType_Success\",\"resultList\":[{\"scope\":\"MatchScope_Game\",\"result\":\"ResultType_WinLoss\",\"winningTeamId\":2},{\"scope\":\"MatchScope_Match\",\"result\":\"ResultType_WinLoss\",\"winningTeamId\":1}]}}}}";
            var b = B("mtga", new MtgaFeed()); b.F.Test(end); Eq("", b.Take(), "내 이름 모름"); b = B("mtga", new MtgaFeed()); b.F.Test("{\"authenticateResponse\":{\"clientId\":\"x\",\"screenName\":\"Player1\"}}", true); b.F.Test(end); b.F.Test(end); Eq("Win", b.Take(), "한 번만"); b = B("mtga", new MtgaFeed(), "Player2"); b.F.Test(end); Eq("Lose", b.Take()); b.F.Test("[UnityCrossThreadLogger]matchGameRoomStateChangedEvent"); b.F.Test("{\"MatchGameRoomStateType_MatchCompleted"); Eq("", b.Take(), "깨진 줄");
        }

        static void T_SpaceLogs()
        {
            var e = B("elite", new EliteFeed()); Lines(e.F, "{ \"timestamp\":\"2023-07-30T11:09:09Z\", \"event\":\"Died\", \"KillerName\":\"$UNKNOWN;\", \"KillerName_Localised\":\"Unknown\", \"KillerShip\":\"glaive\", \"KillerRank\":\"Elite\" }"); Eq("Death", e.Take());
            Lines(e.F, "{\"timestamp\":\"2023-12-11T23:06:44Z\",\"event\":\"Bounty\",\"Rewards\":[{\"Faction\":\"LHS 3804 Nobles\",\"Reward\":85456}],\"Target\":\"cobramkiii\",\"TotalReward\":85456}\n{\"timestamp\":\"2024-12-27T17:43:56Z\",\"event\":\"HullDamage\",\"Health\":0.396794}\n{\"event\":\"PVPKill\",\"Victim\":\"x\",\"CombatRank\":3}"); Eq("Bounty,Kill", e.Take()); Lines(e.F, "{ \"event\":\"Died\" }", true); Lines(e.F, "{broken"); Eq("", e.Take());
            var v = B("eve", new EveFeed()); Lines(v.F, "[ 2024.07.02 20:31:28 ] (combat) <color=0xff00ffff><b>200</b> <color=0x77ffffff><font size=10>to</font> <b>Pilot</b>\n[ 2024.06.25 15:21:00 ] (bounty) <font size=12><b><color=0xff00aa00>15,000 ISK</b> added to next bounty payout\n[ 2024.06.25 15:30:00 ] (None) Jumping from System A to System B"); Eq("Bounty", v.Take());
            var c = B("starcitizen", new StarCitizenFeed()); Lines(c.F, "<2026-10-02T16:00:00.000Z> [Notice] <Legacy login response> [CIG-net] User Login Success - Handle[Me] - Time[1]", true); string K(string a, string d) => "<2025-04-13T17:17:51.279Z> [Notice] <Actor Death> CActor::Kill: '" + d + "' [200146297631] in zone 'ANVL_Hornet_F7A_Mk2_2677329226210' killed by '" + a + "' [202061381370] using 'GATS_BallisticGatling_S3_2677329225797' [Class unknown] with damage type 'VehicleDestruction'";
            Lines(c.F, K("Me", "Bad")); Lines(c.F, K("Bad", "Me")); Lines(c.F, K("Bad", "Other")); Eq("Kill,Death", c.Take()); Lines(c.F, "<ts> [Notice] <[ActorState] Dead> [ACTOR STATE] x Actor 'Me' [201990621533] ejected from zone 'RSI'"); Eq("", c.Take(), "같은 죽음"); c.Now = c.Now.AddSeconds(30); Lines(c.F, "<ts> [Notice] <[ActorState] Dead> [ACTOR STATE] x Actor 'Me' [201990621533] ejected from zone 'RSI'\n<ts> [Notice] <[ActorState] Dead> [ACTOR STATE] x Actor 'Mallachi' [201990621533] ejected from zone 'RSI'"); Eq("Death", c.Take());
        }

        static void T_Warframe()
        {
            var b = B("warframe", new WarframeFeed()); Lines(b.F, "0.484 Sys [Diag]: Current time: Sat Dec 19 08:52:36 2026 [UTC: Sat Dec 19 14:52:36 2026]\n16.938 Sys [Info]: Logged in Tenno\uE000", true);
            Lines(b.F, "168.936 Script [Info]: EndOfMatch.lua: Mission Succeeded\n168.936 Script [Info]: EndOfMatch.lua: EndOfMatch.lua: GiveMissionRewards. success=true"); Eq(1, b.Out.Count); Eq(new DateTime(2026, 12, 19, 14, 55, 24, DateTimeKind.Utc).ToLocalTime(), b.Spans[0].At.Value.AddMilliseconds(-b.Spans[0].At.Value.Millisecond), "줄에 적힌 시각"); Eq("MissionDone", b.Take());
            Lines(b.F, "92.627 Sys [Info]: Loading game rules: LotusRankUpGameRules\n168.936 Script [Info]: EndOfMatch.lua: Mission Succeeded"); Eq("", b.Take(), "승급 시험은 제외"); Lines(b.F, "200.1 Sys [Info]: Loading game rules: LotusGameRules\n300.5 Script [Info]: EndOfMatch.lua: Mission Failed\n301.0 Game [Info]: Tenno was killed by 512 damage from a level 30 GRINEER using a GRAKATA\n302.0 Game [Info]: Other was killed by 1 damage from x using a y"); Eq("MissionFail,Death", b.Take());
        }

        static void T_FallGuys()
        {
            var b = B("fallguys", new FallGuysFeed()); const string boot = "18:00:01.000: [ClientGameManager] Handling bootstrap for local player FallGuy [1] (FG.Common.MPGNetObject), playerID = 7, squadID = 0\n";
            Lines(b.F, boot + "18:01:00.000: HandleServerPlayerProgress PlayerId=9 is succeeded=True\n18:01:01.000: HandleServerPlayerProgress PlayerId=7 is succeeded=True\n18:01:02.000: HandleServerPlayerProgress PlayerId=7 is succeeded=True"); Eq("Qualified", b.Take()); Lines(b.F, boot + "18:02:00.000: HandleServerPlayerProgress PlayerId=7 is succeeded=False"); Eq("Eliminated", b.Take());
            string Ep(string last, bool ok) => "18:05:00.000: == [CompletedEpisodeDto] ==\n> Kudos: 100\n[Round 0] (round_door_dash)\n> Qualified: True\n> Position: 3\n[Round 1] (" + last + ")\n> Qualified: " + ok + "\n> Position: 1\n18:05:01.000: something";
            Lines(b.F, Ep("round_fall_mountain_final", true)); Eq("Win", b.Take()); Lines(b.F, Ep("round_fall_mountain_final", false)); Lines(b.F, Ep("round_lava", true)); Eq("", b.Take(), "결승이 아니거나 탈락"); Lines(b.F, Ep("round_x_final", true), true); Eq("", b.Take());
        }

        static void T_SportsAndStrategy()
        {
            var r = B("rematch", new RematchFeed()); Lines(r.F, "[2026.06.30-20.20.37:501][211]LogSCGameFlow: Display: GameFlow : GameFlow.States.Match, GameFlow.States.Celebration.FreeRun PostGoal\n[2026.07.19-12.01.56:347][934]LogSCAchievement: Old value for Stat Goals is 496 for User x [0x1]\n[2026.07.19-12.01.56:347][934]LogSCAchievement: New value for Stat Goals is 497 for User x [0x1]\n[2026.07.19-12.03.48:280][611]LogSCAchievement: New value for Stat Assists is 322 for User x [0x1]"); Eq("Goal,Assist", r.Take());
            var t = B("tf2", new Tf2Feed(), "Bad Dad"); Lines(t.F, "Herr Doktor killed Maggot with tf_projectile_rocket.\nBad Dad killed GLaDOS with soda_popper. (crit)\nBad Dad killed GLaDOS with scattergun.\nGLaDOS killed Bad Dad with sniperrifle.\nMaggot killed Herr Doktor with world.\nBad Dad suicided.\nGLaDOS :  Bad Dad killed me with a joke.\nBad Dad captured Final Capture point for team #3\n\"Bad Dad 2\" killed X with y."); Eq("CritKill,Kill,Death,Death", t.Take()); t = B("tf2", new Tf2Feed()); Lines(t.F, "Bad Dad killed GLaDOS with scattergun."); Eq("", t.Take(), "이름 없음");
            const string pre = "(I) [18:59:04.003] [000013088]: "; string Two = pre + "GAME -- Human Player: 1 joseluiz85 18238702 0 malian\n" + pre + "GAME -- Human Player: 2 IIIWofGodIII 1823 1 english\n";
            var a = B("aoe4", new Aoe4Feed(), "joseluiz85"); Lines(a.F, Two + "(I) [23:47:37.245] [000010784]: Player [IIIWofGodIII] killed on game tick [5233] due to [loss]"); Eq("Win", a.Take()); Lines(a.F, Two + "(I) [23:47:37.245] [000010784]: Player [joseluiz85] killed on game tick [5233] due to [loss]\n(I) [23:47:37.245] [000010784]: Player [IIIWofGodIII] killed on game tick [5233] due to [loss]"); Eq("Lose", a.Take()); Lines(a.F, Two + pre + "GAME -- Human Player: 3 Third 1 1 rus\n(I) [21:28:36.701] [000011024]: Player [Third] killed on game tick [15781] due to [network abort]"); Eq("", a.Take(), "셋 이상");
            var d = B("deadlock", (LogFeed)GameDef.Get("deadlock").Make()); Lines(d.F, "12/01 20:00:00 OnGameStateChanged: PostGame (9)"); Eq("", d.Take(), "시작을 못 봄"); Lines(d.F, "12/01 20:00:00 OnGameStateChanged: GameInProgress (7)\n12/01 20:30:00 OnGameStateChanged: PostGame (9)\n12/01 20:30:01 OnGameStateChanged: PostGame (9)"); Eq("MatchEnd", d.Take());
            var k = B("tarkov", (LogFeed)GameDef.Get("tarkov").Make()); Lines(k.F, "2025-12-02 21:50:53.159|1.0.0.2.42157|Info|network-connection|Connect (address: 104.200.159.98:17001)", true); Lines(k.F, "2025-12-02 22:00:45.851|1.0.0.2.42157|Info|network-connection|Disconnect (address: 104.200.159.98:17001)"); Eq("MatchEnd", k.Take(), "레이드 중에 붙어도");
            var s = B("sc2", new Sc2Feed()); object G(string res, bool rep = false, string t2 = "computer") => J("{\"isReplay\":" + (rep ? "true" : "false") + ",\"displayTime\":100.0,\"players\":[{\"id\":1,\"name\":\"AccountName\",\"type\":\"user\",\"race\":\"Zerg\",\"result\":\"" + res + "\"},{\"id\":2,\"name\":\"Player 2\",\"type\":\"" + t2 + "\",\"race\":\"random\",\"result\":\"Undecided\"}]}");
            s.F.Game(G("Victory")); Eq("", s.Take(), "지난 게임"); s.F.Game(G("Undecided")); s.F.Game(G("Victory")); s.F.Game(G("Victory")); Eq("Win", s.Take()); s.F.Game(G("Undecided", true)); s.F.Game(G("Defeat", true)); Eq("", s.Take(), "리플레이"); s.F.Game(G("Undecided", t2: "user")); s.F.Game(G("Victory", t2: "user")); Eq("", s.Take(), "사람 둘 · 이름 없음");
            var l = B("lor", new LorFeed()); l.F.Result(J("{\"GameID\":3,\"LocalPlayerWon\":true}")); Eq("", l.Take()); l.F.Result(J("{\"GameID\":4,\"LocalPlayerWon\":true}")); l.F.Result(J("{\"GameID\":4,\"LocalPlayerWon\":true}")); l.F.Result(J("{\"GameID\":5,\"LocalPlayerWon\":false}")); Eq("Win,Lose", l.Take());
        }

        static void T_Mmo()
        {
            var w = B("wow", new WowFeed()); Lines(w.F, "4/9 20:13:54.919  ENCOUNTER_END,2582,\"Leymor\",8,5,1,120675\n4/9 20:13:54.919  ENCOUNTER_END,2582,\"Leymor\",8,5,0,120675\n8/26/2026 21:43:38.3021  UNIT_DIED,0000000000000000,nil,0x80000000,0x80000000,Player-3674-09579123,\"Vutar-TwistingNether-EU\",0x511,0x80000000,0\n8/26/2026 21:43:38.3021  UNIT_DIED,0000000000000000,nil,0x80000000,0x80000000,Player-3674-09579123,\"Vutar-TwistingNether-EU\",0x511,0x80000000,1\n3/24 20:00:12.801  UNIT_DIED,0000000000000000,nil,0x80000000,0x80000000,Player-1-2,\"Party-X\",0x512,0x0,0\n4/9 20:05:06.727  PARTY_KILL,Player-3676-0A2F66B3,\"Arcanedemon-Area52\",0x511,0x2,Creature-0-3778-2515-25724-169430-000032FE46,\"Ur'zul\",0x10a18,0x0,0\n4/9 20:05:06.727  PARTY_KILL,Player-3676-0A2F66B3,\"Arcanedemon-Area52\",0x511,0x2,Player-9-9,\"Enemy\",0x548,0x0,0\n4/9 20:36:34.060  CHALLENGE_MODE_END,2652,1,10,1,0.000000,0.000000\n4/9 19:27:13.200  COMBAT_LOG_VERSION,21");
            Eq(new DateTime(2026, 8, 26, 21, 43, 38), w.Spans[1].At.Value, "줄의 시각"); Eq("BossKill,Death,Kill,MissionDone", w.Take());
            var s = B("swtor", new SwtorFeed()); const string A = "[19:41:55.259] [@Huitey#689235581908948|(1605.93,-934.38,364.08,-23.85)|(8032/8032)] [] [] [AreaEntered {836045448953664}: Alderaan {137438987583}] (he3000) <v7.0.0b>"; const string K = "[19:49:15.204] [@Huitey#689235581908948|(417.63,-804.34,20.97,-71.01)|(412388/424897)] [Advozse Infantry Droid {2274653334667264}:55847000024183|(419.62,-805.02,20.99,108.89)|(0/179995)] [] [Event {836045448945472}: Death {836045448945493}]";
            Lines(s.F, K); Eq("", s.Take(), "내가 누군지 모름"); Lines(s.F, A, true); Lines(s.F, K); Eq("Kill", s.Take()); Lines(s.F, "[19:49:15.204] [Droid {1}:2|(1,2,3,4)|(1/1)] [@Huitey#689235581908948|(1,2,3,4)|(0/1)] [] [Event {836045448945472}: Death {836045448945493}]\n[19:49:15.204] [Droid {1}:2|(1,2,3,4)|(1/1)] [@Friend#1|(1,2,3,4)|(0/1)] [] [Event {836045448945472}: Death {836045448945493}]\n" + "[19:42:46.369] [@Huitey#689235581908948|(1,2,3,4)|(1/1)] [] [] [Event {836045448945472}: EnterCombat {836045448945489}]"); Eq("Death", s.Take());
            var e = B("eso", new EsoFeed()); string U(string id, string type, string mine, string boss) => "125,UNIT_ADDED," + id + "," + type + "," + mine + ",0,89037," + boss + ",0,0,\"N, x\",\"@a\",0,50,810,0,HOSTILE,F"; string X(string res, string dst) => "900," + "COMBAT_EVENT," + res + ",PHYSICAL,MAGICKA,1,0,1,1," + "9,1/1,1/1,1/1,1/1,1/1,0,0.1,0.2,0.3," + dst + ",0/1,1/1,1/1,1/1,1/1,0,0.1,0.2,0.3";
            Lines(e.F, "3,BEGIN_LOG,1,15,\"NA\",\"en\",\"x\"\n" + U("1", "PLAYER", "T", "F") + "\n" + U("2", "PLAYER", "F", "F") + "\n" + U("40", "MONSTER", "F", "T") + "\n" + U("41", "MONSTER", "F", "F")); Lines(e.F, X("DIED_XP", "41") + "\n" + X("DIED_XP", "40") + "\n" + X("DIED_XP", "40") + "\n" + X("KILLING_BLOW", "1") + "\n" + X("DIED", "1") + "\n" + X("DIED", "2") + "\n5,END_TRIAL,1,1000,T,5,5"); Eq("BossKill,Death,MissionDone", e.Take());
            var i = B("il2", new Il2Feed()); Lines(i.F, "T:0 AType:0 GDate:1942.8.1\nT:15 AType:10 PLID:276479 PID:277503 BUL:2000 SH:0 BOMB:0 RCT:0 (133119.406,998.935,185101.141) IDS:x LOGIN:y NAME:=FB=Vaal TYPE:Il-2 mod.1942 COUNTRY:101 ISPL:1 ISTSTART:1", true); Lines(i.F, "T:26383 AType:3 AID:276479 TID:106497 POS(25131.697,744.438,23284.689)\nT:26384 AType:3 AID:107527 TID:106497 POS(1,2,3)\nT:26385 AType:3 AID:107527 TID:276479 POS(1,2,3)\nT:27080 AType:6 PID:276479 POS(25729.223, 58.303, 23334.037)"); Eq("Kill,Death,Landing", i.Take());
        }

        static void T_RuleLogs()
        {
            Bench<LogFeed> R(string id) => B(id, (LogFeed)GameDef.Get(id).Make());
            var p = R("peak"); Lines(p.F, "Ascent set to 0\nSegment complete: 1\nSet hero title: TROPICS"); Eq("Checkpoint", p.Take()); var r = R("repo"); Lines(r.F, "Changed level to: Level - Shop Forest"); Eq("", r.Take()); Lines(r.F, "Changed level to: Level - Manor\nPlayer entered room: Friend\nChanged level to: Level - Shop Forest\nupdated level to: Level - Museum\nupdated level to: Level - Arena X"); Eq("MissionDone,MissionFail", r.Take());
            var f = R("phasmo"); Lines(f.F, "Loaded Level: MainMenu | Players: 1\nLoaded Level: TanglewoodStreetHouse | Players: 3 | Is Host: False | Difficulty: Professional\nPlayer Entered: 1 | Friend\nLoaded Level: Main Menu | Players: 3"); Eq("MatchEnd", f.Take()); var v = R("valheim"); Lines(v.F, "09/30/2026 16:51:29: Starting music meadows\n09/30/2026 16:51:29: Starting music boss_eikthyr"); Eq("BossStart", v.Take()); var c = R("vrchat"); Lines(c.F, "2026.10.12 14:01:24 Debug      -  [Behaviour] OnPlayerJoined Dranenk (usr_a)\n2026.04.08 14:41:22 Log        -  [VRC Camera] Took screenshot to: PATH"); Eq("Screenshot", c.Take());
            var e = B("eternalreturn", new EternalReturnFeed()); const string I = "[INFO][PC][2026-12-08 22:52:27,001][1]"; Lines(e.F, "[INFO][PC][2026-12-23 15:26:37,356][1][LobbyClient:Start:73] [PROFILE TIME][LOBBY]"); Eq("", e.Take(), "로비만"); Lines(e.F, I + "[GameClient:Init:232] [GameClient] battleTokenKey: , host: 0.0.0.0, userId: 1\n" + I + "[ItemGuide:UpdateGuide:54] [InitGuide] Start Load Guide. CharacterCode(89))\n" + I + "[GameResultTeamPlayerSlot:SetComplimentBtn:104] ResultPreMadeTeamMember ObjectId: 1317, nickname: x\n" + I + "[GameResultTeamPlayerSlot:SetComplimentBtn:104] x\n" + I + "[LoadingView:Show:136] [PROFILE TIME][LOADING][LOBBY]"); Eq("MatchEnd", e.Take(), "결과창에서 한 번"); Lines(e.F, I + "[GameClient:Init:232] x\n" + I + "[LoadingView:Show:136] [PROFILE TIME][LOADING][LOBBY]"); Eq("MatchEnd", e.Take()); Lines(e.F, I + "[GameClient:InitTester:265] [GameClient] standalone: True\n" + I + "[LoadingView:Show:136] [PROFILE TIME][LOADING][LOBBY]"); Eq("", e.Take(), "연습");
        }

        // ── 기록 폴더 ──
        static void T_Folders()
        {
            var t = DateTime.UtcNow; string D(string n) { var p = Path.Combine(Tmp, n); Directory.CreateDirectory(p); return p; } void W(string p, string s = "x", int sec = 0) { Directory.CreateDirectory(Path.GetDirectoryName(p)); File.WriteAllText(p, s); File.SetLastWriteTimeUtc(p, t.AddSeconds(sec)); }
            // EZ2ON: 이 PC 의 실제 폴더에서 본 파일 이름 · 순서 (45곡 80여 판에서 _0 과 _1 이 같이 바뀐 적이 없음)
            var z = B("ez2on", new Ez2onFeed()); string r = D("Replay"); W(r + @"\Air43_0.ezr"); z.F.Scan(r, t); foreach (var i in new[] { 0, 2, 3, 4 }) W(r + @"\Gaehwa43_" + i + ".ezr", "x", 1); z.F.Scan(r, t.AddSeconds(1)); Eq("", z.Take(), "다 쓸 때까지 기다림"); z.F.Scan(r, t.AddSeconds(2)); Eq("NewRecord", z.Take(), "첫 기록 · 신기록은 한 번"); W(r + @"\Air43_1.ezr", "x", 3); W(r + @"\Air43_3.ezr", "x", 3); z.F.Scan(r, t.AddSeconds(3)); z.F.Scan(r, t.AddSeconds(4)); Eq("SongEnd", z.Take()); W(r + @"\Air43_0.ezr", "y", 5); z.F.Scan(r, t.AddSeconds(5)); z.F.Scan(r, t.AddSeconds(6)); Eq("NewRecord", z.Take(), "다시 쓴 파일"); z.F.Scan(r, t.AddSeconds(9)); Eq("", z.Take()); Eq(150, (int)Math.Round((z.Now - z.Spans.Last().From.Value).TotalSeconds), "곡 길이");
            GameDef.Get("ez2on").SetEvents(z.S, "SongEnd"); var z2 = B("ez2on", new Ez2onFeed(), null, false); GameDef.Get("ez2on").SetEvents(z2.S, "SongEnd"); z2.F.Changed(r, new List<string> { "A43_0.ezr" }); Eq("SongEnd", z2.Take(), "신기록을 꺼도 곡 끝으로");
            var s = B("r6", new SiegeFeed()); r = D("MatchReplay"); s.F.Scan(r, t); W(r + @"\Match-2026-12-18_22-23-56-25488\Match-2026-12-18_22-23-56-25488-R01.rec"); s.F.Scan(r, t.AddSeconds(1)); s.F.Scan(r, t.AddSeconds(3)); Eq("RoundEnd", s.Take());
            var p = B("pubg", new PubgFeed()); r = D("Demos"); D(@"Demos\match.bro.old"); p.F.Scan(r, t); D(@"Demos\match.bro.official.pc-2018-42.steam.solo.as.x"); p.F.Scan(r, t.AddSeconds(1)); p.F.Scan(r, t.AddSeconds(2)); Eq("MatchEnd", p.Take());
            const string run = "{\"schema_version\":8,\"build_id\":\"v0.99.1\",\"run_time\":584,\"was_abandoned\":false,\"win\":false,\"ascension\":1,\"killed_by_encounter\":\"ENCOUNTER.X\"}"; var q = B("sts2", new SpireFeed(true)); q.F.Run(run); q.F.Run(run.Replace("\"win\":false", "\"win\":true")); q.F.Run(run.Replace("abandoned\":false", "abandoned\":true")); Eq("Lose,Win", q.Take()); var q1 = B("sts1", new SpireFeed(false)); q1.F.Run("{\"floor_reached\":51,\"victory\":true}"); q1.F.Run("{\"floor_reached\":5}"); Eq("Win", q1.Take());
            var o = B("ror2", new Ror2Feed()); o.F.Report("<RunReport><version>2</version><gameModeName>ClassicRun</gameModeName><gameEnding>StandardLoss</gameEnding></RunReport>"); o.F.Report("<RunReport><gameEnding>RebirthEndingDef</gameEnding></RunReport>"); o.F.Report("<x/>"); Eq("Lose,Win", o.Take());
            var l = B("osrs", new RuneLiteFeed()); foreach (var n in new[] { @"Me\Deaths\Death 2026-12-01_20-00-00.png", @"Me\Deaths\Death Friend 2026-12-01_20-00-00.png", @"Me\PvP Kills\Kill Bad 2026.png", @"Me\Boss Kills\Zulrah(12) 2026.png", @"Me\Pets\Pet 2026.png", @"Me\Friends Chat Kicks\x.png", "x.png" }) l.F.File_(n); Eq("Death,Kill,BossKill,Pet", l.Take());
            var b = B("balatro", new BalatroFeed()); string L(string won, int hand, string boss, int ante) => "return {[\"GAME\"]={[\"won\"]=" + won + ",[\"round_scores\"]={[\"hand\"]={[\"label\"]=\"Best Hand\",[\"amt\"]=" + hand + ",},},[\"round_resets\"]={[\"ante\"]=" + ante + ",[\"blind_states\"]={[\"Small\"]=\"Defeated\",[\"Big\"]=\"Skipped\",[\"Boss\"]=\"" + boss + "\",},},},}"; b.F.State(L("false", 1520, "Select", 4)); b.F.State(L("false", 3000, "Select", 4)); b.F.State(L("false", 3000, "Defeated", 4)); b.F.State(L("true", 3000, "Defeated", 8)); b.F.State(L("false", 10, "Upcoming", 1)); Eq("BestHand,BossKill,Win", b.Take());
            r = D("Balatro"); using (var fs = File.Create(r + @"\save.jkr")) using (var zz = new DeflateStream(fs, CompressionMode.Compress)) { var x = Encoding.UTF8.GetBytes(L("false", 1, "Select", 1)); zz.Write(x, 0, x.Length); } b = B("balatro", new BalatroFeed()); b.F.Changed(r, new List<string> { "save.jkr" }); Eq("", b.Take(), "압축 파일 읽기");
            var y = B("yarg", new SongFileFeed(() => new string[0])); y.F.State(false); y.F.State(true); y.Now = y.Now.AddSeconds(180); y.F.State(false); Eq("SongEnd", y.Out.Single()); Eq(182, (int)(y.Now - y.Spans[0].From.Value).TotalSeconds, "곡 시작부터"); y.Take(); y.F.State(true); y.Now = y.Now.AddSeconds(5); y.F.State(false); Eq("", y.Take(), "바로 나간 곡");
        }

        static void T_SteamAchievements()
        {
            // 이 PC 의 실제 파일과 같은 모양 (cache › 통계 번호 › AchievementTimes › 비트 = 유닉스 시각)
            byte[] Bin(params (int stat, int bit, int time)[] a) { var m = new MemoryStream(); void S(byte t, string k) { m.WriteByte(t); var x = Encoding.UTF8.GetBytes(k); m.Write(x, 0, x.Length); m.WriteByte(0); } void I(string k, int v) { S(2, k); m.Write(BitConverter.GetBytes(v), 0, 4); } S(0, "cache"); I("crc", 1); I("PendingChanges", 0); foreach (var g in a.GroupBy(x => x.stat)) { S(0, g.Key.ToString()); I("data", 3); S(0, "AchievementTimes"); foreach (var x in g) I(x.bit.ToString(), x.time); m.WriteByte(8); m.WriteByte(8); } m.WriteByte(8); m.WriteByte(8); return m.ToArray(); }
            var u = SteamAchFeed.Unlocks(Bin((1, 20, 1783745072), (2, 5, 1783745000))); Eq(2, u.Count); Eq(1783745072, u["1/20"]); Eq(0, SteamAchFeed.Unlocks(Bin()).Count); var b = B("steam", new SteamAchFeed()); b.F.Compare(u); Eq("", b.Take(), "이미 있던 업적"); b.F.Compare(SteamAchFeed.Unlocks(Bin((1, 20, 1783745072), (2, 5, 1783745000), (2, 6, 1783749000)))); Eq(1783749000L, new DateTimeOffset(b.Spans[0].At.Value).ToUnixTimeSeconds()); Eq("Achievement", b.Take());
            bool threw = false; try { SteamAchFeed.Unlocks(new byte[] { 0, 65, 0, 99, 65, 0 }); } catch (FormatException) { threw = true; } Eq(true, threw, "모르는 형식");
        }
    }
}
