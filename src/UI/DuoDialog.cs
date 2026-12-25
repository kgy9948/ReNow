using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ReplayLite.UI
{
    /// <summary>두 시점: 내 클립과 친구 클립을 소리로 맞춘 뒤, 같은 순간의 두 화면을 보며 확인하고 한 영상으로 만든다</summary>
    public sealed class DuoDialog : ThemedForm
    {
        readonly AppSettings _s; readonly string _mine, _friend, _ff; readonly double _da, _db; double _off, _at; bool _found; int _req; CancellationTokenSource _cts;
        readonly FrameView _va, _vb; readonly Label _state, _where, _status; readonly TSlider _time; readonly TCombo _layout, _sound; readonly TProgress _prog; readonly TButton _make, _again; readonly FlowLayoutPanel _bottom, _after, _nudge; readonly TableLayoutPanel _views; readonly System.Windows.Forms.Timer _late = new System.Windows.Forms.Timer { Interval = 150 };
        public string ResultPath;

        public DuoDialog(AppSettings s, string mine, string friend)
        {
            _s = s; _mine = mine; _friend = friend; _ff = ReplayEngine.FindFfmpeg(s); _da = ClipLibrary.ProbeDuration(s, mine); _db = ClipLibrary.ProbeDuration(s, friend);
            var t = T.Cur; T.DpiScale = T.FormScale(this); Text = "두 시점"; Icon = TrayApp.AppIcon(32); FormBorderStyle = FormBorderStyle.Sizable; StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false; KeyPreview = true;
            ClientSize = new Size(T.Dpi(980), T.Dpi(620)); MinimumSize = new Size(T.Dpi(640), T.Dpi(540));
            _views = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, BackColor = t.Window, Padding = new Padding(T.Dpi(12), T.Dpi(8), T.Dpi(12), T.Dpi(4)) };
            _views.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50)); _views.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50)); _views.RowStyles.Add(new RowStyle(SizeType.Absolute, T.Fh(26))); _views.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            Label Head(string who, string file) => new Label { Text = I18n.T(who) + "  ·  " + Path.GetFileName(file), Dock = DockStyle.Fill, AutoEllipsis = true, UseMnemonic = false, ForeColor = t.Text, Font = t.Bold, BackColor = Color.Transparent };
            _va = new FrameView { Dock = DockStyle.Fill, Margin = new Padding(T.Dpi(4)) }; _vb = new FrameView { Dock = DockStyle.Fill, Margin = new Padding(T.Dpi(4)) };
            _views.Controls.Add(Head("나", mine), 0, 0); _views.Controls.Add(Head("친구", friend), 1, 0); _views.Controls.Add(_va, 0, 1); _views.Controls.Add(_vb, 1, 1);

            _bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(T.Dpi(16), T.Dpi(4), T.Dpi(16), T.Dpi(12)), BackColor = t.Window };
            _state = L.Color_("", t.Accent, true); _state.MaximumSize = Size.Empty; _bottom.Controls.Add(_state);
            _time = new TSlider(0, 1000, 600) { Format = v => ClipLibrary.Clock(At(v)) }; _time.ValueChanged += (o, e) => { _at = At(_time.Value); Ask(); }; _bottom.Controls.Add(_time);
            _where = new Label { AutoSize = true, ForeColor = t.Text, BackColor = Color.Transparent, Margin = new Padding(T.Dpi(6), T.Dpi(8), T.Dpi(10), 0) };
            _again = Btn("소리로 다시 맞추기", "\uE72C", BtnKind.Ghost, () => { var _ = Align(); });
            _nudge = Wrap(L.Text("친구 화면"), Btn("0.1초 앞으로", null, BtnKind.Normal, () => Nudge(0.1)), Btn("한 장면 앞으로", null, BtnKind.Normal, () => Nudge(1 / 60.0)), Btn("한 장면 뒤로", null, BtnKind.Normal, () => Nudge(-1 / 60.0)), Btn("0.1초 뒤로", null, BtnKind.Normal, () => Nudge(-0.1)), _where, _again);
            _nudge.Controls[0].Margin = new Padding(0, T.Dpi(8), T.Dpi(8), 0); _bottom.Controls.Add(_nudge);
            _layout = new TCombo(190, "나란히", "위아래로", "친구를 구석에 작게") { SelectedIndex = 0 }; _sound = new TCombo(150, "내 소리", "친구 소리", "둘 다") { SelectedIndex = 0 };
            _make = Btn("영상 만들기", "\uE8B2", BtnKind.Primary, () => { var _ = Make(); }); _prog = new TProgress(220) { Visible = false, Margin = new Padding(T.Dpi(8), T.Dpi(12), 0, 0) }; _after = Wrap();
            var row = Wrap(_layout, _sound, _make, _after, _prog); row.Margin = new Padding(0, T.Dpi(6), 0, 0); _bottom.Controls.Add(row);
            _status = L.Text("", true, 900); _bottom.Controls.Add(_status);
            Controls.Add(_views); Controls.Add(_bottom); _views.BringToFront();
            _late.Tick += (o, e) => { _late.Stop(); Load_(); }; Resize += (o, e) => Fit(); Shown += (o, e) => { Fit(); var _ = Align(); };
            FormClosing += (o, e) => _cts?.Cancel(); FormClosed += (o, e) => { _late.Dispose(); _va.Free(); _vb.Free(); };
        }

        TButton Btn(string text, string icon, BtnKind k, Action a) { var b = new TButton(text, k, icon) { Margin = new Padding(0, 0, T.Dpi(6), T.Dpi(4)) }; b.Click += (o, e) => a(); return b; }
        static FlowLayoutPanel Wrap(params Control[] cs) { var f = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Margin = Padding.Empty, BackColor = Color.Transparent }; f.Controls.AddRange(cs); return f; }
        void Fit() { if (WindowState == FormWindowState.Minimized) return; int w = ClientSize.Width - T.Dpi(34); _time.Width = w; foreach (Control c in _bottom.Controls) if (c is FlowLayoutPanel || c is Label) c.MaximumSize = new Size(w, 0); }

        /// <summary>줄의 눈금 → 내 영상의 시각 (둘 다 있는 구간 안에서)</summary>
        double At(int v) { if (!Duo.Overlap(_da, _db, _off, out double a, out double b)) return 0; return a + (b - a - 0.05) * v / 1000.0; }

        async Task Align()
        {
            if (_cts != null) return; Busy(true); _state.ForeColor = T.Cur.SubText; _state.Text = I18n.T("소리를 견줘 같은 순간을 찾는 중…"); Duo.Match m = null; string err = null;
            try { m = await Task.Run(() => Duo.Align(Duo.Pattern(_ff, _mine), Duo.Pattern(_ff, _friend))); } catch (Exception ex) { err = ex.Message; }
            if (IsDisposed) return; Busy(false);
            _found = m != null && m.Sure != Duo.Sure.None; _off = _found ? m.Offset : 0;
            _state.ForeColor = !_found ? T.Cur.Warn : m.Sure == Duo.Sure.Yes ? T.Cur.Good : T.Cur.Warn;
            _state.Text = I18n.T(err != null ? "소리를 읽지 못했습니다. 아래 단추로 직접 맞춰 주세요." : !_found ? "소리로는 같은 순간을 찾지 못했습니다. 같은 판이 맞는지 확인하거나 아래 단추로 직접 맞춰 주세요." : m.Sure == Duo.Sure.Yes ? "같은 순간을 찾았습니다. 두 화면이 맞는지 한 번 확인해 보세요." : "비슷한 자리를 찾았지만 확실하지 않습니다. 두 화면을 보고 맞춰 주세요.");
            Log.Write($"두 시점: {(m == null ? "실패" : m.Sure + " " + m.Offset.ToString("0.000") + " (" + m.Score.ToString("0.00") + ")")}"); if (_time.Value != 300) _time.Value = 300; Changed();
        }

        /// <summary>+ = 친구 영상을 앞으로 (친구 쪽이 더 뒤 장면을 보여 준다)</summary>
        void Nudge(double d) { if (_cts != null || !_make.Visible) return; double o = _off + d; if (!Duo.Overlap(_da, _db, o, out _, out _)) return; _off = o; Changed(); }

        void Changed()
        {
            _at = At(_time.Value); _time.Invalidate(); bool ok = Duo.Overlap(_da, _db, _off, out double a, out double b);
            _where.Text = I18n.T($"어긋남 {_off:+0.00;-0.00;0.00}초 · 함께 담긴 {b - a:0.0}초"); _make.Enabled = ok; Ask();
        }

        void Busy(bool on) { _again.Enabled = _time.Enabled = _nudge.Enabled = _make.Enabled = _layout.Enabled = _sound.Enabled = !on; }
        void Ask() { _late.Stop(); _late.Start(); }
        async void Load_()
        {
            int q = ++_req; double t = _at, u = _at + _off; var a = Task.Run(() => Duo.Frame(_ff, ClipLibrary.Seekable(_s, _mine), t, FrameView.W, FrameView.H)); var b = Task.Run(() => Duo.Frame(_ff, ClipLibrary.Seekable(_s, _friend), u, FrameView.W, FrameView.H));
            try { await Task.WhenAll(a, b); } catch { return; }
            if (IsDisposed || q != _req) return; if (a.Result != null) _va.Put(a.Result); if (b.Result != null) _vb.Put(b.Result);
        }

        async Task Make()
        {
            if (_cts != null) { _cts.Cancel(); return; }
            _cts = new CancellationTokenSource(); Busy(true); _make.Enabled = true; _make.Text = "취소"; _make.Kind = BtnKind.Danger; _make.Invalidate(); _after.Controls.Clear(); _prog.Visible = true; _prog.Value = 0; _status.ForeColor = T.Cur.SubText; _status.Text = I18n.T("만드는 중…");
            try
            {
                string r = ResultPath = await Duo.Make(_s, _mine, _friend, _off, _layout.SelectedIndex, _sound.SelectedIndex, new Progress<double>(v => _prog.Value = v), _cts.Token);
                if (IsDisposed) return; _status.ForeColor = T.Cur.Good; _status.Text = I18n.T($"✓ 만들었습니다: {Path.GetFileName(r)} ({new FileInfo(r).Length / 1048576.0:0.0}MB)");
                _after.Controls.Add(Btn("만든 영상 재생", "\uE768", BtnKind.Normal, () => QuickShare.OpenUrl(r))); _after.Controls.Add(Btn("폴더에서 보기", "\uE838", BtnKind.Normal, () => QuickShare.RevealInExplorer(r)));
            }
            catch (OperationCanceledException) { if (!IsDisposed) _status.Text = I18n.T("취소했습니다."); }
            catch (Exception ex) { if (!IsDisposed) { _status.ForeColor = T.Cur.Danger; _status.Text = I18n.T("실패: ") + ex.Message; } }
            finally { _cts = null; if (!IsDisposed) { Busy(false); _prog.Visible = false; _make.Text = "영상 만들기"; _make.Kind = BtnKind.Primary; _make.Invalidate(); } }
        }

        protected override bool ProcessCmdKey(ref Message m, Keys k)
        {
            if (_time.Enabled && (k == Keys.Left || k == Keys.Right)) { _time.Value += k == Keys.Left ? -10 : 10; return true; }
            if (_time.Enabled && (k == Keys.Oemcomma || k == Keys.OemPeriod)) { Nudge(k == Keys.Oemcomma ? -1 / 60.0 : 1 / 60.0); return true; }
            if (k == Keys.Escape) { Close(); return true; }
            return base.ProcessCmdKey(ref m, k);
        }

        /// <summary>친구 영상을 고르고 창을 연다. 만든 파일이 있으면 그 경로</summary>
        public static string Open(IWin32Window owner, AppSettings s, string mine)
        {
            using (var f = new OpenFileDialog { Title = I18n.T("같은 판을 담은 친구의 영상 고르기"), Filter = I18n.T("영상 파일 고르기") + "|*.mp4;*.mkv;*.mov;*.ts;*.webm;*.avi", InitialDirectory = Path.GetDirectoryName(mine) })
            {
                if (f.ShowDialog(owner) != DialogResult.OK) return null;
                if (string.Equals(f.FileName, mine, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException(I18n.T("같은 영상입니다. 친구가 녹화한 다른 영상을 골라 주세요."));
                if (ClipLibrary.ProbeDuration(s, f.FileName) <= 0) throw new InvalidOperationException(I18n.T("이 영상을 읽을 수 없습니다"));
                using (var d = new DuoDialog(s, mine, f.FileName)) { d.ShowDialog(owner); return d.ResultPath; }
            }
        }

        internal string DevText => _state.Text + " | " + _where.Text + " | " + _status.Text; internal Task DevMake(int layout, int sound) { _layout.SelectedIndex = layout; _sound.SelectedIndex = sound; return Make(); } internal void DevNudge(double d) => Nudge(d);
    }
}
