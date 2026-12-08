using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace ReplayLite
{
    /// <summary>
    /// 화면 오버레이 (ShadowPlay 의 "하이라이트 저장됨" 알림과 같은 것).
    /// 클릭이 통과하고 포커스를 뺏지 않는 최상위 창. 테두리 없는 전체 화면 게임 위에 표시된다
    /// (전용 전체 화면(Exclusive Fullscreen) 게임 위에는 Windows 가 표시하지 않을 수 있음).
    /// </summary>
    public sealed class OverlayToast : Form
    {
        /// <summary>ReNow 글꼴(테마 페이지)을 골랐으면 그 글꼴, 아니면 def</summary>
        static string Fam(string def) { var o = UI.Theme.FontOverride; return string.IsNullOrEmpty(o) ? def : o; }
        string _title, _sub;
        Color _accent;
        readonly Timer _timer = new Timer();
        int _life, _tick;
        readonly bool _indicator;

        public OverlayToast(bool indicator = false)
        {
            _indicator = indicator;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.FromArgb(20, 20, 24);
            Opacity = 0;
            DoubleBuffered = true;
            Font = new Font(Fam("Malgun Gothic"), 10f, FontStyle.Bold);
            _timer.Interval = 30;
            _timer.Tick += OnTick;
        }

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x80 /*TOOLWINDOW*/ | 0x20 /*TRANSPARENT*/ | 0x08000000 /*NOACTIVATE*/ | 0x8 /*TOPMOST*/;
                return cp;
            }
        }

        public void ShowToast(string title, string sub, Color accent, int corner, int seconds, Screen screen = null)
        {
            _title = title; _sub = sub; _accent = accent;
            if (Font.FontFamily.Name != Fam("Malgun Gothic")) Font = new Font(Fam("Malgun Gothic"), 10f, FontStyle.Bold);   // ReNow 글꼴을 바꿨으면
            using (var g = CreateGraphics())
            using (var f2 = new Font(Fam("Malgun Gothic"), 9f))
            {
                int w = (int)Math.Max(g.MeasureString(title, Font).Width, g.MeasureString(sub ?? "", f2).Width) + 64;
                Size = _indicator ? new Size(86, 30) : new Size(Math.Max(220, w), 62);
            }
            var wa = (screen ?? Screen.PrimaryScreen).WorkingArea;
            int m = 24;
            int x = corner == 0 || corner == 2 ? wa.Left + m : wa.Right - Width - m;
            int y = corner == 0 || corner == 1 ? wa.Top + m : wa.Bottom - Height - m;
            Location = new Point(x, y);
            using (var gp = Round(new Rectangle(0, 0, Width, Height), 12)) Region = new Region(gp);
            _life = _indicator ? int.MaxValue : seconds * 1000 / _timer.Interval;
            _tick = 0;
            if (!Visible) Show();
            Invalidate();
            _timer.Start();
        }

        void OnTick(object s, EventArgs e)
        {
            _tick++;
            int fade = 8;
            if (_tick <= fade) Opacity = Math.Min(0.94, _tick / (double)fade);
            else if (_life != int.MaxValue && _tick > _life - fade) Opacity = Math.Max(0, (_life - _tick) / (double)fade);
            if (_life != int.MaxValue && _tick >= _life) { _timer.Stop(); Hide(); }
            if (_indicator) Invalidate();
        }

        static GraphicsPath Round(Rectangle r, int rad)
        {
            var p = new GraphicsPath();
            int d = rad * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            if (_indicator)
            {
                bool on = (_tick / 20) % 2 == 0;
                using (var b = new SolidBrush(on ? _accent : Color.FromArgb(120, _accent))) g.FillEllipse(b, 12, 9, 12, 12);
                using (var f = new Font(Fam("Segoe UI"), 9f, FontStyle.Bold))
                    TextRenderer.DrawText(g, I18n.T(_title ?? "REC"), f, new Rectangle(30, 0, Width - 34, Height), Color.White, TextFormatFlags.VerticalCenter);
                return;
            }
            using (var b = new SolidBrush(_accent)) g.FillRectangle(b, 0, 0, 5, Height);
            using (var b = new SolidBrush(_accent)) g.FillEllipse(b, 18, Height / 2 - 9, 18, 18);
            using (var p = new Pen(Color.White, 2.2f))
            {
                // 체크 표시
                g.DrawLines(p, new[] { new PointF(22.5f, Height / 2f), new PointF(26f, Height / 2f + 3.5f), new PointF(32f, Height / 2f - 3.5f) });
            }
            TextRenderer.DrawText(g, I18n.T(_title), Font, new Rectangle(46, 10, Width - 52, 22), Color.White, TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
            using (var f2 = new Font(Fam("Malgun Gothic"), 9f))
                TextRenderer.DrawText(g, I18n.T(_sub ?? ""), f2, new Rectangle(46, 32, Width - 52, 20), Color.FromArgb(190, 190, 200), TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _timer.Dispose();
            base.Dispose(disposing);
        }
    }
}
