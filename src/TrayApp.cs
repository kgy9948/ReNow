using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Media;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using ReplayLite.UI;

namespace ReplayLite
{
    /// <summary>
    /// 창 없이 트레이에서만 상주. 메인 창은 열 때만 만들고 닫으면 해제해서 메모리를 돌려준다.
    /// </summary>
    public sealed class TrayApp : ApplicationContext
    {
        public AppSettings Settings { get; private set; }
        /// <summary>시작 방식 등록 이름 (예전 이름 그대로) · 인자</summary>
        static string StartupName => "Rewynd" + Program.Profile;
        static string StartupArgs => "--tray" + (Program.Profile.Length > 1 ? " --profile " + Program.Profile.Substring(1) : "");
        public readonly ReplayEngine Engine = new ReplayEngine();
        public readonly Recorder Rec;
        public readonly ApiServer Api;
        public readonly GameEvents Events;
        public Encoders.ProbeResult Probe { get; private set; } = new Encoders.ProbeResult();
        public bool Probing { get; private set; }
        public event Action StatusChanged;
        public event Action<SaveResult> ClipSaved;
        public string LastSavedPath => _lastSavedPath;

        readonly NotifyIcon _tray;
        readonly HotkeyWindow _hkSave = new HotkeyWindow(0x5250), _hkShort = new HotkeyWindow(0x5251), _hkToggle = new HotkeyWindow(0x5252), _hkPanel = new HotkeyWindow(0x5253),
            _hkRec = new HotkeyWindow(0x5254), _hkRecPause = new HotkeyWindow(0x5255), _hkShot = new HotkeyWindow(0x5256), _hkHold = new HotkeyWindow(0x5257), _hkPeek = new HotkeyWindow(0x5258);
        readonly SynchronizationContext _ui;
        readonly ToolStripMenuItem _miStatus, _miSave, _miShort, _miToggle, _miAdmin, _miRec, _miRecPause, _miRecStop, _miShot, _miPick;
        LoudClip _loud;
        System.Windows.Forms.Timer _idleTimer;
        bool _idlePaused, _delayPending;
        readonly System.Windows.Forms.Timer _timer;
        readonly EventWaitHandle _showEvent;
        readonly RegisteredWaitHandle _showWait;
        MainForm _form;
        string _lastSavedPath;
        readonly Icon _icon;
        OverlayToast _toast, _indicator;
        OverlayPanel _panel;

        public TrayApp(bool showSettings)
        {
            Rec = new Recorder(Engine);   // 상태 글자(UpdateTooltip)가 먼저 쓰므로 맨 처음에
            bool firstRun = !AppSettings.Exists;
            Settings = AppSettings.Load();
            if (firstRun && !NoFirstRunUi) { Settings.SetupPending = true; Settings.Save(); }
            I18n.Init(Settings.Language);
            RecMixer.Settings = () => Settings;
            // 성능 프리셋이 바꾼 전원 설정을 지난번에 되돌리지 못하고 끝났으면 (강제 종료 · 정전) 지금 되돌림
            SystemTuning.PowerStateFile = Path.Combine(AppSettings.AppDataDir, "power.restore");
            SystemTuning.RecoverPower();
            SyncLabTweaks();
            StartupManager.Repair(StartupName, "ReplayLite" + Program.Profile, Application.ExecutablePath, StartupArgs);
            StartupManager.Repair(StartupName, Brand.Was + Program.Profile, Application.ExecutablePath, StartupArgs);
            StartupManager.AdoptTask(StartupName, Application.ExecutablePath, StartupArgs);
            if (string.IsNullOrEmpty(Settings.StartupMode))
                Settings.StartupMode = Settings.StartWithWindows ? StartupManager.Detect(StartupName) : "off";
            else if (Program.Profile.Length == 0)
            {
                // 설정이 실제 등록과 다르면 (예: '서비스처럼'인데 작업이 없고 Run 값만 있음) 실제 등록을 보여 줌
                string real = StartupManager.Detect(StartupName);
                if (real != Settings.StartupMode) { Log.Write("시작 방식 설정(" + Settings.StartupMode + ")이 실제 등록(" + real + ")과 달라 맞춤"); Settings.StartupMode = real; Settings.Save(); }
            }
            Theme.SetFontOverride(Settings.FontFamily);
            Theme.SetFontScale(Settings.FontSizePercent);
            // DeckNow 와 테마 맞추기: 꺼져 있는 동안 DeckNow 에서 바꾼 테마를 따라감
            var sync = ThemeSync.Read();
            if (sync.On && Theme.All.Any(x => x.Name == Theme.Canon(sync.Theme)) && (Settings.Theme != Theme.Canon(sync.Theme) || Settings.ThemeFollowSystem != sync.Follow))
            { Settings.Theme = Theme.Canon(sync.Theme); Settings.ThemeFollowSystem = sync.Follow; Settings.Save(); }
            T.Cur = Theme.Get(ActiveTheme);
            T.UiScale = T.ScaleOf(Settings.UiScalePercent);
            Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnSystemPrefs;
            Probe = Encoders.Parse(Settings.ProbeResult);

            var menu = new ContextMenuStrip { ShowImageMargin = false, Renderer = new TMenuRenderer() };
            _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
            SynchronizationContext.SetSynchronizationContext(_ui);
            _miStatus = new ToolStripMenuItem("Rewynd") { Enabled = false };
            _miSave = new ToolStripMenuItem("리플레이 저장", null, (s, e) => SaveReplay()) { Font = new Font(menu.Font, FontStyle.Bold) };
            _miShort = new ToolStripMenuItem("짧게 저장", null, (s, e) => SaveReplay(Settings.ShortSeconds));
            _miPick = new ToolStripMenuItem("되감아 고르기…", null, (s, e) => ShowPicker());
            _miToggle = new ToolStripMenuItem("버퍼 일시정지", null, (s, e) => ToggleBuffer());
            _miAdmin = new ToolStripMenuItem("관리자 권한으로 다시 실행", null, (s, e) => RestartAsAdmin());
            _miRec = new ToolStripMenuItem("녹화 시작", null, (s, e) => RecordStart());
            _miRecPause = new ToolStripMenuItem("녹화 일시정지", null, (s, e) => RecordPause());
            _miRecStop = new ToolStripMenuItem("녹화 종료 · 저장", null, (s, e) => RecordStop());
            _miShot = new ToolStripMenuItem("스크린샷", null, (s, e) => TakeScreenshot());
            menu.Items.AddRange(new ToolStripItem[]
            {
                _miStatus, new ToolStripSeparator(), _miSave, _miShort, _miPick, _miShot, _miToggle,
                new ToolStripSeparator(), _miRec, _miRecPause, _miRecStop, new ToolStripSeparator(),
                new ToolStripMenuItem("열기…", null, (s, e) => ShowSettings()),
                new ToolStripMenuItem("클립 보관함", null, (s, e) => ShowSettings("clips")),
                new ToolStripMenuItem("저장 폴더 열기", null, (s, e) => OpenSaveFolder()),
                new ToolStripMenuItem("처음 설정…", null, (s, e) => ShowSetup()),
                _miAdmin, new ToolStripSeparator(),
                new ToolStripMenuItem("종료", null, (s, e) => ExitThread())
            });
            _miAdmin.Visible = !WindowEnumerator.IsAdmin;
            menu.Opening += (s, e) => RefreshMenu();

            using (var stream = typeof(TrayApp).Assembly.GetManifestResourceStream("app.ico"))
            using (var icon = new Icon(stream, SystemInformation.SmallIconSize))
                _icon = (Icon)icon.Clone();
            _tray = new NotifyIcon { Icon = _icon, ContextMenuStrip = menu, Visible = true, Text = "Rewynd" };
            NoFlicker.KeepTrayIcon(_tray);   // 관리자 권한으로 켜져 있어도 탐색기가 다시 시작되면 아이콘을 다시 넣음
            I18n.HookStrip(menu);
            _tray.DoubleClick += (s, e) => ShowSettings();
            _tray.BalloonTipClicked += (s, e) => { var a = _balloonAction; _balloonAction = null; if (a != null) a(); else RevealLastSaved(); };
            UpdateTooltip();

            _hkSave.Pressed += () => SaveHotkey(0);
            _hkShort.Pressed += () => SaveHotkey(Settings.ShortSeconds);
            _hkShot.Pressed += TakeScreenshot;
            _hkHold.Pressed += HoldBuffer;
            _hkPeek.Pressed += Peek;
            _hkToggle.Pressed += ToggleBuffer;
            _hkPanel.Pressed += TogglePanel;
            _hkRec.Pressed += RecordToggle;
            _hkRecPause.Pressed += RecordPause;
            ClipSaved += r => { if (r.Tag != "record") EventLine.Add(Settings, "save", r.Tag, r.Path, r.Seconds, r.EndUtc); else EventLine.Add(Settings, "rec", null, r.Path, r.Seconds, _recEnd); };
            Rec.StateChanged += () => _ui.Post(_ => { if (_exiting) return; UpdateTooltip(); UpdateIndicator(); StatusChanged?.Invoke(); }, null);
            ThreadPool.QueueUserWorkItem(_ => { SafeSave.CleanParts(Settings); RescueRecordings(); });
            Microsoft.Win32.SystemEvents.SessionEnding += OnSessionEnding;
            RegisterHotkey();

            Engine.StateChanged += () => _ui.Post(_ => { if (_exiting) return; UpdateTooltip(); UpdateIndicator(); StatusChanged?.Invoke(); }, null);

            _timer = new System.Windows.Forms.Timer { Interval = 2000 };
            _timer.Tick += (s, e) =>
            {
                LineTick(); RecTick();
                UpdateTooltip(); StatusChanged?.Invoke();
                try { ResourceLimits.Tick(Settings, Engine.Running && Engine.State != EngineState.Stopped, _form != null && !_form.IsDisposed && _form.Visible); } catch { }
            };
            _timer.Start();

            // DeckNow 와 테마 맞추기 · 시작하고 20초 뒤 (하루 한 번) 새 버전 확인
            ThemeSync.Watch(st => _ui.Post(_ => ApplyThemeSync(st), null));
            var ut = new System.Windows.Forms.Timer { Interval = 20000 };
            ut.Tick += (s, e) => { ut.Stop(); ut.Dispose(); AutoCheckUpdate(); };
            UpdateApply.CleanLater();
            if (UpdateApply.UpdatedFrom != null)
            {
                Log.Write("업데이트됨: v" + UpdateApply.UpdatedFrom + " → v" + UpdateCheck.CurrentText);
                _ui.Post(_ => Notify("Rewynd", I18n.T("업데이트했습니다: v") + UpdateApply.UpdatedFrom + " → v" + UpdateCheck.CurrentText, ToolTipIcon.Info), null);
            }
            ut.Start();
            _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, Program.ShowEventName);
            _showWait = ThreadPool.RegisterWaitForSingleObject(_showEvent, (o, t) => _ui.Post(_ => ShowSettings(), null), null, -1, false);

            Api = new ApiServer(this);
            Api.Restart();
            if (!NoFirstRunUi) Commands.Serve(this);
            Events = new GameEvents(() => Settings, (sec, tag) => _ui.Post(_ => SaveReplay(sec, tag), null));
            Events.EventDetected += (tag, at) => EventLine.Add(Settings, "event", tag, null, 0, at.ToUniversalTime());
            Engine.ScreenEvent += (t, sp) => Events.Trigger(t, sp);   // 화면 인식
            Events.Restart();
            RecMarks.Added += (path, n) => _ui.Post(_ => { if (!_exiting) Notify($"킬 책갈피 {n}개", Path.GetFileName(path), ToolTipIcon.Info); }, null);
            RecMarks.Begin(() => Settings);
            MicPtt.Update(() => Settings);
            _loud = new LoudClip(() => Settings, (sec, tag) => _ui.Post(_ => { if (!_exiting) SaveReplay(sec, tag); }, null));
            UpdateLabs();
            // 저장 공간 관리: 시작하고 1분 뒤 한 번 정리
            var ct = new System.Windows.Forms.Timer { Interval = 60000 };
            ct.Tick += (s, e) => { ct.Stop(); ct.Dispose(); if (!_exiting) RunCleanup(); };
            ct.Start();

            EnsureProbe(false);
            // 초기 설정을 마치기 전에는 버퍼를 켜지 않는다 (저장 폴더 · FFmpeg 가 정해진 뒤에)
            bool setup = Settings.SetupPending && !NoFirstRunUi;
            if (Settings.AutoStartBuffer && !setup) Engine.Start(Settings);
            else UpdateTooltip();
            UpdateIndicator();

            if (setup) _ui.Post(_ => ShowSetup(), null);
            else if (showSettings) _ui.Post(_ => ShowSettings(), null);
            else if (StartedHidden)
            {
                // Windows 시작 시 (--tray): 창 열기 · 최소화 + 백그라운드 알림 · 최소화 + 알림 없음
                if (Settings.StartupView == "window") _ui.Post(_ => ShowSettings(), null);
                else if (Settings.StartupView != "quiet")
                    _ui.Post(_ => Notify("Rewynd", Engine.Running
                        ? "백그라운드에서 녹화 대기 중입니다. " + HotkeyWindow.HotkeyText((Keys)Settings.HotkeyKeys) + " 를 누르면 저장합니다."
                        : "백그라운드에서 실행 중입니다. 트레이 아이콘을 두 번 누르면 창이 열립니다.", ToolTipIcon.Info), null);
            }
        }

        // ─────────────────────────────────────────────
        //  초기 설정
        // ─────────────────────────────────────────────
        /// <summary>개발용 스크린샷 등: 처음 실행이어도 초기 설정 창을 띄우지 않음</summary>
        public static bool NoFirstRunUi;
        /// <summary>--tray 로 (Windows 시작 시) 창 없이 시작됨</summary>
        public static bool StartedHidden;
        SetupWizard _wizard;

        public void ShowSetup(int step = 0)
        {
            if (_wizard != null && !_wizard.IsDisposed)
            {
                if (_wizard.WindowState == FormWindowState.Minimized) _wizard.WindowState = FormWindowState.Normal;
                _wizard.Activate();
                return;
            }
            // 열려 있는 설정 창에서 편집 중이던 값이 아니라 저장된 값에서 시작
            var w = new SetupWizard(this, null, step);
            TrackWizard(w);
            w.Show();
            w.Activate();
        }

        internal void TrackWizard(SetupWizard w)
        {
            _wizard = w;
            w.FormClosed += (s, e) => { if (_wizard == w) _wizard = null; };
        }

        /// <summary>[완료] · [기본값으로 건너뛰기]: 저장하고 버퍼 시작 · 창 열기</summary>
        internal void FinishSetup(AppSettings ns)
        {
            bool langChanged = (ns.Language ?? "auto") != (Settings.Language ?? "auto");
            ApplySettings(ns);
            if (langChanged) I18n.HookStrip(_tray.ContextMenuStrip);
            var f = _form;
            if (f != null && !f.IsDisposed) RebuildForm(f, "home", null);
            else ShowSettings("home");
            string ff = ReplayEngine.FindFfmpeg(Settings);
            if (ff == null) Notify("Rewynd", "FFmpeg 가 없어 녹화를 시작할 수 없습니다. 일반 › FFmpeg 에서 받으세요.", ToolTipIcon.Warning);
            else if (Settings.AutoStartBuffer)
                Notify("Rewynd", "리플레이 버퍼를 켰습니다. " + HotkeyWindow.HotkeyText((Keys)Settings.HotkeyKeys) + " 를 누르면 저장합니다.", ToolTipIcon.Info);
        }

        /// <summary>다시 시작: 같은 인자로 새로 띄우고(이전 프로세스가 끝나길 기다림) 지금 것은 정상 종료</summary>
        public void Restart(IWin32Window owner, bool ask = true)
        {
            if (ask && MessageBox.Show(owner, I18n.T("Rewynd 를 다시 시작합니다. 메모리에 담긴 리플레이 버퍼는 비워집니다."), "Rewynd",
                    MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            try
            {
                var a = Environment.GetCommandLineArgs().Skip(1).ToList();
                for (int i = a.IndexOf("--wait-pid"); i >= 0; i = a.IndexOf("--wait-pid")) a.RemoveRange(i, Math.Min(2, a.Count - i));
                int up = a.IndexOf("--updated"); if (up >= 0) a.RemoveRange(up, Math.Min(2, a.Count - up));
                a.Remove("--tray");
                a.Add("--wait-pid"); a.Add(Process.GetCurrentProcess().Id.ToString());
                Process.Start(new ProcessStartInfo(Application.ExecutablePath, string.Join(" ", a.Select(Quote))) { UseShellExecute = false });
                Log.Write("다시 시작");
            }
            catch (Exception ex) { Notify("다시 시작 실패", ex.Message, ToolTipIcon.Error); return; }
            ExitThread();
        }

        static string Quote(string s) => s.Length > 0 && s.IndexOfAny(new[] { ' ', '"', '\t' }) < 0 ? s : "\"" + s.Replace("\"", "\\\"") + "\"";

        /// <summary>강제 종료: 트레이에 남기지 않고 바로 끝낸다 (버퍼 · 저장 중인 작업은 기다리지 않음)</summary>
        public void ForceQuit(IWin32Window owner)
        {
            if (MessageBox.Show(owner, I18n.T("Rewynd 를 완전히 끕니다 (트레이에서도 사라짐).\n메모리에 담긴 리플레이 버퍼는 저장되지 않고 사라집니다."), I18n.T("Rewynd 강제 종료"),
                    MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) return;
            Log.Write("강제 종료");
            try { _tray.Visible = false; } catch { }
            try { if (Rec.Active) Rec.StopAsync(Settings).Wait(120000); } catch { }   // 녹화하던 것은 파일로 만들고 끔
            SavePending(); SafeSave.WaitIdle(20000);                                   // 방금 누른 저장도 마저
            try { Engine.Dispose(); } catch { }
            ResourceLimits.Shutdown();
            Environment.Exit(0);
        }

        /// <summary>처음 설정 창을 X 로 닫음: '본 것' 으로 치고 다시 묻지 않는다.
        /// 바로 적용된 모양(언어 · 창 크기 · 테마)만 남기고 나머지는 그대로 (처음이면 기본값으로 버퍼 시작)</summary>
        internal void SetupClosed(AppSettings ns)
        {
            bool first = Settings.SetupPending;
            bool langChanged = (ns.Language ?? "auto") != (Settings.Language ?? "auto");
            Settings.Language = ns.Language;
            Settings.UiScalePercent = ns.UiScalePercent;
            Settings.SetupPending = false;
            Settings.Save();
            if (langChanged) I18n.HookStrip(_tray.ContextMenuStrip);
            var f = _form;
            if (f != null && !f.IsDisposed)
            {
                // 바뀐 언어 · 테마로 다시 그림 (창에서 고치던 값은 남기되 테마는 지금 것으로)
                var p = f.PendingSettings;
                if (p != null) { p.Theme = Settings.Theme; p.ThemeFollowSystem = Settings.ThemeFollowSystem; p.Language = Settings.Language; p.UiScalePercent = Settings.UiScalePercent; }
                RebuildForm(f, f.CurrentPage, p);
            }
            if (!first) return;
            if (Settings.AutoStartBuffer && !Engine.Running && ReplayEngine.FindFfmpeg(Settings) != null) Engine.Start(Settings);
            UpdateTooltip(); UpdateIndicator(); StatusChanged?.Invoke();
            Notify("Rewynd", "처음 설정을 닫았습니다. 기본값으로 시작합니다. 창 › 일반 › 처음 설정 다시 로 언제든 다시 열 수 있습니다.", ToolTipIcon.Info);
        }

        /// <summary>처음 설정의 테마 (다크 · 라이트 · 자동): 바로 바꾸고 저장 (열린 창은 마법사를 닫을 때 다시 그림)</summary>
        public void SetThemeMode(string theme, bool follow)
        {
            Settings.Theme = theme;
            Settings.ThemeFollowSystem = follow;
            Settings.Save();
            ThemeSync.Push(Settings.Theme, Settings.ThemeFollowSystem);
            T.Cur = Theme.Get(ActiveTheme);
            _tray.ContextMenuStrip.Renderer = new TMenuRenderer();
        }

        // ─────────────────────────────────────────────
        public void EnsureProbe(bool force)
        {
            string ff = ReplayEngine.FindFfmpeg(Settings);
            if (ff == null) { Probe = new Encoders.ProbeResult(); Engine.UpdateProbe(Probe); return; }
            string key = Encoders.ProbeKeyFor(ff);
            if (!force && key == Settings.ProbeKey && Settings.ProbeResult.Length > 0)
            {
                Probe = Encoders.Parse(Settings.ProbeResult);
                Engine.UpdateProbe(Probe);
                return;
            }
            if (Probing) return;
            Probing = true;
            StatusChanged?.Invoke();
            Task.Run(() => Encoders.Probe(ff)).ContinueWith(t =>
            {
                Probing = false;
                if (t.Status == TaskStatus.RanToCompletion)
                {
                    Probe = t.Result;
                    Settings.ProbeKey = key;
                    Settings.ProbeResult = Encoders.Serialize(Probe);
                    Settings.Save();
                    Engine.UpdateProbe(Probe);
                    if (Engine.Running) Engine.Start(Settings);   // 감지 결과로 인코더 재선택
                }
                StatusChanged?.Invoke();
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        public void ApplySettings(AppSettings ns)
        {
            if (ns.Origin != null) ns = AppSettings.Merge(ns.Origin, ns, Settings);
            ns.StartWithWindows = ns.StartupMode != "off";
            bool autoChanged = ns.StartupMode != Settings.StartupMode;
            string oldMode = Settings.StartupMode;
            string oldFf = ReplayEngine.FindFfmpeg(Settings);
            bool apiChanged = ns.ApiEnabled != Settings.ApiEnabled || ns.ApiPort != Settings.ApiPort || ns.ApiKey != Settings.ApiKey;
            ns.SaveCounter = Math.Max(ns.SaveCounter, Settings.SaveCounter);
            ns.ProbeKey = Settings.ProbeKey;
            ns.ProbeResult = Settings.ProbeResult;
            bool sameCapture = Engine.Running && Engine.State != EngineState.Error && ns.CaptureKey() == Settings.CaptureKey();
            Settings = ns;
            Settings.Save();
            Engine.Buffer.CutMode = ns.CutAfterSave;
            if (autoChanged)
            {
                string mode = Settings.StartupMode;
                System.Threading.Tasks.Task.Run(() => StartupManager.Apply(StartupName, Application.ExecutablePath, mode, StartupArgs)).ContinueWith(t => _ui.Post(_ =>
                {
                    if (t.Result == null) { Notify("Rewynd", "Windows 시작 시: " + StartupManager.Label(mode), ToolTipIcon.Info); return; }
                    Notify("Rewynd", t.Result, ToolTipIcon.Warning);
                    Settings.StartupMode = oldMode; Settings.StartWithWindows = oldMode != "off"; Settings.Save();
                }, null));
            }
            RegisterHotkey();
            if (ReplayEngine.FindFfmpeg(Settings) != oldFf) EnsureProbe(false);
            if (sameCapture) Engine.UpdateLive(Settings);
            else if (Engine.Running || Settings.AutoStartBuffer) Engine.Start(Settings);
            if (apiChanged) Api.Restart();
            Events.Restart();
            MicPtt.Update(() => Settings);
            UpdateLabs();
            UpdateTooltip();
            UpdateIndicator();
        }

        /// <summary>테마만 바꿀 때 (버퍼는 다시 시작하지 않음)</summary>
        public void SetTheme(string name)
        {
            Settings.Theme = name;
            Settings.Save();
            ThemeSync.Push(Settings.Theme, Settings.ThemeFollowSystem);
            T.Cur = Theme.Get(ActiveTheme);
            _tray.ContextMenuStrip.Renderer = new TMenuRenderer();
        }

        /// <summary>글꼴만 바꿀 때 (바로 저장 · 창은 호출한 쪽이 다시 만든다)</summary>
        public void SetFontSize(int percent)
        {
            Settings.FontSizePercent = percent;
            Settings.Save();
            Theme.SetFontScale(percent);
            _tray.ContextMenuStrip.Renderer = new TMenuRenderer();
        }

        public void SetFont(string name)
        {
            Settings.FontFamily = name ?? "";
            Settings.Save();
            Theme.SetFontOverride(Settings.FontFamily);
            _tray.ContextMenuStrip.Renderer = new TMenuRenderer();
        }

        /// <summary>창 배율만 바꿀 때 (바로 저장 · 창은 호출한 쪽이 다시 만든다)</summary>
        public void SetUiScale(int percent)
        {
            Settings.UiScalePercent = percent;
            Settings.Save();
            T.UiScale = T.ScaleOf(percent);
        }

        /// <summary>실제로 쓰는 테마: 시스템 따라가기가 켜져 있으면 고른 테마의 밝은/어두운 짝</summary>
        public string ActiveTheme => Settings.ThemeFollowSystem ? Theme.ForSystem(Settings.Theme, Theme.SystemDark()) : Settings.Theme;

        public void SetFollowSystem(bool on)
        {
            Settings.ThemeFollowSystem = on;
            Settings.Save();
            ThemeSync.Push(Settings.Theme, Settings.ThemeFollowSystem);
            T.Cur = Theme.Get(ActiveTheme);
            _tray.ContextMenuStrip.Renderer = new TMenuRenderer();
        }

        /// <summary>DeckNow 에서 테마를 바꿨을 때 (맞추기 켜짐): 여기도 바로 바꿈</summary>
        void ApplyThemeSync(ThemeSync.State st)
        {
            string n = Theme.Canon(st.Theme);
            bool change = st.On && Theme.All.Any(x => x.Name == n) && (Settings.Theme != n || Settings.ThemeFollowSystem != st.Follow);
            var f = _form;
            if (change)
            {
                Settings.Theme = n; Settings.ThemeFollowSystem = st.Follow; Settings.Save();
                Log.Write("TapDeck 과 테마 맞추기: " + n);
                T.Cur = Theme.Get(ActiveTheme);
                _tray.ContextMenuStrip.Renderer = new TMenuRenderer();
                if (f != null && !f.IsDisposed)
                {
                    var p = f.PendingSettings; if (p != null) { p.Theme = n; p.ThemeFollowSystem = st.Follow; }
                    RebuildForm(f, f.CurrentPage, p);
                }
            }
            else if (f != null && !f.IsDisposed && f.CurrentPage == "theme") RebuildForm(f, "theme", f.PendingSettings);   // 켜고 끈 것만 바뀜
        }

        /// <summary>업데이트 창 (확인 결과가 있으면 그대로)</summary>
        public void ShowUpdate(IWin32Window owner, UpdateCheck.Release known = null)
        {
            bool installing;
            using (var uf = new UpdateForm(this, known)) { if (owner != null) uf.ShowDialog(owner); else { uf.StartPosition = FormStartPosition.CenterScreen; uf.ShowDialog(); } installing = uf.Installing; }
            if (installing) { Log.Write("업데이트 설치를 위해 끔"); ExitThread(); return; }   // 도우미가 설치하고 다시 연다
            var f = _form;
            if (f != null && !f.IsDisposed && (f.CurrentPage == "home" || f.CurrentPage == "general")) RebuildForm(f, f.CurrentPage, f.PendingSettings);
        }

        /// <summary>시작할 때 (하루 한 번) GitHub 최신 릴리스 확인 → 새 버전이면 트레이 알림</summary>
        async void AutoCheckUpdate()
        {
            if (Settings.NoAutoUpdateCheck || NoFirstRunUi || !UpdateCheck.Due(new DateTime(Math.Max(0, Settings.LastUpdateCheckTicks), DateTimeKind.Utc))) return;
            var r = await UpdateCheck.Latest();
            if (_exiting) return;
            if (r.Error == null) { Settings.LastUpdateCheckTicks = DateTime.UtcNow.Ticks; Settings.Save(); }
            Log.Write(r.Error != null ? "업데이트 확인 실패: " + r.Error : r.Newer ? "새 버전 있음: " + r.Tag + " (지금 v" + UpdateCheck.CurrentText + ")" : "최신 버전 (v" + UpdateCheck.CurrentText + ")");
            if (!r.Newer) return;
            Notify("Rewynd", I18n.T("새 버전이 있습니다: v") + r.Ver.ToString(3) + " · " + I18n.T("눌러서 변경 내역 보기 · 받아서 설치"), ToolTipIcon.Info);
            _balloonAction = () => ShowUpdate(null, r);
            var f = _form;
            if (f != null && !f.IsDisposed && f.CurrentPage == "home") RebuildForm(f, "home", f.PendingSettings);
        }

        /// <summary>Windows 밝은/어두운 모드가 바뀌면 (따라가기 켜져 있을 때) 창을 다시 그림</summary>
        void OnSystemPrefs(object sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
        {
            if (e.Category != Microsoft.Win32.UserPreferenceCategory.General || !Settings.ThemeFollowSystem) return;
            _ui.Post(_ =>
            {
                var want = ActiveTheme;
                if (want == T.Cur.Name) return;
                T.Cur = Theme.Get(want);
                _tray.ContextMenuStrip.Renderer = new TMenuRenderer();
                var f = _form;
                if (f != null && !f.IsDisposed) RebuildForm(f, f.CurrentPage, f.PendingSettings);
            }, null);
        }

        public void SuspendHotkey() { _hkHold.Unregister(); _hkPeek.Unregister(); _hkShot.Unregister(); _hkSave.Unregister(); _hkShort.Unregister(); _hkToggle.Unregister(); _hkPanel.Unregister(); _hkRec.Unregister(); _hkRecPause.Unregister(); }
        public void ResumeHotkey() => RegisterHotkey();

        public bool HotkeyOk { get; private set; } = true;
        public string HotkeyErrors { get; private set; } = "";
        void RegisterHotkey()
        {
            var bad = new List<string>();
            if (!_hkSave.Register((Keys)Settings.HotkeyKeys)) bad.Add(HotkeyWindow.HotkeyText((Keys)Settings.HotkeyKeys));
            if (!_hkShort.Register((Keys)Settings.HotkeyShortKeys)) bad.Add(HotkeyWindow.HotkeyText((Keys)Settings.HotkeyShortKeys));
            if (!_hkToggle.Register((Keys)Settings.HotkeyToggleKeys)) bad.Add(HotkeyWindow.HotkeyText((Keys)Settings.HotkeyToggleKeys));
            if (Settings.HotkeyRecordKeys != 0 && !_hkRec.Register((Keys)Settings.HotkeyRecordKeys)) bad.Add(HotkeyWindow.HotkeyText((Keys)Settings.HotkeyRecordKeys));
            if (Settings.HotkeyRecordPauseKeys != 0 && !_hkRecPause.Register((Keys)Settings.HotkeyRecordPauseKeys)) bad.Add(HotkeyWindow.HotkeyText((Keys)Settings.HotkeyRecordPauseKeys));
            if (Settings.HotkeyShotKeys == 0) _hkShot.Unregister();
            else if (!_hkShot.Register((Keys)Settings.HotkeyShotKeys)) bad.Add(HotkeyWindow.HotkeyText((Keys)Settings.HotkeyShotKeys));
            // 1.12 에서 생긴 단축키: 기본값 그대로인데 다른 프로그램이 쓰고 있으면 조용히 넘어간다 (업데이트한 사람에게 갑자기 경고가 뜨지 않게)
            if (!_hkHold.Register((Keys)Settings.HotkeyHoldKeys) && Settings.HotkeyHoldKeys != AppSettings.DefaultHold) bad.Add(HotkeyWindow.HotkeyText((Keys)Settings.HotkeyHoldKeys));
            if (!_hkPeek.Register((Keys)Settings.HotkeyPeekKeys) && Settings.HotkeyPeekKeys != AppSettings.DefaultPeek) bad.Add(HotkeyWindow.HotkeyText((Keys)Settings.HotkeyPeekKeys));
            // ReNow 오버레이: 켰을 때만 단축키를 잡는다 (기본 꺼짐)
            if (!Settings.Panel) _hkPanel.Unregister();
            else if (!_hkPanel.Register((Keys)Settings.PanelKeys)) bad.Add(HotkeyWindow.HotkeyText((Keys)Settings.PanelKeys));
            HotkeyOk = bad.Count == 0;
            HotkeyErrors = string.Join(", ", bad);
        }

        public void RestartAsAdmin()
        {
            if (Elevation.RestartAsAdmin()) ExitThread();
        }

        public void ToggleBuffer()
        {
            bool on = Engine.Running;                         // 녹화가 켠 버퍼는 RecordStop 이 끄므로 먼저 봐 둠
            if (on && Rec.Active) RecordStop();               // 버퍼를 끄면 녹화도 종료 · 저장
            if (on) { if (Engine.Running) Engine.Stop(); }
            else Engine.Start(Settings);
            UpdateTooltip();
            UpdateIndicator();
            StatusChanged?.Invoke();
        }

        // ─────────────────────────────────────────────
        //  저장
        // ─────────────────────────────────────────────
        public async void SaveReplay(int seconds = 0, string tag = null) => await SaveReplayAsync(seconds, tag);

        public async Task<SaveResult> SaveReplayAsync(int seconds = 0, string tag = null)
        {
            if (Engine.Buffer.TotalBytes == 0)
            {
                var r0 = new SaveResult { Ok = false, Message = Engine.State == EngineState.Buffering ? "버퍼가 아직 채워지는 중입니다." : Engine.StatusText };
                Notify("저장할 영상이 없습니다", r0.Message, ToolTipIcon.Warning);
                return r0;
            }
            // 저장 지연을 쓰면 버퍼가 그만큼 더 길다 → '전체 길이' 저장은 설정한 리플레이 길이만
            if (seconds <= 0 && Settings.SaveDelaySec > 0) seconds = Settings.ReplaySeconds;
            var r = await Engine.SaveAsync(Settings, seconds, tag);
            Settings.Save(); // 저장 번호 기록
            if (_exiting) return r;
            if (r.Kept != null && r.Kept.Count > 0) KeepFailed(r);
            if (r.Ok) Saved(r, tag, NextNote, NextColor);
            else
            {
                if (Settings.SoundOnSave) SystemSounds.Hand.Play();
                Notify("저장 실패", r.Message, ToolTipIcon.Error);
                if (Settings.Overlay) ShowOverlay("저장 실패", r.Kept != null && r.Kept.Count > 0 ? "장면은 잡아 두었습니다. Rewynd 창에서 다시 저장하세요" : (r.Message ?? "").Split('\n')[0]);
            }
            return r;
        }

        /// <summary>어느 폴더에도 저장하지 못한 장면을 붙들어 둔다 (개수 제한과 별개로 최근 세 번까지)</summary>
        void KeepFailed(SaveResult r)
        {
            foreach (var h in r.Kept) { h.Failed = true; Held.Add(h); }
            var old = Held.Where(h => h.Failed).ToList(); for (int i = 0; i < old.Count && (old.Count - i > 6 || i < old.Count - r.Kept.Count && old.Skip(i).Sum(h => h.Reel.Bytes) / 1048576 > Settings.MaxMemoryMB); i++) Held.Remove(old[i]);
            r.Message = Recorder.Join(r.Message, "장면은 잡아 두었습니다. 저장 공간이나 폴더를 확인한 뒤 되감아 고르기에서 다시 저장하세요.");
            StatusChanged?.Invoke();
        }

        /// <summary>클립이 저장된 뒤 할 일 (버퍼 저장 · 골라 저장 공통)</summary>
        void Saved(SaveResult r, string tag, string note, int color)
        {
            _lastSavedPath = r.Path; _lastSavedAt = DateTime.Now; Commands.Changed();
            if (!string.IsNullOrEmpty(note) || color > 0) { ClipNotes.Set(r.Path, note, color); foreach (var x in r.More) ClipNotes.Set(x.Path, note, color); }
            if (Settings.SoundOnSave) SystemSounds.Asterisk.Play();
            string title = (tag != null ? "자동 클립 · " + TagName(tag) : "리플레이 저장됨") + $" · {r.Seconds:0}초";
            if (Settings.Overlay) ShowOverlay(title, Path.GetFileName(r.Path) + (r.More.Count > 0 ? " +" + r.More.Count : ""), true);
            if (r.Warn || !Settings.Overlay && Settings.NotifyOnSave) Notify(title, Path.GetFileName(r.Path) + (string.IsNullOrEmpty(r.Message) ? "" : "\n" + r.Message), r.Warn ? ToolTipIcon.Warning : ToolTipIcon.Info);
            Log.Write($"저장: {r.Path} ({r.Seconds:0.0}s){(tag != null ? " [" + tag + "]" : "")}");
            foreach (var x in r.More) { Log.Write($"저장(나뉜 파일): {x.Path} ({x.Seconds:0.0}s)"); x.Tag = tag; ClipSaved?.Invoke(x); Storage.Remember(x.Path); }
            ClipSaved?.Invoke(r);
            AfterSave(r, true);
        }

        // ─────────────────────────────────────────────
        //  잡아 두기 · 되감아 고르기
        // ─────────────────────────────────────────────
        /// <summary>단축키로 붙들어 둔 장면들 (앱을 끄면 사라짐)</summary>
        public readonly List<HeldReel> Held = new List<HeldReel>();
        /// <summary>지금부터 저장하는 클립마다 붙일 메모 · 색 (홈에서 적음, 앱을 끄면 사라짐)</summary>
        public string NextNote = ""; public int NextColor;
        ReelPicker _picker;

        /// <summary>단축키: 게임을 나가지 않고 지금 버퍼를 붙들어 둔다. Rewynd 창이 앞에 있으면 바로 고르기 창을 연다</summary>
        public void HoldBuffer()
        {
            Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out int pid);
            if (pid == Process.GetCurrentProcess().Id) { ShowPicker(); return; }
            var all = Engine.HoldAll(); var h = all.LastOrDefault(x => x.Reel.Seconds >= 0.5) ?? all.LastOrDefault();
            if (h == null) { Notify("잡아 둘 영상이 없습니다", Engine.Running ? "버퍼가 아직 채워지는 중입니다." : Engine.StatusText, ToolTipIcon.Warning); return; }
            if (Held.Count(x => !x.Failed) >= 3 || (Held.Sum(x => x.Reel.Bytes) + all.Sum(x => x.Reel.Bytes)) / 1048576 > Settings.MaxMemoryMB)
            {
                if (Settings.Overlay) ShowOverlay("더 잡아 둘 수 없습니다", "먼저 잡아 둔 장면을 저장하거나 버려 주세요"); else Notify("더 잡아 둘 수 없습니다", "먼저 잡아 둔 장면을 저장하거나 버려 주세요", ToolTipIcon.Warning);
                return;
            }
            // 그 사이에 화면 크기 · 게임이 바뀌었으면 앞 장면도 따로 잡아 둔다 (마지막 것이 맨 뒤)
            Held.AddRange(all.Where(x => x != h && x.Reel.Seconds >= 1)); Held.Add(h); Log.Write($"버퍼 잡아 둠: {h.Reel.Seconds:0}초 · {h.Reel.Bytes / 1048576}MB");
            string sub = "Rewynd 창에서 골라 저장하세요";
            if (Settings.Overlay) ShowOverlay($"잡아 뒀습니다 · {h.Reel.Seconds:0}초", sub); else Notify($"잡아 뒀습니다 · {h.Reel.Seconds:0}초", sub, ToolTipIcon.Info);
            StatusChanged?.Invoke();
        }

        /// <summary>고르기 창을 연다. h 가 없으면 잡아 둔 것 가운데 가장 최근 것, 그것도 없으면 지금 버퍼</summary>
        /// <param name="focus">이때 앞뒤를 미리 골라 둔다</param>
        public void ShowPicker(HeldReel h = null, DateTime? focus = null)
        {
            if (_picker != null && !_picker.IsDisposed) { if (_picker.WindowState == FormWindowState.Minimized) _picker.WindowState = FormWindowState.Normal; _picker.Activate(); return; }
            h = h ?? Held.LastOrDefault();
            if (h == null)
            {
                // 그 사이에 화면 크기 · 게임이 바뀌었으면 앞 장면은 '잡아 둔 장면' 으로 남겨 따로 고를 수 있게
                var all = Engine.HoldAll(); h = all.LastOrDefault(x => x.Reel.Seconds >= 0.5) ?? all.LastOrDefault();
                foreach (var x in all.Where(x => x != h && x.Reel.Seconds >= 3)) if (Held.Count < 3) Held.Add(x);
                if (Held.Count > 0) StatusChanged?.Invoke();
            }
            if (h == null) { Notify("고를 영상이 없습니다", Engine.Running ? "버퍼가 아직 채워지는 중입니다." : Engine.StatusText, ToolTipIcon.Warning); return; }
            _picker = new ReelPicker(this, h, focus); _picker.Show(); _picker.Activate();
        }

        // ── 사건 줄: 버퍼가 켜지고 꺼진 때 · 큰 소리 ──
        DateTime _recEnd; bool _lineOn; readonly LoudSense _sense = new LoudSense();
        void LineTick()
        {
            bool on = Engine.Running && Engine.State == EngineState.Buffering;
            if (on != _lineOn) { _lineOn = on; EventLine.Add(Settings, on ? "on" : "off"); _sense.Reset(); }
            if (!on || Settings.NoEventLine) return;
            var live = RecMixer.LiveSources(); if (live.Count == 0) return;
            float m = 0; foreach (var a in live) m = Math.Max(m, a.TakeMost());
            if (_sense.Feed(m, DateTime.UtcNow)) EventLine.Add(Settings, "loud", null, null, 0, DateTime.UtcNow.AddSeconds(-1));
        }

        /// <summary>방금 것 다시: 한 번 = 보기, 보는 중에 한 번 더 = 느리게, 또 = 닫기</summary>
        public void Peek()
        {
            try { if (!ReplayPeek.Press(Settings, Engine.Buffer, T.Cur.Rec, OverlayToast.ForegroundScreen())) Notify("다시 볼 영상이 없습니다", Engine.Running ? "버퍼가 아직 채워지는 중입니다." : Engine.StatusText, ToolTipIcon.Warning); }
            catch (Exception ex) { Log.Write("방금 것 다시 실패: " + ex.Message); }
        }

        public void DropHeld() { Held.Clear(); FreeMemory(); StatusChanged?.Invoke(); }

        internal void PickerClosed(HeldReel h, bool saved)
        {
            _picker = null; if (saved) Held.Remove(h);
            if (!Held.Contains(h)) _ui.Post(_ => FreeMemory(), null);      // 창이 놓은 뒤에
            StatusChanged?.Invoke();
        }

        static void FreeMemory() { GC.Collect(); GC.WaitForPendingFinalizers(); try { Native.EmptyWorkingSet(Process.GetCurrentProcess().Handle); } catch { } }

        internal async Task<SaveResult> SavePicked(HeldReel h, double from, double to, bool exact, string note, int color)
        {
            var r = await Engine.SaveReelAsync(Settings, h, from, to, exact); Settings.Save();
            if (r.Ok) Saved(r, null, note, color); else if (Settings.SoundOnSave) SystemSounds.Hand.Play();
            return r;
        }

        /// <summary>끄기 직전: 눌렀지만 아직 뒤 장면을 기다리던 저장(저장 지연 · 자동 클립)을 지금까지로 저장한다</summary>
        void SavePending()
        {
            void One(int sec, string tag) { try { var t = Engine.SaveAsync(Settings, sec, tag); t.ContinueWith(x => { if (x.Result.Ok) Storage.Remember(x.Result.Path); }); } catch (Exception ex) { Log.Write("끄기 전 저장 실패: " + ex.Message); } }
            if (_delayPending) { _delayPending = false; _delayTimer?.Stop(); One(_delayLen, null); }
            var (n, name) = Events != null ? Events.TakePending() : (0, null); if (n > 0) One(n, name);
        }
        int _delayLen; System.Windows.Forms.Timer _delayTimer;

        /// <summary>단축키 저장: '저장 지연'을 켜 두면 누른 뒤 그만큼 더 담고 저장</summary>
        void SaveHotkey(int seconds)
        {
            int d = Math.Max(0, Settings.SaveDelaySec);
            if (d == 0 || Engine.Buffer.TotalBytes == 0) { SaveReplay(seconds); return; }
            if (_delayPending) return;   // 이미 기다리는 중
            _delayPending = true;
            int len = (seconds > 0 ? seconds : Settings.ReplaySeconds) + d;
            if (Settings.Overlay) ShowOverlay($"{d}초 뒤 저장", "지금 장면 뒤로 조금 더 담습니다");
            var tm = new System.Windows.Forms.Timer { Interval = d * 1000 };
            tm.Tick += (s, e) => { tm.Stop(); tm.Dispose(); _delayPending = false; if (!_exiting) SaveReplay(len); };
            _delayLen = len; _delayTimer = tm;
            tm.Start();
        }

        /// <summary>저장한 뒤: 저장 공간 기록 · 여유 공간 경고 · 정리 · 실험실(슬로 모션 · 클립보드)</summary>
        void AfterSave(SaveResult r, bool replay)
        {
            Storage.Remember(r.Path);
            string low = Storage.LowDiskMessage(Settings, r.Path);
            if (low != null) Notify("저장 공간 부족", low, ToolTipIcon.Warning);
            RunCleanup();
            if (replay && Settings.LabSlowMo)
            {
                var s = Settings.Clone(); string src = r.Path; double sec = r.Seconds;
                Task.Run(async () =>
                {
                    string d = await SlowMo.MakeAsync(s, src, sec).ConfigureAwait(false);
                    if (d != null) { Storage.Remember(d); Log.Write("실험실: 슬로 모션 사본 " + d); }
                });
            }
            if (Settings.LabAutoCopy) try { Share.CopyFileToClipboard(r.Path); } catch { }
        }

        void RunCleanup()
        {
            if (!Storage.Enabled(Settings)) return;
            var s = Settings.Clone();
            Task.Run(() => Storage.Cleanup(s)).ContinueWith(t => _ui.Post(_ =>
            {
                if (_exiting || t.IsFaulted) return;
                var (n, b) = t.Result;
                if (n > 0) Notify("저장 공간 정리", $"오래된 클립 {n}개 ({Storage.Gb(b)})를 휴지통으로 옮겼습니다.", ToolTipIcon.Info);
            }, null));
        }

        // ─────────────────────────────────────────────
        //  스크린샷
        // ─────────────────────────────────────────────
        public async void TakeScreenshot() => await TakeScreenshotAsync();

        public async Task<SaveResult> TakeScreenshotAsync()
        {
            var r = await Screenshot.TakeAsync(Settings, Engine);
            Settings.Save();   // 저장 번호
            if (_exiting) return r;
            if (r.Ok)
            {
                _lastSavedPath = r.Path; _lastSavedAt = DateTime.Now; Commands.Changed();
                if (Settings.SoundOnSave) SystemSounds.Asterisk.Play();
                if (Settings.Overlay) ShowOverlay("스크린샷 저장됨", Path.GetFileName(r.Path));
                else if (Settings.NotifyOnSave) Notify("스크린샷 저장됨", Path.GetFileName(r.Path), ToolTipIcon.Info);
                Log.Write($"스크린샷: {r.Path} ({r.Message})"); EventLine.Add(Settings, "shot", null, r.Path);
                AfterSave(r, false);
            }
            else Notify("스크린샷 실패", r.Message, ToolTipIcon.Error);
            return r;
        }

        public Task<SaveResult> ScreenshotFromApi()
        {
            var tcs = new TaskCompletionSource<SaveResult>();
            _ui.Post(async _ => { try { tcs.SetResult(await TakeScreenshotAsync()); } catch (Exception ex) { tcs.SetException(ex); } }, null);
            return tcs.Task;
        }

        // ─────────────────────────────────────────────
        //  실험실: 큰 소리 자동 클립 · 자리 비움 일시정지
        // ─────────────────────────────────────────────
        /// <summary>실험실 시스템 튜닝의 설정 값(lab.*)을 실제 적용 상태(labs.restore)에 맞춤</summary>
        public void SyncLabTweaks()
        {
            try
            {
                var on = LabTweaks.AppliedIds;
                bool g = on.Contains(LabTweaks.GpuPref.Id), t = on.Contains(LabTweaks.GlobalTimer.Id), m = on.Contains(LabTweaks.Mmcss.Id);
                if (Settings.LabGpuPref == g && Settings.LabGlobalTimer == t && Settings.LabMmcss == m) return;
                Settings.LabGpuPref = g; Settings.LabGlobalTimer = t; Settings.LabMmcss = m;
                Settings.Save();
            }
            catch { }
        }

        void UpdateLabs()
        {
            _loud?.Update();
            // 🧪 소리 신호: 켜져 있고 기억한 소리가 있을 때만 녹음 스레드가 소리를 건네준다
            var cue = Settings.LabSoundCue ? SoundCue.Load() : null;
            if (cue == null) AudioPipeSource.Tap = null; else AudioPipeSource.Tap = new SoundCue(cue, Settings.LabCueLevel, s => _ui.Post(_ => CueHeard(s), null)).Hear;
            bool idleOn = Settings.LabIdlePause;
            if (idleOn && _idleTimer == null)
            {
                _idleTimer = new System.Windows.Forms.Timer { Interval = 5000 };
                _idleTimer.Tick += (s, e) => IdleTick();
                _idleTimer.Start();
            }
            else if (!idleOn && _idleTimer != null)
            {
                _idleTimer.Stop(); _idleTimer.Dispose(); _idleTimer = null;
                if (_idlePaused) { _idlePaused = false; if (!Engine.Running) Engine.Start(Settings); }
            }
        }

        /// <summary>기억한 소리가 들림: 사건 줄에 표시하고, 고르면 자동 클립의 앞 · 뒤 시간만큼 저장</summary>
        internal void CueHeard(double score)
        {
            if (_exiting) return; Log.Write($"실험실: 소리 신호 ({score:0.00})"); EventLine.Add(Settings, "mark");
            if (Settings.LabCueSave) { int after = Math.Max(1, Settings.ClipAfterSec), before = Math.Max(3, Settings.ClipBeforeSec); var tm = new System.Windows.Forms.Timer { Interval = after * 1000 }; tm.Tick += (s, e) => { tm.Stop(); tm.Dispose(); if (!_exiting) SaveReplay(before + after + 1, "Cue"); }; tm.Start(); }
            else if (Settings.Overlay) ShowOverlay("소리 신호", "사건 줄에 표시했습니다");
        }

        /// <summary>고르기 창에서 고른 곳의 소리를 신호로 기억한다</summary>
        internal async Task<string> LearnCue(HeldReel h, double from, double to)
        {
            string ff = ReplayEngine.FindFfmpeg(Settings); var t = await Task.Run(() => { try { return CueTemplate.From(ReelScan.Sound(ff, h.Reel, from, to)); } catch { return null; } });
            if (t == null) return I18n.T("이 구간에는 기억할 만한 소리가 없습니다. 소리가 또렷이 나는 곳을 골라 주세요.");
            SoundCue.Save(t); UpdateLabs(); return null;
        }
        internal void CueChanged() => UpdateLabs();

        void IdleTick()
        {
            if (_exiting) return;
            long idle = IdleInput.IdleMs();
            if (!_idlePaused)
            {
                // 녹화 중 · 게임을 녹화 중 · 오버레이가 열린 동안은 멈추지 않음
                if (idle > Math.Max(1, Settings.LabIdleMin) * 60000L && Engine.Running && !Rec.Active && !Engine.TargetIsGame && !PanelOpen)
                {
                    Engine.Stop();
                    _idlePaused = true;
                    Log.Write($"실험실: {idle / 60000}분 동안 입력이 없어 버퍼를 멈춤");
                    UpdateTooltip(); UpdateIndicator(); StatusChanged?.Invoke();
                }
            }
            else if (idle < 5000)
            {
                _idlePaused = false;
                if (!Engine.Running)
                {
                    Engine.Start(Settings);
                    Log.Write("실험실: 입력이 다시 들어와 버퍼를 켬");
                    UpdateTooltip(); UpdateIndicator(); StatusChanged?.Invoke();
                }
            }
        }

        // ─────────────────────────────────────────────
        //  녹화 (시작 · 일시정지 · 정지)
        // ─────────────────────────────────────────────
        bool _recStartedBuffer;
        static string Clock(TimeSpan t) => t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"mm\:ss");
        public string RecText => Rec == null ? null : Rec.Error != null ? "녹화 파일을 쓰지 못했습니다 · 녹화 종료를 누르면 지금까지 녹화한 것을 저장합니다"
                               : Rec.Waiting ? (Rec.Elapsed > TimeSpan.Zero ? "● 곧 이어서 녹화합니다 " + Clock(Rec.Elapsed) : "● 녹화할 화면을 기다리는 중…")
                               : Rec.State == RecState.On ? "● 녹화 중 " + Clock(Rec.Elapsed)
                               : Rec.State == RecState.Paused ? "❚❚ 녹화 일시정지 " + Clock(Rec.Elapsed)
                               : Rec.State == RecState.Finishing ? "녹화 파일 만드는 중…" : null;

        public void RecordToggle() { if (Rec.Active) RecordStop(); else RecordStart(); }

        public void RecordStart()
        {
            if (Rec.Active) return;
            // 녹화는 리플레이 버퍼가 받는 영상을 그대로 파일로 쓴다 → 버퍼가 꺼져 있으면 켜고, 정지하면 다시 끔
            if (!Engine.Running) { Engine.Start(Settings); _recStartedBuffer = true; }
            try { Rec.Start(Settings); }
            catch (Exception ex)
            {
                Log.Write("녹화 시작 실패: " + ex); if (_recStartedBuffer) { _recStartedBuffer = false; Engine.Stop(); }
                Notify("녹화를 시작하지 못했습니다", ex.Message, ToolTipIcon.Error); return;
            }
            if (Settings.SoundOnSave) SystemSounds.Asterisk.Play();
            string tip = "종료 " + HotkeyWindow.HotkeyText((Keys)Settings.HotkeyRecordKeys) + " · 일시정지 " + HotkeyWindow.HotkeyText((Keys)Settings.HotkeyRecordPauseKeys);
            if (Settings.Overlay) ShowOverlay("녹화 시작", tip);
            else Notify("녹화 시작", tip, ToolTipIcon.Info);
        }

        public void RecordPause()
        {
            if (!Rec.Active) return;
            Rec.TogglePause();
            string title = Rec.State == RecState.Paused ? "녹화 일시정지" : "이어서 녹화";
            if (Settings.Overlay) ShowOverlay(title, Clock(Rec.Elapsed));
            else Notify(title, Clock(Rec.Elapsed), ToolTipIcon.Info);
        }

        public async void RecordStop() => await RecordStopAsync();

        public async Task<SaveResult> RecordStopAsync()
        {
            if (!Rec.Active) return new SaveResult { Ok = false, Message = "녹화 중이 아닙니다" };
            _recEnd = DateTime.UtcNow; var task = Rec.StopAsync(Settings);
            if (_recStartedBuffer) { _recStartedBuffer = false; if (Engine.Running) Engine.Stop(); }
            var r = await task;
            Settings.Save();
            if (_exiting) return r;
            if (r.Ok)
            {
                _lastSavedPath = r.Path; _lastSavedAt = DateTime.Now; Commands.Changed();
                if (Settings.SoundOnSave) SystemSounds.Asterisk.Play();
                if (NextNote.Length > 0 || NextColor > 0) { ClipNotes.Set(r.Path, NextNote, NextColor); foreach (var x in r.More) ClipNotes.Set(x.Path, NextNote, NextColor); }
                string title = "녹화 저장됨 · " + Clock(TimeSpan.FromSeconds(r.Seconds));
                string marks = r.Marks > 0 ? "\n" + I18n.T($"킬 책갈피 {r.Marks}개") : "";
                if (Settings.Overlay) ShowOverlay(title, Path.GetFileName(r.Path) + (r.More.Count > 0 ? " +" + r.More.Count : "") + marks);
                if (r.Warn || !Settings.Overlay) Notify(title, Path.GetFileName(r.Path) + marks + (string.IsNullOrEmpty(r.Message) ? "" : "\n" + r.Message), r.Warn ? ToolTipIcon.Warning : ToolTipIcon.Info);
                Log.Write($"녹화 저장: {r.Path} ({r.Seconds:0.0}s)");
                foreach (var x in r.More) { Log.Write($"녹화 저장(나뉜 파일): {x.Path} ({x.Seconds:0.0}s)"); Storage.Remember(x.Path); }
                ClipSaved?.Invoke(r);
                AfterSave(r, false);
            }
            else Notify("녹화 저장 실패", r.Message, ToolTipIcon.Error);
            UpdateTooltip(); StatusChanged?.Invoke();
            return r;
        }

        /// <summary>녹화 파일을 못 쓰게 되면(디스크 가득 참 · 드라이브 빠짐) 글자만 바꾸지 않고 바로 멈춰 지금까지를 저장하고 알린다.
        /// 저장할 곳이 없어 남겨 둔 녹화는 2분마다 다시 저장해 본다</summary>
        void RecTick()
        {
            if (_exiting) return;
            if (Rec.Error != null && Rec.Active)
            {
                Log.Write("녹화 중 쓰기 오류 → 멈추고 저장: " + Rec.Error);
                Notify("녹화가 멈췄습니다", I18n.T("녹화 파일을 더 쓸 수 없어 지금까지 녹화한 것을 저장합니다: ") + Rec.Error, ToolTipIcon.Error);
                if (Settings.Overlay) ShowOverlay("녹화가 멈췄습니다", "녹화 파일을 더 쓸 수 없습니다. 저장 공간을 확인하세요");
                RecordStop();
            }
            if (Recorder.Left && !Rec.Active && (DateTime.UtcNow - _rescueAt).TotalMinutes >= 2) { _rescueAt = DateTime.UtcNow; ThreadPool.QueueUserWorkItem(_ => RescueRecordings()); }
        }
        DateTime _rescueAt = DateTime.UtcNow;

        /// <summary>끝내지 못한 녹화를 살리고 알려 준다 (전에는 조용히 저장만 해서 있는지 알 수 없었다)</summary>
        void RescueRecordings()
        {
            var got = Recorder.RescueLeftovers(Settings); if (got.Count == 0) return;
            foreach (var f in got) Storage.Remember(f);
            _ui.Post(_ =>
            {
                if (_exiting) return;
                _lastSavedPath = got[got.Count - 1]; Commands.Changed(); StatusChanged?.Invoke();
                Notify("끝내지 못한 녹화를 살렸습니다", Path.GetFileName(got[got.Count - 1]) + (got.Count > 1 ? " +" + (got.Count - 1) : ""), ToolTipIcon.Info);
            }, null);
        }

        /// <summary>Windows 를 끄거나 로그아웃할 때: 저장 중인 클립을 마저 쓴다. 녹화는 조각을 닫아 두면 다음에 켤 때 살아난다</summary>
        void OnSessionEnding(object sender, Microsoft.Win32.SessionEndingEventArgs e)
        {
            Log.Write("Windows 종료: " + e.Reason);
            SavePending(); Engine.Buffer.RecFlush();   // 다른 프로그램이 종료를 막으면 녹화가 이어져야 하므로 멈추지는 않는다
            SafeSave.WaitIdle(4000); EventLine.Flush();
        }

        /// <summary>API: action = start | stop | toggle | pause | resume | pausetoggle</summary>
        public Task<SaveResult> RecordFromApi(string action)
        {
            var tcs = new TaskCompletionSource<SaveResult>();
            _ui.Post(async _ =>
            {
                try
                {
                    SaveResult r = null;
                    switch (action)
                    {
                        case "start": RecordStart(); break;
                        case "stop": r = await RecordStopAsync(); break;
                        case "pause": if (Rec.State == RecState.On) RecordPause(); break;
                        case "resume": if (Rec.State == RecState.Paused) RecordPause(); break;
                        case "pausetoggle": RecordPause(); break;
                        default: if (Rec.Active) r = await RecordStopAsync(); else RecordStart(); break;
                    }
                    tcs.SetResult(r ?? new SaveResult { Ok = true });
                }
                catch (Exception ex) { tcs.SetException(ex); }
            }, null);
            return tcs.Task;
        }

        public static string TagName(string tag) => ClipTags.Name(tag);

        /// <param name="clip">클립이 저장됨: 고른 모양('클립 완료!' · 아이콘만)으로. 그 밖의 알림은 늘 글자가 보이는 카드로 (저장 실패 · 녹화 시작에도 '클립 완료!' 가 떴다)</param>
        public void ShowOverlay(string title, string sub, bool clip = false)
        {
            if (_toast == null || _toast.IsDisposed) _toast = new OverlayToast();
            _toast.ShowToast(title, sub, T.Cur.Rec, Settings.OverlayPos, Math.Max(1, Settings.OverlaySeconds), null, clip ? Settings.OverlayStyle : 0);
        }

        /// <summary>ReNow 오버레이 열기 · 닫기 (단축키 · API)</summary>
        public void TogglePanel()
        {
            if (_panel != null && !_panel.IsDisposed) { _panel.CloseOverlay(); return; }
            if (!Settings.Panel) return;
            OpenPanel(null);
        }

        /// <summary>오버레이 열기 (layout: 칸 구성을 읽을 설정 · 메인 창의 '지금 열어 보기')</summary>
        public void OpenPanel(AppSettings layout)
        {
            if (_panel != null && !_panel.IsDisposed) _panel.CloseOverlay(false);
            try
            {
                _panel = new OverlayPanel(this, layout);
                var p = _panel;
                p.FormClosed += (s, e) => { if (_panel == p) _panel = null; p.Dispose(); };
                p.Open();
            }
            catch (Exception ex) { Log.Write("오버레이 열기 실패: " + ex); _panel = null; }
        }

        public bool PanelOpen => _panel != null && !_panel.IsDisposed && _panel.Visible;

        /// <summary>오버레이에서 바꾼 설정을 열려 있는 메인 창에도 (편집 중인 값은 그대로 두고 그 항목만) · 창을 앞으로 가져오지 않음</summary>
        internal void SyncMainForm(List<Action<AppSettings>> changes)
        {
            var f = _form;
            if (f == null || f.IsDisposed) return;
            try { f.SyncFrom(changes); } catch (Exception ex) { Log.Write("메인 창 맞추기 실패: " + ex.Message); }
        }

        public void RefreshIndicator() => UpdateIndicator();

        int _indPos = -1;
        void UpdateIndicator()
        {
            bool show = Settings.RecIndicator && Engine.Running && Engine.State == EngineState.Buffering;
            if (show)
            {
                if (_indicator == null || _indicator.IsDisposed) _indicator = new OverlayToast(true);
                int pos = Settings.OverlayPos == 2 ? 0 : 2;   // 알림이 오른쪽 위면 왼쪽 위, 아니면 오른쪽 위
                if (_indicator.Visible && pos != _indPos) _indicator.Hide();
                _indPos = pos;
                if (!_indicator.Visible) _indicator.ShowToast("REPLAY", null, T.Cur.Rec, pos, 0, Screen.PrimaryScreen);
            }
            else if (_indicator != null && _indicator.Visible) _indicator.Hide();
        }

        // ─────────────────────────────────────────────
        //  API 용
        // ─────────────────────────────────────────────
        T2 OnUi<T2>(Func<T2> f)
        {
            T2 result = default(T2);
            using (var done = new ManualResetEventSlim())
            {
                _ui.Post(_ => { try { result = f(); } finally { done.Set(); } }, null);
                done.Wait(10000);
            }
            return result;
        }

        public Task<SaveResult> SaveFromApi(int seconds, string tag)
        {
            var tcs = new TaskCompletionSource<SaveResult>();
            _ui.Post(async _ => { try { tcs.SetResult(await SaveReplayAsync(seconds, string.IsNullOrEmpty(tag) ? null : tag)); } catch (Exception ex) { tcs.SetException(ex); } }, null);
            return tcs.Task;
        }

        public void BufferFromApi(string action)
        {
            OnUi(() =>
            {
                if (action == "start" && !Engine.Running) ToggleBuffer();
                else if (action == "stop" && Engine.Running) ToggleBuffer();
                else if (action == "toggle") ToggleBuffer();
                return true;
            });
        }

        DateTime? _lastSavedAt;
        /// <summary>명령줄 status 의 답: 클립 이름 · 폴더 · 녹화 대상은 넣지 않는다</summary>
        public Dictionary<string, object> CommandStatus()
        {
            var e = Engine; var s = Settings;
            Commands.Usage(ReplayEngine.ClipRoot(s), out int n, out long bytes, out long free);
            bool err = e.Running && e.State == EngineState.Error;
            return NamuLabs.CmdPipe.Ok("version", ApiServer.Version, "running", true,
                "recording", Rec.Active, "paused", Rec.State == RecState.Paused, "recordSeconds", Math.Round(Rec.Elapsed.TotalSeconds, 1),
                "buffer", e.Running, "bufferSeconds", s.ReplaySeconds, "bufferedSeconds", Math.Round(e.Buffer.BufferedSeconds, 1),
                "state", (e.Running ? e.State : EngineState.Stopped).ToString().ToLowerInvariant(),
                "lastClip", _lastSavedAt, "clips", n, "clipsBytes", bytes, "diskFree", free,
                "lastError", err ? I18n.T((e.StatusText ?? "").Split('\n')[0]) : null);
        }

        public Dictionary<string, object> StatusObject()
        {
            var e = Engine; var s = Settings;
            return MiniJson.O(
                "app", "Rewynd", "version", ApiServer.Version,
                "running", e.Running,
                "state", (e.Running ? e.State : EngineState.Stopped).ToString().ToLowerInvariant(),
                "status", StatusLine(),
                "target", e.TargetName, "targetIsGame", e.TargetIsGame,
                "encoder", e.ActiveEncoder, "bitrateKbps", e.ActiveBitrateKbps, "resolution", e.ActiveResolution, "audio", e.ActiveAudio,
                "bufferedSeconds", Math.Round(e.Buffer.BufferedSeconds, 1), "replaySeconds", s.ReplaySeconds, "shortSeconds", s.ShortSeconds,
                "replayMode", s.CutAfterSave ? "cut" : "keep",
                "bufferMB", Math.Round(e.Buffer.TotalBytes / 1048576.0, 1),
                "recording", Rec.State.ToString().ToLowerInvariant(), "recordSeconds", Math.Round(Rec.Elapsed.TotalSeconds, 1), "recordWaiting", Rec.Waiting,
                "lastClip", _lastSavedPath != null ? Path.GetFileName(_lastSavedPath) : null,
                "saveDir", ReplayEngine.ClipRoot(s),
                "hotkey", HotkeyWindow.HotkeyText((Keys)s.HotkeyKeys),
                "autoClip", MiniJson.O("enabled", s.AutoClip, "lol", Events.State.LolConnected, "gsi", Events.State.GsiListening,
                                       "lastEvent", Events.State.LastEvent, "clipsToday", Events.State.ClipsToday,
                                       "connected", GameDef.All.Where(d => Events.LinkOf(d).link == GameEvents.Link.Connected).Select(d => (object)d.Id).ToList()));
        }

        public Dictionary<string, object> QuickSettingsObject()
        {
            var s = Settings;
            return MiniJson.O("replaySeconds", s.ReplaySeconds, "shortSeconds", s.ShortSeconds, "replayMode", s.CutAfterSave ? "cut" : "keep", "bitPreset", (int)s.BitPreset,
                "fps", s.Fps, "codec", s.Codec, "target", (int)s.Target, "autoClip", s.AutoClip, "desktopAudio", s.DesktopAudio,
                "microphone", s.Microphone, "overlay", s.Overlay);
        }

        public void QuickSettingsFromApi(Dictionary<string, object> d)
        {
            if (d == null) return;
            OnUi(() =>
            {
                var n = Settings.Clone();
                if (d.TryGetValue("replaySeconds", out var v) && v is double rs) n.ReplaySeconds = Math.Max(5, Math.Min(300, (int)rs));
                if (d.TryGetValue("shortSeconds", out v) && v is double ss) n.ShortSeconds = Math.Max(5, Math.Min(300, (int)ss));
                if (d.TryGetValue("replayMode", out v) && v is string rm) n.ReplayMode = rm == "cut" ? "cut" : "keep";
                if (d.TryGetValue("bitPreset", out v) && v is double bp) n.BitPreset = (BitratePreset)Math.Max(0, Math.Min(3, (int)bp));
                if (d.TryGetValue("fps", out v) && v is double fps) n.Fps = Math.Max(10, Math.Min(240, (int)fps));
                if (d.TryGetValue("target", out v) && v is double tg) n.Target = (TargetKind)Math.Max(0, Math.Min(2, (int)tg));
                if (d.TryGetValue("autoClip", out v) && v is bool ac) n.AutoClip = ac;
                if (d.TryGetValue("desktopAudio", out v) && v is bool da) n.DesktopAudio = da;
                if (d.TryGetValue("microphone", out v) && v is bool mi) n.Microphone = mi;
                if (d.TryGetValue("overlay", out v) && v is bool ov) n.Overlay = ov;
                ApplySettings(n);
                return true;
            });
        }

        // ─────────────────────────────────────────────
        Action _balloonAction;
        void Notify(string title, string text, ToolTipIcon icon)
        {
            _balloonAction = null;
            _tray.BalloonTipTitle = I18n.T(title);
            _tray.BalloonTipText = string.IsNullOrEmpty(text) ? " " : I18n.T(text);
            _tray.BalloonTipIcon = icon;
            _tray.ShowBalloonTip(3000);
        }

        void RevealLastSaved()
        {
            if (_lastSavedPath != null && File.Exists(_lastSavedPath))
                Process.Start("explorer.exe", "/select,\"" + _lastSavedPath + "\"");
        }

        public void OpenSaveFolder()
        {
            try
            {
                string dir = ReplayEngine.ClipRoot(Settings);
                Directory.CreateDirectory(dir);
                Process.Start("explorer.exe", "\"" + dir + "\"");
            }
            catch (Exception ex) { Notify("폴더를 열 수 없습니다", ex.Message, ToolTipIcon.Error); }
        }

        public void ShowSettings(string page = null)
        {
            if (_form != null && !_form.IsDisposed)
            {
                if (_form.WindowState == FormWindowState.Minimized) _form.WindowState = FormWindowState.Normal;
                if (page != null) _form.ShowPage(page);
                _form.Activate();
                return;
            }
            OpenForm(page ?? "home", null, Rectangle.Empty, FormWindowState.Normal);
        }

        // 개발용 스크린샷 투어(--shot)에서 사용
        internal UI.MainForm CurrentForm => _form;
        internal void OpenFormAt(string page, Rectangle bounds, bool offscreen = false)
        {
            if (!offscreen) { OpenForm(page, null, bounds, FormWindowState.Normal); return; }
            // 개발용 스크린샷: 화면 밖 · 작업 표시줄 없음 · 포커스 안 뺏음
            // 배율 시험: 작업 표시줄에 없는 창은 Windows 가 숨은 소유 창(주 모니터) 배율을 알려 와 시험이 안 됨 → 실제 창처럼
            _form = new MainForm(this, page, null) { StartPosition = FormStartPosition.Manual, ShowInTaskbar = UI.DevShots.DpiTest };
            var sz = _form.Size;
            _form.Location = bounds.IsEmpty ? new Point(-32000 + 100, -32000 + 100) : bounds.Location;
            _form.Size = sz;
            _form.FormClosed += (s, e) => { if (_form != null && !_form.RebuildRequested) _form = null; };
            _form.NoActivate = true;
            _form.Show();
        }

        /// <summary>창을 만들기만 함 (띄우는 것은 부른 쪽에서)</summary>
        MainForm MakeForm(string page, AppSettings pending, Rectangle bounds)
        {
            var nf = new MainForm(this, page, pending);
            if (!bounds.IsEmpty) { nf.StartPosition = FormStartPosition.Manual; nf.Bounds = bounds; }
            nf.FormClosed += (s, e) =>
            {
                if (_form != nf || nf.RebuildRequested) return;   // 새 창으로 바뀐 뒤 닫히는 옛 창
                _form = null;
                GC.Collect();
                GC.WaitForPendingFinalizers();
                try { Native.EmptyWorkingSet(Process.GetCurrentProcess().Handle); } catch { }
            };
            return nf;
        }

        void OpenForm(string page, AppSettings pending, Rectangle bounds, FormWindowState state)
        {
            _form = MakeForm(page, pending, bounds);
            _form.Show();
            if (state == FormWindowState.Maximized) _form.WindowState = state;
            _form.Activate();
        }

        /// <summary>개발용 (DevSwap): 포커스를 가져오지 않고 실제 창을 띄움</summary>
        internal void OpenFormQuiet(string page, Rectangle bounds)
        {
            _form = MakeForm(page, null, bounds);
            _form.NoActivateOnShow = true;
            _form.Show();
        }

        /// <summary>새 창이 다 그려지면 닫을 옛 창들 (새 창이 보이기 전에 또 다시 만들면 여러 개가 됨)</summary>
        readonly List<MainForm> _oldForms = new List<MainForm>();

        /// <summary>테마 변경 시: 같은 페이지·위치·편집 중인 값으로 창을 다시 만든다.
        /// 새 창을 안 보이게 다 그린 뒤 보여 주고, 그다음 옛 창을 닫음 (창이 사라지는 틈 없음).
        /// 쓰고 있지 않던 창이면 포커스를 가져오지 않고 있던 순서에 둔다 (게임 중 방해 금지)</summary>
        public void RebuildForm(MainForm old, string page, AppSettings pending, bool resize = false)
        {
            if (old.RebuildRequested || old.IsDisposed) return;   // 이미 새 창으로 바뀌는 중
            if (!old.NoActivate && old.WindowState == FormWindowState.Minimized)
            {
                // 최소화된 창이 저절로 튀어나오지 않게 다시 펼 때 만든다
                old.RebuildWhenSeen(() => RebuildForm(old, page, pending ?? old.PendingSettings, resize));
                return;
            }
            var b = old.WindowState == FormWindowState.Normal ? old.Bounds : old.RestoreBounds;
            if (resize) b = Rectangle.Empty;   // 배율이 바뀌면 새 크기로 화면 가운데에
            var st = old.WindowState;
            bool hidden = old.NoActivate;
            old.RebuildRequested = true;
            if (hidden) { old.Close(); old.Dispose(); OpenFormAt(page, b, true); return; }   // 개발용 숨은 창 (배율 시험)

            _oldForms.RemoveAll(x => x.IsDisposed);
            var fg = Native.GetForegroundWindow();
            bool active = fg == old.Handle || _oldForms.Any(x => x.Handle == fg);
            var behind = _oldForms.Count > 0 ? _oldForms[0].Handle : old.Handle;   // 지금 보이는 창
            if (_oldForms.Count > 0) NoFlicker.HideForGood(old);                      // 아직 안 보인 채로 또 바뀌는 창은 끝까지 안 보이게
            _oldForms.Add(old);
            var nf = _form = MakeForm(page, pending, b);
            if (st == FormWindowState.Maximized) nf.WindowState = st;
            nf.NoActivateOnShow = !active;
            NoFlicker.WhenRevealed(nf, () =>
            {
                nf.NoActivateOnShow = false;
                if (_form != nf && _form != null) return;   // 그사이 또 바뀜 → 마지막 창이 보일 때 한꺼번에
                var olds = _oldForms.ToList(); _oldForms.Clear();
                foreach (var o in olds) if (!o.IsDisposed) { o.Hide(); o.Close(); o.Dispose(); }
            });
            nf.Show();
            if (active) nf.Activate(); else NoFlicker.PlaceBehind(nf, behind);
        }

        // ─────────────────────────────────────────────
        public string StatusLine()
        {
            string rec = RecText;
            if (rec != null) return rec + " · " + EngineLine();
            return EngineLine();
        }

        /// <summary>화면에 보일 상태 한 줄 (앞에 ● 등을 붙이기 전에 옮겨야 문장째로 번역된다)</summary>
        public string StatusShown() => I18n.T(FirstLine(StatusLine()));

        string EngineLine()
        {
            var st = Engine.State;
            if (!Engine.Running) return "일시정지됨";
            if (st == EngineState.Buffering)
                return $"버퍼링 중 · {Engine.Buffer.BufferedSeconds:0}/{Settings.ReplaySeconds}초 · {Engine.Buffer.TotalBytes / 1048576.0:0}MB";
            return Engine.StatusText;
        }

        void RefreshMenu()
        {
            _miStatus.Text = "● " + StatusShown();
            _miSave.Text = "리플레이 저장  (" + HotkeyWindow.HotkeyText((Keys)Settings.HotkeyKeys) + ")";
            _miShort.Text = $"최근 {Settings.ShortSeconds}초만 저장  (" + HotkeyWindow.HotkeyText((Keys)Settings.HotkeyShortKeys) + ")";
            _miSave.Enabled = _miShort.Enabled = Engine.Buffer.TotalBytes > 0;
            _miPick.Text = Held.Count > 0 ? $"되감아 고르기 · 잡아 둔 장면 {Held.Count}개…" : "되감아 고르기…"; _miPick.Enabled = Engine.Buffer.TotalBytes > 0 || Held.Count > 0;
            _miToggle.Text = (Engine.Running ? "버퍼 일시정지" : "버퍼 시작") + "  (" + HotkeyWindow.HotkeyText((Keys)Settings.HotkeyToggleKeys) + ")";
            _miRec.Text = "녹화 시작" + (Rec.Active ? "" : "  (" + HotkeyWindow.HotkeyText((Keys)Settings.HotkeyRecordKeys) + ")");
            _miRec.Enabled = Rec.State == RecState.Off;
            _miRecStop.Text = "녹화 종료 · 저장" + (Rec.Active ? "  (" + HotkeyWindow.HotkeyText((Keys)Settings.HotkeyRecordKeys) + ")" : "");
            _miRecStop.Enabled = Rec.Active;
            _miShot.Text = "스크린샷" + (Settings.HotkeyShotKeys != 0 ? "  (" + HotkeyWindow.HotkeyText((Keys)Settings.HotkeyShotKeys) + ")" : "");
            _miRecPause.Text = (Rec.State == RecState.Paused ? "이어서 녹화" : "녹화 일시정지") + "  (" + HotkeyWindow.HotkeyText((Keys)Settings.HotkeyRecordPauseKeys) + ")";
            _miRecPause.Enabled = Rec.Active;
        }

        public static string FirstLine(string s)
        {
            int i = s.IndexOf('\n');
            return i >= 0 ? s.Substring(0, i) : s;
        }

        void UpdateTooltip()
        {
            if (_exiting) return;
            string t = "Rewynd · " + StatusShown();
            _tray.Text = t.Length > 63 ? t.Substring(0, 62) + "…" : t;
        }

        /// <summary>실행 파일에 넣은 통합 아이콘 (app.ico) 의 px 크기</summary>
        public static Icon AppIcon(int px)
        {
            try
            {
                using (var stream = typeof(TrayApp).Assembly.GetManifestResourceStream("app.ico"))
                using (var icon = new Icon(stream, new Size(px, px))) return (Icon)icon.Clone();
            }
            catch { try { return Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { return MakeIcon(Color.Red, false); } }
        }

        public static Icon MakeIcon(Color dot, bool error)
        {
            int sz = SystemInformation.SmallIconSize.Width;
            using (var bmp = new Bitmap(sz, sz))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                float pad = sz * 0.06f, w = sz - pad * 2;
                using (var ring = new Pen(Color.FromArgb(230, 230, 235), Math.Max(1.5f, sz / 10f)))
                    g.DrawEllipse(ring, pad + ring.Width / 2, pad + ring.Width / 2, w - ring.Width, w - ring.Width);
                float d = w * 0.5f, o = (sz - d) / 2;
                using (var b = new SolidBrush(dot)) g.FillEllipse(b, o, o, d, d);
                if (error)
                    using (var p = new Pen(Color.White, Math.Max(1.5f, sz / 12f)))
                    {
                        g.DrawLine(p, sz / 2f, o + d * 0.2f, sz / 2f, o + d * 0.6f);
                        g.DrawLine(p, sz / 2f, o + d * 0.75f, sz / 2f, o + d * 0.82f);
                    }
                return Icon.FromHandle(bmp.GetHicon());
            }
        }

        bool _exiting;
        internal bool Exiting => _exiting;
        protected override void ExitThreadCore()
        {
            _exiting = true;   // 엔진 종료 시 올라오는 상태 이벤트가 해제된 트레이 아이콘을 건드리지 않도록
            // 녹화 중에 끄면 지금까지 녹화한 것을 파일로 만든다 (오래 걸리면 조각을 남겨 두고 다음 실행 때 살림)
            Microsoft.Win32.SystemEvents.SessionEnding -= OnSessionEnding;
            var left = Stopwatch.StartNew();
            try { if (Rec.Active) Rec.StopAsync(Settings).Wait(120000); } catch { }
            SavePending();
            SafeSave.WaitIdle(Math.Max(5000, 120000 - (int)left.ElapsedMilliseconds));   // 저장을 누르자마자 끄면 만들던 클립이 사라졌다
            try { _form?.Close(); } catch { }
            _timer.Stop(); if (_lineOn) EventLine.Add(Settings, "off"); EventLine.Flush();
            _idleTimer?.Stop();
            _loud?.Dispose();
            MicPtt.Stop();
            _showWait.Unregister(null);
            try { _panel?.Close(); } catch { }
            _hkSave.Dispose(); _hkShort.Dispose(); _hkToggle.Dispose(); _hkPanel.Dispose(); _hkRec.Dispose(); _hkRecPause.Dispose(); _hkShot.Dispose(); _hkHold.Dispose(); _hkPeek.Dispose(); ReplayPeek.CloseNow();
            Events.Dispose();
            Api.Dispose();
            Engine.Dispose();
            ResourceLimits.Shutdown();
            try { _toast?.Dispose(); _indicator?.Dispose(); } catch { }
            _tray.Visible = false;
            _tray.Dispose();
            _icon.Dispose();
            base.ExitThreadCore();
        }
    }
}
