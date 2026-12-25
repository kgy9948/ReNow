using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ReplayLite.UI
{
    /// <summary>이야기로 묶기: 클립의 순서와 제목을 정해 한 영상으로 만든다</summary>
    public sealed class StoryDialog : ThemedForm
    {
        sealed class Row { public ClipInfo Clip; public StoryClip Item; public Panel Box; public TInput Title; public Image Thumb; public Label Len; }
        readonly AppSettings _s; readonly List<ClipInfo> _all; readonly List<Row> _rows = new List<Row>();
        readonly FlowLayoutPanel _list, _bottom, _after; readonly Panel _host; readonly TCombo _tail, _size; readonly TCheck _titles, _even; readonly Label _sum, _status; readonly TProgress _prog; readonly TButton _make; CancellationTokenSource _cts;
        static readonly double[] Tails = { 0, 10, 20, 30 }; static readonly int[] Heights = { 0, 1080, 720 };
        public string ResultPath;

        public StoryDialog(AppSettings s, IEnumerable<ClipInfo> clips, List<ClipInfo> all)
        {
            _s = s; _all = all; var t = T.Cur; T.DpiScale = T.FormScale(this);
            Text = "이야기로 묶기"; FormBorderStyle = FormBorderStyle.Sizable; StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false; Icon = TrayApp.AppIcon(32);
            ClientSize = new Size(T.Dpi(820), T.Dpi(720)); MinimumSize = new Size(T.Dpi(620), T.Dpi(520));
            var top = new Panel { Dock = DockStyle.Top, Height = T.Fh(34), Padding = new Padding(T.Dpi(16), T.Dpi(8), T.Dpi(16), 0), BackColor = t.Window };
            top.Controls.Add(L.Text("위에서 아래 순서로 이어집니다. 제목은 각 클립이 시작할 때 잠깐 보이고, 비워 두면 나오지 않습니다.", true, 780));
            _host = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = t.Window, Padding = new Padding(T.Dpi(16), T.Dpi(4), T.Dpi(8), T.Dpi(4)) };
            _list = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, BackColor = t.Window, Location = new Point(T.Dpi(16), 0) }; _host.Controls.Add(_list);
            _bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(T.Dpi(16), T.Dpi(8), T.Dpi(16), T.Dpi(12)), BackColor = t.Window };
            _tail = new TCombo(170, "클립 전부", "마지막 10초만", "마지막 20초만", "마지막 30초만") { SelectedIndex = 0 }; _size = new TCombo(170, "첫 클립과 같은 크기", "1080p", "720p") { SelectedIndex = 0 };
            _titles = new TCheck("제목 넣기") { Checked = true, Margin = new Padding(T.Dpi(6), T.Dpi(5), T.Dpi(14), 0) }; _even = new TCheck("소리 크기 고르게") { Checked = true, Margin = new Padding(0, T.Dpi(5), 0, 0) };
            _tail.SelectedIndexChanged += (o, e) => Sum(); var add = Btn("클립 더하기", "\uE710", BtnKind.Normal, AddMenu);
            _bottom.Controls.Add(Wrap(add, _tail, _size, _titles, _even));
            _sum = L.Color_("", t.Accent, true); _sum.Margin = new Padding(0, T.Dpi(6), 0, T.Dpi(4)); _bottom.Controls.Add(_sum);
            _make = Btn("영상 만들기", "\uE8B2", BtnKind.Primary, () => { var _ = Make(); }); _prog = new TProgress(360) { Visible = false, Margin = new Padding(T.Dpi(8), T.Dpi(12), 0, 0) };
            _after = Wrap(); _bottom.Controls.Add(Wrap(_make, _after, _prog)); _status = L.Text("", true, 780); _bottom.Controls.Add(_status);
            Controls.Add(_host); Controls.Add(_bottom); Controls.Add(top); _host.BringToFront();
            foreach (var c in clips.Take(Story.Max)) Add(c); Sum();
            Resize += (o, e) => Fit(); Shown += (o, e) => { Fit(); LoadLengths(); };
            FormClosing += (o, e) => _cts?.Cancel(); FormClosed += (o, e) => { foreach (var r in _rows) r.Thumb?.Dispose(); };
        }

        TButton Btn(string text, string icon, BtnKind k, Action a) { var b = new TButton(text, k, icon) { Margin = new Padding(0, 0, T.Dpi(6), T.Dpi(4)) }; b.Click += (o, e) => a(); return b; }
        static FlowLayoutPanel Wrap(params Control[] cs) { var f = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Margin = Padding.Empty, BackColor = Color.Transparent }; f.Controls.AddRange(cs); return f; }

        /// <summary>제목으로 쓸 말: 메모 → 이벤트 이름 → 없음</summary>
        public static string DefaultTitle(ClipInfo c) => c.Note.Length > 0 ? c.Note : !string.IsNullOrEmpty(c.Tag) && c.Tag != "Loud" ? I18n.T(ClipTags.Name(c.Tag)) : "";

        void Add(ClipInfo c)
        {
            var t = T.Cur; var r = new Row { Clip = c, Item = new StoryClip { Path = c.Path, Title = DefaultTitle(c), Seconds = c.Duration } };
            var box = r.Box = new Panel { Height = T.Dpi(66), Margin = new Padding(0, 0, 0, T.Dpi(6)), BackColor = TCard.CardFill };
            int tw = T.Dpi(96), th = T.Dpi(54);
            box.Paint += (o, e) => { using (var b = new SolidBrush(Color.FromArgb(24, 24, 28))) e.Graphics.FillRectangle(b, T.Dpi(6), T.Dpi(6), tw, th); if (r.Thumb != null) e.Graphics.DrawImage(r.Thumb, T.Dpi(6), T.Dpi(6), tw, th); if (c.Color > 0) using (var b = new SolidBrush(ClipNotes.Rgb_(c.Color))) e.Graphics.FillRectangle(b, T.Dpi(6), T.Dpi(6) + th - T.Dpi(4), tw, T.Dpi(4)); };
            r.Title = new TInput(280) { Text = r.Item.Title }; r.Title.Box.MaxLength = ClipNotes.MaxText; r.Title.Box.TextChanged += (o, e) => r.Item.Title = r.Title.Text; r.Title.Box.AccessibleName = I18n.T("제목");
            r.Len = new Label { AutoSize = false, Height = T.Fh(20), ForeColor = t.SubText, BackColor = Color.Transparent, Font = t.Small, UseMnemonic = false, AutoEllipsis = true };
            var up = Btn("", "\uE70E", BtnKind.Ghost, () => Shift(r, -1)); var down = Btn("", "\uE70D", BtnKind.Ghost, () => Shift(r, 1)); var del = Btn("", "\uE711", BtnKind.Ghost, () => { _rows.Remove(r); _list.Controls.Remove(box); r.Thumb?.Dispose(); box.Dispose(); Sum(); });
            up.AccessibleName = I18n.T("위로"); down.AccessibleName = I18n.T("아래로"); del.AccessibleName = I18n.T("빼기");
            box.Controls.AddRange(new Control[] { r.Title, r.Len, up, down, del });
            box.Resize += (o, e) => { int x = box.Width - T.Dpi(6); foreach (var b in new[] { del, down, up }) { x -= b.Width; b.Location = new Point(x, (box.Height - b.Height) / 2); } r.Title.Location = new Point(T.Dpi(112), T.Dpi(6)); r.Title.Width = Math.Max(T.Dpi(120), x - T.Dpi(120)); r.Len.Location = new Point(T.Dpi(114), T.Dpi(42)); r.Len.Width = r.Title.Width; };
            _rows.Add(r); _list.Controls.Add(box); Info(r);
            Task.Run(() => ClipLibrary.Thumbnail(_s, c)).ContinueWith(k => { if (box.IsDisposed || k.IsFaulted) return; if (k.Result != null) try { using (var fs = File.OpenRead(k.Result)) r.Thumb = Image.FromStream(fs); } catch { } if (c.Duration > 0) r.Item.Seconds = c.Duration; Info(r); Sum(); box.Invalidate(); }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        void Info(Row r) => r.Len.Text = (r.Item.Seconds > 0 ? ClipLibrary.Clock(r.Item.Seconds) + "  ·  " : "") + r.Clip.Created.ToString("MM-dd HH:mm") + (string.IsNullOrEmpty(r.Clip.Game) ? "" : "  ·  " + r.Clip.Game);
        async void LoadLengths() { foreach (var r in _rows.ToList()) if (r.Item.Seconds <= 0) { double d = await Task.Run(() => ClipLibrary.ProbeDuration(_s, r.Clip.Path)); if (IsDisposed) return; if (!r.Box.IsDisposed) { r.Item.Seconds = d; Info(r); Sum(); } } }

        void Fit() { if (WindowState == FormWindowState.Minimized) return; int w = Math.Max(T.Dpi(420), _host.ClientSize.Width - T.Dpi(30)); foreach (var r in _rows) r.Box.Width = w; int bw = ClientSize.Width - T.Dpi(34); foreach (Control c in _bottom.Controls) if (c is FlowLayoutPanel || c is Label) c.MaximumSize = new Size(bw, 0); }

        void Shift(Row r, int d)
        {
            int i = _rows.IndexOf(r), j = i + d; if (j < 0 || j >= _rows.Count || _cts != null) return;
            _rows.RemoveAt(i); _rows.Insert(j, r); _list.Controls.SetChildIndex(r.Box, j); _host.ScrollControlIntoView(r.Box);
        }

        StorySpec Spec() => new StorySpec { Clips = _rows.Select(r => r.Item).ToList(), Tail = Tails[Math.Max(0, _tail.SelectedIndex)], Height = Heights[Math.Max(0, _size.SelectedIndex)], Titles = _titles.Checked, Even = _even.Checked };

        void Sum() { var x = Spec(); _sum.Text = I18n.T($"클립 {x.Clips.Count}개 · 모두 {ClipLibrary.Clock(x.Total)}"); _make.Enabled = x.Clips.Count > 0 || _cts != null; }

        void AddMenu()
        {
            if (_rows.Count >= Story.Max) { _status.Text = I18n.T($"한 번에 {Story.Max}개까지 묶을 수 있습니다."); return; }
            var m = new ContextMenuStrip { Renderer = new TMenuRenderer(), ShowImageMargin = false }; var have = new HashSet<string>(_rows.Select(r => r.Clip.Path));
            foreach (var c in _all.Where(c => !have.Contains(c.Path)).Take(20)) { var k = c; m.Items.Add(new ToolStripMenuItem((c.Created.ToString("MM-dd HH:mm") + "   " + (c.Note.Length > 0 ? c.Note : c.Name)).Replace("&", "&&"), null, (o, e) => { Add(k); Fit(); Sum(); _host.ScrollControlIntoView(_rows[_rows.Count - 1].Box); })); }
            if (m.Items.Count == 0) m.Items.Add(new ToolStripMenuItem(I18n.T("더할 클립이 없습니다")) { Enabled = false });
            m.Show(Cursor.Position);
        }

        async Task Make()
        {
            if (_cts != null) { _cts.Cancel(); return; }
            _cts = new CancellationTokenSource(); _make.Text = "취소"; _make.Kind = BtnKind.Danger; _make.Invalidate(); _after.Controls.Clear(); _prog.Visible = true; _prog.Value = 0; _list.Enabled = false; _status.ForeColor = T.Cur.SubText;
            try
            {
                var x = Spec(); var accent = T.Cur.Accent;
                ResultPath = await Task.Run(() => Story.Make(_s, x, accent, (w, v) => { try { BeginInvoke((Action)(() => { if (_cts == null) return; _status.Text = w; _prog.Value = v; })); } catch { } }, _cts.Token));
                if (IsDisposed) return; string r = ResultPath;
                _status.ForeColor = T.Cur.Good; _status.Text = I18n.T($"✓ 만들었습니다: {Path.GetFileName(r)} ({new FileInfo(r).Length / 1048576.0:0.0}MB)");
                _after.Controls.Add(Btn("만든 영상 재생", "\uE768", BtnKind.Normal, () => QuickShare.OpenUrl(r))); _after.Controls.Add(Btn("폴더에서 보기", "\uE838", BtnKind.Normal, () => QuickShare.RevealInExplorer(r)));
            }
            catch (OperationCanceledException) { if (!IsDisposed) _status.Text = I18n.T("취소했습니다."); }
            catch (Exception ex) { if (!IsDisposed) { _status.ForeColor = T.Cur.Danger; _status.Text = I18n.T("실패: ") + ex.Message; } }
            finally { _cts = null; if (!IsDisposed) { _prog.Visible = false; _list.Enabled = true; _make.Text = "영상 만들기"; _make.Kind = BtnKind.Primary; _make.Invalidate(); Sum(); } }
        }

        internal Task DevMake() => Make(); internal void DevUp(int i) => Shift(_rows[i], -1); internal string DevText => _sum.Text + " | " + _status.Text;
    }
}
