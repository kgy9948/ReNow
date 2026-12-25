using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace ReplayLite
{
    /// <summary>
    /// 방금 것 다시: 게임을 나가지 않고 마지막 몇 초를 작게 다시 본다. 한 번 더 누르면 느리게, 또 누르면 닫힌다.
    /// 저장 알림과 같은 보통 창이다: 맨 위에 뜨지만 포커스를 가져오지 않고 클릭이 통과하며, 게임에는 아무것도 넣지 않는다. 녹화에도 찍히지 않는다.
    /// 소리는 내지 않는다 (다시 튼 소리가 녹화에 섞이지 않게).
    /// </summary>
    public sealed class ReplayPeek : Form
    {
        readonly string _ff; readonly Reel _reel; readonly double _from; readonly Bitmap _bmp; readonly Color _accent; readonly Timer _tick = new Timer { Interval = 15 };
        ReelPlayer _p; bool _slow; int _hold = -1; double _done; readonly Rectangle _at;

        ReplayPeek(string ff, Reel reel, double seconds, int pos, int size, Color accent, Screen screen)
        {
            _ff = ff; _reel = reel; _from = Math.Max(0, reel.Seconds - seconds); _accent = accent;
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual; BackColor = Color.Black; Opacity = 0; DoubleBuffered = true; Text = "Rewynd";
            _at = Place(screen.WorkingArea, pos, size); Bounds = _at;
            _bmp = new Bitmap(_at.Width, _at.Height, PixelFormat.Format24bppRgb);      // 창 크기 그대로 풀어서 늘려 그리지 않는다 (게임 중 CPU 아끼기)
            _tick.Tick += (s, e) => Step(); Begin(false);
        }

        /// <summary>크기: 화면 너비의 24 · 34 · 48 % (16:9), 자리: 3×3</summary>
        public static Rectangle Place(Rectangle wa, int pos, int size)
        {
            double k = size <= 0 ? 0.24 : size == 1 ? 0.34 : 0.48; int w = (int)Math.Min(wa.Width * k, wa.Height * k * 16 / 9 * 1.6) & ~1, h = (w * 9 / 16) & ~1, m = Math.Max(12, wa.Width / 80);
            pos = Math.Max(0, Math.Min(8, pos)); int col = pos % 3, row = pos / 3;
            return new Rectangle(col == 0 ? wa.Left + m : col == 1 ? wa.Left + (wa.Width - w) / 2 : wa.Right - w - m, row == 0 ? wa.Top + m : row == 1 ? wa.Top + (wa.Height - h) / 2 : wa.Bottom - h - m, w, h);
        }

        protected override bool ShowWithoutActivation => true;
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); UI.OverlayPanel.ExcludeFromCapture(Handle); }
        protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x80 /*TOOLWINDOW*/ | 0x20 /*TRANSPARENT*/ | 0x08000000 /*NOACTIVATE*/ | 0x8 /*TOPMOST*/; return cp; } }

        void Begin(bool slow) { _p?.Dispose(); _slow = slow; _hold = -1; _done = 0; _p = new ReelPlayer(_ff, _reel, _from, _reel.Seconds, _bmp.Width, _bmp.Height, 30, slow ? 0.5 : 1); _tick.Start(); }

        void Step()
        {
            var b = _p.Take();
            if (b != null) { UI.FrameView.Copy(b, _bmp); _done = _p.Done; if (Opacity < 1) Opacity = 1; Invalidate(); }
            if (_p.Failed) { Log.Write("방금 것 다시: 풀지 못함"); Close(); return; }
            if (_hold < 0 && _p.Ended) { _hold = 45; _done = 1; Invalidate(); }      // 마지막 화면을 잠깐 남겼다가
            if (_hold > 0 && --_hold == 0) Close();
        }

        protected override void OnFormClosed(FormClosedEventArgs e) { _tick.Dispose(); _p.Dispose(); _bmp.Dispose(); base.OnFormClosed(e); }

        protected override void OnPaint(PaintEventArgs e) => Draw(e.Graphics, ClientRectangle);
        void Draw(Graphics g, Rectangle r)
        {
            float k = Math.Max(1f, r.Width / 480f); g.InterpolationMode = InterpolationMode.NearestNeighbor; g.CompositingMode = CompositingMode.SourceCopy; g.DrawImage(_bmp, r); g.CompositingMode = CompositingMode.SourceOver; g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var b = new SolidBrush(Color.FromArgb(120, 0, 0, 0))) g.FillRectangle(b, r.X, r.Bottom - 5 * k, r.Width, 5 * k);
            using (var b = new SolidBrush(_accent)) g.FillRectangle(b, r.X, r.Bottom - 5 * k, (float)(r.Width * _done), 5 * k);
            using (var f = new Font("Malgun Gothic", 11 * k, FontStyle.Bold, GraphicsUnit.Pixel))
            {
                string s = _slow ? I18n.T("방금 것 다시 · 느리게") : I18n.T("방금 것 다시"); var z = g.MeasureString(s, f);
                using (var b = new SolidBrush(Color.FromArgb(225, 12, 12, 16))) g.FillRectangle(b, r.X + 6 * k, r.Y + 6 * k, z.Width + 8 * k, z.Height + 4 * k);
                g.DrawString(s, f, Brushes.White, r.X + 10 * k, r.Y + 8 * k);
            }
            using (var p = new Pen(Color.FromArgb(150, 255, 255, 255), 1)) g.DrawRectangle(p, r.X, r.Y, r.Width - 1, r.Height - 1);
        }

        // ── 단축키 한 번 = 보기 · 두 번 = 느리게 · 세 번 = 닫기 ──
        static ReplayPeek _now;
        public static bool Showing => _now != null;
        public static void CloseNow() => _now?.Close();

        /// <summary>볼 것이 없으면 false</summary>
        public static bool Press(AppSettings s, ReplayBuffer buf, Color accent, Screen screen)
        {
            if (_now != null) { if (_now._slow) _now.Close(); else _now.Begin(true); return true; }
            string ff = ReplayEngine.FindFfmpeg(s); int sec = Math.Max(2, Math.Min(60, s.PeekSeconds));
            var reel = ff == null ? null : buf.TakeReel(sec); if (reel == null || reel.Seconds < 0.5) return false;
            var w = new ReplayPeek(ff, reel, sec, s.PeekPos, s.PeekSize, accent, screen); _now = w;
            w.FormClosed += (o, e) => { if (_now == w) _now = null; w.Dispose(); };
            w.Show(); return true;
        }

        internal static ReplayPeek Dev => _now;
        internal Bitmap DevShot() { var m = new Bitmap(Width, Height); using (var g = Graphics.FromImage(m)) Draw(g, new Rectangle(0, 0, Width, Height)); return m; }
        internal string DevState => (_slow ? "slow" : "normal") + " " + _done.ToString("0.00") + (_hold >= 0 ? " end" : "") + " " + _p.DevState + " hold=" + _hold + " " + Bounds + " 포커스 " + (Native.GetForegroundWindow() == Handle);
    }
}
