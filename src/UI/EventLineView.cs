using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace ReplayLite.UI
{
    /// <summary>한 판을 한 줄로: 버퍼가 켜져 있던 때 · 녹화 · 저장한 클립 · 게임 이벤트 · 큰 소리. 누르거나 ← → Enter 로 고른다</summary>
    public sealed class EventLineView : Control
    {
        PlaySession _s; LineScale _k; int _sel = -1, _hover = -1; readonly ToolTip _tip = new ToolTip();
        /// <summary>녹화 파일들이 실제로 언제였는지 · 저장한 클립의 색과 메모 (키로)</summary>
        public List<(string path, List<RecSpan> spans)> Recs = new List<(string, List<RecSpan>)>(); public Func<LineEvent, ClipInfo> ClipOf = e => null;
        public event Action<LineEvent, Point> Picked;

        public EventLineView()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            TabStop = true; Height = T.Dpi(104); AccessibleName = I18n.T("사건 줄"); AccessibleRole = AccessibleRole.List;
        }

        public PlaySession Session { get => _s; set { _s = value; _sel = _hover = -1; _k = null; Invalidate(); } }
        List<LineEvent> Items => _s?.Events ?? new List<LineEvent>();
        float Pad => T.Dpi(8);
        LineScale Map => _k ?? (_k = _s == null ? null : new LineScale(_s, Pad, Width - 2 * Pad, T.Dpi(34)));
        protected override void OnSizeChanged(EventArgs e) { _k = null; base.OnSizeChanged(e); }

        public static string Label(LineEvent e) => e.Kind == "event" ? I18n.T(ClipTags.Name(e.Name)) : e.Kind == "loud" ? I18n.T("큰 소리") : e.Kind == "shot" ? I18n.T("스크린샷") : e.Kind == "rec" ? I18n.T("녹화") : e.Kind == "mark" ? I18n.T("소리 신호") : e.Name.Length > 0 ? I18n.T(ClipTags.Name(e.Name)) : I18n.T("클립");
        string Full(LineEvent e) { var c = ClipOf(e); return e.Utc.ToLocalTime().ToString("HH:mm:ss") + "  " + Label(e) + (e.Len > 0 ? " · " + ClipLibrary.Clock(e.Len) : "") + (c != null && c.Note.Length > 0 ? "\n" + c.Note : ""); }
        float XOf(LineEvent e) => e.Kind == "save" ? (Map.X(e.Start) + Map.X(e.Utc)) / 2 : e.Kind == "rec" ? Map.X(e.Start) : Map.X(e.Utc);
        // 위에서부터: 사건 표식 · 가운데 줄(버퍼 · 녹화 · 클립) · 큰 소리 · 시각
        float Mid => T.Dpi(46);

        int HitAt(Point p)
        {
            if (_s == null || Map == null) return -1; int best = -1; float d = T.Dpi(14);
            for (int i = 0; i < Items.Count; i++)
            {
                var e = Items[i]; float x = XOf(e), dx = Math.Abs(p.X - x);
                if (e.Kind == "save" && p.X >= Map.X(e.Start) && p.X <= Map.X(e.Utc)) dx = Math.Min(dx, T.Dpi(3));
                if (e.Kind == "rec") { if (p.Y < Mid) continue; dx += T.Dpi(4); }
                bool up = e.Kind == "event" || e.Kind == "mark" || e.Kind == "shot"; dx += up == p.Y < Mid - T.Dpi(12) ? 0 : T.Dpi(5);
                if (dx < d) { d = dx; best = i; }
            }
            return best;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int h = HitAt(e.Location); Cursor = h >= 0 ? Cursors.Hand : Cursors.Default; if (h == _hover) return; _hover = h; Invalidate();
            if (h < 0) _tip.Hide(this); else _tip.Show(Full(Items[h]), this, (int)XOf(Items[h]) + T.Dpi(10), Height - T.Dpi(8));
        }
        protected override void OnMouseLeave(EventArgs e) { _hover = -1; _tip.Hide(this); Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { Focus(); int h = HitAt(e.Location); if (h >= 0 && e.Button == MouseButtons.Left) Pick(h); base.OnMouseDown(e); }
        void Pick(int i) { _sel = i; Say(); Invalidate(); _tip.Hide(this); Picked?.Invoke(Items[i], new Point((int)XOf(Items[i]), (int)Mid + T.Dpi(20))); }
        void Say() => AccessibleDescription = _sel >= 0 && _sel < Items.Count ? Full(Items[_sel]) : "";
        protected override bool IsInputKey(Keys k) => k == Keys.Left || k == Keys.Right || k == Keys.Enter || base.IsInputKey(k);
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (Items.Count == 0) return;
            if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Right) { _sel = Math.Max(0, Math.Min(Items.Count - 1, _sel < 0 ? (e.KeyCode == Keys.Left ? Items.Count - 1 : 0) : _sel + (e.KeyCode == Keys.Left ? -1 : 1))); Say(); _tip.Show(Full(Items[_sel]), this, (int)XOf(Items[_sel]) + T.Dpi(10), Height - T.Dpi(8), 4000); Invalidate(); e.Handled = true; }
            else if (e.KeyCode == Keys.Enter && _sel >= 0) { Pick(_sel); e.Handled = true; }
        }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void Dispose(bool d) { if (d) _tip.Dispose(); base.Dispose(d); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var t = T.Cur; var g = e.Graphics; Theme.HQ(g); using (var b = new SolidBrush(T.BackOf(Parent))) g.FillRectangle(b, ClientRectangle);
            if (_s == null || Map == null || Map.Runs.Count == 0) return;
            float mid = Mid, th = T.Dpi(16); var soft = Theme.Mix(t.SubText, T.BackOf(Parent), 0.55f);
            // 버퍼가 켜져 있던 때
            using (var p = new Pen(soft, T.Dpi(3)) { StartCap = LineCap.Round, EndCap = LineCap.Round }) foreach (var (a, z) in _s.On) { float x = Map.X(a); g.DrawLine(p, x, mid, Math.Max(x + 1, Map.X(z)), mid); }
            // 접은 틈
            for (int i = 1; i < Map.Runs.Count; i++)
            {
                float a = Map.Runs[i - 1].x1, z = Map.Runs[i].x0; double min = (Map.Runs[i].a - Map.Runs[i - 1].b).TotalMinutes; string s = I18n.En ? (min >= 90 ? $"{min / 60:0} h" : $"{min:0} min") : min >= 90 ? $"{min / 60:0}시간" : $"{min:0}분";
                using (var p = new Pen(soft, 1) { DashStyle = DashStyle.Dot }) g.DrawLine(p, a + T.Dpi(3), mid, z - T.Dpi(3), mid);
                TextRenderer.DrawText(g, s, t.Small, new Rectangle((int)a - T.Dpi(20), (int)mid + T.Dpi(6), (int)(z - a) + T.Dpi(40), T.Fh(18)), t.SubText, TextFormatFlags.HorizontalCenter);
            }
            // 전체 녹화: 가운데 줄 아래 얇은 띠
            using (var b = new SolidBrush(Color.FromArgb(150, t.Rec))) foreach (var (_, spans) in Recs) foreach (var x in spans) { var u = x.Utc.AddSeconds(x.Len); if (u < Map.Runs[0].a || x.Utc > Map.Runs[Map.Runs.Count - 1].b) continue; float a = Map.X(x.Utc); g.FillRectangle(b, a, mid + th / 2 + T.Dpi(2), Math.Max(2, Map.X(u) - a), T.Dpi(4)); }
            for (int i = 0; i < Items.Count; i++)
            {
                var ev = Items[i]; float x = XOf(ev); bool on = i == _sel || i == _hover;
                if (ev.Kind == "save")
                {
                    var c = ClipOf(ev); float a = Map.X(ev.Start), z = Math.Max(a + T.Dpi(8), Map.X(ev.Utc)); if (z - a <= T.Dpi(8)) { a = x - T.Dpi(4); z = x + T.Dpi(4); }
                    var r = new RectangleF(a, mid - th / 2, z - a, th); Color col = c != null && c.Color > 0 ? ClipNotes.Rgb_(c.Color) : t.Accent;
                    using (var p = Theme.RoundRect(r, T.Dpi(3)))
                    {
                        if (c != null) using (var b = new SolidBrush(col)) g.FillPath(b, p);      // 지운 클립은 테두리만
                        using (var pen = new Pen(on ? t.Text : c == null ? t.SubText : Theme.Mix(col, Color.Black, 0.25f), on ? T.Dpi(2) : 1)) g.DrawPath(pen, p);
                    }
                }
                else if (ev.Kind == "loud") { using (var p = new Pen(on ? t.Text : t.Warn, T.Dpi(on ? 3 : 2)) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawLine(p, x, mid + th / 2 + T.Dpi(9), x, mid + th / 2 + T.Dpi(18)); }
                else if (ev.Kind == "rec") { using (var b = new SolidBrush(on ? t.Text : t.Rec)) g.FillEllipse(b, x - T.Dpi(4), mid + th / 2, T.Dpi(8), T.Dpi(8)); }
                else
                {
                    float y = mid - th / 2 - T.Dpi(12), h = T.Dpi(6); using (var p = new Pen(soft, 1)) g.DrawLine(p, x, y + h, x, mid);
                    var d = ev.Kind == "shot" ? new[] { new PointF(x - h, y - h + 1), new PointF(x + h, y - h + 1), new PointF(x + h, y + h - 1), new PointF(x - h, y + h - 1) } : ev.Kind == "mark" ? new[] { new PointF(x, y - h), new PointF(x + h, y + h), new PointF(x - h, y + h) } : new[] { new PointF(x, y - h), new PointF(x + h, y), new PointF(x, y + h), new PointF(x - h, y) };
                    using (var b = new SolidBrush(ev.Kind == "shot" ? t.SubText : t.Good)) g.FillPolygon(b, d); if (on) using (var p = new Pen(t.Text, T.Dpi(2))) g.DrawPolygon(p, d);
                }
            }
            // 시각: 켜진 때마다 처음과 끝, 넓으면 가운데도
            float free = -999;
            foreach (var r in Map.Runs)
            {
                int n = Math.Max(1, (int)((r.x1 - r.x0) / T.Dpi(120)));
                for (int i = 0; i <= n; i++)
                {
                    float x = r.x0 + (r.x1 - r.x0) * i / n; string s = Map.At(x).ToLocalTime().ToString("HH:mm"); var z = TextRenderer.MeasureText(s, t.Small); float lx = Math.Max(0, Math.Min(Width - z.Width, x - z.Width / 2f));
                    if (lx < free) continue; TextRenderer.DrawText(g, s, t.Small, new Point((int)lx, Height - z.Height - 1), t.SubText); free = lx + z.Width + T.Dpi(4);
                }
            }
            if (Focused) using (var p = new Pen(Color.FromArgb(140, t.Accent), 1)) g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
        }

        internal void DevSelect(int i) { _sel = i; Invalidate(); }
    }
}
