using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace ReplayLite.UI
{
    /// <summary>
    /// 시스템에 설치된 글꼴 고르기: 검색 · 목록의 각 이름을 그 글꼴로 · 아래 미리보기.
    /// 맨 위 항목 = 기본(빈 문자열). DeckNow 와 ReNow 가 같은 코드 (namespace 만 다름).
    /// </summary>
    public sealed class FontPicker : ThemedForm
    {
        readonly TextBox _search;
        readonly ListBox _list;
        readonly Label _preview;
        readonly string _defaultLabel;
        readonly Dictionary<string, Font> _fonts = new Dictionary<string, Font>();
        List<string> _shown = new List<string>();
        public string Picked { get; private set; }

        const string Sample = "가나다라마바사 ABCDE abcde 0123456789";

        /// <param name="current">지금 글꼴 ("" = 기본)</param>
        /// <param name="defaultLabel">맨 위 '기본' 항목 이름 (예: 테마 기본 글꼴)</param>
        public static string Pick(IWin32Window owner, string current, string defaultLabel)
        {
            using (var f = new FontPicker(current ?? "", defaultLabel))
                return f.ShowDialog(owner) == DialogResult.OK ? f.Picked : null;
        }

        /// <summary>개발용 스크린샷: 모달 없이 만들기</summary>
        internal static FontPicker ForShot(string current, string defaultLabel) => new FontPicker(current ?? "", defaultLabel);

        FontPicker(string current, string defaultLabel)
        {
            var t = T.Cur;
            _defaultLabel = I18n.T(defaultLabel);
            ShowMinMax = false; MinimizeBox = false; MaximizeBox = false;
            Text = I18n.T("글꼴 고르기");
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            Size = new Size(T.Dpi(480), T.Dpi(600));
            BackColor = t.Window; ForeColor = t.Text; Font = t.Font;

            var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(T.Dpi(16), T.Dpi(10), T.Dpi(16), T.Dpi(14)), BackColor = t.Window };
            _search = new TextBox { Dock = DockStyle.Top, BorderStyle = BorderStyle.FixedSingle, BackColor = t.Dark ? t.Surface2 : Color.White, ForeColor = t.Text, Font = t.Font };
            var hint = new Label { Dock = DockStyle.Top, Text = I18n.T("검색 (이름 일부)"), ForeColor = t.SubText, Font = t.Small, AutoSize = false, Height = T.Dpi(22), BackColor = Color.Transparent };
            _list = new ListBox
            {
                Dock = DockStyle.Fill, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = T.Dpi(32), IntegralHeight = false,
                BorderStyle = BorderStyle.FixedSingle, BackColor = t.Dark ? t.Surface : Color.White, ForeColor = t.Text,
            };
            _preview = new Label
            {
                Dock = DockStyle.Bottom, Height = T.Dpi(64), AutoSize = false, TextAlign = ContentAlignment.MiddleLeft,
                Text = Sample, ForeColor = t.Text, BackColor = t.Dark ? t.Surface2 : t.Surface, Padding = new Padding(T.Dpi(8), 0, 0, 0), AutoEllipsis = true,
            };
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = T.Dpi(48), FlowDirection = FlowDirection.RightToLeft, BackColor = Color.Transparent, Padding = new Padding(0, T.Dpi(10), 0, 0) };
            var ok = new TButton("확인", BtnKind.Primary);
            var cancel = new TButton("취소");
            ok.Click += (s, e) => { Picked = CurrentName() ?? ""; DialogResult = DialogResult.OK; Close(); };
            cancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };
            buttons.Controls.Add(ok); buttons.Controls.Add(cancel);
            var gap = new Panel { Dock = DockStyle.Top, Height = T.Dpi(8), BackColor = Color.Transparent };
            var gap2 = new Panel { Dock = DockStyle.Bottom, Height = T.Dpi(8), BackColor = Color.Transparent };
            // Dock 순서: 나중에 넣은 것이 바깥쪽
            body.Controls.Add(_list);
            body.Controls.Add(gap);
            body.Controls.Add(_search);
            body.Controls.Add(hint);
            body.Controls.Add(gap2);
            body.Controls.Add(_preview);
            body.Controls.Add(buttons);
            Controls.Add(body);
            AcceptButton = null;

            _list.DrawItem += DrawItem;
            _list.SelectedIndexChanged += (s, e) => UpdatePreview();
            _list.DoubleClick += (s, e) => { if (_list.SelectedIndex >= 0) { Picked = CurrentName() ?? ""; DialogResult = DialogResult.OK; Close(); } };
            _search.TextChanged += (s, e) => Fill(CurrentName());
            _search.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Down && _list.Items.Count > 0) { _list.Focus(); if (_list.SelectedIndex < 0) _list.SelectedIndex = 0; e.Handled = true; }
                if (e.KeyCode == Keys.Enter) { Picked = CurrentName() ?? ""; DialogResult = DialogResult.OK; Close(); e.Handled = true; e.SuppressKeyPress = true; }
            };
            KeyPreview = true;
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); } };
            Fill(current);
        }

        /// <summary>선택된 항목의 글꼴 이름 ("" = 기본, null = 없음)</summary>
        string CurrentName()
        {
            int i = _list.SelectedIndex;
            if (i < 0 || i >= _shown.Count) return null;
            return _shown[i];
        }

        void Fill(string select)
        {
            string q = (_search.Text ?? "").Trim();
            _shown = new List<string>();
            if (q.Length == 0) _shown.Add("");
            _shown.AddRange(Theme.InstalledFamilies.Where(n => q.Length == 0 || n.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0));
            _list.BeginUpdate();
            _list.Items.Clear();
            foreach (var n in _shown) _list.Items.Add(n.Length == 0 ? _defaultLabel : n);
            _list.EndUpdate();
            int idx = select == null ? -1 : _shown.IndexOf(select);
            if (idx < 0 && _shown.Count > 0) idx = 0;
            _list.SelectedIndex = idx;
            UpdatePreview();
        }

        Font FontOf(string name, float size)
        {
            string key = name + "|" + size;
            Font f;
            if (_fonts.TryGetValue(key, out f)) return f;
            try { f = name.Length == 0 ? new Font(T.Cur.Font.FontFamily, size) : new Font(name, size); }
            catch { f = new Font(T.Cur.Font.FontFamily, size); }
            _fonts[key] = f;
            return f;
        }

        void DrawItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= _shown.Count) return;
            var t = T.Cur;
            bool sel = (e.State & DrawItemState.Selected) != 0;
            using (var b = new SolidBrush(sel ? t.Accent : _list.BackColor)) e.Graphics.FillRectangle(b, e.Bounds);
            string name = _shown[e.Index];
            string label = name.Length == 0 ? _defaultLabel : name;
            var r = new Rectangle(e.Bounds.X + T.Dpi(8), e.Bounds.Y, e.Bounds.Width - T.Dpi(12), e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, label, FontOf(name, 11f), r, sel ? t.AccentText : t.Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
        }

        void UpdatePreview()
        {
            string n = CurrentName();
            _preview.Font = FontOf(n ?? "", 14f);
        }

        protected override void OnShown(EventArgs e) { base.OnShown(e); _search.Focus(); }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            _preview.Font = T.Cur.Font;
            foreach (var f in _fonts.Values) f.Dispose();
            _fonts.Clear();
        }
    }
}
