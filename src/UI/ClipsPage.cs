using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ReplayLite.UI
{
    public sealed partial class MainForm
    {
        // ═════════════════════════════════════════════════════════════
        //  클립 보관함
        // ═════════════════════════════════════════════════════════════
        FlowLayoutPanel _clipGrid;
        TCombo _clipGame, _clipColor;
        TInput _clipSearch;
        Label _clipCount, _clipOpStatus;
        TProgress _clipProgress;
        ClipInfo _selClip;
        List<ClipInfo> _allClips = new List<ClipInfo>();
        List<ClipInfo> _shownClips = new List<ClipInfo>();
        int _clipShown = 48;
        Panel _selTile;
        FlowLayoutPanel _clipActions;
        TButton _marksBtn;

        void BuildClips(FlowLayoutPanel f)
        {
            var t = T.Cur;
            PageHeader(f, "클립 보관함", "클릭해서 고르고, 두 번 누르면 재생합니다. 다듬기·압축·GIF·세로 영상·디스코드 공유를 할 수 있습니다.");

            var bar = Card(f, null);
            _clipGame = new TCombo(200, "모든 게임");
            _clipGame.SelectedIndexChanged += (s, e) => FillClipGrid();
            _clipSearch = new TInput(220);
            _clipSearch.Box.TextChanged += (s, e) => FillClipGrid();
            var refresh = new TButton("새로고침", BtnKind.Normal, "");
            refresh.Click += (s, e) => RefreshClips();
            var folder = new TButton("폴더", BtnKind.Normal, "");
            folder.Click += (s, e) => _app.OpenSaveFolder();
            _clipColor = new TCombo(130, ClipNotes.Colors.Select((x, i) => (object)(i == 0 ? "모든 색" : x)).ToArray());
            _clipColor.SelectedIndex = 0;
            _clipColor.SelectedIndexChanged += (s, e) => FillClipGrid();
            _clipCount = L.Text("", true);
            // 좁은 창 · 큰 배율에서는 다음 줄로
            var find = new FlowLayoutPanel { AutoSize = true, WrapContents = true, BackColor = Color.Transparent, Margin = Padding.Empty }; find.Controls.AddRange(new Control[] { _clipGame, _clipSearch, _clipColor, refresh, folder });
            foreach (Control k in find.Controls) k.Margin = new Padding(0, 0, T.Dpi(6), T.Dpi(4));
            void FitFind() { int w = Math.Max(T.Dpi(200), bar.Body.ClientSize.Width - T.Dpi(4)); find.MinimumSize = new Size(w, 0); find.MaximumSize = new Size(w, 0); }
            bar.Body.SizeChanged += (s, e) => FitFind(); FitFind(); Span(bar, find);
            // 지금 보이는 클립들(찾기 · 색으로 거른 것)을 한 영상으로. 전체 녹화는 빼고 최근 것부터 정해진 수만큼
            var story = new TButton("보이는 클립을 이야기로", BtnKind.Normal, "\uE8B2");
            story.Click += (s, e) => { var l = _shownClips.Where(c => c.Name.IndexOf("_녹화", StringComparison.Ordinal) < 0).Take(Story.Max).Reverse().ToList(); if (l.Count > 0) OpenStory(l); else _clipCount.Text = I18n.T("묶을 클립이 없습니다"); };
            _clipCount.Text = " "; var under = L.Row(story, _clipCount); under.Margin = new Padding(0, T.Dpi(2), 0, 0); Span(bar, under);

            BuildLine(f);

            // 선택한 클립 작업
            var act = Card(f, "선택한 클립");
            _clipActions = new FlowLayoutPanel { AutoSize = true, WrapContents = true, BackColor = Color.Transparent, Margin = Padding.Empty };
            TButton A(string text, string icon, Func<ClipInfo, Task> op, BtnKind kind = BtnKind.Normal)
            {
                var b = new TButton(text, kind, icon) { Margin = new Padding(0, 0, T.Dpi(6), T.Dpi(6)) };
                b.Click += async (s, e) =>
                {
                    if (_selClip == null) { _clipOpStatus.Text = "먼저 클립을 선택하세요."; return; }
                    try { await op(_selClip); }
                    catch (Exception ex) { _clipOpStatus.Text = "실패: " + ex.Message; _clipOpStatus.ForeColor = T.Cur.Danger; _clipProgress.Value = 0; }
                };
                _clipActions.Controls.Add(b);
                return b;
            }
            A("재생", "", c => { OpenClip(c.Path); return Task.CompletedTask; }, BtnKind.Primary);
            A("빠른 공유 · 편집", "\uE72D", c => { OpenEditor(c.Path); return Task.CompletedTask; }, BtnKind.Primary);
            _marksBtn = A("킬 책갈피", "\uE8A4", c => { MarksMenu(c); return Task.CompletedTask; });
            _marksBtn.Visible = false;   // 책갈피가 있는 녹화를 골랐을 때만
            A("다듬기 · GIF", "", c => { using (var d = new TrimDialog(_app.Settings, c.Path)) if (d.ShowDialog(this) == DialogResult.OK && d.ResultPath != null) Done("저장됨: " + Path.GetFileName(d.ResultPath)); return Task.CompletedTask; });
            A($"{_app.Settings.ShareTargetMB}MB로 압축", "", async c => Done("압축 완료: " + Path.GetFileName(await ClipLibrary.Compress(_app.Settings, c.Path, _app.Settings.ShareTargetMB, Prog("압축 중")))));
            A("세로 영상 (쇼츠)", "", async c => Done("변환 완료: " + Path.GetFileName(await ClipLibrary.Vertical(_app.Settings, c.Path, Prog("세로 영상으로 변환 중")))));
            A("오디오 트랙", "", c => { AudioTrackMenu(c); return Task.CompletedTask; });
            A("클립보드에 복사", "", c => { Share.CopyFileToClipboard(c.Path); Done("클립보드에 복사했습니다. 디스코드·카톡 등에 붙여넣기(Ctrl+V) 하세요."); return Task.CompletedTask; });
            A("디스코드로 보내기", "", async c => Done(await Share.ToDiscord(_app.Settings, c.Path, Prog("업로드 중"))));
            A("두 시점", "\uE8A9", c => { string r = DuoDialog.Open(this, _app.Settings, c.Path); if (r != null) Done(I18n.T("저장됨: ") + Path.GetFileName(r)); return Task.CompletedTask; });
            A("메모 · 색", "\uE70B", c => { if (NoteDialog.Edit(this, c)) { RefreshClips(); Done("메모를 저장했습니다."); } return Task.CompletedTask; });
            A("이름 바꾸기", "", c =>
            {
                string n = Prompt.Show(this, "이름 바꾸기", "새 이름", Path.GetFileNameWithoutExtension(c.Path));
                if (n != null) { ClipLibrary.Rename(c.Path, n); RefreshClips(); Done("이름을 바꿨습니다."); }
                return Task.CompletedTask;
            });
            A("폴더에서 보기", "", c => { Process.Start("explorer.exe", "/select,\"" + c.Path + "\""); return Task.CompletedTask; });
            A("휴지통으로", "", c =>
            {
                if (I18n.Box(this, Path.GetFileName(c.Path) + "\n\n이 클립을 휴지통으로 옮길까요?", "Rewynd", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return Task.CompletedTask;
                try { ClipLibrary.Recycle(c.Path); }
                catch (Bin.NoBinException)
                {
                    if (I18n.Box(this, Path.GetFileName(c.Path) + "\n\n이 자리에는 휴지통이 없거나 파일이 휴지통보다 큽니다. 완전히 지울까요? 되돌릴 수 없습니다.", "Rewynd", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return Task.CompletedTask;
                    File.Delete(c.Path); _selClip = null; RefreshClips(); Done("완전히 지웠습니다."); return Task.CompletedTask;
                }
                _selClip = null; RefreshClips(); Done("휴지통으로 옮겼습니다.");
                return Task.CompletedTask;
            }, BtnKind.Danger);
            Span(act, _clipActions);
            // 줄바꿈 FlowLayoutPanel 은 폭이 정해지지 않으면 높이를 '버튼 하나씩 세로'로 잡아 카드가 길쭉해진다 → 본문 폭에 고정
            void FitActions() { int w = Math.Max(T.Dpi(200), act.Body.ClientSize.Width - T.Dpi(4)); _clipActions.MinimumSize = new Size(w, 0); _clipActions.MaximumSize = new Size(w, 0); }
            act.Body.SizeChanged += (s, e) => FitActions();
            FitActions();
            _clipProgress = new TProgress(420) { Visible = false, Margin = new Padding(0, T.Dpi(4), 0, T.Dpi(2)) };
            Span(act, _clipProgress);
            _clipOpStatus = L.Text("클립을 선택하세요.", true, 800);
            Span(act, _clipOpStatus);

            _clipGrid = new FlowLayoutPanel { AutoSize = true, WrapContents = true, BackColor = t.Window, Margin = Padding.Empty, Tag = "full" };
            _clipGrid.SizeChanged += (s, e) => { };
            f.Controls.Add(_clipGrid);
            RefreshClips();
        }

        IProgress<double> Prog(string what)
        {
            _clipProgress.Visible = true;
            _clipProgress.Value = 0;
            _clipOpStatus.ForeColor = T.Cur.SubText;
            _clipOpStatus.Text = what + "…";
            return new Progress<double>(v => { _clipProgress.Value = v; _clipOpStatus.Text = $"{what}… {v * 100:0}%"; });
        }

        void Done(string msg)
        {
            if (_clipOpStatus == null || _clipOpStatus.IsDisposed) return;
            _clipProgress.Visible = false;
            _clipOpStatus.ForeColor = T.Cur.Good;
            _clipOpStatus.Text = "✓ " + msg;
            RefreshClips();
        }

        /// <summary>책갈피 목록: 고르면 그 장면에서 편집 창을 연다</summary>
        void MarksMenu(ClipInfo c)
        {
            var menu = new ContextMenuStrip { Renderer = new TMenuRenderer(), ShowImageMargin = false };
            foreach (var m in RecMarks.For(_app.Settings, c.Path)) { double at = m.Jump; menu.Items.Add(ClipLibrary.Clock(m.T) + "   " + m.Label, null, (s, e) => OpenEditor(c.Path, at)); }
            menu.Show(Cursor.Position);
        }

        void AudioTrackMenu(ClipInfo c)
        {
            int n = ClipLibrary.AudioTrackCount(_app.Settings, c.Path);
            var menu = new ContextMenuStrip { Renderer = new TMenuRenderer(), ShowImageMargin = false };
            string[] names = { "전체 믹스", "시스템/게임", "마이크" };
            menu.Items.Add(new ToolStripMenuItem($"이 클립의 오디오 트랙: {n}개") { Enabled = false });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("소리 없이 내보내기 (음소거)", null, async (s, e) => { try { Done("저장됨: " + Path.GetFileName(await ClipLibrary.AudioTrack(_app.Settings, c.Path, -1, Prog("내보내는 중")))); } catch (Exception ex) { _clipOpStatus.Text = "실패: " + ex.Message; } });
            for (int i = 0; i < n; i++)
            {
                int idx = i;
                menu.Items.Add($"트랙 {i + 1}만 남기기" + (n == 3 ? " (" + names[i] + ")" : ""), null, async (s, e) =>
                {
                    try { Done("저장됨: " + Path.GetFileName(await ClipLibrary.AudioTrack(_app.Settings, c.Path, idx, Prog("내보내는 중")))); }
                    catch (Exception ex) { _clipOpStatus.Text = "실패: " + ex.Message; }
                });
            }
            menu.Show(Cursor.Position);
        }

        void RefreshClips()
        {
            if (_clipGrid == null || _clipGrid.IsDisposed) return;
            _allClips = ClipLibrary.Scan(_app.Settings);
            var games = _allClips.Select(c => c.Game).Where(g => !string.IsNullOrEmpty(g)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(g => g).ToList();
            string cur = _clipGame.SelectedIndex > 0 ? _clipGame.SelectedItem as string : null;
            var items = new List<object> { "모든 게임" };
            items.AddRange(games);
            _clipGame.SetItems(items, cur != null ? Math.Max(0, items.IndexOf(cur)) : 0);
            FillClipGrid(); LoadLine();
        }

        void FillClipGrid()
        {
            if (_clipGrid == null || _clipGrid.IsDisposed) return;
            string game = _clipGame.SelectedIndex > 0 ? _clipGame.SelectedItem as string : null;
            string q = _clipSearch.Text.Trim();
            var list = _allClips.Where(c => (game == null || string.Equals(c.Game, game, StringComparison.OrdinalIgnoreCase)) &&
                                            (_clipColor.SelectedIndex <= 0 || c.Color == _clipColor.SelectedIndex) && ClipNotes.Match(c, q)).ToList();
            _shownClips = list;
            _clipCount.Text = I18n.T($"{list.Count}개 · {list.Sum(c => c.Size) / 1073741824.0:0.00} GB") + "   " + I18n.T("이름 · 메모 · 색 이름 · 이벤트로 찾습니다.");
            _clipGrid.SuspendLayout();
            foreach (Control c in _clipGrid.Controls.Cast<Control>().ToList()) { _clipGrid.Controls.Remove(c); c.Dispose(); }
            int tileW = T.Dpi(230);
            foreach (var clip in list.Take(_clipShown))
            {
                // 보관함에서는 클릭=선택, 더블클릭=재생
                var c0 = clip;
                var tile = (Panel)ClipTile(clip, tileW, p => SelectTile(p, c0));
                _clipGrid.Controls.Add(tile);
                if (_selClip != null && _selClip.Path == clip.Path) SelectTile(tile, clip);
            }
            if (list.Count > _clipShown)
            {
                var more = new TButton($"더 보기 ({list.Count - _clipShown}개 남음)", BtnKind.Normal) { Margin = new Padding(0, T.Dpi(8), 0, T.Dpi(8)) };
                more.Click += (s, e) => { _clipShown += 48; FillClipGrid(); };
                _clipGrid.Controls.Add(more);
            }
            if (list.Count == 0) _clipGrid.Controls.Add(L.Text(_allClips.Count == 0 ? "아직 저장한 클립이 없습니다. 게임 중에 " + HotkeyWindow.HotkeyText((Keys)_app.Settings.HotkeyKeys) + " 를 눌러 보세요." : "조건에 맞는 클립이 없습니다.", true));
            _clipGrid.ResumeLayout(true);
        }

        /// <summary>개발용 화면 찍기: 책갈피가 있는 녹화를 고른다</summary>
        internal void DevPickMarked() { var t = _clipGrid?.Controls.OfType<Panel>().FirstOrDefault(p => p.Tag is ClipInfo c && c.Kills > 0); if (t != null) SelectTile(t, (ClipInfo)t.Tag); }

        void SelectTile(Panel tile, ClipInfo clip)
        {
            if (_selTile != null && !_selTile.IsDisposed) { _selTile.Padding = Padding.Empty; _selTile.Invalidate(); _selTile.Paint -= PaintSel; }
            _selTile = tile; _selClip = clip;
            tile.Paint += PaintSel;
            tile.Invalidate();
            if (_marksBtn != null && !_marksBtn.IsDisposed) _marksBtn.Visible = clip.Kills > 0;
            if (_clipOpStatus != null)
            {
                _clipOpStatus.ForeColor = T.Cur.SubText;
                _clipOpStatus.Text = $"{clip.Name}  ·  {(clip.Duration > 0 ? ClipLibrary.Clock(clip.Duration) + " · " : "")}{clip.Size / 1048576.0:0.0} MB  ·  {clip.Created:yyyy-MM-dd HH:mm:ss}" + (clip.Kills > 0 ? "  ·  " + I18n.T($"킬 책갈피 {clip.Kills}개") : "");
            }
        }

        void PaintSel(object sender, PaintEventArgs e)
        {
            var p = (Control)sender;
            int h = (p.Width) * 9 / 16;
            using (var path = Theme.RoundRect(new RectangleF(1.5f, 1.5f, p.Width - 3, h - 3), Math.Max(2, T.Cur.CardRadius / 1.5f)))
            using (var pen = new Pen(T.Cur.Accent, 3)) { Theme.HQ(e.Graphics); e.Graphics.DrawPath(pen, path); }
        }
    }

    // ═════════════════════════════════════════════════════════════
    //  다듬기 · GIF 대화 상자
    // ═════════════════════════════════════════════════════════════
    public sealed class TrimDialog : ThemedForm
    {
        readonly AppSettings _s;
        readonly string _path;
        readonly double _dur;
        readonly RangeBar _range;
        readonly PictureBox _a, _b;
        readonly Label _info, _status;
        readonly TProgress _prog;
        readonly Timer _debounce = new Timer { Interval = 250 };
        public string ResultPath;

        public TrimDialog(AppSettings s, string path)
        {
            _s = s; _path = path;
            var t = T.Cur;
            T.DpiScale = T.FormScale(this);
            Text = "다듬기 · GIF";
            Subtitle = Path.GetFileName(path);
            ShowMinMax = false;
            FormBorderStyle = FormBorderStyle.Sizable;
            ClientSize = new Size(T.Dpi(820), T.Dpi(520));
            MinimumSize = Size;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            _dur = Math.Max(0.1, ClipLibrary.ProbeDuration(s, path));

            var body = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(T.Dpi(20)), BackColor = t.Window, AutoScroll = true };
            Controls.Add(body);
            var pics = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Color.Transparent, Margin = Padding.Empty };
            _a = new PictureBox { Size = new Size(T.Dpi(380), T.Dpi(214)), SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.Black, Margin = new Padding(0, 0, T.Dpi(12), 0) };
            _b = new PictureBox { Size = new Size(T.Dpi(380), T.Dpi(214)), SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.Black };
            pics.Controls.Add(_a); pics.Controls.Add(_b);
            body.Controls.Add(pics);
            var lbl = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Color.Transparent, Margin = Padding.Empty };
            var la = L.Text("시작 프레임", true); la.Width = T.Dpi(392); la.AutoSize = false;
            lbl.Controls.Add(la); lbl.Controls.Add(L.Text("끝 프레임", true));
            body.Controls.Add(lbl);
            _range = new RangeBar(_dur) { Width = T.Dpi(772), Margin = new Padding(0, T.Dpi(8), 0, T.Dpi(4)) };
            _range.Changed += () => { UpdateInfo(); _debounce.Stop(); _debounce.Start(); };
            body.Controls.Add(_range);
            _info = L.Color_("", t.Accent, true);
            body.Controls.Add(_info);
            body.Controls.Add(L.Text("빠른 자르기: 재인코딩 없이 즉시 (키프레임 단위라 시작점이 최대 2초 앞당겨질 수 있음) · 정확히 자르기: 프레임 단위(재인코딩)", true, 780));

            var btns = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Color.Transparent, Margin = new Padding(0, T.Dpi(10), 0, 0) };
            var fast = new TButton("빠른 자르기", BtnKind.Primary, "");
            var exact = new TButton("정확히 자르기", BtnKind.Normal, "");
            var gif = new TButton("GIF 만들기", BtnKind.Normal, "");
            var cancel = new TButton("닫기", BtnKind.Normal);
            fast.Click += async (s2, e) => await Run(p => ClipLibrary.Trim(_s, _path, _range.Start, _range.End, false, p));
            exact.Click += async (s2, e) => await Run(p => ClipLibrary.Trim(_s, _path, _range.Start, _range.End, true, p));
            gif.Click += async (s2, e) =>
            {
                if (_range.End - _range.Start > 20) { _status.Text = "GIF는 20초 이하로 골라 주세요."; return; }
                await Run(p => ClipLibrary.Gif(_s, _path, _range.Start, _range.End - _range.Start, 480, 15, p));
            };
            cancel.Click += (s2, e) => { DialogResult = ResultPath != null ? DialogResult.OK : DialogResult.Cancel; Close(); };
            btns.Controls.AddRange(new Control[] { fast, exact, gif, cancel });
            body.Controls.Add(btns);
            _prog = new TProgress(772) { Visible = false, Margin = new Padding(0, T.Dpi(10), 0, 0) };
            body.Controls.Add(_prog);
            _status = L.Text("", true, 780);
            body.Controls.Add(_status);

            _debounce.Tick += (s2, e) => { _debounce.Stop(); LoadFrames(); };
            Shown += (s2, e) => { UpdateInfo(); LoadFrames(); };
            FormClosed += (s2, e) => { _debounce.Dispose(); _a.Image?.Dispose(); _b.Image?.Dispose(); };
        }

        void UpdateInfo() => _info.Text = $"{Fmt(_range.Start)} → {Fmt(_range.End)}   (길이 {_range.End - _range.Start:0.0}초 / 전체 {_dur:0.0}초)";
        static string Fmt(double s) => TimeSpan.FromSeconds(s).ToString(@"m\:ss\.f");

        async void LoadFrames()
        {
            double a = _range.Start, b = Math.Max(0, _range.End - 0.1);
            var ra = await Task.Run(() => ClipLibrary.FrameAt(_s, _path, a));
            var rb = await Task.Run(() => ClipLibrary.FrameAt(_s, _path, b));
            if (IsDisposed) return;
            SetImg(_a, ra); SetImg(_b, rb);
        }

        static void SetImg(PictureBox pb, string file)
        {
            if (file == null) return;
            try
            {
                Image img;
                using (var fs = File.OpenRead(file)) img = Image.FromStream(fs);
                var old = pb.Image; pb.Image = img; old?.Dispose();
            }
            catch { }
        }

        async Task Run(Func<IProgress<double>, Task<string>> op)
        {
            _prog.Visible = true; _prog.Value = 0;
            _status.ForeColor = T.Cur.SubText;
            _status.Text = "처리 중…";
            try
            {
                ResultPath = await op(new Progress<double>(v => _prog.Value = v));
                _status.ForeColor = T.Cur.Good;
                _status.Text = "✓ 저장됨: " + ResultPath;
            }
            catch (Exception ex) { _status.ForeColor = T.Cur.Danger; _status.Text = "실패: " + ex.Message; }
            finally { _prog.Visible = false; }
        }

        /// <summary>시작/끝 손잡이가 있는 구간 막대</summary>
        sealed class RangeBar : Control
        {
            readonly double _dur;
            public double Start, End;
            int _drag = -1;
            public event Action Changed;

            public RangeBar(double dur)
            {
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
                _dur = dur; Start = 0; End = dur;
                Height = T.Dpi(44);
                Cursor = Cursors.SizeWE;
            }

            float X(double s) => T.Dpi(10) + (float)(s / _dur) * (Width - T.Dpi(20));
            double S(int x) => Math.Max(0, Math.Min(_dur, (x - T.Dpi(10)) / (double)(Width - T.Dpi(20)) * _dur));

            protected override void OnMouseDown(MouseEventArgs e)
            {
                float xs = X(Start), xe = X(End);
                _drag = Math.Abs(e.X - xs) <= Math.Abs(e.X - xe) ? 0 : 1;
                OnMouseMove(e);
            }
            protected override void OnMouseMove(MouseEventArgs e)
            {
                if (_drag < 0 || e.Button != MouseButtons.Left) return;
                double v = Math.Round(S(e.X), 1);
                if (_drag == 0) Start = Math.Min(v, End - 0.5); else End = Math.Max(v, Start + 0.5);
                Start = Math.Max(0, Start); End = Math.Min(_dur, End);
                Invalidate(); Changed?.Invoke();
            }
            protected override void OnMouseUp(MouseEventArgs e) { _drag = -1; }

            protected override void OnPaint(PaintEventArgs e)
            {
                var t = T.Cur; var g = e.Graphics; Theme.HQ(g);
                using (var b = new SolidBrush(T.BackOf(Parent))) g.FillRectangle(b, ClientRectangle);
                float y = Height / 2f;
                var track = new RectangleF(T.Dpi(10), y - T.Dpi(10), Width - T.Dpi(20), T.Dpi(20));
                using (var p = Theme.RoundRect(track, 4)) using (var b = new SolidBrush(t.Dark ? t.Surface2 : Theme.Mix(t.InputBorder, t.Window, 0.5f))) g.FillPath(b, p);
                var sel = new RectangleF(X(Start), track.Y, X(End) - X(Start), track.Height);
                using (var p = Theme.RoundRect(sel, 4)) using (var b = new SolidBrush(Color.FromArgb(150, t.Accent))) g.FillPath(b, p);
                foreach (var x in new[] { X(Start), X(End) })
                {
                    var h = new RectangleF(x - T.Dpi(5), track.Y - T.Dpi(6), T.Dpi(10), track.Height + T.Dpi(12));
                    using (var p = Theme.RoundRect(h, 3)) { using (var b = new SolidBrush(t.Accent)) g.FillPath(b, p); using (var pen = new Pen(Color.White, 1.5f)) g.DrawPath(pen, p); }
                }
                for (int i = 0; i <= 10; i++)
                {
                    float x = track.X + track.Width * i / 10f;
                    using (var pen = new Pen(Color.FromArgb(80, t.Text))) g.DrawLine(pen, x, track.Bottom + T.Dpi(4), x, track.Bottom + T.Dpi(8));
                }
            }
        }
    }

    /// <summary>한 줄 입력 대화 상자 (테마 적용)</summary>
    public sealed class Prompt : ThemedForm
    {
        readonly TInput _input;

        Prompt(string title, string label, string value)
        {
            T.DpiScale = T.FormScale(this);
            Text = title;
            ShowMinMax = false;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            ClientSize = new Size(T.Dpi(460), T.Dpi(190));
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            var body = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, Padding = new Padding(T.Dpi(20)), BackColor = T.Cur.Window };
            body.Controls.Add(L.Text(label));
            _input = new TInput(400) { Text = value };
            _input.Box.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { DialogResult = DialogResult.OK; Close(); } };
            body.Controls.Add(_input);
            var ok = new TButton("확인", BtnKind.Primary) { Margin = new Padding(0, T.Dpi(14), T.Dpi(6), 0) };
            ok.Click += (s, e) => { DialogResult = DialogResult.OK; Close(); };
            var cancel = new TButton("취소", BtnKind.Normal) { Margin = new Padding(0, T.Dpi(14), 0, 0) };
            cancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };
            body.Controls.Add(L.Row(ok, cancel));
            Controls.Add(body);
            Shown += (s, e) => { _input.Box.Focus(); _input.Box.SelectAll(); };
        }

        public static string Show(IWin32Window owner, string title, string label, string value)
        {
            using (var p = new Prompt(title, label, value))
                return p.ShowDialog(owner) == DialogResult.OK ? p._input.Text : null;
        }
    }
}
