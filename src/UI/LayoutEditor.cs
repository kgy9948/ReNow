using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ReplayLite.UI
{
    /// <summary>
    /// 녹화 레이아웃 편집: 결과 화면과 같은 비율의 캔버스에 화면(게임 창 · 모니터)과 카메라(캡처보드)를 실시간으로 보여 주고
    /// 끌어서 옮기기 · 손잡이로 크기 조절. 위치 계산은 녹화와 같은 LayoutMath 를 쓴다.
    /// </summary>
    public sealed class LayoutEditor : ThemedForm
    {
        readonly AppSettings _s;                 // 편집용 사본
        readonly ReplayEngine _eng;
        readonly string _ffmpeg;
        RecLayout _l;
        readonly LayoutCanvas _cv;
        readonly Stack<RecLayout> _undo = new Stack<RecLayout>(), _redo = new Stack<RecLayout>();
        Size _src = new Size(1920, 1080);        // 녹화하는 화면의 크기
        bool _busy;

        /// <summary>결과 (OK 일 때): 레이아웃 · 카메라 설정이 담긴 사본</summary>
        public AppSettings Result => _s;
        /// <summary>[저장하고 적용]을 눌렀을 때 바로 적용해도 되는지 (안 되면 이유)</summary>
        public Func<RecLayout, string> CanApply;
        /// <summary>이름 붙여 저장한 레이아웃 목록이 바뀜 (취소해도 남음)</summary>
        public event Action<List<RecLayout>> SavedChanged;

        TCombo _cbRatio, _cbSide, _cbCam, _cbCamSize, _cbCamFps, _cbCamAudio, _cbMode, _cbSaved;
        IEnumerable<Control> _cbs => new Control[] { _cbRatio, _cbSide, _cbCam, _cbCamSize, _cbCamFps, _cbCamAudio, _cbMode, _cbSaved };
        TNumber _rw, _rh, _nx, _ny, _nw, _nh;
        FlowLayoutPanel _custom, _camOpts;
        Label _sizeText, _selTitle, _status;
        TCheck _ckMain, _ckCam, _ckSnap;
        TButton _btnUndo, _btnRedo;
        TInput _name;

        static readonly (string name, int w, int h)[] Ratios =
        {
            ("녹화하는 화면과 같게", 0, 0), ("16:9 (가로)", 16, 9), ("9:16 (세로 · 쇼츠)", 9, 16), ("1:1 (정사각)", 1, 1), ("4:5 (인스타 피드)", 4, 5),
            ("3:4 (세로)", 3, 4), ("4:3 (가로)", 4, 3), ("21:9 (와이드)", 21, 9), ("직접 입력", -1, -1)
        };
        static readonly int[] Sides = { 0, 720, 1080, 1440, 2160 };

        [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr h, uint a);

        public LayoutEditor(AppSettings s, ReplayEngine eng)
        {
            _s = s.Clone(); _eng = eng;
            _l = (_s.Layout ?? RecLayout.Default()).Copy().Normalize();
            _ffmpeg = ReplayEngine.FindFfmpeg(_s);
            var t = T.Cur;
            T.DpiScale = T.FormScale(this);
            Text = "녹화 레이아웃 편집";
            Icon = TrayApp.AppIcon(32);
            ClientSize = new Size(T.Dpi(1180), T.Dpi(780));
            MinimumSize = new Size(T.Dpi(860), T.Dpi(560));
            StartPosition = FormStartPosition.CenterParent;
            KeyPreview = true;

            // ── 오른쪽: 설정 ──
            var side = new Panel { Dock = DockStyle.Right, Width = T.Dpi(388), AutoScroll = true, BackColor = t.Window, Padding = new Padding(0, 0, 0, T.Dpi(12)) };
            var f = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Location = new Point(T.Dpi(16), T.Dpi(12)), BackColor = t.Window };
            side.Controls.Add(f);
            side.HandleCreated += (o, e) => { if (t.Dark) SetWindowTheme(side.Handle, "DarkMode_Explorer", null); };

            Head(f, "결과 화면", true);
            _cbRatio = new TCombo(320, Ratios.Select(r => (object)r.name).ToArray());
            Line(f, _cbRatio);
            _rw = new TNumber(1, 9999, 90); _rh = new TNumber(1, 9999, 90);
            _custom = L.Row(_rw, L.Text(":"), _rh, L.Text("(가로 : 세로)", true));
            Line(f, _custom);
            _cbSide = new TCombo(196, Sides.Select(v => (object)(v == 0 ? "크기 자동" : v == 2160 ? "4K (2160)" : v + "p")).ToArray());
            Line(f, L.Row(_cbSide, Btn("가로 ↔ 세로", BtnKind.Normal, SwapRatio)));
            _sizeText = L.Text("", true, 330);
            Line(f, _sizeText);

            Head(f, "바로 쓰는 배치");
            var pre = new FlowLayoutPanel { AutoSize = true, WrapContents = true, MaximumSize = new Size(T.Dpi(336), 0), BackColor = Color.Transparent, Margin = Padding.Empty };
            for (int i = 0; i < LayoutMath.PresetNames.Length; i++)
            {
                int n = i;
                var b = Btn(LayoutMath.PresetNames[i], BtnKind.Normal, () => Edit(() => LayoutMath.ApplyPreset(_l, n, CanvasSize(), _cv.AspectOf(LayoutItem.Main), _cv.AspectOf(LayoutItem.Cam))));
                b.Margin = new Padding(0, 0, T.Dpi(6), T.Dpi(6));
                pre.Controls.Add(b);
            }
            Line(f, pre);

            Head(f, "소스");
            _ckMain = new TCheck("화면 (게임 창 · 모니터)"); _ckCam = new TCheck("카메라 · 캡처보드");
            Line(f, L.Row(_ckMain, Btn("고르기", BtnKind.Ghost, () => Select_(LayoutItem.Main))));
            Line(f, L.Row(_ckCam, Btn("고르기", BtnKind.Ghost, () => Select_(LayoutItem.Cam))));
            _cbCam = new TCombo(276);
            Line(f, L.Row(_cbCam, IconBtn("\uE72C", () => LoadDevices())));
            _cbCamSize = new TCombo(157, VideoDevices.Sizes.Select(x => (object)(x.Length == 0 ? "해상도 자동" : x.Replace("x", " × "))).ToArray());
            _cbCamFps = new TCombo(157, VideoDevices.Rates.Select(x => (object)(x == 0 ? "프레임 자동" : x + " fps")).ToArray());
            var ins = AudioDevices.List(false);
            var aud = new List<object> { "카메라 소리 없음" }; aud.AddRange(ins);
            _cbCamAudio = new TCombo(320, aud.ToArray());
            _camOpts = L.Stack(L.Row(_cbCamSize, _cbCamFps), _cbCamAudio);
            _cbCamAudio.Margin = new Padding(0, T.Dpi(6), 0, 0);
            Line(f, _camOpts);

            _selTitle = Head(f, "고른 소스");
            _cbMode = new TCombo(320, "원본 비율 유지", "자유 조절 · 넘치는 곳 자르기", "자유 조절 · 늘려서 채우기");
            Line(f, _cbMode);
            TNumber Num() => new TNumber(-20000, 20000, 92) { Increment = 2 };
            _nx = Num(); _ny = Num(); _nw = Num(); _nh = Num();
            Label Cap(string x) { var l = L.Text(x, true); l.AutoSize = false; l.Size = new Size(T.Dpi(46), T.Dpi(20)); return l; }
            Line(f, L.Row(Cap("왼쪽"), _nx, Cap("위"), _ny));
            Line(f, L.Row(Cap("너비"), _nw, Cap("높이"), _nh));
            var acts = new FlowLayoutPanel { AutoSize = true, WrapContents = true, MaximumSize = new Size(T.Dpi(336), 0), BackColor = Color.Transparent, Margin = Padding.Empty };
            foreach (var b in new[] {
                Btn("화면에 맞추기", BtnKind.Normal, () => FitSel(false)), Btn("화면 채우기", BtnKind.Normal, () => FitSel(true)), Btn("가운데로", BtnKind.Normal, CenterSel),
                Btn("맨 앞으로", BtnKind.Normal, () => Order(true)), Btn("맨 뒤로", BtnKind.Normal, () => Order(false)) })
            { b.Margin = new Padding(0, 0, T.Dpi(6), T.Dpi(6)); acts.Controls.Add(b); }
            Line(f, acts);

            Head(f, "저장한 레이아웃");
            _cbSaved = new TCombo(224);
            Line(f, L.Row(_cbSaved, Btn("지우기", BtnKind.Ghost, DeleteSaved)));
            _name = new TInput(224);
            Line(f, L.Row(_name, Btn("이름으로 저장", BtnKind.Normal, SaveNamed)));

            // ── 아래 ──
            var bar = new Panel { Dock = DockStyle.Bottom, Height = T.Fh(54), BackColor = t.Window };
            _btnUndo = Btn("되돌리기", BtnKind.Ghost, Undo); _btnRedo = Btn("다시 하기", BtnKind.Ghost, Redo);
            _ckSnap = new TCheck("가장자리 · 가운데에 맞춤") { Checked = true };
            var left = L.Row(_btnUndo, _btnRedo, Btn("초기화", BtnKind.Ghost, Reset), _ckSnap);
            left.Location = new Point(T.Dpi(14), T.Dpi(10)); _ckSnap.Margin = new Padding(T.Dpi(10), T.Dpi(6), 0, 0);
            var right = L.Row(Btn("취소", BtnKind.Normal, () => { DialogResult = DialogResult.Cancel; Close(); }), Btn("저장하고 적용", BtnKind.Primary, Accept));
            bar.Controls.Add(left); bar.Controls.Add(right);
            bar.Layout += (o, e) => right.Location = new Point(bar.ClientSize.Width - right.Width - T.Dpi(12), T.Dpi(10));

            _status = new Label { Dock = DockStyle.Bottom, Height = T.Fh(24), ForeColor = t.SubText, BackColor = t.Window, Font = t.Small, Padding = new Padding(T.Dpi(16), 0, 0, 0), TextAlign = ContentAlignment.MiddleLeft,
                Text = "끌어서 옮기기 · 손잡이로 크기 조절 · Shift 비율 고정 · Alt 맞춤 끄기 · 방향키로 조금씩 (Shift 크게) · Ctrl+Z 되돌리기", AutoEllipsis = true };
            _cv = new LayoutCanvas { Dock = DockStyle.Fill };
            Controls.Add(_cv); Controls.Add(_status); Controls.Add(bar); Controls.Add(side);
            _cv.BringToFront();

            _cv.BeforeChange += PushUndo;
            _cv.Changed += Sync;
            _cv.SelectionChanged += Sync;
            _ckSnap.CheckedChanged += (o, e) => _cv.Snap = _ckSnap.Checked;

            _cbRatio.SelectedIndexChanged += (o, e) => { if (_busy) return; var r = Ratios[_cbRatio.SelectedIndex]; Edit(() => { if (r.w >= 0) { _l.RatioW = r.w; _l.RatioH = r.h; } else { var c = CanvasSize(); _l.RatioW = (int)_rw.Value; _l.RatioH = (int)_rh.Value; if (_l.RatioW <= 1 && _l.RatioH <= 1) { _l.RatioW = 3; _l.RatioH = 2; } _forceCustom = true; } }); };
            void Cust(object o, EventArgs e) { if (_busy) return; _forceCustom = true; Edit(() => { _l.RatioW = (int)_rw.Value; _l.RatioH = (int)_rh.Value; }, true); }
            _rw.ValueChanged += Cust; _rh.ValueChanged += Cust;
            _cbSide.SelectedIndexChanged += (o, e) => { if (!_busy) Edit(() => _l.ShortSide = Sides[_cbSide.SelectedIndex]); };
            _ckMain.CheckedChanged += (o, e) => { if (!_busy) Edit(() => { _l.Get(LayoutItem.Main).Hidden = !_ckMain.Checked; }); };
            _ckCam.CheckedChanged += (o, e) => { if (!_busy) { Edit(() => { _l.Get(LayoutItem.Cam).Hidden = !_ckCam.Checked; }); StartCamera(); } };
            _cbMode.SelectedIndexChanged += (o, e) =>
            {
                if (_busy || Sel == null) return;
                Edit(() => { if (_cbMode.SelectedIndex == LayoutItem.Keep) Tighten(Sel); Sel.Mode = _cbMode.SelectedIndex; });
            };
            void Nums(object o, EventArgs e)
            {
                if (_busy || Sel == null) return;
                Edit(() =>
                {
                    var c = CanvasSize(); double a = _cv.AspectOf(Sel.Src);
                    double w = Math.Max(16, (double)_nw.Value), h = Math.Max(16, (double)_nh.Value);
                    if (Sel.Mode == LayoutItem.Keep && a > 0) { if (o == _nh) w = h * a; else h = w / a; }
                    Sel.X = (double)_nx.Value / c.Width; Sel.Y = (double)_ny.Value / c.Height;
                    Sel.W = Math.Min(LayoutMath.MaxScale, w / c.Width); Sel.H = Math.Min(LayoutMath.MaxScale, h / c.Height);
                }, true, o as Control);
            }
            foreach (var n in new[] { _nx, _ny, _nw, _nh }) { n.ValueChanged += Nums; n.Box.LostFocus += (o, e) => Sync(); }
            _cbCam.SelectedIndexChanged += (o, e) =>
            {
                if (_busy) return;
                _s.LayoutCam = _cbCam.SelectedIndex <= 0 ? "" : _devs[_cbCam.SelectedIndex - 1];
                if (_s.LayoutCam.Length > 0 && _l.Get(LayoutItem.Cam).Hidden) Edit(() => _l.Get(LayoutItem.Cam).Hidden = false);
                StartCamera(); Sync();
            };
            _cbCamSize.SelectedIndexChanged += (o, e) => { if (_busy) return; _s.LayoutCamSize = VideoDevices.Sizes[_cbCamSize.SelectedIndex]; StartCamera(); };
            _cbCamFps.SelectedIndexChanged += (o, e) => { if (_busy) return; _s.LayoutCamFps = VideoDevices.Rates[_cbCamFps.SelectedIndex]; StartCamera(); };
            _cbCamAudio.SelectedIndexChanged += (o, e) => { if (!_busy) _s.LayoutCamAudioId = _cbCamAudio.SelectedIndex <= 0 ? "" : ins[_cbCamAudio.SelectedIndex - 1].Id; };
            _cbSaved.SelectedIndexChanged += (o, e) => { int at = _cbSaved.SelectedIndex; if (!_busy && at > 0) { var v = _s.SavedLayouts[at - 1]; _name.Text = v.Name; _forceCustom = false; Edit(() => { _l = v.Copy().Normalize(); }); PickSaved(at); StartCamera(); } };

            _busy = true;
            _cbCamSize.SelectedIndex = Math.Max(0, Array.IndexOf(VideoDevices.Sizes, _s.LayoutCamSize ?? ""));
            _cbCamFps.SelectedIndex = Math.Max(0, Array.IndexOf(VideoDevices.Rates, _s.LayoutCamFps));
            _cbCamAudio.SelectedIndex = Math.Max(0, ins.FindIndex(d => d.Id == _s.LayoutCamAudioId) + 1);
            _busy = false;
            FillSaved(null);
            _devs = string.IsNullOrEmpty(_s.LayoutCam) ? new List<string>() : new List<string> { _s.LayoutCam };
            FillDevices();
            _cv.SelectedSrc = LayoutItem.Main;
            _cv.SetAspect(LayoutItem.Cam, _l.Get(LayoutItem.Cam).Aspect);
            if (ReplayEngine.ResolveScreen(_s, out _, out int w0, out int h0, out _)) _src = new Size(w0, h0);
            else if (_s.Target == TargetKind.Device) { VideoDevices.Size(_s, out w0, out h0); _src = new Size(w0, h0); }
            _cv.SetAspect(LayoutItem.Main, _src.Width / (double)_src.Height);
            Sync();

            Shown += (o, e) =>
            {
                // 편집 창이 모니터 녹화 · 미리 보기에 되비치지 않게 (Windows 10 2004 이상, 아니면 그냥 보임)
                try { SetWindowDisplayAffinity(Handle, 0x11); } catch { }
                StartScreen(); LoadDevices(); StartCamera(); _tick.Start();
            };
            _tick.Tick += (o, e) => Tick();
            FormClosed += (o, e) => { _tick.Dispose(); StopPreviews(); _cv.DisposeImages(); };
        }

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr h, string app, string id);

        // ── 화면 만들기 도우미 ──
        Label Head(FlowLayoutPanel f, string text, bool first = false)
        {
            var l = L.Text(text); l.Font = T.Cur.Bold; l.Margin = new Padding(0, T.Dpi(first ? 0 : 14), 0, T.Dpi(6));
            f.Controls.Add(l);
            return l;
        }
        static void Line(FlowLayoutPanel f, Control c) { c.Margin = new Padding(0, 0, 0, T.Dpi(6)); f.Controls.Add(c); }
        TButton Btn(string text, BtnKind k, Action a) { var b = new TButton(text, k); b.Click += (o, e) => a(); return b; }
        TButton IconBtn(string icon, Action a) { var b = new TButton("", BtnKind.Normal, icon); b.Click += (o, e) => a(); return b; }

        // ── 상태 ──
        LayoutItem Sel => _cv.SelectedSrc == null ? null : _l.Get(_cv.SelectedSrc);
        bool _forceCustom;
        int CapHeight()
        {
            bool hw = true;
            try { hw = Encoders.Resolve(_s.Encoder, Encoders.Parse(_s.ProbeResult).Available, _s.Codec).Hardware; } catch { }
            return LayoutMath.Cap(_s, hw);
        }
        Size CanvasSize() => LayoutMath.Canvas(_l, _src.Width, _src.Height, CapHeight());

        void Select_(string src) { _cv.SelectedSrc = src; Sync(); }

        /// <summary>바꾸기 전에 되돌리기에 넣고 → 바꾸고 → 화면에 반영. typing: 숫자를 치는 동안은 되돌리기를 하나로 묶음</summary>
        void Edit(Action a, bool typing = false, Control from = null)
        {
            if (!typing || !_typing) PushUndo();
            _typing = typing;
            a();
            _editing = from;
            try { Sync(); } finally { _editing = null; }
        }
        bool _typing; Control _editing;

        /// <summary>저장한 레이아웃 목록의 선택만 바꿈 (불러오지 않음). 배치가 바뀌면 풀어 두어야 같은 것을 다시 골라 불러올 수 있다</summary>
        void PickSaved(int i) { if (_cbSaved.SelectedIndex == i) return; bool b = _busy; _busy = true; try { _cbSaved.SelectedIndex = i; } finally { _busy = b; } }

        void PushUndo() { PickSaved(0); _undo.Push(_l.Copy()); _redo.Clear(); _typing = false; }
        void Undo() { if (_undo.Count == 0) return; PickSaved(0); _redo.Push(_l.Copy()); _l = _undo.Pop(); _typing = false; _forceCustom = false; Sync(); }
        void Redo() { if (_redo.Count == 0) return; PickSaved(0); _undo.Push(_l.Copy()); _l = _redo.Pop(); _typing = false; _forceCustom = false; Sync(); }
        void Reset() { _forceCustom = false; Edit(() => { double a = _l.Get(LayoutItem.Cam).Aspect; _l = RecLayout.Default(); _l.Get(LayoutItem.Cam).Aspect = a; }); }

        void SwapRatio() => Edit(() =>
        {
            var c = CanvasSize();
            if (_l.RatioW > 0) { int w = _l.RatioW; _l.RatioW = _l.RatioH; _l.RatioH = w; }
            else { int g = Gcd(c.Width, c.Height); _l.RatioW = c.Height / g; _l.RatioH = c.Width / g; }
        });
        static int Gcd(int a, int b) { while (b != 0) { int r = a % b; a = b; b = r; } return Math.Max(1, a); }

        /// <summary>원본 비율 유지일 때: 자리를 실제로 그려지는 네모에 딱 맞춤 (보이는 결과는 같음)</summary>
        void Tighten(LayoutItem i)
        {
            var c = CanvasSize(); double a = _cv.AspectOf(i.Src); if (a <= 0) return;
            int keep = i.Mode; i.Mode = LayoutItem.Keep;
            var d = LayoutMath.Draw(i, c, a); i.Mode = keep;
            i.X = d.X / c.Width; i.Y = d.Y / c.Height; i.W = d.Width / c.Width; i.H = d.Height / c.Height;
        }

        void FitSel(bool cover)
        {
            var i = Sel; if (i == null) return;
            Edit(() =>
            {
                var c = CanvasSize(); double a = _cv.AspectOf(i.Src), ca = c.Width / (double)c.Height;
                i.X = i.Y = 0; i.W = i.H = 1;
                if (i.Mode != LayoutItem.Keep || a <= 0) return;
                bool wide = a > ca;
                if (cover == wide) { i.W = a / ca; i.X = (1 - i.W) / 2; } else { i.H = ca / a; i.Y = (1 - i.H) / 2; }
            });
        }
        void CenterSel() { var i = Sel; if (i != null) Edit(() => { i.X = (1 - i.W) / 2; i.Y = (1 - i.H) / 2; }); }
        void Order(bool front) { var i = Sel; if (i != null) Edit(() => { _l.Items.Remove(i); if (front) _l.Items.Add(i); else _l.Items.Insert(0, i); }); }

        /// <summary>레이아웃 → 화면의 모든 칸</summary>
        void Sync()
        {
            if (_busy || _cv == null) return;
            _busy = true;
            try
            {
                foreach (var i in _l.Items) if (i.Mode == LayoutItem.Keep && !_cv.Dragging) Tighten(i);
                var c = CanvasSize();
                _cv.SetLayout(_l, c);
                int ri = Array.FindIndex(Ratios, r => r.w == _l.RatioW && r.h == _l.RatioH);
                if (ri < 0 || _forceCustom) ri = Ratios.Length - 1;
                _cbRatio.SelectedIndex = ri;
                _custom.Visible = ri == Ratios.Length - 1;
                if (_custom.Visible) { if (!_rw.Box.Focused) _rw.Value = _l.RatioW; if (!_rh.Box.Focused) _rh.Value = _l.RatioH; }
                int si = Array.IndexOf(Sides, _l.ShortSide); _cbSide.SelectedIndex = si < 0 ? 0 : si;
                int cap = CapHeight();
                int want = _l.ShortSide > 0 ? _l.ShortSide : Math.Min(_src.Width, _src.Height);
                _sizeText.Text = I18n.T($"녹화 크기 {c.Width} × {c.Height}") + (cap > 0 && want > cap ? "\n" + I18n.T($"출력 해상도 · 성능 프리셋 때문에 {cap}p 까지만 녹화됩니다.") : "");
                var m = _l.Get(LayoutItem.Main); var cam = _l.Get(LayoutItem.Cam);
                _ckMain.Checked = !m.Hidden; _ckCam.Checked = !cam.Hidden;
                _camOpts.Visible = !string.IsNullOrEmpty(_s.LayoutCam);
                var s = Sel;
                _selTitle.Text = s == null ? "고른 소스" : s.Src == LayoutItem.Main ? "고른 소스: 화면" : "고른 소스: 카메라";
                foreach (var x in new Control[] { _cbMode, _nx, _ny, _nw, _nh }) x.Enabled = s != null;
                if (s != null)
                {
                    _cbMode.SelectedIndex = s.Mode;
                    void N(TNumber n, double v) { if (n != _editing) n.Value = (decimal)Math.Round(v); }
                    N(_nx, s.X * c.Width); N(_ny, s.Y * c.Height); N(_nw, s.W * c.Width); N(_nh, s.H * c.Height);
                }
                _btnUndo.Enabled = _undo.Count > 0; _btnRedo.Enabled = _redo.Count > 0;
            }
            finally { _busy = false; }
        }

        // ── 저장한 레이아웃 ──
        void FillSaved(string select)
        {
            if (_s.SavedLayouts == null) _s.SavedLayouts = new List<RecLayout>();
            _s.SavedLayouts.RemoveAll(x => x == null || string.IsNullOrWhiteSpace(x.Name));
            foreach (var x in _s.SavedLayouts) x.Normalize();
            _busy = true;
            _cbSaved.SetItems(new object[] { I18n.T(_s.SavedLayouts.Count == 0 ? "저장한 레이아웃 없음" : "불러올 레이아웃 고르기") }.Concat(_s.SavedLayouts.Select(x => (object)x.Name)), 0);
            _cbSaved.SelectedIndex = select == null ? 0 : _s.SavedLayouts.FindIndex(x => x.Name == select) + 1;
            _busy = false;
        }
        void SaveNamed()
        {
            string n = _name.Text.Trim(); if (n.Length > 40) n = n.Substring(0, 40);
            if (n.Length == 0) { _status.Text = "저장할 이름을 적어 주세요."; _name.Box.Focus(); return; }
            var c = _l.Copy(); c.Name = n;
            int at = _s.SavedLayouts.FindIndex(x => x.Name == n);
            if (at >= 0) _s.SavedLayouts[at] = c; else _s.SavedLayouts.Add(c);
            FillSaved(n);
            _status.Text = I18n.T("레이아웃을 저장했습니다: ") + n;
            SavedChanged?.Invoke(_s.SavedLayouts);
        }
        void DeleteSaved()
        {
            int i = _cbSaved.SelectedIndex - 1; if (i < 0) return;
            _s.SavedLayouts.RemoveAt(i); FillSaved(null); _name.Text = "";
            SavedChanged?.Invoke(_s.SavedLayouts);
        }

        void Accept()
        {
            string no = CanApply?.Invoke(_l);
            if (no != null) { I18n.Box(this, no, "Rewynd", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            foreach (var i in _l.Items) if (i.Src == LayoutItem.Cam) i.Aspect = _cv.AspectOf(i.Src);
            _l.Name = null;
            _s.Layout = _l; _s.LayoutOn = true;
            // 녹화가 카메라를 열 수 있게 여기서 연 것은 먼저 닫는다
            _tick.Stop(); StopPreviews();
            DialogResult = DialogResult.OK; Close();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys k)
        {
            if (k == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); return true; }
            if (!FocusedText(this))
            {
                if (k == (Keys.Control | Keys.Z)) { Undo(); return true; }
                if (k == (Keys.Control | Keys.Y) || k == (Keys.Control | Keys.Shift | Keys.Z)) { Redo(); return true; }
                int st = (k & Keys.Shift) != 0 ? 10 : 1; int dx = 0, dy = 0;
                switch (k & Keys.KeyCode) { case Keys.Left: dx = -st; break; case Keys.Right: dx = st; break; case Keys.Up: dy = -st; break; case Keys.Down: dy = st; break; }
                if ((dx != 0 || dy != 0) && (k & Keys.Control) == 0 && Sel != null && !_cbs.Any(x => x.Focused)) // 목록 칸을 고른 상태면 방향키는 그 칸이 씀
                { var c = CanvasSize(); Edit(() => { Sel.X += dx * 2.0 / c.Width; Sel.Y += dy * 2.0 / c.Height; }, true); return true; }
            }
            return base.ProcessCmdKey(ref msg, k);
        }
        static bool FocusedText(Control c) => (c is TextBoxBase && c.Focused) || c.Controls.Cast<Control>().Any(FocusedText);

        // ═════════════ 실시간 미리 보기 ═════════════
        /// <summary>미리 보기용 작은 FFmpeg: 원본 비율 그대로 초당 10장 JPEG</summary>
        sealed class Preview : IDisposable
        {
            readonly PreviewPipe _pipe; readonly Process _p;
            public volatile byte[] Jpg; public volatile bool Ended; public string Err = "";
            public Preview(string ffmpeg, string input, string filter)
            {
                _pipe = new PreviewPipe("ReNow_" + Process.GetCurrentProcess().Id + "_ed" + Guid.NewGuid().ToString("N").Substring(0, 8), j => Jpg = j);
                _pipe.Start();
                string a = "-hide_banner -nostdin -nostats -loglevel error -y " + input + "-filter_complex \"" + filter + "[v]\" -map \"[v]\" -fps_mode passthrough -c:v mjpeg -threads 1 -q:v 5 -flush_packets 1 -f image2pipe \"" + _pipe.Path + "\"";
                try
                {
                    _p = Process.Start(new ProcessStartInfo(ffmpeg, a) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, StandardErrorEncoding = Encoding.UTF8 });
                    Native.AttachToKillJob(_p.Handle);
                    _p.ErrorDataReceived += (o, e) => { if (e.Data != null) Err = e.Data; };
                    _p.EnableRaisingEvents = true; _p.Exited += (o, e) => Ended = true;
                    _p.BeginErrorReadLine();
                }
                catch { _pipe.Dispose(); throw; }
            }
            public void Dispose()
            {
                try { if (!_p.HasExited) { _p.Kill(); _p.WaitForExit(2000); } } catch { }
                _pipe.Dispose(); try { _p.Dispose(); } catch { }
            }
        }

        Preview _pvMain, _pvCam;
        string _mainSrc;
        readonly Timer _tick = new Timer { Interval = 66 };
        List<string> _devs = new List<string>();
        byte[] _lastMain, _lastCam; int _slow;

        void StopPreviews() { _pvMain?.Dispose(); _pvMain = null; _pvCam?.Dispose(); _pvCam = null; }

        void StartScreen()
        {
            _pvMain?.Dispose(); _pvMain = null; _mainSrc = null; _lastMain = null;
            if (_ffmpeg == null) { _cv.SetMessage(LayoutItem.Main, "FFmpeg 가 없어 미리 볼 수 없습니다"); return; }
            if (_s.Target == TargetKind.Device) { OpenDevice(_s.VideoDevice, _s.VideoDeviceSize, _s.VideoDeviceFps, LayoutItem.Main); return; }
            if (!ReplayEngine.ResolveScreen(_s, out string src, out int w, out int h, out string name))
            { _cv.SetMessage(LayoutItem.Main, "녹화할 창이 아직 켜져 있지 않습니다"); return; }
            _mainSrc = src + "|" + w + "x" + h;
            _cv.SetMessage(LayoutItem.Main, "화면 불러오는 중…");
            _src = new Size(w, h); _cv.SetAspect(LayoutItem.Main, w / (double)h);
            double k = Math.Min(1, 960.0 / Math.Max(w, h));
            int pw = Math.Max(16, (int)(w * k) & ~1), ph = Math.Max(16, (int)(h * k) & ~1);
            try { _pvMain = new Preview(_ffmpeg, "", $"gfxcapture={src}:capture_cursor={(_s.CaptureCursor ? 1 : 0)}:max_framerate=12:width={pw}:height={ph}:resize_mode=scale,hwdownload,format=bgra,format=yuvj420p"); }
            catch (Exception ex) { Log.Write("레이아웃 미리 보기 실패: " + ex.Message); }
            Sync();
        }

        void StartCamera()
        {
            if (!IsHandleCreated || !Visible) return;
            _pvCam?.Dispose(); _pvCam = null; _lastCam = null;
            _cv.ClearImage(LayoutItem.Cam);
            if (string.IsNullOrEmpty(_s.LayoutCam)) { _cv.SetMessage(LayoutItem.Cam, "오른쪽에서 카메라를 고르세요"); return; }
            if (_s.Target == TargetKind.Device && _s.LayoutCam == _s.VideoDevice) { _cv.SetMessage(LayoutItem.Cam, "캡처 대상과 같은 장치입니다. 다른 카메라를 고르세요"); return; }
            if (_l.Get(LayoutItem.Cam).Hidden) return;
            OpenDevice(_s.LayoutCam, _s.LayoutCamSize, _s.LayoutCamFps, LayoutItem.Cam);
        }

        void OpenDevice(string dev, string size, int fps, string slot)
        {
            if (_ffmpeg == null || string.IsNullOrEmpty(dev)) { _cv.SetMessage(slot, "캡처보드 · 웹캠을 고르세요"); return; }
            _cv.SetMessage(slot, "카메라 여는 중…");
            if (SourceFeed.DevicePreview.ContainsKey(dev)) return;   // 지금 녹화가 쓰는 중 → 그 미리 보기를 같이 씀
            if (_eng.Running && _eng.CurrentSettings.Target == TargetKind.Device && _eng.CurrentSettings.VideoDevice == dev) { var _ = ShowStill(slot); return; }
            try
            {
                var p = new Preview(_ffmpeg, VideoDevices.InputArgs(dev, size, fps), "[0:v]" + SourceFeed.EditorPreview);
                if (slot == LayoutItem.Cam) _pvCam = p; else _pvMain = p;
            }
            catch (Exception ex) { Log.Write("레이아웃 카메라 미리 보기 실패: " + ex.Message); }
        }

        /// <summary>레이아웃 없이 그 장치를 녹화하는 중이면 두 번 열 수 없으므로 버퍼의 마지막 장면을 보여 줌</summary>
        async Task ShowStill(string slot)
        {
            var bmp = await Task.Run(() => Screenshot.LastFrame(_s, _eng));
            if (IsDisposed) { bmp?.Dispose(); return; }
            if (bmp != null) { _cv.SetImage(slot, bmp); Sync(); } else _cv.SetMessage(slot, "이 장치는 지금 녹화에 쓰이고 있습니다");
        }

        void Tick()
        {
            bool dirty = false;
            byte[] m = _pvMain?.Jpg ?? (_s.Target == TargetKind.Device ? Shared(_s.VideoDevice) : null), c = _pvCam?.Jpg ?? Shared(_s.LayoutCam);
            if (m != null && m != _lastMain) { _lastMain = m; dirty |= Show(LayoutItem.Main, m); }
            if (_l.Get(LayoutItem.Cam).Hidden) c = null;
            if (c != null && c != _lastCam) { _lastCam = c; dirty |= Show(LayoutItem.Cam, c); }
            if (_pvCam != null && _pvCam.Ended && _pvCam.Jpg == null) _cv.SetMessage(LayoutItem.Cam, "카메라를 열 수 없습니다 (다른 프로그램이 쓰는 중이거나 지원하지 않는 해상도)");
            if (dirty) _cv.Invalidate();
            // 창이 새로 켜지거나 크기가 바뀌면 2초 안에 따라감
            if (++_slow % 30 == 0 && _s.Target != TargetKind.Device && !_cv.Dragging)
            {
                bool ok = ReplayEngine.ResolveScreen(_s, out string src, out int w, out int h, out _);
                if (ok ? src + "|" + w + "x" + h != _mainSrc || (_pvMain != null && _pvMain.Ended) : _mainSrc != null) StartScreen();
            }
        }
        static byte[] Shared(string dev) => !string.IsNullOrEmpty(dev) && SourceFeed.DevicePreview.TryGetValue(dev, out var j) ? j : null;

        bool Show(string slot, byte[] jpg)
        {
            try
            {
                double old = _cv.AspectOf(slot);
                using (var im = Image.FromStream(new MemoryStream(jpg))) _cv.SetImage(slot, new Bitmap(im), slot == LayoutItem.Cam || _s.Target == TargetKind.Device);
                double a = _cv.AspectOf(slot);
                if (Math.Abs(a - old) > 0.01)
                {
                    if (slot == LayoutItem.Main) { _src = VideoSize(a); }
                    if (!_cv.Dragging) Sync();
                }
                return true;
            }
            catch { return false; }
        }
        Size VideoSize(double aspect) { VideoDevices.Size(_s, out int w, out int h); return new Size((int)Math.Round(h * aspect), h); }

        // ── 카메라 목록 ──
        void LoadDevices()
        {
            Task.Run(() => VideoDevices.List(_ffmpeg)).ContinueWith(k =>
            {
                try { BeginInvoke((Action)(() => { if (IsDisposed) return; _devs = new List<string>(k.Result); if (!string.IsNullOrEmpty(_s.LayoutCam) && !_devs.Contains(_s.LayoutCam)) _devs.Insert(0, _s.LayoutCam); FillDevices(); })); }
                catch (InvalidOperationException) { }
            });
        }
        void FillDevices()
        {
            bool b = _busy; _busy = true;
            _cbCam.SetItems(new object[] { I18n.T("카메라 · 캡처보드 없음") }.Concat(_devs.Cast<object>()), 0);
            _cbCam.SelectedIndex = string.IsNullOrEmpty(_s.LayoutCam) ? 0 : _devs.IndexOf(_s.LayoutCam) + 1;
            _busy = b;
        }

        // ── 개발용 (--shot-pages layout): 마우스 끌기를 흉내 내 옮기기 · 크기 조절을 시험하고 결과를 돌려줌 ──
        internal LayoutCanvas DevCanvas => _cv;
        internal RecLayout DevLayout => _l;
        internal void DevRatio(int i) => _cbRatio.SelectedIndex = i;
        internal void DevPreset(int n) => Edit(() => LayoutMath.ApplyPreset(_l, n, CanvasSize(), _cv.AspectOf(LayoutItem.Main), _cv.AspectOf(LayoutItem.Cam)));
        internal void DevUndo() => Undo();
        internal void DevSelect(string s) => Select_(s);
        internal void DevAccept() => Accept();
        internal void DevCustom(int w, int h) { _cbRatio.SelectedIndex = Ratios.Length - 1; _rw.Value = w; _rh.Value = h; }
        internal void DevReset() => Reset();
        internal void DevSave(string name) { _name.Text = name; SaveNamed(); }
        internal void DevLoad(int i) => _cbSaved.SelectedIndex = i;
        internal void DevDelete() => DeleteSaved();
    }

    /// <summary>결과 화면과 같은 비율의 편집 캔버스</summary>
    internal sealed class LayoutCanvas : Control
    {
        RecLayout _l; Size _c = new Size(1920, 1080);
        readonly Dictionary<string, Image> _img = new Dictionary<string, Image>();
        readonly Dictionary<string, double> _asp = new Dictionary<string, double>();
        readonly Dictionary<string, string> _msg = new Dictionary<string, string>();
        public string SelectedSrc;
        public bool Snap = true;
        public bool Dragging { get; private set; }
        public event Action BeforeChange, Changed, SelectionChanged;
        const int L_ = 1, R_ = 2, T_ = 4, B_ = 8, Whole = 16;
        int _edge; Point _down; RectangleF _start; bool _pushed;
        float? _guideX, _guideY;

        public LayoutCanvas()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        }

        public void SetLayout(RecLayout l, Size canvas) { _l = l; _c = canvas; Invalidate(); }
        public double AspectOf(string s) => _asp.TryGetValue(s, out var a) && a > 0 ? a : 16 / 9.0;
        public void SetAspect(string s, double a) { if (a > 0) _asp[s] = a; }
        public void SetMessage(string s, string m) { if (_msg.TryGetValue(s, out var o) && o == m && !_img.ContainsKey(s)) return; ClearImage(s); _msg[s] = m; Invalidate(); }
        public void ClearImage(string s) { if (_img.TryGetValue(s, out var i)) { _img.Remove(s); i.Dispose(); Invalidate(); } }
        public void SetImage(string s, Image im, bool aspect = true)
        {
            ClearImage(s); _img[s] = im;
            if (aspect) _asp[s] = im.Width / (double)im.Height;
        }
        public void DisposeImages() { foreach (var i in _img.Values) i.Dispose(); _img.Clear(); }

        RectangleF View()
        {
            float pad = T.Dpi(34);
            float k = Math.Max(0.01f, Math.Min((Width - pad * 2) / _c.Width, (Height - pad * 2) / _c.Height));
            float w = _c.Width * k, h = _c.Height * k;
            return new RectangleF((Width - w) / 2, (Height - h) / 2, w, h);
        }
        float K => View().Width / _c.Width;
        RectangleF Px(LayoutItem i) => new RectangleF((float)(i.X * _c.Width), (float)(i.Y * _c.Height), (float)(i.W * _c.Width), (float)(i.H * _c.Height));
        RectangleF ToView(RectangleF r) { var v = View(); float k = K; return new RectangleF(v.X + r.X * k, v.Y + r.Y * k, r.Width * k, r.Height * k); }
        LayoutItem Sel => _l?.Get(SelectedSrc ?? "");

        int EdgeAt(LayoutItem i, Point p)
        {
            var v = ToView(Px(i)); float k = T.Dpi(9);
            bool inX = p.X > v.Left - k && p.X < v.Right + k, inY = p.Y > v.Top - k && p.Y < v.Bottom + k;
            if (!inX || !inY) return 0;
            int e = (Math.Abs(p.X - v.Left) < k ? L_ : Math.Abs(p.X - v.Right) < k ? R_ : 0) | (Math.Abs(p.Y - v.Top) < k ? T_ : Math.Abs(p.Y - v.Bottom) < k ? B_ : 0);
            return e != 0 ? e : Whole;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e); Focus();
            if (e.Button != MouseButtons.Left || _l == null) return;
            // 고른 소스의 손잡이가 먼저, 그다음 맨 앞 소스부터
            var s = Sel; int ed = s != null && !s.Hidden ? EdgeAt(s, e.Location) : 0;
            if (ed == 0 || ed == Whole)
            {
                LayoutItem hit = null;
                for (int i = _l.Items.Count - 1; i >= 0 && hit == null; i--)
                    if (!_l.Items[i].Hidden && ToView(Px(_l.Items[i])).Contains(e.Location)) hit = _l.Items[i];
                if (hit != null && hit != s) { s = hit; ed = Whole; SelectedSrc = s.Src; SelectionChanged?.Invoke(); }
                else if (hit == null && ed == 0) { return; }
            }
            _edge = ed; _down = e.Location; _start = Px(s); _pushed = false; Dragging = true;
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!Dragging) { UpdateCursor(e.Location); return; }
            if (!_pushed && Math.Abs(e.X - _down.X) + Math.Abs(e.Y - _down.Y) < 3) return;
            var s = Sel; if (s == null) return;
            if (!_pushed) { BeforeChange?.Invoke(); _pushed = true; }
            float k = K, dx = (e.X - _down.X) / k, dy = (e.Y - _down.Y) / k;
            bool snap = Snap && (ModifierKeys & Keys.Alt) == 0, shift = (ModifierKeys & Keys.Shift) != 0;
            var r = _edge == Whole ? DoMove(s, dx, dy, snap) : DoSize(s, dx, dy, snap, s.Mode == LayoutItem.Keep || shift);
            s.X = r.X / _c.Width; s.Y = r.Y / _c.Height; s.W = r.Width / _c.Width; s.H = r.Height / _c.Height;
            Changed?.Invoke(); Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            bool was = Dragging && _pushed;
            Dragging = false; _guideX = _guideY = null;
            if (was) Changed?.Invoke();
            Invalidate();
        }

        /// <summary>맞출 선: 결과 화면 가장자리 · 가운데, 다른 소스의 가장자리</summary>
        IEnumerable<float> Lines(LayoutItem me, bool x)
        {
            float n = x ? _c.Width : _c.Height;
            yield return 0; yield return n / 2; yield return n;
            foreach (var i in _l.Items) if (i != me && !i.Hidden) { var r = Px(i); yield return x ? r.Left : r.Top; yield return x ? r.Right : r.Bottom; }
        }
        bool Near(LayoutItem me, bool x, float v, out float line)
        {
            line = 0; float best = T.Dpi(8) / K; bool ok = false;
            foreach (var l in Lines(me, x)) if (Math.Abs(l - v) < best) { best = Math.Abs(l - v); line = l; ok = true; }
            return ok;
        }

        RectangleF DoMove(LayoutItem s, float dx, float dy, bool snap)
        {
            var r = _start; r.Offset(dx, dy);
            _guideX = _guideY = null;
            if (snap)
            {
                float Best(bool x, float a, float n, out float? g)
                {
                    g = null; float d = float.MaxValue;
                    foreach (var v in new[] { a, a + n / 2, a + n }) if (Near(s, x, v, out float l) && Math.Abs(l - v) < Math.Abs(d)) { d = l - v; g = l; }
                    return g == null ? 0 : d;
                }
                r.X += Best(true, r.X, r.Width, out _guideX); r.Y += Best(false, r.Y, r.Height, out _guideY);
            }
            // 완전히 밖으로 나가 잃어버리지 않게 조금은 남긴다
            float keep = Math.Min(40, Math.Min(r.Width, r.Height) / 2);
            r.X = Math.Max(keep - r.Width, Math.Min(_c.Width - keep, r.X)); r.Y = Math.Max(keep - r.Height, Math.Min(_c.Height - keep, r.Y));
            return r;
        }

        RectangleF DoSize(LayoutItem s, float dx, float dy, bool snap, bool locked)
        {
            float l = _start.Left, t = _start.Top, r = _start.Right, b = _start.Bottom; const float min = 32;
            _guideX = _guideY = null;
            float SnapTo(bool x, float v, out float? g) { g = null; if (snap && Near(s, x, v, out float n)) { g = n; return n; } return v; }
            if ((_edge & L_) != 0) l = Math.Min(r - min, SnapTo(true, l + dx, out _guideX));
            if ((_edge & R_) != 0) r = Math.Max(l + min, SnapTo(true, r + dx, out _guideX));
            if ((_edge & T_) != 0) t = Math.Min(b - min, SnapTo(false, t + dy, out _guideY));
            if ((_edge & B_) != 0) b = Math.Max(t + min, SnapTo(false, b + dy, out _guideY));
            float w = Math.Min(r - l, (float)LayoutMath.MaxScale * _c.Width), h = Math.Min(b - t, (float)LayoutMath.MaxScale * _c.Height);
            if (locked)
            {
                // 비율 고정: 더 많이 바뀐 쪽(맞춤선에 붙은 쪽이 있으면 그쪽)을 따라 다른 쪽을 맞춤
                float a = s.Mode == LayoutItem.Keep ? (float)AspectOf(s.Src) : _start.Width / Math.Max(1, _start.Height);
                bool hx = (_edge & (L_ | R_)) != 0, vy = (_edge & (T_ | B_)) != 0;
                bool byW = hx && (!vy || (_guideX != null && _guideY == null) || ((_guideX != null) == (_guideY != null) && w / _start.Width >= h / _start.Height));
                if (byW) { h = w / a; _guideY = null; } else { w = h * a; _guideX = null; }
                // 끌지 않는 쪽 모서리(변이면 가운데)는 제자리
                l = (_edge & L_) != 0 ? _start.Right - w : hx ? _start.Left : _start.Left + (_start.Width - w) / 2;
                t = (_edge & T_) != 0 ? _start.Bottom - h : vy ? _start.Top : _start.Top + (_start.Height - h) / 2;
            }
            else { if ((_edge & L_) != 0) l = r - w; if ((_edge & T_) != 0) t = b - h; }
            return new RectangleF(l, t, w, h);
        }

        void UpdateCursor(Point p)
        {
            var s = Sel; int ed = s != null && !s.Hidden ? EdgeAt(s, p) : 0;
            if (ed == 0 && _l != null && _l.Items.Any(i => !i.Hidden && ToView(Px(i)).Contains(p))) ed = Whole;
            Cursor = ed == 0 ? Cursors.Default : ed == Whole ? Cursors.SizeAll : ed == (L_ | T_) || ed == (R_ | B_) ? Cursors.SizeNWSE : ed == (R_ | T_) || ed == (L_ | B_) ? Cursors.SizeNESW
                   : (ed & (L_ | R_)) != 0 ? Cursors.SizeWE : Cursors.SizeNS;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; var t = T.Cur;
            g.Clear(Theme.Mix(t.Window, t.Dark ? Color.Black : Color.Gray, t.Dark ? 0.35f : 0.18f));
            if (_l == null) return;
            var v = View();
            g.FillRectangle(Brushes.Black, v);
            g.InterpolationMode = InterpolationMode.Bilinear; g.PixelOffsetMode = PixelOffsetMode.Half;
            g.SetClip(v);
            foreach (var i in _l.Items)
            {
                if (i.Hidden) continue;
                double a = AspectOf(i.Src);
                var d = ToView(LayoutMath.Draw(i, _c, a));
                if (_img.TryGetValue(i.Src, out var im) && LayoutMath.Place(i, _c, a, out var p))
                {
                    p.U0 = p.V0 = 0; p.U1 = p.V1 = 1;   // 넘친 곳은 클립이 가림
                    g.DrawImage(im, d, LayoutMath.SourceRect(i, p, im.Width, im.Height), GraphicsUnit.Pixel);
                }
                else
                {
                    using (var b = new SolidBrush(i.Src == LayoutItem.Main ? Color.FromArgb(38, 46, 62) : Color.FromArgb(58, 44, 66))) g.FillRectangle(b, d);
                    _msg.TryGetValue(i.Src, out var ms);
                    TextRenderer.DrawText(g, I18n.T((i.Src == LayoutItem.Main ? "화면" : "카메라")) + (ms == null ? "" : "\n" + I18n.T(ms)), t.Font, Rectangle.Round(RectangleF.Intersect(d, v)), Color.FromArgb(205, 210, 220),
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.PreserveGraphicsClipping);
                }
            }
            g.ResetClip();
            using (var pen = new Pen(Theme.Mix(t.Border, t.Text, 0.25f))) g.DrawRectangle(pen, v.X - 1, v.Y - 1, v.Width + 1, v.Height + 1);
            using (var pen = new Pen(t.Rec, 1) { DashStyle = DashStyle.Dash })
            {
                if (_guideX is float gx) g.DrawLine(pen, v.X + gx * K, v.Y, v.X + gx * K, v.Bottom);
                if (_guideY is float gy) g.DrawLine(pen, v.X, v.Y + gy * K, v.Right, v.Y + gy * K);
            }
            var s = Sel;
            if (s == null || s.Hidden) return;
            var q = ToView(Px(s));
            using (var pen = new Pen(t.Accent, T.Dpi(2))) g.DrawRectangle(pen, q.X, q.Y, q.Width, q.Height);
            float hs = T.Dpi(9);
            using (var fill = new SolidBrush(Color.White))
            using (var pen = new Pen(t.Accent, T.Dpi(2)))
                foreach (var c in new[] { new PointF(q.Left, q.Top), new PointF(q.Right, q.Top), new PointF(q.Left, q.Bottom), new PointF(q.Right, q.Bottom),
                                          new PointF(q.X + q.Width / 2, q.Top), new PointF(q.X + q.Width / 2, q.Bottom), new PointF(q.Left, q.Y + q.Height / 2), new PointF(q.Right, q.Y + q.Height / 2) })
                { g.FillRectangle(fill, c.X - hs / 2, c.Y - hs / 2, hs, hs); g.DrawRectangle(pen, c.X - hs / 2, c.Y - hs / 2, hs, hs); }
            var pr = Px(s);
            string lab = I18n.T(s.Src == LayoutItem.Main ? "화면" : "카메라") + "  " + $"{pr.Width:0} × {pr.Height:0}";
            var sz = TextRenderer.MeasureText(lab, t.Small);
            float lx = Math.Max(2, Math.Min(Width - sz.Width - 10, q.X)), ly = q.Y - sz.Height - T.Dpi(8); if (ly < 2) ly = Math.Max(2, q.Y + T.Dpi(8));
            var lr = new Rectangle((int)lx, (int)ly, sz.Width + T.Dpi(8), sz.Height + T.Dpi(4));
            using (var b = new SolidBrush(t.Accent)) g.FillRectangle(b, lr);
            TextRenderer.DrawText(g, lab, t.Small, lr, t.Accent.GetBrightness() > 0.6f ? Color.Black : Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }

        /// <summary>개발용: 결과 화면 픽셀 좌표로 끌기</summary>
        internal void DevDrag(PointF from, PointF to)
        {
            var v = View(); float k = K;
            Point P(PointF p) => new Point((int)Math.Round(v.X + p.X * k), (int)Math.Round(v.Y + p.Y * k));
            var a = P(from); var b = P(to);
            OnMouseDown(new MouseEventArgs(MouseButtons.Left, 1, a.X, a.Y, 0));
            for (int i = 1; i <= 8; i++) OnMouseMove(new MouseEventArgs(MouseButtons.Left, 0, a.X + (b.X - a.X) * i / 8, a.Y + (b.Y - a.Y) * i / 8, 0));
            OnMouseUp(new MouseEventArgs(MouseButtons.Left, 1, b.X, b.Y, 0));
        }
        internal Size DevSize => _c;
    }
}
