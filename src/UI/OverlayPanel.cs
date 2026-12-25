using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ReplayLite.UI
{
    /// <summary>
    /// ReNow 오버레이: 단축키로 게임 위에 여는 작은 패널 (상태 · 저장 · 최근 클립 · 녹음 믹서 · 빠른 설정 + 종료 · 다시 시작 · 프로그램 열기).
    /// 어떤 칸 · 어떤 설정을 보일지는 메인 창 › 오버레이 · 알림 에서 고른다. 열려 있는 동안 뒤 화면은 블러 · 어둡게 · 까맣게 · 그대로.
    /// 패널과 뒤 화면은 녹화에 찍히지 않는다 (WDA_EXCLUDEFROMCAPTURE · Windows 10 2004 이상).
    /// </summary>
    public sealed class OverlayPanel : Form
    {
        public static readonly string[] BackdropNames = { "블러", "어둡게", "완전 까맣게", "그대로 (아무것도 안 함)" };
        /// <summary>오버레이에 보일 칸 (키 · 이름)</summary>
        public static readonly (string key, string name)[] Items =
        {
            ("status", "녹화 상태"), ("save", "저장 버튼"), ("clips", "최근 클립"), ("mixer", "녹음 믹서 (음량 · 음소거)"), ("settings", "빠른 설정"),
        };
        /// <summary>오버레이에서 바꿀 수 있는 설정 (키 · 이름). ↻ = 바꾸면 리플레이 버퍼가 새로 시작</summary>
        public static readonly (string key, string name, bool restart)[] QuickSettings =
        {
            ("replay", "리플레이 길이", true), ("preset", "녹화 프리셋", true), ("mode", "녹화 방식", true), ("autoclip", "자동 클립", false),
            ("notify", "저장 알림 모양", false), ("indicator", "녹화 표시 (REPLAY)", false), ("desktop", "시스템 소리 녹음", true), ("mic", "마이크 녹음", true),
        };

        [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint affinity);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
        /// <summary>화면 녹화 · 캡처에서 빼기 (게임 녹화에 오버레이가 찍히지 않게)</summary>
        internal static void ExcludeFromCapture(IntPtr h) { try { SetWindowDisplayAffinity(h, 0x11); } catch { } }

        readonly TrayApp _app;
        readonly AppSettings _layout;
        readonly Screen _screen;
        readonly IntPtr _prevForeground;
        readonly Backdrop _back;
        readonly Panel _scroll;
        readonly FlowLayoutPanel _flow;
        readonly Timer _tick = new Timer { Interval = 500 };
        readonly List<Action<AppSettings>> _changes = new List<Action<AppSettings>>();
        Label _stState, _stInfo;
        TProgress _stBar;
        TButton _toggle;
        FlowLayoutPanel _clipRows;
        readonly Dictionary<string, (TSlider sl, TCheck mute)> _mix = new Dictionary<string, (TSlider, TCheck)>();
        bool _closing, _mixSync;
        Action _afterClose;
        int _cardW;

        /// <param name="layout">칸 구성 · 뒤 화면 · 단축키를 읽을 설정 (메인 창의 '지금 열어 보기' = 편집 중인 값). null = 저장된 설정</param>
        /// <summary>개발용 (화면 밖 캡처): 포커스를 뺏지 않고 띄움</summary>
        public bool DevNoActivate;
        protected override bool ShowWithoutActivation => DevNoActivate;

        public OverlayPanel(TrayApp app, AppSettings layout = null)
        {
            _app = app;
            _layout = layout ?? app.Settings;
            _prevForeground = Native.GetForegroundWindow();
            _screen = OverlayToast.ForegroundScreen();
            T.DpiScale = T.FormScale(this);
            var t = T.Cur;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            KeyPreview = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = t.Window;
            ForeColor = t.Text;
            Font = t.Font;
            Text = "Rewynd 오버레이";
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            int mode = _layout.PanelBackdrop;
            if (mode >= 0 && mode <= 2)
            {
                _back = new Backdrop(_screen, mode);
                _back.Clicked += () => CloseOverlay();
            }

            _cardW = T.Dpi(500);
            _scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = t.Window };
            _flow = new FlowLayoutPanel
            {
                FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = t.Window, Location = new Point(T.Dpi(20), T.Dpi(16)), Margin = Padding.Empty
            };
            _scroll.Controls.Add(_flow);
            Controls.Add(_scroll);

            BuildHeader();
            var s = _layout;
            if (s.PanelHas("status")) BuildStatus();
            if (s.PanelHas("save")) BuildSave();
            if (s.PanelHas("clips")) BuildClips();
            if (s.PanelHas("mixer")) BuildMixer();
            if (s.PanelHas("settings") && QuickSettings.Any(x => s.PanelSet(x.key))) BuildSettings();
            BuildFooter();

            foreach (Control c in _flow.Controls) if (c is TCard card) card.SetWidth(_cardW);
            I18n.Apply(this);
            _flow.PerformLayout();
            var wa = _screen.WorkingArea;
            int w = _cardW + T.Dpi(40) + SystemInformation.VerticalScrollBarWidth;
            int h = Math.Min(_flow.PreferredSize.Height + T.Dpi(32), wa.Height - T.Dpi(48));
            Bounds = new Rectangle(wa.Left + (wa.Width - w) / 2, wa.Top + (wa.Height - h) / 2, w, h);

            _tick.Tick += (o, e) => Refresh_();
            Refresh_();
        }

        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ExStyle |= 0x80 /*TOOLWINDOW*/; cp.ClassStyle |= 0x20000 /*DROPSHADOW*/; return cp; }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ExcludeFromCapture(Handle);
            int round = 2; try { DwmSetWindowAttribute(Handle, 33, ref round, 4); } catch { }   // Windows 11 둥근 모서리
            if (T.Cur.Dark) { int on = 1; try { DwmSetWindowAttribute(Handle, 20, ref on, 4); } catch { } }
        }

        /// <summary>열기: 뒤 화면 먼저, 그 위에 패널</summary>
        public void Open()
        {
            // 다 그리기 전의 빈(흰) 창이 한 프레임 보이지 않게: 숨긴(DWM cloak) 채 띄우고 다 그린 뒤 한 번에 보여 줌
            if (_back != null)
            {
                Owner = _back;
                _ = _back.Handle;
                NoFlicker.ShowSmooth(_back, () => _back.Show());
            }
            _ = Handle;
            NoFlicker.ShowSmooth(this, () => { Show(); Activate(); });
            _tick.Start();
        }

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            // 다른 창으로 옮겨 가면 (Alt+Tab · 게임 클릭) 닫는다. 콤보 목록이 열리는 순간은 무시
            if (DevNoActivate) return;
            BeginInvoke((Action)(() => { if (!_closing && !IsDisposed && Form.ActiveForm != this) CloseOverlay(false); }));
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) { e.Handled = true; CloseOverlay(); return; }
            base.OnKeyDown(e);
        }

        /// <summary>닫기 (+ 닫은 뒤 할 일). restoreFocus: 앞서 쓰던 창(게임)으로 포커스를 돌려줌</summary>
        public void CloseOverlay(bool restoreFocus = true, Action after = null)
        {
            if (_closing) return;
            _closing = true;
            _afterClose = after;
            _tick.Stop();
            Hide();
            if (_back != null) { _back.Hide(); }
            if (restoreFocus && after == null && _prevForeground != IntPtr.Zero) try { Native.SetForegroundWindow(_prevForeground); } catch { }
            Close();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            if (_changes.Count > 0) _app.SyncMainForm(_changes);
            try { _back?.Close(); _back?.Dispose(); } catch { }
            var a = _afterClose; _afterClose = null;
            if (a != null) BeginInvoke(a);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _tick.Dispose();
            base.Dispose(disposing);
        }

        // ─────────────────────────────────────────────
        //  칸 만들기
        // ─────────────────────────────────────────────
        TCard Card(string title, string sub = null)
        {
            var c = new TCard(title, sub);
            _flow.Controls.Add(c);
            return c;
        }

        static void Row(TCard c, string label, Control ctl)
        {
            var t = T.Cur;
            var l = new Label { Text = label, AutoSize = true, ForeColor = t.SubText, BackColor = Color.Transparent, Font = t.Font, Margin = new Padding(0, T.Dpi(8), T.Dpi(10), T.Dpi(4)), MaximumSize = new Size(T.Dpi(145), 0) };
            ctl.Margin = new Padding(0, T.Dpi(3), 0, T.Dpi(4));
            c.Body.Controls.Add(l);
            c.Body.Controls.Add(ctl);
        }

        static void Span(TCard c, Control ctl)
        {
            c.Body.Controls.Add(ctl);
            c.Body.SetColumnSpan(ctl, 2);
        }

        void BuildHeader()
        {
            var t = T.Cur;
            var title = new Label { Text = "Rewynd", AutoSize = true, Font = t.Header, ForeColor = t.Text, BackColor = Color.Transparent, Margin = new Padding(0, 0, T.Dpi(10), 0) };
            var dot = new Label { Text = "●", AutoSize = true, Font = t.Bold, ForeColor = t.Rec, BackColor = Color.Transparent, Margin = new Padding(0, T.Dpi(9), T.Dpi(4), 0) };
            var hint = new Label
            {
                Text = "오버레이 · " + HotkeyWindow.HotkeyText((Keys)_layout.PanelKeys) + " · Esc 로 닫기", AutoSize = true, Font = t.Small, ForeColor = t.SubText,
                BackColor = Color.Transparent, Margin = new Padding(0, T.Dpi(10), 0, 0)
            };
            var close = new TButton("닫기", BtnKind.Ghost, "");
            close.Click += (o, e) => CloseOverlay();
            var left = L.Row(dot, title, hint);
            var bar = new TableLayoutPanel { ColumnCount = 2, RowCount = 1, AutoSize = true, BackColor = Color.Transparent, Margin = new Padding(0, 0, 0, T.Dpi(10)), Width = _cardW };
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            bar.Controls.Add(left, 0, 0);
            bar.Controls.Add(close, 1, 0);
            bar.MinimumSize = new Size(_cardW, 0);
            bar.MaximumSize = new Size(_cardW, 0);
            _flow.Controls.Add(bar);
        }

        void BuildStatus()
        {
            var t = T.Cur;
            var c = Card("녹화 상태");
            _stState = L.Text("", false, 440);
            _stState.Font = t.Bold;
            _stBar = new TProgress(440) { BarColor = t.Rec };
            _stInfo = L.Text("", true, 440);
            Span(c, L.Stack(_stState, _stBar, _stInfo));
        }

        void BuildSave()
        {
            var s = _app.Settings;
            var c = Card("저장");
            var save = new TButton($"리플레이 저장 · {s.ReplaySeconds}초", BtnKind.Primary, "");
            save.Click += (o, e) => CloseOverlay(true, () => _app.SaveReplay());
            var shortB = new TButton($"최근 {s.ShortSeconds}초만", BtnKind.Normal, "");
            shortB.Click += (o, e) => CloseOverlay(true, () => _app.SaveReplay(_app.Settings.ShortSeconds));
            _toggle = new TButton(_app.Engine.Running ? "버퍼 일시정지" : "버퍼 시작", BtnKind.Normal, "");
            _toggle.Click += (o, e) => { _app.ToggleBuffer(); Refresh_(); };
            Span(c, L.Row(save, shortB, _toggle));
            var pick = new TButton("골라서 저장", BtnKind.Normal, "\uE7A7"); pick.Click += (o, e) => { var h = _app.Engine.Hold(); CloseOverlay(false, () => _app.ShowPicker(h)); };
            var again = new TButton("방금 것 다시", BtnKind.Normal, "\uE768"); again.Click += (o, e) => CloseOverlay(true, () => _app.Peek());
            var more = L.Row(pick, again); more.Margin = new Padding(0, T.Dpi(6), 0, T.Dpi(2)); Span(c, more);
            var keys = L.Text("단축키: 저장 " + HotkeyWindow.HotkeyText((Keys)s.HotkeyKeys) + " · 짧게 저장 " + HotkeyWindow.HotkeyText((Keys)s.HotkeyShortKeys), true, 460);
            Span(c, keys);
        }

        void BuildClips()
        {
            var c = Card("최근 클립");
            _clipRows = L.Stack(L.Text("불러오는 중…", true));
            Span(c, _clipRows);
            var folder = new TButton("저장 폴더 열기", BtnKind.Normal, "");
            folder.Click += (o, e) => CloseOverlay(false, () => _app.OpenSaveFolder());
            var lib = new TButton("클립 보관함", BtnKind.Normal, "");
            lib.Click += (o, e) => CloseOverlay(false, () => _app.ShowSettings("clips"));
            Span(c, L.Row(folder, lib));
            var s = _app.Settings.Clone();
            Task.Run(() => { try { return ClipLibrary.Scan(s).OrderByDescending(x => x.Created).Take(3).ToList(); } catch { return new List<ClipInfo>(); } })
                .ContinueWith(tk => { if (!IsDisposed && !_closing) FillClips(tk.Result); }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        void FillClips(List<ClipInfo> clips)
        {
            var t = T.Cur;
            _clipRows.SuspendLayout();
            foreach (Control k in _clipRows.Controls.Cast<Control>().ToList()) { _clipRows.Controls.Remove(k); k.Dispose(); }
            if (clips.Count == 0) _clipRows.Controls.Add(L.Text("아직 저장한 클립이 없습니다.", true));
            foreach (var clip in clips)
            {
                string path = clip.Path;
                var open = new TButton("열기", BtnKind.Normal, "");
                open.Click += (o, e) => CloseOverlay(false, () => { try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); } catch { } });
                var show = new TButton("폴더", BtnKind.Ghost, "");
                show.Click += (o, e) => CloseOverlay(false, () => { try { Process.Start("explorer.exe", "/select,\"" + path + "\""); } catch { } });
                string when = clip.Created.Date == DateTime.Today ? clip.Created.ToString("HH:mm") : clip.Created.ToString("MM-dd HH:mm");
                var name = new Label
                {
                    Text = clip.Name, AutoSize = false, AutoEllipsis = true, Width = T.Dpi(270), Height = T.Fh(22), ForeColor = t.Text, BackColor = Color.Transparent,
                    Font = t.Font, Margin = new Padding(0, T.Dpi(7), T.Dpi(6), 0), UseMnemonic = false
                };
                var sub = L.Text(when, true);
                var row = L.Row(name, sub, open, show);
                row.Margin = new Padding(0, 0, 0, T.Dpi(4));
                _clipRows.Controls.Add(row);
            }
            I18n.Apply(_clipRows);
            _clipRows.ResumeLayout(true);
            Relayout();
        }

        void BuildMixer()
        {
            var c = Card("녹음 믹서", "바로 적용 · 녹화 중인 소리에만 (Windows 음량은 그대로)");
            foreach (var ch in RecMixer.Channels())
            {
                if (!(ch["enabled"] is bool en) || !en) continue;
                string id = (string)ch["id"];
                var sl = new TSlider(0, 200, 180) { Value = Convert.ToInt32(ch["volume"]) };
                var mute = new TCheck("음소거") { Checked = (bool)ch["muted"] };
                sl.ValueChanged += (o, e) => { if (!_mixSync) RecMixer.Set(id, sl.Value, null); };
                mute.CheckedChanged += (o, e) => { if (!_mixSync) RecMixer.Set(id, null, mute.Checked); };
                _mix[id] = (sl, mute);
                Row(c, ((string)ch["label"]).Trim(), L.Row(sl, mute));
            }
            if (_mix.Count == 0) Span(c, L.Text("녹음하는 소리가 없습니다 (시스템 소리 · 마이크 녹음이 모두 꺼짐).", true, 440));
        }

        void BuildSettings()
        {
            var s = _app.Settings;
            var c = Card("빠른 설정", "↻ 표시는 바꾸면 리플레이 버퍼가 새로 시작됩니다");
            foreach (var (key, name, restart) in QuickSettings)
            {
                if (!_layout.PanelSet(key)) continue;
                string label = name + (restart ? " ↻" : "");
                switch (key)
                {
                    case "replay":
                    {
                        var opts = new List<int> { 15, 30, 45, 60, 90, 120, 180, 300 };
                        if (!opts.Contains(s.ReplaySeconds)) { opts.Add(s.ReplaySeconds); opts.Sort(); }
                        var cb = new TCombo(150, opts.Select(x => (object)(x < 60 || x % 60 != 0 ? x + "초" : x / 60 + "분")).ToArray());
                        cb.SelectedIndex = opts.IndexOf(s.ReplaySeconds);
                        cb.SelectedIndexChanged += (o, e) => { int v = opts[cb.SelectedIndex]; Change(n => n.ReplaySeconds = v, true); };
                        Row(c, label, cb);
                        break;
                    }
                    case "preset":
                    {
                        var all = QualityPresets.All(s).ToList();
                        var cur = QualityPresets.Current(s);
                        var items = new List<object>();
                        if (cur == null) items.Add("(지금 설정 · 프리셋 아님)");
                        items.AddRange(all.Select(p => (object)p.Name));
                        var cb = new TCombo(260, items.ToArray());
                        cb.SelectedIndex = cur == null ? 0 : all.FindIndex(p => p.Name == cur.Name);
                        cb.SelectedIndexChanged += (o, e) =>
                        {
                            int i = cb.SelectedIndex - (cur == null ? 1 : 0);
                            if (i < 0 || i >= all.Count) return;
                            var p = all[i];
                            Change(n => QualityPresets.Apply(n, p), true);
                        };
                        Row(c, label, cb);
                        break;
                    }
                    case "mode":
                    {
                        var seg = new TSegment("버퍼 유지", "저장 후 새로") { SelectedIndex = s.CutAfterSave ? 1 : 0 };
                        seg.SelectedIndexChanged += (o, e) => { string v = seg.SelectedIndex == 1 ? "cut" : "keep"; Change(n => n.ReplayMode = v, true); };
                        Row(c, label, seg);
                        break;
                    }
                    case "autoclip":
                    {
                        var ck = new TCheck("게임 이벤트(킬 · 골 등)에서 자동 저장") { Checked = s.AutoClip };
                        ck.CheckedChanged += (o, e) => { bool v = ck.Checked; Change(n => n.AutoClip = v, false); _app.Events.Restart(); };
                        Row(c, label, ck);
                        break;
                    }
                    case "notify":
                    {
                        var cb = new TCombo(260, OverlayToast.StyleNames.Cast<object>().ToArray());
                        cb.SelectedIndex = s.Overlay ? s.OverlayStyle : 3;
                        cb.SelectedIndexChanged += (o, e) => { int v = cb.SelectedIndex; Change(n => { n.Overlay = v != 3; if (v != 3) n.OverlayStyle = v; }, false); };
                        Row(c, label, cb);
                        break;
                    }
                    case "indicator":
                    {
                        var ck = new TCheck("버퍼가 도는 동안 작은 REPLAY 표시") { Checked = s.RecIndicator };
                        ck.CheckedChanged += (o, e) => { bool v = ck.Checked; Change(n => n.RecIndicator = v, false); _app.RefreshIndicator(); };
                        Row(c, label, ck);
                        break;
                    }
                    case "desktop":
                    {
                        var ck = new TCheck("시스템 · 게임 소리 녹음") { Checked = s.DesktopAudio };
                        ck.CheckedChanged += (o, e) => { bool v = ck.Checked; Change(n => n.DesktopAudio = v, true); };
                        Row(c, label, ck);
                        break;
                    }
                    case "mic":
                    {
                        var ck = new TCheck("마이크 녹음") { Checked = s.Microphone };
                        ck.CheckedChanged += (o, e) => { bool v = ck.Checked; Change(n => n.Microphone = v, true); };
                        Row(c, label, ck);
                        break;
                    }
                }
            }
        }

        void BuildFooter()
        {
            var quit = new TButton("Rewynd 종료", BtnKind.Danger, "");
            var restart = new TButton("Rewynd 다시 시작", BtnKind.Normal, "");
            var open = new TButton("프로그램 열기", BtnKind.Primary, "");
            Confirm(quit, "한 번 더 누르면 종료", () => CloseOverlay(true, () => _app.ExitThread()));
            Confirm(restart, "한 번 더 누르면 다시 시작", () => CloseOverlay(true, () => _app.Restart(null, false)));
            open.Click += (o, e) => CloseOverlay(false, () => _app.ShowSettings());
            var row = L.Row(quit, restart, open);
            row.Margin = new Padding(0, T.Dpi(2), 0, T.Dpi(6));
            _flow.Controls.Add(row);
            var note = L.Text("종료 · 다시 시작하면 메모리에 모아 둔 리플레이 버퍼는 비워집니다.", true, 500);
            _flow.Controls.Add(note);
        }

        /// <summary>잘못 누르지 않게: 처음 누르면 글자가 바뀌고, 3초 안에 한 번 더 누르면 실행</summary>
        static void Confirm(TButton b, string armed, Action go)
        {
            string orig = b.Text;
            bool arm = false;
            var tm = new Timer { Interval = 3000 };
            tm.Tick += (o, e) => { tm.Stop(); arm = false; b.Text = orig; };
            b.Disposed += (o, e) => tm.Dispose();
            b.Click += (o, e) =>
            {
                if (arm) { tm.Stop(); go(); return; }
                arm = true; b.Text = armed; tm.Start();
            };
        }

        /// <summary>설정 바꾸기: restart = 리플레이 버퍼를 새로 시작해야 하는 설정 (ApplySettings), 아니면 저장만</summary>
        void Change(Action<AppSettings> change, bool restart)
        {
            _changes.Add(change);
            if (restart) { var n = _app.Settings.Clone(); change(n); _app.ApplySettings(n); }
            else { change(_app.Settings); _app.Settings.Save(); }
            Refresh_();
        }

        void Relayout()
        {
            _flow.PerformLayout();
            var wa = _screen.WorkingArea;
            int h = Math.Min(_flow.PreferredSize.Height + T.Dpi(32), wa.Height - T.Dpi(48));
            if (Math.Abs(h - Height) > 2) Bounds = new Rectangle(Left, wa.Top + (wa.Height - h) / 2, Width, h);
        }

        // ─────────────────────────────────────────────
        void Refresh_()
        {
            if (IsDisposed || _closing) return;
            var e = _app.Engine; var s = _app.Settings;
            if (_stState != null)
            {
                _stState.Text = I18n.T(TrayApp.FirstLine(_app.StatusLine()));
                _stState.ForeColor = e.Running && e.State == EngineState.Buffering ? T.Cur.Text : T.Cur.SubText;
                _stBar.Value = e.Running ? e.Buffer.BufferedSeconds / Math.Max(1, s.ReplaySeconds) : 0;
                var bits = new List<string>();
                if (!string.IsNullOrEmpty(e.TargetName)) bits.Add(e.TargetName);
                if (!string.IsNullOrEmpty(e.ActiveResolution)) bits.Add(e.ActiveResolution);
                if (!string.IsNullOrEmpty(e.ActiveEncoder)) bits.Add(e.ActiveEncoder);
                bits.Add(s.FpsLabel + "fps");
                _stInfo.Text = I18n.T(string.Join(" · ", bits));
            }
            if (_toggle != null) _toggle.Text = I18n.T(e.Running ? "버퍼 일시정지" : "버퍼 시작");
            if (_mix.Count > 0)
            {
                _mixSync = true;
                try
                {
                    foreach (var ch in RecMixer.Channels())
                        if (_mix.TryGetValue((string)ch["id"], out var r))
                        {
                            int v = Convert.ToInt32(ch["volume"]); bool m = (bool)ch["muted"];
                            if (r.sl.Value != v && !r.sl.Capture) r.sl.Value = v;
                            if (r.mute.Checked != m) r.mute.Checked = m;
                        }
                }
                finally { _mixSync = false; }
            }
        }

        // ═════════════════════════════════════════════════════════════
        //  뒤 화면: 블러 (그 순간 화면을 찍어 흐리게) · 어둡게 · 완전 까맣게
        // ═════════════════════════════════════════════════════════════
        internal static Bitmap DevBlur(Bitmap src) => Backdrop.DevBlur(src);

        sealed class Backdrop : Form
        {
            public event Action Clicked;
            Bitmap _small;

            public Backdrop(Screen sc, int mode)
            {
                FormBorderStyle = FormBorderStyle.None;
                ShowInTaskbar = false;
                TopMost = true;
                StartPosition = FormStartPosition.Manual;
                Bounds = sc.Bounds;
                BackColor = Color.Black;
                DoubleBuffered = true;
                if (mode == 1) Opacity = 0.62;
                else if (mode == 0)
                {
                    try { _small = Blur(sc.Bounds); } catch (Exception ex) { Log.Write("오버레이 블러 실패: " + ex.Message); Opacity = 0.62; }
                }
            }

            protected override bool ShowWithoutActivation => true;
            protected override CreateParams CreateParams
            {
                get { var cp = base.CreateParams; cp.ExStyle |= 0x80 /*TOOLWINDOW*/ | 0x08000000 /*NOACTIVATE*/; return cp; }
            }
            protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); ExcludeFromCapture(Handle); }
            protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Clicked?.Invoke(); }

            /// <summary>화면을 찍어 1/16 로 줄이고 흐리게 한 뒤, 그릴 때 늘려서</summary>
            static Bitmap Blur(Rectangle r)
            {
                using (var full = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppRgb))
                {
                    using (var g = Graphics.FromImage(full)) g.CopyFromScreen(r.Location, Point.Empty, r.Size, CopyPixelOperation.SourceCopy);
                    return BlurImage(full);
                }
            }

            internal static Bitmap BlurImage(Bitmap full)
            {
                int w = full.Width, h = full.Height;
                Bitmap small;
                using (var mid = Shrink(full, Math.Max(1, w / 4), Math.Max(1, h / 4)))
                    small = Shrink(mid, Math.Max(1, w / 16), Math.Max(1, h / 16));
                BoxBlur(small, 1, 2);   // 작은 그림에서 몇 번 흐리게 → 늘렸을 때 격자 무늬 없이 부드럽게
                return small;
            }

            /// <summary>가로 · 세로 상자 흐림 (반지름 r, passes 번)</summary>
            static void BoxBlur(Bitmap b, int r, int passes)
            {
                var rect = new Rectangle(0, 0, b.Width, b.Height);
                var data = b.LockBits(rect, ImageLockMode.ReadWrite, PixelFormat.Format32bppRgb);
                try
                {
                    int w = b.Width, h = b.Height, stride = data.Stride;
                    var px = new byte[stride * h];
                    Marshal.Copy(data.Scan0, px, 0, px.Length);
                    var tmp = new byte[px.Length];
                    for (int p = 0; p < passes; p++)
                    {
                        Pass(px, tmp, w, h, stride, r, true);
                        Pass(tmp, px, w, h, stride, r, false);
                    }
                    Marshal.Copy(px, 0, data.Scan0, px.Length);
                }
                finally { b.UnlockBits(data); }
            }

            static void Pass(byte[] src, byte[] dst, int w, int h, int stride, int r, bool horiz)
            {
                int n = horiz ? w : h, lines = horiz ? h : w;
                for (int line = 0; line < lines; line++)
                    for (int i = 0; i < n; i++)
                    {
                        int s0 = 0, s1 = 0, s2 = 0, cnt = 0;
                        for (int k = -r; k <= r; k++)
                        {
                            int j = Math.Max(0, Math.Min(n - 1, i + k));
                            int o = horiz ? line * stride + j * 4 : j * stride + line * 4;
                            s0 += src[o]; s1 += src[o + 1]; s2 += src[o + 2]; cnt++;
                        }
                        int d = horiz ? line * stride + i * 4 : i * stride + line * 4;
                        dst[d] = (byte)(s0 / cnt); dst[d + 1] = (byte)(s1 / cnt); dst[d + 2] = (byte)(s2 / cnt); dst[d + 3] = 255;
                    }
            }

            /// <summary>개발용: 흐린 작은 그림을 화면 크기로 늘려 그린 결과 (블러 확인)</summary>
            internal static Bitmap DevBlur(Bitmap src)
            {
                using (var small = BlurImage(src))
                {
                    var outB = new Bitmap(src.Width, src.Height);
                    using (var g = Graphics.FromImage(outB))
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        using (var ia = new ImageAttributes()) { ia.SetWrapMode(WrapMode.TileFlipXY); g.DrawImage(small, new Rectangle(0, 0, src.Width, src.Height), 0, 0, small.Width, small.Height, GraphicsUnit.Pixel, ia); }
                        using (var b = new SolidBrush(Color.FromArgb(70, 0, 0, 0))) g.FillRectangle(b, 0, 0, src.Width, src.Height);
                    }
                    return outB;
                }
            }

            static Bitmap Shrink(Image src, int w, int h)
            {
                var b = new Bitmap(w, h, PixelFormat.Format32bppRgb);
                using (var g = Graphics.FromImage(b))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    using (var ia = new ImageAttributes()) { ia.SetWrapMode(WrapMode.TileFlipXY); g.DrawImage(src, new Rectangle(0, 0, w, h), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel, ia); }
                }
                return b;
            }

            protected override void OnPaintBackground(PaintEventArgs e)
            {
                var g = e.Graphics;
                if (_small == null) { g.Clear(Color.Black); return; }
                g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                using (var ia = new ImageAttributes()) { ia.SetWrapMode(WrapMode.TileFlipXY); g.DrawImage(_small, ClientRectangle, 0, 0, _small.Width, _small.Height, GraphicsUnit.Pixel, ia); }
                using (var b = new SolidBrush(Color.FromArgb(70, 0, 0, 0))) g.FillRectangle(b, ClientRectangle);
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing) { _small?.Dispose(); _small = null; }
                base.Dispose(disposing);
            }
        }
    }
}
