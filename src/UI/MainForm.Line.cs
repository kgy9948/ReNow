using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ReplayLite.UI
{
    public sealed partial class MainForm
    {
        // ═════════════════════════════════════════════════════════════
        //  사건 줄 (클립 보관함 위쪽)
        // ═════════════════════════════════════════════════════════════
        EventLineView _line; Label _lineText; TButton _linePrev, _lineNext, _lineStory; List<PlaySession> _plays = new List<PlaySession>(); int _play = -1; Dictionary<string, ClipInfo> _byKey = new Dictionary<string, ClipInfo>();

        static string KeyOf(string path) { try { var f = new FileInfo(path); return f.Length + "|" + f.LastWriteTimeUtc.Ticks; } catch { return ""; } }

        void BuildLine(FlowLayoutPanel f)
        {
            if (_app.Settings.NoEventLine) { _line = null; return; }
            var c = Card(f, "사건 줄");
            _linePrev = new TButton("", BtnKind.Ghost, "\uE76B") { AccessibleName = I18n.T("이전 판") }; _linePrev.Click += (s, e) => ShowPlay(_play - 1);
            _lineNext = new TButton("", BtnKind.Ghost, "\uE76C") { AccessibleName = I18n.T("다음 판") }; _lineNext.Click += (s, e) => ShowPlay(_play + 1);
            _lineText = L.Text(" ");
            _lineStory = new TButton("이 판을 이야기로", BtnKind.Normal, "\uE8B2"); _lineStory.Click += (s, e) => OpenStory(StoryClips());
            var tip = new ToolTip(); tip.SetToolTip(_linePrev, I18n.T("이전 판")); tip.SetToolTip(_lineNext, I18n.T("다음 판")); c.Disposed += (s, e) => tip.Dispose();
            Span(c, L.Row(_linePrev, _lineNext, _lineStory, _lineText));
            _line = new EventLineView { Margin = new Padding(0, T.Dpi(4), 0, 0) }; var line = _line;
            _line.Picked += LineMenu; _line.ClipOf = e => e.Key.Length > 0 && _byKey.TryGetValue(e.Key, out var x) ? x : null;
            void Fit() { line.Width = Math.Max(T.Dpi(200), c.Body.ClientSize.Width - T.Dpi(4)); }
            c.Body.SizeChanged += (s, e) => Fit(); Fit(); Span(c, _line);
            Span(c, L.Text("칸은 저장한 클립, 마름모는 게임 이벤트, 아래 짧은 금은 갑자기 큰 소리가 난 때입니다. 누르면 그 장면으로 갑니다.", true, 760));
            Action changed = () => { if (!line.IsDisposed) try { line.BeginInvoke((Action)(() => LoadLine(true))); } catch { } };
            EventLine.Changed += changed; line.Disposed += (s, e) => EventLine.Changed -= changed;
        }

        async void LoadLine(bool quiet = false)
        {
            var line = _line; if (line == null || line.IsDisposed) return;
            bool run = _app.Engine.Running; var clips = _allClips; bool last = _play < 0 || _play >= _plays.Count - 1; DateTime at = _play >= 0 && _play < _plays.Count ? _plays[_play].Start : DateTime.MinValue;
            var (plays, by, recs) = await Task.Run(() =>
            {
                var p = EventLine.Sessions(EventLine.Load(), DateTime.UtcNow, run); var k = new Dictionary<string, ClipInfo>(); foreach (var c in clips) k[KeyOf(c.Path)] = c;
                return (p, k, RecMarks.Recordings(clips));
            });
            if (line.IsDisposed || _line != line) return;
            _plays = plays; _byKey = by; line.Recs = recs; int keep = plays.FindIndex(p => p.Start == at); ShowPlay(last || keep < 0 ? plays.Count - 1 : keep);
        }

        void ShowPlay(int i)
        {
            if (_line == null || _line.IsDisposed) return;
            _play = Math.Max(-1, Math.Min(_plays.Count - 1, i)); _linePrev.Enabled = _play > 0; _lineNext.Enabled = _play >= 0 && _play < _plays.Count - 1;
            if (_lineStory != null) _lineStory.Enabled = _play >= 0 && StoryClips().Count > 0;
            if (_play < 0) { _line.Session = null; _line.Visible = false; _lineText.Text = I18n.T("아직 적힌 것이 없습니다. 버퍼를 켜 두면 여기부터 쌓입니다."); return; }
            var p = _plays[_play]; _line.Visible = true; _line.Session = p; DateTime a = p.Start.ToLocalTime(), b = p.End.ToLocalTime();
            string day = a.Date == DateTime.Today ? I18n.T("오늘") : a.Date == DateTime.Today.AddDays(-1) ? I18n.T("어제") : a.ToString("M/d");
            int ev = p.Events.Count(e => e.Kind == "event" || e.Kind == "mark"), loud = p.Events.Count(e => e.Kind == "loud");
            _lineText.Text = $"{day} {a:HH:mm} ~ {b:HH:mm}   ·   " + I18n.T($"클립 {p.Saves}개") + " · " + I18n.T($"이벤트 {ev}개") + " · " + I18n.T($"큰 소리 {loud}번");
        }

        /// <summary>이 판에서 저장한 클립들 (지운 것은 빼고, 오래된 것부터)</summary>
        List<ClipInfo> StoryClips() => _play < 0 ? new List<ClipInfo>() : _plays[_play].Events.Where(e => e.Kind == "save" && e.Key.Length > 0 && _byKey.ContainsKey(e.Key)).Select(e => _byKey[e.Key]).Distinct().ToList();

        void OpenStory(List<ClipInfo> clips)
        {
            using (var d = new StoryDialog(_app.Settings, clips, _allClips)) { d.ShowDialog(this); if (d.ResultPath != null) RefreshClips(); }
        }

        /// <summary>그때의 영상을 볼 수 있는 곳들: (할 일, 이름)</summary>
        List<(string name, Action go)> PlacesFor(LineEvent e)
        {
            var r = new List<(string, Action)>(); var own = e.Kind == "save" || e.Kind == "rec" ? _line.ClipOf(e) : null;
            if (own != null)
            {
                r.Add(("재생", () => OpenClip(own.Path))); r.Add(("빠른 공유 · 편집", () => OpenEditor(own.Path))); r.Add(("아래 목록에서 고르기", () => PickClip(own.Path)));
                if (e.Kind == "rec") return r;
            }
            DateTime at = e.Utc;
            if (e.Kind != "save") foreach (var s in _plays[_play].Events.Where(x => x.Kind == "save" && x.Start <= at && x.Utc >= at.AddSeconds(-1))) { var c = _line.ClipOf(s); if (c != null) { double t = Math.Max(0, (at - s.Start).TotalSeconds - 4); r.Add(($"이 장면이 든 클립 열기 ({c.Created:HH:mm})", () => OpenEditor(c.Path, Math.Max(0.01, t)))); break; } }
            foreach (var (path, spans) in _line.Recs) { double? t = RecMarks.At(spans, e.Kind == "save" ? e.Start : at); if (t != null && (own == null || own.Path != path)) { r.Add(("전체 녹화에서 이 장면 열기", () => OpenEditor(path, Math.Max(0.01, t.Value - (e.Kind == "save" ? 0 : 4))))); break; } }
            if (_app.Engine.Running && (DateTime.UtcNow - at).TotalSeconds < _app.Engine.Buffer.BufferedSeconds - 1) r.Add(("버퍼에서 골라 저장", () => { var h = _app.Engine.HoldAll().LastOrDefault(x => x.Reel.Utc <= at) ?? _app.Engine.Hold(); _app.ShowPicker(h, at); }));
            return r;
        }

        void LineMenu(LineEvent e, Point at)
        {
            var menu = new ContextMenuStrip { Renderer = new TMenuRenderer(), ShowImageMargin = false };
            menu.Items.Add(new ToolStripMenuItem(e.Utc.ToLocalTime().ToString("HH:mm:ss") + "  " + EventLineView.Label(e)) { Enabled = false }); menu.Items.Add(new ToolStripSeparator());
            var places = PlacesFor(e); foreach (var (name, go) in places) menu.Items.Add(name, null, (s, a) => go());
            if (places.Count == 0) menu.Items.Add(new ToolStripMenuItem(e.Kind == "save" || e.Kind == "rec" ? "지웠거나 옮긴 영상입니다" : "이때를 담은 영상이 없습니다") { Enabled = false });
            I18n.HookStrip(menu); menu.Show(_line, at);
        }

        /// <summary>아래 목록에서 그 클립을 고르고 보이는 곳까지 내린다</summary>
        void PickClip(string path)
        {
            Panel Find() => _clipGrid.Controls.OfType<Panel>().FirstOrDefault(p => p.Tag is ClipInfo c && c.Path == path);
            var tile = Find(); if (tile == null) { _clipSearch.Text = ""; _clipGame.SelectedIndex = 0; _clipColor.SelectedIndex = 0; int i = _allClips.FindIndex(c => c.Path == path); if (i < 0) return; if (i >= _clipShown) { _clipShown = i + 1; FillClipGrid(); } tile = Find(); }
            if (tile == null) return; SelectTile(tile, (ClipInfo)tile.Tag);
            for (Control c = tile.Parent; c != null; c = c.Parent) if (c is Panel p && p.AutoScroll) { p.ScrollControlIntoView(tile); break; }
        }

        internal string DevLine() => _play < 0 ? "없음" : _lineText.Text + " | " + string.Join(" / ", _plays[_play].Events.Select(e => e.Kind + ":" + EventLineView.Label(e) + "→" + string.Join(",", PlacesFor(e).Select(x => x.name))));
        internal EventLineView DevLineView => _line;
    }
}
