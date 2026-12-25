using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ReplayLite.UI
{
    /// <summary>
    /// 빠른 공유: 컷 편집 (여러 구간 남기기 / 빼기 · 화면 일부만 자르기 · 소리 있는 미리 보기) →
    /// 디스코드 · 카톡 · 유튜브(쇼츠) · 인스타 릴스 · 틱톡 · X · GIF · 파일로 바로 보내기.
    /// 미리 보기는 Windows Media Player 컨트롤 (없거나 코덱이 없으면 멈춘 프레임으로).
    /// </summary>
    public sealed class ClipEditor : ThemedForm
    {
        sealed class Seg { public double A, B; public bool Keep = true; public Seg Copy() => new Seg { A = A, B = B, Keep = Keep }; }

        readonly AppSettings _s;
        readonly string _path;
        readonly double _dur;
        readonly Size _src;
        readonly double _srcFps;
        List<Seg> _segs;
        readonly Stack<List<Seg>> _undo = new Stack<List<Seg>>();
        readonly Stack<Rectangle> _undoCrop = new Stack<Rectangle>();
        int _sel = -1;
        Rectangle _crop = Rectangle.Empty;
        double _pos;

        // 미리 보기
        readonly Panel _view;
        WmpHost _wmp;
        object _ocx;
        readonly PictureBox _still;
        readonly CropView _cropView;
        bool _cropMode, _wmpFailed;
        readonly System.Windows.Forms.Timer _tick = new System.Windows.Forms.Timer { Interval = 40 };

        // 아래
        readonly TimelineBar _tl;
        readonly TButton _play, _cropBtn;
        readonly Label _time, _info, _status;
        readonly FlowLayoutPanel _targets, _after;
        readonly TProgress _prog;
        readonly TButton _make;
        ShareTarget _target;
        CancellationTokenSource _cts;
        string _result;
        TCombo _ratio;

        // 소리 믹서 (오른쪽)
        readonly Panel _mixPanel;
        readonly FlowLayoutPanel _mixRows;
        EditTracks.Source _stems;
        StemPlayer _snd;
        TSlider[] _vol; TCheck[] _mute; TProgress[] _meter;
        public string ResultPath => _result;

        readonly List<RecMark> _marks;
        double _openAt;
        Label _markText;
        // 하던 편집 기억: 바뀌고 0.7초 뒤와 닫을 때
        EditMemory.State _kept; readonly System.Windows.Forms.Timer _remember = new System.Windows.Forms.Timer { Interval = 700 };
        void Remember()
        {
            var s = new EditMemory.State { Segs = _segs.Select(x => (x.A, x.B, x.Keep)).ToList(), Crop = _crop, Vol = _vol?.Select(x => x.Value).ToArray() ?? _kept?.Vol, Mute = _mute?.Select(x => x.Checked).ToArray() ?? _kept?.Mute };
            EditMemory.Set(_path, s);
        }

        public ClipEditor(AppSettings s, string path, double at = 0)
        {
            _s = s; _path = path; _openAt = at;
            _marks = RecMarks.For(s, path);
            var t = T.Cur;
            T.DpiScale = T.FormScale(this);
            Text = "빠른 공유 · 편집";
            Subtitle = Path.GetFileName(path);
            FormBorderStyle = FormBorderStyle.Sizable;
            ClientSize = new Size(T.Dpi(1180), T.Dpi(820));
            MinimumSize = new Size(T.Dpi(900), T.Dpi(680));
            StartPosition = FormStartPosition.CenterParent;
            KeyPreview = true;
            _dur = Math.Max(0.2, ClipLibrary.ProbeDuration(s, path));
            _src = QuickShare.ProbeSize(s, path, out _srcFps);
            _segs = new List<Seg> { new Seg { A = 0, B = _dur } };
            _kept = EditMemory.Get(path, _dur);
            if (_kept != null) { PushUndo(); _segs = _kept.Segs.Select(x => new Seg { A = x.a, B = x.b, Keep = x.keep }).ToList(); _segs[_segs.Count - 1].B = _dur; var full = new Rectangle(Point.Empty, _src); if (full.Contains(_kept.Crop)) _crop = _kept.Crop; }
            _remember.Tick += (o, e) => { _remember.Stop(); Remember(); };

            // ── 아래: 재생 막대 · 타임라인 · 보내기 ──
            var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(T.Dpi(16), T.Dpi(8), T.Dpi(16), T.Dpi(12)), BackColor = t.Window };
            var tr = L.Row();
            _play = Btn("재생", "", BtnKind.Primary, TogglePlay);
            tr.Controls.Add(_play);
            tr.Controls.Add(Btn("", "", BtnKind.Normal, () => Seek(_pos - 1)));
            tr.Controls.Add(Btn("", "", BtnKind.Normal, () => Seek(_pos + 1)));
            _time = L.Color_("", t.Accent, true); _time.Margin = new Padding(T.Dpi(6), T.Dpi(8), T.Dpi(14), 0);
            tr.Controls.Add(_time);
            tr.Controls.Add(Btn("여기서 자르기 (S)", "", BtnKind.Normal, Split));
            tr.Controls.Add(Btn("구간 빼기 · 넣기 (Del)", "", BtnKind.Normal, ToggleSel));
            tr.Controls.Add(Btn("여기부터 (I)", "", BtnKind.Normal, () => InOut(true)));
            tr.Controls.Add(Btn("여기까지 (O)", "", BtnKind.Normal, () => InOut(false)));
            tr.Controls.Add(Btn("되돌리기", "", BtnKind.Ghost, Undo));
            bottom.Controls.Add(tr);

            if (s.LabQuietCut) bottom.Controls.Add(L.Row(Btn("🧪 조용한 곳 빼기", null, BtnKind.Normal, () => { var _ = CutQuiet(); })));
            if (_marks.Count > 0)
            {
                var mr = L.Row();
                mr.Controls.Add(Btn("이전 킬 (,)", "\uE892", BtnKind.Normal, () => JumpMark(false)));
                mr.Controls.Add(Btn("다음 킬 (.)", "\uE893", BtnKind.Normal, () => JumpMark(true)));
                mr.Controls.Add(Btn("킬 장면만 남기기", "\uE8A4", BtnKind.Normal, KeepMarks));
                _markText = L.Color_("", t.SubText, false); _markText.Margin = new Padding(T.Dpi(6), T.Dpi(8), 0, 0);
                mr.Controls.Add(_markText);
                bottom.Controls.Add(mr);
            }

            _tl = new TimelineBar(this) { Height = T.Dpi(86), Margin = new Padding(0, T.Dpi(8), 0, T.Dpi(4)) };
            bottom.Controls.Add(_tl);
            bottom.Controls.Add(L.Text("타임라인을 눌러 이동 · 구간을 눌러 고르기 · 두 번 누르면 빼기/넣기. 빠진 구간(어두운 칸)은 미리 보기에서도 건너뜁니다.", true, 1100));
            bottom.Controls.Add(L.Text("단축키: Space 재생 · S 자르기 · Del 빼기 · ←→ 1초 (Shift 5초) · I/O 시작/끝 · Ctrl+Z 되돌리기", true, 1100));

            var cr = L.Row();
            _cropBtn = Btn("화면 자르기", "", BtnKind.Normal, ToggleCrop);
            cr.Controls.Add(_cropBtn);
            _ratio = new TCombo(200);
            foreach (var r in new object[] { "자유 비율", "16:9 (가로)", "9:16 (세로 · 쇼츠)", "1:1 (정사각)", "4:5 (인스타 피드)" }) _ratio.Items.Add(r);
            _ratio.SelectedIndex = 0;
            _ratio.SelectedIndexChanged += (o, e) => { _cropView.Ratio = RatioOf(_ratio.SelectedIndex); if (_cropMode) _cropView.FitRatio(); };
            cr.Controls.Add(_ratio);
            cr.Controls.Add(Btn("자르기 없애기", "", BtnKind.Ghost, () => { PushUndo(); _crop = Rectangle.Empty; _cropView.Crop = Rectangle.Empty; _cropView.Invalidate(); UpdateInfo(); }));
            bottom.Controls.Add(cr);

            var head = L.Text("보낼 곳", false); head.Font = t.Bold; head.Margin = new Padding(0, T.Dpi(10), 0, T.Dpi(4));
            bottom.Controls.Add(head);
            _targets = new FlowLayoutPanel { AutoSize = true, WrapContents = true, BackColor = Color.Transparent, Margin = Padding.Empty, MaximumSize = new Size(T.Dpi(1140), 0) };
            foreach (var tg in QuickShare.Targets(s))
            {
                var b = new TButton(tg.Name, BtnKind.Normal, tg.Icon) { Margin = new Padding(0, 0, T.Dpi(6), T.Dpi(6)), Tag = tg };
                b.Click += (o, e) => SelectTarget(tg);
                _targets.Controls.Add(b);
            }
            bottom.Controls.Add(_targets);
            var del = new TCheck("전송 후 삭제 (만든 파일을 1분 뒤 휴지통으로 · 원본 클립은 그대로)") { Checked = s.ShareDeleteAfter, Margin = new Padding(0, T.Dpi(2), 0, T.Dpi(6)) };
            del.CheckedChanged += (o, e) => { _s.ShareDeleteAfter = del.Checked; var live = RecMixer.Settings?.Invoke() ?? _s; live.ShareDeleteAfter = del.Checked; live.Save();   /* 창을 열어 둔 사이에 바뀐 설정을 옛 값으로 덮어쓰지 않게 */ if (del.Checked && _result != null && File.Exists(_result)) SentCleanup.Schedule(_result); };
            bottom.Controls.Add(del);
            _info = L.Text("", true, 1100);
            bottom.Controls.Add(_info);
            var mk = L.Row();
            _make = Btn("만들기", "", BtnKind.Primary, () => { var _ = Make(); });
            mk.Controls.Add(_make);
            _prog = new TProgress(420) { Visible = false, Margin = new Padding(T.Dpi(8), T.Dpi(12), 0, 0) };
            mk.Controls.Add(_prog);
            bottom.Controls.Add(mk);
            _status = L.Text("", true, 1100);
            bottom.Controls.Add(_status);
            _after = new FlowLayoutPanel { AutoSize = true, WrapContents = true, BackColor = Color.Transparent, Margin = new Padding(0, T.Dpi(4), 0, 0), MaximumSize = new Size(T.Dpi(1140), 0) };
            bottom.Controls.Add(_after);

            // ── 위: 미리 보기 ──
            _view = new Panel { Dock = DockStyle.Fill, BackColor = Color.Black };
            _still = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.Black, Visible = false };
            _cropView = new CropView { Dock = DockStyle.Fill, Visible = false, Source = _src };
            _cropView.Changed += () => { _crop = _cropView.Crop; UpdateInfo(); };
            _cropView.BeforeChange += PushUndoCropOnly;
            _view.Controls.Add(_cropView);
            _view.Controls.Add(_still);
            _mixPanel = new Panel { Dock = DockStyle.Right, Width = T.Dpi(300), BackColor = t.Window, Padding = new Padding(T.Dpi(16), T.Dpi(10), T.Dpi(12), T.Dpi(6)), AutoScroll = true };
            _mixRows = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Color.Transparent };
            _mixPanel.Controls.Add(_mixRows);
            MixMessage("소리를 읽는 중…");
            Controls.Add(_view);
            Controls.Add(_mixPanel);
            Controls.Add(bottom);
            _view.BringToFront();

            _tick.Tick += (o, e) => OnTick();
            Shown += (o, e) => { CreatePlayer(); SelectTarget(QuickShare.Targets(_s)[1]); UpdateAll(); if (_kept != null) { _cropView.Crop = _crop; _status.ForeColor = T.Cur.SubText; _status.Text = I18n.T("지난번에 하던 편집을 이어서 엽니다. 처음부터 하려면 되돌리기를 누르세요."); } _tl.LoadThumbs(); if (_openAt > 0) { _pos = Math.Min(_dur - 0.01, _openAt); if (_wmpFailed) Seek(_openAt); UpdateTime(); _tl.Invalidate(); } };
            FormClosing += (o, e) => { Remember(); _cts?.Cancel(); };
            FormClosed += (o, e) => { _remember.Dispose(); _tick.Dispose(); ClosePlayer(); _snd?.Dispose(); _still.Image?.Dispose(); _cropView.Image?.Dispose(); _tl.DisposeThumbs(); };
            Resize += (o, e) => { _tl.Width = Math.Max(T.Dpi(400), ClientSize.Width - T.Dpi(36)); };
        }

        TButton Btn(string text, string icon, BtnKind kind, Action a)
        {
            var b = new TButton(text, kind, icon) { Margin = new Padding(0, 0, T.Dpi(6), T.Dpi(4)) };
            b.Click += (o, e) => a();
            return b;
        }

        static double RatioOf(int i) => i == 1 ? 16 / 9.0 : i == 2 ? 9 / 16.0 : i == 3 ? 1 : i == 4 ? 4 / 5.0 : 0;

        // ═════════════ 미리 보기 (Windows Media Player) ═════════════
        sealed class WmpHost : AxHost
        {
            public WmpHost() : base("6bf52a52-394a-11d3-b153-00c04f79faa6") { }
            public object Ocx => GetOcx();
        }

        static object Get(object o, string n) => o.GetType().InvokeMember(n, BindingFlags.GetProperty, null, o, null);
        static void Set(object o, string n, object v) => o.GetType().InvokeMember(n, BindingFlags.SetProperty, null, o, new[] { v });
        static object Call(object o, string n) => o.GetType().InvokeMember(n, BindingFlags.InvokeMethod, null, o, null);

        void CreatePlayer()
        {
            try
            {
                _wmp = new WmpHost { Dock = DockStyle.Fill };
                ((System.ComponentModel.ISupportInitialize)_wmp).BeginInit();
                _view.Controls.Add(_wmp);
                ((System.ComponentModel.ISupportInitialize)_wmp).EndInit();
                _ocx = _wmp.Ocx;
                Set(_ocx, "uiMode", "none");
                Set(_ocx, "stretchToFit", true);
                Set(_ocx, "enableContextMenu", false);
                var st = Get(_ocx, "settings");
                Set(st, "autoStart", false);
                Set(st, "volume", 100);
                if (StemPlayer.DevDevice == "none") Set(st, "mute", true);   // 개발용 시험: 사용자에게 시험 소리가 들리지 않게
                _wmp.BringToFront();
                OpenPreviewMedia();
                Log.Write("빠른 공유: 미리 보기 열기 (Windows Media Player)");
            }
            catch (Exception ex)
            {
                Log.Write("빠른 공유: 미리 보기 플레이어 없음 → 멈춘 프레임 (" + ex.Message + ")");
                UseStill();
                OpenPreviewMedia();   // 화면은 못 틀어도 믹서는 쓸 수 있게
            }
            _tick.Start();
        }

        // Media Player 는 영상 안의 오디오 트랙을 전부 한꺼번에 재생하고, 음소거해도 셋째 트랙(내 마이크)은 계속 나온다 (1.10.0 까지 내 목소리가 두 번 들림, 실측)
        // → 트랙이 여럿이면(2채널 녹화) 소리를 뺀 사본(다시 압축 없이 복사)을 화면용으로 틀고, 소리는 StemPlayer 가 낸다. 트랙이 하나면 영상을 그대로 연다
        string _previewCopy;
        bool _urlSet;   // 사본을 만드는 동안은 '열 수 없음' 시간을 세지 않음
        async void OpenPreviewMedia()
        {
            EditTracks.Source src = null; string url = _path;
            try
            {
                await Task.Run(() =>
                {
                    src = EditTracks.Open(_s, _path); url = ClipLibrary.Seekable(_s, _path);
                    if (src == null || src.Plain || _ocx == null) return;
                    url = null;
                    string dir = Path.Combine(Path.GetTempPath(), "Rewynd-preview");
                    Directory.CreateDirectory(dir);
                    foreach (var old in Directory.GetFiles(dir)) try { if (File.GetLastWriteTimeUtc(old) < DateTime.UtcNow.AddHours(-12)) File.Delete(old); } catch { }
                    string dst = Path.Combine(dir, Guid.NewGuid().ToString("N") + Path.GetExtension(ClipLibrary.Seekable(_s, _path)));
                    Encoders.RunCapture(ReplayEngine.FindFfmpeg(_s), $"-hide_banner -loglevel error -y -i \"{ClipLibrary.Seekable(_s, _path)}\" -map 0:v:0 -an -c copy \"{dst}\"", 120000, out int code);
                    if (code == 0 && File.Exists(dst)) url = _previewCopy = dst; else try { File.Delete(dst); } catch { }
                });
            }
            catch (Exception ex) { Log.Write("빠른 공유: 미리 보기 준비 실패 " + ex.Message); }
            if (IsDisposed) { DeletePreviewCopy(); return; }
            LoadStems(src);
            if (_ocx == null) { DeletePreviewCopy(); return; }
            if (url == null) { Log.Write("빠른 공유: 화면용 사본을 만들지 못함 → 멈춘 프레임"); UseStill(); return; }
            _urlSet = true;
            try { Set(_ocx, "URL", url); } catch (Exception ex) { Log.Write("빠른 공유: 미리 보기 열기 실패 " + ex.Message); }
        }

        void DeletePreviewCopy()
        {
            var f = _previewCopy; _previewCopy = null;
            if (f == null) return;
            for (int i = 0; i < 5; i++) { try { File.Delete(f); return; } catch { System.Threading.Thread.Sleep(100); } }
        }

        // ═════════════ 소리 믹서 ═════════════
        static readonly string[] MixIcons = { "\uE720", "\uE7FC" };   // 마이크 · 게임

        void LoadStems(EditTracks.Source src)
        {
            if (src != null && !src.Plain)
            {
                _stems = src;
                _snd = new StemPlayer(ReplayEngine.FindFfmpeg(_s), src);
                _snd.Seek(_pos);
                if (Playing) _snd.Play();
            }
            if (src != null && src.Split) BuildMixer();
            else MixMessage(src == null ? "이 클립에는 소리가 없습니다." : "2채널 녹화로 저장한 영상에서만 쓸 수 있습니다. 설정 › 오디오에서 '2채널 녹화'를 켜면, 그 뒤에 저장하는 영상부터 내 마이크와 게임 소리를 따로 조절할 수 있습니다.", true);
        }

        void MixMessage(string text, bool off = false)
        {
            _mixRows.Controls.Clear();
            var h = L.Text("소리 믹서", off); h.Font = T.Cur.Bold; h.Margin = new Padding(0, T.Dpi(6), T.Dpi(10), 0);
            var head = L.Row(h); head.Margin = new Padding(0, 0, 0, T.Dpi(2)); head.WrapContents = false;
            if (_vol != null) head.Controls.Add(Btn("모두 100%로", "\uE7A7", BtnKind.Ghost, () => { for (int i = 0; i < _vol.Length; i++) { _mute[i].Checked = false; _vol[i].Value = 100; } }));
            _mixRows.Controls.Add(head);
            if (text != null) _mixRows.Controls.Add(L.Text(text, true, 262));
        }

        void BuildMixer()
        {
            var t = T.Cur; int n = _stems.Tracks.Length;
            _mixRows.SuspendLayout();
            _vol = new TSlider[n]; _mute = new TCheck[n]; _meter = new TProgress[n];
            MixMessage("재생하면서 움직이면 바로 들립니다. 원본은 그대로 두고 만드는 영상에만 적용됩니다.");
            for (int k = 0; k < n; k++)
            {
                int i = k; string code = _stems.Codes[k];
                int icon = code == EditTracks.Mic ? 0 : 1;
                var ic = new Label { Text = MixIcons[icon], Font = new Font("Segoe MDL2 Assets", t.Font.Size + 1), AutoSize = true, ForeColor = t.Accent, BackColor = Color.Transparent, Margin = new Padding(0, T.Dpi(5), T.Dpi(6), 0) };
                var name = new Label { Text = EditTracks.Label(code), Font = t.Bold, AutoSize = false, Size = new Size(T.Dpi(128), T.Dpi(24)), TextAlign = ContentAlignment.MiddleLeft, ForeColor = t.Text, BackColor = Color.Transparent, Margin = Padding.Empty };
                _mute[i] = new TCheck("음소거") { Margin = new Padding(T.Dpi(4), T.Dpi(1), 0, 0) };
                var head = L.Row(ic, name, _mute[i]); head.Margin = new Padding(0, T.Dpi(6), 0, 0); head.WrapContents = false;
                _vol[i] = new TSlider(0, 200, 262) { Value = 100, Margin = new Padding(0, T.Dpi(2), 0, 0) };
                _meter[i] = new TProgress(206) { BarColor = t.Good, Margin = new Padding(T.Dpi(6), T.Dpi(2), 0, T.Dpi(2)) };
                _vol[i].ValueChanged += (o, e) => { if (_mute[i].Checked && _vol[i].Value > 0) _mute[i].Checked = false; MixChanged(); };
                _mute[i].CheckedChanged += (o, e) => MixChanged();
                _mixRows.Controls.Add(head); _mixRows.Controls.Add(_vol[i]); _mixRows.Controls.Add(_meter[i]);
            }
            _mixRows.ResumeLayout();
            if (_kept?.Vol?.Length == n && _kept.Mute?.Length == n) for (int i = 0; i < n; i++) { _vol[i].Value = Math.Max(0, Math.Min(200, _kept.Vol[i])); _mute[i].Checked = _kept.Mute[i]; }
        }

        float GainOf(int i) => _mute[i].Checked ? 0f : _vol[i].Value / 100f;

        void MixChanged()
        {
            for (int i = 0; i < _vol.Length; i++) _snd.SetGain(i, GainOf(i));
            _remember.Stop(); _remember.Start();
        }

        /// <summary>내보낼 때 쓸 믹서 값. 아무것도 안 바꿨으면 null → 녹화된 전체 믹스를 그대로 씀</summary>
        AudioMix CurrentMix()
        {
            if (_stems == null || _vol == null) return null;
            var g = Enumerable.Range(0, _vol.Length).Select(GainOf).ToArray();
            return g.All(x => Math.Abs(x - 1) < 0.001f) ? null : new AudioMix { Source = _stems, Gains = g };
        }

        void UseStill()
        {
            _wmpFailed = true;
            try { if (_wmp != null) { _view.Controls.Remove(_wmp); _wmp.Dispose(); } } catch { }
            _wmp = null; _ocx = null;
            _still.Visible = true; _still.BringToFront();
            _play.Enabled = false;
            ShowStill();
        }

        void ClosePlayer()
        {
            try { if (_ocx != null) { Call(Get(_ocx, "controls"), "stop"); Set(_ocx, "URL", ""); } } catch { }
            try { _wmp?.Dispose(); } catch { }
            _ocx = null; _wmp = null;
            DeletePreviewCopy();
        }

        int PlayState() { try { return _ocx == null ? 0 : (int)Get(_ocx, "playState"); } catch { return 0; } }
        bool Playing => PlayState() == 3;

        double PlayerPos() { try { return (double)Get(Get(_ocx, "controls"), "currentPosition"); } catch { return _pos; } }

        int _loadChecks;
        void OnTick()
        {
            if (_ocx == null || _cropMode) return;
            // 열리지 않으면 (Media Player 없음 · 코덱 없음) 멈춘 프레임으로
            if (!_wmpFailed && _urlSet && _loadChecks < 100)
            {
                _loadChecks++;
                double d = 0; try { var m = Get(_ocx, "currentMedia"); if (m != null) d = (double)Get(m, "duration"); } catch { }
                int ps = PlayState();
                if (d > 0 || ps == 2 || ps == 3 || ps == 10) { _loadChecks = 100; if (_openAt > 0) { Seek(_openAt); _openAt = 0; } }
                else if (_loadChecks == 75) { Log.Write("빠른 공유: 미리 보기에서 이 영상을 열 수 없음 → 멈춘 프레임"); UseStill(); return; }
            }
            if (_meter != null) for (int i = 0; i < _meter.Length; i++) { double v = Math.Min(1, _snd.Peak(i)); if (Math.Abs(_meter[i].Value - v) > 0.004) _meter[i].Value = v; }
            if (!Playing) { _snd?.Pause(); return; }
            double p = PlayerPos();
            if (_snd != null) { _snd.Video(p); _snd.Play(); }
            // 빠진 구간은 건너뜀, 끝나면 멈춤
            var cur = _segs.FirstOrDefault(x => p >= x.A && p < x.B);
            if (cur != null && !cur.Keep)
            {
                var next = _segs.FirstOrDefault(x => x.Keep && x.A >= cur.B);
                if (next == null) { Pause(); SeekPlayer(_segs.Where(x => x.Keep).Select(x => x.A).DefaultIfEmpty(0).First()); return; }
                SeekPlayer(next.A); p = next.A;
            }
            _pos = p;
            UpdateTime(); _tl.Invalidate();
        }

        void SeekPlayer(double p)
        {
            try { Set(Get(_ocx, "controls"), "currentPosition", p); } catch { }
            _snd?.Seek(p);
        }

        void TogglePlay()
        {
            if (_ocx == null || _cropMode) return;
            try
            {
                var c = Get(_ocx, "controls");
                if (Playing) Pause();
                else
                {
                    // 빠진 구간이나 끝에서 누르면 다음 남긴 구간 처음부터
                    var cur = _segs.FirstOrDefault(x => _pos >= x.A && _pos < x.B);
                    if (cur == null || !cur.Keep || _pos >= _dur - 0.05)
                    {
                        var next = _segs.FirstOrDefault(x => x.Keep && x.B > _pos && cur != null && x.A >= cur.A) ?? _segs.FirstOrDefault(x => x.Keep);
                        if (next != null) { _pos = next.A; SeekPlayer(_pos); }
                    }
                    Call(c, "play");
                    _play.Text = I18n.En ? "Pause" : "일시정지"; _play.Icon = ""; _play.Invalidate();
                }
            }
            catch (Exception ex) { _status.Text = I18n.T("재생 실패: ") + ex.Message; }
        }

        void Pause()
        {
            try { if (_ocx != null) Call(Get(_ocx, "controls"), "pause"); } catch { }
            _snd?.Pause();
            _play.Text = "재생"; _play.Icon = ""; _play.Invalidate();
        }

        public void Seek(double p)
        {
            _pos = Math.Max(0, Math.Min(_dur - 0.01, p));
            if (_ocx != null) SeekPlayer(_pos);
            if (_wmpFailed) ShowStill();
            if (_cropMode) LoadCropFrame();
            UpdateTime(); _tl.Invalidate();
        }

        int _stillReq;
        async void ShowStill()
        {
            int req = ++_stillReq;
            double at = Math.Round(_pos, 1);
            var f = await Task.Run(() => ClipLibrary.FrameAt(_s, _path, at, 960));
            if (IsDisposed || req != _stillReq || f == null) return;
            SetImage(_still, f);
        }

        static void SetImage(PictureBox pb, string file)
        {
            try { Image img; using (var fs = File.OpenRead(file)) img = Image.FromStream(fs); var old = pb.Image; pb.Image = img; old?.Dispose(); } catch { }
        }

        // ═════════════ 화면 자르기 ═════════════
        void ToggleCrop()
        {
            _cropMode = !_cropMode;
            if (_cropMode)
            {
                Pause();
                _cropView.Ratio = RatioOf(_ratio.SelectedIndex);
                _cropView.Crop = _crop;
                _cropView.Visible = true; _cropView.BringToFront();
                if (_crop.IsEmpty && _ratio.SelectedIndex > 0) _cropView.FitRatio();
                LoadCropFrame();
                _cropBtn.Text = "자르기 끝 (미리 보기로)"; _cropBtn.Kind = BtnKind.Primary;
                _status.Text = I18n.T("사각형 안을 끌어 옮기고, 모서리 · 변을 끌어 크기를 바꾸세요. 밖을 끌면 새로 그립니다.");
            }
            else
            {
                _cropView.Visible = false;
                (_wmpFailed ? (Control)_still : _wmp)?.BringToFront();
                _cropBtn.Text = "화면 자르기"; _cropBtn.Kind = BtnKind.Normal;
                _status.Text = "";
            }
            _cropBtn.Fit(); _cropBtn.Invalidate();
            UpdateInfo();
        }

        int _cropReq;
        async void LoadCropFrame()
        {
            int req = ++_cropReq;
            double at = Math.Round(_pos, 1);
            var f = await Task.Run(() => ClipLibrary.FrameAt(_s, _path, at, 1280));
            if (IsDisposed || req != _cropReq || f == null) return;
            try { Image img; using (var fs = File.OpenRead(f)) img = Image.FromStream(fs); var old = _cropView.Image; _cropView.Image = img; old?.Dispose(); _cropView.Invalidate(); } catch { }
        }

        // ═════════════ 구간 편집 ═════════════
        void PushUndo() { _undo.Push(_segs.Select(x => x.Copy()).ToList()); _undoCrop.Push(_crop); }
        void PushUndoCropOnly() => PushUndo();

        void Undo()
        {
            if (_undo.Count == 0) return;
            _segs = _undo.Pop(); _crop = _undoCrop.Pop();
            _cropView.Crop = _crop; _cropView.Invalidate();
            _sel = Math.Min(_sel, _segs.Count - 1);
            UpdateAll();
        }

        void Split()
        {
            int i = _segs.FindIndex(x => _pos > x.A + 0.05 && _pos < x.B - 0.05);
            if (i < 0) return;
            PushUndo();
            var s = _segs[i];
            _segs.Insert(i + 1, new Seg { A = _pos, B = s.B, Keep = s.Keep });
            s.B = _pos;
            _sel = i + 1;
            UpdateAll();
        }

        void ToggleSel()
        {
            int i = _sel >= 0 && _sel < _segs.Count ? _sel : _segs.FindIndex(x => _pos >= x.A && _pos < x.B);
            if (i < 0) return;
            if (_segs[i].Keep && _segs.Count(x => x.Keep) == 1) { _status.Text = I18n.T("남길 구간이 하나는 있어야 합니다."); return; }
            PushUndo();
            _segs[i].Keep = !_segs[i].Keep;
            Merge();
            UpdateAll();
        }

        /// <summary>시작(I) / 끝(O): 여기서 자르고 앞(뒤)을 모두 뺀다</summary>
        void InOut(bool start)
        {
            PushUndo();
            int i = _segs.FindIndex(x => _pos > x.A + 0.05 && _pos < x.B - 0.05);
            if (i >= 0) { var s = _segs[i]; _segs.Insert(i + 1, new Seg { A = _pos, B = s.B, Keep = s.Keep }); s.B = _pos; }
            foreach (var s in _segs) if (start ? s.B <= _pos + 0.001 : s.A >= _pos - 0.001) s.Keep = false;
            if (!_segs.Any(x => x.Keep)) { Undo(); _status.Text = I18n.T("남길 구간이 하나는 있어야 합니다."); return; }
            Merge();
            UpdateAll();
        }

        /// <summary>붙어 있는 같은 상태 구간 합치기</summary>
        void Merge()
        {
            for (int i = _segs.Count - 2; i >= 0; i--)
                if (_segs[i].Keep == _segs[i + 1].Keep && !_segs[i].Keep) { _segs[i].B = _segs[i + 1].B; _segs.RemoveAt(i + 1); if (_sel > i) _sel--; }
            if (_sel >= _segs.Count) _sel = _segs.Count - 1;
        }

        public void SelectAt(double t, bool toggle)
        {
            _sel = _segs.FindIndex(x => t >= x.A && t < x.B);
            if (toggle) ToggleSel();
            _tl.Invalidate();
        }

        // ═════════════ 🧪 조용한 곳 빼기 ═════════════
        bool _quietBusy;
        internal async Task CutQuiet()
        {
            if (_quietBusy) return; _quietBusy = true; _status.ForeColor = T.Cur.SubText; _status.Text = I18n.T("조용한 곳을 찾는 중…");
            string ff = ReplayEngine.FindFfmpeg(_s); var cuts = await Task.Run(() => { try { return QuietCut.Find(QuietCut.Levels(ff, _path)); } catch { return new List<(double a, double b)>(); } });
            if (IsDisposed) return; _quietBusy = false;
            var was = _segs.Select(x => (x.A, x.B, x.Keep)).ToList(); var now = QuietCut.Subtract(was, cuts); double cut = was.Where(x => x.Keep).Sum(x => x.B - x.A) - now.Where(x => x.keep).Sum(x => x.b - x.a);
            if (ReferenceEquals(now, was) || cut < 0.5) { _status.Text = I18n.T("뺄 만큼 조용한 곳이 없습니다."); return; }
            PushUndo(); _segs = now.Select(x => new Seg { A = x.a, B = x.b, Keep = x.keep }).ToList(); _sel = -1; Merge(); UpdateAll();
            _status.Text = I18n.T($"조용한 곳 {cut:0}초를 뺐습니다. 되돌리려면 Ctrl+Z 를 누르세요.");
        }

        // ═════════════ 킬 책갈피 ═════════════
        void JumpMark(bool next)
        {
            var m = next ? _marks.FirstOrDefault(x => x.Jump > _pos + 0.3) : _marks.LastOrDefault(x => x.Jump < _pos - 1.5);
            if (m != null) GoMark(m);
        }

        void GoMark(RecMark m) { _openAt = 0; Seek(m.Jump); _markText.Text = $"{_marks.IndexOf(m) + 1} / {_marks.Count}  ·  {ClipLibrary.Clock(m.T)}  ·  {m.Label}"; }

        /// <summary>책갈피 앞뒤(자동 클립의 이벤트 전 · 후 길이)만 남기고 모두 뺀다</summary>
        void KeepMarks()
        {
            PushUndo();
            _segs = KeepAround(_marks.Select(m => m.T), _s.ClipBeforeSec, _s.ClipAfterSec, _dur).Select(x => new Seg { A = x.a, B = x.b, Keep = x.keep }).ToList();
            _sel = -1;
            UpdateAll();
            var first = _segs.First(x => x.Keep); Seek(first.A);
            _status.ForeColor = T.Cur.SubText;
            _status.Text = I18n.T("킬 앞뒤만 남겼습니다. 되돌리려면 Ctrl+Z 를 누르세요.");
        }

        /// <summary>시점들의 앞뒤만 남긴 구간 (겹치면 하나로). 처음부터 끝까지 빈틈없이 이어진다</summary>
        internal static List<(double a, double b, bool keep)> KeepAround(IEnumerable<double> at, double before, double after, double dur)
        {
            var r = new List<(double a, double b, bool keep)>(); double end = 0;
            foreach (var t in at.Where(x => x < dur).OrderBy(x => x))
            {
                double a = Math.Max(0, t - before), b = Math.Min(dur, t + after);
                if (r.Count > 0 && a <= end + 0.5) { r[r.Count - 1] = (r[r.Count - 1].a, b, true); end = b; continue; }
                if (a > 0.5) r.Add((end, a, false)); else a = 0;
                r.Add((a, b, true)); end = b;
            }
            if (r.Count == 0) r.Add((0, dur, true));
            else if (dur - end > 0.5) r.Add((end, dur, false)); else r[r.Count - 1] = (r[r.Count - 1].a, dur, true);
            return r;
        }

        List<KeyValuePair<double, double>> Kept() => _segs.Where(x => x.Keep).Select(x => new KeyValuePair<double, double>(x.A, x.B)).ToList();

        // ═════════════ 보내기 ═════════════
        void SelectTarget(ShareTarget tg)
        {
            _target = tg;
            foreach (TButton b in _targets.Controls) { b.Kind = b.Tag == tg ? BtnKind.Primary : BtnKind.Normal; b.Invalidate(); }
            if (tg.Vertical && _crop.IsEmpty) _ratio.SelectedIndex = 2;
            UpdateInfo();
        }

        void UpdateAll() { UpdateTime(); UpdateInfo(); _tl.Invalidate(); }

        static string Fmt(double s) => TimeSpan.FromSeconds(Math.Max(0, s)).ToString(s >= 3600 ? @"h\:mm\:ss\.f" : @"m\:ss\.f");

        void UpdateTime() => _time.Text = $"{Fmt(_pos)} / {Fmt(_dur)}";

        void UpdateInfo()
        {
            _remember.Stop(); _remember.Start();
            if (_target == null) return;
            var spec = QuickShare.SpecFor(_target, Kept(), _crop, _src);
            var o = QuickShare.OutSize(spec, _src);
            int n = spec.Segments.Count;
            string res = o.Width > 0 ? $"{o.Width}×{o.Height}" : "";
            string txt = I18n.T(_target.Hint) + "\n"
                + I18n.T($"결과: {Fmt(spec.Duration)} ({n}구간) · {res} · 예상 약 {QuickShare.EstimateMB(spec, _src, _srcFps):0.#}MB")
                + (_crop.IsEmpty ? (_target.Vertical && !spec.Crop.IsEmpty ? " · " + I18n.T("가운데를 세로로 자름") : "") : " · " + I18n.T($"화면 자르기 {_crop.Width}×{_crop.Height}"));
            if (_target.MaxSeconds > 0 && spec.Duration > _target.MaxSeconds) txt += "\n" + I18n.T($"⚠ {_target.Name} 길이 한도 {_target.MaxSeconds}초를 넘습니다. 구간을 줄이세요.");
            _info.Text = txt;
            _info.ForeColor = _target.MaxSeconds > 0 && spec.Duration > _target.MaxSeconds ? T.Cur.Danger : T.Cur.SubText;
        }

        async Task Make()
        {
            if (_cts != null) { _cts.Cancel(); return; }   // 만드는 중에 다시 누르면 취소
            var tg = _target;
            var spec = QuickShare.SpecFor(tg, Kept(), _crop, _src);
            if (tg.MaxSeconds > 0 && spec.Duration > tg.MaxSeconds)
            {
                if (I18n.Box(this, I18n.T($"{tg.Name} 길이 한도({tg.MaxSeconds}초)를 넘습니다. 그래도 만들까요?"), "Rewynd", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            }
            spec.Mix = CurrentMix();
            Pause();
            _cts = new CancellationTokenSource();
            _make.Text = "취소"; _make.Kind = BtnKind.Danger; _make.Fit(); _make.Invalidate();
            _prog.Visible = true; _prog.Value = 0;
            _after.Controls.Clear();
            _status.ForeColor = T.Cur.SubText;
            _status.Text = I18n.T("만드는 중…");
            try
            {
                var prog = new Progress<double>(v => { _prog.Value = v; _status.Text = I18n.T($"만드는 중… {v * 100:0}%"); });
                _result = await QuickShare.Export(_s, _path, spec, prog, _cts.Token);
                double mb = new FileInfo(_result).Length / 1048576.0;
                _status.ForeColor = T.Cur.Good;
                string msg = I18n.T($"✓ 만들었습니다: {Path.GetFileName(_result)} ({mb:0.0}MB)");
                if (tg.Paste)
                {
                    try { Share.CopyFileToClipboard(_result); msg += "\n" + I18n.T("클립보드에 넣었습니다. 채팅창에 붙여넣기(Ctrl+V) 하세요."); }
                    catch (IOException ex) { msg += "\n" + ex.Message; }
                }
                else if (tg.Url != null) msg += "\n" + I18n.T("업로드 페이지를 열고, 탐색기에 골라 둔 파일을 끌어다 놓으세요.");
                if (_s.ShareDeleteAfter)
                {
                    SentCleanup.Schedule(_result);
                    msg += "\n" + I18n.T($"전송 후 삭제: {SentCleanup.DelaySeconds}초 뒤 이 파일을 휴지통으로 옮깁니다.");
                }
                _status.Text = msg;
                ShowAfter(tg);
            }
            catch (OperationCanceledException) { _status.ForeColor = T.Cur.SubText; _status.Text = I18n.T("취소했습니다."); }
            catch (Exception ex) { _status.ForeColor = T.Cur.Danger; _status.Text = I18n.T("실패: ") + ex.Message; }
            finally
            {
                _cts = null;
                _prog.Visible = false;
                _make.Text = "만들기"; _make.Kind = BtnKind.Primary; _make.Fit(); _make.Invalidate();
            }
        }

        void ShowAfter(ShareTarget tg)
        {
            _after.Controls.Clear();
            string r = _result;
            if (tg.Url != null)
            {
                string label = tg.Discord ? "디스코드 열기" : I18n.T($"{tg.Name} 업로드 페이지 열기");
                _after.Controls.Add(Btn(label, "", BtnKind.Primary, () => { QuickShare.OpenUrl(tg.Url); QuickShare.RevealInExplorer(r); }));
            }
            if (tg.Discord && !string.IsNullOrWhiteSpace(_s.DiscordWebhook))
                _after.Controls.Add(Btn("웹훅으로 바로 보내기", "", BtnKind.Normal, async () =>
                {
                    try { _prog.Visible = true; _status.Text = await Share.ToDiscord(_s, r, new Progress<double>(v => _prog.Value = v)); }
                    catch (Exception ex) { _status.ForeColor = T.Cur.Danger; _status.Text = I18n.T("실패: ") + ex.Message; }
                    finally { _prog.Visible = false; }
                }));
            _after.Controls.Add(Btn("클립보드에 복사", "", BtnKind.Normal, () => { try { Share.CopyFileToClipboard(r); _status.Text = I18n.T("클립보드에 넣었습니다. 채팅창에 붙여넣기(Ctrl+V) 하세요."); } catch (IOException ex) { _status.Text = ex.Message; } }));
            _after.Controls.Add(Btn("폴더에서 보기", "", BtnKind.Normal, () => QuickShare.RevealInExplorer(r)));
            _after.Controls.Add(Btn("만든 영상 재생", "", BtnKind.Ghost, () => QuickShare.OpenUrl(r)));
        }

        // ═════════════ 개발용 시험 (DevShots "editor") ═════════════
        internal async Task DevScript(Func<string, Task> shot, string targetId)
        {
            Log.Write($"편집 시험: 미리 보기 {(_wmpFailed ? "멈춘 프레임" : "Media Player")} · 길이 {_dur:0.0}초 · 원본 {_src.Width}×{_src.Height}");
            // RENOW_EDITOR_LISTEN = 초: 그만큼 그대로 재생만 (나온 소리를 원본과 비교하는 시험용)
            if (int.TryParse(Environment.GetEnvironmentVariable("RENOW_EDITOR_LISTEN"), out int listen))
            {
                Seek(_dur / 2); TogglePlay();
                var e2 = new List<double>(); for (int i = 0; i < listen * 4; i++) { await Task.Delay(250); if (_snd != null) e2.Add(_snd.LastErrorMs); }
                Log.Write("편집 시험: 듣기 끝 · 위치 " + PlayerPos().ToString("0.00") + " · 어긋남(ms) " + string.Join(" ", e2.Select(x => x.ToString("0"))));
                return;
            }
            // 재생 → 0.8초 뒤 위치가 움직였나
            double p0 = _pos;
            TogglePlay(); await Task.Delay(1500);
            Log.Write($"편집 시험: 재생 상태 {PlayState()} · 위치 {p0:0.00} → {PlayerPos():0.00}");
            // 믹서: 첫 소리 25%, 마지막 소리 끔 → 4초 재생하며 화면과 소리의 어긋남 기록
            if (_vol != null)
            {
                var err = new List<double>();
                for (int i = 0; i < 20; i++) { await Task.Delay(150); err.Add(_snd.LastErrorMs); if (i == 6) { _vol[0].Value = 25; if (_mute.Length > 1) _mute[_mute.Length - 1].Checked = true; } if (i == 12) await shot("1mix"); }
                Seek(_dur / 2); if (!Playing) TogglePlay();
                for (int i = 0; i < 14; i++) { await Task.Delay(150); err.Add(_snd.LastErrorMs); }
                Log.Write("편집 시험: 믹서 " + string.Join(", ", _stems.Codes.Select((c, i) => c + "=" + GainOf(i))) + " · 소리 어긋남(ms) " + string.Join(" ", err.Select(x => x.ToString("0"))));
            }
            Pause();
            if (_marks.Count > 0)
            {
                Seek(0); JumpMark(true); double p1 = _pos; JumpMark(true); await Task.Delay(300);
                Log.Write($"편집 시험: 책갈피 {_marks.Count}개 · 이동 {p1:0.0} → {_pos:0.0} (재생기 {PlayerPos():0.0}) · {_markText.Text}");
                await shot("1marks");
                KeepMarks(); await shot("1keep"); Log.Write("편집 시험: 킬만 " + string.Join(" ", _segs.Select(x => $"[{x.A:0.0}-{x.B:0.0}{(x.Keep ? "" : " 뺌")}]"))); Undo();
            }
            if (_s.LabQuietCut) { await CutQuiet(); await shot("1quiet"); Log.Write("편집 시험: 조용한 곳 " + _status.Text + " " + string.Join(" ", _segs.Select(x => $"[{x.A:0.0}-{x.B:0.0}{(x.Keep ? "" : " 뺌")}]"))); Undo(); Log.Write("편집 시험: 되돌림 " + _segs.Count); }
            // 1/3 지점에서 자르고, 2/3 지점에서 자르고, 가운데 구간 빼기
            Seek(_dur / 3); Split(); Seek(_dur * 2 / 3); Split();
            _sel = 1; ToggleSel();
            Log.Write("편집 시험: 구간 " + string.Join(" ", _segs.Select(x => $"[{x.A:0.0}-{x.B:0.0}{(x.Keep ? "" : " 뺌")}]")));
            await shot("2cut");
            // 화면 자르기 9:16
            _ratio.SelectedIndex = 2;
            ToggleCrop(); await Task.Delay(2500);
            await shot("3crop");
            ToggleCrop();
            var tg = QuickShare.Targets(_s).FirstOrDefault(x => x.Id == targetId) ?? QuickShare.Targets(_s)[1];
            SelectTarget(tg);
            await shot("4target");
            await Make();
            Log.Write($"편집 시험: 결과 {_result ?? "(없음)"} · {_status.Text.Replace("\n", " / ")}");
            await shot("5done");
        }

        // ═════════════ 단축키 ═════════════
        protected override bool ProcessCmdKey(ref Message msg, Keys k)
        {
            if (ActiveControl is TextBoxBase) return base.ProcessCmdKey(ref msg, k);
            double step = (k & Keys.Shift) != 0 ? 5 : 1;
            switch (k & ~Keys.Shift)
            {
                case Keys.Space: TogglePlay(); return true;
                case Keys.S: Split(); return true;
                case Keys.Delete: ToggleSel(); return true;
                case Keys.Left: Seek(_pos - step); return true;
                case Keys.Right: Seek(_pos + step); return true;
                case Keys.I: InOut(true); return true;
                case Keys.O: InOut(false); return true;
                case Keys.Oemcomma: if (_marks.Count > 0) JumpMark(false); return true;
                case Keys.OemPeriod: if (_marks.Count > 0) JumpMark(true); return true;
                case Keys.Control | Keys.Z: Undo(); return true;
            }
            return base.ProcessCmdKey(ref msg, k);
        }

        // ═════════════ 타임라인 ═════════════
        sealed class TimelineBar : Control
        {
            readonly ClipEditor _e;
            Image[] _thumbs = new Image[0];
            bool _drag;

            public TimelineBar(ClipEditor e)
            {
                _e = e;
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
                Width = T.Dpi(1140);
                Cursor = Cursors.Hand;
            }

            float Pad => T.Dpi(8);
            float X(double s) => Pad + (float)(s / _e._dur) * (Width - 2 * Pad);
            double S(int x) => Math.Max(0, Math.Min(_e._dur, (x - Pad) / (Width - 2 * Pad) * _e._dur));

            public async void LoadThumbs()
            {
                int n = Math.Max(6, Math.Min(16, Width / T.Dpi(110)));
                var list = new Image[n];
                for (int i = 0; i < n; i++)
                {
                    double at = Math.Round(_e._dur * (i + 0.5) / n, 1);
                    var f = await Task.Run(() => ClipLibrary.FrameAt(_e._s, _e._path, at, 200));
                    if (IsDisposed) return;
                    if (f != null) try { using (var fs = File.OpenRead(f)) list[i] = Image.FromStream(fs); } catch { }
                    _thumbs = list.ToArray();
                    Invalidate();
                }
            }

            public void DisposeThumbs() { foreach (var t in _thumbs) t?.Dispose(); }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                if (e.Button != MouseButtons.Left) return;
                var m = MarkAt(e.Location);
                if (m != null) { _e.GoMark(m); return; }
                _drag = true;
                double s = S(e.X);
                _e.SelectAt(s, e.Clicks >= 2);
                _e.Seek(s);
            }
            /// <summary>누른 자리의 책갈피 (위쪽 표식 부분만 · 가장 가까운 것)</summary>
            RecMark MarkAt(Point p) => p.Y > T.Dpi(20) ? null : _e._marks.Where(m => Math.Abs(X(m.T) - p.X) <= T.Dpi(7)).OrderBy(m => Math.Abs(X(m.T) - p.X)).FirstOrDefault();
            readonly ToolTip _tip = new ToolTip(); RecMark _hover;
            protected override void OnMouseMove(MouseEventArgs e)
            {
                if (_drag && e.Button == MouseButtons.Left) { _e.Seek(S(e.X)); return; }
                var m = MarkAt(e.Location); if (m == _hover) return;
                _hover = m; if (m == null) _tip.Hide(this); else _tip.Show(ClipLibrary.Clock(m.T) + "  " + m.Label, this, (int)X(m.T) + T.Dpi(8), T.Dpi(22));
            }
            protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (_hover != null) { _hover = null; _tip.Hide(this); } }
            protected override void Dispose(bool d) { if (d) _tip.Dispose(); base.Dispose(d); }
            protected override void OnMouseUp(MouseEventArgs e) { _drag = false; }

            protected override void OnPaint(PaintEventArgs e)
            {
                var t = T.Cur; var g = e.Graphics; Theme.HQ(g);
                using (var b = new SolidBrush(T.BackOf(Parent))) g.FillRectangle(b, ClientRectangle);
                var track = new RectangleF(Pad, T.Dpi(6), Width - 2 * Pad, Height - T.Dpi(26));
                // 썸네일 띠
                using (var bg = new SolidBrush(Color.FromArgb(24, 24, 28))) g.FillRectangle(bg, track);
                if (_thumbs.Length > 0)
                {
                    float w = track.Width / _thumbs.Length;
                    for (int i = 0; i < _thumbs.Length; i++)
                    {
                        var img = _thumbs[i]; if (img == null) continue;
                        var dst = new RectangleF(track.X + i * w, track.Y, w, track.Height);
                        float sw = img.Width, sh = img.Width * dst.Height / dst.Width;
                        if (sh > img.Height) { sh = img.Height; sw = img.Height * dst.Width / dst.Height; }
                        g.DrawImage(img, dst, new RectangleF((img.Width - sw) / 2, (img.Height - sh) / 2, sw, sh), GraphicsUnit.Pixel);
                    }
                }
                // 구간: 빠진 곳은 어둡게 + 빗금, 고른 곳은 테두리
                for (int i = 0; i < _e._segs.Count; i++)
                {
                    var s = _e._segs[i];
                    var r = new RectangleF(X(s.A), track.Y, X(s.B) - X(s.A), track.Height);
                    if (!s.Keep)
                    {
                        using (var b = new SolidBrush(Color.FromArgb(190, 10, 10, 12))) g.FillRectangle(b, r);
                        using (var h = new HatchBrush(HatchStyle.WideDownwardDiagonal, Color.FromArgb(90, t.Danger), Color.Transparent)) g.FillRectangle(h, r);
                    }
                    if (i == _e._sel) using (var p = new Pen(t.Accent, T.Dpi(3))) g.DrawRectangle(p, r.X + 1, r.Y + 1, r.Width - 2, r.Height - 2);
                    if (i > 0) using (var p = new Pen(Color.White, T.Dpi(2))) g.DrawLine(p, r.X, track.Y - T.Dpi(3), r.X, track.Bottom + T.Dpi(3));
                }
                // 시간 눈금
                int ticks = Math.Max(4, Math.Min(12, (int)(track.Width / T.Dpi(100))));
                using (var f = new Font(t.Font.FontFamily, T.Pt(7.5f)))
                using (var br = new SolidBrush(t.SubText))
                    for (int i = 0; i <= ticks; i++)
                    {
                        double s = _e._dur * i / ticks;
                        float x = X(s);
                        string lab = ClipLibrary.Clock(s);
                        var sz = g.MeasureString(lab, f);
                        g.DrawString(lab, f, br, Math.Max(0, Math.Min(Width - sz.Width, x - sz.Width / 2)), track.Bottom + T.Dpi(3));
                    }
                // 책갈피: 킬은 채운 마름모, 기절은 빈 마름모
                foreach (var m in _e._marks)
                {
                    float x = X(m.T), y = T.Dpi(12), h = T.Dpi(7);
                    var d = new[] { new PointF(x, y - h), new PointF(x + h, y), new PointF(x, y + h), new PointF(x - h, y) };
                    using (var p = new Pen(Color.FromArgb(200, 0, 0, 0), T.Dpi(3))) { g.DrawLine(p, x, y, x, track.Bottom); g.DrawPolygon(p, d); }
                    using (var p = new Pen(m.Knock ? Color.White : t.Accent, Math.Max(1, T.Dpi(2) - 1))) { g.DrawLine(p, x, y + h, x, track.Bottom); if (m.Knock) { using (var b = new SolidBrush(Color.FromArgb(24, 24, 28))) g.FillPolygon(b, d); } else using (var b = new SolidBrush(t.Accent)) g.FillPolygon(b, d); g.DrawPolygon(m.Knock ? p : Pens.White, d); }
                }
                // 재생 위치
                float px = X(_e._pos);
                using (var p = new Pen(t.Rec, T.Dpi(2))) g.DrawLine(p, px, 0, px, track.Bottom + T.Dpi(2));
                using (var b = new SolidBrush(t.Rec)) g.FillPolygon(b, new[] { new PointF(px - T.Dpi(6), 0), new PointF(px + T.Dpi(6), 0), new PointF(px, T.Dpi(8)) });
            }
        }

        // ═════════════ 자르기 사각형 ═════════════
        sealed class CropView : Control
        {
            public Image Image;
            public Size Source;
            public Rectangle Crop;          // 원본 픽셀
            public double Ratio;            // 0 = 자유
            public event Action Changed, BeforeChange;
            int _mode;                      // 0 없음 · 1 옮기기 · 2 새로 그리기 · 3+ 모서리/변
            Point _down; Rectangle _start; int _edge; bool _moved;

            public CropView()
            {
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
                BackColor = Color.Black;
                Cursor = Cursors.Cross;
            }

            RectangleF ImgRect()
            {
                if (Source.Width <= 0) return ClientRectangle;
                float sc = Math.Min(Width / (float)Source.Width, Height / (float)Source.Height);
                float w = Source.Width * sc, h = Source.Height * sc;
                return new RectangleF((Width - w) / 2, (Height - h) / 2, w, h);
            }
            float Sc => ImgRect().Width / Math.Max(1, Source.Width);
            RectangleF ToView(Rectangle r) { var ir = ImgRect(); return new RectangleF(ir.X + r.X * Sc, ir.Y + r.Y * Sc, r.Width * Sc, r.Height * Sc); }
            Point ToSrc(Point p) { var ir = ImgRect(); return new Point((int)Math.Round((p.X - ir.X) / Sc), (int)Math.Round((p.Y - ir.Y) / Sc)); }

            /// <summary>지금 비율로: 사각형이 없으면 가운데 가장 크게, 있으면 가운데를 기준으로 비율만 맞춤</summary>
            public void FitRatio()
            {
                if (Ratio <= 0 || Source.Width <= 0) return;
                BeforeChange?.Invoke();
                var c = Crop.IsEmpty ? new Rectangle(Point.Empty, Source) : Crop;
                int w = c.Width, h = (int)(w / Ratio);
                if (h > c.Height) { h = c.Height; w = (int)(h * Ratio); }
                if (Crop.IsEmpty) { w = Source.Width; h = (int)(w / Ratio); if (h > Source.Height) { h = Source.Height; w = (int)(h * Ratio); } }
                int cx = c.X + c.Width / 2, cy = c.Y + c.Height / 2;
                Crop = Clamp(new Rectangle(cx - w / 2, cy - h / 2, w, h));
                Invalidate(); Changed?.Invoke();
            }

            Rectangle Clamp(Rectangle r)
            {
                r.Width = Math.Max(64, Math.Min(Source.Width, r.Width)) & ~1;
                r.Height = Math.Max(64, Math.Min(Source.Height, r.Height)) & ~1;
                r.X = Math.Max(0, Math.Min(Source.Width - r.Width, r.X)) & ~1;
                r.Y = Math.Max(0, Math.Min(Source.Height - r.Height, r.Y)) & ~1;
                return r;
            }

            int EdgeAt(Point p)
            {
                if (Crop.IsEmpty) return 0;
                var v = ToView(Crop); float k = T.Dpi(10);
                bool l = Math.Abs(p.X - v.Left) < k, r = Math.Abs(p.X - v.Right) < k, t = Math.Abs(p.Y - v.Top) < k, b = Math.Abs(p.Y - v.Bottom) < k;
                bool inX = p.X > v.Left - k && p.X < v.Right + k, inY = p.Y > v.Top - k && p.Y < v.Bottom + k;
                if (!(inX && inY)) return 0;
                int e = (l ? 1 : 0) | (r ? 2 : 0) | (t ? 4 : 0) | (b ? 8 : 0);
                if (e != 0) return e;
                return v.Contains(p) ? 16 : 0;
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                if (e.Button != MouseButtons.Left || Source.Width <= 0) return;
                _moved = false;
                _down = e.Location; _start = Crop; _edge = EdgeAt(e.Location);
                _mode = _edge == 16 ? 1 : _edge != 0 ? 3 : 2;
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                if (_mode == 0)
                {
                    int ed = EdgeAt(e.Location);
                    Cursor = ed == 16 ? Cursors.SizeAll : (ed & 3) != 0 && (ed & 12) != 0 ? (((ed & 1) != 0) == ((ed & 4) != 0) ? Cursors.SizeNWSE : Cursors.SizeNESW)
                           : (ed & 3) != 0 ? Cursors.SizeWE : (ed & 12) != 0 ? Cursors.SizeNS : Cursors.Cross;
                    return;
                }
                if ((e.Button & MouseButtons.Left) == 0) { _mode = 0; return; }   // Alt+Tab 등으로 놓은 것을 못 받음: 단추 없이 따라다니지 않게
                if (!_moved) { if (Math.Abs(e.X - _down.X) + Math.Abs(e.Y - _down.Y) < 3) return; _moved = true; BeforeChange?.Invoke(); }
                var a = ToSrc(_down); var b = ToSrc(e.Location);
                int dx = b.X - a.X, dy = b.Y - a.Y;
                Rectangle r;
                if (_mode == 1) r = new Rectangle(_start.X + dx, _start.Y + dy, _start.Width, _start.Height);
                else if (_mode == 2)
                {
                    int x0 = Math.Min(a.X, b.X), y0 = Math.Min(a.Y, b.Y), w = Math.Abs(dx), h = Math.Abs(dy);
                    if (Ratio > 0) { if (w / Ratio > h) h = (int)(w / Ratio); else w = (int)(h * Ratio); if (b.X < a.X) x0 = a.X - w; if (b.Y < a.Y) y0 = a.Y - h; }
                    r = new Rectangle(x0, y0, w, h);
                }
                else
                {
                    int l = _start.Left, t = _start.Top, rr = _start.Right, bb = _start.Bottom;
                    if ((_edge & 1) != 0) l += dx; if ((_edge & 2) != 0) rr += dx;
                    if ((_edge & 4) != 0) t += dy; if ((_edge & 8) != 0) bb += dy;
                    r = Rectangle.FromLTRB(Math.Min(l, rr - 64), Math.Min(t, bb - 64), Math.Max(rr, l + 64), Math.Max(bb, t + 64));
                    if (Ratio > 0)
                    {
                        // 비율 고정: 가로 변을 끌면 높이를, 세로 변만 끌면 너비를 따라 맞춤
                        if ((_edge & 3) != 0) r.Height = (int)(r.Width / Ratio); else r.Width = (int)(r.Height * Ratio);
                        if ((_edge & 4) != 0) r.Y = _start.Bottom - r.Height;
                        if ((_edge & 1) != 0) r.X = _start.Right - r.Width;
                    }
                }
                if (r.Width < 64 || r.Height < 64) { if (_mode == 2) return; }
                if (Ratio > 0 && (r.Width > Source.Width || r.Height > Source.Height))
                {
                    double k = Math.Min(Source.Width / (double)r.Width, Source.Height / (double)r.Height);
                    r.Width = (int)(r.Width * k); r.Height = (int)(r.Height * k);
                }
                Crop = Clamp(r);
                Invalidate(); Changed?.Invoke();
            }

            protected override void OnMouseUp(MouseEventArgs e) { _mode = 0; }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics; Theme.HQ(g);
                g.Clear(Color.Black);
                var ir = ImgRect();
                if (Image != null) g.DrawImage(Image, ir);
                else using (var br = new SolidBrush(Color.Gray)) g.DrawString(I18n.T("프레임 불러오는 중…"), T.Cur.Font, br, ir.X + 12, ir.Y + 12);
                if (Crop.IsEmpty) return;
                var v = ToView(Crop);
                using (var dim = new SolidBrush(Color.FromArgb(150, 0, 0, 0)))
                using (var rg = new Region(ir))
                {
                    rg.Exclude(v);
                    g.FillRegion(dim, rg);
                }
                using (var p = new Pen(Color.White, T.Dpi(2))) g.DrawRectangle(p, v.X, v.Y, v.Width, v.Height);
                using (var p = new Pen(Color.FromArgb(90, 255, 255, 255), 1))
                    for (int i = 1; i < 3; i++)
                    {
                        g.DrawLine(p, v.X + v.Width * i / 3, v.Y, v.X + v.Width * i / 3, v.Bottom);
                        g.DrawLine(p, v.X, v.Y + v.Height * i / 3, v.Right, v.Y + v.Height * i / 3);
                    }
                float k = T.Dpi(8);
                using (var b = new SolidBrush(Color.White))
                    foreach (var c in new[] { new PointF(v.Left, v.Top), new PointF(v.Right, v.Top), new PointF(v.Left, v.Bottom), new PointF(v.Right, v.Bottom) })
                        g.FillRectangle(b, c.X - k / 2, c.Y - k / 2, k, k);
                string lab = $"{Crop.Width}×{Crop.Height}";
                using (var f = new Font(T.Cur.Font.FontFamily, T.Pt(9f), FontStyle.Bold))
                {
                    var sz = g.MeasureString(lab, f);
                    using (var bg = new SolidBrush(Color.FromArgb(170, 0, 0, 0))) g.FillRectangle(bg, v.X + 4, v.Y + 4, sz.Width + 8, sz.Height + 2);
                    g.DrawString(lab, f, Brushes.White, v.X + 8, v.Y + 5);
                }
            }
        }
    }
}
