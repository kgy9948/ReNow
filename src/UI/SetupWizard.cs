using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ReplayLite.UI
{
    /// <summary>
    /// 처음 설정 (첫 실행 마법사). 처음 켤 때(설정 파일이 없을 때)만 뜨고, 업데이트 뒤에는 뜨지 않는다.
    ///   모양 → 시작 → 저장 폴더 · FFmpeg → 캡처 · 화질 · 소리 → 버퍼 · 단축키 → 알림 · 연동 → 실험실 → 준비 완료
    /// 값은 설정 사본(_s)에 모았다가 [시작하기]에서 한 번에 적용한다 (아무것도 안 고르면 지금 기본값 그대로).
    /// 바로 적용되는 것: 언어 · 테마 · 창 크기 (보이는 모양), 실험실 시스템 튜닝 (원래의 경고 창을 거쳐서).
    /// 단계마다 [건너뛰기] (그 단계는 열 때 값 그대로), [모두 건너뛰기]. X 로 닫아도 '본 것' 으로 치고 다시 뜨지 않는다.
    /// 트레이 메뉴 › 처음 설정… · 창 › 일반 › 처음 설정 다시 로 언제든 다시 열 수 있다.
    /// 키보드: Enter = 다음 · Alt+← / Alt+→ = 이전 / 다음 · Tab 으로 항목 이동.
    /// </summary>
    public sealed class SetupWizard : ThemedForm
    {
        public static readonly string[] Steps = { "모양", "시작 방식", "저장 폴더 · FFmpeg", "캡처 · 화질 · 소리", "버퍼 · 단축키", "알림 · 연동", "실험실", "준비 완료" };
        const int StepLook = 0, StepStart = 1, StepSave = 2, StepCapture = 3, StepBuffer = 4, StepLink = 5, StepLabs = 6;

        readonly TrayApp _app;
        readonly AppSettings _s;
        /// <summary>마법사를 열 때의 값: 단계 [건너뛰기] 는 그 단계 값을 이것으로 되돌린다</summary>
        readonly AppSettings _orig;
        int _step;
        bool _finished, _restarting, _downloading;
        readonly FlowLayoutPanel _body;
        readonly Label _stepNo, _title;
        readonly TProgress _bar;
        readonly TButton _back, _next, _skip, _skipAll;
        Label _warn;
        /// <summary>개발용 스크린샷: 화면 밖에 띄움</summary>
        public bool NoActivate;
        protected override bool ShowWithoutActivation => NoActivate;

        public SetupWizard(TrayApp app, AppSettings s = null, int step = 0, AppSettings orig = null)
        {
            _app = app;
            _s = s ?? app.Settings.Clone();
            if (_s.Origin == null) _s.Origin = app.Settings.Clone();
            _orig = orig ?? _s.Clone();
            _step = Math.Max(0, Math.Min(Steps.Length - 1, step));
            T.DpiScale = T.FormScale(this);
            var t = T.Cur;
            Text = "Rewynd 처음 설정";
            ShowMinMax = false;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            var wa = Screen.PrimaryScreen.WorkingArea;
            ClientSize = new Size(Math.Min(T.Dpi(760), wa.Width - 40), Math.Min(T.Dpi(660), wa.Height - 40));
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            // ── 머리: n / 8 단계 · 제목 · 진행 막대 ──
            var head = new Panel { Dock = DockStyle.Top, Height = T.Dpi(96), BackColor = t.Window, Padding = new Padding(T.Dpi(28), T.Dpi(14), T.Dpi(28), 0) };
            _stepNo = new Label { AutoSize = true, Font = t.Small, ForeColor = t.SubText, BackColor = Color.Transparent, Location = new Point(T.Dpi(28), T.Dpi(12)) };
            _title = new Label { AutoSize = true, Font = t.Header, ForeColor = t.Text, BackColor = Color.Transparent, Location = new Point(T.Dpi(28), T.Dpi(32)) };
            _bar = new TProgress(100) { Location = new Point(T.Dpi(28), T.Dpi(78)) };
            head.Controls.AddRange(new Control[] { _stepNo, _title, _bar });
            head.Resize += (o, e) => _bar.Width = head.Width - T.Dpi(56);

            // ── 바닥: 모두 건너뛰기 · (이전 · 건너뛰기 · 다음) ──
            var foot = new Panel { Dock = DockStyle.Bottom, Height = T.Dpi(64), BackColor = t.Chrome == Chrome.XP ? t.Surface : Theme.Mix(t.Window, t.Surface, 0.5f) };
            _skipAll = new TButton("모두 건너뛰기", BtnKind.Ghost);
            _back = new TButton("이전", BtnKind.Normal);
            _skip = new TButton("건너뛰기", BtnKind.Ghost);
            _next = new TButton("다음", BtnKind.Primary);
            foot.Controls.AddRange(new Control[] { _skipAll, _back, _skip, _next });
            KeyNav.EnableAll(foot);
            foot.Resize += (o, e) => LayoutFoot(foot);
            _skipAll.Click += (o, e) => SkipAll();
            _back.Click += (o, e) => Go(_step - 1);
            _skip.Click += (o, e) => SkipStep();
            _next.Click += (o, e) => Next();

            _body = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true,
                Padding = new Padding(T.Dpi(28), T.Dpi(10), T.Dpi(28), T.Dpi(10)), BackColor = t.Window
            };
            Controls.Add(_body);
            Controls.Add(foot);
            Controls.Add(head);
            Shown += (o, e) => { Build(); LayoutFoot(foot); };
            FormClosing += OnClosingAsk;
        }

        int BodyW => _body.ClientSize.Width - _body.Padding.Horizontal - T.Dpi(6);

        void LayoutFoot(Panel foot)
        {
            int pad = T.Dpi(28), y = (foot.Height - _next.Height) / 2;
            _next.Location = new Point(foot.Width - pad - _next.Width, y);
            var right = _next.Left;
            if (_skip.Visible) { _skip.Location = new Point(right - T.Dpi(8) - _skip.Width, y); right = _skip.Left; }
            _back.Location = new Point(right - T.Dpi(8) - _back.Width, y);
            _skipAll.Location = new Point(pad, (foot.Height - _skipAll.Height) / 2);
        }

        // ── 키보드: Enter = 다음 · Alt+← / Alt+→ (단축키 칸에서는 키 입력을 그대로 받음) ──
        [DllImport("user32.dll")] static extern IntPtr GetFocus();

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            var h = GetFocus();
            var focused = h == IntPtr.Zero ? null : Control.FromHandle(h);
            if (!(focused is HotkeyBox) && !_downloading)
            {
                if (keyData == Keys.Enter && !(focused is TButton) && _next.Enabled) { Next(); return true; }
                if (keyData == (Keys.Alt | Keys.Right) && _next.Enabled) { Next(); return true; }
                if (keyData == (Keys.Alt | Keys.Left) && _step > 0) { Go(_step - 1); return true; }
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        // ═════════════════════════════════════════════════════════
        void Go(int step)
        {
            if (step < 0 || step >= Steps.Length) return;
            _step = step;
            Build();
        }

        void Next()
        {
            if (!Validate(_step)) return;
            if (_step == Steps.Length - 1) { Finish(); return; }
            Go(_step + 1);
        }

        /// <summary>언어 · 테마 · 배율을 바꾸면 새 창으로 같은 단계를 다시 그린다</summary>
        void Restart()
        {
            _restarting = true;
            var w = new SetupWizard(_app, _s, _step, _orig) { StartPosition = FormStartPosition.Manual };
            w.Location = new Point(Left + (Width - w.Width) / 2, Top + (Height - w.Height) / 2);
            _app.TrackWizard(w);
            w.Show();
            Close();
        }

        void Build()
        {
            _body.SuspendLayout();
            foreach (Control c in _body.Controls.Cast<Control>().ToArray()) c.Dispose();
            _body.Controls.Clear();
            _warn = null;
            bool last = _step == Steps.Length - 1;
            _stepNo.Text = I18n.T($"{_step + 1} / {Steps.Length} 단계");
            _title.Text = Steps[_step];
            _bar.Value = (_step + 1) / (double)Steps.Length;
            _back.Visible = _step > 0;
            _next.Text = last ? "시작하기" : "다음";
            _next.Fit();
            _skip.Visible = _skipAll.Visible = !last;
            switch (_step)
            {
                case StepLook: BuildLook(); break;
                case StepStart: BuildStart(); break;
                case StepSave: BuildSave(); break;
                case StepCapture: BuildCapture(); break;
                case StepBuffer: BuildBuffer(); break;
                case StepLink: BuildLink(); break;
                case StepLabs: BuildLabs(); break;
                default: BuildSummary(); break;
            }
            KeyNav.EnableAll(_body);
            _body.ResumeLayout(true);
            if (_next.Parent != null) LayoutFoot((Panel)_next.Parent);
            _next.Focus();
        }

        // ── 도우미 ──
        Label Para(string s, bool sub = false)
        {
            var l = L.Text(s, sub, 1000);
            l.MaximumSize = new Size(BodyW, 0);
            l.Margin = new Padding(0, T.Dpi(2), 0, T.Dpi(8));
            _body.Controls.Add(l);
            return l;
        }

        TCard Card(string title, string sub = null)
        {
            var c = new TCard(title, sub);
            c.SetWidth(BodyW);
            _body.Controls.Add(c);
            return c;
        }

        static void Row(TCard c, string label, Control ctl)
        {
            var l = new Label { Text = label, AutoSize = true, ForeColor = T.Cur.Text, BackColor = Color.Transparent, Font = T.Cur.Font, Margin = new Padding(0, T.Dpi(8), T.Dpi(8), T.Dpi(6)), MaximumSize = new Size(T.Dpi(146), 0) };
            ctl.Margin = new Padding(ctl.Margin.Left, T.Dpi(3), ctl.Margin.Right, T.Dpi(6));
            c.Body.Controls.Add(l);
            c.Body.Controls.Add(ctl);
        }

        static void Span(TCard c, Control ctl)
        {
            c.Body.Controls.Add(ctl);
            c.Body.SetColumnSpan(ctl, 2);
        }

        Label Warn(TCard c)
        {
            _warn = L.Color_("", T.Cur.Warn);
            _warn.MaximumSize = new Size(BodyW - T.Dpi(40), 0);
            _warn.Visible = false;
            Span(c, _warn);
            return _warn;
        }

        void ShowWarn(string s) { if (_warn == null) return; _warn.Text = s; _warn.Visible = !string.IsNullOrEmpty(s); }

        TCombo Combo(int width, int sel, Action<int> set, params object[] items)
        {
            var cb = new TCombo(width, items) { SelectedIndex = sel };
            cb.SelectedIndexChanged += (o, e) => { if (cb.SelectedIndex >= 0) set(cb.SelectedIndex); };
            return cb;
        }

        static TCheck NewSwitch(string text, bool value, Action<bool> set)
        {
            var c = new TCheck(text) { Checked = value };
            c.CheckedChanged += (o, e) => set(c.Checked);
            return c;
        }

        /// <summary>스위치 + 아래 한 줄 설명</summary>
        Control Switch2(string text, string sub, bool value, Action<bool> set)
        {
            var d = L.Text(sub, true, 600);
            d.MaximumSize = new Size(BodyW - T.Dpi(220), 0);
            d.Margin = new Padding(T.Dpi(28), 0, 0, T.Dpi(6));
            return L.Stack(NewSwitch(text, value, set), d);
        }

        static string LenText(int v) => v < 60 ? v + "초" : v % 60 == 0 ? (v / 60) + "분" : $"{v / 60}분 {v % 60}초";

        // ═════════════════════════════════════════════════════════
        //  1. 모양: 언어 · 테마 (다크 / 라이트 / 자동) · 창 크기
        // ═════════════════════════════════════════════════════════
        static readonly string Dark = "심플 다크", Light = "심플 라이트";

        void BuildLook()
        {
            Para("게임을 하다가 단축키를 누르면 방금 지나간 장면을 바로 저장하는 리플레이 녹화기입니다. 몇 단계만 정하면 바로 쓸 수 있고, 아무것도 바꾸지 않고 넘어가면 기본값 그대로 시작합니다. 모든 설정은 나중에 창에서 언제든 바꿀 수 있습니다.");
            var c = Card("언어 · 테마");
            string[] langs = { "auto", "ko", "en" };
            Row(c, "언어 · Language", Combo(240, Math.Max(0, Array.IndexOf(langs, _s.Language ?? "auto")), v =>
            {
                if (langs[v] == (_s.Language ?? "auto")) return;
                _s.Language = langs[v]; I18n.Init(langs[v]);
                BeginInvoke((Action)Restart);
            }, "자동 (Windows 언어)", "한국어", "English"));

            // 테마: 심플 다크 · 심플 라이트 · 자동(Windows 밝은/어두운 모드) — 다른 테마를 쓰고 있으면 '지금 테마 그대로' 도
            string cur = Theme.Canon(_app.Settings.Theme);
            bool follow = _app.Settings.ThemeFollowSystem;
            bool simple = cur == Dark || cur == Light;
            int sel = simple ? (follow ? 2 : cur == Dark ? 0 : 1) : 3;
            var items = new List<string> { "다크", "라이트", "자동" };
            if (!simple) items.Add("지금 테마 그대로");
            var seg = new TSegment(items.ToArray()) { SelectedIndex = sel };
            seg.SelectedIndexChanged += (o, e) =>
            {
                int v = seg.SelectedIndex;
                if (v == sel || v < 0 || v > 2) return;
                string name = v == 1 ? Light : Dark;
                _app.SetThemeMode(name, v == 2);
                _s.Theme = name; _s.ThemeFollowSystem = v == 2;
                BeginInvoke((Action)Restart);
            };
            Row(c, "테마", L.Stack(seg, L.Text(simple ? "자동은 Windows 의 밝은/어두운 모드를 따라 바뀝니다. 누르면 바로 바뀝니다." :
                I18n.T("지금 테마: ") + I18n.T(cur) + I18n.T(" · 다른 테마는 창 › 테마 에서 고릅니다."), true)));

            int pct = _s.UiScalePercent <= 0 ? 100 : _s.UiScalePercent;
            int si = Array.IndexOf(T.UiScales, pct); if (si < 0) si = Array.IndexOf(T.UiScales, 100);
            Row(c, "창 크기", L.Stack(
                Combo(240, si, v =>
                {
                    int p = T.UiScales[v];
                    if (p == (_s.UiScalePercent <= 0 ? 100 : _s.UiScalePercent)) return;
                    _s.UiScalePercent = p;
                    _app.SetUiScale(p);
                    BeginInvoke((Action)Restart);
                }, T.UiScales.Select(p => (object)(p == 100 ? "100% (기본)" : p + "%")).ToArray()),
                L.Text("글자가 작게 보이면 키우세요. 바로 바뀝니다.", true)));
            var how = Card("이렇게 동작합니다");
            Span(how, L.Text("① 트레이(작업 표시줄 오른쪽)에서 조용히 최근 장면을 메모리에 담아 둡니다 (디스크에 쓰지 않음).\n② 단축키를 누르면 그 장면을 영상 파일로 저장합니다.\n③ 창을 닫아도 계속 동작합니다. 완전히 끄려면 트레이 아이콘 › 종료.", false, 640));
            Span(how, L.Text("키보드: Enter = 다음 · Alt + ← / → = 이전 / 다음 · Tab = 항목 이동", true, 640));
        }

        // ═════════════════════════════════════════════════════════
        //  2. 시작: Windows 시작 시 · 시작할 때 · 버퍼 · 업데이트 확인
        // ═════════════════════════════════════════════════════════
        void BuildStart()
        {
            Para("Rewynd 를 언제 켤지 정합니다. 게임할 때마다 따로 켜지 않으려면 Windows 시작 시 자동 실행을 고르세요.", true);
            var a = Card("Windows 시작 시");
            Row(a, "자동 실행", Combo(380, Math.Max(0, Array.IndexOf(StartupManager.Modes, _s.StartupMode ?? "off")), v => _s.StartupMode = StartupManager.Modes[v],
                StartupManager.Modes.Select(m => (object)StartupManager.Label(m)).ToArray()));
            Row(a, "시작할 때", Combo(380, Math.Max(0, Array.IndexOf(StartupManager.Views, _s.StartupView ?? "notify")), v => _s.StartupView = StartupManager.Views[v],
                StartupManager.Views.Select(m => (object)StartupManager.ViewLabel(m)).ToArray()));
            Span(a, L.Text("관리자 권한으로 실행된 게임에서 단축키 · 캡처가 안 되면 '관리자 권한으로 실행 · 서비스처럼'을 고르세요 (시작하기를 누를 때 한 번만 확인 창).", true, 640));

            var b = Card("켜질 때");
            Row(b, "버퍼", NewSwitch("Rewynd 가 켜지면 바로 리플레이 버퍼 시작", _s.AutoStartBuffer, v => _s.AutoStartBuffer = v));
            Row(b, "업데이트", NewSwitch("시작할 때 새 버전 확인 (하루 한 번)", !_s.NoAutoUpdateCheck, v => _s.NoAutoUpdateCheck = !v));
            Span(b, L.Text("창을 닫아도 트레이(작업 표시줄 오른쪽)에서 계속 동작합니다.", true, 640));
        }

        // ═════════════════════════════════════════════════════════
        //  3. 저장 폴더 · 저장 공간 · FFmpeg
        // ═════════════════════════════════════════════════════════
        static readonly int[] StorageGB = { 0, 20, 50, 100, 200, 500 };

        void BuildSave()
        {
            Para("저장한 리플레이 영상이 들어갈 폴더와, 캡처 · 인코딩에 쓰는 FFmpeg 를 정합니다. 게임 한 판에 수백 MB 가 쌓일 수 있으니 여유 있는 드라이브를 고르세요.", true);
            var c = Card("저장 폴더");
            var input = new TInput(Math.Max(240, (int)((BodyW - T.Dpi(300)) / T.DpiScale))) { Text = string.IsNullOrWhiteSpace(_s.SaveDirectory) ? Brand.VideosDir() : _s.SaveDirectory };
            var browse = new TButton("찾아보기", BtnKind.Normal);
            var space = L.Text("", true);
            void Update()
            {
                _s.SaveDirectory = input.Text.Trim().Trim('"');
                space.Text = FreeText(_s.SaveDirectory);
                ShowWarn(null);
            }
            input.Box.TextChanged += (o, e) => Update();
            browse.Click += (o, e) =>
            {
                using (var d = new FolderBrowserDialog { Description = I18n.T("리플레이를 저장할 폴더"), ShowNewFolderButton = true })
                {
                    try { if (Directory.Exists(Full(input.Text))) d.SelectedPath = Full(input.Text); } catch { }
                    if (d.ShowDialog(this) == DialogResult.OK) input.Text = d.SelectedPath;
                }
            };
            var reset = new TButton("기본 위치로 (동영상\\Rewynd)", BtnKind.Ghost, "");
            reset.Click += (o, e) => input.Text = Brand.VideosDir();
            Row(c, "폴더", L.Stack(L.Row(input, browse), space, reset));
            int gi = Array.IndexOf(StorageGB, _s.StorageMaxGB);
            var gbItems = StorageGB.Select(g => (object)(g == 0 ? I18n.T("끔 (지우지 않음)") : I18n.T("최대 ") + g + " GB")).ToList();
            if (gi < 0) { gbItems.Add(I18n.T("최대 ") + _s.StorageMaxGB + " GB"); gi = gbItems.Count - 1; }
            Row(c, "저장 공간 관리", L.Stack(
                Combo(240, gi, v => { if (v < StorageGB.Length) _s.StorageMaxGB = StorageGB[v]; }, gbItems.ToArray()),
                L.Text("넘으면 오래된 클립부터 휴지통으로 옮깁니다 (Rewynd 가 저장한 파일만 · 녹화 파일은 남김). 보관 기간은 창 › 저장 · 단축키 에서.", true, 520)));
            Warn(c);
            Update();
            BuildFfmpeg();
        }

        static string Full(string p) => Path.GetFullPath(Environment.ExpandEnvironmentVariables(p ?? ""));

        static string FreeText(string dir)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(dir)) return "";
                var root = Path.GetPathRoot(Full(dir));
                var di = new DriveInfo(root);
                if (!di.IsReady) return I18n.T("드라이브를 사용할 수 없습니다: ") + root;
                double gb = di.AvailableFreeSpace / 1073741824.0;
                return I18n.T("남은 공간: ") + (gb >= 100 ? gb.ToString("0") : gb.ToString("0.0")) + " GB (" + root.TrimEnd('\\') + ")";
            }
            catch { return ""; }
        }

        bool CheckFolder()
        {
            string dir = (_s.SaveDirectory ?? "").Trim();
            if (dir.Length == 0) { ShowWarn(I18n.T("폴더를 정해 주세요.")); return false; }
            try
            {
                string full = Full(dir);
                if (!Path.IsPathRooted(full)) throw new IOException(I18n.T("전체 경로를 적어 주세요 (예: D:\\Videos\\Rewynd)."));
                Directory.CreateDirectory(full);
                string probe = Path.Combine(full, ".renow_write_test");
                File.WriteAllText(probe, "");
                File.Delete(probe);
                return true;
            }
            catch (Exception ex) { ShowWarn(I18n.T("이 폴더에 저장할 수 없습니다: ") + ex.Message); return false; }
        }

        TButton _dlBtn;
        TProgress _dlBar;
        Label _ffState;

        void BuildFfmpeg()
        {
            var c = Card("FFmpeg (캡처 · 인코딩 엔진)");
            _ffState = L.Text("", false, 640);
            _ffState.MaximumSize = new Size(BodyW - T.Dpi(200), 0);
            Row(c, "상태", _ffState);
            _dlBtn = new TButton("자동 다운로드 (약 200MB)", BtnKind.Primary, "");
            _dlBar = new TProgress(360) { Visible = false, Margin = new Padding(0, T.Dpi(6), 0, T.Dpi(4)) };
            var browse = new TButton("ffmpeg.exe 직접 고르기", BtnKind.Normal);
            browse.Click += (o, e) =>
            {
                using (var d = new OpenFileDialog { Filter = "ffmpeg.exe|ffmpeg.exe|" + I18n.T("실행 파일") + "|*.exe", Title = I18n.T("ffmpeg.exe 선택") })
                    if (d.ShowDialog(this) == DialogResult.OK) { _s.FfmpegPath = d.FileName; UpdateFf(); }
            };
            _dlBtn.Click += async (o, e) =>
            {
                _downloading = true;
                _dlBtn.Enabled = browse.Enabled = _next.Enabled = _back.Enabled = _skip.Enabled = _skipAll.Enabled = false;
                _dlBar.Visible = true; _dlBar.Value = 0;
                try
                {
                    var prog = new Progress<int>(p => { if (IsDisposed) return; _dlBar.Value = p / 100.0; _ffState.Text = I18n.T("다운로드 중… ") + p + "%"; });
                    string exe = await FfmpegDownloader.DownloadAsync(prog);
                    if (IsDisposed) return;
                    _s.FfmpegPath = exe;
                    UpdateFf();
                }
                catch (Exception ex) { if (!IsDisposed) { _ffState.Text = I18n.T("다운로드 실패: ") + ex.Message; _ffState.ForeColor = T.Cur.Danger; } }
                finally
                {
                    _downloading = false;
                    if (!IsDisposed) { _dlBtn.Enabled = browse.Enabled = _next.Enabled = _back.Enabled = _skip.Enabled = _skipAll.Enabled = true; _dlBar.Visible = false; }
                }
            };
            Row(c, "", L.Stack(L.Row(_dlBtn, browse), _dlBar));
            Span(c, L.Text("FFmpeg 8.1 이상이 필요합니다. 받는 곳: github.com/BtbN/FFmpeg-Builds (GPL 빌드) → %LOCALAPPDATA%\\Rewynd\\ffmpeg. TapDeck 의 미니 모니터도 이 FFmpeg 를 같이 씁니다.", true, 640));
            UpdateFf();
        }

        void UpdateFf()
        {
            if (_ffState == null || _ffState.IsDisposed) return;
            string ff = ReplayEngine.FindFfmpeg(_s);
            _ffState.Text = ff == null ? I18n.T("FFmpeg 를 찾지 못했습니다. 아래에서 받거나 고르세요.") : I18n.T("준비됨: ") + ff;
            _ffState.ForeColor = ff == null ? T.Cur.Warn : T.Cur.Good;
            _dlBtn.Text = I18n.T(ff == null ? "자동 다운로드 (약 200MB)" : "다시 받기 (약 200MB)");
            _dlBtn.Kind = ff == null ? BtnKind.Primary : BtnKind.Normal;
            _dlBtn.Font = ff == null ? T.Cur.Bold : T.Cur.Font;
            _dlBtn.Fit();
            _dlBtn.Invalidate();
        }

        // ═════════════════════════════════════════════════════════
        //  4. 캡처 대상 · 화질 · 소리 (마이크 · 푸시 투 토크)
        // ═════════════════════════════════════════════════════════
        void BuildCapture()
        {
            var c = Card("캡처 대상");
            var mons = WindowEnumerator.GetMonitors();
            bool auto = _s.Target == TargetKind.AutoGame;
            var rMon = new TCheck("모니터 전체", true, "wiztarget") { Checked = _s.Target == TargetKind.Monitor };
            var rAuto = new TCheck("게임 자동 감지 — 실행 중인 게임을 찾아 그 창을 녹화", true, "wiztarget") { Checked = auto };
            int mi = Math.Max(0, mons.FindIndex(m => m.Index == _s.MonitorIndex));
            var monCb = Combo(320, mi, v => _s.MonitorIndex = mons[v].Index, mons.Select(m => (object)m.ToString()).ToArray());
            monCb.Enabled = !auto && mons.Count > 0;
            rMon.CheckedChanged += (o, e) => { if (rMon.Checked) { _s.Target = TargetKind.Monitor; monCb.Enabled = mons.Count > 0; } };
            rAuto.CheckedChanged += (o, e) => { if (rAuto.Checked) { _s.Target = TargetKind.AutoGame; monCb.Enabled = false; } };
            if (_s.Target == TargetKind.Window || _s.Target == TargetKind.Device)
                Span(c, L.Text(_s.Target == TargetKind.Window ? "지금은 '특정 창'으로 정해져 있습니다. 하나를 고르면 바뀝니다." : "지금은 '캡처보드 · 웹캠'으로 정해져 있습니다. 하나를 고르면 바뀝니다.", true));
            Span(c, L.Stack(rMon, rAuto));
            Row(c, "모니터", monCb);
            Span(c, L.Text("특정 창 · 캡처보드 · 웹캠은 창 › 캡처 에서 고릅니다.", true, 640));

            var q = Card("화질");
            var seg = new TSegment("필수", "권장", "상향");
            // '사용자 지정' 이면 아무것도 고르지 않은 채로 둠 (고를 때만 바뀜)
            seg.SelectedIndex = _s.BitPreset == BitratePreset.Custom ? -1 : (int)_s.BitPreset;
            var hint = L.Text(_s.BitPreset == BitratePreset.Custom ? I18n.T("지금은 사용자 지정 화질입니다. 고르면 바뀝니다.") : Encoders.PresetHints[(int)_s.BitPreset], true, 600);
            hint.MaximumSize = new Size(BodyW - T.Dpi(200), 0);
            seg.SelectedIndexChanged += (o, e) => { if (seg.SelectedIndex < 0) return; _s.BitPreset = (BitratePreset)seg.SelectedIndex; hint.Text = I18n.T(Encoders.PresetHints[seg.SelectedIndex]); };
            Row(q, "화질", L.Stack(seg, hint));

            var a = Card("소리");
            Row(a, "시스템 소리", NewSwitch("게임 · PC 소리 녹음", _s.DesktopAudio, v => _s.DesktopAudio = v));
            TCombo ptt = null;
            Row(a, "마이크", NewSwitch("내 목소리(기본 마이크)도 함께 녹음", _s.Microphone, v => { _s.Microphone = v; if (ptt != null) ptt.Enabled = v; }));
            ptt = Combo(380, Math.Max(0, Math.Min(2, _s.PttMode)), v => _s.PttMode = v,
                "끔 (늘 녹음)", "누르는 동안만 녹음 (푸시 투 토크)", "누르는 동안 음소거 (푸시 투 뮤트)");
            ptt.Enabled = _s.Microphone;
            Row(a, "푸시 투 토크", L.Stack(ptt, L.Text(I18n.T("키: ") + HotkeyWindow.HotkeyText((Keys)_s.PttKeys) + I18n.T(" · 키와 앱별 소리는 창 › 오디오 에서 바꿉니다."), true, 520)));
        }

        // ═════════════════════════════════════════════════════════
        //  5. 버퍼 길이 · 녹화 방식 · 저장 / 스크린샷 단축키
        // ═════════════════════════════════════════════════════════
        void BuildBuffer()
        {
            Para("게임 중에 누를 단축키와, 누를 때 몇 초를 거슬러 저장할지 정합니다.", true);
            var c = Card("단축키");
            HotkeyBox Box(int keys, Action<int> set)
            {
                var hb = new HotkeyBox();
                hb.Keys = (Keys)keys;
                hb.Enter += (o, e) => _app.SuspendHotkey();
                hb.Leave += (o, e) => _app.ResumeHotkey();
                hb.TextChanged += (o, e) => { if ((int)hb.Keys != keys) { keys = (int)hb.Keys; set(keys); ShowWarn(null); } };
                return hb;
            }
            Row(c, "리플레이 저장", L.Stack(new TInput(240, Box(_s.HotkeyKeys, v => _s.HotkeyKeys = v)),
                L.Text("칸을 누른 뒤 원하는 키 조합을 누르세요 (예: Ctrl + Alt + F10). Backspace = 지우기.", true)));
            Row(c, "스크린샷", L.Stack(new TInput(240, Box(_s.HotkeyShotKeys, v => _s.HotkeyShotKeys = v)),
                L.Text("지금 녹화되는 화면을 그림(PNG)으로 저장합니다. 지우면 단축키를 쓰지 않습니다.", true)));
            Warn(c);

            var q = Card("리플레이 길이");
            var lenSl = new TSlider(5, 300, Math.Min(420, (int)((BodyW - T.Dpi(220)) / T.DpiScale))) { Format = LenText };
            lenSl.Value = Math.Max(5, Math.Min(300, _s.ReplaySeconds));
            var memo = L.Text("", true);
            void Memo() => memo.Text = I18n.T("저장할 때 최근 ") + I18n.T(LenText(lenSl.Value)) + I18n.T(" · 버퍼 메모리 약 ") + Math.Max(10, (int)(lenSl.Value * 1.6)) + " MB" + I18n.T(" (권장 화질 기준)");
            lenSl.ValueChanged += (o, e) => { _s.ReplaySeconds = lenSl.Value; Memo(); };
            var quick = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, BackColor = Color.Transparent, Margin = Padding.Empty };
            foreach (int v in new[] { 15, 30, 60, 120, 180, 300 })
            {
                var b = new TButton(LenText(v), BtnKind.Ghost, "") { Margin = new Padding(0, 0, T.Dpi(4), T.Dpi(4)) };
                b.Click += (o, e) => lenSl.Value = v;
                quick.Controls.Add(b);
            }
            Row(q, "길이", L.Stack(lenSl, quick, memo));
            Memo();
            var mode = Card("녹화 방식");
            var keep = new TCheck("버퍼 유지 (OBS 방식) — 저장해도 계속 이어서 담음", true, "wizmode") { Checked = !_s.CutAfterSave };
            var cut = new TCheck("저장 후 새로 시작 (NVIDIA · ReLive 방식) — 저장한 곳 뒤부터 다시 담음", true, "wizmode") { Checked = _s.CutAfterSave };
            keep.CheckedChanged += (o, e) => { if (keep.Checked) _s.ReplayMode = "keep"; };
            cut.CheckedChanged += (o, e) => { if (cut.Checked) _s.ReplayMode = "cut"; };
            Span(mode, L.Stack(keep, cut));
        }

        // ═════════════════════════════════════════════════════════
        //  6. 알림 · 오버레이 · 연동 (DeckNow 로컬 API)
        // ═════════════════════════════════════════════════════════
        void BuildLink()
        {
            var n = Card("저장 알림");
            Row(n, "화면 알림", NewSwitch("저장하면 게임 화면 위에 작은 알림 표시", _s.Overlay, v => _s.Overlay = v));
            Row(n, "효과음", NewSwitch("저장 시 효과음", _s.SoundOnSave, v => _s.SoundOnSave = v));
            Span(n, L.Text("위치 · 모양 · 표시 시간은 창 › 알림 · 오버레이 에서 바꿉니다.", true, 640));

            var o2 = Card("Rewynd 오버레이");
            Row(o2, "사용", Switch2("Rewynd 오버레이 켜기 (기본 꺼짐)",
                I18n.T("게임 위에 여는 작은 패널: 저장 · 최근 클립 · 녹음 믹서 · 빠른 설정. 단축키: ") + HotkeyWindow.HotkeyText((Keys)_s.PanelKeys),
                _s.Panel, v => _s.Panel = v));

            var c = Card("TapDeck 연동 (로컬 API)");
            Row(c, "API", Switch2("로컬 API 켜기 (TapDeck 연동에 필요)",
                I18n.T("이 PC 안에서만 접속할 수 있습니다. TapDeck 이 태블릿 · 폰으로 중계해 클립을 저장 · 재생합니다. 포트: ") + _s.ApiPort,
                _s.ApiEnabled, v => _s.ApiEnabled = v));
            Span(c, L.Text("디스코드 웹훅 · 포트 · API 키는 창 › 연동 · 공유 에서 바꿉니다.", true, 640));
        }

        // ═════════════════════════════════════════════════════════
        //  7. 실험실: 기본 꺼짐 · 시스템을 건드리는 것은 원래의 경고 창을 그대로 거침
        // ═════════════════════════════════════════════════════════
        void BuildLabs()
        {
            var t = T.Cur;
            var w = L.Color_("⚠ 실험 기능은 불안정하거나 예고 없이 바뀌거나 빠질 수 있습니다. 문제가 생기면 끄세요.", t.Warn, true);
            w.MaximumSize = new Size(BodyW, 0);
            w.Margin = new Padding(0, T.Dpi(2), 0, T.Dpi(6));
            _body.Controls.Add(w);
            Para("모두 기본으로 꺼져 있고, 켜지 않아도 Rewynd 는 그대로 동작합니다. 자세한 조절(기준 크기 · 시간 등)은 창 › 실험실 에서 합니다.", true);

            var a = Card("🧪 실험 기능");
            Span(a, Switch2("🧪 큰 소리 자동 클립 켜기", "녹음 중인 소리가 갑자기 커지면 그 앞뒤를 자동으로 저장합니다.", _s.LabLoudClip, v => _s.LabLoudClip = v));
            Span(a, Switch2("🧪 자리 비움 시 버퍼 멈춤 켜기", "키보드 · 마우스 입력이 한동안 없으면 버퍼를 멈추고, 입력이 오면 다시 켭니다.", _s.LabIdlePause, v => _s.LabIdlePause = v));
            Span(a, Switch2("🧪 슬로 모션 사본 만들기", "저장할 때 마지막 몇 초를 0.5배속으로 늦춘 사본을 하나 더 만듭니다.", _s.LabSlowMo, v => _s.LabSlowMo = v));
            Span(a, Switch2("🧪 저장하면 클립보드에 넣기", "저장한 파일을 바로 클립보드에 넣어 Ctrl+V 로 붙여 넣을 수 있게 합니다.", _s.LabAutoCopy, v => _s.LabAutoCopy = v));

            var sys = Card("🧪 시스템 튜닝 (Windows 값을 바꿈)");
            var sw = L.Color_("켜면 바로 적용됩니다. 먼저 무엇을 바꾸는지 · 생길 수 있는 문제 · 되돌리는 법을 보여 주는 경고 창이 뜨고, 원래 값을 저장해 두었다가 끄면 정확히 되돌립니다. 실험실 › 모두 되돌리기 로 한 번에 되돌릴 수 있습니다.", t.Warn);
            sw.MaximumSize = new Size(BodyW - T.Dpi(40), 0);
            Span(sys, sw);
            Span(sys, LabSwitch(LabTweaks.GpuPref, "🧪 FFmpeg 를 고성능 GPU 로 켜기", "🧪 FFmpeg 를 고성능 GPU 로",
                "GPU 가 둘인 노트북에서 캡처 · 인코딩을 고성능 GPU 에서 하게 합니다.",
                "모니터가 내장 그래픽에 연결된 노트북에서는 화면 캡처가 오히려 느려지거나 검은 화면이 될 수 있습니다 (그러면 끄세요). 전력을 조금 더 씁니다.",
                "이 스위치를 끄거나 실험실 › 모두 되돌리기. 원래 값이 없었으면 값을 지우고, 있었으면 그 값으로 되돌립니다. (Windows 설정 › 디스플레이 › 그래픽에서도 보입니다)",
                v => _s.LabGpuPref = v));
            Span(sys, LabSwitch(LabTweaks.GlobalTimer, "🧪 백그라운드에서도 1ms 타이머 켜기", "🧪 백그라운드에서도 1ms 타이머 (Windows 11)",
                "트레이에 있는 Rewynd · FFmpeg 의 정밀 타이머 요청도 받아 주게 해 프레임 간격 · 소리 끊김을 줄입니다. 관리자 · 다시 시작 필요.",
                "다른 프로그램의 타이머 요청도 모두 받아 주므로 PC 전체의 전력 소모가 늘고 노트북 배터리가 빨리 닳을 수 있습니다. 시스템 전체 설정입니다.",
                "이 스위치를 끄거나 실험실 › 모두 되돌리기 (관리자 확인) 뒤 Windows 를 다시 시작. 원래 값이 없었으면 값을 지웁니다.",
                v => _s.LabGlobalTimer = v));
            Span(sys, LabSwitch(LabTweaks.Mmcss, "🧪 녹음 · 게임 소리 스레드 우선 켜기", "🧪 녹음 · 게임 소리 스레드 우선 (MMCSS)",
                "CPU 를 많이 쓰는 게임에서 녹음 · 게임 소리 끊김을 줄입니다. 관리자 · 다시 시작 필요.",
                "CPU 가 바쁠 때 멀티미디어가 아닌 프로그램(브라우저 · 디스코드 · 백그라운드 작업)이 조금 느려질 수 있습니다. 시스템 전체 설정입니다.",
                "이 스위치를 끄거나 실험실 › 모두 되돌리기 (관리자 확인) 뒤 Windows 를 다시 시작. 원래 값(기본 20)으로 정확히 되돌립니다.",
                v => _s.LabMmcss = v));
        }

        /// <summary>시스템 튜닝 스위치 (창 › 실험실 과 같은 동작): 켤 때 경고 창 → 원래 값 백업 → 바꿈, 끌 때 원래 값으로</summary>
        Control LabSwitch(LabTweaks.Tweak tw, string text, string title, string sub, string risks, string undo, Action<bool> mirror)
        {
            var c = new TCheck(text) { Checked = LabTweaks.IsApplied(tw.Id) };
            string why = tw.Unsupported?.Invoke();
            if (why != null && !c.Checked) { c.Enabled = false; c.Text = I18n.T(text) + " — " + I18n.T(why); }
            bool busy = false;
            c.CheckedChanged += (s, e) =>
            {
                if (busy) return;
                string err;
                if (c.Checked)
                {
                    var vals = tw.Values(_app.Settings);
                    string changes = vals == null ? I18n.T("(FFmpeg 를 찾지 못했습니다)") :
                        string.Join("\n", vals.Select(v => v.Path + "\n    " + LabTweaks.Show(v) + "  →  " + Convert.ToString(v.Value)));
                    string r = I18n.T(risks) + (tw.Reboot ? "\n" + I18n.T("Windows 를 다시 시작해야 적용됩니다. 관리자 권한 확인(UAC)이 한 번 뜹니다.") : "");
                    if (!LabWarn.Ask(this, title, changes, r, undo, tw.Typed ? I18n.T("시스템 변경") : null))
                    {
                        busy = true; c.Checked = false; busy = false;
                        return;
                    }
                    err = LabTweaks.Apply(tw, _app.Settings);
                }
                else err = LabTweaks.Revert(tw.Id);
                bool now = LabTweaks.IsApplied(tw.Id);
                busy = true; c.Checked = now; busy = false;
                mirror(now);
                _app.SyncLabTweaks();
                if (err != null) I18n.Box(this, I18n.T(err), "Rewynd", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                else if (tw.Reboot) I18n.Box(this, I18n.T(now ? "켰습니다. Windows 를 다시 시작하면 적용됩니다." : "원래 값으로 되돌렸습니다. Windows 를 다시 시작하면 적용됩니다."), "Rewynd", MessageBoxButtons.OK, MessageBoxIcon.Information);
            };
            var d = L.Text(sub, true, 600);
            d.MaximumSize = new Size(BodyW - T.Dpi(220), 0);
            d.Margin = new Padding(T.Dpi(28), 0, 0, T.Dpi(6));
            return L.Stack(c, d);
        }

        // ═════════════════════════════════════════════════════════
        //  8. 요약 · 시작하기
        // ═════════════════════════════════════════════════════════
        void BuildSummary()
        {
            Para("아래 내용으로 시작합니다. [시작하기]를 누르면 저장하고" + (_s.AutoStartBuffer ? " 리플레이 버퍼를 켭니다." : " 창을 엽니다."));
            var c = Card("설정 요약");
            string ff = ReplayEngine.FindFfmpeg(_s);
            var mon = WindowEnumerator.GetMonitors().FirstOrDefault(m => m.Index == _s.MonitorIndex);
            void Item(string k, string v, int step, bool bad = false)
            {
                var lv = bad ? L.Color_(v, T.Cur.Warn) : L.Text(v);
                lv.MaximumSize = new Size(BodyW - T.Dpi(320), 0);
                var edit = new TButton("바꾸기", BtnKind.Ghost, "");
                edit.Click += (o, e) => Go(step);
                Row(c, k, L.Row(lv, edit));
            }
            string[] langNames = { "자동 (Windows 언어)", "한국어", "English" };
            int li = Math.Max(0, Array.IndexOf(new[] { "auto", "ko", "en" }, _s.Language ?? "auto"));
            string themeText = _app.Settings.ThemeFollowSystem && (Theme.Canon(_app.Settings.Theme) == Dark || Theme.Canon(_app.Settings.Theme) == Light)
                ? I18n.T("자동") + " (" + T.Cur.Name + ")" : T.Cur.Name;
            Item("모양", I18n.T(langNames[li]) + " · " + I18n.T(themeText), StepLook);
            Item("Windows 시작 시", StartupManager.Label(_s.StartupMode ?? "off") + ((_s.StartupMode ?? "off") == "off" ? "" : " · " + I18n.T(StartupManager.ViewLabel(_s.StartupView))), StepStart);
            Item("저장 폴더", Full(_s.SaveDirectory) + (_s.StorageMaxGB > 0 ? I18n.T(" · 최대 ") + _s.StorageMaxGB + " GB" : ""), StepSave);
            Item("FFmpeg", ff ?? I18n.T("없음 — 녹화하려면 필요합니다"), StepSave, ff == null);
            Item("캡처 대상", _s.Target == TargetKind.AutoGame ? I18n.T("게임 자동 감지") : _s.Target == TargetKind.Window ? I18n.T("특정 창") : _s.Target == TargetKind.Device ? I18n.T("캡처보드 · 웹캠") : (mon?.ToString() ?? I18n.T("주 모니터")), StepCapture);
            Item("화질 · 소리", (_s.BitPreset == BitratePreset.Custom ? I18n.T("사용자 지정") : I18n.T(Encoders.PresetNames[(int)_s.BitPreset])) + (_s.Microphone ? I18n.T(" · 마이크 녹음") + (_s.PttMode == 1 ? I18n.T(" (푸시 투 토크)") : _s.PttMode == 2 ? I18n.T(" (푸시 투 뮤트)") : "") : ""), StepCapture);
            Item("저장 단축키", HotkeyWindow.HotkeyText((Keys)_s.HotkeyKeys) + I18n.T(" · 스크린샷 ") + HotkeyWindow.HotkeyText((Keys)_s.HotkeyShotKeys), StepBuffer, _s.HotkeyKeys == 0);
            Item("리플레이 길이", I18n.T(LenText(_s.ReplaySeconds)) + " · " + I18n.T(_s.CutAfterSave ? "저장 후 새로 시작" : "버퍼 유지"), StepBuffer);
            var link = new List<string>();
            if (_s.Overlay) link.Add(I18n.T("화면 알림"));
            if (_s.Panel) link.Add(I18n.T("Rewynd 오버레이"));
            if (_s.ApiEnabled) link.Add(I18n.T("TapDeck 연동"));
            Item("알림 · 연동", link.Count == 0 ? I18n.T("모두 끔") : string.Join(" · ", link), StepLink);
            int labs = new[] { _s.LabLoudClip, _s.LabIdlePause, _s.LabSlowMo, _s.LabAutoCopy }.Count(x => x) + LabTweaks.AppliedIds.Length;
            Item("실험실", labs == 0 ? I18n.T("모두 꺼짐") : I18n.T($"🧪 {labs}개 켜짐"), StepLabs);
            Span(c, L.Text("모든 설정은 창에서 언제든 바꿀 수 있습니다. 이 마법사는 창 › 일반 › 처음 설정 다시 또는 트레이 아이콘 › 처음 설정… 으로 다시 열 수 있습니다.", true, 640));
        }

        // ═════════════════════════════════════════════════════════
        bool Validate(int step)
        {
            switch (step)
            {
                case StepSave: return CheckFolder();
                case StepBuffer: return CheckHotkeys(true);
            }
            return true;
        }

        bool CheckHotkeys(bool show)
        {
            string err = null;
            var save = (Keys)_s.HotkeyKeys;
            var shot = (Keys)_s.HotkeyShotKeys;
            if (_s.HotkeyKeys == 0) err = "저장 단축키를 정해 주세요.";
            else if (!SafeKey(save) || (_s.HotkeyShotKeys != 0 && !SafeKey(shot)))
                err = "글자 키만 쓰면 게임 입력과 겹칩니다. Ctrl · Alt · Shift 를 함께 누르거나 F 키를 쓰세요.";
            else if (save == shot) err = "저장과 스크린샷 단축키가 같습니다. 다르게 정해 주세요.";
            else
            {
                // 다른 단축키(짧게 저장 · 버퍼 일시정지 · 녹화 · 오버레이)와 겹치는지
                var others = new List<int> { _s.HotkeyShortKeys, _s.HotkeyToggleKeys, _s.HotkeyRecordKeys, _s.HotkeyRecordPauseKeys };
                if (_s.Panel) others.Add(_s.PanelKeys);
                if (others.Contains(_s.HotkeyKeys) || (_s.HotkeyShotKeys != 0 && others.Contains(_s.HotkeyShotKeys)))
                    err = "다른 Rewynd 단축키(짧게 저장 · 버퍼 일시정지 · 녹화 · 오버레이)와 겹칩니다. 다르게 정해 주세요.";
            }
            if (err != null && show) ShowWarn(I18n.T(err));
            return err == null;
        }

        static bool SafeKey(Keys k) => (k & Keys.Modifiers) != 0 || IsFKey(k & Keys.KeyCode);
        static bool IsFKey(Keys k) => k >= Keys.F1 && k <= Keys.F24 || k == Keys.Pause || k == Keys.Scroll || k == Keys.PrintScreen;

        /// <summary>이 단계 건너뛰기: 이 단계에서 바꾼 값을 마법사를 열 때 값으로 되돌리고 다음으로 (바로 적용된 언어 · 테마 · 창 크기 · 시스템 튜닝은 그대로)</summary>
        void SkipStep()
        {
            var o = _orig;
            switch (_step)
            {
                case StepStart:
                    _s.StartupMode = o.StartupMode; _s.StartupView = o.StartupView; _s.AutoStartBuffer = o.AutoStartBuffer; _s.NoAutoUpdateCheck = o.NoAutoUpdateCheck;
                    break;
                case StepSave:
                    _s.SaveDirectory = o.SaveDirectory; _s.StorageMaxGB = o.StorageMaxGB;
                    if (!string.IsNullOrEmpty(_s.FfmpegPath) && ReplayEngine.FindFfmpeg(o) != null) _s.FfmpegPath = o.FfmpegPath;   // 받은 FFmpeg 는 (없던 경우) 그대로 씀
                    break;
                case StepCapture:
                    _s.Target = o.Target; _s.MonitorIndex = o.MonitorIndex; _s.BitPreset = o.BitPreset; _s.DesktopAudio = o.DesktopAudio; _s.Microphone = o.Microphone; _s.PttMode = o.PttMode;
                    break;
                case StepBuffer:
                    _s.HotkeyKeys = o.HotkeyKeys; _s.HotkeyShotKeys = o.HotkeyShotKeys; _s.ReplaySeconds = o.ReplaySeconds; _s.ReplayMode = o.ReplayMode;
                    break;
                case StepLink:
                    _s.Overlay = o.Overlay; _s.SoundOnSave = o.SoundOnSave; _s.Panel = o.Panel; _s.ApiEnabled = o.ApiEnabled;
                    break;
                case StepLabs:
                    _s.LabLoudClip = o.LabLoudClip; _s.LabIdlePause = o.LabIdlePause; _s.LabSlowMo = o.LabSlowMo; _s.LabAutoCopy = o.LabAutoCopy;
                    break;
            }
            Go(_step + 1);
        }

        void Finish()
        {
            if (!CheckFolderSilently()) { Go(StepSave); CheckFolder(); return; }
            if (!CheckHotkeys(false)) { Go(StepBuffer); CheckHotkeys(true); return; }
            _finished = true;
            _s.SetupPending = false;
            _app.FinishSetup(_s);
            Close();
        }

        bool CheckFolderSilently()
        {
            try { Directory.CreateDirectory(Full(_s.SaveDirectory)); return true; } catch { return false; }
        }

        /// <summary>모두 건너뛰기: 지금까지 고른 값 + 나머지는 지금 값(처음이면 기본값)으로 바로 시작</summary>
        void SkipAll()
        {
            if (MessageBox.Show(this, I18n.T("지금까지 고른 값과 나머지 기본값으로 시작할까요?\n나중에 창 › 일반 › 처음 설정 다시 에서 다시 할 수 있습니다."), I18n.T("Rewynd 처음 설정"),
                    MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            if (string.IsNullOrWhiteSpace(_s.SaveDirectory) || !CheckFolderSilently()) _s.SaveDirectory = _orig.SaveDirectory;
            if (!CheckFolderSilently()) _s.SaveDirectory = Brand.VideosDir();
            if (!CheckHotkeys(false)) { _s.HotkeyKeys = _orig.HotkeyKeys; _s.HotkeyShotKeys = _orig.HotkeyShotKeys; }
            Finish();
        }

        void OnClosingAsk(object sender, FormClosingEventArgs e)
        {
            if (_finished || _restarting || NoActivate) return;
            if (_downloading) { e.Cancel = true; return; }
            if (e.CloseReason != CloseReason.UserClosing) return;
            // X = '본 것': 바로 적용된 모양(언어 · 테마 · 창 크기)만 남기고 나머지는 그대로, 다시 묻지 않음
            _app.SetupClosed(_s);
        }
    }
}
