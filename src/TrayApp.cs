using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Media;
using System.Runtime.InteropServices;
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
        static string StartupName => "ReNow" + Program.Profile;
        static string StartupArgs => "--tray" + (Program.Profile.Length > 1 ? " --profile " + Program.Profile.Substring(1) : "");
        public readonly ReplayEngine Engine = new ReplayEngine();
        public readonly ApiServer Api;
        public readonly GameEvents Events;
        public Encoders.ProbeResult Probe { get; private set; } = new Encoders.ProbeResult();
        public bool Probing { get; private set; }
        public event Action StatusChanged;
        public event Action<SaveResult> ClipSaved;
        public string LastSavedPath => _lastSavedPath;

        readonly NotifyIcon _tray;
        readonly HotkeyWindow _hkSave = new HotkeyWindow(0x5250), _hkShort = new HotkeyWindow(0x5251), _hkToggle = new HotkeyWindow(0x5252), _hkPanel = new HotkeyWindow(0x5253);
        readonly SynchronizationContext _ui;
        readonly ToolStripMenuItem _miStatus, _miSave, _miShort, _miToggle, _miAdmin;
        readonly System.Windows.Forms.Timer _timer;
        readonly EventWaitHandle _showEvent;
        readonly RegisteredWaitHandle _showWait;
        MainForm _form;
        string _lastSavedPath;
        Icon _icon;
        EngineState _iconState = (EngineState)(-1);
        OverlayToast _toast, _indicator;
        OverlayPanel _panel;

        public TrayApp(bool showSettings)
        {
            bool firstRun = !File.Exists(AppSettings.SettingsPath);
            Settings = AppSettings.Load();
            if (firstRun && !NoFirstRunUi) { Settings.SetupPending = true; Settings.Save(); }
            I18n.Init(Settings.Language);
            RecMixer.Settings = () => Settings;
            // 성능 프리셋이 바꾼 전원 설정을 지난번에 되돌리지 못하고 끝났으면 (강제 종료 · 정전) 지금 되돌림
            SystemTuning.PowerStateFile = Path.Combine(AppSettings.AppDataDir, "power.restore");
            SystemTuning.RecoverPower();
            StartupManager.Repair(StartupName, "ReplayLite" + Program.Profile, Application.ExecutablePath, StartupArgs);
            if (string.IsNullOrEmpty(Settings.StartupMode))
                Settings.StartupMode = Settings.StartWithWindows ? StartupManager.Detect(StartupName) : "off";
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
            _miStatus = new ToolStripMenuItem("ReNow") { Enabled = false };
            _miSave = new ToolStripMenuItem("리플레이 저장", null, (s, e) => SaveReplay()) { Font = new Font(menu.Font, FontStyle.Bold) };
            _miShort = new ToolStripMenuItem("짧게 저장", null, (s, e) => SaveReplay(Settings.ShortSeconds));
            _miToggle = new ToolStripMenuItem("버퍼 일시정지", null, (s, e) => ToggleBuffer());
            _miAdmin = new ToolStripMenuItem("관리자 권한으로 다시 실행", null, (s, e) => RestartAsAdmin());
            menu.Items.AddRange(new ToolStripItem[]
            {
                _miStatus, new ToolStripSeparator(), _miSave, _miShort, _miToggle,
                new ToolStripMenuItem("열기…", null, (s, e) => ShowSettings()),
                new ToolStripMenuItem("클립 보관함", null, (s, e) => ShowSettings("clips")),
                new ToolStripMenuItem("저장 폴더 열기", null, (s, e) => OpenSaveFolder()),
                new ToolStripMenuItem("초기 설정…", null, (s, e) => ShowSetup()),
                _miAdmin, new ToolStripSeparator(),
                new ToolStripMenuItem("종료", null, (s, e) => ExitThread())
            });
            _miAdmin.Visible = !WindowEnumerator.IsAdmin;
            menu.Opening += (s, e) => RefreshMenu();

            _tray = new NotifyIcon { ContextMenuStrip = menu, Visible = true, Text = "ReNow" };
            I18n.HookStrip(menu);
            _tray.DoubleClick += (s, e) => ShowSettings();
            _tray.BalloonTipClicked += (s, e) => { var a = _balloonAction; _balloonAction = null; if (a != null) a(); else RevealLastSaved(); };
            UpdateIcon();

            _hkSave.Pressed += () => SaveReplay();
            _hkShort.Pressed += () => SaveReplay(Settings.ShortSeconds);
            _hkToggle.Pressed += ToggleBuffer;
            _hkPanel.Pressed += TogglePanel;
            RegisterHotkey();

            Engine.StateChanged += () => _ui.Post(_ => { if (_exiting) return; UpdateIcon(); UpdateIndicator(); StatusChanged?.Invoke(); }, null);

            _timer = new System.Windows.Forms.Timer { Interval = 2000 };
            _timer.Tick += (s, e) =>
            {
                UpdateTooltip(); StatusChanged?.Invoke();
                try { ResourceLimits.Tick(Settings, Engine.Running && Engine.State != EngineState.Stopped, _form != null && !_form.IsDisposed && _form.Visible); } catch { }
            };
            _timer.Start();

            // DeckNow 와 테마 맞추기 · 시작하고 20초 뒤 (하루 한 번) 새 버전 확인
            ThemeSync.Watch(st => _ui.Post(_ => ApplyThemeSync(st), null));
            var ut = new System.Windows.Forms.Timer { Interval = 20000 };
            ut.Tick += (s, e) => { ut.Stop(); ut.Dispose(); AutoCheckUpdate(); };
            ut.Start();
            _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, Program.ShowEventName);
            _showWait = ThreadPool.RegisterWaitForSingleObject(_showEvent, (o, t) => _ui.Post(_ => ShowSettings(), null), null, -1, false);

            Api = new ApiServer(this);
            Api.Restart();
            Events = new GameEvents(() => Settings, (sec, tag) => _ui.Post(_ => SaveReplay(sec, tag), null));
            Events.Restart();

            EnsureProbe(false);
            // 초기 설정을 마치기 전에는 버퍼를 켜지 않는다 (저장 폴더 · FFmpeg 가 정해진 뒤에)
            bool setup = Settings.SetupPending && !NoFirstRunUi;
            if (Settings.AutoStartBuffer && !setup) Engine.Start(Settings);
            else UpdateIcon();
            UpdateIndicator();

            if (setup) _ui.Post(_ => ShowSetup(), null);
            else if (showSettings) _ui.Post(_ => ShowSettings(), null);
            else if (StartedHidden)
            {
                // Windows 시작 시 (--tray): 창 열기 · 최소화 + 백그라운드 알림 · 최소화 + 알림 없음
                if (Settings.StartupView == "window") _ui.Post(_ => ShowSettings(), null);
                else if (Settings.StartupView != "quiet")
                    _ui.Post(_ => Notify("ReNow", Engine.Running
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
            if (ff == null) Notify("ReNow", "FFmpeg 가 없어 녹화를 시작할 수 없습니다. 일반 › FFmpeg 에서 받으세요.", ToolTipIcon.Warning);
            else if (Settings.AutoStartBuffer)
                Notify("ReNow", "리플레이 버퍼를 켰습니다. " + HotkeyWindow.HotkeyText((Keys)Settings.HotkeyKeys) + " 를 누르면 저장합니다.", ToolTipIcon.Info);
        }

        /// <summary>다시 시작: 같은 인자로 새로 띄우고(이전 프로세스가 끝나길 기다림) 지금 것은 정상 종료</summary>
        public void Restart(IWin32Window owner, bool ask = true)
        {
            if (ask && MessageBox.Show(owner, I18n.T("ReNow 를 다시 시작합니다. 메모리에 담긴 리플레이 버퍼는 비워집니다."), "ReNow",
                    MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            try
            {
                var a = Environment.GetCommandLineArgs().Skip(1).ToList();
                for (int i = a.IndexOf("--wait-pid"); i >= 0; i = a.IndexOf("--wait-pid")) a.RemoveRange(i, Math.Min(2, a.Count - i));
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
            if (MessageBox.Show(owner, I18n.T("ReNow 를 완전히 끕니다 (트레이에서도 사라짐).\n메모리에 담긴 리플레이 버퍼는 저장되지 않고 사라집니다."), I18n.T("ReNow 강제 종료"),
                    MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) return;
            Log.Write("강제 종료");
            try { _tray.Visible = false; } catch { }
            try { Engine.Dispose(); } catch { }
            ResourceLimits.Shutdown();
            Environment.Exit(0);
        }

        /// <summary>초기 설정 창을 X 로 닫음: 고른 언어 · 배율만 남기고, 다음 실행 때 다시 묻는다</summary>
        internal void SetupPostponed(AppSettings ns)
        {
            Settings.Language = ns.Language;
            Settings.UiScalePercent = ns.UiScalePercent;
            Settings.Save();
            if (Settings.SetupPending)
                Notify("ReNow", "초기 설정을 마치면 리플레이 버퍼가 켜집니다. 트레이 아이콘 › 초기 설정… 에서 이어서 하세요.", ToolTipIcon.Info);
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
            ns.StartWithWindows = ns.StartupMode != "off";
            bool autoChanged = ns.StartupMode != Settings.StartupMode;
            string oldMode = Settings.StartupMode;
            string oldFf = ReplayEngine.FindFfmpeg(Settings);
            bool apiChanged = ns.ApiEnabled != Settings.ApiEnabled || ns.ApiPort != Settings.ApiPort || ns.ApiKey != Settings.ApiKey;
            ns.SaveCounter = Math.Max(ns.SaveCounter, Settings.SaveCounter);
            ns.ProbeKey = Settings.ProbeKey;
            ns.ProbeResult = Settings.ProbeResult;
            Settings = ns;
            Settings.Save();
            Engine.Buffer.CutMode = ns.CutAfterSave;
            if (autoChanged)
            {
                string mode = Settings.StartupMode;
                System.Threading.Tasks.Task.Run(() => StartupManager.Apply(StartupName, Application.ExecutablePath, mode, StartupArgs)).ContinueWith(t => _ui.Post(_ =>
                {
                    if (t.Result == null) { Notify("ReNow", "Windows 시작 시: " + StartupManager.Label(mode), ToolTipIcon.Info); return; }
                    Notify("ReNow", t.Result, ToolTipIcon.Warning);
                    Settings.StartupMode = oldMode; Settings.StartWithWindows = oldMode != "off"; Settings.Save();
                }, null));
            }
            RegisterHotkey();
            if (ReplayEngine.FindFfmpeg(Settings) != oldFf) EnsureProbe(false);
            if (Engine.Running || Settings.AutoStartBuffer) Engine.Start(Settings);
            if (apiChanged) Api.Restart();
            Events.Restart();
            UpdateIcon();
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
                Log.Write("DeckNow 와 테마 맞추기: " + n);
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
            using (var uf = new UpdateForm(known)) { if (owner != null) uf.ShowDialog(owner); else { uf.StartPosition = FormStartPosition.CenterScreen; uf.ShowDialog(); } }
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
            Notify("ReNow", I18n.T("새 버전이 있습니다: v") + r.Ver.ToString(3) + " · " + I18n.T("눌러서 변경 내역 보기 · 받아서 설치"), ToolTipIcon.Info);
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

        public void SuspendHotkey() { _hkSave.Unregister(); _hkShort.Unregister(); _hkToggle.Unregister(); _hkPanel.Unregister(); }
        public void ResumeHotkey() => RegisterHotkey();

        public bool HotkeyOk { get; private set; } = true;
        public string HotkeyErrors { get; private set; } = "";
        void RegisterHotkey()
        {
            var bad = new List<string>();
            if (!_hkSave.Register((Keys)Settings.HotkeyKeys)) bad.Add(HotkeyWindow.HotkeyText((Keys)Settings.HotkeyKeys));
            if (!_hkShort.Register((Keys)Settings.HotkeyShortKeys)) bad.Add(HotkeyWindow.HotkeyText((Keys)Settings.HotkeyShortKeys));
            if (!_hkToggle.Register((Keys)Settings.HotkeyToggleKeys)) bad.Add(HotkeyWindow.HotkeyText((Keys)Settings.HotkeyToggleKeys));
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
            if (Engine.Running) Engine.Stop();
            else Engine.Start(Settings);
            UpdateIcon();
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
            var r = await Engine.SaveAsync(Settings, seconds, tag);
            Settings.Save(); // 저장 번호 기록
            if (r.Ok)
            {
                _lastSavedPath = r.Path;
                if (Settings.SoundOnSave) SystemSounds.Asterisk.Play();
                string title = (tag != null ? "자동 클립 · " + TagName(tag) : "리플레이 저장됨") + $" · {r.Seconds:0}초";
                if (Settings.Overlay) ShowOverlay(title, Path.GetFileName(r.Path));
                else if (Settings.NotifyOnSave) Notify(title, Path.GetFileName(r.Path) + (string.IsNullOrEmpty(r.Message) ? "" : "\n" + r.Message), ToolTipIcon.Info);
                Log.Write($"저장: {r.Path} ({r.Seconds:0.0}s){(tag != null ? " [" + tag + "]" : "")}");
                ClipSaved?.Invoke(r);
            }
            else
            {
                if (Settings.SoundOnSave) SystemSounds.Hand.Play();
                Notify("저장 실패", r.Message, ToolTipIcon.Error);
            }
            return r;
        }

        public static string TagName(string tag)
        {
            switch (tag)
            {
                case "Kill": return "킬";
                case "Death": return "데스";
                case "DoubleKill": return "더블킬";
                case "TripleKill": return "트리플킬";
                case "QuadraKill": return "쿼드라킬";
                case "PentaKill": return "펜타킬";
                case "Ace": return "에이스";
                case "FirstBlood": return "퍼스트 블러드";
                case "BaronKill": return "바론";
                case "DragonKill": return "드래곤";
                case "HeraldKill": return "전령";
                case "TurretKill": return "포탑 파괴";
                case "InhibKill": return "억제기 파괴";
                case "MVP": return "MVP";
                case "Goal": return "골";
                case "Assist": return "어시스트";
                case "Save": return "세이브";
                case "EpicSave": return "에픽 세이브";
                case "Demolish": return "데몰리션";
                case "HatTrick": return "해트트릭";
                case "AerialGoal": return "공중 골";
                case "Win": return "승리";
                case "Shot": return "슈팅";
                case "Overtake": return "추월";
                case "FastestLap": return "최고 랩";
                case "RaceWin": return "우승";
                case "Collision": return "충돌";
                default: return tag != null && tag.StartsWith("Multi") ? tag.Substring(5) + "킬" : tag;
            }
        }

        public void ShowOverlay(string title, string sub)
        {
            if (_toast == null || _toast.IsDisposed) _toast = new OverlayToast();
            _toast.ShowToast(title, sub, T.Cur.Rec, Settings.OverlayPos, Math.Max(1, Settings.OverlaySeconds), null, Settings.OverlayStyle);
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

        public Dictionary<string, object> StatusObject()
        {
            var e = Engine; var s = Settings;
            return MiniJson.O(
                "app", "ReNow", "version", ApiServer.Version,
                "running", e.Running,
                "state", (e.Running ? e.State : EngineState.Stopped).ToString().ToLowerInvariant(),
                "status", StatusLine(),
                "target", e.TargetName, "targetIsGame", e.TargetIsGame,
                "encoder", e.ActiveEncoder, "bitrateKbps", e.ActiveBitrateKbps, "resolution", e.ActiveResolution, "audio", e.ActiveAudio,
                "bufferedSeconds", Math.Round(e.Buffer.BufferedSeconds, 1), "replaySeconds", s.ReplaySeconds, "shortSeconds", s.ShortSeconds,
                "replayMode", s.CutAfterSave ? "cut" : "keep",
                "bufferMB", Math.Round(e.Buffer.TotalBytes / 1048576.0, 1),
                "lastClip", _lastSavedPath != null ? Path.GetFileName(_lastSavedPath) : null,
                "saveDir", ReplayEngine.ClipRoot(s),
                "hotkey", HotkeyWindow.HotkeyText((Keys)s.HotkeyKeys),
                "autoClip", MiniJson.O("enabled", s.AutoClip, "lol", Events.State.LolConnected, "gsi", Events.State.GsiListening,
                                       "lastEvent", Events.State.LastEvent, "clipsToday", Events.State.ClipsToday));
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

        void OpenForm(string page, AppSettings pending, Rectangle bounds, FormWindowState state)
        {
            _form = new MainForm(this, page, pending);
            if (!bounds.IsEmpty) { _form.StartPosition = FormStartPosition.Manual; _form.Bounds = bounds; }
            _form.FormClosed += (s, e) =>
            {
                if (_form != null && _form.RebuildRequested) return;
                _form = null;
                GC.Collect();
                GC.WaitForPendingFinalizers();
                try { Native.EmptyWorkingSet(Process.GetCurrentProcess().Handle); } catch { }
            };
            _form.Show();
            if (state == FormWindowState.Maximized) _form.WindowState = state;
            _form.Activate();
        }

        /// <summary>테마 변경 시: 같은 페이지·위치·편집 중인 값으로 창을 다시 만든다</summary>
        public void RebuildForm(MainForm old, string page, AppSettings pending, bool resize = false)
        {
            var b = old.WindowState == FormWindowState.Normal ? old.Bounds : old.RestoreBounds;
            if (resize) b = Rectangle.Empty;   // 배율이 바뀌면 새 크기로 화면 가운데에
            var st = old.WindowState;
            bool hidden = old.NoActivate;
            old.RebuildRequested = true;
            old.Close();
            old.Dispose();
            if (hidden) { OpenFormAt(page, b, true); return; }   // 개발용 숨은 창 (배율 시험)
            OpenForm(page, pending, b, st);
        }

        // ─────────────────────────────────────────────
        public string StatusLine()
        {
            var st = Engine.State;
            if (!Engine.Running) return "일시정지됨";
            if (st == EngineState.Buffering)
                return $"버퍼링 중 · {Engine.Buffer.BufferedSeconds:0}/{Settings.ReplaySeconds}초 · {Engine.Buffer.TotalBytes / 1048576.0:0}MB";
            return Engine.StatusText;
        }

        void RefreshMenu()
        {
            _miStatus.Text = "● " + FirstLine(StatusLine());
            _miSave.Text = "리플레이 저장  (" + HotkeyWindow.HotkeyText((Keys)Settings.HotkeyKeys) + ")";
            _miShort.Text = $"최근 {Settings.ShortSeconds}초만 저장  (" + HotkeyWindow.HotkeyText((Keys)Settings.HotkeyShortKeys) + ")";
            _miSave.Enabled = _miShort.Enabled = Engine.Buffer.TotalBytes > 0;
            _miToggle.Text = (Engine.Running ? "버퍼 일시정지" : "버퍼 시작") + "  (" + HotkeyWindow.HotkeyText((Keys)Settings.HotkeyToggleKeys) + ")";
        }

        public static string FirstLine(string s)
        {
            int i = s.IndexOf('\n');
            return i >= 0 ? s.Substring(0, i) : s;
        }

        void UpdateTooltip()
        {
            string t = "ReNow · " + FirstLine(StatusLine());
            _tray.Text = t.Length > 63 ? t.Substring(0, 62) + "…" : t;
        }

        void UpdateIcon()
        {
            if (_exiting) return;
            var st = Engine.Running ? Engine.State : EngineState.Stopped;
            if (st != _iconState)
            {
                _iconState = st;
                Color c;
                switch (st)
                {
                    case EngineState.Buffering: c = Color.FromArgb(255, 70, 85); break;
                    case EngineState.Starting: c = Color.FromArgb(255, 180, 60); break;
                    case EngineState.Waiting: c = Color.FromArgb(255, 180, 60); break;
                    case EngineState.Error: c = Color.FromArgb(160, 40, 40); break;
                    default: c = Color.FromArgb(140, 140, 145); break;
                }
                var old = _icon;
                _icon = MakeIcon(c, st == EngineState.Error);
                _tray.Icon = _icon;
                if (old != null) DestroyIcon(old);
            }
            UpdateTooltip();
        }

        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);
        static void DestroyIcon(Icon i) { try { DestroyIcon(i.Handle); i.Dispose(); } catch { } }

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
        protected override void ExitThreadCore()
        {
            _exiting = true;   // 엔진 종료 시 올라오는 상태 이벤트가 해제된 트레이 아이콘을 건드리지 않도록
            try { _form?.Close(); } catch { }
            _timer.Stop();
            _showWait.Unregister(null);
            try { _panel?.Close(); } catch { }
            _hkSave.Dispose(); _hkShort.Dispose(); _hkToggle.Dispose(); _hkPanel.Dispose();
            Events.Dispose();
            Api.Dispose();
            Engine.Dispose();
            ResourceLimits.Shutdown();
            try { _toast?.Dispose(); _indicator?.Dispose(); } catch { }
            _tray.Visible = false;
            _tray.Dispose();
            base.ExitThreadCore();
        }
    }
}
