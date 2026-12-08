using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Text;

namespace ReplayLite
{
    public sealed class WindowInfo
    {
        public IntPtr Hwnd;
        public string Title;
        public string ExeName;        // ex) VALORANT-Win64-Shipping.exe
        public string ExePath;
        public int Pid;
        public bool Elevated;         // 대상이 관리자 권한으로 실행 중
        public bool AccessDenied;     // 정보를 읽을 수 없음 (보호된 프로세스/관리자 권한 등)
        public bool LikelyGame;
        public bool Minimized;
        public int Width, Height;

        public string DisplayName => string.IsNullOrEmpty(ExeName) ? Title : Path.GetFileNameWithoutExtension(ExeName);
        public bool NeedsAdmin => (Elevated || AccessDenied) && !WindowEnumerator.IsAdmin;
    }

    public sealed class MonitorInfo
    {
        public int Index;
        public IntPtr Handle;
        public string Device;
        public bool Primary;
        public int Width, Height;
        public override string ToString() => $"모니터 {Index + 1}{(Primary ? " (주 모니터)" : "")} · {Width}×{Height}";
    }

    public static class WindowEnumerator
    {
        static bool? _isAdmin;
        public static bool IsAdmin
        {
            get
            {
                if (_isAdmin == null)
                {
                    try { _isAdmin = new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator); }
                    catch { _isAdmin = false; }
                }
                return _isAdmin.Value;
            }
        }

        static readonly string[] GamePathHints =
        {
            @"\steamapps\", @"\epic games\", @"\riot games\", @"\battle.net\", @"\blizzard", @"\xboxgames\",
            @"\gog games\", @"\gog galaxy\games\", @"\ubisoft game launcher\games\", @"\ea games\", @"\electronic arts\",
            @"\nexon\", @"\netmarble\", @"\kakaogames\", @"\kakao games\", @"\smilegate\", @"\ncsoft\", @"\pearl abyss\",
            @"\wizet\", @"\hoyoverse\", @"\mihoyo\", @"\genshin impact", @"\rockstar games\", @"\minecraft",
            @"\krafton\", @"\pubg\", @"\league of legends\", @"\overwatch\", @"\games\"
        };

        static readonly string[] IgnoreExe =
        {
            "explorer.exe", "textinputhost.exe", "applicationframehost.exe", "shellexperiencehost.exe",
            "searchhost.exe", "startmenuexperiencehost.exe", "systemsettings.exe", "lockapp.exe"
        };

        static readonly string[] IgnoreClass = { "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Windows.UI.Core.CoreWindow" };

        /// <summary>캡처 가능한 최상위 창 목록. 게임으로 보이는 창이 먼저 온다.</summary>
        public static List<WindowInfo> GetWindows()
        {
            var old = SafeSetDpi();
            try
            {
                var list = new List<WindowInfo>();
                var pidCache = new Dictionary<int, WindowInfo>();
                int self = Process.GetCurrentProcess().Id;
                var monitors = GetMonitors();
                var sb = new StringBuilder(512);

                Native.EnumWindows((h, _) =>
                {
                    try
                    {
                        if (!Native.IsWindowVisible(h)) return true;
                        if (Native.GetWindow(h, Native.GW_OWNER) != IntPtr.Zero) return true;
                        long ex = Native.GetWindowLong(h, Native.GWL_EXSTYLE);
                        if ((ex & Native.WS_EX_TOOLWINDOW) != 0) return true;
                        if (Native.DwmGetWindowAttribute(h, Native.DWMWA_CLOAKED, out int cloaked, 4) == 0 && cloaked != 0) return true;

                        int len = Native.GetWindowTextLength(h);
                        if (len <= 0) return true;
                        sb.Clear(); sb.EnsureCapacity(len + 1);
                        Native.GetWindowText(h, sb, len + 1);
                        string title = sb.ToString().Trim();
                        if (title.Length == 0) return true;

                        sb.Clear(); sb.EnsureCapacity(256);
                        Native.GetClassName(h, sb, 256);
                        if (IgnoreClass.Contains(sb.ToString())) return true;

                        Native.GetWindowThreadProcessId(h, out int pid);
                        if (pid == self) return true;

                        bool min = Native.IsIconic(h);
                        Native.GetClientRect(h, out var rc);
                        if (!min && (rc.Width < 80 || rc.Height < 60)) return true;

                        if (!pidCache.TryGetValue(pid, out var proc))
                        {
                            proc = QueryProcess(pid);
                            pidCache[pid] = proc;
                        }
                        if (!string.IsNullOrEmpty(proc.ExeName) && IgnoreExe.Contains(proc.ExeName.ToLowerInvariant())) return true;

                        var wi = new WindowInfo
                        {
                            Hwnd = h, Title = title, Pid = pid,
                            ExeName = proc.ExeName, ExePath = proc.ExePath,
                            Elevated = proc.Elevated, AccessDenied = proc.AccessDenied,
                            Minimized = min, Width = rc.Width, Height = rc.Height
                        };
                        wi.LikelyGame = GuessGame(wi, monitors);
                        list.Add(wi);
                    }
                    catch { }
                    return true;
                }, IntPtr.Zero);

                // 게임 우선, 그다음 Z-순서 유지
                return list.Select((w, i) => new { w, i })
                           .OrderBy(x => x.w.LikelyGame ? 0 : 1).ThenBy(x => x.i)
                           .Select(x => x.w).ToList();
            }
            finally { SafeRestoreDpi(old); }
        }

        static bool GuessGame(WindowInfo w, List<MonitorInfo> monitors)
        {
            string p = (w.ExePath ?? "").ToLowerInvariant();
            foreach (var hint in GamePathHints)
                if (p.Contains(hint)) return true;
            // 테두리 없는 전체 화면(모니터 해상도와 동일한 클라이언트 영역)
            foreach (var m in monitors)
                if (w.Width == m.Width && w.Height == m.Height) return true;
            return false;
        }

        static WindowInfo QueryProcess(int pid)
        {
            var r = new WindowInfo();
            IntPtr hp = Native.OpenProcess(Native.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (hp == IntPtr.Zero) { r.AccessDenied = true; return r; }
            try
            {
                var sb = new StringBuilder(1024);
                int size = sb.Capacity;
                if (Native.QueryFullProcessImageName(hp, 0, sb, ref size))
                {
                    r.ExePath = sb.ToString();
                    r.ExeName = Path.GetFileName(r.ExePath);
                }
                if (Native.OpenProcessToken(hp, Native.TOKEN_QUERY, out IntPtr tok))
                {
                    try
                    {
                        if (Native.GetTokenInformation(tok, Native.TokenElevation, out int elev, 4, out _))
                            r.Elevated = elev != 0;
                    }
                    finally { Native.CloseHandle(tok); }
                }
                else r.AccessDenied = true;
            }
            finally { Native.CloseHandle(hp); }
            return r;
        }

        /// <summary>FFmpeg gfxcapture 의 monitor_idx 와 같은 순서(EnumDisplayMonitors)로 반환</summary>
        public static List<MonitorInfo> GetMonitors()
        {
            var old = SafeSetDpi();
            try
            {
                var list = new List<MonitorInfo>();
                Native.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMon, IntPtr hdc, ref Native.RECT r, IntPtr d) =>
                {
                    var mi = new Native.MONITORINFOEX { cbSize = System.Runtime.InteropServices.Marshal.SizeOf(typeof(Native.MONITORINFOEX)) };
                    Native.GetMonitorInfo(hMon, ref mi);
                    list.Add(new MonitorInfo
                    {
                        Index = list.Count, Handle = hMon, Device = mi.szDevice,
                        Primary = (mi.dwFlags & 1) != 0,
                        Width = mi.rcMonitor.Width, Height = mi.rcMonitor.Height
                    });
                    return true;
                }, IntPtr.Zero);
                return list;
            }
            finally { SafeRestoreDpi(old); }
        }

        /// <summary>설정에 저장된 대상과 일치하는 창을 찾는다 (게임 재시작 시 자동 재연결용)</summary>
        public static WindowInfo FindTarget(AppSettings s)
        {
            var wins = GetWindows();
            IEnumerable<WindowInfo> cands;
            if (s.Match == MatchMode.Exe && !string.IsNullOrEmpty(s.WindowExe))
                cands = wins.Where(w => string.Equals(w.ExeName, s.WindowExe, StringComparison.OrdinalIgnoreCase));
            else if (!string.IsNullOrEmpty(s.WindowTitle))
            {
                var exact = wins.Where(w => w.Title == s.WindowTitle).ToList();
                cands = exact.Count > 0 ? exact
                    : wins.Where(w => w.Title.IndexOf(s.WindowTitle, StringComparison.OrdinalIgnoreCase) >= 0);
            }
            else return null;

            // 같은 프로그램의 창이 여러 개면 최소화되지 않은 가장 큰 창
            return cands.OrderBy(w => w.Minimized ? 1 : 0).ThenByDescending(w => (long)w.Width * w.Height).FirstOrDefault();
        }

        public static void GetClientSize(IntPtr hwnd, out int w, out int h)
        {
            var old = SafeSetDpi();
            try { Native.GetClientRect(hwnd, out var r); w = r.Width; h = r.Height; }
            finally { SafeRestoreDpi(old); }
        }

        static IntPtr SafeSetDpi()
        {
            try { return Native.SetThreadDpiAwarenessContext(Native.DPI_PER_MONITOR_V2); } catch { return IntPtr.Zero; }
        }

        static void SafeRestoreDpi(IntPtr old)
        {
            if (old == IntPtr.Zero) return;
            try { Native.SetThreadDpiAwarenessContext(old); } catch { }
        }
    }
}
