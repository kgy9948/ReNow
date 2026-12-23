using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace ReplayLite
{
    /// <summary>작은 흑백 화면 조각 (녹화 화면에서 1초에 몇 장)</summary>
    public sealed class GrayFrame
    {
        public int W, H; public byte[] P;
        /// <summary>이 조각이 전체 화면의 어디인지 (비율)</summary>
        public RectangleF Box = new RectangleF(0, 0, 1, 1);

        public static GrayFrame FromJpeg(byte[] jpg, RectangleF box)
        {
            using (var ms = new MemoryStream(jpg)) using (var bmp = new Bitmap(ms)) return FromBitmap(bmp, box);
        }
        public static GrayFrame FromBitmap(Bitmap bmp, RectangleF box)
        {
            int w = bmp.Width, h = bmp.Height; var p = new byte[w * h];
            var d = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            try
            {
                var row = new byte[d.Stride];
                for (int y = 0; y < h; y++) { Marshal.Copy(d.Scan0 + y * d.Stride, row, 0, d.Stride); for (int x = 0; x < w; x++) p[y * w + x] = (byte)((row[x * 3] * 29 + row[x * 3 + 1] * 150 + row[x * 3 + 2] * 77) >> 8); }
            }
            finally { bmp.UnlockBits(d); }
            return new GrayFrame { W = w, H = h, P = p, Box = box };
        }

        /// <summary>화면 비율로 적힌 자리를 tw×th 로 줄여 꺼낸다 (칸마다 평균). 조각 밖이면 null</summary>
        public byte[] Crop(RectangleF r, int tw, int th)
        {
            double x0 = (r.X - Box.X) / Box.Width * W, y0 = (r.Y - Box.Y) / Box.Height * H, cw = r.Width / Box.Width * W / tw, ch = r.Height / Box.Height * H / th;
            if (x0 < -1 || y0 < -1 || x0 + cw * tw > W + 1 || y0 + ch * th > H + 1) return null;
            var o = new byte[tw * th];
            for (int y = 0; y < th; y++)
                for (int x = 0; x < tw; x++)
                {
                    int xa = Clamp((int)(x0 + x * cw), W), xb = Clamp((int)Math.Ceiling(x0 + (x + 1) * cw) - 1, W), ya = Clamp((int)(y0 + y * ch), H), yb = Clamp((int)Math.Ceiling(y0 + (y + 1) * ch) - 1, H);
                    int s = 0, n = 0; for (int yy = ya; yy <= yb; yy++) for (int xx = xa; xx <= xb; xx++) { s += P[yy * W + xx]; n++; }
                    o[y * tw + x] = (byte)(n == 0 ? 0 : s / n);
                }
            return o;
        }
        static int Clamp(int v, int n) => v < 0 ? 0 : v >= n ? n - 1 : v;

        /// <summary>두 견본의 닮은 정도 (-1~1, 밝기 · 대비 차이는 무시). 무늬가 없으면 0</summary>
        public static double Match(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return 0;
            double ma = a.Average(x => (double)x), mb = b.Average(x => (double)x), sab = 0, sa = 0, sb = 0;
            for (int i = 0; i < a.Length; i++) { double x = a[i] - ma, y = b[i] - mb; sab += x * y; sa += x * x; sb += y * y; }
            return sa < a.Length * 9 || sb < b.Length * 9 ? 0 : sab / Math.Sqrt(sa * sb);
        }
    }

    /// <summary>인식할 자리와 견본</summary>
    public sealed class ScreenMark
    {
        public RectangleF R; public int W = 24, H = 12; public byte[] Tpl; public double Min = 0.85;
        public bool In(GrayFrame f) => GrayFrame.Match(f.Crop(R, W, H), Tpl) >= Min;
        internal static ScreenMark Of(object j)
        {
            string t = MiniJson.Str(j, "gray");
            var m = new ScreenMark { R = Rect(j), W = (int)MiniJson.Num(j, 24, "tw"), H = (int)MiniJson.Num(j, 12, "th"), Min = MiniJson.Num(j, 0.85, "min"), Tpl = t == null ? null : Convert.FromBase64String(t) };
            if (m.W < 4 || m.H < 4 || m.W > 200 || m.H > 200) throw new FormatException("견본 크기");
            if (t != null && m.Tpl.Length != m.W * m.H) throw new FormatException("견본 길이");
            return m;
        }
        static RectangleF Rect(object j)
        {
            var r = new RectangleF((float)MiniJson.Num(j, -1, "x"), (float)MiniJson.Num(j, -1, "y"), (float)MiniJson.Num(j, -1, "w"), (float)MiniJson.Num(j, -1, "h"));
            if (r.X < 0 || r.Y < 0 || r.Width <= 0 || r.Height <= 0 || r.Right > 1.0001f || r.Bottom > 1.0001f) throw new FormatException("화면 밖의 자리");
            return r;
        }
    }

    /// <summary>게임 하나의 화면 정의 (screens.json)</summary>
    public sealed class ScreenDef
    {
        public string Id, Name, Exe, Need; public bool On; public double Fps = 3; public int Confirm = 2, Length; public string[] Want = new string[0];
        /// <summary>화면: marks 가 모두 맞으면 그 화면. role: play = 곡 · 경기 시작, result = 결과창. events 는 그 화면 안에서 앞에 적은 것부터 하나</summary>
        public sealed class Page { public string Id, Role; public ScreenMark[] Marks; public (string tag, ScreenMark[] marks)[] Events; }
        /// <summary>숫자 칸: while 화면이 보이는 동안 모양이 바뀌면 이벤트 (K / D 숫자)</summary>
        public sealed class Counter { public string Tag, While; public ScreenMark Area; }
        public Page[] Pages = new Page[0]; public Counter[] Counters = new Counter[0];
        public bool Ready => On && Pages.Length > 0;

        /// <summary>필요한 자리를 모두 담는 가장 작은 상자 (화면 전체를 받지 않으려고)</summary>
        public RectangleF Bounds()
        {
            var all = Pages.SelectMany(p => p.Marks.Concat(p.Events.SelectMany(e => e.marks))).Concat(Counters.Select(c => c.Area)).Select(m => m.R).ToList();
            if (all.Count == 0) return new RectangleF(0, 0, 1, 1);
            float l = all.Min(r => r.Left), t = all.Min(r => r.Top), r2 = all.Max(r => r.Right), b = all.Max(r => r.Bottom);
            return RectangleF.FromLTRB(l, t, Math.Min(1, r2), Math.Min(1, b));
        }

        public static bool Is16x9(int w, int h) => w > 0 && h > 0 && Math.Abs((double)w / h - 16.0 / 9) < 0.02;

        public static List<ScreenDef> Parse(string json)
        {
            var l = new List<ScreenDef>();
            foreach (var g in MiniJson.Arr(MiniJson.Get(MiniJson.Parse(json), "games")) ?? new List<object>())
                try
                {
                    ScreenMark[] Marks(object o) => (MiniJson.Arr(MiniJson.Get(o, "marks")) ?? new List<object>()).Select(ScreenMark.Of).ToArray();
                    var d = new ScreenDef
                    {
                        Id = MiniJson.Str(g, "id"), Name = MiniJson.Str(g, "name"), Exe = MiniJson.Str(g, "exe"), Need = MiniJson.Str(g, "need") ?? "", On = MiniJson.Bool(g, false, "on"),
                        Fps = Math.Max(1, Math.Min(4, MiniJson.Num(g, 3, "fps"))), Confirm = Math.Max(2, Math.Min(5, (int)MiniJson.Num(g, 2, "confirm"))), Length = (int)MiniJson.Num(g, 0, "length"),
                        Want = (MiniJson.Arr(MiniJson.Get(g, "want")) ?? new List<object>()).OfType<string>().ToArray(),
                        Pages = (MiniJson.Arr(MiniJson.Get(g, "screens")) ?? new List<object>()).Select(p => new Page { Id = MiniJson.Str(p, "id"), Role = MiniJson.Str(p, "role") ?? "", Marks = Marks(p), Events = (MiniJson.Arr(MiniJson.Get(p, "events")) ?? new List<object>()).Select(e => (MiniJson.Str(e, "event"), Marks(e))).ToArray() }).ToArray(),
                        Counters = (MiniJson.Arr(MiniJson.Get(g, "counters")) ?? new List<object>()).Select(c => new Counter { Tag = MiniJson.Str(c, "event"), While = MiniJson.Str(c, "while"), Area = ScreenMark.Of(c) }).ToArray()
                    };
                    if (d.Id == null || d.Exe == null || d.Pages.Any(p => p.Marks.Length == 0 || p.Marks.Any(m => m.Tpl == null) || p.Events.Any(e => !ClipTags.Known(e.tag))) || d.Counters.Any(c => !ClipTags.Known(c.Tag) || d.Pages.All(p => p.Id != c.While))) throw new FormatException("빠진 칸");
                    l.Add(d);
                }
                catch (Exception ex) { Log.Write("화면 인식 정의를 읽지 못함 (" + MiniJson.Str(g, "id") + "): " + ex.Message); }
            return l;
        }

        static List<ScreenDef> _all;
        public static List<ScreenDef> All
        {
            get
            {
                if (_all != null) return _all;
                try
                {
                    string own = Path.Combine(AppSettings.AppDataDir, "screens.json"); string json;
                    if (File.Exists(own)) json = File.ReadAllText(own, Encoding.UTF8).TrimStart('\uFEFF');
                    else using (var s = typeof(ScreenDef).Assembly.GetManifestResourceStream("screens.json")) using (var r = new StreamReader(s, Encoding.UTF8)) json = r.ReadToEnd();
                    return _all = Parse(json);
                }
                catch (Exception ex) { Log.Write("화면 인식 정의를 읽지 못함: " + ex.Message); return _all = new List<ScreenDef>(); }
            }
        }

        /// <summary>이 게임을 녹화할 때 켤 정의 (자동 클립이 켜져 있고 · 정의가 완성돼 있고 · 16:9 일 때만)</summary>
        public static ScreenDef For(AppSettings s, string exe, int w, int h) => !s.AutoClip || string.IsNullOrEmpty(exe) ? null : All.FirstOrDefault(d => d.Ready && string.Equals(d.Exe, exe, StringComparison.OrdinalIgnoreCase) && Is16x9(w, h) && (GameDef.Get(d.Id)?.On(s) ?? true));

        // ── FFmpeg: 미리 보기처럼 녹화 화면에서 갈라 필요한 자리만 작게 ──
        public string Filter(bool hw, string fmt)
        {
            var b = Bounds(); string N(double v) => v.ToString("0.#####", CultureInfo.InvariantCulture);
            return "fps=" + N(Fps) + "," + (hw ? "hwdownload,format=" + fmt + "," : "") + $"crop=iw*{N(b.Width)}:ih*{N(b.Height)}:iw*{N(b.X)}:ih*{N(b.Y)}:exact=1,scale='min(640,iw)':-2:flags=area,format=yuvj420p";
        }
    }

    /// <summary>프레임을 받아 이벤트로. 같은 결과가 Confirm 장 이어질 때만 인정한다</summary>
    public sealed class ScreenReader
    {
        readonly ScreenDef _d; readonly Action<string, ClipSpan> _send; readonly Func<DateTime> _clock; readonly int _length;
        string _page, _cand; int _n; DateTime? _start; string _ev; int _evN; bool _sent;
        sealed class Cnt { public byte[] Stable, Next; public int N; }
        readonly Dictionary<ScreenDef.Counter, Cnt> _cnt = new Dictionary<ScreenDef.Counter, Cnt>();
        /// <summary>프레임 하나를 읽는 데 든 시간 (밀리초, 최근 평균)</summary>
        public double CostMs { get; private set; }

        public ScreenReader(ScreenDef d, Action<string, ClipSpan> send, Func<DateTime> clock = null, int length = 0) { _d = d; _send = send; _clock = clock ?? (() => DateTime.Now); _length = length > 0 ? length : d.Length; }

        public void Jpeg(byte[] jpg)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try { Frame(GrayFrame.FromJpeg(jpg, _d.Bounds())); } catch (Exception ex) { Log.Write("화면 인식 오류: " + ex.Message); }
            CostMs = CostMs * 0.9 + sw.Elapsed.TotalMilliseconds * 0.1;
        }

        public void Frame(GrayFrame f)
        {
            var p = _d.Pages.FirstOrDefault(x => x.Marks.All(m => m.In(f))); string id = p?.Id;
            if (id == _cand) _n++; else { _cand = id; _n = 1; }
            if (_n >= _d.Confirm && id != _page)
            {
                _page = id; _ev = null; _evN = 0; _sent = false;
                if (p?.Role == "play") { _start = _clock(); foreach (var c in _cnt.Values) c.Stable = null; }
            }
            if (p == null || _page != id) return;

            if (p.Events.Length > 0 && !_sent)
            {
                string t = p.Events.FirstOrDefault(e => e.marks.All(m => m.In(f))).tag;
                if (t != null && t == _ev) _evN++; else { _ev = t; _evN = t == null ? 0 : 1; }
                if (_evN >= _d.Confirm) { _sent = true; _send(t, Span(p)); if (p.Role == "result") _start = null; }
            }
            foreach (var c in _d.Counters.Where(c => c.While == id))
            {
                if (!_cnt.TryGetValue(c, out var s)) _cnt[c] = s = new Cnt();
                var now = f.Crop(c.Area.R, c.Area.W, c.Area.H); if (now == null) continue;
                if (s.Stable == null) { if (s.Next != null && GrayFrame.Match(now, s.Next) >= c.Area.Min) { if (++s.N >= _d.Confirm) { s.Stable = now; s.Next = null; } } else { s.Next = now; s.N = 1; } continue; }
                if (GrayFrame.Match(now, s.Stable) >= c.Area.Min) { s.Next = null; s.N = 0; continue; }
                if (s.Next != null && GrayFrame.Match(now, s.Next) >= c.Area.Min) s.N++; else { s.Next = now; s.N = 1; }
                if (s.N >= _d.Confirm) { s.Stable = now; s.Next = null; s.N = 0; _send(c.Tag, null); }
            }
        }

        ClipSpan Span(ScreenDef.Page p)
        {
            if (p.Role != "result" || _length <= 0) return null;
            var now = _clock(); var from = _start.HasValue && (now - _start.Value).TotalMinutes < 20 ? _start.Value.AddSeconds(-2) : now.AddSeconds(-_length);
            return new ClipSpan { From = from, Whole = true };
        }
    }
}
