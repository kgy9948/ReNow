using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ReplayLite.UI
{
    /// <summary>
    /// ReNow 2.0 메인 창: 왼쪽 메뉴 + 페이지(카드) 구성, 12가지 테마.
    /// 편집 중인 값은 _s(복사본)에 바로 반영되고, [적용]을 누르면 엔진에 적용된다.
    /// </summary>
    public sealed partial class MainForm : ThemedForm
    {
        readonly TrayApp _app;
        AppSettings _s;
        readonly TNav _nav;
        readonly Panel _content;
        readonly Panel _footer;
        readonly Label _estimate;
        readonly TButton _btnApply;
        readonly Dictionary<string, Panel> _pages = new Dictionary<string, Panel>();
        readonly Dictionary<string, Action<FlowLayoutPanel>> _builders = new Dictionary<string, Action<FlowLayoutPanel>>();
        string _page;
        internal string CurrentPage => _page;
        internal AppSettings PendingSettings => _dirty ? _s : null;
        bool _dirty;
        public bool RebuildRequested;
        /// <summary>개발용 스크린샷: 포커스를 뺏지 않고 띄운다</summary>
        public bool NoActivate;
        /// <summary>쓰고 있지 않던 창을 다시 만들 때: 띄우면서 포커스를 가져오지 않는다</summary>
        internal bool NoActivateOnShow;
        protected override bool ShowWithoutActivation => NoActivate || NoActivateOnShow;
        /// <summary>최소화된 창: 다시 펼 때 (옛 모습은 안 보이게 하고) 한 번 실행. 여러 번 부르면 마지막 것만</summary>
        internal void RebuildWhenSeen(Action a)
        {
            bool first = _whenSeen == null;
            _whenSeen = a;
            if (!first) return;
            EventHandler h = null;
            h = (s, e) =>
            {
                if (IsDisposed || WindowState == FormWindowState.Minimized) return;
                Resize -= h;
                var run = _whenSeen; _whenSeen = null;
                NoFlicker.HideForGood(this);
                BeginInvoke(run);
            };
            Resize += h;
        }
        Action _whenSeen;
        [StructLayout(LayoutKind.Sequential)] struct WINDOWPOS { public IntPtr h, after; public int x, y, cx, cy, flags; }
        /// <summary>최대화된 창은 WinForms 가 ShowWithoutActivation 을 무시하고 앞으로 가져오므로 여기서 막는다 (WM_WINDOWPOSCHANGING)</summary>
        void KeepFocusAway(ref Message m)
        {
            if (m.Msg != 0x0046 || !NoActivateOnShow || m.LParam == IntPtr.Zero) return;
            var p = (WINDOWPOS)Marshal.PtrToStructure(m.LParam, typeof(WINDOWPOS));
            p.flags |= 0x0010;   // SWP_NOACTIVATE
            Marshal.StructureToPtr(p, m.LParam, false);
        }
        // 다른 배율 모니터로 옮기면 그 배율로 창을 다시 만든다 (같은 페이지 · 편집 중인 값 유지). 개발용 숨은 창은 배율 시험 때만
        protected override bool HandlesDpi => !NoActivate || DevShots.DpiTest;
        protected override void OnMonitorDpi(int dpi, bool atOpen)
        {
            float ms = dpi / (float)T.SystemDpi;
            if (Math.Abs(ms - T.MonScale) < 0.01f || RebuildRequested) return;
            Log.Write($"화면 배율 바뀜: {dpi * 100 / 96}% → 창 다시 만듦" + (atOpen ? " (열 때)" : ""));
            T.MonScale = ms;
            _app.RebuildForm(this, _page ?? "home", _dirty ? _s : null, atOpen && !NoActivate);
        }
        readonly Timer _tick = new Timer { Interval = 1000 };
        // 녹음 믹서 (홈): 소리 막대는 빠르게, 슬라이더는 DeckNow 에서 바꾼 값도 따라감
        readonly Timer _mixTick = new Timer { Interval = 120 };
        readonly Dictionary<string, (TSlider sl, TCheck mute, TProgress meter)> _mixRows = new Dictionary<string, (TSlider, TCheck, TProgress)>();
        // 실시간 마이크 (홈 믹서 · 오디오 페이지): 막대 + 듣고 있는 장치
        TProgress _micMeter; Label _micInfo;
        bool _mixSync;

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr h, string app, string id);

        public MainForm(TrayApp app, string page, AppSettings pending)
        {
            _app = app;
            _s = pending ?? app.Settings.Clone();
            if (_s.Origin == null) _s.Origin = app.Settings.Clone();
            T.DpiScale = T.FormScale(this);
            var t = T.Cur;
            SuspendLayout();
            NowBoot.Load = () => !_app.Settings.NoBootAnim; NowBoot.Save = v => { _app.Settings.NoBootAnim = !v; _app.Settings.Save(); _s.NoBootAnim = !v; }; NowBoot.Quiet = () => NoActivate;
            Shown += (s, e) => NowBoot.Play(this);
            Text = "Rewynd";
            Icon = TrayApp.AppIcon(32);   // 통합 아이콘 (예전에는 동그라미 + 점을 직접 그렸음)
            // 배율을 크게 해도 화면(작업 영역)을 넘지 않게
            var wa = Screen.FromPoint(Cursor.Position).WorkingArea;
            ClientSize = new Size(Math.Min(T.Dpi(1080), wa.Width - 40), Math.Min(T.Dpi(760), wa.Height - 40));
            MinimumSize = new Size(Math.Min(T.Dpi(900), wa.Width - 40), Math.Min(T.Dpi(600), wa.Height - 40));
            StartPosition = FormStartPosition.CenterScreen;
            ShowInTaskbar = true;
            KeyPreview = true;

            _nav = new TNav { Dock = DockStyle.Left };
            _nav.Items.AddRange(new[]
            {
                new TNav.Item { Key = "home", Text = "홈", Icon = "" },
                new TNav.Item { Key = "clips", Text = "클립 보관함", Icon = "" },
                new TNav.Item { Separator = true },
                new TNav.Item { Key = "capture", Text = "캡처 대상", Icon = "" },
                new TNav.Item { Key = "audio", Text = "오디오", Icon = "" },
                new TNav.Item { Key = "record", Text = "녹화 화질", Icon = "" },
                new TNav.Item { Key = "save", Text = "저장 · 단축키", Icon = "" },
                new TNav.Item { Key = "auto", Text = "자동 클립", Icon = "" },
                new TNav.Item { Key = "overlay", Text = "오버레이 · 알림", Icon = "" },
                new TNav.Item { Separator = true },
                new TNav.Item { Key = "link", Text = "연동 · 공유", Icon = "" },
                new TNav.Item { Key = "general", Text = "일반", Icon = "" },
                new TNav.Item { Key = "theme", Text = "테마", Icon = "" },
                new TNav.Item { Key = "labs", Text = "실험실", Icon = "" },
            });
            _nav.Selected += k => ShowPage(k);

            _content = new Panel { Dock = DockStyle.Fill, BackColor = t.Window };

            _footer = new Panel { Dock = DockStyle.Bottom, Height = T.Dpi(56), BackColor = t.Chrome == Chrome.XP ? t.Window : t.Chrome == Chrome.Mac ? t.Sidebar : t.Dark ? t.Sidebar : t.Window, Padding = new Padding(T.Dpi(20), T.Dpi(12), T.Dpi(20), T.Dpi(12)) };
            _footer.Paint += (s, e) => { using (var pen = new Pen(t.Border)) e.Graphics.DrawLine(pen, 0, 0, _footer.Width, 0); };
            _btnApply = new TButton("적용", BtnKind.Primary, "") { Dock = DockStyle.Right };
            _btnApply.Click += (s, e) => Apply();
            var btnRevert = new TButton("되돌리기", BtnKind.Normal) { Dock = DockStyle.Right };
            btnRevert.Click += (s, e) => { if (_dirty) _app.RebuildForm(this, _page, null); };
            _estimate = new Label { Dock = DockStyle.Fill, ForeColor = t.SubText, TextAlign = ContentAlignment.MiddleLeft, BackColor = Color.Transparent, Font = t.Font };
            _footer.Controls.Add(_estimate);
            _footer.Controls.Add(btnRevert);
            _footer.Controls.Add(new Panel { Dock = DockStyle.Right, Width = T.Dpi(8), BackColor = Color.Transparent });
            _footer.Controls.Add(_btnApply);

            var right = new Panel { Dock = DockStyle.Fill, BackColor = t.Window };
            right.Controls.Add(_content);
            right.Controls.Add(_footer);
            Controls.Add(right);
            Controls.Add(_nav);

            _builders["home"] = BuildHome;
            _builders["clips"] = BuildClips;
            _builders["capture"] = BuildCapture;
            _builders["audio"] = BuildAudio;
            _builders["record"] = BuildRecord;
            _builders["save"] = BuildSave;
            _builders["auto"] = BuildAuto;
            _builders["overlay"] = BuildOverlay;
            _builders["link"] = BuildLink;
            _builders["general"] = BuildGeneral;
            _builders["theme"] = BuildTheme;
            _builders["labs"] = BuildLabs;

            _app.StatusChanged += OnStatus;
            _app.ClipSaved += OnClipSaved;
            _tick.Tick += (s, e) => OnTick();
            _tick.Start();
            _mixTick.Tick += (s, e) => UpdateMixer();
            _mixTick.Start();
            RecMixer.Changed += OnMixerChanged;
            FormClosing += (s, e) =>
            {
                // 적용하지 않은 값이 말없이 사라지지 않게 (창을 다시 만들 때 · 앱이나 Windows 를 끌 때는 묻지 않음)
                if (!_dirty || RebuildRequested || NoActivate || e.CloseReason != CloseReason.UserClosing || _app.Exiting) return;
                var r = I18n.Box(this, "바꾼 설정을 아직 적용하지 않았습니다. 지금 적용할까요?", "Rewynd", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (r == DialogResult.Cancel) { e.Cancel = true; return; }
                if (r == DialogResult.Yes) { Apply(); if (_dirty) e.Cancel = true; }
            };
            FormClosed += (s, e) =>
            {
                _tick.Stop(); _mixTick.Stop();
                RecMixer.Changed -= OnMixerChanged;
                _app.StatusChanged -= OnStatus;
                _app.ClipSaved -= OnClipSaved;
                UnregisterThumb();
                _app.ResumeHotkey();
            };
            KeyDown += (s, e) => { if (e.Control && e.KeyCode == Keys.S) { Apply(); e.Handled = true; } };

            ResumeLayout(false);
            ShowPage(page ?? "home");
            if (pending != null) MarkDirty();
            UpdateEstimate();
            OnStatus();
        }

        // ─────────────────────────────────────────────────────────────
        //  페이지
        // ─────────────────────────────────────────────────────────────
        // 그리기를 멈춘 채 페이지를 바꾸고 한 번에 그림 (바꾸는 동안 검은 칸 · 회색 칸이 보이지 않게)
        public void ShowPage(string key) => NoFlicker.Freeze(this, () => ShowPageCore(key));
        void ShowPageCore(string key)
        {
            if (!_builders.ContainsKey(key)) key = "home";
            if (_page == "capture" && key != "capture") UnregisterThumb();
            _page = key;
            _nav.SelectedKey = key;
            // 페이지는 열 때마다 새로 만든다 (값이 항상 최신 + 닫힌 페이지 메모리 반환)
            foreach (var p in _pages.Values) { _content.Controls.Remove(p); p.Dispose(); }
            _pages.Clear();
            var page = NewPage();
            _builders[key](page.flow);
            _pages[key] = page.host;
            _content.Controls.Add(page.host);
            LayoutCards(page.host, page.flow);
            if (key == "capture") BeginInvoke((Action)(() => { RefreshWindows(); UpdateTargetUi(); }));
        }

        (Panel host, FlowLayoutPanel flow) NewPage()
        {
            var t = T.Cur;
            var host = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = t.Window, Padding = new Padding(T.Dpi(28), T.Dpi(20), T.Dpi(20), T.Dpi(12)) };
            var flow = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, BackColor = t.Window, Location = new Point(T.Dpi(28), T.Dpi(20)), Margin = Padding.Empty };
            host.Controls.Add(flow);
            host.Resize += (s, e) => LayoutCards(host, flow);
            host.HandleCreated += (s, e) => { if (t.Dark) SetWindowTheme(host.Handle, "DarkMode_Explorer", null); };
            return (host, flow);
        }

        void LayoutCards(Panel host, FlowLayoutPanel flow)
        {
            int w = Math.Max(T.Dpi(520), host.ClientSize.Width - host.Padding.Horizontal - T.Dpi(4));
            flow.SuspendLayout();
            if (_page == "auto") LayoutGames(w);
            foreach (Control c in flow.Controls)
            {
                if (c is TCard card) card.SetWidth(w);
                else if (c.Tag as string == "full") { c.MaximumSize = new Size(w, 0); c.Width = w; }
                else if (c is Label lb && lb.AutoSize)
                {
                    // 페이지 설명 글도 창 폭에 맞춰 줄바꿈 (원래 최대 폭은 Tag 에 보관)
                    if (!(lb.Tag is int orig)) lb.Tag = orig = lb.MaximumSize.Width > 0 ? lb.MaximumSize.Width : int.MaxValue;
                    lb.MaximumSize = new Size(Math.Min(orig, w), 0);
                }
            }
            flow.ResumeLayout(true);
            // 카드 폭이 정해지며 내용이 줄어도 스크롤 범위는 처음(좁은 폭) 높이로 남아 아래에 빈 공간이 생겼다 → 다시 계산
            host.PerformLayout();
            if (_page == "capture") UpdateThumb();
        }

        void PageHeader(FlowLayoutPanel f, string title, string desc)
        {
            var t = T.Cur;
            var h = new Label { Text = title, AutoSize = true, Font = t.Header, ForeColor = t.Text, BackColor = Color.Transparent, Margin = new Padding(0, 0, 0, T.Dpi(2)) };
            f.Controls.Add(h);
            if (!string.IsNullOrEmpty(desc))
            {
                var d = L.Text(desc, true, 760);
                d.Margin = new Padding(0, 0, 0, T.Dpi(14));
                f.Controls.Add(d);
            }
        }

        TCard Card(FlowLayoutPanel f, string title, string sub = null)
        {
            var c = new TCard(title, sub);
            f.Controls.Add(c);
            return c;
        }

        static void Row(TCard c, string label, Control ctl)
        {
            var t = T.Cur;
            var l = new Label { Text = label, AutoSize = true, ForeColor = t.SubText, BackColor = Color.Transparent, Font = t.Font, Margin = new Padding(0, T.Dpi(8), T.Dpi(10), T.Dpi(6)), MaximumSize = new Size(T.Dpi(145), 0) };
            ctl.Margin = new Padding(0, T.Dpi(3), 0, T.Dpi(6));
            c.Body.Controls.Add(l);
            c.Body.Controls.Add(ctl);
        }

        static void Span(TCard c, Control ctl)
        {
            c.Body.Controls.Add(ctl);
            c.Body.SetColumnSpan(ctl, 2);
        }

        void MarkDirty()
        {
            _dirty = true;
            _btnApply.Text = "적용 *";
            UpdateEstimate();
        }

        // 값 바인딩 도우미
        TCheck Switch(string text, bool value, Action<bool> set)
        {
            var c = new TCheck(text) { Checked = value };
            c.CheckedChanged += (s, e) => { set(c.Checked); MarkDirty(); };
            return c;
        }

        TNumber Number(decimal min, decimal max, decimal value, Action<int> set, int width = 96, decimal inc = 1)
        {
            var n = new TNumber(min, max, width) { Increment = inc };
            n.Value = Math.Max(min, Math.Min(max, value));
            n.ValueChanged += (s, e) => { set((int)n.Value); MarkDirty(); };
            return n;
        }

        TCombo Combo(int width, int sel, Action<int> set, params object[] items)
        {
            var c = new TCombo(width, items);
            c.SelectedIndex = Math.Max(0, Math.Min(items.Length - 1, sel));
            c.SelectedIndexChanged += (s, e) => { set(c.SelectedIndex); MarkDirty(); };
            return c;
        }

        TInput Input(string value, Action<string> set, int width = 300)
        {
            var i = new TInput(width) { Text = value ?? "" };
            i.Box.TextChanged += (s, e) => { set(i.Text); MarkDirty(); };
            return i;
        }

        static Label Unit(string s) => L.Text(s, true);

        // ─────────────────────────────────────────────────────────────
        //  적용 / 상태
        // ─────────────────────────────────────────────────────────────
        void Apply()
        {
            if (_s.Target == TargetKind.Window && string.IsNullOrEmpty(_s.Match == MatchMode.Exe ? _s.WindowExe : _s.WindowTitle))
            {
                ShowPage("capture");
                Msg("녹화할 창을 목록에서 선택해 주세요.");
                return;
            }
            // 녹화 중에 결과 화면 크기가 바뀌면 조각을 이을 수 없다
            if (_app.Rec.Active && RecLayout.Key(_s) != RecLayout.Key(_app.Settings)) { Msg(LayoutBusy); return; }
            // 저장 공간 정리를 새로 켜면 (파일을 휴지통으로 옮김) 한 번 더 확인
            if (Storage.Enabled(_s) && !Storage.Enabled(_app.Settings))
            {
                var rm = Storage.Plan(_s, out _, out _);
                if (I18n.Box(this, I18n.T($"저장 공간 관리를 켭니다. 기준을 넘는 오래된 클립을 자동으로 휴지통으로 옮깁니다.\n지금 설정이면 {rm.Count}개 ({Storage.Gb(rm.Sum(x => x.Length))})가 옮겨집니다. 계속할까요?"),
                        "Rewynd", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            }
            _app.ApplySettings(_s);
            string shown = _s.CaptureKey() + _s.ReplaySeconds; _s = _app.Settings.Clone(); _s.Origin = _app.Settings.Clone();
            _dirty = false;
            if (shown != _s.CaptureKey() + _s.ReplaySeconds) ShowPage(_page);   // 그사이 다른 곳에서 바뀐 것도 보이게
            _btnApply.Text = "적용";
            OnStatus();
            if (!_app.HotkeyOk)
                Msg("단축키 '" + _app.HotkeyErrors + "' 를 등록하지 못했습니다.\n다른 프로그램이 이미 사용 중일 수 있으니 다른 조합을 선택하세요.", true);
        }

        void Msg(string text, bool warn = false) =>
            I18n.Box(this, text, "Rewynd", MessageBoxButtons.OK, warn ? MessageBoxIcon.Warning : MessageBoxIcon.Information);

        void UpdateEstimate()
        {
            if (_estimate == null) return;
            int w = 1920, h = 1080;
            var mon = WindowEnumerator.GetMonitors().FirstOrDefault(m => m.Index == _s.MonitorIndex);
            if (mon != null) { w = mon.Width; h = mon.Height; }
            Encoders.OutputSize(_s, w, h, out int ow, out int oh);
            if (_s.LayoutActive) { var ls = LayoutCanvasSize(); ow = ls.Width; oh = ls.Height; }
            var enc = Encoders.Resolve(_s.Encoder, _app.Probe.Available, _s.Codec);
            int kbps = Encoders.EffectiveBitrate(_s, ow, oh, enc.Codec);
            int audio = (_s.DesktopAudio || _s.Microphone) ? _s.AudioBitrateKbps * (_s.MultiTrack && _s.DesktopAudio && _s.Microphone ? 3 : 1) : 0;
            string rate = _s.Rate == RateMode.Quality ? "고정 품질(장면에 따라 다름)" : $"{kbps / 1000.0:0.#} Mbps";
            double mb = (kbps + audio) * (double)_s.ReplaySeconds / 8 / 1024;
            _estimate.Text = $"{ow}×{oh} · {_s.FpsLabel}fps · {Encoders.CodecName(enc.Codec)} {enc.Short} · {rate} · 예상 메모리 약 {Math.Min(mb, _s.MaxMemoryMB):0} MB ({_s.ReplaySeconds}초)" + (_dirty ? "   ● 적용하지 않은 변경 있음" : "");
        }

        void OnStatus()
        {
            if (IsDisposed) return;
            var st = _app.Engine.Running ? _app.Engine.State : EngineState.Stopped;
            Subtitle = _app.StatusShown();
            Invalidate(new Rectangle(0, 0, Width, TitleH));
            _nav.Footer = (st == EngineState.Buffering ? "● " : st == EngineState.Error ? "⚠ " : "○ ") + _app.StatusShown();
            _nav.FooterColor = st == EngineState.Buffering ? T.Cur.Rec : st == EngineState.Error ? T.Cur.Warn : Color.Empty;
            if (T.Cur.Chrome == Chrome.XP) _nav.FooterColor = Color.White;
            _nav.Invalidate();
            UpdateHome();
            UpdateProbeLabel();
        }

        /// <summary>믹서 값이 바뀌면 이 창의 설정 사본에도 넣는다 ([적용] 때 예전 값으로 되돌리지 않게)</summary>
        void OnMixerChanged()
        {
            if (IsDisposed || !IsHandleCreated) return;
            BeginInvoke(new Action(() =>
            {
                var live = _app.Settings;
                _s.DesktopVolume = live.DesktopVolume; _s.MicVolume = live.MicVolume;
                _s.DesktopMuted = live.DesktopMuted; _s.MicMuted = live.MicMuted; _s.AppVolumes = live.AppVolumes;
            }));
        }

        /// <summary>소리 크기(0~1) → 막대 (-60dB ~ 0dB). 작은 목소리도 보이게</summary>
        static double MeterOf(double peak) => peak <= 0.001 ? 0 : Math.Max(0, Math.Min(1, 1 + 20 * Math.Log10(peak) / 60));

        void UpdateMixer()
        {
            if (_page == "audio") { UpdateMicMeter(); return; }
            if (_page != "home" || _mixRows.Count == 0) return;
            _mixSync = true;
            try
            {
                foreach (var ch in RecMixer.Channels())
                {
                    if (!_mixRows.TryGetValue((string)ch["id"], out var r) || r.sl.IsDisposed) continue;
                    if (!r.sl.Capture && r.sl.Value != (int)ch["volume"]) r.sl.Value = (int)ch["volume"];
                    if (r.mute.Checked != (bool)ch["muted"]) r.mute.Checked = (bool)ch["muted"];
                    if ((string)ch["id"] != "mic") r.meter.Value = MeterOf(Convert.ToDouble(ch["peak"]));
                }
            }
            finally { _mixSync = false; }
            UpdateMicMeter();
        }

        /// <summary>실시간 마이크: 녹음 중이 아니어도 미리 들어서 보여 준다 (화면이 보는 동안만)</summary>
        void UpdateMicMeter()
        {
            if (_micMeter == null || _micMeter.IsDisposed) return;
            MicMonitor.Touch(_s);
            bool rec = MicMonitor.Recording;
            float p = MicMonitor.Peak;
            _micMeter.Value = MeterOf(p);
            if (_micInfo == null || _micInfo.IsDisposed) return;
            string dev = MicMonitor.Device, err = MicMonitor.Error;
            string text = dev.Length > 0 ? I18n.T(rec ? "듣는 장치: " + dev : "듣는 장치: " + dev + " · 녹음 안 함 (미리 보기)")
                        : err.Length > 0 ? I18n.T("마이크를 열 수 없습니다: " + err) : I18n.T("마이크를 찾는 중…");
            if (MicMonitor.IsDeckNowCable(dev)) text += "\n" + I18n.T("TapDeck 마이크입니다 (사운드보드 · 음성 변조가 섞인 소리, TapDeck 이 꺼져 있으면 조용함). 실제 마이크만 녹음하려면 오디오 › 마이크 › 장치를 바꾸세요.");
            if (_micInfo.Text != text) _micInfo.Text = text;
        }

        void OnTick()
        {
            if (_page == "home") UpdateHome();
            if (_page == "auto") UpdateAutoStatus();
        }

        void OnClipSaved(SaveResult r)
        {
            if (IsDisposed) return;
            BeginInvoke((Action)(() =>
            {
                if (_page == "home") ShowPage("home");
                else if (_page == "clips") RefreshClips();
            }));
        }

        // ═════════════════════════════════════════════════════════════
        //  홈
        // ═════════════════════════════════════════════════════════════
        Label _homeState, _homeDetail, _homeBufText;
        TProgress _homeBar;
        TButton _homeToggle, _homeRec, _homeRecPause, _homeRecStop;
        Label _homeRecText;
        FlowLayoutPanel _homeHeld; string _heldSig;

        /// <summary>단축키로 잡아 둔 장면마다 단추 하나 (누르면 고르기 창)</summary>
        void FillHeld()
        {
            if (_homeHeld == null || _homeHeld.IsDisposed) return;
            string sig = string.Join("|", _app.Held.Select(h => h.Label)); if (sig == _heldSig) return; _heldSig = sig;
            foreach (Control k in _homeHeld.Controls.Cast<Control>().ToList()) { _homeHeld.Controls.Remove(k); k.Dispose(); }
            if (_app.Held.Count == 0)
            {
                string key = HotkeyWindow.HotkeyText((Keys)_app.Settings.HotkeyHoldKeys); var tip = L.Text((_app.Settings.HotkeyHoldKeys & 0xFFFF) == 0 ? "저장하기 전에 버퍼를 펼쳐 보고 남길 곳만 고릅니다." : $"게임 중에는 {key} 로 잡아 뒀다가 나중에 고르세요.", true, 420);
                tip.Margin = new Padding(T.Dpi(4), T.Dpi(8), 0, 0); _homeHeld.Controls.Add(tip); return;
            }
            foreach (var h in _app.Held.ToList()) { var b = new TButton(h.At.ToString("HH:mm:ss") + " · " + I18n.T($"{h.Reel.Seconds:0}초"), BtnKind.Primary, "\uE840") { Margin = new Padding(0, 0, T.Dpi(6), T.Dpi(4)) }; b.Click += (s, e) => _app.ShowPicker(h); _homeHeld.Controls.Add(b); }
            var drop = new TButton("버리기", BtnKind.Ghost, "\uE74D") { Margin = new Padding(0, 0, 0, T.Dpi(4)) }; drop.Click += (s, e) => { _app.DropHeld(); FillHeld(); }; _homeHeld.Controls.Add(drop);
        }
        Panel _stateDot;

        void BuildHome(FlowLayoutPanel f)
        {
            var t = T.Cur;
            // ── 머리글: 로고 · 이름 · 버전 · 업데이트 로그 · GitHub · 처음이신가요? · 다시 시작 · 강제 종료 ──
            var hc = Card(f, null);
            var logo = new PictureBox { Image = Brand.Logo(T.Dpi(56)), SizeMode = PictureBoxSizeMode.Zoom, Size = new Size(T.Dpi(56), T.Dpi(56)), BackColor = Color.Transparent, Margin = new Padding(0, T.Dpi(2), T.Dpi(14), 0) };
            var name = new Label { Text = "Rewynd", AutoSize = true, Font = t.Huge, ForeColor = t.Text, BackColor = Color.Transparent, Margin = Padding.Empty };
            var ver = L.Text("리플레이 녹화 · v" + ApiServer.Version + (Program.Profile.Length > 1 ? " · 프로필 " + Program.Profile.Substring(1) : ""), true);
            var help = new TButton("처음이신가요?", BtnKind.Primary, "\uE897");
            help.Click += (s, e) => _app.ShowSetup();
            var log = new TButton("업데이트 로그", BtnKind.Normal, "\uE81C");
            log.Click += (s, e) => { using (var cf = new ChangelogForm()) cf.ShowDialog(this); };
            var restart = new TButton("다시 시작", BtnKind.Normal, "\uE72C");
            restart.Click += (s, e) => _app.Restart(this);
            var quit = new TButton("강제 종료", BtnKind.Danger, "\uE7E8");
            quit.Click += (s, e) => _app.ForceQuit(this);
            var lastU = UpdateCheck.Last;
            var upd = new TButton(lastU != null && lastU.Newer ? I18n.T("새 버전 v") + lastU.Ver.ToString(3) : I18n.T("업데이트 확인"), lastU != null && lastU.Newer ? BtnKind.Primary : BtnKind.Normal, "\uE895");
            upd.Click += (s, e) => _app.ShowUpdate(this, lastU != null && lastU.Newer ? lastU : null);
            var hbtn = new List<Control> { help, log, upd };
            string gh = Brand.GitHubRepo(_app.Settings);
            if (gh != null)
            {
                var git = new TButton("GitHub", BtnKind.Normal, "\uE774");
                git.Click += (s, e) => { try { Process.Start(gh); } catch { } };
                hbtn.Add(git);
            }
            hbtn.Add(restart); hbtn.Add(quit);
            var hrow = L.Row(hbtn.ToArray());
            foreach (Control b in hrow.Controls) b.Margin = new Padding(0, 0, T.Dpi(6), 0);
            var brand = L.Row(logo, L.Stack(name, ver));
            Span(hc, brand);
            hrow.Margin = new Padding(0, T.Dpi(10), 0, 0);
            Span(hc, hrow);

            // ── 상태 · 저장 ──
            var c = Card(f, null);
            var top = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Color.Transparent, Margin = Padding.Empty };
            _stateDot = new Panel { Size = new Size(T.Dpi(16), T.Dpi(16)), Margin = new Padding(0, T.Dpi(10), T.Dpi(10), 0), BackColor = Color.Transparent };
            _stateDot.Paint += (s, e) =>
            {
                Theme.HQ(e.Graphics);
                var st = _app.Engine.Running ? _app.Engine.State : EngineState.Stopped;
                Color col = st == EngineState.Buffering ? t.Rec : st == EngineState.Error ? t.Danger : st == EngineState.Stopped ? t.SubText : t.Warn;
                using (var b = new SolidBrush(col)) e.Graphics.FillEllipse(b, 1, 1, T.Dpi(14), T.Dpi(14));
            };
            _homeState = new Label { AutoSize = true, Font = t.Header, ForeColor = t.Text, BackColor = Color.Transparent, Margin = Padding.Empty };
            top.Controls.Add(_stateDot);
            top.Controls.Add(_homeState);
            Span(c, top);
            _homeDetail = L.Text("", true, 800);
            Span(c, _homeDetail);
            _homeBar = new TProgress(560) { Margin = new Padding(0, T.Dpi(10), 0, T.Dpi(2)) };
            Span(c, _homeBar);
            _homeBufText = L.Text("", true);
            Span(c, _homeBufText);
            // 녹화 화면 미리 보기 (설정 › 캡처 대상에서 켬, 기본 꺼짐)
            if (_app.Settings.Preview)
            {
                var pv = new PictureBox { SizeMode = PictureBoxSizeMode.Zoom, Size = new Size(T.Dpi(480), T.Dpi(270)), BackColor = Color.Black, Margin = new Padding(0, T.Dpi(10), 0, T.Dpi(2)) };
                long seen = -1;
                var tm = new Timer { Interval = 200 };
                tm.Tick += (s, e) =>
                {
                    if (!pv.Visible || !Visible || WindowState == FormWindowState.Minimized) return;
                    long q = System.Threading.Interlocked.Read(ref PreviewPipe.Seq);
                    var jpg = PreviewPipe.Latest;
                    if (q == seen) return;
                    seen = q;
                    if (jpg == null) return;
                    try
                    {
                        var img = Image.FromStream(new System.IO.MemoryStream(jpg));
                        var old = pv.Image; pv.Image = img; old?.Dispose();
                    }
                    catch { }
                };
                tm.Start();
                pv.Disposed += (s, e) => { tm.Dispose(); pv.Image?.Dispose(); };
                Span(c, pv);
            }

            // 저장 버튼: 단축키를 흉내 내지 않고 저장 기능을 바로 부른다. 길이는 버튼 옆에서 직접 입력 (단축키 설정과 따로)
            TNumber SecBox(int v, Action<int> set)
            {
                var n = new TNumber(1, 300, 72) { Increment = 5 };
                n.Value = Math.Max(1, Math.Min(300, v));
                n.ValueChanged += (s, e) => { set((int)n.Value); _app.Settings.Save(); };
                return n;
            }
            var numSave = SecBox(_app.Settings.BtnSaveSeconds, v => { _app.Settings.BtnSaveSeconds = v; _s.BtnSaveSeconds = v; });
            var numShort = SecBox(_app.Settings.BtnShortSeconds, v => { _app.Settings.BtnShortSeconds = v; _s.BtnShortSeconds = v; });
            var btnSave = new TButton("리플레이 저장", BtnKind.Primary, "\uE74E");
            btnSave.Click += (s, e) => _app.SaveReplay((int)numSave.Value);
            var btnShort = new TButton("짧게 저장", BtnKind.Normal, "\uE916");
            btnShort.Click += (s, e) => _app.SaveReplay((int)numShort.Value);
            _homeToggle = new TButton(_app.Engine.Running ? "버퍼 일시정지" : "버퍼 시작", BtnKind.Normal, _app.Engine.Running ? "\uE769" : "\uE768");
            _homeToggle.Click += (s, e) => { _app.ToggleBuffer(); UpdateHome(); };
            var btnFolder = new TButton("저장 폴더", BtnKind.Normal, "\uE838");
            btnFolder.Click += (s, e) => _app.OpenSaveFolder();
            var btnClips = new TButton("클립 보관함", BtnKind.Normal, "\uE8B2");
            btnClips.Click += (s, e) => ShowPage("clips");
            var saveRow = L.Row(btnSave, numSave, Unit("초"), new Label { Width = T.Dpi(18), BackColor = Color.Transparent }, btnShort, numShort, Unit("초"));
            saveRow.Margin = new Padding(0, T.Dpi(12), 0, 0);
            Span(c, saveRow);
            var btnLayout = new TButton("레이아웃 편집", BtnKind.Normal, "\uE8A9");
            btnLayout.Click += (s, e) => EditLayout();
            var actions = L.Row(_homeToggle, btnFolder, btnClips, btnLayout);
            actions.Margin = new Padding(0, T.Dpi(8), 0, 0);
            Span(c, actions);
            // 되감아 고르기 · 잡아 둔 장면 · 저장할 때 붙일 메모
            var pick = new TButton("되감아 고르기", BtnKind.Normal, "\uE7A7");
            pick.Click += (s, e) => _app.ShowPicker();
            _homeHeld = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, BackColor = Color.Transparent, Margin = Padding.Empty, MaximumSize = new Size(T.Dpi(560), 0) };
            _heldSig = null;
            var pickRow = L.Row(pick, _homeHeld); pickRow.Margin = new Padding(0, T.Dpi(8), 0, 0);
            Span(c, pickRow);
            var note = new TInput(250) { Text = _app.NextNote }; note.Box.MaxLength = ClipNotes.MaxText; note.Box.TextChanged += (s, e) => _app.NextNote = ClipNotes.Clean(note.Text);
            var dots = new ColorDots { Value = _app.NextColor }; dots.ValueChanged += (s, e) => _app.NextColor = dots.Value;
            var noteRow = L.Row(L.Text("클립에 붙일 메모"), note, dots); noteRow.Margin = new Padding(0, T.Dpi(8), 0, 0);
            Span(c, noteRow);
            Span(c, L.Text("적어 두면 지울 때까지 저장하는 클립마다 붙습니다. 클립 보관함에서 메모와 색으로 찾을 수 있습니다.", true, 760));
            // 녹화: 녹화 시작 · 일시정지(이어서 녹화) · 녹화 종료 (리플레이와 같은 화면 · 음질, 종료하면 저장 폴더에 파일)
            _homeRec = new TButton("녹화 시작", BtnKind.Danger, "\uE7C8");
            _homeRec.Click += (s, e) => { _app.RecordStart(); UpdateHome(); };
            _homeRecPause = new TButton(I18n.En ? "Pause" : "일시정지", BtnKind.Normal, "\uE769");
            _homeRecPause.Click += (s, e) => { _app.RecordPause(); UpdateHome(); };
            _homeRecStop = new TButton("녹화 종료", BtnKind.Normal, "\uE71A");
            _homeRecStop.Click += (s, e) => { _app.RecordStop(); UpdateHome(); };
            _homeRecText = new Label { AutoSize = true, ForeColor = t.SubText, BackColor = Color.Transparent, Margin = new Padding(T.Dpi(6), T.Dpi(8), 0, 0) };
            var recRow = L.Row(_homeRec, _homeRecPause, _homeRecStop, _homeRecText);
            recRow.Margin = new Padding(0, T.Dpi(8), 0, 0);
            Span(c, recRow);
            var hk = L.Text("단축키: 저장 " + HotkeyWindow.HotkeyText((Keys)_app.Settings.HotkeyKeys) + "  ·  짧게 저장 " + HotkeyWindow.HotkeyText((Keys)_app.Settings.HotkeyShortKeys)
                            + "  ·  버퍼 켜기/끄기 " + HotkeyWindow.HotkeyText((Keys)_app.Settings.HotkeyToggleKeys)
                            + "\n녹화 시작/종료 " + HotkeyWindow.HotkeyText((Keys)_app.Settings.HotkeyRecordKeys) + "  ·  녹화 일시정지 " + HotkeyWindow.HotkeyText((Keys)_app.Settings.HotkeyRecordPauseKeys) + "   (저장 · 단축키 에서 변경)", true, 800);
            hk.Margin = new Padding(0, T.Dpi(8), 0, 0);
            Span(c, hk);

            // ── 최근 클립 ──
            var rc = Card(f, "최근 클립");
            var clips = ClipLibrary.Scan(_app.Settings, 6);
            if (clips.Count == 0) Span(rc, L.Text("아직 저장한 클립이 없습니다. 게임 중에 저장 단축키를 눌러 보세요.", true));
            else
            {
                // 줄 수를 카드의 실제 폭으로 직접 계산한다. 자동 크기 + 줄바꿈 FlowLayoutPanel 은 표(TableLayoutPanel)가
                // 좁은 폭으로 재서 한 줄에 하나씩(6줄) 높이를 잡아, 최근 클립 아래에 큰 빈 칸이 생겼다
                var strip = new FlowLayoutPanel { AutoSize = false, WrapContents = true, BackColor = Color.Transparent, Margin = Padding.Empty };
                foreach (var clip in clips) strip.Controls.Add(ClipTile(clip, T.Dpi(200)));
                void FitStrip()
                {
                    if (strip.Controls.Count == 0 || strip.IsDisposed) return;
                    var tile = strip.Controls[0];
                    int tw = tile.Width + tile.Margin.Horizontal, th = tile.Height + tile.Margin.Vertical;
                    int w = Math.Max(tw, Math.Min(T.Dpi(900), rc.Width - rc.Padding.Horizontal));
                    int per = Math.Max(1, w / tw), rows = (strip.Controls.Count + per - 1) / per;
                    var sz = new Size(per * tw, rows * th);
                    if (strip.Size != sz) { strip.MinimumSize = strip.MaximumSize = Size.Empty; strip.Size = sz; strip.MinimumSize = strip.MaximumSize = sz; }
                }
                rc.SizeChanged += (s, e) => FitStrip();
                FitStrip();
                Span(rc, strip);
            }

            // ── 빠른 설정 ──
            var q = Card(f, "빠른 설정", "여기서 바꾼 값은 아래 [적용]을 눌러야 반영됩니다.");
            var segT = new TSegment("모니터", "특정 창", "게임 자동 감지");
            segT.SelectedIndex = (int)_s.Target;
            segT.SelectedIndexChanged += (s, e) => { _s.Target = (TargetKind)segT.SelectedIndex; MarkDirty(); if (_s.Target == TargetKind.Window) ShowPage("capture"); };
            Row(q, "캡처 대상", segT);
            var segQ = new TSegment("필수", "권장", "상향");
            segQ.SelectedIndex = _s.BitPreset == BitratePreset.Custom ? -1 : (int)_s.BitPreset;
            segQ.SelectedIndexChanged += (s, e) => { _s.BitPreset = (BitratePreset)segQ.SelectedIndex; MarkDirty(); };
            Row(q, "화질", segQ);
            // 리플레이 길이: 5초~5분 자유롭게 (1초 단위, 휠은 5초). 슬라이더 폭 = 바로 가기 버튼 줄 폭
            string LenText(int v) => v < 60 ? v + "초" : v % 60 == 0 ? (v / 60) + "분" : $"{v / 60}분 {v % 60}초";
            var lenQuick = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, BackColor = Color.Transparent, Margin = Padding.Empty };
            var lenSl = new TSlider(5, 300, 360) { Format = LenText };
            foreach (int v in new[] { 15, 30, 60, 120, 180, 300 })
            {
                var b = new TButton(LenText(v), BtnKind.Ghost, "") { Margin = new Padding(0, 0, T.Dpi(4), 0) };
                b.Click += (s, e) => lenSl.Value = v;
                lenQuick.Controls.Add(b);
            }
            lenSl.Width = Math.Max(lenSl.Width, lenQuick.PreferredSize.Width - T.Dpi(4));
            lenSl.Value = Math.Max(5, Math.Min(300, _s.ReplaySeconds));
            lenSl.ValueChanged += (s, e) => { _s.ReplaySeconds = lenSl.Value; MarkDirty(); };
            Row(q, "리플레이 길이", L.Stack(lenSl, lenQuick));
            // 녹화 방식: OBS 처럼 버퍼 유지 / NVIDIA·ReLive 처럼 저장 후 새로 시작
            var segMode = new TSegment("버퍼 유지 (OBS)", "저장 후 새로 시작 (NVIDIA·ReLive)");
            segMode.SelectedIndex = _s.CutAfterSave ? 1 : 0;
            segMode.SelectedIndexChanged += (s, e) => { _s.ReplayMode = segMode.SelectedIndex == 1 ? "cut" : "keep"; MarkDirty(); };
            Row(q, "녹화 방식", segMode);
            // 녹화 프리셋 (녹화 화질 페이지와 같은 값)
            var presets = QualityPresets.All(_s).ToList();
            var curP = QualityPresets.Current(_s);
            var pItems = presets.Select(p => (object)(p.Name + "  ·  " + p.Summary)).ToList();
            int pSel = curP == null ? presets.Count : presets.FindIndex(p => p.Name == curP.Name && p.User == curP.User);
            pItems.Add("직접 설정");
            var pCombo = new TCombo(420);
            foreach (var it in pItems) pCombo.Items.Add(it);
            pCombo.SelectedIndex = Math.Max(0, pSel);
            pCombo.SelectedIndexChanged += (s, e) => { if (pCombo.SelectedIndex < presets.Count) { QualityPresets.Apply(_s, presets[pCombo.SelectedIndex]); MarkDirty(); } };
            Row(q, "녹화 프리셋", pCombo);
            Row(q, "자동 클립", Switch("게임 이벤트(킬 · 골 · 승리 등)에서 자동 저장 — 지원 게임은 '자동 클립' 탭", _s.AutoClip, v => _s.AutoClip = v));

            // ── 녹음 믹서: 바로 적용 ([적용] 필요 없음) ──
            var mx = Card(f, "녹음 믹서", "녹화에 들어가는 소리의 음량입니다. 바로 적용되고, TapDeck(태블릿)의 Rewynd 탭에서도 조절할 수 있습니다.");
            _mixRows.Clear();
            foreach (var ch in RecMixer.Channels())
            {
                string id = (string)ch["id"];
                var sl = new TSlider(0, 200, 300) { Value = (int)ch["volume"] };
                var mute = new TCheck("음소거") { Checked = (bool)ch["muted"] };
                var meter = new TProgress(300) { BarColor = t.Good, Margin = new Padding(0, T.Dpi(2), 0, T.Dpi(4)) };
                sl.ValueChanged += (s, e) => { if (!_mixSync) RecMixer.Set(id, sl.Value, null); };
                mute.CheckedChanged += (s, e) => { if (!_mixSync) RecMixer.Set(id, null, mute.Checked); };
                if (id == "mic")
                {
                    _micInfo = L.Text("", true, 520);
                    Row(mx, (string)ch["label"] + ((bool)ch["enabled"] ? "" : " (녹음 꺼짐)"), L.Stack(L.Row(sl, mute), meter, _micInfo));
                    _micMeter = meter;
                }
                else Row(mx, (string)ch["label"] + ((bool)ch["enabled"] ? "" : " (녹음 꺼짐)"), L.Stack(L.Row(sl, mute), meter));
                _mixRows[id] = (sl, mute, meter);
            }
            UpdateHome();
        }

        void UpdateHome()
        {
            if (_homeState == null || _homeState.IsDisposed || _page != "home") return;
            var e = _app.Engine;
            var st = e.Running ? e.State : EngineState.Stopped;
            _homeState.Text = st == EngineState.Buffering ? "리플레이 버퍼 동작 중" : st == EngineState.Stopped ? "일시정지됨" : st == EngineState.Error ? "문제가 있습니다" : st == EngineState.Waiting ? "대상을 기다리는 중" : "시작하는 중…";
            string detail = st == EngineState.Buffering
                ? $"대상: {e.TargetName}{(e.TargetIsGame ? " (게임)" : "")}   ·   {e.ActiveEncoder}   ·   {e.ActiveResolution}   ·   {e.ActiveBitrateKbps / 1000.0:0.#} Mbps\n오디오: {(string.IsNullOrEmpty(e.ActiveAudio) ? "없음" : e.ActiveAudio)}"
                : e.StatusText;
            if (_homeDetail.Text != detail) _homeDetail.Text = detail;
            double buf = e.Buffer.BufferedSeconds;
            _homeBar.Value = st == EngineState.Buffering ? buf / Math.Max(1, _app.Settings.ReplaySeconds) : 0;
            _homeBar.BarColor = T.Cur.Rec;
            _homeBufText.Text = $"버퍼 {buf:0}/{_app.Settings.ReplaySeconds}초 · 메모리 {e.Buffer.TotalBytes / 1048576.0:0} MB";
            _homeToggle.Text = e.Running ? "버퍼 일시정지" : "버퍼 시작";
            _homeToggle.Icon = e.Running ? "" : "";
            _homeToggle.Fit();
            var rs = _app.Rec.State;
            _homeRec.Enabled = rs == RecState.Off;
            _homeRecStop.Enabled = rs == RecState.On || rs == RecState.Paused;
            _homeRecPause.Text = rs == RecState.Paused ? "이어서 녹화" : I18n.En ? "Pause" : "일시정지";   // 표의 '일시정지' 는 상태(Paused) 뜻
            _homeRecPause.Icon = rs == RecState.Paused ? "\uE768" : "\uE769";
            _homeRecPause.Enabled = rs == RecState.On || rs == RecState.Paused;
            _homeRecPause.Fit();
            string rt = _app.RecText ?? "버퍼와 같은 화면 · 소리를 처음부터 끝까지 녹화합니다 (녹화 종료를 누르면 저장 폴더에 파일)";
            if (_homeRecText.Text != rt) _homeRecText.Text = rt;
            _homeRecText.ForeColor = rs == RecState.On && !_app.Rec.Waiting ? T.Cur.Rec : T.Cur.SubText;
            FillHeld();
            _stateDot.Invalidate();
        }

        /// <summary>썸네일 타일 (홈·클립 공용). 클릭하면 재생.</summary>
        Control ClipTile(ClipInfo clip, int w, Action<Panel> onClick = null)
        {
            var t = T.Cur;
            int h = w * 9 / 16;
            var p = new Panel { Size = new Size(w, h + T.Dpi(44)), Margin = new Padding(0, 0, T.Dpi(10), T.Dpi(10)), Cursor = Cursors.Hand, BackColor = Color.Transparent, Tag = clip };
            Image img = null;
            bool hover = false;
            p.Paint += (s, e) =>
            {
                var g = e.Graphics; Theme.HQ(g);
                var r = new RectangleF(0.5f, 0.5f, w - 1, h - 1);
                using (var path = Theme.RoundRect(r, Math.Max(2, t.CardRadius / 1.5f)))
                {
                    using (var b = new SolidBrush(Color.FromArgb(30, 30, 34))) g.FillPath(b, path);
                    if (img != null) { var clipR = g.Clip; g.SetClip(path); g.DrawImage(img, new Rectangle(0, 0, w, h)); g.Clip = clipR; }
                    using (var pen = new Pen(hover ? t.Accent : t.Border, hover ? 2 : 1)) g.DrawPath(pen, path);
                }
                string dur = clip.Duration > 0 ? ClipLibrary.Clock(clip.Duration) : "";
                if (dur.Length > 0)
                {
                    var sz = TextRenderer.MeasureText(I18n.T(dur), t.Small);
                    var br = new Rectangle(w - sz.Width - T.Dpi(10), h - sz.Height - T.Dpi(8), sz.Width + T.Dpi(4), sz.Height + 2);
                    using (var b = new SolidBrush(Color.FromArgb(170, 0, 0, 0))) g.FillRectangle(b, br);
                    TextRenderer.DrawText(g, I18n.T(dur), t.Small, br, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                }
                if (!string.IsNullOrEmpty(clip.Tag) || clip.Kills > 0)
                {
                    string tg = clip.Kills > 0 ? $"킬 책갈피 {clip.Kills}개" : TrayApp.TagName(clip.Tag);
                    var sz = TextRenderer.MeasureText(I18n.T(tg), t.Small);
                    var br = new Rectangle(T.Dpi(6), T.Dpi(6), sz.Width + T.Dpi(6), sz.Height + 2);
                    using (var b = new SolidBrush(t.Accent)) g.FillRectangle(b, br);
                    TextRenderer.DrawText(g, I18n.T(tg), t.Small, br, t.AccentText, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                }
                // 색 표시: 그림 아래쪽 띠. 메모가 있으면 파일 이름 대신 메모
                if (clip.Color > 0) using (var b = new SolidBrush(ClipNotes.Rgb_(clip.Color))) g.FillRectangle(b, T.Dpi(4), h - T.Dpi(5), w - T.Dpi(8), T.Dpi(4));
                bool noted = clip.Note.Length > 0;
                TextRenderer.DrawText(g, noted ? clip.Note : I18n.T(clip.Name), noted ? t.Bold : t.Font, new Rectangle(0, h + T.Dpi(4), w, T.Dpi(20)), t.Text, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
                TextRenderer.DrawText(g, I18n.T((string.IsNullOrEmpty(clip.Game) ? "" : clip.Game + " · ") + clip.Created.ToString("MM-dd HH:mm") + " · " + (clip.Size / 1048576.0).ToString("0.0") + "MB"),
                    t.Small, new Rectangle(0, h + T.Dpi(24), w, T.Dpi(18)), t.SubText, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
            };
            p.MouseEnter += (s, e) => { hover = true; p.Invalidate(); };
            p.MouseLeave += (s, e) => { hover = false; p.Invalidate(); };
            if (onClick == null) p.Click += (s, e) => OpenClip(clip.Path);
            else { p.Click += (s, e) => onClick(p); p.DoubleClick += (s, e) => OpenClip(clip.Path); }
            var settings = _app.Settings;
            System.Threading.Tasks.Task.Run(() => ClipLibrary.Thumbnail(settings, clip)).ContinueWith(task =>
            {
                if (p.IsDisposed || task.Result == null) return;
                try { using (var fs = File.OpenRead(task.Result)) img = Image.FromStream(fs); } catch { }
                p.Invalidate();
            }, System.Threading.Tasks.TaskScheduler.FromCurrentSynchronizationContext());
            p.Disposed += (s, e) => img?.Dispose();
            return p;
        }

        /// <summary>빠른 공유 · 편집 창 (클립 보관함 · 홈 · 저장 알림에서)</summary>
        public void OpenEditor(string path, double at = 0)
        {
            if (!File.Exists(path)) return;
            using (var d = new ClipEditor(_app.Settings, path, at))
            {
                d.ShowDialog(this);
                if (d.ResultPath != null && _page == "clips") RefreshClips();
            }
        }

        static void OpenClip(string path)
        {
            try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); } catch { }
        }

        // ═════════════════════════════════════════════════════════════
        //  오버레이 · 알림
        // ═════════════════════════════════════════════════════════════
        void BuildOverlay(FlowLayoutPanel f)
        {
            PageHeader(f, "오버레이 · 알림", "저장하면 게임 화면 위에 잠깐 표시됩니다 (테두리 없는 창/창 모드 게임에서 보임). 알림 · 오버레이는 녹화에 찍히지 않습니다.");
            var c = Card(f, "저장 알림");
            Row(c, "모양", Combo(300, _s.Overlay ? _s.OverlayStyle : 3, v => { _s.Overlay = v != 3; if (v != 3) _s.OverlayStyle = v; }, OverlayToast.StyleNames));
            var posName = L.Text(OverlayToast.PosNames[Math.Max(0, Math.Min(8, _s.OverlayPos))], false);
            var pick = new PosPicker(_s.OverlayPos);
            pick.SelectedChanged += (s, e) =>
            {
                int v = pick.Selected, col = v % 3, row = v / 3;
                _s.OverlayPos = v;
                _s.OverlayCorner = (row == 2 ? 2 : 0) + (col == 2 ? 1 : 0);   // 예전 버전과 맞춤 (가장 가까운 모서리)
                posName.Text = I18n.T(OverlayToast.PosNames[v]);
                MarkDirty();
            };
            Row(c, "위치", L.Row(pick, L.Stack(posName, L.Text("화면 그림에서 칸을 누르세요.\n게임이 떠 있는 모니터에 표시됩니다.", true, 260))));
            Row(c, "표시 시간", L.Row(Number(1, 15, _s.OverlaySeconds, v => _s.OverlaySeconds = v), Unit("초")));
            Row(c, "녹화 표시", Switch("버퍼가 동작하는 동안 작은 REPLAY 표시를 띄움", _s.RecIndicator, v => _s.RecIndicator = v));
            var test = new TButton("미리 보기", BtnKind.Normal, "");
            test.Click += (s, e) =>
            {
                if (!_s.Overlay) { Msg("알림 모양이 '표시 안 함' 입니다."); return; }
                var toast = new OverlayToast();
                toast.ShowToast("리플레이 저장됨 · 30초", "미리 보기 · " + T.Cur.Name + " 테마", T.Cur.Rec, _s.OverlayPos, Math.Max(1, _s.OverlaySeconds), Screen.FromControl(this), _s.OverlayStyle);
                var tm = new Timer { Interval = Math.Max(1, _s.OverlaySeconds) * 1000 + 800 };
                tm.Tick += (o, a) => { tm.Dispose(); toast.Dispose(); };
                tm.Start();
            };
            Row(c, "", test);

            var n = Card(f, "알림 · 소리");
            Row(n, "알림", Switch("알림을 '표시 안 함' 으로 두면 Windows 알림으로 표시", _s.NotifyOnSave, v => _s.NotifyOnSave = v));
            Row(n, "효과음", Switch("저장 시 효과음", _s.SoundOnSave, v => _s.SoundOnSave = v));

            var pk = Card(f, "방금 것 다시", "단축키를 누르면 마지막 몇 초를 게임 위에 작게 다시 보여 줍니다");
            Row(pk, "단축키", L.Row(HotkeyInput((Keys)_s.HotkeyPeekKeys, k => _s.HotkeyPeekKeys = (int)k), Unit("보는 중에 한 번 더 = 느리게, 또 누르면 닫기")));
            Row(pk, "길이", L.Row(Number(3, 30, _s.PeekSeconds, v => _s.PeekSeconds = v, 110), Unit("초")));
            var pkPos = new PosPicker(_s.PeekPos); pkPos.SelectedChanged += (s, e) => { _s.PeekPos = pkPos.Selected; MarkDirty(); };
            Row(pk, "보여 줄 자리", pkPos);
            Row(pk, "크기", Combo(160, _s.PeekSize, v => _s.PeekSize = v, "작게", "보통", "크게"));
            Span(pk, L.Text("소리 없이 보여 주고, 클릭은 게임으로 그대로 지나갑니다. 녹화에는 찍히지 않습니다. 전체 화면 전용(독점) 모드인 게임에서는 보이지 않을 수 있으니 테두리 없는 창 모드로 바꿔 보세요.", true, 760));
            var o2 = Card(f, "Rewynd 오버레이", "단축키로 게임 위에 여는 작은 패널 · 저장 · 최근 클립 · 녹음 믹서 · 빠른 설정 · 종료 · 다시 시작");
            Row(o2, "사용", Switch("Rewynd 오버레이 켜기 (기본 꺼짐)", _s.Panel, v => _s.Panel = v));
            Row(o2, "단축키", L.Row(HotkeyInput((Keys)_s.PanelKeys, k => _s.PanelKeys = (int)k), Unit("한 번 더 누르거나 Esc 로 닫기")));
            Row(o2, "뒤 화면", L.Row(Combo(240, _s.PanelBackdrop, v => _s.PanelBackdrop = v, OverlayPanel.BackdropNames), Unit("오버레이가 열린 동안")));
            var items = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Color.Transparent, Margin = Padding.Empty };
            foreach (var (key, name) in OverlayPanel.Items)
            {
                string k = key;
                items.Controls.Add(Switch(name, _s.PanelHas(k), v => _s.PanelItems = ListToggle(_s.PanelItems, k, v)));
            }
            Row(o2, "보일 칸", items);
            var sets = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Color.Transparent, Margin = Padding.Empty };
            foreach (var (key, name, restart) in OverlayPanel.QuickSettings)
            {
                string k = key;
                sets.Controls.Add(Switch(name + (restart ? " ↻" : ""), _s.PanelSet(k), v => _s.PanelSettings = ListToggle(_s.PanelSettings, k, v)));
            }
            sets.Controls.Add(L.Text("빠른 설정 칸에서 바꿀 수 있는 설정입니다. ↻ 는 바꾸면 리플레이 버퍼가 새로 시작됩니다.", true, 460));
            Row(o2, "바꿀 수 있는 설정", sets);
            var tryIt = new TButton("지금 열어 보기", BtnKind.Normal, "");
            tryIt.Click += (s, e) => _app.OpenPanel(_s);
            Row(o2, "", L.Row(tryIt, Unit("편집 중인 칸 구성으로 열림 (적용하지 않아도)")));
        }

        /// <summary>쉼표 목록에 넣기 · 빼기</summary>
        static string ListToggle(string list, string key, bool on)
        {
            var l = (list ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => x.Length > 0 && x != key).ToList();
            if (on) l.Add(key);
            return string.Join(",", l);
        }

        /// <summary>오버레이에서 바꾼 설정: 그 항목만 이 창의 값에도 적용하고 지금 페이지를 다시 그림 (편집 중인 다른 값은 그대로)</summary>
        internal void SyncFrom(List<Action<AppSettings>> changes)
        {
            foreach (var ch in changes) ch(_s);
            if (_page != null) ShowPage(_page);
        }

        // ═════════════════════════════════════════════════════════════
        //  연동 · 공유
        // ═════════════════════════════════════════════════════════════
        void BuildLink(FlowLayoutPanel f)
        {
            var t = T.Cur;
            PageHeader(f, "연동 · 공유", "TapDeck(태블릿 컴패니언 앱)와 연결하고, 클립을 디스코드로 바로 보냅니다.");
            var c = Card(f, "로컬 API · TapDeck", "이 PC 안에서만 접속할 수 있습니다. TapDeck 호스트가 태블릿으로 중계합니다.");
            Row(c, "API", Switch("로컬 API 켜기 (TapDeck 연동에 필요)", _s.ApiEnabled, v => _s.ApiEnabled = v));
            Row(c, "포트", Number(1024, 65535, _s.ApiPort, v => _s.ApiPort = v, 110));
            var key = new TInput(330) { Text = string.IsNullOrEmpty(_s.ApiKey) ? "(처음 적용 시 생성)" : _s.ApiKey };
            key.Box.ReadOnly = true;
            key.Box.UseSystemPasswordChar = true;
            var show = new TButton("보기", BtnKind.Normal);
            show.Click += (s, e) => key.Box.UseSystemPasswordChar = !key.Box.UseSystemPasswordChar;
            var regen = new TButton("새로 만들기", BtnKind.Normal);
            regen.Click += (s, e) => { _s.ApiKey = ApiServer.NewKey(); key.Text = _s.ApiKey; MarkDirty(); };
            Row(c, "API 키", L.Row(key, show, regen));
            string st = _app.Api.Running ? $"● 동작 중 · http://localhost:{_app.Api.Port}" : (_app.Settings.ApiEnabled ? "⚠ 시작 실패: " + _app.Api.Error : "꺼짐");
            Row(c, "상태", L.Color_(st, _app.Api.Running ? t.Good : t.SubText));
            Span(c, L.Text("TapDeck 호스트는 %APPDATA%\\Rewynd\\api.json 에서 키를 자동으로 읽습니다. 태블릿 앱의 '클립' 탭에서 저장·재생·다듬기를 할 수 있습니다.", true, 760));

            var d = Card(f, "디스코드 공유", "클립 보관함에서 [디스코드로 보내기]를 누르면 웹훅으로 올립니다.");
            Row(d, "웹훅 주소", Input(_s.DiscordWebhook, v => _s.DiscordWebhook = v.Trim(), 460));
            Row(d, "용량 한도", L.Row(Number(1, 500, _s.ShareTargetMB, v => _s.ShareTargetMB = v), Unit("MB (넘으면 자동 압축 · 일반 서버 10MB, 부스트 서버 50MB+)")));
            Span(d, L.Text("웹훅 주소: 디스코드 채널 설정 › 연동 › 웹후크 › 새 웹후크 › 웹후크 URL 복사", true, 760));
        }

        // ═════════════════════════════════════════════════════════════
        //  일반
        // ═════════════════════════════════════════════════════════════
        Label _ffLabel;
        TButton _btnDownload;

        void BuildGeneral(FlowLayoutPanel f)
        {
            PageHeader(f, "일반", null);
            // 언어: 자동(Windows 표시 언어) · 한국어 · English — 고르면 바로 바뀌고 [적용]으로 저장
            string[] langs = { "auto", "ko", "en" };
            var lc = Card(f, "언어 · Language");
            Row(lc, "언어 · Language", L.Stack(
                Combo(240, Math.Max(0, Array.IndexOf(langs, _s.Language ?? "auto")), v =>
                {
                    if (langs[v] == (_s.Language ?? "auto")) return;
                    _s.Language = langs[v]; I18n.Init(langs[v]);
                    BeginInvoke(new Action(() => { Invalidate(true); ShowPage("general"); }));
                }, "자동 (Windows 언어)", "한국어", "English"),
                L.Text("[적용]을 누르면 저장됩니다. 트레이 메뉴 등 일부는 다시 열면 바뀝니다.", true)));
            // 화면 배율 (PPI): Windows 배율 위에 더 곱한다 — 큰 모니터에서 글자 · 버튼이 작게 보일 때
            var sc = Card(f, "화면 배율 (PPI)");
            int curPct = _app.Settings.UiScalePercent <= 0 ? 100 : _app.Settings.UiScalePercent;
            int sel = Array.IndexOf(T.UiScales, curPct); if (sel < 0) sel = Array.IndexOf(T.UiScales, 100);
            Row(sc, "창 크기", L.Stack(
                Combo(240, sel, v =>
                {
                    int pct = T.UiScales[v];
                    if (pct == (_app.Settings.UiScalePercent <= 0 ? 100 : _app.Settings.UiScalePercent)) return;
                    _app.SetUiScale(pct);
                    _s.UiScalePercent = pct;
                    BeginInvoke((Action)(() => _app.RebuildForm(this, "general", _dirty ? _s : null, true)));
                }, T.UiScales.Select(p => (object)(p == 100 ? "100% (기본)" : p + "%")).ToArray()),
                L.Text($"글자 · 버튼 · 창 크기를 함께 키웁니다. 고르면 바로 바뀌고 저장됩니다. 지금 모니터: Windows 배율 {(int)Math.Round(T.SystemDpi * T.MonScale / 96f * 100)}% × {curPct}%", true)));
            var c = Card(f, "백그라운드 실행", "창을 닫아도 트레이(작업 표시줄 오른쪽)에서 계속 동작합니다. 완전히 끄려면 트레이 아이콘 › 종료.");
            Row(c, "Windows 시작 시", L.Stack(
                Combo(380, Math.Max(0, Array.IndexOf(StartupManager.Modes, _s.StartupMode)), v => _s.StartupMode = StartupManager.Modes[v],
                    StartupManager.Modes.Select(m => (object)StartupManager.Label(m)).ToArray()),
                L.Text("관리자 권한이면 관리자로 실행된 게임도 단축키·캡처가 됩니다. 'UAC 창 없음'은 작업 스케줄러에 등록합니다 (적용할 때 한 번만 확인). Windows 서비스는 화면 캡처를 할 수 없어 이 방식을 씁니다.", true)));
            Row(c, "시작할 때", L.Stack(
                Combo(380, Math.Max(0, Array.IndexOf(StartupManager.Views, _s.StartupView)), v => _s.StartupView = StartupManager.Views[v],
                    StartupManager.Views.Select(m => (object)StartupManager.ViewLabel(m)).ToArray()),
                L.Text("Windows 시작 시 자동으로 켜질 때 창을 띄울지, 트레이로 최소화해 둘지 정합니다. 알림 ON 이면 백그라운드에서 실행 중이라고 한 번 알려 줍니다.", true)));
            Row(c, "버퍼", Switch("프로그램 시작 시 바로 리플레이 버퍼 시작", _s.AutoStartBuffer, v => _s.AutoStartBuffer = v));

            var ff = Card(f, "FFmpeg (캡처·인코딩 엔진)", "FFmpeg 8.1 이상이 필요합니다 (Windows.Graphics.Capture 기반 gfxcapture 포함).");
            var txt = Input(_s.FfmpegPath, v => _s.FfmpegPath = v.Trim().Trim('"'), 380);
            var browse = new TButton("찾아보기", BtnKind.Normal);
            browse.Click += (s, e) =>
            {
                using (var d = new OpenFileDialog { Filter = "ffmpeg.exe|ffmpeg.exe|실행 파일|*.exe", Title = "ffmpeg.exe 선택" })
                    if (d.ShowDialog(this) == DialogResult.OK) txt.Text = d.FileName;
            };
            Row(ff, "ffmpeg.exe", L.Row(txt, browse));
            _btnDownload = new TButton("자동 다운로드 (약 200MB)", BtnKind.Normal, "");
            _ffLabel = L.Text("", true, 700);
            _btnDownload.Click += async (s, e) =>
            {
                _btnDownload.Enabled = false;
                try
                {
                    var prog = new Progress<int>(p => _ffLabel.Text = $"다운로드 중… {p}%");
                    string exe = await FfmpegDownloader.DownloadAsync(prog);
                    txt.Text = exe;
                    _ffLabel.Text = "설치 완료: " + exe;
                    Apply();
                }
                catch (Exception ex) { _ffLabel.Text = "다운로드 실패: " + ex.Message; }
                finally { _btnDownload.Enabled = true; }
            };
            Row(ff, "", L.Stack(_btnDownload, _ffLabel));
            UpdateProbeLabel();

            var uc = Card(f, "업데이트", "Rewynd 새 버전을 이 앱 안에서 받아 설치합니다");
            var now = new TButton("지금 확인", BtnKind.Primary, "\uE895");
            now.Click += (s2, e2) => _app.ShowUpdate(this);
            var lu = UpdateCheck.Last;
            string luText = lu == null ? I18n.T("지금 버전: v") + UpdateCheck.CurrentText
                : lu.Error != null ? I18n.T("지난 확인 실패: ") + I18n.T(lu.Error)
                : lu.Newer ? I18n.T("새 버전이 있습니다: v") + lu.Ver.ToString(3) : I18n.T("최신 버전입니다") + " (v" + UpdateCheck.CurrentText + ")";
            Row(uc, "최신 버전", L.Stack(now, L.Text(luText, true)));
            var autoU = new TCheck("시작할 때 새 버전 확인 (하루 한 번)") { Checked = !_app.Settings.NoAutoUpdateCheck };
            autoU.CheckedChanged += (s2, e2) => { _app.Settings.NoAutoUpdateCheck = !autoU.Checked; _app.Settings.Save(); _s.NoAutoUpdateCheck = !autoU.Checked; };
            Row(uc, "자동 확인", L.Stack(autoU, L.Text("새 버전이 있으면 트레이 알림으로 알려 줍니다 · 누르면 변경 내역과 '받아서 설치' 가 나옵니다", true)));
            var again = new TCheck("업데이트한 뒤 다시 켜기") { Checked = !_app.Settings.NoRelaunch };
            again.CheckedChanged += (s2, e2) => { _app.Settings.NoRelaunch = !again.Checked; _app.Settings.Save(); _s.NoRelaunch = !again.Checked; };
            Row(uc, "설치한 뒤", L.Stack(again, L.Text("끄면 새 버전을 설치만 하고 Rewynd 는 꺼진 채로 둡니다", true)));

            var setup = Card(f, "처음 설정", "모양 · 시작 · 저장 폴더 · FFmpeg · 캡처 · 단축키 · 알림 · 실험실을 처음 켤 때의 마법사로 단계별로 다시 정합니다.");
            var rerun = new TButton("처음 설정 다시", BtnKind.Normal, "");
            rerun.Click += (s2, e2) => _app.ShowSetup();
            Row(setup, "", rerun);

            var info = Card(f, "정보");
            var log = new TButton("로그 폴더 열기", BtnKind.Normal, "");
            log.Click += (s, e) => { try { Process.Start("explorer.exe", "\"" + Log.LogDir + "\""); } catch { } };
            Row(info, "문제 해결", log);
            var report = new TButton("버그 리포트", BtnKind.Normal, "\uEBE8");
            report.Click += (s, e) => NamuLabs.SupportCore.ShowBugReport(this, new NamuLabs.SupportInfo
            {
                App = "Rewynd", Version = ApiServer.Version, ReportDir = Path.Combine(Log.LogDir, "reports"),
                Files = { Log.LogPath, Log.LogPath + ".old", Path.Combine(Log.LogDir, "renow.old.log"), AppSettings.SettingsPath },
                English = I18n.En, Dark = T.Cur.Dark, Accent = T.Cur.Accent
            });
            var mail = new TButton("이메일", BtnKind.Normal, "\uE715"); mail.Click += (s, e) => NamuLabs.SupportCore.OpenEmail();
            var xb = new TButton("X", BtnKind.Normal, ""); xb.Click += (s, e) => NamuLabs.SupportCore.OpenX();
            var donate = new TButton("후원", BtnKind.Normal, "\uEB51"); donate.Click += (s, e) => NamuLabs.SupportCore.OpenDonate();
            var sup = new List<Control> { report, mail, xb };
            if (NamuLabs.SupportCore.HasDiscord) { var dc = new TButton("Discord", BtnKind.Normal, ""); dc.Click += (s, e) => NamuLabs.SupportCore.OpenDiscord(); sup.Add(dc); }
            sup.Add(donate);
            var srow = L.Row(sup.ToArray());
            foreach (Control b in srow.Controls) b.Margin = new Padding(0, 0, T.Dpi(6), 0);
            Row(info, "문의 · 후원", srow);
            Span(info, L.Text("Rewynd " + ApiServer.Version + " — OBS 리플레이 버퍼 방식의 초경량 녹화기.\n" +
                              "캡처: Windows.Graphics.Capture · 버퍼: 인코딩된 영상을 메모리에 보관(디스크 쓰기 없음) · 저장: 재인코딩 없이 즉시 컨테이너 변환.\n" +
                              "주요 기능: 게임 자동 감지 · 자동 클립(LoL · CS2 · Dota 2 · 로켓 리그 · F1) · 앱별 오디오 · 멀티 트랙 · HEVC/10bit · 녹화 프리셋 · 클립 편집 · 빠른 공유(디스코드 · 유튜브 · 인스타 등) · 오버레이 · TapDeck 연동 · 테마 12종", true, 780));
        }

        void UpdateProbeLabel()
        {
            if (_ffLabel != null && !_ffLabel.IsDisposed && (_btnDownload?.Enabled ?? true))
            {
                string ff = ReplayEngine.FindFfmpeg(_app.Settings);
                _ffLabel.Text = ff == null ? "FFmpeg를 찾지 못했습니다." : "사용 중: " + ff + (_app.Probe.Version.Length > 0 ? "  (버전 " + _app.Probe.Version + ")" : "");
                _ffLabel.ForeColor = ff == null ? T.Cur.Warn : T.Cur.SubText;
            }
            if (_probeLabel != null && !_probeLabel.IsDisposed)
            {
                string ff = ReplayEngine.FindFfmpeg(_app.Settings);
                if (_app.Probing) _probeLabel.Text = "하드웨어 인코더를 확인하는 중…";
                else if (ff == null) _probeLabel.Text = "FFmpeg가 없습니다. '일반'에서 경로를 지정하거나 자동 다운로드하세요.";
                else if (!_app.Probe.HasGfxCapture && _app.Probe.Version.Length > 0) _probeLabel.Text = "⚠ 이 FFmpeg(" + _app.Probe.Version + ")는 gfxcapture를 지원하지 않습니다. 8.1 이상으로 교체하세요.";
                else _probeLabel.Text = "감지된 하드웨어 인코더: " + (_app.Probe.Available.Count(x => Encoders.Get(x)?.Hardware == true) == 0 ? "없음 (CPU 인코딩)" :
                                        string.Join(", ", Encoders.All.Where(e => e.Hardware && _app.Probe.Available.Contains(e.Id)).Select(e => e.Short)));
            }
        }

        // ═════════════════════════════════════════════════════════════
        //  테마
        // ═════════════════════════════════════════════════════════════
        // ═════════════════════════════════════════════════════════════
        //  실험실 (Labs): 기본 꺼짐 · 불안정할 수 있는 기능
        // ═════════════════════════════════════════════════════════════
        void BuildLabs(FlowLayoutPanel f)
        {
            var t = T.Cur;
            PageHeader(f, "실험실", "아직 다듬는 중인 기능입니다. 모두 기본으로 꺼져 있고, 꺼 두면 Rewynd 동작에 영향이 없습니다.");
            var w = Card(f, null);
            Span(w, L.Color_("⚠ 실험 기능은 불안정하거나 예고 없이 바뀌거나 빠질 수 있습니다. 문제가 생기면 끄세요.", t.Warn, true));

            var a = Card(f, "🧪 큰 소리 자동 클립");
            Span(a, L.Text("녹음 중인 소리(시스템 · 마이크)가 갑자기 커지면 그 앞뒤를 자동으로 저장합니다 (자동 클립의 앞 · 뒤 시간을 씀).", true, 760));
            Row(a, "사용", Switch("🧪 큰 소리 자동 클립 켜기", _s.LabLoudClip, v => _s.LabLoudClip = v));
            Row(a, "기준 크기", L.Row(Number(30, 100, _s.LabLoudLevel, v => _s.LabLoudLevel = v, 110, 5), Unit("% (믹서 막대 기준 · 높을수록 덜 저장 · 30초에 한 번까지)")));

            var b = Card(f, "🧪 자리 비움 시 버퍼 멈춤");
            Span(b, L.Text("키보드 · 마우스 입력이 없으면 리플레이 버퍼를 멈추고, 다시 입력이 들어오면 켭니다. 게임을 녹화 중이거나 녹화 중일 때는 멈추지 않습니다.", true, 760));
            Row(b, "사용", Switch("🧪 자리 비움 시 버퍼 멈춤 켜기", _s.LabIdlePause, v => _s.LabIdlePause = v));
            Row(b, "기다릴 시간", L.Row(Number(1, 240, _s.LabIdleMin, v => _s.LabIdleMin = v, 110), Unit("분 (컨트롤러 입력은 감지하지 못합니다)")));

            var c = Card(f, "🧪 슬로 모션 사본");
            Span(c, L.Text("리플레이를 저장하면 마지막 몇 초를 0.5배속으로 늦춘 사본(…_슬로.mp4)을 하나 더 만듭니다. 만드는 동안 CPU/GPU 를 씁니다.", true, 760));
            Row(c, "사용", Switch("🧪 슬로 모션 사본 만들기", _s.LabSlowMo, v => _s.LabSlowMo = v));
            Row(c, "길이", L.Row(Number(2, 15, _s.LabSlowSec, v => _s.LabSlowSec = v, 110), Unit("초 (클립 끝에서 이만큼 · 사본은 두 배 길이)")));

            var cu = Card(f, "🧪 소리 신호");
            Span(cu, L.Text("기억해 둔 소리(승리 음악 · 알림음처럼 매번 똑같이 나는 소리)가 나면 사건 줄에 표시합니다. 목소리처럼 날 때마다 달라지는 소리는 잘 알아듣지 못합니다. 켜 두면 CPU 를 조금 더 씁니다.", true, 760));
            Row(cu, "사용", Switch("🧪 소리 신호 켜기", _s.LabSoundCue, v => _s.LabSoundCue = v));
            var cueNow = SoundCue.Load(); var cueText = L.Text(cueNow == null ? "아직 없습니다. 켠 뒤 되감아 고르기에서 그 소리가 나는 곳만 짧게 고르고 [이 소리를 신호로]를 누르세요." : $"{cueNow.Seconds:0.0}" + (I18n.En ? " s" : "초") + $" · {cueNow.Made:M/d HH:mm}", true, 520);
            var forget = new TButton("잊기", BtnKind.Ghost) { Visible = cueNow != null }; forget.Click += (s, e) => { SoundCue.Forget(); _app.CueChanged(); cueText.Text = I18n.T("잊었습니다."); forget.Visible = false; };
            Row(cu, "기억한 소리", L.Row(cueText, forget));
            Row(cu, "알아듣기", Combo(200, _s.LabCueLevel, v => _s.LabCueLevel = v, "엄격하게", "보통", "느슨하게"));
            Row(cu, "소리가 나면", Combo(320, _s.LabCueSave ? 1 : 0, v => _s.LabCueSave = v == 1, "사건 줄에 표시만", "표시하고 클립도 저장"));
            Span(cu, L.Text("소리 자체는 저장하지 않습니다. 음역별 크기만 숫자로 적어 두고, 다시 들을 수는 없습니다.", true, 760));

            var qc = Card(f, "🧪 조용한 곳 빼기");
            Span(qc, L.Text("빠른 공유 · 편집 창에 단추를 더합니다. 3초 넘게 조용한 곳을 찾아 빼 두고, 마음에 안 들면 Ctrl+Z 로 되돌립니다. 소리만 보므로 조용한 명장면도 빠질 수 있습니다. 원본은 그대로입니다.", true, 760));
            Row(qc, "사용", Switch("🧪 편집 창에 조용한 곳 빼기 단추 넣기", _s.LabQuietCut, v => _s.LabQuietCut = v));

            var d = Card(f, "🧪 저장하면 클립보드에 넣기");
            Span(d, L.Text("저장한 클립 · 스크린샷 파일을 바로 클립보드에 넣어 디스코드 · 카카오톡에 Ctrl+V 로 붙여 넣을 수 있게 합니다 (클립보드에 있던 내용은 바뀝니다).", true, 760));
            Row(d, "사용", Switch("🧪 저장하면 클립보드에 넣기", _s.LabAutoCopy, v => _s.LabAutoCopy = v));

            // ── 시스템 튜닝: Windows 값을 바꿈 → 켤 때 경고 · 원래 값 백업 · 끄면 정확히 복원 (적용 버튼 없이 바로) ──
            var sw = Card(f, null);
            var swl = L.Color_("⚠ 아래 🧪 시스템 튜닝은 Windows 레지스트리 값을 바꿉니다. 바꾸기 전 원래 값을 저장해 두고, 끄면 정확히 그 값으로 되돌립니다. Rewynd 를 지우기 전에는 맨 아래 '모두 되돌리기' 를 누르세요 (설치 프로그램으로 지우면 자동으로 되돌립니다).", t.Warn);
            swl.MaximumSize = new Size(T.Dpi(760), 0);
            Span(sw, swl);

            var g = Card(f, "🧪 FFmpeg 를 고성능 GPU 로");
            Span(g, L.Text("노트북처럼 GPU 가 둘인 PC 에서 캡처 · 인코딩(FFmpeg)을 내장 그래픽이 아닌 고성능 GPU 에서 하도록 Windows 그래픽 설정에 등록합니다. 게임과 같은 GPU 에서 캡처해 복사가 줄고, NVENC · AMF 를 쓸 수 있게 됩니다. GPU 가 하나면 효과가 없습니다. 다음에 버퍼를 다시 켤 때부터 적용됩니다.", true, 760));
            Row(g, "사용", LabSwitch(LabTweaks.GpuPref, "🧪 FFmpeg 를 고성능 GPU 로 켜기", "🧪 FFmpeg 를 고성능 GPU 로",
                "모니터가 내장 그래픽에 연결된 노트북에서는 화면 캡처가 오히려 느려지거나 검은 화면이 될 수 있습니다 (그러면 끄세요). 전력을 조금 더 씁니다.",
                "이 스위치를 끄거나 실험실 › 모두 되돌리기. 원래 값이 없었으면 값을 지우고, 있었으면 그 값으로 되돌립니다. (Windows 설정 › 디스플레이 › 그래픽에서도 보입니다)",
                v => _s.LabGpuPref = v));

            var gt = Card(f, "🧪 백그라운드에서도 1ms 타이머 (Windows 11)");
            Span(gt, L.Text("Windows 11 은 창이 보이지 않는 프로그램의 정밀 타이머 요청을 무시합니다. 트레이에 있는 Rewynd 와 FFmpeg 도 해당되어, 성능 프리셋의 '1ms 타이머'(성능 이상)가 효과가 없을 수 있습니다. 예전(Windows 10)처럼 받아 주게 해 프레임 간격 · 소리 끊김을 줄입니다. 관리자 권한 · Windows 다시 시작이 필요합니다.", true, 760));
            Row(gt, "사용", LabSwitch(LabTweaks.GlobalTimer, "🧪 백그라운드에서도 1ms 타이머 켜기", "🧪 백그라운드에서도 1ms 타이머 (Windows 11)",
                "다른 프로그램의 타이머 요청도 모두 받아 주므로 PC 전체의 전력 소모가 늘고 노트북 배터리가 빨리 닳을 수 있습니다. 시스템 전체 설정입니다.",
                "이 스위치를 끄거나 실험실 › 모두 되돌리기 (관리자 확인) 뒤 Windows 를 다시 시작. 원래 값이 없었으면 값을 지웁니다.",
                v => _s.LabGlobalTimer = v));

            var mm = Card(f, "🧪 녹음 · 게임 소리 스레드 우선 (MMCSS)");
            Span(mm, L.Text("Windows 멀티미디어 스케줄러가 일반 작업 몫으로 남겨 두는 CPU 를 20% 에서 10% 로 줄여, Rewynd 의 녹음 스레드(MMCSS 등록)와 게임 소리처럼 멀티미디어로 등록된 작업이 CPU 를 더 받게 합니다. CPU 를 많이 쓰는 게임에서 녹음 끊김을 줄입니다. 관리자 권한 · Windows 다시 시작이 필요합니다.", true, 760));
            Row(mm, "사용", LabSwitch(LabTweaks.Mmcss, "🧪 녹음 · 게임 소리 스레드 우선 켜기", "🧪 녹음 · 게임 소리 스레드 우선 (MMCSS)",
                "CPU 가 바쁠 때 멀티미디어가 아닌 프로그램(브라우저 · 디스코드 · 백그라운드 작업)이 조금 느려질 수 있습니다. 시스템 전체 설정입니다.",
                "이 스위치를 끄거나 실험실 › 모두 되돌리기 (관리자 확인) 뒤 Windows 를 다시 시작. 원래 값(기본 20)으로 정확히 되돌립니다.",
                v => _s.LabMmcss = v));

            var rv = Card(f, "모두 되돌리기");
            Span(rv, L.Text("실험실의 시스템 튜닝이 바꾼 Windows 값을 전부 원래대로 되돌리고 끕니다. 문제가 생겼거나 Rewynd 를 지우기 전에 누르세요.", true, 760));
            var rvBtn = new TButton("모두 되돌리기", BtnKind.Danger, "");
            rvBtn.Click += (s, e) =>
            {
                if (I18n.Box(this, I18n.T("실험실의 시스템 튜닝을 모두 끄고 원래 값으로 되돌립니다. 계속할까요?"), "Rewynd", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
                string err = LabTweaks.RevertAll(out int n);
                AfterLabChange();
                if (err != null) Msg(err, true);
                else Msg(I18n.T($"{n}개를 원래 값으로 되돌렸습니다.") + (n > 0 ? "\n" + I18n.T("관리자 권한이 필요한 값은 Windows 를 다시 시작하면 적용됩니다.") : ""));
                if (!IsDisposed) _app.RebuildForm(this, "labs", _dirty ? _s : null);   // 스위치들을 실제 상태로
            };
            _labRevertBtn = rvBtn;
            _labRevertNote = L.Text("", true, 560);
            Span(rv, L.Row(rvBtn, _labRevertNote));
            AfterLabChange(false);
        }

        TButton _labRevertBtn;
        Label _labRevertNote;

        /// <summary>시스템 튜닝 스위치: 켤 때 경고 창 → 원래 값 백업 → 바꿈, 끌 때 원래 값으로. 스위치는 실제 적용 상태를 보여 줌</summary>
        TCheck LabSwitch(LabTweaks.Tweak tw, string text, string title, string risks, string undo, Action<bool> mirror)
        {
            var c = new TCheck(text) { Checked = LabTweaks.IsApplied(tw.Id) };
            string why = tw.Unsupported?.Invoke();
            if (why != null && !c.Checked) { c.Enabled = false; c.Text = I18n.T(text) + " — " + I18n.T(why); }
            bool busy = false;
            c.CheckedChanged += (s, e) =>
            {
                if (busy) return;
                bool want = c.Checked;
                string err;
                if (want)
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
                AfterLabChange();
                if (err != null) Msg(err, true);
                else if (tw.Reboot) Msg(now ? "켰습니다. Windows 를 다시 시작하면 적용됩니다." : "원래 값으로 되돌렸습니다. Windows 를 다시 시작하면 적용됩니다.");
            };
            return c;
        }

        /// <summary>시스템 튜닝을 켜고 끈 뒤: 설정의 lab.* 거울 값을 맞추고 '모두 되돌리기' 버튼 · 개수 갱신</summary>
        void AfterLabChange(bool sync = true)
        {
            var on = LabTweaks.AppliedIds;
            if (sync)
            {
                _s.LabGpuPref = on.Contains(LabTweaks.GpuPref.Id);
                _s.LabGlobalTimer = on.Contains(LabTweaks.GlobalTimer.Id);
                _s.LabMmcss = on.Contains(LabTweaks.Mmcss.Id);
                _app.SyncLabTweaks();
            }
            if (_labRevertBtn != null && !_labRevertBtn.IsDisposed) _labRevertBtn.Enabled = on.Length > 0;
            if (_labRevertNote != null && !_labRevertNote.IsDisposed)
                _labRevertNote.Text = on.Length > 0 ? I18n.T($"지금 켜진 시스템 튜닝: {on.Length}개") : I18n.T("지금 바뀐 시스템 값이 없습니다.");
        }

        void BuildTheme(FlowLayoutPanel f)
        {
            PageHeader(f, "테마", "창의 모양과 색을 고릅니다. 누르면 바로 바뀝니다.");
            var c = Card(f, null);
            // 자동 크기 FlowLayoutPanel 은 좁은 폭 기준으로 높이를 잡아 아래에 빈 줄이 크게 남았다 (넓은 창 · 큰 배율)
            // → 카드 안쪽 폭에 맞춰 열 수를 직접 계산하고, 높이도 실제 줄 수만큼만
            var grid = new Panel { BackColor = Color.Transparent, Margin = Padding.Empty };
            foreach (var th in Theme.All) grid.Controls.Add(new ThemePreview(th, th.Name == T.Cur.Name, () =>
            {
                _app.SetTheme(th.Name);
                _s.Theme = th.Name;
                _app.RebuildForm(this, "theme", _dirty ? _s : null);
            }));
            void LayGrid()
            {
                if (grid.Controls.Count == 0) return;
                var first = grid.Controls[0];
                int cw = first.Width + first.Margin.Right, ch = first.Height + first.Margin.Bottom;
                int avail = Math.Max(cw, c.Width - c.Padding.Horizontal - T.Dpi(4));
                int cols = Math.Max(1, Math.Min(grid.Controls.Count, (avail + first.Margin.Right) / cw));
                int rows = (grid.Controls.Count + cols - 1) / cols;
                // 남는 폭은 양쪽으로 나눠 가운데 정렬 (격자는 카드 폭 그대로, 안에서 미리보기만 옮김 — 여백을 바꾸면 표 높이가 갱신되지 않았다)
                int left = Math.Max(0, (avail - (cols * cw - first.Margin.Right)) / 2);
                for (int i = 0; i < grid.Controls.Count; i++) grid.Controls[i].Location = new Point(left + i % cols * cw, i / cols * ch);
                var sz = new Size(avail, rows * ch - first.Margin.Bottom);
                if (grid.Size != sz) { grid.MinimumSize = grid.MaximumSize = sz; grid.Size = sz; }
            }
            c.SizeChanged += (s2, e2) => LayGrid();
            Span(c, grid);
            LayGrid();
            // Windows 밝은/어두운 모드 따라가기
            var c2 = Card(f, "자동");
            var follow = new TCheck("Windows 밝은/어두운 모드 따라가기") { Checked = _app.Settings.ThemeFollowSystem };
            follow.CheckedChanged += (s, e) =>
            {
                _app.SetFollowSystem(follow.Checked);
                _s.ThemeFollowSystem = follow.Checked;
                BeginInvoke((Action)(() => _app.RebuildForm(this, "theme", _dirty ? _s : null)));
            };
            Span(c2, follow);
            var syncOn = new TCheck("TapDeck 과 테마 맞추기") { Checked = ThemeSync.Read().On, Margin = new Padding(0, T.Dpi(12), 0, 0) };
            syncOn.CheckedChanged += (s, e) => ThemeSync.Write(syncOn.Checked, _app.Settings.Theme, _app.Settings.ThemeFollowSystem);
            Span(c2, L.Text("켜면 Windows 설정 → 개인 설정 → 색의 '앱 모드'에 맞춰 짝 테마로 바뀝니다: 기본 ↔ 기본 다크, 라이트 ↔ 라이트 다크, 심플 라이트 ↔ 심플 다크, 리퀴드 ↔ 리퀴드 다크, 오픈소스 ↔ 오픈소스 다크. 짝이 없는 테마(올드·클래식)는 그대로입니다." +
                (_app.Settings.ThemeFollowSystem ? $"\n지금 Windows: {I18n.T(Theme.SystemDark() ? "어두움" : "밝음")} → {T.Cur.Name}" : ""), true, 760));
            Span(c2, syncOn);
            Span(c2, L.Text("켜면 TapDeck 도 지금 이 테마(와 따라가기 설정)로 바뀌고, 그다음엔 어느 쪽에서 바꿔도 다른 쪽이 바로 따라 바뀝니다. TapDeck 의 테마 페이지에서 켜고 꺼도 같습니다.", true, 760));

            var cb = Card(f, "시작 화면");
            var boot = new TCheck("앱을 켤 때 부팅 애니메이션 보기") { Checked = NowBoot.Wanted };
            boot.CheckedChanged += (s, e) => NowBoot.Wanted = boot.Checked;
            Span(cb, boot);

            // 글꼴: Windows 에 설치된 글꼴 (바로 적용 · 저장)
            var c3 = Card(f, "글꼴", "Windows 에 설치된 글꼴로 바꿉니다 · Rewynd 창 · 트레이 메뉴 · 화면 알림에 바로 적용");
            string curFont = Theme.FontOverride;
            var fontName = L.Text(curFont.Length > 0 ? curFont : I18n.T("테마 기본 글꼴") + " (" + T.Cur.Font.FontFamily.Name + ")");
            fontName.Font = T.Cur.Header;
            var pick = new TButton("글꼴 고르기…", BtnKind.Primary, "");
            var reset = new TButton("기본으로", BtnKind.Normal, "") { Enabled = curFont.Length > 0 };
            Action<string> applyFont = name =>
            {
                _app.SetFont(name);
                _s.FontFamily = name;
                BeginInvoke((Action)(() => _app.RebuildForm(this, "theme", _dirty ? _s : null)));
            };
            pick.Click += (s, e) => { var n = FontPicker.Pick(this, Theme.FontOverride, "테마 기본 글꼴"); if (n != null && n != Theme.FontOverride) applyFont(n); };
            reset.Click += (s, e) => applyFont("");
            int[] sizes = { 80, 90, 100, 110, 120, 130, 140, 150 };
            int curSize = _app.Settings.FontSizePercent <= 0 ? 100 : _app.Settings.FontSizePercent;
            var size = new TCombo(T.Dpi(160), sizes.Select(v => (object)(v == 100 ? v + "% (" + I18n.T("기본값") + ")" : v + "%")).ToArray());
            size.SelectedIndex = Math.Max(0, Array.IndexOf(sizes, curSize) < 0 ? 2 : Array.IndexOf(sizes, curSize));
            size.SelectedIndexChanged += (s, e) =>
            {
                int v = sizes[Math.Max(0, size.SelectedIndex)];
                if (v == curSize) return;
                _app.SetFontSize(v);
                _s.FontSizePercent = v;
                BeginInvoke((Action)(() => _app.RebuildForm(this, "theme", _dirty ? _s : null)));
            };
            Span(c3, fontName);
            Span(c3, L.Row(pick, reset));
            Span(c3, L.Row(L.Text(I18n.T("글꼴 크기")), size));
            Span(c3, L.Text("글꼴에 없는 글자(한글 등)는 Windows 가 비슷한 글꼴로 대신 그립니다. TapDeck 의 글꼴은 TapDeck 의 '테마' 페이지에서 따로 고릅니다.", true, 760));
        }

        /// <summary>테마 미리보기 카드 (그 테마의 색과 창 모양으로 작은 창을 그림)</summary>
        sealed class ThemePreview : Control
        {
            readonly Theme _t; readonly bool _sel; readonly Action _click; bool _hover;
            public ThemePreview(Theme th, bool sel, Action click)
            {
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
                _t = th; _sel = sel; _click = click;
                Size = new Size(T.Dpi(214), T.Dpi(130) + T.Fh(46));
                Margin = new Padding(0, 0, T.Dpi(12), T.Dpi(12));
                Cursor = Cursors.Hand;
            }
            protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); }
            protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); }
            protected override void OnClick(EventArgs e) { if (!_sel) _click(); }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics; var cur = T.Cur; var t = _t;
                Theme.HQ(g);
                using (var b = new SolidBrush(T.BackOf(Parent))) g.FillRectangle(b, ClientRectangle);
                var win = new RectangleF(T.Dpi(6), T.Dpi(6), Width - T.Dpi(12), T.Dpi(118));
                float rad = t.Chrome == Chrome.Win10 ? 0 : t.Chrome == Chrome.XP || t.Chrome == Chrome.Win7 ? 5 : 8;
                using (var sh = Theme.RoundRect(new RectangleF(win.X, win.Y + 2, win.Width, win.Height), rad)) using (var b = new SolidBrush(Color.FromArgb(30, 0, 0, 0))) g.FillPath(b, sh);
                using (var path = Theme.RoundRect(win, rad))
                {
                    var clip = g.Clip; g.SetClip(path);
                    using (var b = new SolidBrush(t.Window)) g.FillRectangle(b, win);
                    float th = T.Dpi(18);
                    var tb = new RectangleF(win.X, win.Y, win.Width, th);
                    if (t.Chrome == Chrome.XP)
                        using (var b = new LinearGradientBrush(tb, Color.FromArgb(0, 88, 238), Color.FromArgb(0, 61, 215), LinearGradientMode.Vertical)) g.FillRectangle(b, tb);
                    else using (var b = new LinearGradientBrush(new RectangleF(tb.X, tb.Y - 1, tb.Width, tb.Height + 2), t.TitleBar, t.TitleBar2, LinearGradientMode.Vertical)) g.FillRectangle(b, tb);
                    // 캡션 버튼
                    if (t.Chrome == Chrome.Mac)
                    {
                        Color[] cs = { Color.FromArgb(255, 95, 87), Color.FromArgb(254, 188, 46), Color.FromArgb(40, 200, 64) };
                        for (int i = 0; i < 3; i++) using (var b = new SolidBrush(cs[i])) g.FillEllipse(b, win.X + T.Dpi(7) + i * T.Dpi(11), win.Y + T.Dpi(5), T.Dpi(8), T.Dpi(8));
                    }
                    else if (t.Chrome == Chrome.Ubuntu)
                    {
                        for (int i = 0; i < 3; i++) using (var b = new SolidBrush(i == 0 ? t.Accent : Color.FromArgb(70, 70, 70))) g.FillEllipse(b, win.Right - T.Dpi(14) - i * T.Dpi(14), win.Y + T.Dpi(4), T.Dpi(10), T.Dpi(10));
                    }
                    else if (t.Chrome == Chrome.XP)
                    {
                        for (int i = 0; i < 3; i++)
                        {
                            var br = new RectangleF(win.Right - T.Dpi(16) - i * T.Dpi(15), win.Y + T.Dpi(3), T.Dpi(13), T.Dpi(13));
                            using (var b = new SolidBrush(i == 0 ? Color.FromArgb(214, 70, 37) : Color.FromArgb(40, 110, 245))) g.FillRectangle(b, br);
                            using (var pen = new Pen(Color.White)) g.DrawRectangle(pen, br.X, br.Y, br.Width, br.Height);
                        }
                    }
                    else if (t.Chrome == Chrome.Win7)
                    {
                        var br = new RectangleF(win.Right - T.Dpi(30), win.Y, T.Dpi(24), T.Dpi(12));
                        using (var p = Theme.RoundRect(br, 2)) Theme.FillGlossy(g, p, br, Color.FromArgb(235, 155, 140), Color.FromArgb(215, 100, 85), Color.FromArgb(192, 55, 40), Color.FromArgb(205, 95, 75));
                    }
                    else
                    {
                        using (var pen = new Pen(t.TitleText, 1.2f))
                        {
                            float y = win.Y + th / 2, x = win.Right - T.Dpi(12);
                            g.DrawLine(pen, x - 3, y - 3, x + 3, y + 3); g.DrawLine(pen, x - 3, y + 3, x + 3, y - 3);
                            g.DrawRectangle(pen, x - T.Dpi(18), y - 3, 6, 6);
                            g.DrawLine(pen, x - T.Dpi(34), y, x - T.Dpi(28), y);
                        }
                    }
                    // 사이드바 + 카드 + 버튼
                    var sb = new RectangleF(win.X, win.Y + th, T.Dpi(50), win.Height - th);
                    using (var b = new LinearGradientBrush(new RectangleF(sb.X, sb.Y - 1, sb.Width, sb.Height + 2), t.Sidebar, t.Sidebar2, LinearGradientMode.Vertical)) g.FillRectangle(b, sb);
                    var selR = new RectangleF(sb.X + 4, sb.Y + 8, sb.Width - 8, T.Dpi(12));
                    using (var p = Theme.RoundRect(selR, Math.Min(4, t.Radius))) using (var b = new SolidBrush(t.Chrome == Chrome.Win10 || t.Chrome == Chrome.Win11 ? t.SidebarSel : t.SidebarSel)) g.FillPath(b, p);
                    for (int i = 0; i < 3; i++) using (var b = new SolidBrush(Color.FromArgb(110, t.SidebarText))) g.FillRectangle(b, sb.X + 8, sb.Y + T.Dpi(28) + i * T.Dpi(13), sb.Width - 18, 3);
                    var card = new RectangleF(sb.Right + 8, sb.Y + 8, win.Right - sb.Right - 16, win.Bottom - sb.Y - 16);
                    using (var p = Theme.RoundRect(card, Math.Min(t.CardRadius, 8))) { using (var b = new SolidBrush(!t.Dark && (t.Chrome == Chrome.Win7 || t.Chrome == Chrome.Win10) ? Color.White : t.Surface)) g.FillPath(b, p); using (var pen = new Pen(t.Border)) g.DrawPath(pen, p); }
                    for (int i = 0; i < 2; i++) using (var b = new SolidBrush(Color.FromArgb(120, t.Text))) g.FillRectangle(b, card.X + 8, card.Y + 10 + i * 10, card.Width * (i == 0 ? 0.6f : 0.4f), 3);
                    var btn = new RectangleF(card.X + 8, card.Bottom - T.Dpi(22), T.Dpi(54), T.Dpi(15));
                    using (var p = Theme.RoundRect(btn, t.Chrome == Chrome.Mac ? 7 : Math.Min(4, t.Radius))) Theme.FillGradient(g, p, btn, t.Chrome == Chrome.Win7 || t.Chrome == Chrome.Mac ? Theme.Lighten(t.Accent, 0.25f) : t.Accent, t.Accent);
                    var sw = new RectangleF(btn.Right + 8, btn.Y + 2, T.Dpi(22), T.Dpi(11));
                    using (var p = Theme.RoundRect(sw, t.Switches ? sw.Height / 2 : 1)) using (var b = new SolidBrush(t.Switches ? t.Accent : Color.White)) g.FillPath(b, p);
                    g.Clip = clip;
                    using (var pen = new Pen(_sel ? cur.Accent : _hover ? cur.SubText : Color.FromArgb(60, 0, 0, 0), _sel ? 2.5f : 1)) g.DrawPath(pen, path);
                }
                TextRenderer.DrawText(g, I18n.T(t.Name + (_sel ? "  ✓" : "")), cur.Bold, new Rectangle(T.Dpi(6), T.Dpi(130), Width, T.Fh(20)), _sel ? cur.Accent : cur.Text, TextFormatFlags.NoPadding);
                TextRenderer.DrawText(g, I18n.T(t.Description), cur.Small, new Rectangle(T.Dpi(6), T.Dpi(130) + T.Fh(22), Width, T.Fh(18)), cur.SubText, TextFormatFlags.NoPadding);
            }
        }
    }
}
