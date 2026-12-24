using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;

namespace ReplayLite
{
    /// <summary>게임 하나의 자동 클립 설정 (settings.json 의 GameClips · 기본값과 다른 게임만 저장)</summary>
    [DataContract]
    public sealed class GameClip
    {
        [DataMember] public string Id = "";
        [DataMember] public bool On;
        /// <summary>저장할 이벤트 (쉼표) · null = 기본 고르기</summary>
        [DataMember] public string Events;
        /// <summary>게임 안의 내 이름 (쉼표로 여러 개)</summary>
        [DataMember] public string Name;
        /// <summary>로그 · 기록 폴더를 직접 고른 경우</summary>
        [DataMember] public string Path;
        [DataMember] public int Port;
        /// <summary>시작을 모를 때 저장할 길이(초) · 0 = 기본</summary>
        [DataMember] public int Length;
        /// <summary>목표 정확도 (리듬 게임) · 0 = 기본</summary>
        [DataMember] public int Goal;
        /// <summary>사용자 규칙 (한 줄에: 찾을 문구 => 이벤트 이름)</summary>
        [DataMember] public string Rules;
    }

    /// <summary>얼마나 확인했는지. 확인하지 못한 게임을 '지원'이라고 적지 않기 위한 표시</summary>
    public enum Proof
    {
        /// <summary>예전 버전부터 지원</summary>
        Main,
        /// <summary>시험: 실제 게임이 남긴 파일로 확인 (게임을 켜고 저장까지는 아직)</summary>
        Files,
        /// <summary>시험: 공개 문서 · 표본으로 만든 자료로만 확인</summary>
        Test,
        /// <summary>다른 프로그램 · 모드가 있어야 함</summary>
        External,
        /// <summary>화면 샘플이 있어야 만들 수 있음 (아직 안 됨)</summary>
        Sample
    }

    public sealed class GameDef
    {
        public string Id, Ko, En;
        public string[] Exe;
        /// <summary>이어지는 방법 · 사용자가 할 일 (한국어, 영어는 i18n_en.tsv)</summary>
        public string Setup = "";
        public (string key, string name, bool on)[] Events = new (string, string, bool)[0];
        public Proof Proof = Proof.Test;
        public Func<Feed> Make;
        public int Port;
        /// <summary>내 이름 칸의 이름 (null = 필요 없음) · 없어도 되면 NameOptional</summary>
        public string NameLabel; public bool NameOptional;
        public string PathLabel;
        /// <summary>끝난 뒤에야 알 수 있는 이벤트의 저장 길이 기본값(초) · 0 = 없음</summary>
        public int Length;
        public bool Goal, Rules;
        /// <summary>설정 파일 만들기 단추 (포트 → 만든 파일)</summary>
        public string InstallLabel; public Func<AppSettings, string> Install;
        /// <summary>게임을 가리지 않음 (스팀 업적 · 외부 이벤트)</summary>
        public bool AnyGame;

        public string Name => I18n.En ? En : Ko;
        public string DefaultEvents => string.Join(",", Events.Where(e => e.on).Select(e => e.key));

        public static HashSet<string> Csv(string csv) => new HashSet<string>((csv ?? "").Split(',').Select(x => x.Trim()).Where(x => x.Length > 0), StringComparer.OrdinalIgnoreCase);

        GameClip Saved(AppSettings s) => s.GameClips?.FirstOrDefault(g => g != null && g.Id == Id);
        public GameClip Clip(AppSettings s) => Saved(s) ?? new GameClip { Id = Id, On = Proof == Proof.Main || Id == "external" };
        public void Edit(AppSettings s, Action<GameClip> change)
        {
            if (s.GameClips == null) s.GameClips = new List<GameClip>();
            var g = Saved(s); if (g == null) s.GameClips.Add(g = Clip(s));
            change(g);
        }

        // 예전부터 있던 다섯 게임은 예전 설정 칸을 그대로 쓴다 (업데이트해도 고른 값이 남게)
        public bool On(AppSettings s)
        {
            switch (Id) { case "lol": return s.AutoClipLol; case "cs2": return s.AutoClipCs2; case "dota2": return s.AutoClipDota; case "rl": return s.AutoClipRl; case "f1": return s.AutoClipF1; }
            return Proof != Proof.Sample && Clip(s).On;
        }
        public void SetOn(AppSettings s, bool v)
        {
            switch (Id) { case "lol": s.AutoClipLol = v; return; case "cs2": s.AutoClipCs2 = v; return; case "dota2": s.AutoClipDota = v; return; case "rl": s.AutoClipRl = v; return; case "f1": s.AutoClipF1 = v; return; }
            Edit(s, g => g.On = v);
        }
        public string Events_(AppSettings s)
        {
            switch (Id) { case "lol": return s.LolEvents; case "cs2": return s.Cs2Events; case "dota2": return s.DotaEvents; case "rl": return s.RlEvents; case "f1": return s.F1Events; }
            return Clip(s).Events ?? DefaultEvents;
        }
        public void SetEvents(AppSettings s, string v)
        {
            switch (Id) { case "lol": s.LolEvents = v; return; case "cs2": s.Cs2Events = v; return; case "dota2": s.DotaEvents = v; return; case "rl": s.RlEvents = v; return; case "f1": s.F1Events = v; return; }
            Edit(s, g => g.Events = v);
        }
        public int PortOf(AppSettings s)
        {
            switch (Id) { case "cs2": case "dota2": return s.GsiPort; case "rl": return s.RlPort; case "f1": return s.F1Port > 0 ? s.F1Port : Port; }
            int p = Clip(s).Port; return p > 0 ? p : Port;
        }
        public void SetPort(AppSettings s, int v)
        {
            switch (Id) { case "cs2": case "dota2": s.GsiPort = v; return; case "rl": s.RlPort = v; return; case "f1": s.F1Port = v; return; }
            Edit(s, g => g.Port = v);
        }
        public int LengthOf(GameClip g) => g != null && g.Length > 0 ? g.Length : Length > 0 ? Length : 30;

        // ─────────────────────────────────────────────
        //  게임 표
        // ─────────────────────────────────────────────
        static (string, string, bool)[] E(params string[] keys) => keys.Select(k => { bool off = k[0] == '-'; k = k.TrimStart('-'); return (k, ClipTags.Name(k), !off); }).ToArray();   // '-' = 기본 꺼짐
        const string Shm = "게임이 다른 프로그램용으로 공개한 자료를 읽습니다. 순위 · 랩 · 피해 값의 변화로 알아내므로 앞차가 나가서 오른 순위도 잡힐 수 있습니다. ";
        static readonly string[] Race = { "RaceWin", "RaceEnd", "BestLap", "PosUp", "-Collision" };

        public static readonly GameDef[] All =
        {
            // ── 예전부터 지원 ──
            new GameDef { Id = "lol", Ko = "리그 오브 레전드", En = "League of Legends", Exe = new[] { "League of Legends.exe" }, Proof = Proof.Main, Make = () => new LolFeed(),
                Setup = "따로 할 일이 없습니다. 게임이 여는 라이브 클라이언트 API 에 게임 안에서만 연결됩니다.",
                Events = new[] { ("ChampionKill", "킬", true), ("Multikill", "멀티킬 (더블~펜타)", true), ("Ace", "에이스", true), ("FirstBlood", "퍼스트 블러드", true), ("Steal", "오브젝트 스틸", true), ("DragonKill", "드래곤", true), ("BaronKill", "바론", true),
                    ("HeraldKill", "전령", false), ("HordeKill", "공허 유충", false), ("Assist", "어시스트", false), ("TurretKilled", "포탑 파괴", false), ("InhibKilled", "억제기 파괴", false), ("Win", "승리", false), ("Death", "데스 (내가 죽은 장면)", false) } },
            new GameDef { Id = "cs2", Ko = "카운터 스트라이크 2", En = "Counter-Strike 2", Exe = new[] { "cs2.exe" }, Proof = Proof.Main, Port = 48210,
                Setup = "[게임에 설정 파일 설치]를 누르고 게임을 다시 시작하세요 (한 번만). 게임이 이 PC 의 Rewynd 로 상태를 보냅니다.", InstallLabel = "게임에 설정 파일 설치",
                Events = E("Kill", "Headshot", "DoubleKill", "Multi3", "Multi4", "Ace", "MVP", "-Assist", "-RoundWin", "-Death") },
            new GameDef { Id = "dota2", Ko = "도타 2", En = "Dota 2", Exe = new[] { "dota2.exe" }, Proof = Proof.Main, Port = 48210,
                Setup = "[게임에 설정 파일 설치]를 누르고, Steam 의 Dota 2 › 속성 › 시작 옵션에 -gamestateintegration 을 적은 뒤 게임을 다시 시작하세요. 이지스 획득은 1.8.0 까지 만든 설정 파일로는 안 되므로 다시 설치해야 합니다.", InstallLabel = "게임에 설정 파일 설치",
                Events = E("Kill", "DoubleKill", "TripleKill", "UltraKill", "Rampage", "Aegis", "-Assist", "-Win", "-Death") },
            new GameDef { Id = "rl", Ko = "로켓 리그", En = "Rocket League", Exe = new[] { "RocketLeague.exe" }, Proof = Proof.Main, Port = 49124, Make = () => new RlFeed(),
                Setup = "[Stats API 켜기]를 누르고 게임을 다시 시작하세요 (한 번만). 게임이 이 PC 안에서만 이벤트를 보내며, 직접 플레이하는 차를 기준으로 합니다.", InstallLabel = "Stats API 켜기 (설정 파일 만들기)", Install = s => GameEvents.InstallRlConfig(s.RlPort),
                Events = E("Goal", "Assist", "-Save", "EpicSave", "Demolish", "HatTrick", "AerialGoal", "LongGoal", "BicycleGoal", "BackwardsGoal", "TurtleGoal", "HoopsGoal", "PoolShot", "OvertimeGoal", "Win", "-MVP", "-Savior", "-Playmaker", "-OwnGoal", "-HighFive", "-LowFive", "-Shot") },
            new GameDef { Id = "f1", Ko = "F1 22 ~ F1 25 (2019 ~ 2021 은 시험)", En = "F1 22 – F1 25 (2019 – 2021 experimental)", Exe = new[] { "F1_2019.exe", "F1_2019_dx12.exe", "F1_2020.exe", "F1_2020_dx12.exe", "F1_2021_dx12.exe", "F1_22.exe", "F1_23.exe", "F1_24.exe", "F1_25.exe" }, Proof = Proof.Main, Port = 20777, Make = () => new F1Feed(),
                Setup = "게임 설정 › 텔레메트리 설정: UDP 텔레메트리 켬 · IP 127.0.0.1 · 포트는 아래 값 · UDP 형식 = 게임 연도. 다른 텔레메트리 앱(SimHub 등)이 같은 포트를 쓰면 한쪽만 받을 수 있으니 그 앱의 '포워딩'으로 보내 주세요. 콘솔은 캡처 대상이 캡처보드일 때 받습니다. 충돌은 F1 24 부터 됩니다.",
                Events = new[] { ("Overtake", "추월", true), ("FastestLap", "최고 랩", true), ("RaceWin", "우승", true), ("Collision", "충돌", false) } },

            // ── 시험: 실제 게임이 남긴 파일로 확인 ──
            new GameDef { Id = "ez2on", Ko = "EZ2ON REBOOT : R", En = "EZ2ON REBOOT : R", Exe = new[] { "EZ2ON.exe" }, Proof = Proof.Files, Make = () => new Ez2onFeed(), Length = 150, PathLabel = "Replay 폴더",
                Setup = "게임 설정에서 리플레이 자동 저장이 켜져 있어야 합니다. 곡이 끝나면 생기는 리플레이 파일의 이름과 시각만 봅니다 (내용은 읽지 않음). 올 콤보 · ALL KOOL 은 화면 샘플이 있어야 구분할 수 있습니다.", Events = E("NewRecord", "SongEnd") },
            new GameDef { Id = "r6", Ko = "레인보우 식스 시즈", En = "Rainbow Six Siege", Exe = new[] { "RainbowSix.exe", "RainbowSix_Vulkan.exe" }, Proof = Proof.Files, Make = () => new SiegeFeed(), Length = 45, PathLabel = "MatchReplay 폴더",
                Setup = "게임 설정에서 매치 리플레이가 켜져 있어야 합니다. 라운드가 끝날 때마다 마지막 장면을 저장합니다. 킬은 게임이 알려 주지 않습니다.", Events = E("RoundEnd") },
            new GameDef { Id = "pubg", Ko = "배틀그라운드", En = "PUBG: BATTLEGROUNDS", Exe = new[] { "TslGame.exe" }, Proof = Proof.Files, Make = () => new PubgFeed(), Length = 40, PathLabel = "Demos 폴더",
                Setup = "게임 설정에서 리플레이 저장이 켜져 있어야 합니다. 이 게임은 경기에서 나온 뒤에야 기록을 한꺼번에 쓰므로 킬 클립은 만들 수 없고, 경기의 마지막 장면만 저장합니다. 킬 장면을 남기려면 녹화 시작 단축키로 전체 녹화를 하세요. 경기에서 나오면 녹화에 킬 책갈피가 달립니다 (자동 클립을 꺼 두어도 됩니다).", Events = E("MatchEnd") },

            // ── 시험: 슈팅 · 대전 · 스포츠 ──
            new GameDef { Id = "warthunder", Ko = "워 썬더", En = "War Thunder", Exe = new[] { "aces.exe" }, Make = () => new WarThunderFeed(), NameLabel = "게임 안의 내 이름",
                Setup = "게임이 켜 두는 전투 기록(127.0.0.1:8111)을 읽습니다. 게임이 누가 나인지 알려 주지 않으므로 이름(클랜 표시 없이)을 꼭 적어야 합니다.", Events = E("Kill", "Win", "-Death") },
            new GameDef { Id = "tf2", Ko = "팀 포트리스 2", En = "Team Fortress 2", Exe = new[] { "tf_win64.exe", "tf.exe" }, Make = () => new Tf2Feed(), NameLabel = "스팀 이름", PathLabel = "console.log",
                Setup = "Steam 의 게임 속성 › 시작 옵션에 -condebug 를 적으면 게임이 킬 기록을 파일로 남깁니다.", Events = E("CritKill", "-Kill", "-Death") },
            new GameDef { Id = "rematch", Ko = "리매치", En = "REMATCH", Exe = new[] { "RuntimeClient-Win64-Shipping.exe", "RuntimeClient-WinGDK-Shipping.exe" }, Make = () => new RematchFeed(), PathLabel = "Runtime.log", Setup = "따로 할 일이 없습니다. 게임 로그에 적히는 내 골 · 어시스트만 봅니다.", Events = E("Goal", "Assist", "Win", "-Save") },
            new GameDef { Id = "deadlock", Ko = "데드락", En = "Deadlock", Exe = new[] { "deadlock.exe", "project8.exe" }, Length = 40, PathLabel = "console.log",
                Make = () => new RuleFeed(f => RuleFeed.Steam(@"Deadlock\game\citadel\console.log"), @"OnGameStateChanged: GameInProgress", (@"OnGameStateChanged: PostGame", "MatchEnd", true)), Setup = "시작 옵션에 -condebug 를 적으세요. 킬은 게임이 기록하지 않아 경기의 마지막 장면만 저장합니다.", Events = E("MatchEnd") },
            new GameDef { Id = "tarkov", Ko = "이스케이프 프롬 타르코프", En = "Escape from Tarkov", Exe = new[] { "EscapeFromTarkov.exe" }, Length = 40, PathLabel = "Logs 폴더",
                Make = () => new RuleFeed(f => RuleFeed.New(f.By(0, "Logs"), "*network-connection*.log", true), @"\|network-connection\|Connect \(address:", (@"\|network-connection\|Disconnect \(address:", "MatchEnd", true)), Setup = "따로 할 일이 없습니다. 레이드에서 나온 순간의 앞 장면을 저장합니다. 킬 · 사망은 기록되지 않습니다.", Events = E("MatchEnd") },
            new GameDef { Id = "fallguys", Ko = "폴 가이즈", En = "Fall Guys", Exe = new[] { "FallGuys_client_game.exe" }, Make = () => new FallGuysFeed(), Length = 60, PathLabel = "Player.log", Setup = "따로 할 일이 없습니다. 우승은 '마지막 라운드가 결승이고 통과함'으로 알아냅니다.", Events = E("Win", "-Qualified", "-Eliminated") },
            new GameDef { Id = "aoe4", Ko = "에이지 오브 엠파이어 4", En = "Age of Empires IV", Exe = new[] { "RelicCardinal.exe" }, Make = () => new Aoe4Feed(), NameLabel = "게임 안의 내 이름", Length = 40, PathLabel = "warnings.log", Setup = "게임 로그의 패배 기록을 읽습니다. 승리는 1:1 경기에서만 알 수 있습니다.", Events = E("Win", "-Lose") },
            new GameDef { Id = "sc2", Ko = "스타크래프트 II", En = "StarCraft II", Exe = new[] { "SC2_x64.exe", "SC2.exe" }, Make = () => new Sc2Feed(), NameLabel = "게임 안의 내 이름", NameOptional = true, Setup = "따로 할 일이 없습니다. 게임이 여는 로컬 주소(6119)에서 승패를 읽습니다. 다른 사람과 겨루면 내 이름을 적어야 합니다.", Events = E("Win", "-Lose") },
            new GameDef { Id = "lor", Ko = "레전드 오브 룬테라", En = "Legends of Runeterra", Exe = new[] { "LoR.exe" }, Make = () => new LorFeed(), Port = 21337, Setup = "게임 설정의 타사 앱 연결(포트 21337)이 켜져 있어야 합니다.", Events = E("Win", "-Lose") },
            new GameDef { Id = "eternalreturn", Ko = "이터널 리턴", En = "Eternal Return", Exe = new[] { "EternalReturn.exe" }, Make = () => new EternalReturnFeed(), Length = 40, PathLabel = "Player.log", Setup = "따로 할 일이 없습니다. 게임 로그로 경기가 끝난 때를 알아내 마지막 장면을 저장합니다. 킬 · 승리는 화면 샘플이 있어야 합니다.", Events = E("MatchEnd") },

            // ── 시험: 레이싱 · 비행 ──
            new GameDef { Id = "forza", Ko = "포르자 호라이즌 4 · 5 · 6 / 모터스포츠", En = "Forza Horizon 4 · 5 · 6 / Motorsport", Exe = new[] { "ForzaHorizon4.exe", "ForzaHorizon5.exe", "ForzaHorizon6.exe", "ForzaMotorsport7.exe", "forza_steamworks_release_final.exe", "forza_gaming.desktop.x64_release_final.exe" }, Port = 5310, Make = () => new ForzaFeed(),
                Setup = "게임 설정 › HUD 및 게임플레이 › 데이터 출력(Data Out) 켬 · IP 127.0.0.1 · 포트는 아래 값 (5200 ~ 5300 은 게임이 쓰므로 피하세요). 모터스포츠는 형식을 '차량 대시'로 고릅니다. 결승은 게임이 따로 알려 주지 않아 마지막 랩 기록으로 짐작합니다.", Events = E("RaceWin", "RaceEnd", "BestLap", "PosUp") },
            new GameDef { Id = "ac", Ko = "아세토 코르사", En = "Assetto Corsa", Exe = new[] { "acs.exe", "acs_x86.exe" }, Make = () => new AcFeed(false), Setup = Shm + "따로 할 일이 없습니다.", Events = E(Race) },
            new GameDef { Id = "acc", Ko = "아세토 코르사 컴페티치오네", En = "Assetto Corsa Competizione", Exe = new[] { "AC2-Win64-Shipping.exe" }, Make = () => new AcFeed(true), Setup = Shm + "따로 할 일이 없습니다.", Events = E(Race) },
            new GameDef { Id = "acevo", Ko = "아세토 코르사 EVO", En = "Assetto Corsa EVO", Exe = new[] { "AssettoCorsaEVO.exe" }, Make = () => new AcEvoFeed(), Setup = Shm + "게임 업데이트로 자료의 모양이 바뀌면 멈출 수 있습니다.", Events = E(Race) },
            new GameDef { Id = "iracing", Ko = "아이레이싱", En = "iRacing", Exe = new[] { "iRacingSim64DX11.exe" }, Make = () => new IRacingFeed(), Setup = Shm + "공식 SDK 를 쓰며 따로 할 일이 없습니다.", Events = E(Race) },
            new GameDef { Id = "lmu", Ko = "르망 얼티밋", En = "Le Mans Ultimate", Exe = new[] { "Le Mans Ultimate.exe" }, Make = () => new RfFeed(true), Setup = Shm + "게임 설정 › Gameplay › Enable Plugins 를 켜고 다시 시작하세요.", Events = E("RaceWin", "RaceEnd", "BestLap", "PosUp") },
            new GameDef { Id = "ams2", Ko = "오토모빌리스타 2 · 프로젝트 카스 1 · 2 · 3", En = "Automobilista 2 · Project CARS 1 · 2 · 3", Exe = new[] { "AMS2AVX.exe", "AMS2.exe", "pCARS2AVX.exe", "pCARS2.exe", "pCARS3.exe", "pCARS3AVX.exe", "pCARS64.exe", "pCARS.exe" }, Make = () => new PcarsFeed(), Setup = Shm + "게임 설정 › 시스템 › Shared Memory 를 'Project CARS 2' 로 고르세요.", Events = E(Race) },
            new GameDef { Id = "raceroom", Ko = "레이스룸", En = "RaceRoom Racing Experience", Exe = new[] { "RRRE64.exe", "RRRE.exe" }, Make = () => new RaceRoomFeed(), Setup = Shm + "따로 할 일이 없습니다.", Events = E(Race) },
            new GameDef { Id = "wreckfest2", Ko = "렉페스트 2", En = "Wreckfest 2", Exe = new[] { "Wreckfest2.exe" }, Port = 23123, Make = () => new Wreckfest2Feed(), Setup = "게임 저장 폴더의 telemetry 설정 파일에서 UDP 의 enabled 를 1 로 바꾸세요 (받는 곳 127.0.0.1, 포트는 아래 값).", Events = E("RaceWin", "Wreck", "-RaceEnd", "-Crash") },
            new GameDef { Id = "dirt", Ko = "더트 랠리 1 · 2 / 더트 4", En = "DiRT Rally 1 · 2 / DiRT 4", Exe = new[] { "drt.exe", "dirtrally2.exe", "dirt4.exe" }, Port = 20777, Make = () => new DirtFeed(), Setup = "문서 › My Games › (게임) › hardwaresettings › hardware_settings_config.xml 의 udp 줄을 enabled=\"true\" extradata=\"3\" ip=\"127.0.0.1\" port=\"20777\" 로 바꾸세요.", Events = E("RaceEnd") },
            new GameDef { Id = "wrc", Ko = "EA SPORTS WRC", En = "EA SPORTS WRC", Exe = new[] { "WRC.exe" }, Port = 20790, Make = () => new WrcFeed(), Setup = "[텔레메트리 설정 추가]를 누르고 게임을 다시 시작하세요. 게임의 telemetry 설정에 Rewynd 항목 하나만 더하고 원본은 .renow.bak 으로 남깁니다.", InstallLabel = "텔레메트리 설정 추가", Install = s => WrcFeed.Install(Get("wrc").PortOf(s)), Events = E("RaceEnd", "Crash") },
            new GameDef { Id = "lfs", Ko = "라이브 포 스피드", En = "Live for Speed", Exe = new[] { "LFS.exe" }, Port = 29999, Make = () => new LfsFeed(), Setup = "게임에서 /insim 29999 를 입력하세요 (포트는 아래 값과 같게).", Events = E("RaceWin", "RaceEnd", "BestLap", "-Collision") },
            new GameDef { Id = "il2", Ko = "IL-2 그레이트 배틀", En = "IL-2 Great Battles", Exe = new[] { "Il-2.exe" }, Make = () => new Il2Feed(), NameLabel = "조종사 이름", NameOptional = true, PathLabel = "missionReport 폴더", Setup = "게임 폴더의 data\\startup.cfg 에서 [KEY = system] 아래 mission_text_log = 1 로 바꾸세요.", Events = E("Kill", "Death", "-Landing") },
            new GameDef { Id = "xplane", Ko = "X-Plane 12", En = "X-Plane 12", Exe = new[] { "X-Plane.exe" }, Port = 8086, Make = () => new XPlaneFeed(), Setup = "12.1.1 이상에서 따로 할 일이 없습니다 (네트워크 설정에서 들어오는 연결을 막지 않아야 함).", Events = E("Crash") },
            new GameDef { Id = "bms", Ko = "팰컨 BMS", En = "Falcon BMS", Exe = new[] { "Falcon BMS.exe" }, Make = () => new BmsFeed(), Setup = "따로 할 일이 없습니다. 격추는 알려 주지 않습니다.", Events = E("Eject", "Crash", "-Hit", "-Landing") },

            // ── 시험: RPG · 협동 · 로그라이크 · 카드 ──
            new GameDef { Id = "minecraft", Ko = "마인크래프트 (자바)", En = "Minecraft: Java Edition", Exe = new[] { "javaw.exe" }, Make = () => new MinecraftFeed(), NameLabel = "게임 안의 내 이름", NameOptional = true, PathLabel = "로그 폴더", Rules = true,
                Setup = "게임 로그(logs\\latest.log)의 채팅 줄을 읽습니다. 로그 폴더는 런처마다 달라 못 찾으면 직접 고르세요. 서버가 사망 문구를 바꾸면 못 잡으니 아래 규칙으로 더할 수 있습니다.", Events = E("Kill", "Death", "Challenge", "-Advancement") },
            new GameDef { Id = "poe", Ko = "패스 오브 엑자일 1 · 2", En = "Path of Exile 1 · 2", Exe = new[] { "PathOfExile.exe", "PathOfExileSteam.exe", "PathOfExile_x64.exe", "PathOfExile_x64Steam.exe", "PathOfExile_x64_KG.exe", "PathOfExile_KG.exe", "PathOfExile2.exe" }, Make = () => new PoeFeed(), NameLabel = "캐릭터 이름", PathLabel = "logs 폴더",
                Setup = "게임 로그에는 파티원의 사망도 적히므로 캐릭터 이름을 꼭 적으세요 (쉼표로 여러 개). 보스 처치는 기록되지 않습니다.", Events = E("Death", "-LevelUp") },
            new GameDef { Id = "wow", Ko = "월드 오브 워크래프트", En = "World of Warcraft", Exe = new[] { "Wow.exe", "WowClassic.exe", "WowB.exe" }, Make = () => new WowFeed(), PathLabel = "Logs 폴더",
                Setup = "게임에서 /combatlog 를 입력해 전투 기록을 켜세요 (접속할 때마다). 게임이 전투가 끝난 뒤에 한꺼번에 쓰는 경우가 있어, 리플레이 길이를 전투 시간보다 길게 두어야 합니다.", Events = E("BossKill", "MissionDone", "Kill", "-Death") },
            new GameDef { Id = "swtor", Ko = "스타워즈: 구 공화국", En = "Star Wars: The Old Republic", Exe = new[] { "swtor.exe" }, Make = () => new SwtorFeed(), PathLabel = "CombatLogs 폴더", Setup = "환경 설정 › 사용자 인터페이스 › Enable Combat Logging To File 을 켜세요.", Events = E("Death", "-Kill") },
            new GameDef { Id = "eso", Ko = "엘더스크롤 온라인", En = "The Elder Scrolls Online", Exe = new[] { "eso64.exe" }, Make = () => new EsoFeed(), Length = 40, PathLabel = "Encounter.log", Setup = "게임에서 /encounterlog 를 입력해 전투 기록을 켜세요.", Events = E("BossKill", "MissionDone", "Death") },
            new GameDef { Id = "elite", Ko = "엘리트 데인저러스", En = "Elite Dangerous", Exe = new[] { "EliteDangerous64.exe" }, Make = () => new EliteFeed(), PathLabel = "저널 폴더", Setup = "따로 할 일이 없습니다. 게임의 공식 저널을 읽습니다.", Events = E("Kill", "Death", "-Bounty", "-MissionDone", "-LevelUp") },
            new GameDef { Id = "eve", Ko = "이브 온라인", En = "EVE Online", Exe = new[] { "exefile.exe" }, Make = () => new EveFeed(), PathLabel = "Gamelogs 폴더", Setup = "따로 할 일이 없습니다. NPC 처치(현상금)만 기록됩니다. 함선 손실 · 플레이어 격추는 기록되지 않습니다.", Events = E("Bounty") },
            new GameDef { Id = "warframe", Ko = "워프레임", En = "Warframe", Exe = new[] { "Warframe.x64.exe" }, Make = () => new WarframeFeed(), PathLabel = "EE.log", Setup = "따로 할 일이 없습니다. 게임이 기록을 늦게 쓸 때가 있어 리플레이 길이를 30초보다 길게 두세요.", Events = E("MissionDone", "-MissionFail", "-Death") },
            new GameDef { Id = "starcitizen", Ko = "스타 시티즌", En = "Star Citizen", Exe = new[] { "StarCitizen.exe" }, Make = () => new StarCitizenFeed(), NameLabel = "핸들", NameOptional = true, PathLabel = "Game.log", Setup = "요즘 버전은 킬을 기록하지 않고 내 사망도 일부만 기록합니다.", Events = E("Death", "Kill") },
            new GameDef { Id = "peak", Ko = "PEAK", En = "PEAK", Exe = new[] { "PEAK.exe" }, PathLabel = "Player.log", Make = () => new RuleFeed(f => RuleFeed.LL(@"LandCrab\PEAK\Player.log"), null, (@"^Segment complete: \d+", "Checkpoint", false)), Setup = "따로 할 일이 없습니다. 구간을 통과한 장면만 저장합니다 (일행 전체 기준).", Events = E("Checkpoint") },
            new GameDef { Id = "repo", Ko = "R.E.P.O.", En = "R.E.P.O.", Exe = new[] { "REPO.exe" }, PathLabel = "Player.log", Length = 40, Make = () => new RuleFeed(f => RuleFeed.LL(@"semiwork\Repo\Player.log"), @"(?:Changed|updated) level to: Level - (?!Shop|Arena|Lobby|Main)", (@"(?:Changed|updated) level to: Level - Shop", "MissionDone", true), (@"(?:Changed|updated) level to: Level - Arena", "MissionFail", true)),
                Setup = "따로 할 일이 없습니다. 맵이 상점(성공) · 아레나(전멸)로 바뀌는 때만 압니다. 더 자세한 이벤트는 모드에서 외부 이벤트로 보낼 수 있습니다.", Events = E("MissionDone", "MissionFail") },
            new GameDef { Id = "phasmo", Ko = "파스모포비아", En = "Phasmophobia", Exe = new[] { "Phasmophobia.exe" }, PathLabel = "Player.log", Length = 60, Make = () => new RuleFeed(f => RuleFeed.LL(@"Kinetic Games\Phasmophobia\Player.log"), @"^Loaded Level: (?!Main ?Menu)", (@"^Loaded Level: Main ?Menu", "MatchEnd", true)), Setup = "따로 할 일이 없습니다. 계약이 끝나고 로비로 돌아온 때만 압니다.", Events = E("MatchEnd") },
            new GameDef { Id = "valheim", Ko = "발헤임", En = "Valheim", Exe = new[] { "valheim.exe" }, PathLabel = "Player.log", Make = () => new RuleFeed(f => RuleFeed.LL(@"IronGate\Valheim\Player.log"), null, (@"Starting music boss_", "BossStart", false)), Setup = "따로 할 일이 없습니다. 보스 음악이 시작된 때만 압니다.", Events = E("BossStart") },
            new GameDef { Id = "hearthstone", Ko = "하스스톤", En = "Hearthstone", Exe = new[] { "Hearthstone.exe" }, Make = () => new HearthstoneFeed(), NameLabel = "배틀태그 이름", NameOptional = true, PathLabel = "Logs 폴더", Setup = "[로그 켜기]를 누르고 게임을 다시 시작하세요 (덱 트래커를 쓰면 이미 켜져 있음). 관전은 무시합니다.", InstallLabel = "로그 켜기 (log.config)", Install = s => HearthstoneFeed.Install(), Events = E("Win", "-Lose") },
            new GameDef { Id = "mtga", Ko = "매직 더 개더링 아레나", En = "Magic: The Gathering Arena", Exe = new[] { "MTGA.exe" }, Make = () => new MtgaFeed(), NameLabel = "게임 안의 내 이름", NameOptional = true, PathLabel = "Player.log", Setup = "게임 설정 › 계정 › Detailed Logs (Plugin Support) 를 켜고 다시 시작하세요.", Events = E("Win", "-Lose") },
            new GameDef { Id = "sts2", Ko = "슬레이 더 스파이어 2", En = "Slay the Spire 2", Exe = new[] { "SlayTheSpire2.exe" }, Make = () => new SpireFeed(true), Length = 40, PathLabel = "저장 폴더", Setup = "따로 할 일이 없습니다. 한 판이 끝나면 생기는 기록 파일을 읽습니다.", Events = E("Win", "-Lose") },
            new GameDef { Id = "sts1", Ko = "슬레이 더 스파이어", En = "Slay the Spire", Exe = new[] { "SlayTheSpire.exe" }, Make = () => new SpireFeed(false), Length = 40, PathLabel = "runs 폴더", Setup = "따로 할 일이 없습니다. 한 판이 끝나면 생기는 기록 파일을 읽습니다.", Events = E("Win", "-Lose") },
            new GameDef { Id = "ror2", Ko = "리스크 오브 레인 2", En = "Risk of Rain 2", Exe = new[] { "Risk of Rain 2.exe" }, Make = () => new Ror2Feed(), Length = 40, PathLabel = "History 폴더", Setup = "따로 할 일이 없습니다. 한 판이 끝나면 생기는 기록 파일을 읽습니다.", Events = E("Win", "Lose") },
            new GameDef { Id = "balatro", Ko = "발라트로", En = "Balatro", Exe = new[] { "Balatro.exe" }, Make = () => new BalatroFeed(), PathLabel = "저장 폴더", Setup = "따로 할 일이 없습니다. 게임이 계속 갱신하는 저장 파일을 읽습니다 (바꾸지 않음).", Events = E("Win", "BestHand", "-BossKill") },
            new GameDef { Id = "vrchat", Ko = "VRChat", En = "VRChat", Exe = new[] { "VRChat.exe" }, PathLabel = "로그 폴더", Make = () => new RuleFeed(f => RuleFeed.New(RuleFeed.LLDir(@"VRChat\VRChat"), "output_log_*.txt"), null, (@"\[VRC Camera\] Took screenshot to: ", "Screenshot", false)), Setup = "따로 할 일이 없습니다. 게임 안 카메라로 사진을 찍은 때의 앞뒤를 저장합니다.", Events = E("Screenshot") },
            new GameDef { Id = "etterna", Ko = "에테르나", En = "Etterna", Exe = new[] { "Etterna.exe" }, Make = () => new EtternaFeed(), Length = 150, PathLabel = "ReplaysV2 폴더", Setup = "따로 할 일이 없습니다. 곡이 끝나면 생기는 기록 파일로 압니다.", Events = E("SongEnd") },
            new GameDef { Id = "yarg", Ko = "YARG", En = "YARG", Exe = new[] { "YARG.exe" }, Length = 150, PathLabel = "currentSong.txt", Make = () => new SongFileFeed(() => new[] { "", "release\\", "nightly\\" }.Select(s => RuleFeed.LLDir(@"YARC\YARG\" + s + "currentSong.txt")).ToArray()), Setup = "따로 할 일이 없습니다. 지금 곡 파일이 비워지는 때(곡 끝)를 봅니다.", Events = E("SongEnd") },
            new GameDef { Id = "clonehero", Ko = "클론 히어로", En = "Clone Hero", Exe = new[] { "Clone Hero.exe" }, Length = 150, PathLabel = "currentsong.txt", Make = () => new SongFileFeed(() => new[] { @"Clone Hero\currentsong.txt", @"Clone Hero\PlayerData\currentsong.txt" }.Select(p => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), p)).ToArray()), Setup = "게임 설정에서 '현재 곡 내보내기(Export Current Song)'를 켜세요. 곡이 끝난 때만 압니다.", Events = E("SongEnd") },
            new GameDef { Id = "steam", Ko = "스팀 업적 (모든 스팀 게임)", En = "Steam achievements (any Steam game)", Exe = new[] { "steam.exe" }, Make = () => new SteamAchFeed(), AnyGame = true, Setup = "따로 할 일이 없습니다. 지금 켜진 스팀 게임의 업적 기록 파일을 봅니다. 게임에 따라 스팀이 늦게 쓰면 저장하지 못할 수 있습니다.", Events = E("Achievement") },

            // ── 다른 프로그램이 있어야 함 ──
            new GameDef { Id = "external", Ko = "외부 이벤트 (모드 · 스크립트)", En = "External events (mods · scripts)", Exe = new string[0], Proof = Proof.External, AnyGame = true, Setup = "R.E.P.O. 모드 · FiveM 리소스(서버 쪽) · Roblox · 마인크래프트 보조 프로그램 등이 이 PC 안에서 POST /api/event 로 클립을 요청할 수 있습니다. 주소 · 키는 '연동 · 공유' 페이지에, 쓰는 법은 README 에 있습니다." },
            new GameDef { Id = "djmax", Ko = "DJMAX RESPECT V", En = "DJMAX RESPECT V", Exe = new[] { "DJMAX RESPECT V.exe" }, Proof = Proof.External, Port = 30110, Make = () => new OvermaxFeed(), Length = 150, Goal = true, PathLabel = "Overmax 폴더", Setup = "무료 프로그램 Overmax(github.com/orphera/overmax)를 켜고 고급 설정에서 로컬 IPC 를 켜세요. Rewynd 는 게임을 건드리지 않고 Overmax 가 알려 주는 결과만 받습니다.", Events = E("Perfect", "FullCombo", "NewRecord", "HighRate", "-SongClear") },
            new GameDef { Id = "osu", Ko = "osu!", En = "osu!", Exe = new[] { "osu!.exe" }, Proof = Proof.External, Port = 24050, Make = () => new OsuFeed(), Length = 150, Setup = "tosu(github.com/tosuapp/tosu)를 함께 켜 두세요. 리플레이 · 관전은 이름이 달라 저장하지 않습니다.", Events = E("Perfect", "FullCombo", "SongClear", "-SongFail") },
            new GameDef { Id = "beatsaber", Ko = "비트 세이버", En = "Beat Saber", Exe = new[] { "Beat Saber.exe" }, Proof = Proof.External, Make = () => new BeatSaberFeed(), Length = 150, Setup = "HTTP Status 또는 DataPuller 모드가 있어야 합니다.", Events = E("FullCombo", "SongClear", "-SongFail") },
            new GameDef { Id = "osrs", Ko = "올드스쿨 룬스케이프 (RuneLite)", En = "Old School RuneScape (RuneLite)", Exe = new[] { "RuneLite.exe" }, Proof = Proof.External, Make = () => new RuneLiteFeed(), PathLabel = "screenshots 폴더", Setup = "RuneLite 의 Screenshot 플러그인이 켜져 있어야 합니다 (기본 켜짐). 이벤트마다 생기는 그림 파일의 폴더와 이름만 봅니다.", Events = E("Pet", "BossKill", "Kill", "Death", "Drop", "-LevelUp", "-Quest", "-Achievement") },
            new GameDef { Id = "rf2", Ko = "rFactor 2", En = "rFactor 2", Exe = new[] { "rFactor2.exe" }, Proof = Proof.External, Make = () => new RfFeed(false), Setup = Shm + "The Iron Wolf 의 공유 메모리 플러그인이 있어야 합니다.", Events = E("RaceWin", "RaceEnd", "BestLap", "PosUp") },
            new GameDef { Id = "ets2", Ko = "유로 트럭 2 · 아메리칸 트럭", En = "Euro Truck Simulator 2 · American Truck Simulator", Exe = new[] { "eurotrucks2.exe", "amtrucks.exe" }, Proof = Proof.External, Make = () => new TruckFeed(), Setup = "scs-sdk-plugin 텔레메트리 플러그인(rev 11 이상)이 있어야 합니다. 배달 완료와 벌금(충돌 등)을 압니다.", Events = E("MissionDone", "-Collision") },
        };

        static Dictionary<string, GameDef> _map;
        public static GameDef Get(string id) => (_map ?? (_map = All.ToDictionary(d => d.Id))).TryGetValue(id, out var d) ? d : null;
    }
}
