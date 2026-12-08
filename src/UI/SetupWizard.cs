using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace ReplayLite.UI
{
    /// <summary>
    /// 처음 실행할 때 꼭 정해야 하는 것들을 한 단계씩 묻는 초기 설정.
    ///   환영 · 언어 → 저장 폴더 → FFmpeg → 단축키 · 리플레이 길이 → 캡처 대상 · 화질 · 자동 시작 → 요약
    /// 값은 설정 사본(_s)에 모았다가 [완료]에서 한 번에 적용한다. X 로 닫으면 '나중에' (다음 실행 때 다시 뜸).
    /// 트레이 메뉴 › 초기 설정… · 일반 › 초기 설정 다시 하기 로 언제든 다시 열 수 있다.
    /// </summary>
    public sealed class SetupWizard : ThemedForm
    {
        public static readonly string[] Steps = { "환영합니다", "저장 폴더", "FFmpeg", "단축키 · 리플레이 길이", "캡처 · 화질 · 자동 시작", "준비 완료" };

        readonly TrayApp _app;
        readonly AppSettings _s;
        int _step;
        bool _finished, _restarting, _downloading;
        readonly FlowLayoutPanel _body;
        readonly Label _stepNo, _title;
        readonly TProgress _bar;
        readonly TButton _back, _next, _skip;
        Label _warn;
        /// <summary>개발용 스크린샷: 화면 밖에 띄움</summary>
        public bool NoActivate;
        protected override bool ShowWithoutActivation => NoActivate;

        public SetupWizard(TrayApp app, AppSettings s = null, int step = 0)
        {
            _app = app;
            _s = s ?? app.Settings.Clone();
            _step = Math.Max(0, Math.Min(Steps.Length - 1, step));
            T.DpiScale = T.FormScale(this);
            var t = T.Cur;
            Text = "ReNow 초기 설정";
            ShowMinMax = false;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            var wa = Screen.PrimaryScreen.WorkingArea;
            ClientSize = new Size(Math.Min(T.Dpi(760), wa.Width - 40), Math.Min(T.Dpi(640), wa.Height - 40));
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            // ── 머리: n / 6 단계 · 제목 · 진행 막대 ──
            var head = new Panel { Dock = DockStyle.Top, Height = T.Dpi(96), BackColor = t.Window, Padding = new Padding(T.Dpi(28), T.Dpi(14), T.Dpi(28), 0) };
            _stepNo = new Label { AutoSize = true, Font = t.Small, ForeColor = t.SubText, BackColor = Color.Transparent, Location = new Point(T.Dpi(28), T.Dpi(12)) };
            _title = new Label { AutoSize = true, Font = t.Header, ForeColor = t.Text, BackColor = Color.Transparent, Location = new Point(T.Dpi(28), T.Dpi(32)) };
            _bar = new TProgress(100) { Location = new Point(T.Dpi(28), T.Dpi(78)) };
            head.Controls.AddRange(new Control[] { _stepNo, _title, _bar });
            head.Resize += (o, e) => _bar.Width = head.Width - T.Dpi(56);

            // ── 바닥: 건너뛰기 · 이전 · 다음 ──
            var foot = new Panel { Dock = DockStyle.Bottom, Height = T.Dpi(64), BackColor = t.Chrome == Chrome.XP ? t.Surface : Theme.Mix(t.Window, t.Surface, 0.5f) };
            _skip = new TButton("기본값으로 건너뛰기", BtnKind.Ghost);
            _back = new TButton("이전", BtnKind.Normal);
            _next = new TButton("다음", BtnKind.Primary);
            foot.Controls.AddRange(new Control[] { _skip, _back, _next });
            foot.Resize += (o, e) => LayoutFoot(foot);
            _skip.Click += (o, e) => Skip();
            _back.Click += (o, e) => Go(_step - 1);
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
            _back.Location = new Point(_next.Left - T.Dpi(8) - _back.Width, y);
            _skip.Location = new Point(pad, (foot.Height - _skip.Height) / 2);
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

        /// <summary>언어 · 배율을 바꾸면 새 창으로 같은 단계를 다시 그린다</summary>
        void Restart()
        {
            _restarting = true;
            var w = new SetupWizard(_app, _s, _step) { StartPosition = FormStartPosition.Manual };
            w.Location = new Point(Left + (Width - w.Width) / 2, Top + (Height - w.Height) / 2);
            _app.TrackWizard(w);
            w.Show();
            Close();
        }

        void Build()
        {
            var t = T.Cur;
            _body.SuspendLayout();
            foreach (Control c in _body.Controls.Cast<Control>().ToArray()) c.Dispose();
            _body.Controls.Clear();
            _warn = null;
            _stepNo.Text = I18n.T($"{_step + 1} / {Steps.Length} 단계");
            _title.Text = Steps[_step];
            _bar.Value = (_step + 1) / (double)Steps.Length;
            _back.Visible = _step > 0;
            _next.Text = _step == Steps.Length - 1 ? "완료" : "다음";
            _skip.Visible = _step < Steps.Length - 1;
            switch (_step)
            {
                case 0: BuildWelcome(); break;
                case 1: BuildFolder(); break;
                case 2: BuildFfmpeg(); break;
                case 3: BuildHotkey(); break;
                case 4: BuildCapture(); break;
                default: BuildSummary(); break;
            }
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

        static string LenText(int v) => v < 60 ? v + "초" : v % 60 == 0 ? (v / 60) + "분" : $"{v / 60}분 {v % 60}초";

        // ═════════════════════════════════════════════════════════
        //  1. 환영 · 언어 · 창 크기
        // ═════════════════════════════════════════════════════════
        void BuildWelcome()
        {
            Para("게임을 하다가 단축키를 누르면 방금 지나간 장면을 바로 저장하는 리플레이 녹화기입니다. 처음 쓰기 전에 꼭 필요한 것만 몇 단계로 정하겠습니다. 나중에 언제든 창에서 바꿀 수 있습니다.");
            var c = Card("언어 · 화면");
            string[] langs = { "auto", "ko", "en" };
            Row(c, "언어 · Language", Combo(240, Math.Max(0, Array.IndexOf(langs, _s.Language ?? "auto")), v =>
            {
                if (langs[v] == (_s.Language ?? "auto")) return;
                _s.Language = langs[v]; I18n.Init(langs[v]);
                BeginInvoke((Action)Restart);
            }, "자동 (Windows 언어)", "한국어", "English"));
            int cur = _s.UiScalePercent <= 0 ? 100 : _s.UiScalePercent;
            int sel = Array.IndexOf(T.UiScales, cur); if (sel < 0) sel = Array.IndexOf(T.UiScales, 100);
            Row(c, "창 크기", L.Stack(
                Combo(240, sel, v =>
                {
                    int pct = T.UiScales[v];
                    if (pct == (_s.UiScalePercent <= 0 ? 100 : _s.UiScalePercent)) return;
                    _s.UiScalePercent = pct;
                    _app.SetUiScale(pct);
                    BeginInvoke((Action)Restart);
                }, T.UiScales.Select(p => (object)(p == 100 ? "100% (기본)" : p + "%")).ToArray()),
                L.Text("글자가 작게 보이면 키우세요. 바로 바뀝니다.", true)));
            var how = Card("이렇게 동작합니다");
            Span(how, L.Text("① 트레이(작업 표시줄 오른쪽)에서 조용히 최근 장면을 메모리에 담아 둡니다 (디스크에 쓰지 않음).\n② 단축키를 누르면 그 장면을 영상 파일로 저장합니다.\n③ 창을 닫아도 계속 동작합니다. 완전히 끄려면 트레이 아이콘 › 종료.", false, 640));
        }

        // ═════════════════════════════════════════════════════════
        //  2. 저장 폴더
        // ═════════════════════════════════════════════════════════
        void BuildFolder()
        {
            Para("저장한 리플레이 영상이 들어갈 폴더입니다. 게임 한 판에 수백 MB 가 쌓일 수 있으니 여유 있는 드라이브를 고르세요.", true);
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
            var reset = new TButton("기본 위치로 (동영상\\ReNow)", BtnKind.Ghost, "");
            reset.Click += (o, e) => input.Text = Brand.VideosDir();
            Row(c, "폴더", L.Stack(L.Row(input, browse), space, reset));
            Warn(c);
            Update();
            Para("폴더가 없으면 [다음]을 누를 때 만듭니다. 파일 이름 형식 · 하위 폴더 · 파일 형식은 창 › 저장 · 단축키 에서 바꿀 수 있습니다.", true);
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
                if (!Path.IsPathRooted(full)) throw new IOException(I18n.T("전체 경로를 적어 주세요 (예: D:\\Videos\\ReNow)."));
                Directory.CreateDirectory(full);
                string probe = Path.Combine(full, ".renow_write_test");
                File.WriteAllText(probe, "");
                File.Delete(probe);
                return true;
            }
            catch (Exception ex) { ShowWarn(I18n.T("이 폴더에 저장할 수 없습니다: ") + ex.Message); return false; }
        }

        // ═════════════════════════════════════════════════════════
        //  3. FFmpeg
        // ═════════════════════════════════════════════════════════
        TButton _dlBtn;
        TProgress _dlBar;
        Label _ffState;

        void BuildFfmpeg()
        {
            Para("ReNow 는 화면 캡처 · 인코딩에 FFmpeg 8.1 이상을 씁니다. 이미 설치돼 있으면 그대로 쓰고, 없으면 여기서 한 번 받으면 됩니다.", true);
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
                _dlBtn.Enabled = browse.Enabled = _next.Enabled = _back.Enabled = _skip.Enabled = false;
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
                    if (!IsDisposed) { _dlBtn.Enabled = browse.Enabled = _next.Enabled = _back.Enabled = _skip.Enabled = true; _dlBar.Visible = false; }
                }
            };
            Row(c, "", L.Stack(L.Row(_dlBtn, browse), _dlBar));
            Span(c, L.Text("받는 곳: github.com/BtbN/FFmpeg-Builds (GPL 빌드) → %LOCALAPPDATA%\\ReNow\\ffmpeg. DeckNow 의 미니 모니터도 이 FFmpeg 를 같이 씁니다.", true, 640));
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
        //  4. 단축키 · 리플레이 길이 · 녹화 방식
        // ═════════════════════════════════════════════════════════
        void BuildHotkey()
        {
            Para("게임 중에 누를 저장 단축키와, 누를 때 몇 초를 거슬러 저장할지 정합니다.", true);
            var c = Card("저장 단축키");
            var hb = new HotkeyBox();
            var wrap = new TInput(240, hb);
            hb.Keys = (Keys)_s.HotkeyKeys;
            hb.Enter += (o, e) => _app.SuspendHotkey();
            hb.Leave += (o, e) => _app.ResumeHotkey();
            hb.TextChanged += (o, e) => { if ((int)hb.Keys != _s.HotkeyKeys) { _s.HotkeyKeys = (int)hb.Keys; ShowWarn(null); } };
            Row(c, "리플레이 저장", L.Stack(wrap, L.Text("칸을 누른 뒤 원하는 키 조합을 누르세요 (예: Ctrl + Alt + F10). Backspace = 지우기.", true)));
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
            var cut = new TCheck("저장 후 새로 시작 (NVIDIA · ReLive 방식) — 같은 장면이 두 번 저장되지 않음", true, "wizmode") { Checked = _s.CutAfterSave };
            keep.CheckedChanged += (o, e) => { if (keep.Checked) _s.ReplayMode = "keep"; };
            cut.CheckedChanged += (o, e) => { if (cut.Checked) _s.ReplayMode = "cut"; };
            Span(mode, L.Stack(keep, cut));
        }

        // ═════════════════════════════════════════════════════════
        //  5. 캡처 대상 · 화질 · 마이크 · 자동 시작
        // ═════════════════════════════════════════════════════════
        void BuildCapture()
        {
            var c = Card("캡처 대상");
            var mons = WindowEnumerator.GetMonitors();
            bool auto = _s.Target == TargetKind.AutoGame;
            var rMon = new TCheck("모니터 전체", true, "wiztarget") { Checked = !auto };
            var rAuto = new TCheck("게임 자동 감지 — 실행 중인 게임을 찾아 그 창을 녹화", true, "wiztarget") { Checked = auto };
            int mi = Math.Max(0, mons.FindIndex(m => m.Index == _s.MonitorIndex));
            var monCb = Combo(320, mi, v => _s.MonitorIndex = mons[v].Index, mons.Select(m => (object)m.ToString()).ToArray());
            if (mons.Count == 0) monCb.Enabled = false;
            monCb.Enabled = !auto && mons.Count > 0;
            rMon.CheckedChanged += (o, e) => { if (rMon.Checked) { _s.Target = TargetKind.Monitor; monCb.Enabled = mons.Count > 0; } };
            rAuto.CheckedChanged += (o, e) => { if (rAuto.Checked) { _s.Target = TargetKind.AutoGame; monCb.Enabled = false; } };
            if (_s.Target == TargetKind.Window) Span(c, L.Text("지금은 '특정 창'으로 정해져 있습니다. 하나를 고르면 바뀝니다.", true));
            Span(c, L.Stack(rMon, rAuto));
            Row(c, "모니터", monCb);

            var q = Card("화질");
            var seg = new TSegment("필수", "권장", "상향");
            seg.SelectedIndex = _s.BitPreset == BitratePreset.Custom ? 1 : (int)_s.BitPreset;
            if (_s.BitPreset == BitratePreset.Custom) _s.BitPreset = BitratePreset.Recommended;
            var hint = L.Text(Encoders.PresetHints[(int)_s.BitPreset], true, 600);
            hint.MaximumSize = new Size(BodyW - T.Dpi(200), 0);
            seg.SelectedIndexChanged += (o, e) => { _s.BitPreset = (BitratePreset)seg.SelectedIndex; hint.Text = I18n.T(Encoders.PresetHints[seg.SelectedIndex]); };
            Row(q, "화질", L.Stack(seg, hint));
            Row(q, "마이크", NewSwitch("내 목소리(기본 마이크)도 함께 녹음", _s.Microphone, v => _s.Microphone = v));

            var a = Card("자동 시작");
            Row(a, "Windows 시작 시", Combo(380, Math.Max(0, Array.IndexOf(StartupManager.Modes, _s.StartupMode ?? "off")), v => _s.StartupMode = StartupManager.Modes[v],
                StartupManager.Modes.Select(m => (object)StartupManager.Label(m)).ToArray()));
            Row(a, "시작할 때", Combo(380, Math.Max(0, Array.IndexOf(StartupManager.Views, _s.StartupView ?? "notify")), v => _s.StartupView = StartupManager.Views[v],
                StartupManager.Views.Select(m => (object)StartupManager.ViewLabel(m)).ToArray()));
            Row(a, "버퍼", NewSwitch("ReNow 가 켜지면 바로 리플레이 버퍼 시작", _s.AutoStartBuffer, v => _s.AutoStartBuffer = v));
            Span(a, L.Text("관리자 권한으로 실행된 게임에서 단축키 · 캡처가 안 되면 '관리자 권한으로 실행 · 서비스처럼'을 고르세요 (완료할 때 한 번만 확인 창).", true, 640));
        }

        static TCheck NewSwitch(string text, bool value, Action<bool> set)
        {
            var c = new TCheck(text) { Checked = value };
            c.CheckedChanged += (o, e) => set(c.Checked);
            return c;
        }

        // ═════════════════════════════════════════════════════════
        //  6. 요약
        // ═════════════════════════════════════════════════════════
        void BuildSummary()
        {
            Para("아래 내용으로 시작합니다. [완료]를 누르면 저장하고" + (_s.AutoStartBuffer ? " 리플레이 버퍼를 켭니다." : " 창을 엽니다."));
            var c = Card("설정 요약");
            string ff = ReplayEngine.FindFfmpeg(_s);
            var mon = WindowEnumerator.GetMonitors().FirstOrDefault(m => m.Index == _s.MonitorIndex);
            void Item(string k, string v, int step, bool bad = false)
            {
                var lv = bad ? L.Color_(v, T.Cur.Warn) : L.Text(v);
                lv.MaximumSize = new Size(BodyW - T.Dpi(320), 0);
                var edit = new TButton("바꾸기", BtnKind.Ghost, "");
                edit.Click += (o, e) => Go(step);
                var row = L.Row(lv, edit);
                Row(c, k, row);
            }
            Item("저장 폴더", Full(_s.SaveDirectory), 1);
            Item("FFmpeg", ff ?? I18n.T("없음 — 녹화하려면 필요합니다"), 2, ff == null);
            Item("저장 단축키", HotkeyWindow.HotkeyText((Keys)_s.HotkeyKeys), 3, _s.HotkeyKeys == 0);
            Item("리플레이 길이", I18n.T(LenText(_s.ReplaySeconds)) + " · " + I18n.T(_s.CutAfterSave ? "저장 후 새로 시작" : "버퍼 유지"), 3);
            Item("캡처 대상", _s.Target == TargetKind.AutoGame ? I18n.T("게임 자동 감지") : _s.Target == TargetKind.Window ? I18n.T("특정 창") : (mon?.ToString() ?? I18n.T("주 모니터")), 4);
            Item("화질", I18n.T(Encoders.PresetNames[(int)_s.BitPreset]) + (_s.Microphone ? I18n.T(" · 마이크 녹음") : ""), 4);
            Item("Windows 시작 시", StartupManager.Label(_s.StartupMode ?? "off") + ((_s.StartupMode ?? "off") == "off" ? "" : " · " + I18n.T(StartupManager.ViewLabel(_s.StartupView))), 4);
            Span(c, L.Text("이 과정은 트레이 아이콘 › 초기 설정… 또는 창 › 일반 › 초기 설정 다시 하기 로 다시 열 수 있습니다.", true, 640));
        }

        // ═════════════════════════════════════════════════════════
        bool Validate(int step)
        {
            switch (step)
            {
                case 1: return CheckFolder();
                case 3:
                    if (_s.HotkeyKeys == 0) { ShowWarn(I18n.T("저장 단축키를 정해 주세요.")); return false; }
                    if (((Keys)_s.HotkeyKeys & Keys.Modifiers) == 0 && !IsFKey((Keys)_s.HotkeyKeys & Keys.KeyCode))
                    { ShowWarn(I18n.T("글자 키만 쓰면 게임 입력과 겹칩니다. Ctrl · Alt · Shift 를 함께 누르거나 F 키를 쓰세요.")); return false; }
                    return true;
            }
            return true;
        }

        static bool IsFKey(Keys k) => k >= Keys.F1 && k <= Keys.F24 || k == Keys.Pause || k == Keys.Scroll || k == Keys.PrintScreen;

        void Finish()
        {
            if (!CheckFolderSilently()) { Go(1); CheckFolder(); return; }
            _finished = true;
            _s.SetupPending = false;
            _app.FinishSetup(_s);
            Close();
        }

        bool CheckFolderSilently()
        {
            try { Directory.CreateDirectory(Full(_s.SaveDirectory)); return true; } catch { return false; }
        }

        /// <summary>기본값으로 건너뛰기: 지금까지 고른 값 + 나머지 기본값으로 바로 시작</summary>
        void Skip()
        {
            if (MessageBox.Show(this, I18n.T("지금까지 고른 값과 나머지 기본값으로 시작할까요?\n나중에 트레이 › 초기 설정… 에서 다시 할 수 있습니다."), I18n.T("ReNow 초기 설정"),
                    MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            if (string.IsNullOrWhiteSpace(_s.SaveDirectory)) _s.SaveDirectory = Brand.VideosDir();
            if (!CheckFolderSilently()) _s.SaveDirectory = Brand.VideosDir();
            Finish();
        }

        void OnClosingAsk(object sender, FormClosingEventArgs e)
        {
            if (_finished || _restarting || NoActivate) return;
            if (_downloading) { e.Cancel = true; return; }
            if (e.CloseReason != CloseReason.UserClosing) return;
            // X = 나중에: 설정은 그대로 두고, 다음 실행 때 (또는 트레이 › 초기 설정…) 이어서
            _app.SetupPostponed(_s);
        }
    }
}
