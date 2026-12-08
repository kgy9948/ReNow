using System;
using System.Drawing;
using System.Windows.Forms;

namespace ReplayLite.UI
{
    /// <summary>화면 위치 고르기 (3×3): 작은 화면 그림에서 점을 누른다. 0 왼쪽 위 … 4 가운데 … 8 오른쪽 아래</summary>
    public sealed class PosPicker : Control
    {
        int _sel, _hover = -1;
        public event EventHandler SelectedChanged;

        public PosPicker(int sel)
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            _sel = Math.Max(0, Math.Min(8, sel));
            Size = new Size(T.Dpi(176), T.Dpi(104));
            Cursor = Cursors.Hand;
            Margin = new Padding(0, 0, T.Dpi(10), 0);
        }

        public int Selected
        {
            get => _sel;
            set { int v = Math.Max(0, Math.Min(8, value)); if (v == _sel) return; _sel = v; Invalidate(); SelectedChanged?.Invoke(this, EventArgs.Empty); }
        }

        Rectangle Screen_ => new Rectangle(T.Dpi(4), T.Dpi(4), Width - T.Dpi(8), Height - T.Dpi(8));

        RectangleF Spot(int i)
        {
            var r = Screen_;
            int col = i % 3, row = i / 3;
            float w = T.Dpi(34), h = T.Dpi(16), m = T.Dpi(7);
            float x = col == 0 ? r.Left + m : col == 1 ? r.Left + (r.Width - w) / 2f : r.Right - w - m;
            float y = row == 0 ? r.Top + m : row == 1 ? r.Top + (r.Height - h) / 2f : r.Bottom - h - m;
            return new RectangleF(x, y, w, h);
        }

        int Hit(Point p)
        {
            var r = Screen_;
            if (!r.Contains(p)) return -1;
            int col = Math.Min(2, (p.X - r.Left) * 3 / Math.Max(1, r.Width));
            int row = Math.Min(2, (p.Y - r.Top) * 3 / Math.Max(1, r.Height));
            return row * 3 + col;
        }

        protected override void OnMouseMove(MouseEventArgs e) { int h = Hit(e.Location); if (h != _hover) { _hover = h; Invalidate(); } base.OnMouseMove(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = -1; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { int h = Hit(e.Location); if (h >= 0) Selected = h; base.OnMouseDown(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var t = T.Cur; var g = e.Graphics;
            Theme.HQ(g);
            using (var b = new SolidBrush(T.BackOf(Parent))) g.FillRectangle(b, ClientRectangle);
            var r = Screen_;
            // 모니터 그림
            using (var p = Theme.RoundRect(r, T.Dpi(6)))
            {
                using (var b = new SolidBrush(t.Dark ? Color.FromArgb(18, 20, 26) : Color.FromArgb(54, 60, 72))) g.FillPath(b, p);
                using (var pen = new Pen(t.Border, 1.5f)) g.DrawPath(pen, p);
            }
            for (int i = 0; i < 9; i++)
            {
                var s = Spot(i);
                bool sel = i == _sel, hov = i == _hover && !sel;
                Color fill = sel ? t.Rec : hov ? Color.FromArgb(140, 255, 255, 255) : Color.FromArgb(55, 255, 255, 255);
                using (var p = Theme.RoundRect(s, T.Dpi(4))) using (var b = new SolidBrush(fill)) g.FillPath(b, p);
            }
        }
    }
}
