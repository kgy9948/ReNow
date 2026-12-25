using System;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace ReplayLite
{
    public enum TargetKind { Monitor = 0, Window = 1, AutoGame = 2, Device = 3 }
    public enum MatchMode { Exe = 0, Title = 1 }
    public enum RateMode { Cbr = 0, Vbr = 1, Quality = 2 }
    public enum SpeedPreset { Performance = 0, Balanced = 1, Quality = 2 }
    public enum UiLevel { Simple = 0, Detailed = 1, Expert = 2 }
    /// <summary>비트레이트 프리셋: 필수(최소 화질) / 권장 / 상향(고화질) / 사용자 지정</summary>
    public enum BitratePreset { Essential = 0, Recommended = 1, High = 2, Custom = 3 }
    /// <summary>시스템 소리 캡처 방식</summary>
    public enum DesktopAudioMode { DefaultDevice = 0, Device = 1, TargetApp = 2, SelectedApps = 3, ExcludeApp = 4 }

    [DataContract]
    public sealed class AppSettings
    {
        // ── 캡처 대상 ─────────────────────────────
        [DataMember] public TargetKind Target;
        [DataMember] public int MonitorIndex;
        [DataMember] public MatchMode Match;
        [DataMember] public string WindowExe;
        [DataMember] public string WindowTitle;
        [DataMember] public bool CaptureCursor;
        [DataMember] public bool DesktopAudio;
        [DataMember] public bool Microphone;

        // ── 인코딩 ──────────────────────────────
        [DataMember] public string Encoder;          // "auto" 또는 h264_nvenc 등
        [DataMember] public SpeedPreset Preset;
        [DataMember] public RateMode Rate;
        [DataMember] public int BitrateKbps;
        [DataMember] public int Quality;             // CQ/CRF/QP 값 (낮을수록 고화질)
        [DataMember] public int Fps;
        /// <summary>NTSC 주사율 (Fps × 1000/1001 → 23.976 · 29.97 · 59.94 · 119.88)</summary>
        [DataMember] public bool FpsNtsc;
        [DataMember] public int OutputHeight;        // 0 = 원본
        [DataMember] public bool ZeroCopy;
        [DataMember] public int AudioBitrateKbps;
        [DataMember] public int AudioSyncMs;           // 소리 싱크 보정: + 면 소리를 앞당김, − 면 늦춤 (ms)

        // ── 리플레이 / 저장 ─────────────────────
        [DataMember] public int ReplaySeconds;
        /// <summary>녹화 방식: "keep" = 버퍼 유지 (OBS 리플레이 버퍼 · 저장해도 그대로, 다음 저장에 겹칠 수 있음)
        ///                     "cut"  = 저장 후 새로 시작 (NVIDIA 인스턴트 리플레이 · AMD ReLive · 저장한 구간 뒤부터 다시 모음)</summary>
        [DataMember] public string ReplayMode;
        /// <summary>홈의 저장 버튼 길이 (단축키 설정과 따로, 버튼 옆에서 직접 입력)</summary>
        [DataMember] public int BtnSaveSeconds;
        [DataMember] public int BtnShortSeconds;
        public bool CutAfterSave => ReplayMode == "cut";
        [DataMember] public int MaxMemoryMB;
        [DataMember] public int HotkeyKeys;          // System.Windows.Forms.Keys (수정자 포함)
        [DataMember] public string SaveDirectory;
        [DataMember] public string FilePrefix;
        [DataMember] public string FileSuffix;
        [DataMember] public string FileNamePattern;
        [DataMember] public string Extension;
        [DataMember] public bool SubfolderPerTarget;
        [DataMember] public int SaveCounter;

        // ── 일반 ────────────────────────────────
        [DataMember] public bool StartWithWindows;
        /// <summary>Windows 시작 시: off · normal · admin(UAC 창) · task(관리자, UAC 없음). null = 예전 설정에서 옮겨 옴</summary>
        [DataMember] public string StartupMode;
        /// <summary>Windows 시작 시 실행됐을 때: window(창 열기) · notify(최소화 · 백그라운드 알림) · quiet(최소화 · 알림 없음)</summary>
        [DataMember] public string StartupView;
        [DataMember] public bool AutoStartBuffer;
        [DataMember] public bool NotifyOnSave;
        [DataMember] public bool SoundOnSave;
        [DataMember] public string FfmpegPath;
        [DataMember] public int FfmpegPriority;      // 0 낮음, 1 보통, 2 높음

        // ── 2.0: 오디오 소스 ─────────────────────
        [DataMember] public DesktopAudioMode DesktopMode;
        [DataMember] public string DesktopDeviceId;   // "" = 기본 출력 장치
        [DataMember] public string MicDeviceId;       // "" = 기본 마이크
        [DataMember] public string AudioApps;         // 선택한 앱(exe, 쉼표 구분) / 제외할 앱
        [DataMember] public int DesktopVolume;        // %
        [DataMember] public int MicVolume;            // %
        /// <summary>녹음 믹서: 음소거 · 앱별 음량("discord=80,0;...")</summary>
        [DataMember] public bool DesktopMuted;
        [DataMember] public bool MicMuted;
        [DataMember] public string AppVolumes;
        [DataMember] public bool MultiTrack;          // 트랙1=믹스, 2=시스템/앱, 3=마이크

        // ── 2.0: 녹화 프리셋 / 고급 인코딩 ─────────
        [DataMember] public UiLevel Level;            // 간단 / 세부 / 전문가
        [DataMember] public BitratePreset BitPreset;
        [DataMember] public string Codec;             // h264 / hevc / av1
        [DataMember] public bool TenBit;
        [DataMember] public bool Hdr;
        [DataMember] public int KeyframeSec;
        [DataMember] public int BFrames;              // -1 = 인코더 기본값
        [DataMember] public string Profile;           // auto / baseline / main / high / main10
        [DataMember] public string ExtraEncoderArgs;  // 전문가: 추가 FFmpeg 인자
        /// <summary>사용자 녹화 프리셋 (QualityPresets 형식, 줄마다 하나)</summary>
        [DataMember] public string UserPresets;
        [DataMember] public bool FullRange;

        // ── 2.0: 클립 ───────────────────────────
        [DataMember] public int ShortSeconds;         // '짧게 저장' 길이
        [DataMember] public int HotkeyShortKeys;
        [DataMember] public int HotkeyToggleKeys;
        [DataMember] public int HotkeyRecordKeys;      // 녹화 시작/정지
        [DataMember] public int HotkeyRecordPauseKeys; // 녹화 일시정지/다시 시작
        [DataMember] public bool AutoGameFallbackMonitor;
        [DataMember] public bool Preview;              // 녹화 화면 미리 보기 (기본 꺼짐)
        [DataMember] public string VideoDevice;        // 캡처보드 · 웹캠 (DirectShow 이름)
        [DataMember] public string VideoDeviceSize;    // "" = 장치 기본, "1920x1080" …
        [DataMember] public int VideoDeviceFps;        // 0 = 장치 기본
        [DataMember] public string DeviceAudioId;      // 캡처보드 소리 (녹음 장치 ID, "" = 없음)
        [DataMember] public string ExtraGameExes;     // 게임으로 간주할 exe (쉼표)

        // ── 2.0: 자동 클립 (게임 이벤트) ───────────
        [DataMember] public bool AutoClip;
        [DataMember] public bool AutoClipLol;
        [DataMember] public string LolEvents;         // ChampionKill,Multikill,Ace,FirstBlood,DragonKill,BaronKill,HeraldKill,TurretKilled,InhibKilled,Death
        [DataMember] public bool AutoClipCs2;
        [DataMember] public bool AutoClipDota;
        [DataMember] public int GsiPort;
        // 2.0 이후: 로켓 리그 (Stats API) · F1 (UDP 텔레메트리)
        [DataMember] public bool AutoClipRl;
        [DataMember] public string RlEvents;          // Goal,Assist,Save,EpicSave,Demolish,HatTrick,AerialGoal,Win,Shot
        [DataMember] public int RlPort;               // Stats API WebSocket 포트 (WebPort)
        [DataMember] public bool AutoClipF1;
        [DataMember] public string F1Events;          // Overtake,FastestLap,RaceWin,Collision
        [DataMember] public int F1Port;
        // CS2 · Dota 2 이벤트 (1.8.0 까지는 고를 수 없었음 · null = 예전 설정에서 옮겨 오기 전)
        /// <summary>전체 녹화의 킬 책갈피: null = 킬만 · all = 킬과 기절 · off = 끔</summary>
        [DataMember] public string RecMarks;
        [DataMember] public string Cs2Events;
        [DataMember] public string DotaEvents;
        /// <summary>그 밖의 게임별 설정 (src/Auto/GameDef.cs 의 표 · 손댄 게임만 들어 있음)</summary>
        [DataMember] public System.Collections.Generic.List<GameClip> GameClips;
        [DataMember] public int ClipBeforeSec;
        [DataMember] public int ClipAfterSec;
        [DataMember] public int ClipCooldownSec;

        // ── 2.0: 오버레이 ───────────────────────
        [DataMember] public bool Overlay;
        [DataMember] public int OverlayCorner;        // 0 좌상 1 우상 2 좌하 3 우하
        [DataMember] public int OverlaySeconds;
        [DataMember] public bool RecIndicator;
        /// <summary>저장 알림 위치 0~8 (3×3: 0 왼쪽 위 · 1 위 가운데 · 2 오른쪽 위 · 3 왼쪽 가운데 · 4 화면 가운데 · 5 오른쪽 가운데 · 6 왼쪽 아래 · 7 아래 가운데 · 8 오른쪽 아래).
        /// -1 = 예전 설정(OverlayCorner)에서 가져옴</summary>
        [DataMember] public int OverlayPos;
        /// <summary>저장 알림 모양: 0 카드(제목 · 파일 이름) · 1 '클립 완료!' 한 줄 · 2 아이콘만 (표시 안 함 = Overlay 꺼짐)</summary>
        [DataMember] public int OverlayStyle;

        // ── ReNow 오버레이 (단축키로 여는 패널) ──
        /// <summary>오버레이 패널 사용 (기본 꺼짐 · 켜야 단축키를 등록)</summary>
        [DataMember] public bool Panel;
        [DataMember] public int PanelKeys;
        /// <summary>오버레이가 열린 동안 뒤 화면: 0 블러 · 1 어둡게 · 2 완전 까맣게 · 3 그대로</summary>
        [DataMember] public int PanelBackdrop;
        /// <summary>오버레이에 보일 칸 (쉼표): status · save · clips · mixer · settings</summary>
        [DataMember] public string PanelItems;
        /// <summary>오버레이에서 바꿀 수 있는 설정 (쉼표): replay · preset · mode · autoclip · notify · indicator · desktop · mic</summary>
        [DataMember] public string PanelSettings;
        public bool PanelHas(string key) => ("," + (PanelItems ?? "") + ",").Contains("," + key + ",");
        public bool PanelSet(string key) => ("," + (PanelSettings ?? "") + ",").Contains("," + key + ",");

        // ── 2.0: 연동 / 공유 ────────────────────
        [DataMember] public bool ApiEnabled;
        [DataMember] public int ApiPort;
        [DataMember] public string ApiKey;
        [DataMember] public string DiscordWebhook;
        [DataMember] public int ShareTargetMB;
        /// <summary>빠른 편집 · 보내기: 만든 파일을 1분 뒤 휴지통으로</summary>
        [DataMember] public bool ShareDeleteAfter;

        // ── 2.0: 테마 ───────────────────────────
        [DataMember] public string Theme;
        /// <summary>창 글꼴: 시스템에 설치된 글꼴 이름 (null/"" = 테마 기본)</summary>
        [DataMember] public string FontFamily;
        /// <summary>창 글꼴 크기 (퍼센트, 80~150 · 0/100 = 테마 기본)</summary>
        [DataMember] public int FontSizePercent;
        /// <summary>언어: auto(Windows 표시 언어) · ko · en</summary>
        [DataMember] public string Language;
        /// <summary>Windows 밝은/어두운 모드를 따라 짝 테마로 바꿈 (기본·라이트·심플·리퀴드·오픈소스 의 밝은↔다크)</summary>
        [DataMember] public bool ThemeFollowSystem;
        /// <summary>창 배율(%). Windows 배율 위에 더 곱한다 (모니터에 비해 글자·버튼이 작을 때). 0 = 100%</summary>
        [DataMember] public int UiScalePercent;
        /// <summary>처음 실행: 초기 설정을 마치기 전까지 true (버퍼를 켜지 않고 초기 설정 창을 띄움). 예전 설정 파일엔 없음 = false</summary>
        [DataMember] public bool SetupPending;
        /// <summary>(예전 설정 · 쓰지 않음) 업데이트 확인 · GitHub 버튼은 늘 빌드에 넣은 저장소(UpdateCheck.Repo)</summary>
        [DataMember] public string GitHubRepo;
        /// <summary>시작할 때 GitHub 에서 새 버전 확인 끄기 (기본: 켜짐 · 하루 한 번)</summary>
        [DataMember] public bool NoAutoUpdateCheck;
        /// <summary>업데이트를 설치한 뒤 ReNow 를 다시 켜지 않음 (기본: 다시 켬)</summary>
        [DataMember] public bool NoRelaunch;
        /// <summary>앱을 켤 때 부팅 애니메이션을 보지 않음</summary>
        [DataMember] public bool NoBootAnim;
        [DataMember] public long LastUpdateCheckTicks;   // UTC ticks (DateTime 은 JSON 직렬화가 시간대에 따라 깨질 수 있어 숫자로)

        // ── 리소스 제한 (DeckNow 와 같은 4가지) ──
        [DataMember] public string ResMode;          // auto / extreme / custom / off
        [DataMember] public int ResMaxFps;
        [DataMember] public int ResMaxHeight;        // 0 = 제한 없음
        [DataMember] public int ResMaxKbps;
        [DataMember] public int ResMaxMemoryMB;
        [DataMember] public bool ResLowPriority;
        [DataMember] public bool ResEco;
        [DataMember] public bool ResTrim;
        [DataMember] public int ResSpeed;           // -1 그대로 · 0 가장 빠르게 · 1 균형 · 2 품질
        [DataMember] public int ResFfPriority;      // 0 가장 낮음 ~ 4 매우 높음
        [DataMember] public int ResGpuPriority;
        [DataMember] public int ResSelfPriority;
        [DataMember] public bool ResCbr;
        [DataMember] public bool ResMemLow;
        [DataMember] public bool ResTimer;
        [DataMember] public bool ResMmcss;
        [DataMember] public string ResPower;        // keep · efficiency · balanced · high · ultimate
        [DataMember] public string ResCores;        // auto · efficient · performance
        /// <summary>실행 중에만 쓰는 녹화 프로세스 설정 (성능 프리셋이 정함 · 저장 안 함)</summary>
        [IgnoreDataMember] public int FfPriLevel = -1, FfGpuLevel = -1;
        [IgnoreDataMember] public string FfCores;
        [IgnoreDataMember] public bool FfMemLow;
        /// <summary>실행 중에만 쓰는 비트레이트 상한 (저장 안 함)</summary>
        [IgnoreDataMember] public int ResCapKbps;

        // ── 1.2: 스크린샷 · 저장 지연 · 저장 공간 · 푸시 투 토크 ──
        /// <summary>스크린샷 단축키 (0 = 끔) · 버퍼의 마지막 장면을 그림으로</summary>
        [DataMember] public int HotkeyShotKeys;
        /// <summary>스크린샷 형식: png · jpg</summary>
        [DataMember] public string ShotFormat;
        /// <summary>단축키로 저장할 때 누른 뒤 이만큼 더 담고 저장 (초, 0 = 바로)</summary>
        [DataMember] public int SaveDelaySec;
        /// <summary>저장 공간 관리: 클립 폴더가 이 크기(GB)를 넘으면 오래된 클립부터 휴지통으로 (0 = 끔)</summary>
        [DataMember] public int StorageMaxGB;
        /// <summary>이 날짜(일)보다 오래된 클립은 휴지통으로 (0 = 끔)</summary>
        [DataMember] public int StorageMaxDays;
        /// <summary>정리할 때 녹화 파일(…_녹화)은 남겨 둠</summary>
        [DataMember] public bool StorageKeepRecordings;
        /// <summary>저장 후 디스크 여유 공간이 이보다(GB) 적으면 경고 (0 = 끔)</summary>
        [DataMember] public int LowDiskGB;
        /// <summary>마이크: 0 늘 녹음 · 1 누르는 동안만 녹음(푸시 투 토크) · 2 누르는 동안 음소거(푸시 투 뮤트)</summary>
        [DataMember] public int PttMode;
        [DataMember] public int PttKeys;
        /// <summary>키를 뗀 뒤에도 이만큼(ms) 더 녹음 (말끝이 잘리지 않게)</summary>
        [DataMember] public int PttTailMs;

        // ── 1.5: 녹화 레이아웃 (화면 + 카메라 배치 · 기본 꺼짐: 꺼져 있으면 녹화 방식은 예전과 똑같음) ──
        [DataMember] public bool LayoutOn;
        [DataMember] public RecLayout Layout;
        /// <summary>이름을 붙여 저장해 둔 레이아웃</summary>
        [DataMember] public System.Collections.Generic.List<RecLayout> SavedLayouts;
        /// <summary>레이아웃에 겹칠 카메라 · 캡처보드 (DirectShow 이름, "" = 없음) · 해상도 · 프레임 · 소리(녹음 장치 ID)</summary>
        [DataMember] public string LayoutCam;
        [DataMember] public string LayoutCamSize;
        [DataMember] public int LayoutCamFps;
        [DataMember] public string LayoutCamAudioId;
        public bool LayoutActive => LayoutOn && Layout != null;

        // ── 1.12: 되감아 고르기 · 방금 것 다시 · 사건 줄 ──
        /// <summary>버퍼 잡아 두기 단축키 (게임을 나가지 않고 붙들어 둔 뒤 나중에 골라 저장)</summary>
        [DataMember] public int HotkeyHoldKeys;
        /// <summary>방금 것 다시 단축키 · 다시 볼 길이(초) · 자리(0~8) · 크기(0 작게 · 1 보통 · 2 크게)</summary>
        [DataMember] public int HotkeyPeekKeys;
        [DataMember] public int PeekSeconds;
        [DataMember] public int PeekPos;
        [DataMember] public int PeekSize;
        /// <summary>사건 줄에 적지 않음 (기본: 적음 · 이 PC 에만 14일)</summary>
        [DataMember] public bool NoEventLine;

        // ── 실험실 (Labs): 기본 꺼짐, 키 이름은 lab.<이름> ──
        [DataMember(Name = "lab.loudclip")] public bool LabLoudClip;
        [DataMember(Name = "lab.loudclip.level")] public int LabLoudLevel;
        [DataMember(Name = "lab.idlepause")] public bool LabIdlePause;
        [DataMember(Name = "lab.idlepause.min")] public int LabIdleMin;
        [DataMember(Name = "lab.slowmo")] public bool LabSlowMo;
        [DataMember(Name = "lab.slowmo.sec")] public int LabSlowSec;
        [DataMember(Name = "lab.soundcue")] public bool LabSoundCue;
        [DataMember(Name = "lab.soundcue.level")] public int LabCueLevel;      // 0 엄격 · 1 보통 · 2 느슨
        [DataMember(Name = "lab.soundcue.save")] public bool LabCueSave;       // 표시만이 아니라 클립도 저장
        [DataMember(Name = "lab.quietcut")] public bool LabQuietCut;
        [DataMember(Name = "lab.autocopy")] public bool LabAutoCopy;
        // 시스템 튜닝 (켜고 끌 때 원래 값을 labs.restore 에 백업 · 복원 — 진짜 상태는 LabTweaks.IsApplied, 이 값은 표시용 거울)
        [DataMember(Name = "lab.gpupref")] public bool LabGpuPref;
        [DataMember(Name = "lab.globaltimer")] public bool LabGlobalTimer;
        [DataMember(Name = "lab.mmcss")] public bool LabMmcss;

        // ── 인코더 감지 캐시 ─────────────────────
        [DataMember] public string ProbeKey;
        [DataMember] public string ProbeResult;      // "h264_nvenc,hevc_nvenc,libx264|dup"

        public const int DefaultHold = (int)(System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.Alt | System.Windows.Forms.Keys.F5), DefaultPeek = (int)(System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.Alt | System.Windows.Forms.Keys.F6);

        public AppSettings() { SetDefaults(); OverlayPos = 2; NewEvents(); }

        [OnDeserializing]
        void OnDeserializing(StreamingContext c) { SetDefaults(); }

        /// <summary>새로 설치했을 때만 켜 두는 이벤트 (업데이트한 사람은 고른 값 그대로)</summary>
        void NewEvents()
        {
            LolEvents = GameDef.Get("lol").DefaultEvents; RlEvents = GameDef.Get("rl").DefaultEvents;
            Cs2Events = GameDef.Get("cs2").DefaultEvents; DotaEvents = GameDef.Get("dota2").DefaultEvents;
        }

        /// <summary>1.8.0 까지의 설정: CS2 의 '데스'는 LoL 의 선택을 따라갔다 → 그대로 옮긴다</summary>
        void MigrateEvents()
        {
            if (Cs2Events == null) Cs2Events = GameDef.Get("cs2").DefaultEvents + (GameDef.Csv(LolEvents).Contains("Death") ? ",Death" : "");
            if (DotaEvents == null) DotaEvents = GameDef.Get("dota2").DefaultEvents;
            if (GameClips == null) GameClips = new System.Collections.Generic.List<GameClip>();
        }

        [OnDeserialized]
        void OnDeserialized(StreamingContext c) { MigrateEvents(); ResMode = ResourceLimits.Migrate(ResMode); FfPriLevel = -1; FfGpuLevel = -1; if (StartupView != "window" && StartupView != "quiet") StartupView = "notify";
            if (OverlayPos < 0 || OverlayPos > 8) OverlayPos = OverlayCorner == 0 ? 0 : OverlayCorner == 2 ? 6 : OverlayCorner == 3 ? 8 : 2;
            if (OverlayStyle < 0 || OverlayStyle > 2) OverlayStyle = 0;
            if (PanelBackdrop < 0 || PanelBackdrop > 3) PanelBackdrop = 0; }

        void SetDefaults()
        {
            Target = TargetKind.Monitor;
            MonitorIndex = 0;
            Match = MatchMode.Exe;
            WindowExe = "";
            WindowTitle = "";
            CaptureCursor = true;
            DesktopAudio = true;
            Microphone = false;

            Encoder = "auto";
            Preset = SpeedPreset.Balanced;
            Rate = RateMode.Cbr;
            BitrateKbps = 15000;
            Quality = 23;
            Fps = 60;
            OutputHeight = 0;
            ZeroCopy = true;
            AudioBitrateKbps = 160;

            ReplaySeconds = 30;
            ReplayMode = "keep";
            BtnSaveSeconds = 30;
            BtnShortSeconds = 15;
            MaxMemoryMB = 1024;
            HotkeyKeys = (int)(System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.Alt | System.Windows.Forms.Keys.F10);
            SaveDirectory = Brand.VideosDir();
            FilePrefix = "Replay";
            FileSuffix = "";
            FileNamePattern = "{prefix}_{target}_{date}_{time}{suffix}";
            Extension = "mp4";
            SubfolderPerTarget = false;
            SaveCounter = 0;

            StartWithWindows = false;
            AutoStartBuffer = true;
            StartupView = "notify";
            NotifyOnSave = true;
            SoundOnSave = true;
            FfmpegPath = "";
            FfmpegPriority = 1;
            ProbeKey = "";
            ProbeResult = "";

            DesktopMode = DesktopAudioMode.DefaultDevice;
            DesktopDeviceId = "";
            MicDeviceId = "";
            AudioApps = "";
            DesktopVolume = 100;
            MicVolume = 100;
            MultiTrack = false;

            Level = UiLevel.Simple;
            BitPreset = BitratePreset.Recommended;
            Codec = "h264";
            TenBit = false;
            Hdr = false;
            KeyframeSec = 2;
            BFrames = -1;
            Profile = "auto";
            ExtraEncoderArgs = "";
            UserPresets = "";
            FullRange = false;

            ShortSeconds = 15;
            HotkeyShortKeys = (int)(System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.Alt | System.Windows.Forms.Keys.F9);
            HotkeyToggleKeys = (int)(System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.Alt | System.Windows.Forms.Keys.F8);
            HotkeyRecordKeys = (int)(System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.Alt | System.Windows.Forms.Keys.F11);
            HotkeyRecordPauseKeys = (int)(System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.Alt | System.Windows.Forms.Keys.F12);
            AutoGameFallbackMonitor = true;
            ExtraGameExes = "";

            AutoClip = false;
            AutoClipLol = true;
            LolEvents = "ChampionKill,Multikill,Ace,FirstBlood,BaronKill,DragonKill";
            AutoClipCs2 = true;
            AutoClipDota = true;
            GsiPort = 48210;
            AutoClipRl = true;
            RlEvents = "Goal,Assist,EpicSave,Demolish,HatTrick,AerialGoal,Win";
            RlPort = 49124;
            AutoClipF1 = true;
            F1Events = "Overtake,FastestLap,RaceWin";
            F1Port = 20777;
            Cs2Events = null; DotaEvents = null;
            GameClips = new System.Collections.Generic.List<GameClip>();
            ClipBeforeSec = 15;
            ClipAfterSec = 3;
            ClipCooldownSec = 8;

            Overlay = true;
            OverlayCorner = 1;
            OverlaySeconds = 3;
            RecIndicator = false;
            OverlayPos = -1;
            OverlayStyle = 0;
            Panel = false;
            PanelKeys = (int)(System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.Alt | System.Windows.Forms.Keys.O);
            PanelBackdrop = 0;
            PanelItems = "status,save,clips,mixer,settings";
            PanelSettings = "replay,preset,autoclip,notify";

            ApiEnabled = true;
            ApiPort = 48200;
            ApiKey = "";
            DiscordWebhook = "";
            ShareTargetMB = 10;

            Theme = "심플 다크";
            ThemeFollowSystem = true;   // 처음엔 Windows 밝은/어두운 모드에 맞춰 심플 라이트 · 심플 다크

            ResMode = "balanced";
            ResMaxFps = 60;
            ResMaxHeight = 1080;
            ResMaxKbps = 20000;
            ResMaxMemoryMB = 1024;
            ResLowPriority = true;
            ResEco = true;
            ResTrim = true;
            ResSpeed = -1;
            ResFfPriority = 2;
            ResGpuPriority = 2;
            ResSelfPriority = 2;
            ResCbr = false;
            ResMemLow = false;
            ResTimer = false;
            ResMmcss = true;
            ResPower = "keep";
            ResCores = "auto";
            FfPriLevel = -1; FfGpuLevel = -1;

            HotkeyShotKeys = (int)(System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.Alt | System.Windows.Forms.Keys.F7);
            ShotFormat = "png";
            SaveDelaySec = 0;
            StorageMaxGB = 0;
            StorageMaxDays = 0;
            StorageKeepRecordings = true;
            LowDiskGB = 5;
            PttMode = 0;
            PttKeys = (int)System.Windows.Forms.Keys.V;
            PttTailMs = 250;

            HotkeyHoldKeys = DefaultHold; HotkeyPeekKeys = DefaultPeek;
            PeekSeconds = 8; PeekPos = 6; PeekSize = 1; NoEventLine = false;

            LabLoudClip = false; LabLoudLevel = 90;
            LabIdlePause = false; LabIdleMin = 10;
            LabSlowMo = false; LabSlowSec = 5;
            LabAutoCopy = false; LabSoundCue = false; LabCueLevel = 1; LabCueSave = false; LabQuietCut = false;
            LabGpuPref = false; LabGlobalTimer = false; LabMmcss = false;
        }

        /// <summary>고치기 시작할 때의 값. 적용할 때 '내가 바꾼 칸' 만 골라 지금 설정에 얹는다 (저장하지 않음 · Clone 하면 사라짐)</summary>
        [IgnoreDataMember] public AppSettings Origin;

        /// <summary>mine 에서 base 와 달라진 칸만 live 에 얹은 새 설정: 창을 열어 둔 사이에 태블릿 · 오버레이 · 믹서에서 바꾼 것을 옛 값으로 되돌리지 않는다</summary>
        public static AppSettings Merge(AppSettings origin, AppSettings mine, AppSettings live)
        {
            string J(object o) { if (o == null) return ""; if (o is string || o.GetType().IsPrimitive || o.GetType().IsEnum) return o.ToString(); using (var ms = new MemoryStream()) { new DataContractJsonSerializer(o.GetType()).WriteObject(ms, o); return Encoding.UTF8.GetString(ms.ToArray()); } }
            var r = live.Clone(); var m = mine.Clone();
            foreach (var p in typeof(AppSettings).GetFields())
                if (!p.IsStatic && !p.IsLiteral && p.IsDefined(typeof(DataMemberAttribute), false) && J(p.GetValue(m)) != J(p.GetValue(origin))) p.SetValue(r, p.GetValue(m));
            return r;
        }

        /// <summary>녹화 방식과 상관없는 칸: 이것만 바뀌면 녹화를 다시 시작하지 않는다 (단축키 하나를 바꿔도 녹화가 끊기고 버퍼가 비던 문제)</summary>
        static readonly System.Collections.Generic.HashSet<string> NotCapture = new System.Collections.Generic.HashSet<string>((
            "ReplaySeconds ReplayMode BtnSaveSeconds BtnShortSeconds SaveDirectory FilePrefix FileSuffix FileNamePattern Extension SubfolderPerTarget SaveCounter StartWithWindows StartupMode StartupView AutoStartBuffer NotifyOnSave SoundOnSave " +
            "DesktopVolume MicVolume DesktopMuted MicMuted AppVolumes Level UserPresets ShortSeconds LolEvents AutoClipLol AutoClipCs2 AutoClipDota GsiPort AutoClipRl RlEvents RlPort AutoClipF1 F1Events F1Port RecMarks Cs2Events DotaEvents ClipBeforeSec ClipAfterSec ClipCooldownSec " +
            "Overlay OverlayCorner OverlaySeconds RecIndicator OverlayPos OverlayStyle Panel PanelBackdrop PanelItems PanelSettings ApiEnabled ApiPort ApiKey DiscordWebhook ShareTargetMB ShareDeleteAfter Theme FontFamily FontSizePercent Language ThemeFollowSystem UiScalePercent SetupPending GitHubRepo " +
            "NoAutoUpdateCheck NoRelaunch NoBootAnim LastUpdateCheckTicks ShotFormat SaveDelaySec StorageMaxGB StorageMaxDays StorageKeepRecordings LowDiskGB PttMode PttKeys PttTailMs PeekSeconds PeekPos PeekSize NoEventLine SavedLayouts ProbeKey").Split(' '));

        /// <summary>녹화에 영향을 주는 칸만 모은 글자 (같으면 녹화를 그대로 이어 간다)</summary>
        public string CaptureKey()
        {
            var c = Clone(); var d = new AppSettings();
            foreach (var p in typeof(AppSettings).GetFields())
                if (!p.IsStatic && !p.IsLiteral && (NotCapture.Contains(p.Name) || p.Name.StartsWith("Hotkey") || p.Name == "PanelKeys" || p.Name.StartsWith("Lab"))) p.SetValue(c, p.GetValue(d));
            c.Level = Level == UiLevel.Expert && !string.IsNullOrWhiteSpace(ExtraEncoderArgs) ? UiLevel.Expert : d.Level;   // 전문가 단계의 인코더 인자만 녹화에 영향
            using (var ms = new MemoryStream()) { new DataContractJsonSerializer(typeof(AppSettings)).WriteObject(ms, c); return Encoding.UTF8.GetString(ms.ToArray()); }
        }

        public AppSettings Clone()
        {
            var ser = new DataContractJsonSerializer(typeof(AppSettings));
            using (var ms = new MemoryStream())
            {
                ser.WriteObject(ms, this);
                ms.Position = 0;
                return (AppSettings)ser.ReadObject(ms);
            }
        }

        // ── 저장/불러오기 ────────────────────────
        public static string AppDataDir
        {
            get
            {
                // 실행 파일 옆에 settings.json 이 있으면 그 폴더에 (옛 포터블 방식). portable.txt 가 있으면 Brand.Dir 가 data 폴더를 준다
                string exeDir = AppDomain.CurrentDomain.BaseDirectory;
                if (File.Exists(Path.Combine(exeDir, "settings.json"))) return exeDir;
                return Brand.Dir(Environment.SpecialFolder.ApplicationData);
            }
        }

        public static string SettingsPath => Path.Combine(AppDataDir, "settings.json");

        static string BackupPath => SettingsPath + ".bak";
        /// <summary>설정 파일이 있는지 (정전 등으로 하나가 사라졌어도 사본이 있으면 처음 실행이 아님)</summary>
        public static bool Exists => File.Exists(SettingsPath) || File.Exists(BackupPath);

        public static AppSettings Load()
        {
            var s = Read(SettingsPath); if (s != null) return s;
            bool had = File.Exists(SettingsPath);
            // 기본값으로 덮어쓰기 전에 원본을 남겨 두고, 바로 앞에 저장한 사본으로 (깨진 설정 하나 때문에 저장 폴더 · 단축키 · 게임 설정을 모두 잃지 않게)
            if (had) try { File.Copy(SettingsPath, Path.Combine(AppDataDir, "settings.bad.json"), true); } catch { }
            s = Read(BackupPath); if (s != null) { Log.Write("설정을 바로 앞 사본에서 되살림"); return s; }
            return new AppSettings();
        }

        static AppSettings Read(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    // 메모장/PowerShell 로 고친 파일은 BOM 이 붙어 있을 수 있음 → 텍스트로 읽어 BOM 제거
                    string json = File.ReadAllText(path, Encoding.UTF8).TrimStart('﻿');
                    var ser = new DataContractJsonSerializer(typeof(AppSettings));
                    using (var ms = new MemoryStream(new UTF8Encoding(false).GetBytes(json)))
                    {
                        var s = (AppSettings)ser.ReadObject(ms); if (s == null) return null;
                        s.Theme = UI.Theme.Canon(s.Theme);   // 예전 이름 (모던 → 심플)
                        if (s.Codec == "av1") s.Codec = "hevc";   // AV1 은 버퍼에 담을 수 없음 (Encoders.Codecs)
                        if (s.Encoder != null && (s.Encoder.StartsWith("av1_") || s.Encoder == "libsvtav1")) s.Encoder = "auto";
                        return s;
                    }
                }
            }
            catch (Exception ex) { Log.Write("설정 읽기 실패: " + ex.Message); }
            return null;
        }

        /// <summary>정확한 프레임 수 (NTSC 면 1000/1001)</summary>
        public double ExactFps => FpsNtsc ? Fps * 1000.0 / 1001.0 : Fps;
        /// <summary>FFmpeg 용 분수 표기 (60000/1001 등)</summary>
        public string FpsRational => FpsNtsc ? (Fps * 1000) + "/1001" : Fps.ToString(System.Globalization.CultureInfo.InvariantCulture);
        /// <summary>화면 표시용 (59.94 · 25 · 60)</summary>
        public string FpsLabel => FpsNtsc ? ExactFps.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) : Fps.ToString();
        /// <summary>방송 규격(PAL·NTSC) 프레임이면 고정 프레임(CFR)으로 저장</summary>
        public bool BroadcastFps => FpsNtsc || Fps == 25 || Fps == 50 || Fps == 100;

        public void Save()
        {
            try
            {
                var ser = new DataContractJsonSerializer(typeof(AppSettings), new DataContractJsonSerializerSettings { UseSimpleDictionaryFormat = true });
                string tmp = SettingsPath + ".tmp";
                using (var fs = File.Create(tmp))
                {
                    using (var w = JsonReaderWriterFactory.CreateJsonWriter(fs, Encoding.UTF8, false, true, "  ")) ser.WriteObject(w, this);
                    fs.Flush(true);   // 정전 뒤에 빈 파일이 남지 않게
                }
                // 지우고 옮기면 그 사이에 꺼졌을 때 설정이 통째로 사라진다 → 한 번에 바꾸고, 앞 것은 사본으로
                if (File.Exists(SettingsPath)) try { File.Replace(tmp, SettingsPath, BackupPath, true); } catch (IOException) { File.Copy(tmp, SettingsPath, true); File.Delete(tmp); }
                else File.Move(tmp, SettingsPath);
            }
            catch (Exception ex) { Log.Write("설정 저장 실패: " + ex.Message); }
        }
    }

    public static class Log
    {
        static readonly object Gate = new object();

        public static string LogDir
        {
            get
            {
                return Brand.Dir(Environment.SpecialFolder.LocalApplicationData);
            }
        }

        public static string LogPath => Path.Combine(LogDir, "renow.log");

        public static void Write(string msg)
        {
            try
            {
                lock (Gate)
                {
                    var fi = new FileInfo(LogPath);
                    if (fi.Exists && fi.Length > 512 * 1024)
                    {
                        string old = LogPath + ".old";
                        if (File.Exists(old)) File.Delete(old);
                        File.Move(LogPath, old);
                    }
                    File.AppendAllText(LogPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + msg + Environment.NewLine, Encoding.UTF8);
                }
            }
            catch { }
        }
    }
}

