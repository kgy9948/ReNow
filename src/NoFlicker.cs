// 창이 깨져 보이는 것(검은 화면 · 반쯤 그린 회색 칸)을 막는 공용 도구.
//  - CloakUntilPainted(form): 창을 처음 띄울 때 다 그릴 때까지 화면에 안 보이게(DWM cloak) 했다가 한 번에 보여 줌
//  - Freeze(control, work): 페이지 바꾸기 · 다시 만들기 동안 그리기를 멈췄다가 끝나면 한 번에 다시 그림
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

    /// <summary>그리기를 멈추고 work 를 한 뒤 한 번에 다시 그린다 (겹쳐 불러도 바깥 한 번만 그림)</summary>
    public static void Freeze(Control c, Action work)
    {
        if (c == null || c.IsDisposed || !c.IsHandleCreated || !c.Visible) { work(); return; }
        var h = c.Handle;
        SendMessage(h, WM_SETREDRAW, IntPtr.Zero, IntPtr.Zero);
        try { work(); }
        finally
        {
            if (!c.IsDisposed && c.IsHandleCreated)
            {
                SendMessage(c.Handle, WM_SETREDRAW, (IntPtr)1, IntPtr.Zero);
                RedrawWindow(c.Handle, IntPtr.Zero, IntPtr.Zero, RedrawAll);
            }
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
        if (f.IsHandleCreated) Cloak(f, true);
        try { show(); }
        finally { try { f.BeginInvoke(new Action(() => Reveal(f))); } catch { Reveal(f); } }
    }

    static void Reveal(Form f)
    {
        if (f.IsDisposed || !f.IsHandleCreated) return;
        RedrawWindow(f.Handle, IntPtr.Zero, IntPtr.Zero, RedrawAll);
        Cloak(f, false);
    }

    static void Cloak(Form f, bool on)
    {
        try { int v = on ? 1 : 0; DwmSetWindowAttribute(f.Handle, DWMWA_CLOAK, ref v, 4); } catch { }
    }
}
