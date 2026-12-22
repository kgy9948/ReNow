// 창이 깨져 보이는 것(검은 화면 · 반쯤 그린 회색 칸)을 막는 공용 도구.
//  - CloakUntilPainted(form): 창을 처음 띄울 때 다 그릴 때까지 화면에 안 보이게(DWM cloak) 했다가 한 번에 보여 줌
//  - Freeze(control, work): 페이지 바꾸기 · 다시 만들기 동안 앞 화면을 덮어 두었다가 다 그린 뒤 한 번에 걷음
// 이름공간 없이 두어 모든 앱(NowKit · DeckNow · ReNow · ClaNotiNow · RemoteNow)에 같은 파일을 넣는다.
using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal static class NoFlicker
{
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool RedrawWindow(IntPtr h, IntPtr rect, IntPtr rgn, uint flags);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);

    const int WM_SETREDRAW = 0x000B;
    // RDW_INVALIDATE | RDW_ERASE | RDW_FRAME | RDW_ALLCHILDREN | RDW_UPDATENOW
    const uint RedrawAll = 0x0001 | 0x0004 | 0x0400 | 0x0080 | 0x0100;
    const int DWMWA_CLOAK = 13;
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint flags);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out RECT r, int size);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h, ref PT p);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateWindowEx(int ex, string cls, string text, uint style, int x, int y, int w, int h, IntPtr owner, IntPtr menu, IntPtr inst, IntPtr p);
    [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr h, IntPtr dst, ref PT pos, ref PT size, IntPtr src, ref PT srcPos, int key, ref int blend, int flags);
    [DllImport("user32.dll")] static extern bool GetLayeredWindowAttributes(IntPtr h, out int key, out byte alpha, out int flags);
    [DllImport("user32.dll")] static extern int SetWindowRgn(IntPtr h, IntPtr rgn, bool redraw);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int w, int h);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr d, int x, int y, int w, int h, IntPtr s, int sx, int sy, int rop);
    [DllImport("gdi32.dll")] static extern IntPtr CreateRoundRectRgn(int l, int t, int r, int b, int w, int h);
    [DllImport("gdi32.dll")] static extern bool GdiFlush();
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] struct PT { public int X, Y; }
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int RegisterWindowMessage(string s);
    [DllImport("user32.dll")] static extern bool ChangeWindowMessageFilter(int msg, uint flag);
    static readonly System.Collections.Generic.Dictionary<Form, Action> _onReveal = new System.Collections.Generic.Dictionary<Form, Action>();

    static IntPtr _curtain;
    /// <summary>지금 가림막이 떠 있는가 (DevFlicker 측정용)</summary>
    public static bool CurtainUp => _curtain != IntPtr.Zero;

    /// <summary>가림막: 지금 보이는 그림을 그대로 담은 창을 h 위에 덮는다. 밑에서 새 화면을 다 그린 뒤 걷으면 한 번에 바뀌어 보임.
    /// (가림막이 없으면 안쪽 칸이 하나씩 그려지는 모습이 수십 번 · 최대 100ms 보임 — DevFlicker 로 잰 값)</summary>
    static bool RaiseCurtain(IntPtr h)
    {
        if (_curtain != IntPtr.Zero) return false;
        IntPtr dc = IntPtr.Zero, mem = IntPtr.Zero, bmp = IntPtr.Zero, old = IntPtr.Zero, win = IntPtr.Zero;
        try
        {
            var root = GetAncestor(h, 2);
            if (root == IntPtr.Zero || !IsWindowVisible(h) || IsIconic(root) || !GetClientRect(h, out var c) || c.R <= 0 || c.B <= 0) return false;
            var size = new PT { X = c.R, Y = c.B }; var pos = new PT(); var zero = new PT();
            ClientToScreen(h, ref pos);
            dc = GetDC(h); mem = CreateCompatibleDC(dc); bmp = CreateCompatibleBitmap(dc, c.R, c.B); old = SelectObject(mem, bmp);
            // GetDC(h) 는 안쪽 칸이 있는 자리도 화면에 보이는 그대로 읽는다 (WS_CLIPCHILDREN 은 그릴 때만 잘라냄)
            if (!BitBlt(mem, 0, 0, c.R, c.B, dc, 0, 0, 0x00CC0020)) return false;
            // 층 · 클릭 통과 · 포커스 안 가짐 · 작업 표시줄에 없음
            win = CreateWindowEx(0x00080000 | 0x20 | 0x08000000 | 0x80, "Static", null, 0x80000000 | 0x08000000, pos.X, pos.Y, c.R, c.B, root, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            if (win == IntPtr.Zero) return false;
            byte alpha = 255;
            if (GetLayeredWindowAttributes(root, out _, out var al, out var fl) && (fl & 2) != 0) alpha = al;   // 반투명 창이면 똑같이
            if (!IsZoomed(root) && DwmGetWindowAttribute(root, 9, out var wr, 16) == 0 && wr.R > wr.L)
            {
                // 창의 맨 위 1픽셀(DWM 테두리)과 Windows 11 의 둥근 모서리는 가리지 않음 (색이 미세하게 달라 깜빡여 보임)
                bool round = Environment.OSVersion.Version.Build >= 22000;
                int r = round ? 20 * Math.Max(96, DpiOf(root)) / 96 : 0;
                SetWindowRgn(win, CreateRoundRectRgn(wr.L - pos.X + 1, wr.T - pos.Y + 1, wr.R - pos.X, wr.B - pos.Y, r, r), false);
            }
            int blend = alpha << 16;   // AC_SRC_OVER · 전체 투명도
            if (!UpdateLayeredWindow(win, IntPtr.Zero, ref pos, ref size, mem, ref zero, 0, ref blend, 2)) return false;
            var above = GetWindow(root, 3);   // 이 창 바로 위에 (다른 창을 덮지 않게)
            SetWindowPos(win, above, 0, 0, 0, 0, 0x0053);   // NOSIZE|NOMOVE|NOACTIVATE|SHOWWINDOW
            _curtain = win; win = IntPtr.Zero;
            return true;
        }
        catch { return false; }
        finally
        {
            if (win != IntPtr.Zero) DestroyWindow(win);
            if (old != IntPtr.Zero) SelectObject(mem, old);
            if (bmp != IntPtr.Zero) DeleteObject(bmp);
            if (mem != IntPtr.Zero) DeleteDC(mem);
            if (dc != IntPtr.Zero) ReleaseDC(h, dc);
        }
    }
    [StructLayout(LayoutKind.Sequential)] struct MSG { public IntPtr h; public int m; public IntPtr w, l; public uint t; public PT p; public int x; }
    [DllImport("user32.dll", EntryPoint = "PeekMessageW")] static extern bool PeekMessage(out MSG m, IntPtr h, uint from, uint to, uint remove);
    [DllImport("user32.dll", EntryPoint = "DispatchMessageW")] static extern IntPtr DispatchMessage(ref MSG m);
    /// <summary>밀려 있는 그리기(메뉴 · 목록 머리글 등)를 가림막 밑에서 끝냄. 그리기 신호만 처리하므로 다른 동작은 끼어들지 않음</summary>
    static void PaintPending()
    {
        for (int i = 0; i < 200 && PeekMessage(out var m, IntPtr.Zero, 0x000F, 0x000F, 1); i++) DispatchMessage(ref m);
    }
    /// <summary>work 가 BeginInvoke 로 미뤄 둔 배치(나눔 칸 너비 등)까지 끝난 뒤에 걷음. 그 사이 대화 상자가 열려도 0.15초 안에는 꼭 걷음</summary>
    static void DropSoon(Control c)
    {
        var mine = _curtain; bool done = false; System.Windows.Forms.Timer t = null;
        Action drop = () => { if (done) return; done = true; t?.Dispose(); if (_curtain != mine) return; PaintPending(); DropCurtain(); };
        if (c == null || c.IsDisposed || !c.IsHandleCreated) { drop(); return; }
        t = new System.Windows.Forms.Timer { Interval = 150 }; t.Tick += (s, e) => drop(); t.Start();
        try { c.BeginInvoke(drop); } catch { drop(); }
    }
    static void DropCurtain() { try { GdiFlush(); } catch { } var w = _curtain; if (w != IntPtr.Zero) DestroyWindow(w); _curtain = IntPtr.Zero; }
    [DllImport("user32.dll")] static extern int GetDpiForWindow(IntPtr h);
    static int DpiOf(IntPtr h) { try { return GetDpiForWindow(h); } catch { return 96; } }

    /// <summary>탐색기가 다시 시작되면(화면 배율 · 모니터가 바뀔 때도) 알림 영역 아이콘을 다시 넣어야 하는데,
    /// 관리자 권한으로 켜진 앱에는 Windows 가 그 신호를 막는다 → 받게 함. 알림 영역 아이콘을 만드는 앱은 한 번 부를 것</summary>
    public static void KeepTrayIcon(NotifyIcon icon = null)
    {
        try { ChangeWindowMessageFilter(RegisterWindowMessage("TaskbarCreated"), 1); } catch { }
        // 끝날 때 아이콘을 꼭 지움 (안 지우면 유령 아이콘이 남았다가 마우스를 대면 사라짐 — 업데이트 · 다시 시작 때 두 개로 보임)
        if (icon != null) Application.ApplicationExit += (s, e) => { try { icon.Visible = false; icon.Dispose(); } catch { } };
    }

    /// <summary>창이 다 그려져 보이게 된 바로 뒤에 한 번 (옛 창을 닫을 때 씀 — 창이 사라졌다 나타나는 틈이 없게)</summary>
    public static void WhenRevealed(Form f, Action a) => _onReveal[f] = a;
    /// <summary>f 를 other 바로 뒤에 놓음 (포커스는 그대로)</summary>
    public static void PlaceBehind(Form f, IntPtr other) => SetWindowPos(f.Handle, other, 0, 0, 0, 0, 0x0013);
    static readonly System.Collections.Generic.HashSet<Form> _keepHidden = new System.Collections.Generic.HashSet<Form>();
    /// <summary>곧 닫을 창을 안 보이게 (다시 보이지 않음)</summary>
    public static void HideForGood(Form f)
    {
        if (f == null || !f.IsHandleCreated) return;
        if (_keepHidden.Add(f)) f.Disposed += (s, e) => _keepHidden.Remove(f);
        Cloak(f, true);
    }
    /// <summary>알림 영역으로 시작할 때: 창이 한순간 번쩍 보였다 사라지지 않게 숨긴 채로 닫아 둠</summary>
    public static void HideAtStart(Form f)
    {
        _keepHidden.Add(f);
        f.BeginInvoke(new Action(() => { f.Hide(); _keepHidden.Remove(f); if (!f.IsDisposed && f.IsHandleCreated) Cloak(f, false); }));
    }

    /// <summary>그리기를 멈추고 work 를 한 뒤 한 번에 다시 그린다 (겹쳐 불러도 바깥 한 번만 그림)</summary>
    /// <param name="cover">가릴 범위 (기본 = c). 왼쪽 메뉴처럼 c 밖도 함께 바뀌면 창 전체를 줄 것</param>
    public static void Freeze(Control c, Action work, Control cover = null)
    {
        if (c == null || c.IsDisposed || !c.IsHandleCreated || !c.Visible) { work(); return; }
        var h = c.Handle;
        bool curtain = RaiseCurtain((cover ?? c).Handle);
        // 창 자체에 WM_SETREDRAW 를 쓰면 그동안 창이 '안 보이는 창' 이 되어 클릭 · 포커스가 뒤 창으로 샘 → 가림막이 있으면 안 씀
        bool top = c is Form && (curtain || CurtainUp);
        if (!top) SendMessage(h, WM_SETREDRAW, IntPtr.Zero, IntPtr.Zero);
        try { work(); }
        finally
        {
            if (!c.IsDisposed && c.IsHandleCreated)
            {
                if (!top) SendMessage(c.Handle, WM_SETREDRAW, (IntPtr)1, IntPtr.Zero);
                RedrawWindow(c.Handle, IntPtr.Zero, IntPtr.Zero, RedrawAll);
            }
            if (curtain) DropSoon(cover ?? c);
        }
    }

    /// <summary>창을 처음 띄울 때: 내용이 다 그려질 때까지 숨겨 둔다. Shown 처리기들(첫 페이지 만들기)이 끝난 뒤 보여 줌.</summary>
    public static void CloakUntilPainted(Form f)
    {
        bool shown = false;
        f.HandleCreated += (s, e) =>
        {
            if (shown) return;   // 나중에 창 핸들을 다시 만들 때는 숨기지 않음
            Cloak(f, true);
            // 안전장치: 무슨 일이 있어도 2초 뒤엔 보이게
            var t = new System.Windows.Forms.Timer { Interval = 2000 };
            t.Tick += (s2, e2) => { t.Stop(); t.Dispose(); Reveal(f); };
            t.Start();
        };
        f.Shown += (s, e) =>
        {
            shown = true;
            try { f.BeginInvoke(new Action(() => Reveal(f))); } catch { Reveal(f); }
        };
    }

    /// <summary>숨겨 둔(트레이) 창을 다시 띄울 때: 숨긴 채 띄우고 다 그린 뒤 한 번에 보여 줌</summary>
    public static void ShowSmooth(Form f, Action show)
    {
        if (f == null || f.IsDisposed) return;
        if (f.Visible) { show(); return; }   // 이미 보이는 창은 숨겼다 보이면 오히려 깜빡임
        if (f.IsHandleCreated) Cloak(f, true);
        try { show(); }
        finally { try { f.BeginInvoke(new Action(() => Reveal(f))); } catch { Reveal(f); } }
    }

    static void Reveal(Form f)
    {
        if (!f.IsDisposed && f.IsHandleCreated && !_keepHidden.Contains(f))
        {
            RedrawWindow(f.Handle, IntPtr.Zero, IntPtr.Zero, RedrawAll);
            Cloak(f, false);
        }
        if (_onReveal.TryGetValue(f, out var a)) { _onReveal.Remove(f); a(); }
    }

    static void Cloak(Form f, bool on)
    {
        try { int v = on ? 1 : 0; DwmSetWindowAttribute(f.Handle, DWMWA_CLOAK, ref v, 4); } catch { }
    }
}
