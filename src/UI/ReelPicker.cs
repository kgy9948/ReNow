using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ReplayLite.UI
{
    /// <summary>
    /// 되감아 고르기: 저장하기 전에 버퍼를 한 줄로 펼쳐 보고 남길 곳만 고른다.
    /// 창이 열린 동안에도 버퍼는 계속 모으고, 이 창은 열 때의 모습을 그대로 붙들고 있다.
    /// </summary>
    public sealed class ReelPicker : ThemedForm
    {
        readonly TrayApp _app; readonly HeldReel _held; readonly Reel _reel; readonly string _ff;
        readonly FrameView _view; readonly ReelStrip _strip; readonly Label _info, _status, _hint; readonly TButton _play, _save; readonly TCheck _exact, _mute; readonly TInput _note; readonly ColorDots _dots; readonly FlowLayoutPanel _bottom;
        readonly Timer _tick = new Timer { Interval = 15 }, _late = new Timer { Interval = 120 };
        ReelPlayer _player; bool _busy, _saved; int _req;

        public ReelPicker(TrayApp app, HeldReel held, DateTime? focus = null)
        {
            _app = app; _held = held; _reel = held.Reel; _ff = ReplayEngine.FindFfmpeg(app.Settings);
            var t = T.Cur; T.DpiScale = T.FormScale(this);
            Text = "되감아 고르기"; Subtitle = held.Label;
            FormBorderStyle = FormBorderStyle.Sizable; KeyPreview = true; StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(T.Dpi(1040), T.Dpi(760)); MinimumSize = new Size(T.Dpi(700), T.Dpi(600)); Icon = TrayApp.AppIcon(32);

            _bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(T.Dpi(16), T.Dpi(8), T.Dpi(16), T.Dpi(12)), BackColor = t.Window };
            _strip = new ReelStrip(_reel) { Height = T.Dpi(112), Margin = new Padding(0, 0, 0, T.Dpi(6)) };
            _strip.SelectionChanged += () => { StopPlay(); UpdateInfo(); };
            _strip.Moved += () => { StopPlay(); AskFrame(); UpdateInfo(); };
            _bottom.Controls.Add(_strip);

            _play = Btn("고른 곳 재생 (Space)", "\uE768", BtnKind.Normal, TogglePlay);
            _mute = new TCheck("소리 끄기") { Margin = new Padding(T.Dpi(4), T.Dpi(5), T.Dpi(12), 0) };
            _mute.CheckedChanged += (s, e) => { if (_player != null) _player.Muted = _mute.Checked; };
            var a = Wrap(_play, _mute, Btn("여기부터 (I)", "\uE892", BtnKind.Normal, () => Edge(true)), Btn("여기까지 (O)", "\uE893", BtnKind.Normal, () => Edge(false)));
            foreach (int s in new[] { 10, 30 }) if (_reel.Seconds > s + 1) { int n = s; a.Controls.Add(Btn($"마지막 {n}초", null, BtnKind.Ghost, () => _strip.Select(_reel.Seconds - n, _reel.Seconds))); }
            a.Controls.Add(Btn("전부", null, BtnKind.Ghost, () => _strip.Select(0, _reel.Seconds)));
            if (app.Settings.LabSoundCue) a.Controls.Add(Btn("🧪 이 소리를 신호로", null, BtnKind.Ghost, () => { var _ = Learn(); }));
            _bottom.Controls.Add(a);
            _info = L.Color_("", t.Accent, true); _bottom.Controls.Add(_info);
            _exact = new TCheck("고른 화면부터 정확히 (다시 압축하느라 조금 걸립니다)") { Margin = new Padding(0, T.Dpi(2), 0, T.Dpi(2)) };
            _exact.CheckedChanged += (s, e) => UpdateInfo(); _bottom.Controls.Add(_exact);
            _hint = L.Text("", true, 900); _bottom.Controls.Add(_hint);

            _note = new TInput(320) { Text = app.NextNote }; _note.Box.MaxLength = ClipNotes.MaxText; _dots = new ColorDots { Value = app.NextColor };
            _save = Btn("고른 곳 저장", "\uE74E", BtnKind.Primary, () => { var _ = Save(); });
            var b = Wrap(L.Text("메모"), _note, _dots, _save); b.Margin = new Padding(0, T.Dpi(8), 0, 0);
            b.Controls[0].Margin = new Padding(0, T.Dpi(8), T.Dpi(8), 0); _bottom.Controls.Add(b);
            _status = L.Text("", true, 900); _bottom.Controls.Add(_status);

            _view = new FrameView { Dock = DockStyle.Fill };
            Controls.Add(_view); Controls.Add(_bottom); _view.BringToFront();
            _tick.Tick += (s, e) => PlayTick();
            _late.Tick += (s, e) => { _late.Stop(); LoadFrame(); };
            Shown += (s, e) => { FitWidth(); Load_(); };
            Resize += (s, e) => FitWidth();
            FormClosed += (s, e) => { _tick.Dispose(); _late.Dispose(); _player?.Dispose(); _strip.Free(); _view.Free(); _app.PickerClosed(_held, _saved); };
            _strip.Select(Math.Max(0, _reel.Seconds - Math.Max(5, app.Settings.ReplaySeconds)), _reel.Seconds); _strip.Pos = _strip.From;
            if (focus != null) { double at = (focus.Value - _reel.Utc).TotalSeconds; if (at > 0 && at < _reel.Seconds) { _strip.Select(at - 10, at + 5); _strip.Pos = Math.Max(0, at - 2); } }
            UpdateInfo();
        }

        TButton Btn(string text, string icon, BtnKind kind, Action a) { var b = new TButton(text, kind, icon) { Margin = new Padding(0, 0, T.Dpi(6), T.Dpi(4)) }; b.Click += (s, e) => a(); return b; }
        static FlowLayoutPanel Wrap(params Control[] cs) { var f = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Margin = Padding.Empty, BackColor = Color.Transparent }; f.Controls.AddRange(cs); return f; }

        void FitWidth()
        {
            if (WindowState == FormWindowState.Minimized) return;
            int w = Math.Max(T.Dpi(300), ClientSize.Width - T.Dpi(34)); _strip.Width = w;
            foreach (Control c in _bottom.Controls) if (c is FlowLayoutPanel || c is Label) c.MaximumSize = new Size(w, 0);
        }

        static string Clock(double s) { s = Math.Max(0, Math.Floor(s * 10 + 0.0001) / 10); return $"{(int)s / 60}:{s % 60:00.0}"; }

        void UpdateInfo()
        {
            double real = _reel.Parts[_reel.IndexAt(_strip.From)].At, early = _strip.From - real;
            _info.Text = I18n.T($"고른 곳 {Clock(_strip.From)} ~ {Clock(_strip.To)} · {_strip.To - _strip.From:0.0}초") + "   " + I18n.T($"보는 곳 {Clock(_strip.Pos)}");
            _hint.Text = _exact.Checked ? I18n.T("고른 곳만 딱 맞게 저장합니다. H.264 로 다시 압축합니다.")
                       : early < 0.06 ? I18n.T("화질 그대로 바로 저장합니다.")
                       : I18n.T($"화질 그대로 바로 저장합니다. 대신 앞에 {early:0.0}초가 더 들어갑니다 (줄에 옅게 칠한 곳).");
            _strip.Extra = _exact.Checked ? 0 : early; _save.Enabled = !_busy;
        }

        void Edge(bool start)
        {
            double p = _strip.Pos;
            if (start) _strip.Select(p, p >= _strip.To - ReelStrip.Min ? _reel.Seconds : _strip.To); else _strip.Select(p <= _strip.From + ReelStrip.Min ? 0 : _strip.From, p);
        }

        // ── 화면 ──
        async void Load_()
        {
            if (_ff == null) { _status.Text = I18n.T("FFmpeg 가 없어 미리 볼 수 없습니다. 저장도 할 수 없습니다."); _save.Enabled = false; return; }
            LoadFrame();
            _status.Text = I18n.T("장면을 펼치는 중…");
            await Task.Run(() =>
            {
                try { ReelScan.Thumbs(_ff, _reel, ReelStrip.Tw, ReelStrip.Th, (i, b) => { if (!IsDisposed) try { BeginInvoke((Action)(() => _strip.SetThumb(i, b))); } catch { } }, () => IsDisposed); }
                catch (Exception ex) { Log.Write("되감아 고르기: 장면을 펼치지 못함 " + ex.Message); }
            });
            if (IsDisposed) return;
            var loud = await Task.Run(() => { try { return ReelScan.Loudness(_ff, _reel); } catch { return new float[0]; } });
            if (IsDisposed) return;
            _strip.Loud = loud; if (_status.Text == I18n.T("장면을 펼치는 중…")) _status.Text = "";
        }

        void AskFrame() { _late.Stop(); _late.Start(); }
        async void LoadFrame()
        {
            if (_ff == null || _player != null) return;
            int q = ++_req; double p = _strip.Pos; var b = await Task.Run(() => { try { return ReelScan.Frame(_ff, _reel, p, FrameView.W, FrameView.H); } catch { return null; } });
            if (!IsDisposed && q == _req && b != null && _player == null) _view.Put(b);
        }

        void TogglePlay()
        {
            if (_player != null) { StopPlay(); return; }
            if (_ff == null) return;
            double from = _strip.Pos >= _strip.From && _strip.Pos < _strip.To - 0.2 ? _strip.Pos : _strip.From;
            try { _player = new ReelPlayer(_ff, _reel, from, _strip.To, FrameView.W, FrameView.H, 30, 1, true) { Muted = _mute.Checked }; }
            catch (Exception ex) { _status.Text = I18n.T("재생하지 못했습니다: ") + ex.Message; return; }
            _req++; _play.Text = I18n.T("멈춤 (Space)"); _play.Icon = "\uE769"; _play.Invalidate(); _tick.Start();
        }

        void StopPlay()
        {
            if (_player == null) return;
            _tick.Stop(); _player.Dispose(); _player = null; _play.Text = I18n.T("고른 곳 재생 (Space)"); _play.Icon = "\uE768"; _play.Invalidate();
        }

        void PlayTick()
        {
            var p = _player; if (p == null) return;
            var b = p.Take(); if (b != null) { _view.Put(b); bool step = (int)(p.Pos * 5) != (int)(_strip.Pos * 5); _strip.Pos = p.Pos; if (step) UpdateInfo(); }
            if (p.Failed) { StopPlay(); _status.Text = I18n.T("이 구간은 재생하지 못했습니다."); }
            else if (p.Ended) { StopPlay(); _strip.Pos = _strip.From; UpdateInfo(); AskFrame(); }
        }

        /// <summary>🧪 고른 곳의 소리를 신호로 기억 (실험실에서 켰을 때만)</summary>
        async Task Learn()
        {
            StopPlay(); _status.ForeColor = T.Cur.SubText; if (_strip.To - _strip.From > 3.05) { _status.Text = I18n.T("소리가 나는 곳만 3초 안으로 짧게 골라 주세요."); return; }
            string err = await _app.LearnCue(_held, _strip.From, _strip.To); if (IsDisposed) return; _status.ForeColor = err == null ? T.Cur.Good : T.Cur.Warn; _status.Text = err ?? "✓ " + I18n.T("이 소리를 기억했습니다. 앞으로 같은 소리가 나면 사건 줄에 표시합니다.");
        }
        internal Task DevLearn() => Learn();

        // ── 저장 ──
        async Task Save()
        {
            if (_busy || _ff == null) return;
            StopPlay(); _busy = true; _save.Enabled = false; _status.ForeColor = T.Cur.SubText; _status.Text = I18n.T("저장하는 중…");
            var r = await _app.SavePicked(_held, _strip.From, _strip.To, _exact.Checked, _note.Text, _dots.Value);
            if (IsDisposed) return;
            _busy = false; UpdateInfo(); _saved |= r.Ok;
            _status.ForeColor = r.Ok ? T.Cur.Good : T.Cur.Danger;
            _status.Text = r.Ok ? "✓ " + I18n.T("저장했습니다. 다른 곳을 더 골라 저장할 수도 있습니다: ") + System.IO.Path.GetFileName(r.Path) : I18n.T(r.Message ?? "저장 실패");
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys k)
        {
            if (k == (Keys.Control | Keys.S)) { var _ = Save(); return true; }
            if (ActiveControl is TextBoxBase || _note.Box.Focused) return base.ProcessCmdKey(ref msg, k);
            if (_dots.Focused && (k == Keys.Left || k == Keys.Right)) return base.ProcessCmdKey(ref msg, k);
            double step = (k & Keys.Shift) != 0 ? 0.1 : 1;
            switch (k & ~Keys.Shift)
            {
                case Keys.Space: TogglePlay(); return true;
                case Keys.Left: Go(-step); return true;
                case Keys.Right: Go(step); return true;
                case Keys.Home: Go(-1e6); return true;
                case Keys.End: Go(1e6); return true;
                case Keys.I: Edge(true); return true;
                case Keys.O: Edge(false); return true;
                case Keys.Escape: Close(); return true;
            }
            return base.ProcessCmdKey(ref msg, k);
        }
        void Go(double d) { StopPlay(); _strip.Pos += d; UpdateInfo(); AskFrame(); }

        internal ReelStrip DevStrip => _strip; internal void DevPlay() => TogglePlay(); internal Task DevSave(bool exact, string note, int color) { _exact.Checked = exact; _note.Text = note; _dots.Value = color; return Save(); }
        internal void DevNote(string s, int c) { _note.Text = s; _dots.Value = c; }
        internal string DevText => _info.Text + " | " + _hint.Text + " | " + _status.Text;
    }

    /// <summary>BGR 그림 한 장을 칸에 맞춰 보여 준다 (비율 유지)</summary>
    public sealed class FrameView : Control
    {
        public const int W = 960, H = 540;
        readonly Bitmap _bmp = new Bitmap(W, H, PixelFormat.Format24bppRgb); bool _has;
        public FrameView() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); BackColor = Color.Black; }
        public static void Copy(byte[] bgr, Bitmap to)
        {
            var d = to.LockBits(new Rectangle(Point.Empty, to.Size), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb); int row = to.Width * 3;
            try { for (int y = 0; y < to.Height; y++) Marshal.Copy(bgr, y * row, d.Scan0 + y * d.Stride, row); } finally { to.UnlockBits(d); }
        }
        public void Put(byte[] bgr) { Copy(bgr, _bmp); _has = true; Invalidate(); }
        public void Free() => _bmp.Dispose();
        protected override void OnPaint(PaintEventArgs e)
        {
            if (!_has) return;
            float k = Math.Min(Width / (float)W, Height / (float)H); float w = W * k, h = H * k;
            e.Graphics.InterpolationMode = k == 1 ? InterpolationMode.NearestNeighbor : InterpolationMode.Bilinear;
            e.Graphics.DrawImage(_bmp, (Width - w) / 2, (Height - h) / 2, w, h);
        }
    }

    /// <summary>버퍼를 펼친 한 줄: 장면 그림 · 소리 크기 · 고른 곳 · 보는 곳</summary>
    public sealed class ReelStrip : Control
    {
        public const int Tw = 128, Th = 72; public const double Min = 0.5;
        readonly Reel _r; readonly Bitmap[] _thumb; float[] _loud = new float[0]; double _from, _to, _pos, _extra; int _drag;
        public event Action SelectionChanged, Moved;

        public ReelStrip(Reel r)
        {
            _r = r; _thumb = new Bitmap[r.Parts.Count]; _to = r.Seconds;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand; AccessibleName = I18n.T("버퍼를 펼친 줄");
        }

        public double From => _from; public double To => _to;
        public double Pos { get => _pos; set { _pos = Math.Max(0, Math.Min(_r.Seconds, value)); Invalidate(); } }
        public double Extra { set { if (_extra != value) { _extra = value; Invalidate(); } } }
        public float[] Loud { set { _loud = value ?? new float[0]; Invalidate(); } }
        public void Select(double a, double b)
        {
            double end = _r.Seconds, min = Math.Min(Min, end);
            a = Math.Max(0, Math.Min(end - min, a)); b = Math.Max(a + min, Math.Min(end, b)); _from = a; _to = b; Invalidate(); SelectionChanged?.Invoke();
        }
        public void SetThumb(int i, byte[] b) { if (IsDisposed || i >= _thumb.Length || _thumb[i] != null) return; var m = new Bitmap(Tw, Th, PixelFormat.Format24bppRgb); FrameView.Copy(b, m); _thumb[i] = m; Invalidate(); }
        public void Free() { foreach (var b in _thumb) b?.Dispose(); }

        float Pad => T.Dpi(10);
        internal float X(double s) => Pad + (float)(s / Math.Max(0.01, _r.Seconds)) * (Width - 2 * Pad);
        double S(float x) => Math.Max(0, Math.Min(_r.Seconds, (x - Pad) / (Width - 2 * Pad) * _r.Seconds));

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            float a = Math.Abs(e.X - X(_from)), b = Math.Abs(e.X - X(_to)), k = T.Dpi(12);
            _drag = a <= k && (a < b || a == b && e.X < X(_from)) ? 1 : b <= k ? 2 : 3; Drag(e.X);
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (_drag != 0 && e.Button == MouseButtons.Left) { Drag(e.X); return; }
            float k = T.Dpi(12); Cursor = Math.Abs(e.X - X(_from)) <= k || Math.Abs(e.X - X(_to)) <= k ? Cursors.SizeWE : Cursors.Hand;
        }
        protected override void OnMouseUp(MouseEventArgs e) => _drag = 0;
        void Drag(float x)
        {
            double s = S(x);
            if (_drag == 1) { Select(Math.Min(s, _to - Min), _to); Pos = _from; } else if (_drag == 2) { Select(_from, Math.Max(s, _from + Min)); Pos = _to; } else Pos = s;
            Moved?.Invoke();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var t = T.Cur; var g = e.Graphics; Theme.HQ(g);
            using (var b = new SolidBrush(T.BackOf(Parent))) g.FillRectangle(b, ClientRectangle);
            float wave = T.Dpi(24), label = T.Dpi(18); var film = new RectangleF(Pad, T.Dpi(4), Width - 2 * Pad, Height - wave - label - T.Dpi(8));
            using (var b = new SolidBrush(Color.FromArgb(24, 24, 28))) { g.FillRectangle(b, film); g.FillRectangle(b, film.X, film.Bottom + 1, film.Width, wave); }
            // 장면: 칸마다 그 자리에서 가장 가까운 키프레임
            int n = Math.Max(1, (int)Math.Round(film.Width / (film.Height * Tw / Th))); float cw = film.Width / n;
            for (int i = 0; i < n; i++)
            {
                var img = _thumb[_r.IndexAt(_r.Seconds * (i + 0.5) / n)]; if (img == null) continue;
                float sw = Tw, sh = Tw * film.Height / cw; if (sh > Th) { sh = Th; sw = Th * cw / film.Height; }
                g.DrawImage(img, new RectangleF(film.X + i * cw, film.Y, cw, film.Height), new RectangleF((Tw - sw) / 2, (Th - sh) / 2, sw, sh), GraphicsUnit.Pixel);
            }
            // 소리 크기
            if (_loud.Length > 1)
                using (var b = new SolidBrush(Color.FromArgb(210, t.Accent)))
                    for (float x = 0; x < film.Width; x += 2)
                    {
                        int i = (int)(x / film.Width * _r.Seconds * 20), j = Math.Max(i + 1, (int)((x + 2) / film.Width * _r.Seconds * 20)); float m = 0;
                        for (; i < j && i < _loud.Length; i++) m = Math.Max(m, _loud[i]);
                        float h = Math.Max(1, (float)Math.Sqrt(m) * (wave - 2)); g.FillRectangle(b, film.X + x, film.Bottom + wave - h, 1.4f, h);
                    }
            // 고르지 않은 곳은 어둡게, 앞에 더 들어가는 곳은 옅게
            float a = X(_from), z = X(_to), top = film.Y, bot = film.Bottom + wave; float ex = X(Math.Max(0, _from - _extra));
            using (var d = new SolidBrush(Color.FromArgb(175, 8, 8, 10))) { g.FillRectangle(d, film.X, top, ex - film.X, bot - top); g.FillRectangle(d, z, top, film.Right - z, bot - top); }
            if (a - ex > 0.5f) using (var d = new SolidBrush(Color.FromArgb(95, 8, 8, 10))) g.FillRectangle(d, ex, top, a - ex, bot - top);
            using (var p = new Pen(t.Accent, T.Dpi(2))) g.DrawRectangle(p, a, top, z - a, bot - top);
            foreach (float x in new[] { a, z })
            {
                var h = new RectangleF(x - T.Dpi(5), top + (bot - top) / 2 - T.Dpi(16), T.Dpi(10), T.Dpi(32));
                using (var p = Theme.RoundRect(h, T.Dpi(4))) { using (var b = new SolidBrush(t.Accent)) g.FillPath(b, p); using (var pen = new Pen(Color.White, 1.4f)) g.DrawPath(pen, p); }
            }
            // 시간 눈금: 끝(누른 순간)에서 몇 초 앞인지
            int ticks = Math.Max(2, Math.Min(10, (int)(film.Width / T.Dpi(110))));
            for (int i = 0; i <= ticks; i++)
            {
                double back = _r.Seconds * (ticks - i) / ticks; string s = i == ticks ? I18n.T("누른 순간") : "-" + (back >= 60 ? $"{(int)back / 60}:{(int)back % 60:00}" : I18n.T($"{back:0}초"));
                var sz = TextRenderer.MeasureText(s, t.Small); float x = film.X + film.Width * i / ticks;
                TextRenderer.DrawText(g, s, t.Small, new Point((int)Math.Max(0, Math.Min(Width - sz.Width, x - sz.Width / 2f)), (int)bot + T.Dpi(2)), t.SubText);
            }
            float px = X(_pos); using (var p = new Pen(t.Rec, T.Dpi(2))) g.DrawLine(p, px, 0, px, bot);
            using (var b = new SolidBrush(t.Rec)) g.FillPolygon(b, new[] { new PointF(px - T.Dpi(6), 0), new PointF(px + T.Dpi(6), 0), new PointF(px, T.Dpi(8)) });
        }
    }
}
