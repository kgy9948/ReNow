// 부팅 애니메이션: 앱을 켤 때 작은 로고가 움직인 뒤 로고 자리에서 원이 열리며 실제 화면이 드러남.
//  - 앱마다 다른 부분은 BootScene.cs (NowKit/Boot/gen_boot.py 가 만듦). 이 파일은 모든 앱이 같음 (이름공간 없음)
//  - 창 안의 덮개라 새 창을 띄우지 않고 포커스도 건드리지 않음. 클릭 · 키를 누르면 바로 건너뜀
//  - 설정에서 껐거나 Windows 의 '애니메이션 효과' 를 끈 PC 에서는 나오지 않음
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal static class NowBoot
{
    /// <summary>켜고 끄기를 어디에 저장하는지 (앱이 정함). 기본은 켜짐</summary>
    public static Func<bool> Load = () => true;
    public static Action<bool> Save = v => { };
    public static bool Wanted { get { try { return Load(); } catch { return true; } } set { try { Save(value); } catch { } } }
    /// <summary>이 앱에 장면이 있는가 (없으면 설정 항목도 보이지 않음)</summary>
    public static bool Available => Scene != null;
    /// <summary>검수용 화면 찍기 중에는 나오지 않게 (NOWBOOT_TEST 를 준 때만 나옴)</summary>
    public static Func<bool> Quiet = () => false;

    internal static readonly BootLogo Scene = BootLogo.Find();
    static bool _played;
    static readonly HashSet<Form> _waiting = new HashSet<Form>();
    static readonly string TestDir = Environment.GetEnvironmentVariable("NOWBOOT_TEST");

    [DllImport("user32.dll")] static extern bool SystemParametersInfo(int a, int p, out bool v, int f);
    static bool MotionOk() { try { return !SystemParametersInfo(0x1042, 0, out bool on, 0) || on; } catch { return true; } }   // SPI_GETCLIENTAREAANIMATION

    /// <summary>창이 보이기 직전(첫 화면을 만든 뒤, Shown 에서)에 부름. 프로그램을 켤 때 한 번만 나옴.
    /// 알림 영역에서 숨은 채 시작했으면 처음 열 때. 끝나거나 나오지 않으면 done</summary>
    /// <param name="live">화면을 그림으로 뜰 수 없는 창(그래픽 카드로 그리는 게임): 창 위에 포커스를 받지 않는 투명 덮개를 얹음</param>
    /// <param name="back">바탕색 (기본 = 창의 BackColor)</param>
    public static void Play(Form form, Action done = null, bool live = false, Color? back = null)
    {
        if (_played || Scene == null || (TestDir == null && Quiet()) || !Wanted || !MotionOk() || form.WindowState == FormWindowState.Minimized || form.ClientSize.Width < 50)
        {
            if (Scene != null && !Wanted) _played = true;   // 꺼 둔 채 켰으면, 나중에 켜도 이번에는 안 나옴
            if (!_played || !Wanted) Test("skip scene=" + (Scene != null) + " wanted=" + Wanted + " motion=" + MotionOk());
            done?.Invoke(); return;
        }
        if (_waiting.Add(form))
        {
            form.VisibleChanged += (s, e) => { if (!_played && form.Visible && form.IsHandleCreated && !form.IsDisposed && !BootCover.Has(form)) Play(form, null, live, back); };
            form.Disposed += (s, e) => _waiting.Remove(form);
        }
        if (BootCover.Has(form)) return;
        try
        {
            bool ended = false;
            var c = new BootCover(form, Scene, live, back ?? form.BackColor, (full, cover) => { ended = true; if (full) _played = true; Test($"done full={full} ms={cover.Took} frames={cover.Frames}"); done?.Invoke(); });
            Test("play " + form.ClientSize); c.Start(TestDir);
            if (TestDir != null && Quiet()) for (var w = System.Diagnostics.Stopwatch.StartNew(); !ended && w.ElapsedMilliseconds < 5000;) { Application.DoEvents(); System.Threading.Thread.Sleep(1); }
        }
        catch (Exception ex) { _played = true; Test(ex.ToString()); done?.Invoke(); }
    }
    static void Test(string s) { if (TestDir != null) try { Directory.CreateDirectory(TestDir); File.AppendAllText(Path.Combine(TestDir, "boot.txt"), s + "\r\n"); } catch { } }
}

internal sealed class BootCover : Control
{
    const float OpenMs = 420, LogoDp = 76;
    readonly BootLogo _logo; readonly Form _form; readonly bool _live; readonly Bitmap _app; readonly Action<bool, BootCover> _done;
    readonly System.Windows.Forms.Timer _timer = new System.Windows.Forms.Timer { Interval = 10 };
    readonly System.Diagnostics.Stopwatch _sw = new System.Diagnostics.Stopwatch(), _all = new System.Diagnostics.Stopwatch();
    readonly float _dp; float _ms; bool _ended;
    public int Frames; public long Took => _all.ElapsedMilliseconds;

    [DllImport("user32.dll")] static extern int GetDpiForWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

    static readonly HashSet<Form> On = new HashSet<Form>();
    public static bool Has(Form f) => On.Contains(f);
    Layer _layer; Bitmap _buf;

    public BootCover(Form form, BootLogo logo, bool live, Color back, Action<bool, BootCover> done)
    {
        _form = form; _logo = logo; _live = live; _done = done;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.Opaque, true);
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false; BackColor = back; Bounds = form.ClientRectangle;
        try { _dp = Math.Max(96, GetDpiForWindow(form.Handle)) / 96f; } catch { _dp = 1; }
        if (!live) _app = Snap(form);
        if (live) { _buf = new Bitmap(Width, Height, PixelFormat.Format32bppPArgb); _layer = new Layer(this, form); _layer.Show(form); Push(); form.Move += OnChange; }
        else { form.Controls.Add(this); BringToFront(); }
        On.Add(form);
        _timer.Tick += (s, e) => Step();
        form.Resize += OnChange; form.VisibleChanged += OnChange; form.KeyDown += OnKey;
    }

    public void Start(string testDir) { if (testDir != null) Dump(testDir); _all.Start(); _timer.Start(); }

    /// <summary>창의 지금 모습을 그림으로</summary>
    static Bitmap Snap(Form f)
    {
        var at = f.PointToScreen(Point.Empty); var c = f.ClientRectangle;
        var bmp = new Bitmap(c.Width, c.Height, PixelFormat.Format32bppPArgb);
        using (var all = new Bitmap(f.Width, f.Height, PixelFormat.Format32bppRgb))
        {
            f.DrawToBitmap(all, new Rectangle(0, 0, f.Width, f.Height));
            using (var g = Graphics.FromImage(bmp)) { g.Clear(f.BackColor); g.DrawImageUnscaled(all, f.Left - at.X, f.Top - at.Y); }
        }
        // 제목 줄을 직접 그리는 창: 위 방식은 Windows 기본 캡션을 덧그림 → 그 자리만 앱이 그린 제목 줄로 바꿈
        int top = at.Y - f.Top < 8 ? f.Padding.Top : 0;
        if (top > 0)
            using (var bar = new Bitmap(c.Width, top, PixelFormat.Format32bppRgb))
            {
                using (var g = Graphics.FromImage(bar))
                {
                    g.Clear(f.BackColor); var dc = g.GetHdc();
                    try { SendMessage(f.Handle, 0x0317, dc, (IntPtr)(4 | 8)); } finally { g.ReleaseHdc(dc); }   // WM_PRINT: PRF_CLIENT | PRF_ERASEBKGND
                }
                using (var g = Graphics.FromImage(bmp))
                {
                    g.DrawImageUnscaled(bar, 0, 0);
                    // 제목 줄에 얹힌 컨트롤(단추 등)은 다시 그 위에
                    foreach (Control k in f.Controls) if (k.Visible && !(k is BootCover) && k.Top < top && k.Width > 0 && k.Height > 0)
                            using (var kb = new Bitmap(k.Width, k.Height, PixelFormat.Format32bppRgb)) { k.DrawToBitmap(kb, new Rectangle(0, 0, k.Width, k.Height)); g.DrawImageUnscaled(kb, k.Left, k.Top); }
                }
            }
        return bmp;
    }

    float Total => _logo.LogoMs + OpenMs;
    void Step()
    {
        // 켜는 중 바빠서 늦어져도 건너뛰지 않게 한 번에 최대 1/30초만 진행
        if (_sw.IsRunning) _ms += Math.Min((float)_sw.Elapsed.TotalMilliseconds, 33);
        _sw.Restart();
        if (!IsWindowEnabled(_form.Handle)) { End(true); return; }   // 처음 설정 같은 대화 상자가 열림
        if (_ms >= Total) { End(true); return; }
        if (_live) { Push(); return; }
        if (_ms < _logo.LogoMs) { int r = (int)(LogoDp * 1.6f * _dp); Invalidate(new Rectangle(Width / 2 - r, Height / 2 - r, r * 2, r * 2)); }
        else
        {
            Invalidate();
        }
        Update();
    }

    void OnChange(object s, EventArgs e) => End(_form.Visible && _form.WindowState != FormWindowState.Minimized && !_form.Disposing);
    void OnKey(object s, KeyEventArgs e) => End(true);
    protected override void OnMouseDown(MouseEventArgs e) => End(true);

    void Unhook() { _timer.Stop(); _form.Resize -= OnChange; _form.VisibleChanged -= OnChange; _form.KeyDown -= OnKey; if (_live) _form.Move -= OnChange; On.Remove(_form); }
    void End(bool full)
    {
        if (_ended) return; _ended = true; _all.Stop(); Unhook();
        if (_form.IsDisposed || _form.Disposing || !_form.IsHandleCreated) return;
        // 밑의 화면을 다 그린 뒤 한 번에 걷음 (직접 그리는 게임 창은 그냥 걷음)
        if (_live) _layer.Close(); else NoFlicker.Freeze(_form, () => _form.Controls.Remove(this));
        _form.BeginInvoke(new Action(() => { Dispose(); _done(full, this); }));
    }
    protected override void Dispose(bool disposing) { if (disposing) { Unhook(); _timer.Dispose(); _app?.Dispose(); _layer?.Dispose(); _buf?.Dispose(); } base.Dispose(disposing); }

    protected override void OnPaint(PaintEventArgs e) { Frames++; Render(e.Graphics, _ms); }

    // ── 게임용 투명 덮개 ──
    void Push() { Frames++; using (var g = Graphics.FromImage(_buf)) { g.Clear(Color.Transparent); Render(g, _ms); } _layer.Set(_buf); }
    sealed class Layer : Form
    {
        readonly BootCover _c;
        public Layer(BootCover c, Form f) { _c = c; FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; AutoScaleMode = AutoScaleMode.None; Bounds = new Rectangle(f.PointToScreen(Point.Empty), f.ClientSize); }
        protected override bool ShowWithoutActivation => true;
        protected override CreateParams CreateParams { get { var p = base.CreateParams; p.ExStyle |= 0x80000 | 0x8000000 | 0x80; return p; } }   // 층 · 포커스 안 가짐 · 작업 표시줄에 없음
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x21) { m.Result = (IntPtr)3; return; }   // 눌러도 앞으로 나오지 않음
            if (m.Msg == 0x201) { _c.End(true); return; }
            base.WndProc(ref m);
        }
        [StructLayout(LayoutKind.Sequential)] struct PT { public int X, Y; }
        [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr h, IntPtr dst, ref PT pos, ref PT size, IntPtr src, ref PT srcPos, int key, ref int blend, int flags);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        public void Set(Bitmap b)
        {
            IntPtr dc = CreateCompatibleDC(IntPtr.Zero), bmp = b.GetHbitmap(Color.FromArgb(0)), old = SelectObject(dc, bmp);
            var pos = new PT { X = Left, Y = Top }; var size = new PT { X = b.Width, Y = b.Height }; var zero = new PT(); int blend = 255 << 16 | 1 << 24;
            UpdateLayeredWindow(Handle, IntPtr.Zero, ref pos, ref size, dc, ref zero, 0, ref blend, 2);
            SelectObject(dc, old); DeleteObject(bmp); DeleteDC(dc);
        }
    }
    float Hole(float ms)
    {
        float open = BootLogo.InOut(BootLogo.Seg(ms, _logo.LogoMs, Total));
        return open <= 0 ? 0 : LogoDp * _dp * 0.3f + open * ((float)Math.Sqrt(Width * Width + Height * Height) / 2 + LogoDp * _dp * 0.2f);
    }

    void Render(Graphics g, float ms)
    {
        float cx = Width / 2f, cy = Height / 2f, size = LogoDp * _dp, u = size / 72f, hole = Hole(ms), open = BootLogo.InOut(BootLogo.Seg(ms, _logo.LogoMs, Total));
        using (var back = new SolidBrush(BackColor))
        {
            if (hole <= 0) g.FillRectangle(back, ClientRectangle);
            if (hole > 0)
            {
                if (_app != null) { g.CompositingMode = CompositingMode.SourceCopy; g.DrawImageUnscaled(_app, 0, 0); g.CompositingMode = CompositingMode.SourceOver; }
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var p = new GraphicsPath(FillMode.Alternate)) { p.AddRectangle(new RectangleF(-2, -2, Width + 4, Height + 4)); p.AddEllipse(cx - hole, cy - hole, hole * 2, hole * 2); g.FillPath(back, p); }
                using (var p = new Pen(BootLogo.A(_logo.Light, 0.95f * (1 - open)), Math.Max(1, u * 5 * (1 - open)))) 
                    for (int i = 0; i < (_logo.Rings ? 3 : 1); i++) { float h = hole + i * u * 9; p.Color = BootLogo.A(i == 0 ? _logo.Light : _logo.Dark, (0.95f - 0.28f * i) * (1 - open)); g.DrawEllipse(p, cx - h, cy - h, h * 2, h * 2); }   // 나이테처럼 퍼짐
            }
        }
        // 작은 로고: 톡 나타나고, 화면이 열릴 때 살짝 커지며 사라짐
        float leave = BootLogo.Seg(ms, _logo.LogoMs, _logo.LogoMs + OpenMs * 0.42f), alpha = BootLogo.Seg(ms, 0, 130) * (1 - leave);
        float scale = (0.7f + 0.3f * BootLogo.Back(BootLogo.Seg(ms, 0, 280))) * (1 + 0.25f * BootLogo.Out(leave));
        if (alpha <= 0) return;
        int box = (int)(size * 3.1f) / 2 * 2;
        using (var layer = new Bitmap(box, box, PixelFormat.Format32bppPArgb))
        {
            using (var l = Graphics.FromImage(layer))
            {
                l.SmoothingMode = SmoothingMode.AntiAlias; l.PixelOffsetMode = PixelOffsetMode.HighQuality;
                l.TranslateTransform(box / 2f, box / 2f); l.ScaleTransform(u * scale, u * scale); l.TranslateTransform(-54, -54);
                _logo.Draw(l, ms);
            }
            using (var ia = new ImageAttributes())
            {
                ia.SetColorMatrix(new ColorMatrix { Matrix33 = alpha });
                g.DrawImage(layer, new Rectangle((int)(cx - box / 2f), (int)(cy - box / 2f), box, box), 0, 0, box, box, GraphicsUnit.Pixel, ia);
            }
        }
    }

    /// <summary>(검수용) 로고 장면 6장 + 열리는 장면 + 끝을 한 그림으로</summary>
    void Dump(string dir)
    {
        Directory.CreateDirectory(dir);
        int c = (int)(200 * _dp); var at = new[] { 120f, 280, 440, 600, 760, 920 };
        using (var strip = new Bitmap(c * 6, c)) using (var full = new Bitmap(Width, Height))
        using (var s = Graphics.FromImage(strip)) using (var g = Graphics.FromImage(full))
        {
            for (int i = 0; i < 6; i++) { g.ResetTransform(); Render(g, at[i]); s.DrawImage(full, new Rectangle(i * c, 0, c, c), new Rectangle(Width / 2 - c / 2, Height / 2 - c / 2, c, c), GraphicsUnit.Pixel); }
            string n = DateTime.Now.Ticks.ToString(); strip.Save(Path.Combine(dir, n + "-logo.png"));
            if (_live) g.Clear(Color.Gray);
            Render(g, _logo.LogoMs + OpenMs * 0.55f); full.Save(Path.Combine(dir, n + "-open.png"));
        }
    }
}

/// <summary>로고 움직임. 부품 한 줄 = "종류|도형(SVG path, 아이콘 격자 108)|움직임;움직임…"
/// 종류: S 선 · F 채움 · W 뒤로 퍼지는 물결(도형 자리에 시작 시각).
/// 나이테 아이콘: T#RRGGBB 타일 모양과 바탕색 · #RRGGBB 그 색으로 채운 조각(짝수-홀수 채움). T 가 있으면 그러데이션 타일과 0.88 축소를 쓰지 않음.
/// 움직임: "속성 시작ms 끝ms 처음값 끝값 [빠르기]" — x y 이동 · r 회전 · s sx sy 크기 · a 투명도 · tr 선이 그려짐, "p x y" 중심점, "sh 시작 끝 세기" 따르릉, "bo 시작 끝 높이" 통통.
/// 빠르기: o(기본, 느려짐) · i · io · b(살짝 넘침) · l(일정). 끝나면 언제나 아이콘 그대로가 되게 만듦</summary>
internal sealed class BootLogo
{
    public Color Light, Dark; public float LogoMs; Part[] _parts; Part _tile;
    public bool Rings => _tile != null;
    sealed class Anim { public string K; public float A, B, From, To; public string Ease = "o"; }
    sealed class Part { public char Kind; public Color Col = Color.White; public GraphicsPath Path; public float Px = 54, Py = 54, At; public List<Anim> Anims = new List<Anim>(); }

    public static float Seg(float ms, float a, float b) => Math.Max(0, Math.Min(1, (ms - a) / (b - a)));
    public static float Out(float t) => 1 - (1 - t) * (1 - t) * (1 - t);
    public static float InOut(float t) => t < 0.5f ? 4 * t * t * t : 1 - (float)Math.Pow(-2 * t + 2, 3) / 2;
    public static float Back(float t) { const float s = 1.5f; t -= 1; return t * t * ((s + 1) * t + s) + 1; }
    public static Color A(Color c, float a) => Color.FromArgb((int)(255 * Math.Max(0, Math.Min(1, a))), c);
    static float Ease(string e, float t) => e == "l" ? t : e == "i" ? t * t * t : e == "io" ? InOut(t) : e == "b" ? Back(t) : Out(t);
    static float N(string s) => float.Parse(s, CultureInfo.InvariantCulture);

    public static BootLogo Find()
    {
        try
        {
            var t = typeof(BootLogo).Assembly.GetType("BootScene"); if (t == null) return null;
            const System.Reflection.BindingFlags f = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            return new BootLogo((int)t.GetField("Light", f).GetValue(null), (int)t.GetField("Dark", f).GetValue(null), (int)t.GetField("Ms", f).GetValue(null), (string[])t.GetField("Parts", f).GetValue(null));
        }
        catch { return null; }
    }
    BootLogo(int light, int dark, int ms, string[] parts)
    {
        Light = Color.FromArgb(255, Color.FromArgb(light)); Dark = Color.FromArgb(255, Color.FromArgb(dark)); LogoMs = ms;
        _parts = Array.ConvertAll(parts, line =>
        {
            var c = line.Split('|'); var p = new Part { Kind = c[0][0] };
            if (p.Kind == 'W') { p.At = N(c[1]); return p; }
            p.Path = SvgPath(c[1]);
            int hash = c[0].IndexOf('#');
            if (hash >= 0) { p.Col = Color.FromArgb(255, Color.FromArgb(int.Parse(c[0].Substring(hash + 1), NumberStyles.HexNumber))); p.Path.FillMode = FillMode.Alternate; }
            if (p.Kind == 'T') { _tile = p; return p; }
            foreach (var a in c[2].Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var w = a.Trim().Split(' ');
                if (w[0] == "p") { p.Px = N(w[1]); p.Py = N(w[2]); }
                else p.Anims.Add(new Anim { K = w[0], A = N(w[1]), B = N(w[2]), From = N(w[3]), To = w.Length > 4 ? N(w[4]) : 0, Ease = w.Length > 5 ? w[5] : "o" });
            }
            return p;
        });
    }

    public void Draw(Graphics g, float ms)
    {
        foreach (var w in _parts)
        {
            if (w.Kind != 'W') continue;
            float k = Seg(ms, w.At, w.At + 330); if (k <= 0 || k >= 1) continue;
            float r = 36 + 30 * Out(k);
            using (var p = new Pen(A(Light, 0.7f * (1 - k)), 4.5f * (1 - k * 0.6f))) using (var q = _tile == null ? Round(54 - r, 54 - r, r * 2, 16 + (r - 36) * 0.9f) : (GraphicsPath)_tile.Path.Clone())
            {
                if (_tile != null) using (var m = new Matrix(r / 36, 0, 0, r / 36, 54 - 54 * r / 36, 54 - 54 * r / 36)) q.Transform(m);
                g.DrawPath(p, q);
            }
        }
        if (_tile != null) using (var b = new SolidBrush(_tile.Col)) g.FillPath(b, _tile.Path);
        else using (var tile = Round(18, 18, 72, 16)) using (var b = new LinearGradientBrush(new PointF(17, 17), new PointF(91, 91), Light, Dark)) g.FillPath(b, tile);
        var all = g.Save();
        if (_tile == null) { g.SetClip(new RectangleF(18, 18, 72, 72)); g.TranslateTransform(54, 54); g.ScaleTransform(0.88f, 0.88f); g.TranslateTransform(-54, -54); }
        foreach (var p in _parts)
        {
            if (p.Kind == 'W' || p.Kind == 'T') continue;
            float x = 0, y = 0, r = 0, sx = 1, sy = 1, a = 1, tr = 1;
            foreach (var n in p.Anims)
            {
                float t = Seg(ms, n.A, n.B), v = n.From + (n.To - n.From) * Ease(n.Ease, t);
                switch (n.K)
                {
                    case "x": x += v; break; case "y": y += v; break; case "r": r += v; break;
                    case "s": sx *= v; sy *= v; break; case "sx": sx *= v; break; case "sy": sy *= v; break;
                    case "a": a *= v; break; case "tr": tr *= v; break;
                    case "sh": if (t > 0 && t < 1) r += (float)Math.Sin((ms - n.A) / 1000 * Math.PI * 22) * n.From * (1 - t); break;
                    case "bo": if (t > 0 && t < 1) y -= (float)Math.Abs(Math.Sin(t * Math.PI * 2)) * n.From * (1 - t); break;
                }
            }
            if (a <= 0.004f || tr <= 0.002f || Math.Abs(sx) < 0.01f || Math.Abs(sy) < 0.01f) continue;
            var keep = g.Save();
            if (_tile != null && (x != 0 || y != 0)) g.SetClip(_tile.Path);   // 밖에서 들어오는 동안만 자름 (GDI+ 의 자르기는 가장자리가 거침)
            g.TranslateTransform(p.Px + x, p.Py + y); g.RotateTransform(r); g.ScaleTransform(sx, sy); g.TranslateTransform(-p.Px, -p.Py);
            if (p.Kind == 'F' || p.Kind == '#') using (var b = new SolidBrush(A(p.Col, a))) g.FillPath(b, p.Path);
            else
                using (var pen = new Pen(A(Color.White, a), 6) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                    if (tr >= 1) g.DrawPath(pen, p.Path); else using (var part = Trim(p.Path, tr)) g.DrawPath(pen, part);
            g.Restore(keep);
        }
        g.Restore(all);
    }

    static GraphicsPath Round(float x, float y, float w, float r)
    {
        var p = new GraphicsPath(); float d = r * 2;
        p.AddArc(x, y, d, d, 180, 90); p.AddArc(x + w - d, y, d, d, 270, 90); p.AddArc(x + w - d, y + w - d, d, d, 0, 90); p.AddArc(x, y + w - d, d, d, 90, 90); p.CloseFigure(); return p;
    }

    /// <summary>선의 앞부분 k 만큼 (여러 토막이면 토막마다 함께)</summary>
    static GraphicsPath Trim(GraphicsPath src, float k)
    {
        var r = new GraphicsPath();
        using (var f = (GraphicsPath)src.Clone())
        {
            f.Flatten(null, 0.1f); var pts = f.PathPoints; var ty = f.PathTypes;
            for (int i = 0; i < pts.Length;)
            {
                int j = i + 1; while (j < pts.Length && (ty[j] & 7) != 0) j++;
                var q = new List<PointF>(); for (int n = i; n < j; n++) q.Add(pts[n]); if ((ty[j - 1] & 0x80) != 0) q.Add(pts[i]);
                float len = 0; for (int n = 1; n < q.Count; n++) len += D(q[n - 1], q[n]);
                float left = len * k; var o = new List<PointF> { q[0] };
                for (int n = 1; n < q.Count && left > 0; n++) { float d = D(q[n - 1], q[n]); if (d <= 0) continue; float t = Math.Min(1, left / d); o.Add(new PointF(q[n - 1].X + (q[n].X - q[n - 1].X) * t, q[n - 1].Y + (q[n].Y - q[n - 1].Y) * t)); left -= d; }
                if (o.Count > 1) { r.StartFigure(); r.AddLines(o.ToArray()); }
                i = j;
            }
        }
        return r;
    }
    static float D(PointF a, PointF b) => (float)Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    static GraphicsPath SvgPath(string d)
    {
        var g = new GraphicsPath(FillMode.Winding); int i = 0; char c = 'M'; float x = 0, y = 0, x0 = 0, y0 = 0;
        Func<bool> more = () => { while (i < d.Length && (d[i] == ' ' || d[i] == ',')) i++; return i < d.Length && !char.IsLetter(d[i]); };
        Func<float> num = () => { more(); int s = i; if (d[i] == '-') i++; while (i < d.Length && (char.IsDigit(d[i]) || d[i] == '.')) i++; return N(d.Substring(s, i - s)); };
        while (true)
        {
            if (!more()) { if (i >= d.Length) break; c = d[i++]; if (c == 'z' || c == 'Z') { g.CloseFigure(); x = x0; y = y0; continue; } }
            bool rel = char.IsLower(c); float bx = rel ? x : 0, by = rel ? y : 0;
            switch (char.ToUpperInvariant(c))
            {
                case 'M': x = bx + num(); y = by + num(); x0 = x; y0 = y; g.StartFigure(); c = rel ? 'l' : 'L'; break;
                case 'L': { float a = bx + num(), b = by + num(); g.AddLine(x, y, a, b); x = a; y = b; break; }
                case 'H': { float a = bx + num(); g.AddLine(x, y, a, y); x = a; break; }
                case 'V': { float b = by + num(); g.AddLine(x, y, x, b); y = b; break; }
                case 'C': { float a = bx + num(), b = by + num(), e = bx + num(), f = by + num(), h = bx + num(), k = by + num(); g.AddBezier(x, y, a, b, e, f, h, k); x = h; y = k; break; }
                case 'A':
                    {
                        double rx = num(), ry = num(); num(); bool large = num() != 0, sweep = num() != 0; float a = bx + num(), b = by + num();
                        // 끝점 → 중심 (기울기 0 만 씀)
                        double dx = (x - a) / 2, dy = (y - b) / 2, l = dx * dx / (rx * rx) + dy * dy / (ry * ry); if (l > 1) { rx *= Math.Sqrt(l); ry *= Math.Sqrt(l); }
                        double q = rx * rx * dy * dy + ry * ry * dx * dx, m = q <= 0 ? 0 : Math.Sqrt(Math.Max(0, (rx * rx * ry * ry - q) / q)) * (large == sweep ? -1 : 1);
                        double ux = m * rx * dy / ry, uy = -m * ry * dx / rx, ox = ux + (x + a) / 2, oy = uy + (y + b) / 2;
                        double t0 = Math.Atan2((dy - uy) / ry, (dx - ux) / rx), t1 = Math.Atan2((-dy - uy) / ry, (-dx - ux) / rx), dt = t1 - t0;
                        if (sweep && dt < 0) dt += Math.PI * 2; if (!sweep && dt > 0) dt -= Math.PI * 2;
                        int n = Math.Max(1, (int)Math.Ceiling(Math.Abs(dt) / (Math.PI / 2) - 1e-6)); double st = dt / n, h = 4.0 / 3 * Math.Tan(st / 4);
                        for (int s = 0; s < n; s++, t0 += st)
                        {
                            double c0 = Math.Cos(t0), s0 = Math.Sin(t0), c1 = Math.Cos(t0 + st), s1 = Math.Sin(t0 + st);
                            g.AddBezier((float)(ox + rx * c0), (float)(oy + ry * s0), (float)(ox + rx * (c0 - h * s0)), (float)(oy + ry * (s0 + h * c0)), (float)(ox + rx * (c1 + h * s1)), (float)(oy + ry * (s1 - h * c1)), (float)(ox + rx * c1), (float)(oy + ry * s1));
                        }
                        x = a; y = b; break;
                    }
                default: throw new FormatException(d);
            }
        }
        return g;
    }
}
