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
        /// <summary>녹화에 찍히지 않게 (저장 알림 · REPLAY 표시가 다음 클립에 남지 않도록)</summary>
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); UI.OverlayPanel.ExcludeFromCapture(Handle); }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x80 /*TOOLWINDOW*/ | 0x20 /*TRANSPARENT*/ | 0x08000000 /*NOACTIVATE*/ | 0x8 /*TOPMOST*/;
                return cp;
            }
        }

        int _style;
        /// <summary>띄울 모니터의 배율. 창의 DeviceDpi 는 앞서 떠 있던 모니터 것이라, 배율이 다른 둘째 모니터에서 크기 · 자리 · 글자가 어긋났다</summary>
        float _k = 1;
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Point p, int flags);
        [System.Runtime.InteropServices.DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr m, int type, out int x, out int y);
        internal static float ScaleOf(Screen s) { try { var b = s.Bounds; return GetDpiForMonitor(MonitorFromPoint(new Point(b.X + b.Width / 2, b.Y + b.Height / 2), 2), 0, out int x, out _) == 0 && x > 0 ? x / 96f : 1; } catch { return 1; } }
        /// <summary>글꼴 (pt 크기를 그 모니터 픽셀로)</summary>
        Font F(string fam, float pt, FontStyle st = FontStyle.Regular) => new Font(Fam(fam), pt * 96 / 72 * _k, st, GraphicsUnit.Pixel);

        /// <summary>알림 위치 이름 (0~8, 3×3)</summary>
        public static readonly string[] PosNames = { "왼쪽 위", "위 가운데", "오른쪽 위", "왼쪽 가운데", "화면 가운데", "오른쪽 가운데", "왼쪽 아래", "아래 가운데", "오른쪽 아래" };
        /// <summary>알림 모양 이름 (설정 순서: 0 카드 · 1 클립 완료! · 2 아이콘 · 3 표시 안 함)</summary>
        public static readonly string[] StyleNames = { "알림 카드 (제목 · 파일 이름)", "'클립 완료!' 한 줄", "아이콘만", "표시 안 함" };

        /// <summary>게임이 떠 있는 모니터 (앞에 있는 창 기준 · 없으면 주 모니터)</summary>
        public static Screen ForegroundScreen()
        {
            try { var h = Native.GetForegroundWindow(); if (h != IntPtr.Zero) return Screen.FromHandle(h); } catch { }
            return Screen.PrimaryScreen;
        }

        /// <param name="pos">0~8 (3×3 위치)</param>
        /// <param name="style">0 카드 · 1 '클립 완료!' · 2 아이콘만</param>
        public void ShowToast(string title, string sub, Color accent, int pos, int seconds, Screen screen = null, int style = 0)
        {
            var on = screen ?? ForegroundScreen(); _k = ScaleOf(on);
            Prepare(title, sub, accent, style);
            var wa = on.WorkingArea; float k = _k;
            int m = (int)(24 * k);
            pos = Math.Max(0, Math.Min(8, pos));
            int col = pos % 3, row = pos / 3;
            int x = col == 0 ? wa.Left + m : col == 1 ? wa.Left + (wa.Width - Width) / 2 : wa.Right - Width - m;
            int y = row == 0 ? wa.Top + m : row == 1 ? wa.Top + (wa.Height - Height) / 2 : wa.Bottom - Height - m;
            Location = new Point(x, y); _want = new Rectangle(x, y, Width, Height);
            _life = _indicator ? int.MaxValue : seconds * 1000 / _timer.Interval;
            _tick = 0;
            if (!Visible) Show();
            if (Bounds != _want) Bounds = _want;   // 배율이 다른 모니터로 건너가며 Windows 가 바꾼 크기를 되돌림
            Invalidate();
            _timer.Start();
        }

        /// <summary>개발용: 화면에 띄우지 않고 그림으로 (모양 확인)</summary>
        internal Bitmap DevRender(string title, string sub, Color accent, int style)
        {
            Prepare(title, sub, accent, style);
            var bmp = new Bitmap(Width + 16, Height + 16);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.FromArgb(90, 110, 90));
                g.TranslateTransform(8, 8);
                g.SetClip(Region, System.Drawing.Drawing2D.CombineMode.Replace);
                using (var b = new SolidBrush(BackColor)) g.FillRectangle(b, 0, 0, Width, Height);
                OnPaint(new PaintEventArgs(g, new Rectangle(0, 0, Width, Height)));
            }
            return bmp;
        }

        Rectangle _want;
        void Prepare(string title, string sub, Color accent, int style)
        {
            _title = title; _sub = sub; _accent = accent; _style = _indicator ? 0 : Math.Max(0, Math.Min(2, style));
            if (Font.FontFamily.Name != Fam("Malgun Gothic") || Math.Abs(Font.Size - 10f * 96 / 72 * _k) > 0.01f) Font = F("Malgun Gothic", 10f, FontStyle.Bold);   // 글꼴 · 모니터 배율을 바꿨으면
            float k = _k;
            using (var g = CreateGraphics())
            using (var f2 = F("Malgun Gothic", 9f))
            using (var f3 = F("Malgun Gothic", 12f, FontStyle.Bold))
            {
                if (_indicator) Size = new Size((int)(86 * k), (int)(30 * k));
                else if (_style == 1) Size = new Size(TextRenderer.MeasureText(g, I18n.T("클립 완료!"), f3).Width + (int)(70 * k), (int)(48 * k));
                else if (_style == 2) Size = new Size((int)(56 * k), (int)(56 * k));
                else
                {
                    int w = (int)Math.Max(g.MeasureString(I18n.T(title), Font).Width, g.MeasureString(I18n.T(sub ?? ""), f2).Width) + (int)(64 * k);
                    Size = new Size(Math.Max((int)(220 * k), w), (int)(62 * k));
                }
            }
            var was = Region;
            if (_style == 2) using (var gp = new GraphicsPath()) { gp.AddEllipse(0, 0, Width, Height); Region = new Region(gp); }
            else using (var gp = Round(new Rectangle(0, 0, Width, Height), _style == 1 ? Height / 2 : (int)(12 * k))) Region = new Region(gp);
            was?.Dispose();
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
                float ki = _k;
                using (var b = new SolidBrush(on ? _accent : Color.FromArgb(120, _accent))) g.FillEllipse(b, 12 * ki, 9 * ki, 12 * ki, 12 * ki);
                using (var f = F("Segoe UI", 9f, FontStyle.Bold))
                    TextRenderer.DrawText(g, I18n.T(_title ?? "REC"), f, new Rectangle((int)(30 * ki), 0, Width - (int)(34 * ki), Height), Color.White, TextFormatFlags.VerticalCenter);
                return;
            }
            float k = _k;
            if (_style == 2)
            {
                // 아이콘만: 강조색 원 + 흰 체크
                using (var b = new SolidBrush(_accent)) g.FillEllipse(b, 0, 0, Width, Height);
                float c = Width / 2f, u = Width / 56f;
                using (var p = new Pen(Color.White, 4f * u) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                    g.DrawLines(p, new[] { new PointF(c - 11 * u, c), new PointF(c - 3 * u, c + 8 * u), new PointF(c + 12 * u, c - 8 * u) });
                return;
            }
            if (_style == 1)
            {
                // '클립 완료!' 한 줄: 둥근 알약 + 체크 원
                float d = Height - 16 * k;
                using (var b = new SolidBrush(_accent)) g.FillEllipse(b, 8 * k, 8 * k, d, d);
                float cx = 8 * k + d / 2, cy = Height / 2f, u = d / 32f;
                using (var p = new Pen(Color.White, 3f * u) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                    g.DrawLines(p, new[] { new PointF(cx - 7 * u, cy), new PointF(cx - 2 * u, cy + 5 * u), new PointF(cx + 8 * u, cy - 5 * u) });
                using (var f3 = F("Malgun Gothic", 12f, FontStyle.Bold))
                    TextRenderer.DrawText(g, I18n.T("클립 완료!"), f3, new Rectangle((int)(16 * k + d), 0, Width - (int)(16 * k + d), Height), Color.White, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
                return;
            }
            using (var b = new SolidBrush(_accent)) g.FillRectangle(b, 0, 0, 5 * k, Height);
            using (var b = new SolidBrush(_accent)) g.FillEllipse(b, 18 * k, Height / 2 - 9 * k, 18 * k, 18 * k);
            using (var p = new Pen(Color.White, 2.2f * k))
            {
                // 체크 표시
                g.DrawLines(p, new[] { new PointF(22.5f * k, Height / 2f), new PointF(26f * k, Height / 2f + 3.5f * k), new PointF(32f * k, Height / 2f - 3.5f * k) });
            }
            TextRenderer.DrawText(g, I18n.T(_title), Font, new Rectangle((int)(46 * k), (int)(10 * k), Width - (int)(52 * k), (int)(22 * k)), Color.White, TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
            using (var f2 = F("Malgun Gothic", 9f))
                TextRenderer.DrawText(g, I18n.T(_sub ?? ""), f2, new Rectangle((int)(46 * k), (int)(32 * k), Width - (int)(52 * k), (int)(20 * k)), Color.FromArgb(190, 190, 200), TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _timer.Dispose();
            base.Dispose(disposing);
        }
    }
}
