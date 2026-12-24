using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ReplayLite.UI
{
    /// <summary>자동 클립 페이지: 공통 설정 + 찾을 수 있는 게임 목록 (줄을 펼치면 이벤트 · 이름 · 폴더 · 포트 · 연결 확인)</summary>
    public sealed partial class MainForm
    {
        Label _autoStatus;
        sealed class GameRow { public GameDef Def; public Panel Line; public Label State; public Control Detail; public TButton More; public FlowLayoutPanel Host; }
        readonly List<GameRow> _games = new List<GameRow>();
        readonly List<(Control head, Proof[] proofs)> _heads = new List<(Control, Proof[])>();
        static string _gameFind = ""; static int _gameFilter; static readonly HashSet<string> _gameOpen = new HashSet<string>();
        Label _gameNone;

        static readonly (string title, string desc, Proof[] proofs)[] Groups =
        {
            ("지원", "예전 버전부터 되던 게임", new[] { Proof.Main }),
            ("시험", "공개된 문서와 표본으로 만들었고, 실제 게임에서 저장까지 해 보지는 못했습니다. 그래서 꺼 두었습니다. 켜서 써 보고 안 되면 알려 주세요.", new[] { Proof.Files, Proof.Test }),
            ("다른 프로그램이 필요한 게임", "모드나 보조 프로그램이 알려 주는 것을 받습니다", new[] { Proof.External }),
        };

        void BuildAuto(FlowLayoutPanel f)
        {
            PageHeader(f, "자동 클립", "게임 속 이벤트(킬 · 골 · 우승 · 풀 콤보 등)가 일어나면 자동으로 저장합니다. 연속 이벤트는 하나의 클립으로 묶습니다.");
            var c = Card(f, "자동 클립");
            Row(c, "사용", Switch("게임 이벤트에서 자동으로 클립 저장", _s.AutoClip, v => _s.AutoClip = v));
            Row(c, "이벤트 전", L.Row(Number(3, 120, _s.ClipBeforeSec, v => _s.ClipBeforeSec = v), Unit("초 (이벤트 이전 장면)")));
            Row(c, "이벤트 후", L.Row(Number(1, 30, _s.ClipAfterSec, v => _s.ClipAfterSec = v), Unit("초 동안 기다렸다가 저장 (연속 이벤트는 최대 12초까지 이어 붙임)")));
            Row(c, "최소 간격", L.Row(Number(0, 120, _s.ClipCooldownSec, v => _s.ClipCooldownSec = v), Unit("초 (너무 잦은 저장 방지)")));
            _autoStatus = L.Text("", true, 760);
            var test = new TButton("테스트 이벤트 보내기", BtnKind.Normal, "");
            test.Click += (s, e) =>
            {
                if (!_app.Settings.AutoClip) { Msg("먼저 '사용'을 켜고 [적용]을 누르세요."); return; }
                _app.Events.Trigger("Kill");
            };
            Row(c, "상태", L.Stack(_autoStatus, test));

            BuildGames(f);

            var gl = Card(f, "자동 클립이 안 되는 게임");
            Span(gl, L.Text("발로란트 · 오버워치 · 에이펙스 · 콜 오브 듀티 · 포트나이트 등은 경기 중의 이벤트를 다른 프로그램에 알려 주지 않습니다. 이런 게임은 저장 단축키를 쓰세요 ('게임 자동 감지' 녹화 대상에는 들어 있습니다).\n" +
                            "이터널 리턴의 킬 · 승리, EZ2ON 의 올 콤보 · ALL KOOL, DJMAX 의 결과창 직접 읽기는 화면을 읽어야 해서 준비 중입니다: 틀은 만들어 두었지만 실제 화면 샘플이 없어 꺼져 있습니다.\n" +
                            "Rewynd 는 게임 메모리를 읽거나 게임에 끼어들지 않습니다. 게임이 스스로 내보내는 자료 · 로그 · 기록 파일만 봅니다.", true, 760));
            UpdateAutoStatus();
        }

        void BuildGames(FlowLayoutPanel f)
        {
            _games.Clear(); _heads.Clear();
            var c = Card(f, "게임", "게임을 켜고 끄거나, [설정]을 눌러 저장할 이벤트와 연결 방법을 봅니다");
            var find = new TInput(240) { Text = _gameFind };
            find.Box.TextChanged += (s, e) => { _gameFind = find.Text; FilterGames(); };
            var filter = new TCombo(190, "모든 게임", "켠 게임", "지금 켜져 있는 게임", "시험", "다른 프로그램 필요") { SelectedIndex = _gameFilter };
            filter.SelectedIndexChanged += (s, e) => { _gameFilter = filter.SelectedIndex; FilterGames(); };
            Row(c, "찾기", L.Row(find, filter));
            var allOn = new TButton("시험 게임 모두 켜기", BtnKind.Normal); var allOff = new TButton("시험 게임 모두 끄기", BtnKind.Normal);
            allOn.Click += (s, e) => TestAll(true); allOff.Click += (s, e) => TestAll(false);
            Row(c, "", L.Row(allOn, allOff));

            var list = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, BackColor = Color.Transparent, Margin = Padding.Empty };
            foreach (var (title, desc, proofs) in Groups)
            {
                var h = L.Color_(title, T.Cur.Accent, true); var d = L.Text(desc, true, 760);
                var head = L.Stack(h, d); head.Margin = new Padding(0, T.Dpi(12), 0, T.Dpi(4));
                list.Controls.Add(head); _heads.Add((head, proofs));
                foreach (var def in GameDef.All.Where(g => proofs.Contains(g.Proof)).OrderBy(g => g.Proof == Proof.Main || g.AnyGame ? 0 : 1).ThenBy(g => g.Proof == Proof.Main ? "" : g.Name, StringComparer.CurrentCulture)) AddGame(list, def);
            }
            _gameNone = L.Text("찾는 게임이 없습니다.", true); list.Controls.Add(_gameNone);
            Span(c, list);
            FilterGames(false);
        }

        void AddGame(FlowLayoutPanel list, GameDef d)
        {
            var r = new GameRow { Def = d };
            var on = new TCheck(d.Name) { Checked = d.On(_s), Margin = Padding.Empty };
            on.CheckedChanged += (s, e) => { d.SetOn(_s, on.Checked); MarkDirty(); UpdateGame(r); };
            r.State = new Label { AutoSize = false, TextAlign = ContentAlignment.MiddleRight, AutoEllipsis = true, BackColor = Color.Transparent, ForeColor = T.Cur.SubText, Font = T.Cur.Small };
            r.More = new TButton("설정", BtnKind.Ghost) { Margin = Padding.Empty };
            r.More.Click += (s, e) => { if (!_gameOpen.Remove(d.Id)) _gameOpen.Add(d.Id); OpenGame(r); };
            r.Line = new Panel { Height = T.Fh(36), BackColor = Color.Transparent, Margin = Padding.Empty };
            r.Line.Controls.AddRange(new Control[] { on, r.State, r.More });
            r.Line.Layout += (s, e) =>
            {
                int h = r.Line.Height, w = r.Line.Width;
                on.Location = new Point(0, (h - on.Height) / 2);
                r.More.Location = new Point(w - r.More.Width, (h - r.More.Height) / 2);
                int x = Math.Max(on.Right + T.Dpi(8), w / 3); r.State.SetBounds(x, 0, Math.Max(0, r.More.Left - T.Dpi(8) - x), h);
            };
            r.Host = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, BackColor = Color.Transparent, Margin = Padding.Empty };
            r.Host.Controls.Add(r.Line);
            r.Line.Width = T.Dpi(560);
            list.Controls.Add(r.Host);
            _games.Add(r);
            UpdateGame(r);
            if (_gameOpen.Contains(d.Id)) OpenGame(r);
        }

        /// <summary>창 폭에 맞춰 줄 폭을 늘린다 (LayoutCards 다음에 부름)</summary>
        void LayoutGames(int cardWidth) { int w = cardWidth - T.Dpi(18) * 2 - T.Dpi(6); foreach (var r in _games) if (!r.Line.IsDisposed && r.Line.Width != w) r.Line.Width = w; }

        void TestAll(bool on)
        {
            foreach (var d in GameDef.All.Where(g => g.Proof == Proof.Files || g.Proof == Proof.Test)) d.SetOn(_s, on);
            MarkDirty(); ShowPage("auto");
        }

        void FilterGames(bool freeze = true)
        {
            Action go = () =>
            {
                string q = (_gameFind ?? "").Trim(); int shown = 0;
                bool Hit(GameDef d) => q.Length == 0 || new[] { d.Ko, d.En }.Concat(d.Exe).Any(x => x.Replace(" ", "").IndexOf(q.Replace(" ", ""), StringComparison.OrdinalIgnoreCase) >= 0);
                var procs = _gameFilter == 2 ? ProcList.Snapshot() : null;
                foreach (var r in _games)
                {
                    var d = r.Def;
                    bool v = Hit(d) && (_gameFilter == 0 || (_gameFilter == 1 && d.On(_s)) || (_gameFilter == 2 && !d.AnyGame && d.Exe.Any(procs.ContainsKey)) || (_gameFilter == 3 && (d.Proof == Proof.Files || d.Proof == Proof.Test)) || (_gameFilter == 4 && d.Proof == Proof.External));
                    r.Host.Visible = v; r.Host.Tag = v; if (v) shown++;
                }
                foreach (var (head, proofs) in _heads) head.Visible = _games.Any(r => proofs.Contains(r.Def.Proof) && (bool)r.Host.Tag);
                _gameNone.Visible = shown == 0;
            };
            if (freeze) NoFlicker.Freeze(this, go); else go();
        }

        void OpenGame(GameRow r)
        {
            bool open = _gameOpen.Contains(r.Def.Id);
            if (!open) { if (r.Detail != null) { r.Host.Controls.Remove(r.Detail); r.Detail.Dispose(); r.Detail = null; } r.More.Text = I18n.T("설정"); return; }
            if (r.Detail != null) return;
            r.More.Text = I18n.T("닫기");
            r.Detail = GameDetail(r.Def); r.Host.Controls.Add(r.Detail);
        }

        Control GameDetail(GameDef d)
        {
            var t = T.Cur;
            var b = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2, BackColor = Color.Transparent, Margin = new Padding(T.Dpi(24), 0, 0, T.Dpi(12)) };
            b.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, T.Dpi(126))); b.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            void R(string label, Control ctl)
            {
                b.Controls.Add(new Label { Text = label, AutoSize = true, ForeColor = t.SubText, BackColor = Color.Transparent, Font = t.Font, Margin = new Padding(0, T.Dpi(8), T.Dpi(10), T.Dpi(6)), MaximumSize = new Size(T.Dpi(120), 0) });
                ctl.Margin = new Padding(0, T.Dpi(3), 0, T.Dpi(6)); b.Controls.Add(ctl);
            }
            void S(Control ctl) { b.Controls.Add(ctl); b.SetColumnSpan(ctl, 2); }
            if (d.Setup.Length > 0) S(L.Text(d.Setup, true, 640));
            string proof = d.Proof == Proof.Files ? "시험 · 이 게임이 실제로 남긴 파일로 확인했습니다 (게임을 하면서 저장까지는 아직)" : d.Proof == Proof.Test ? "시험 · 문서와 표본으로만 확인했습니다" : null;
            if (proof != null) S(L.Color_(proof, t.Warn));
            var clip = d.Clip(_s);

            if (d.Events.Length > 0)
            {
                var cur = GameDef.Csv(d.Events_(_s));
                var fl = new FlowLayoutPanel { AutoSize = true, WrapContents = true, MaximumSize = new Size(T.Dpi(560), 0), BackColor = Color.Transparent, Margin = Padding.Empty };
                foreach (var (key, name, _) in d.Events)
                {
                    var chk = new TCheck(I18n.T(name)) { Checked = cur.Contains(key) };
                    chk.CheckedChanged += (s, e) => { if (chk.Checked) cur.Add(key); else cur.Remove(key); d.SetEvents(_s, string.Join(",", cur)); MarkDirty(); };
                    fl.Controls.Add(chk);
                }
                R("저장할 이벤트", fl);
            }
            if (d.NameLabel != null) R(d.NameLabel, L.Row(Input(clip.Name, v => d.Edit(_s, g => g.Name = v.Trim()), 240), Unit(d.NameOptional ? "못 알아볼 때만 (쉼표로 여러 개)" : "꼭 필요 (쉼표로 여러 개)")));
            if (d.PathLabel != null)
            {
                var box = Input(clip.Path, v => d.Edit(_s, g => g.Path = v.Trim().Trim('"')), 300);
                var br = new TButton("찾아보기", BtnKind.Normal);
                br.Click += (s, e) => { using (var dlg = new FolderBrowserDialog { SelectedPath = box.Text }) if (dlg.ShowDialog(this) == DialogResult.OK) box.Text = dlg.SelectedPath; };
                R(d.PathLabel, L.Stack(L.Row(box, br), Unit("비워 두면 알아서 찾습니다")));
            }
            if (d.Port > 0) R("포트", Number(1024, 65535, d.PortOf(_s), v => d.SetPort(_s, v), 110));
            if (d.Goal) R("목표 정확도", L.Row(Number(50, 100, clip.Goal > 0 ? clip.Goal : 99, v => d.Edit(_s, g => g.Goal = v)), Unit("% 이상이면 '목표 정확도' 이벤트")));
            if (d.Length > 0)
            {
                var need = L.Text("", true, 520);
                void Need() => need.Text = LengthHint(d.LengthOf(d.Clip(_s)));
                R("저장할 길이", L.Stack(L.Row(Number(10, 300, d.LengthOf(clip), v => { d.Edit(_s, g => g.Length = v); Need(); }, 96, 5), Unit("초 (시작을 모를 때 · 끝난 때부터 거슬러)")), need)); Need();
            }
            if (d.Rules)
            {
                var tb = new TextBox { Multiline = true, AcceptsReturn = true, Height = T.Fh(74) };
                var wrap = new TInput(460, tb) { Height = T.Fh(90) }; tb.Text = (clip.Rules ?? "").Replace("\r\n", "\n").Replace("\n", "\r\n");
                tb.TextChanged += (s, e) => { d.Edit(_s, g => g.Rules = tb.Text.Replace("\r\n", "\n")); MarkDirty(); };
                R("내 규칙", L.Stack(wrap, L.Text("한 줄에 하나: 찾을 문구 => 이벤트 이름. 예) {나}님이 승리 => 승리   ({나} = 내 이름)", true, 460)));
            }
            var res = L.Text("", true, 560);
            var check = new TButton("연결 확인", BtnKind.Normal, "");
            check.Click += async (s, e) =>
            {
                check.Enabled = false; res.Text = "확인하는 중…"; var copy = _s.Clone();
                string msg = await Task.Run(() => GameEvents.CheckNow(d, copy));
                if (!res.IsDisposed) { res.Text = msg; check.Enabled = true; }
            };
            var btns = new List<Control> { check };
            if (d.InstallLabel != null)
            {
                var ins = new TButton(d.InstallLabel, BtnKind.Normal, "\uE90F");
                ins.Click += (s, e) =>
                {
                    try
                    {
                        if (d.Install != null) { res.Text = I18n.T("만들었습니다 (게임을 다시 시작하세요):") + "\n" + d.Install(_s); return; }
                        var done = GameEvents.InstallGsiConfigs(_s.GsiPort);
                        res.Text = done.Count == 0 ? "Steam 라이브러리에서 CS2 / Dota 2 를 찾지 못했습니다." : I18n.T("만들었습니다 (게임을 다시 시작하세요):") + "\n" + string.Join("\n", done);
                    }
                    catch (Exception ex) { res.Text = I18n.T("실패: ") + ex.Message; }
                };
                btns.Insert(0, ins);
            }
            R("", L.Stack(L.Row(btns.ToArray()), res));
            return b;
        }

        /// <summary>버퍼가 이 길이보다 짧으면 필요한 길이와 메모리를 알려 준다 (자동으로 늘리지 않음)</summary>
        string LengthHint(int len)
        {
            int need = len + Math.Max(1, _s.ClipAfterSec) + 2;
            if (_s.ReplaySeconds >= need) return "";
            double mb = (Math.Max(1000, _s.BitrateKbps) + (_s.DesktopAudio || _s.Microphone ? _s.AudioBitrateKbps * 3 : 0)) * (double)need / 8 / 1024;
            return I18n.T($"지금 리플레이 길이는 {_s.ReplaySeconds}초라 그만큼만 저장됩니다. 다 담으려면 '저장 · 단축키'에서 {need}초 이상으로 늘리세요 (메모리 약 {mb:0} MB).");
        }

        void UpdateGame(GameRow r)
        {
            if (r.State.IsDisposed) return;
            var t = T.Cur; var (link, note) = _app.Events.LinkOf(r.Def); bool on = r.Def.On(_s), live = r.Def.On(_app.Settings);
            string tx; Color col = t.SubText;
            if (!on) tx = "";
            else if (!live || !_app.Settings.AutoClip) tx = live ? "자동 클립이 꺼져 있음" : "[적용]을 누르면 켜집니다";
            else switch (link)
            {
                case GameEvents.Link.Connected: tx = "● 연결됨"; col = t.Good; break;
                case GameEvents.Link.Running: tx = "게임 켜짐 · 연결 중"; break;
                case GameEvents.Link.Problem: tx = "⚠ " + I18n.T(note); col = t.Warn; break;
                default: tx = "게임을 기다리는 중"; break;
            }
            tx = I18n.T(tx); if (r.State.Text != tx) r.State.Text = tx; if (r.State.ForeColor != col) r.State.ForeColor = col;
        }

        void UpdateAutoStatus()
        {
            if (_autoStatus == null || _autoStatus.IsDisposed) return;
            var st = _app.Events.State; var s = _app.Settings; string tx;
            if (!s.AutoClip) tx = I18n.T("꺼짐");
            else
            {
                var on = GameDef.All.Where(d => d.On(s) && d.Id != "external").ToList(); var con = on.Where(d => _app.Events.LinkOf(d).link == GameEvents.Link.Connected).ToList();
                tx = con.Count > 0 ? "● " + I18n.T("연결됨") + ": " + string.Join(" · ", con.Select(d => d.Name)) : I18n.T($"게임 {on.Count}개를 켜 두었습니다. 게임을 켜면 자동으로 연결합니다.");
                if (st.LastEvent.Length > 0) tx += "\n" + I18n.T($"마지막 이벤트: {I18n.T(TrayApp.TagName(st.LastEvent))} ({st.LastEventTime:HH:mm:ss}) · 오늘 자동 클립 {st.ClipsToday}개");
            }
            if (_autoStatus.Text != tx) _autoStatus.Text = tx;
            foreach (var r in _games) if (r.Host.Visible || !r.Host.IsHandleCreated) UpdateGame(r);
        }
    }
}
