using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace ReplayLite.UI
{
    /// <summary>클립 색 표시 고르기: 동그라미를 누르거나 ← → 로. 고른 것은 체크 표시와 테두리로도 보인다</summary>
    public sealed class ColorDots : Control
    {
        int _value, _hover = -1; readonly ToolTip _tip = new ToolTip();
        public event EventHandler ValueChanged;
        static int Cell => T.Dpi(30);

        public ColorDots()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent; TabStop = true; Cursor = Cursors.Hand; Margin = new Padding(0, 0, T.Dpi(6), 0);
            Size = new Size(Cell * ClipNotes.Colors.Length, Math.Max(Cell, T.Fh(32)));
            AccessibleRole = AccessibleRole.RadioButton; Say();
        }

        public int Value { get => _value; set { value = Math.Max(0, Math.Min(ClipNotes.Colors.Length - 1, value)); if (value == _value) return; _value = value; Say(); Invalidate(); ValueChanged?.Invoke(this, EventArgs.Empty); } }
        void Say() => AccessibleName = I18n.T("색 표시") + ": " + I18n.T(ClipNotes.Colors[_value]);

        protected override bool IsInputKey(Keys k) => k == Keys.Left || k == Keys.Right || base.IsInputKey(k);
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Left) Value--; else if (e.KeyCode == Keys.Right) Value++; else { base.OnKeyDown(e); return; } e.Handled = true; }
        protected override void OnMouseDown(MouseEventArgs e) { Focus(); if (e.Button == MouseButtons.Left) Value = e.X / Cell; base.OnMouseDown(e); }
        protected override void OnMouseMove(MouseEventArgs e) { int h = Math.Min(ClipNotes.Colors.Length - 1, e.X / Cell); if (h != _hover) { _hover = h; _tip.SetToolTip(this, I18n.T(ClipNotes.Colors[h])); Invalidate(); } }
        protected override void OnMouseLeave(EventArgs e) { _hover = -1; Invalidate(); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void Dispose(bool d) { if (d) _tip.Dispose(); base.Dispose(d); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var t = T.Cur; var g = e.Graphics; Theme.HQ(g);
            for (int i = 0; i < ClipNotes.Colors.Length; i++)
            {
                float d = T.Dpi(18), x = i * Cell + (Cell - d) / 2, y = (Height - d) / 2f; var r = new RectangleF(x, y, d, d);
                if (i == 0) { using (var p = new Pen(t.SubText, T.Dpi(2) * 0.8f)) { g.DrawEllipse(p, r); g.DrawLine(p, r.X + d * 0.2f, r.Bottom - d * 0.2f, r.Right - d * 0.2f, r.Y + d * 0.2f); } }
                else using (var b = new SolidBrush(ClipNotes.Rgb_(i))) g.FillEllipse(b, r);
                if (i == _value)
                {
                    using (var p = new Pen(Focused ? t.Accent : t.Text, T.Dpi(2))) g.DrawEllipse(p, RectangleF.Inflate(r, T.Dpi(4), T.Dpi(4)));
                    if (i > 0) using (var p = new Pen(Color.White, T.Dpi(2)) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawLines(p, new[] { new PointF(x + d * 0.28f, y + d * 0.52f), new PointF(x + d * 0.44f, y + d * 0.68f), new PointF(x + d * 0.74f, y + d * 0.34f) });
                }
                else if (i == _hover) using (var p = new Pen(Color.FromArgb(120, t.SubText), 1)) g.DrawEllipse(p, RectangleF.Inflate(r, T.Dpi(4), T.Dpi(4)));
            }
        }
    }

    /// <summary>클립 메모와 색을 고치는 작은 창</summary>
    public sealed class NoteDialog : ThemedForm
    {
        readonly TInput _text; readonly ColorDots _dots;

        NoteDialog(string file, string text, int color)
        {
            T.DpiScale = T.FormScale(this);
            Text = "메모 · 색 표시"; Subtitle = file; ShowMinMax = false; FormBorderStyle = FormBorderStyle.FixedSingle;
            ClientSize = new Size(T.Dpi(480), T.Dpi(240)); StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false; Icon = TrayApp.AppIcon(32); KeyPreview = true;
            var body = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(T.Dpi(20), T.Dpi(14), T.Dpi(20), T.Dpi(14)), BackColor = T.Cur.Window };
            _text = new TInput(436) { Text = text ?? "" }; _text.Box.MaxLength = ClipNotes.MaxText;
            _dots = new ColorDots { Value = color, Margin = new Padding(0, T.Dpi(8), 0, 0) };
            var ok = new TButton("저장", BtnKind.Primary); ok.Click += (s, e) => { DialogResult = DialogResult.OK; Close(); };
            var no = new TButton("취소"); no.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };
            var row = L.Row(ok, no); row.Margin = new Padding(0, T.Dpi(12), 0, 0);
            body.Controls.AddRange(new Control[] { L.Text("나중에 찾기 쉬운 말로 한 줄 적어 두세요. 영상 파일은 바뀌지 않습니다.", true, 436), _text, _dots, row });
            Controls.Add(body);
            Shown += (s, e) => { _text.Box.Focus(); _text.Box.SelectAll(); };
        }

        protected override bool ProcessCmdKey(ref Message m, Keys k)
        {
            if (k == Keys.Enter) { DialogResult = DialogResult.OK; Close(); return true; }
            if (k == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); return true; }
            return base.ProcessCmdKey(ref m, k);
        }

        /// <summary>고쳤으면 true</summary>
        public static bool Edit(IWin32Window owner, ClipInfo c)
        {
            using (var d = new NoteDialog(c.Name, c.Note, c.Color))
            {
                if (d.ShowDialog(owner) != DialogResult.OK) return false;
                return ClipNotes.Set(c.Path, d._text.Text, d._dots.Value);
            }
        }

        internal static NoteDialog Dev(string file, string text, int color) => new NoteDialog(file, text, color);
    }
}
