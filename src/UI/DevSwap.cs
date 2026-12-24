using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ReplayLite.UI
{
    /// <summary>
    /// 개발용 (--shot 폴더 --shot-pages swap): 창을 다시 만들 때 창이 사라지는 틈 · 포커스를 가져가는지,
    /// 페이지를 바꿀 때 덜 그린 모습이 보이는지를 재서 swap.txt 로 남긴다. 포커스 없이 잠깐 뜬다 (페이지 시험은 완전히 투명하게).
    /// </summary>
    static class DevSwap
    {
        delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc p, IntPtr l);
        [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int a, out int v, int size);
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr d, int x, int y, int w, int h, IntPtr s, int sx, int sy, int rop);

        static readonly int Pid = Process.GetCurrentProcess().Id;
        static int Shown()
        {
            int n = 0;
            EnumWindows((h, l) =>
            {
                GetWindowThreadProcessId(h, out int p); if (p != Pid || !IsWindowVisible(h)) return true;
                var sb = new StringBuilder(16); GetWindowText(h, sb, 16); if (sb.ToString() != "Rewynd") return true;
                if (DwmGetWindowAttribute(h, 14, out int c, 4) == 0 && c != 0) return true;
                n++; return true;
            }, IntPtr.Zero);
            return n;
        }

        /// <summary>work 를 하는 동안 다른 스레드에서 '보이는 창이 없는 시간' 과 앞 창이 이 프로그램으로 바뀌었는지를 잰다</summary>
        static async Task<string> Watch(string name, Action work, int ms = 1500)
        {
            bool stop = false, focus = false; double gap = 0, worst = 0; int most = 0, n = 0;
            var t = new Thread(() =>
            {
                var sw = Stopwatch.StartNew(); double from = -1;
                while (!Volatile.Read(ref stop))
                {
                    int c = Shown(); double now = sw.Elapsed.TotalMilliseconds; n++; most = Math.Max(most, c);
                    if (c == 0) { if (from < 0) from = now; worst = Math.Max(worst, now - from); } else if (from >= 0) { gap += now - from; from = -1; }
                    GetWindowThreadProcessId(Native.GetForegroundWindow(), out int p); if (p == Pid) focus = true;
                }
                if (from >= 0) gap += sw.Elapsed.TotalMilliseconds - from;
            }) { IsBackground = true };
            t.Start(); await Task.Delay(100); work(); await Task.Delay(ms); Volatile.Write(ref stop, true); t.Join();
            return $"{name}: 창이 없던 시간 {gap:0}ms (한 번에 최대 {worst:0}ms) · 동시에 보인 창 최대 {most} · 끝난 뒤 {Shown()} · 포커스 가져감 {focus} · 표본 {n}";
        }

        /// <summary>페이지를 바꾸는 동안 화면에 나온 그림 중 앞 화면도 새 화면도 아닌 것의 수</summary>
        static async Task<string> Flicker(string name, MainForm f, string page, bool raw = false)
        {
            var r = f.ClientRectangle; var hwnd = f.Handle;
            var seen = new List<KeyValuePair<double, long>>(); bool stop = false; int n = 0;
            var t = new Thread(() =>
            {
                var sw = Stopwatch.StartNew(); long last = 0; var buf = new int[r.Width * r.Height];
                using (var b = new Bitmap(r.Width, r.Height, System.Drawing.Imaging.PixelFormat.Format32bppRgb)) using (var g = Graphics.FromImage(b))
                {
                    var wdc = GetDC(hwnd);
                    while (!Volatile.Read(ref stop))
                    {
                        // 가림막이 떠 있는 동안 사람 눈에는 앞 화면 그대로
                        bool hid = NoFlicker.CurtainUp && !raw;
                        var dc = g.GetHdc(); BitBlt(dc, 0, 0, r.Width, r.Height, wdc, 0, 0, 0x00CC0020); g.ReleaseHdc(dc); n++;
                        if (hid || (NoFlicker.CurtainUp && !raw)) continue;
                        var d = b.LockBits(new Rectangle(Point.Empty, r.Size), System.Drawing.Imaging.ImageLockMode.ReadOnly, b.PixelFormat); Marshal.Copy(d.Scan0, buf, 0, buf.Length); b.UnlockBits(d);
                        long h = 17; for (int i = 0; i < buf.Length; i += 3) h = h * 31 + (buf[i] & 0xFFFFFF);
                        if (h != last) { seen.Add(new KeyValuePair<double, long>(sw.Elapsed.TotalMilliseconds, h)); last = h; }
                    }
                    ReleaseDC(hwnd, wdc);
                }
            }) { IsBackground = true, Priority = ThreadPriority.AboveNormal };
            t.Start(); await Task.Delay(200); f.ShowPage(page); await Task.Delay(500); Volatile.Write(ref stop, true); t.Join();
            int mid = Math.Max(0, seen.Count - 2);
            return $"{name}: 중간 모습 {mid}번 · {(mid > 0 ? seen[seen.Count - 1].Key - seen[1].Key : 0):0}ms · 표본 {n}";
        }

        public static async Task Run(TrayApp app, string dir)
        {
            var sb = new StringBuilder(); void W(string s) { sb.AppendLine(s); File.WriteAllText(Path.Combine(dir, "swap.txt"), sb.ToString(), new UTF8Encoding(true)); }
            float keep = T.MonScale;
            try
            {
                var wa = Screen.AllScreens.OrderBy(s => s.Primary).First().WorkingArea;
                var at = new Rectangle(wa.X + 20, wa.Y + 20, Math.Min(1000, wa.Width - 40), Math.Min(700, wa.Height - 40));
                string Fg() { var h = Native.GetForegroundWindow(); GetWindowThreadProcessId(h, out int p); return p == Pid ? "이 프로그램" : "다른 창"; }
                W("시작 전 앞 창: " + Fg());
                app.OpenFormQuiet("theme", at); W("띄운 직후 앞 창: " + Fg()); await Task.Delay(1500); W("1.5초 뒤 앞 창: " + Fg());
                W(await Watch("가만히", () => { }, 500));
                // 비교용: 옛 방식 (닫고 나서 만들기)
                W(await Watch("옛 방식", () => { var o = app.CurrentForm; o.RebuildRequested = true; o.Close(); o.Dispose(); app.OpenFormQuiet("theme", at); }));
                W(await Watch("다시 만들기", () => app.RebuildForm(app.CurrentForm, "theme", null)));
                W("앞 창: " + Fg()); W(await Watch("연달아 세 번", () => { for (int i = 0; i < 3; i++) app.RebuildForm(app.CurrentForm, "theme", null); }));
                app.CurrentForm.NoActivateOnShow = true; app.CurrentForm.WindowState = FormWindowState.Maximized; app.CurrentForm.NoActivateOnShow = false; await Task.Delay(500);
                W(await Watch("최대화", () => app.RebuildForm(app.CurrentForm, "theme", null)) + " · 상태 " + app.CurrentForm.WindowState + " · 원래 크기 " + app.CurrentForm.RestoreBounds);
                app.CurrentForm.NoActivateOnShow = true; app.CurrentForm.WindowState = FormWindowState.Normal; app.CurrentForm.NoActivateOnShow = false; await Task.Delay(500);
                // 최소화: 바로 만들지 않고 다시 펼 때 한 번
                var m = app.CurrentForm; m.WindowState = FormWindowState.Minimized; await Task.Delay(300);
                app.RebuildForm(m, "theme", null); app.RebuildForm(m, "theme", null); await Task.Delay(500);
                W($"최소화: 그대로 둠 {app.CurrentForm == m && m.WindowState == FormWindowState.Minimized}");
                m.NoActivateOnShow = true; m.WindowState = FormWindowState.Normal; await Task.Delay(1200);
                W($"최소화 → 폄: 새 창 {app.CurrentForm != m} · 옛 창 닫힘 {m.IsDisposed} · 보이는 창 {Shown()} · 상태 {app.CurrentForm.WindowState} {app.CurrentForm.Bounds}");

                // 배율: 잠깐 왔다 가면 그대로, 정말 다르면 한 번만
                IntPtr rc = Marshal.AllocHGlobal(16); int dpi = ThemedForm.WindowDpi(app.CurrentForm.Handle);
                void Dpi(int v) { var b = app.CurrentForm.Bounds; Marshal.Copy(new[] { b.Left, b.Top, b.Right, b.Bottom }, 0, rc, 4); SendMessage(app.CurrentForm.Handle, 0x02E0, (IntPtr)(v | v << 16), rc); }
                var c0 = app.CurrentForm; var size = c0.Size;
                W(await Watch("배율 왔다 갔다", () => { for (int i = 0; i < 5; i++) { Dpi(dpi * 3 / 2); Dpi(dpi); } }, 900) + $" · 다시 안 만듦 {app.CurrentForm == c0} · 크기 그대로 {app.CurrentForm.Size == size}");
                int made = 0; T.MonScale = dpi / (float)T.SystemDpi * 1.5f; var last = app.CurrentForm;
                W(await Watch("배율 정말 바뀜", () =>
                {
                    for (int i = 0; i < 4; i++) Dpi(dpi);
                    var t = new System.Windows.Forms.Timer { Interval = 15 }; t.Tick += (s, e) => { if (app.CurrentForm != last) { last = app.CurrentForm; made++; } }; t.Start();
                    Task.Delay(1300).ContinueWith(_ => t.Dispose(), TaskScheduler.FromCurrentSynchronizationContext());
                }) + $" · 새로 만든 횟수 {made}");
                Marshal.FreeHGlobal(rc);

                // 페이지 전환
                var f = app.CurrentForm; f.Opacity = 0; await Task.Delay(400);   // 완전히 투명하게: 쓰는 사람의 화면을 건드리지 않음
                foreach (var p in new[] { "save", "general", "record", "theme", "save", "general", "record", "theme" }) W(await Flicker("페이지 " + p, f, p));
                // 비교용: 가림막 없이
                var cur = typeof(NoFlicker).GetField("_curtain", BindingFlags.NonPublic | BindingFlags.Static);
                cur.SetValue(null, (IntPtr)1);
                try { foreach (var p in new[] { "save", "theme" }) W(await Flicker("가림막 없이 " + p, f, p, true)); } finally { cur.SetValue(null, IntPtr.Zero); }
            }
            catch (Exception ex) { W("오류: " + ex); }
            T.MonScale = keep;
            app.CurrentForm?.Close();
        }
    }
}
