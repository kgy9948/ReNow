using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace ReplayLite
{
    /// <summary>
    /// 하나만 실행: 같은 프로필의 잠금(Mutex) + 같은 이름의 프로세스(옛 이름 · 다른 폴더 · 관리자 권한 포함)를 찾아
    /// 이미 실행 중이면 '열기 · 강제 종료 후 새로 시작 · 닫기' 창을 띄운다.
    /// 도우미 실행(드라이버 설치 · 시작 작업 등록 등)과 다른 --profile 은 따로 친다.
    /// </summary>
    static class InstanceGuard
    {
        public sealed class Other { public int Pid; public string Path; public DateTime? Started; }
        /// <summary>개발용 (테스트 프로필만): 창 대신 이 버튼을 고름 · 창을 화면 밖에 그려 PNG 로 저장</summary>
        public static string DevPick, DevShot;
        public static void ParseDev(string[] args)
        {
            int i = Array.IndexOf(args, "--dev-guard"); if (i >= 0 && i + 1 < args.Length) DevPick = args[i + 1];
            i = Array.IndexOf(args, "--dev-guard-shot"); if (i >= 0 && i + 1 < args.Length) DevShot = args[i + 1];
        }

        /// <summary>계속 실행하면 true (mutex 는 이 프로세스가 가진 채로 돌려줌)</summary>
        public static bool Acquire(string mutexName, string[] exeNames, string profile, string[] helperArgs,
                                   string appName, string heading, Action showExisting, bool quietIfRunning, out Mutex mutex)
        {
            bool created;
            try { mutex = new Mutex(true, mutexName, out created); }
            catch (UnauthorizedAccessException) { mutex = null; created = false; }   // 관리자 권한 인스턴스가 만든 잠금
            var others = Find(exeNames, profile, helperArgs);
            if (created && others.Count == 0) return true;
            if (quietIfRunning && DevPick == null) { Release(ref mutex, created); return false; }   // 로그온 자동 시작이 겹친 경우: 조용히 끝

            while (true)
            {
                var pick = Ask(appName, heading, others, showExisting != null);
                if (pick == "open") { try { showExisting?.Invoke(); } catch { } Release(ref mutex, created); return false; }
                if (pick != "kill") { Release(ref mutex, created); return false; }
                if (!KillAll(appName, others)) { others = Find(exeNames, profile, helperArgs); continue; }
                // 끝난 프로세스가 놓은 잠금을 이어받는다
                if (!created)
                {
                    try
                    {
                        if (mutex == null) mutex = new Mutex(false, mutexName);
                        bool got;
                        try { got = mutex.WaitOne(8000); } catch (AbandonedMutexException) { got = true; }
                        if (!got) { others = Find(exeNames, profile, helperArgs); continue; }
                    }
                    catch (UnauthorizedAccessException) { Thread.Sleep(800); try { mutex = new Mutex(true, mutexName, out created); } catch { created = false; } if (!created) { others = Find(exeNames, profile, helperArgs); continue; } }
                }
                return true;
            }
        }

        static void Release(ref Mutex m, bool owned)
        {
            if (m == null) return;
            try { if (owned) m.ReleaseMutex(); } catch { }
            m.Dispose(); m = null;
        }

        // ── 실행 중인 같은 앱 찾기 ──
        public static List<Other> Find(string[] exeNames, string profile, string[] helperArgs)
        {
            var list = new List<Other>();
            int self = Process.GetCurrentProcess().Id;
            foreach (var name in exeNames)
                foreach (var p in Process.GetProcessesByName(name))
                    using (p)
                    {
                        if (p.Id == self) continue;
                        try { if (p.HasExited) continue; } catch { }
                        string cmd = CommandLine(p.Id);
                        if (cmd != null)
                        {
                            if (helperArgs.Any(h => cmd.IndexOf(h, StringComparison.OrdinalIgnoreCase) >= 0) || IsCommand(cmd)) continue;
                            if (!string.Equals(ProfileOf(cmd), profile, StringComparison.OrdinalIgnoreCase)) continue;
                        }
                        else if (profile.Length > 0) continue;   // 명령줄을 못 읽으면 (보호된 프로세스) 기본 프로필로 침
                        DateTime? st = null; try { st = p.StartTime; } catch { }
                        list.Add(new Other { Pid = p.Id, Path = ImagePath(p.Id), Started = st });
                    }
            return list;
        }

        /// <summary>명령줄로 부르는 말들: 상태를 묻고 바로 끝나는 프로세스를 '이미 실행 중' 으로 세면, 켜지는 순간에 다른 프로그램이 상태를 물었을 때 앱이 조용히 꺼진다</summary>
        public static string[] Verbs = new string[0];
        internal static bool IsCommand(string cmd)
        {
            var m = Regex.Match(cmd ?? "", @"^\s*(?:""[^""]*""|\S+)\s+""?([^\s""]+)"); return m.Success && Verbs.Contains(m.Groups[1].Value, StringComparer.OrdinalIgnoreCase);
        }

        static string ProfileOf(string cmd)
        {
            var m = Regex.Match(cmd, @"--profile\s+""?([^\s""]+)", RegexOptions.IgnoreCase);
            return m.Success ? "-" + new string(m.Groups[1].Value.Where(char.IsLetterOrDigit).ToArray()) : "";
        }

        static bool KillAll(string appName, List<Other> others)
        {
            var denied = new List<Other>();
            foreach (var o in others)
            {
                try { using (var p = Process.GetProcessById(o.Pid)) { p.Kill(); p.WaitForExit(8000); } }
                catch (ArgumentException) { }   // 그새 끝남
                catch (Exception) { denied.Add(o); }
            }
            if (denied.Count == 0) { Thread.Sleep(300); return true; }
            // 관리자 권한으로 실행 중이라 끌 수 없음 → 관리자 권한(UAC)으로 끄기
            var r = MessageBox.Show(I18n.T("실행 중인 것이 관리자 권한으로 실행 중이라 끌 수 없습니다.\n관리자 권한(UAC)으로 강제 종료할까요?"), appName,
                                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (r != DialogResult.Yes) return false;
            try
            {
                var psi = new ProcessStartInfo("taskkill.exe", "/F " + string.Join(" ", denied.Select(o => "/PID " + o.Pid)))
                { Verb = "runas", UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden };
                using (var k = Process.Start(psi)) k?.WaitForExit(10000);
            }
            catch { return false; }   // UAC 취소
            foreach (var o in denied) try { using (var p = Process.GetProcessById(o.Pid)) p.WaitForExit(5000); } catch { }
            return denied.All(o => { try { using (var p = Process.GetProcessById(o.Pid)) return p.HasExited; } catch { return true; } });
        }

        // ── 창 ──
        static string Ask(string appName, string heading, List<Other> others, bool canOpen)
        {
            bool dark = false;
            try { dark = (int)(Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) ?? 1) == 0; } catch { }
            Color bg = dark ? Color.FromArgb(32, 32, 32) : Color.White, fg = dark ? Color.FromArgb(240, 240, 240) : Color.FromArgb(28, 28, 28),
                  sub = dark ? Color.FromArgb(170, 170, 170) : Color.FromArgb(96, 96, 96), band = dark ? Color.FromArgb(44, 44, 44) : Color.FromArgb(243, 243, 243);
            string pick = "close";
            if (DevPick != null && DevShot == null) return DevPick;
            using (var f = new Form())
            {
                f.Text = appName;
                f.FormBorderStyle = FormBorderStyle.FixedDialog; f.MaximizeBox = false; f.MinimizeBox = false;
                f.StartPosition = FormStartPosition.CenterScreen; f.TopMost = true; f.ShowInTaskbar = true;
                f.AutoScaleMode = AutoScaleMode.Dpi; f.AutoScaleDimensions = new SizeF(96, 96);
                f.AutoSize = true; f.AutoSizeMode = AutoSizeMode.GrowAndShrink;
                f.BackColor = bg; f.ForeColor = fg;
                f.Font = new Font("Segoe UI", 10f);
                try { f.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
                var col = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(24, 20, 24, 8), BackColor = bg };
                col.Controls.Add(new Label { Text = heading, AutoSize = true, MaximumSize = new Size(520, 0), Font = new Font("Segoe UI Semibold", 14f), Margin = new Padding(0, 0, 0, 8) });
                col.Controls.Add(new Label { Text = I18n.T("한 번에 하나만 실행할 수 있습니다. 실행 중인 것을 열거나, 응답이 없으면 강제 종료하고 새로 시작하세요."), AutoSize = true, MaximumSize = new Size(520, 0), ForeColor = sub, Margin = new Padding(0, 0, 0, 10) });
                foreach (var o in others.Take(4))
                {
                    string when = o.Started.HasValue ? o.Started.Value.ToString("g") : "";
                    string line = "PID " + o.Pid + (when.Length > 0 ? "  ·  " + I18n.T("시작") + " " + when : "") + (o.Path != null ? "\n" + o.Path : "");
                    col.Controls.Add(new Label { Text = line, AutoSize = true, MaximumSize = new Size(520, 0), ForeColor = sub, Font = new Font("Segoe UI", 9f), Margin = new Padding(0, 0, 0, 6), AutoEllipsis = true });
                }
                if (others.Count > 4) col.Controls.Add(new Label { Text = "+" + (others.Count - 4), AutoSize = true, ForeColor = sub });
                var bar = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, WrapContents = true, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(16, 12, 16, 12), Margin = Padding.Empty, BackColor = band, MinimumSize = new Size(568, 0), MaximumSize = new Size(568, 0) };
                Button B(string text, string key, bool primary)
                {
                    var b = new Button { Text = I18n.T(text), AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, MinimumSize = new Size(96, 34), Padding = new Padding(10, 2, 10, 2), Margin = new Padding(6, 0, 0, 0), FlatStyle = FlatStyle.Flat, UseVisualStyleBackColor = false };
                    b.BackColor = primary ? Color.FromArgb(0, 103, 192) : (dark ? Color.FromArgb(58, 58, 58) : Color.FromArgb(253, 253, 253));
                    b.ForeColor = primary ? Color.White : fg;
                    b.FlatAppearance.BorderColor = primary ? Color.FromArgb(0, 103, 192) : (dark ? Color.FromArgb(80, 80, 80) : Color.FromArgb(208, 208, 208));
                    b.Click += (s, e) => { pick = key; f.Close(); };
                    return b;
                }
                var close = B("닫기", "close", false);
                bar.Controls.Add(close);
                bar.Controls.Add(B("강제 종료 후 새로 시작", "kill", !canOpen));
                if (canOpen) { var open = B("열기", "open", true); bar.Controls.Add(open); f.AcceptButton = open; }
                f.CancelButton = close;
                var root = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1, RowCount = 2, BackColor = bg, Margin = Padding.Empty, Padding = Padding.Empty };
                col.MinimumSize = new Size(568, 0);
                root.Controls.Add(col, 0, 0); root.Controls.Add(bar, 0, 1);
                f.Controls.Add(root);
                if (DevShot != null)
                {
                    f.StartPosition = FormStartPosition.Manual; f.Location = new Point(-20000, -20000); f.TopMost = false; f.ShowInTaskbar = false;
                    f.Shown += (s, e) =>
                    {
                        using (var bmp = new Bitmap(f.Width, f.Height)) { f.DrawToBitmap(bmp, new Rectangle(Point.Empty, f.Size)); bmp.Save(DevShot, System.Drawing.Imaging.ImageFormat.Png); }
                        pick = DevPick ?? "close"; f.Close();
                    };
                }
                else f.Shown += (s, e) => { f.Activate(); f.TopMost = false; f.TopMost = true; };
                f.ShowDialog();
            }
            return pick;
        }

        // ── 다른 프로세스 정보 (관리자 권한 프로세스도 '제한된 조회' 로 읽힘) ──
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(int access, bool inherit, int pid);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder name, ref int size);
        [DllImport("ntdll.dll")] static extern int NtQueryInformationProcess(IntPtr h, int cls, IntPtr buf, int len, out int ret);
        const int PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

        static string ImagePath(int pid)
        {
            IntPtr h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (h == IntPtr.Zero) return null;
            try { var sb = new StringBuilder(1024); int n = sb.Capacity; return QueryFullProcessImageName(h, 0, sb, ref n) ? sb.ToString(0, n) : null; }
            finally { CloseHandle(h); }
        }

        static string CommandLine(int pid)
        {
            IntPtr h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (h == IntPtr.Zero) return null;
            try
            {
                NtQueryInformationProcess(h, 60, IntPtr.Zero, 0, out int len);   // ProcessCommandLineInformation
                if (len <= 0 || len > 1 << 20) return null;
                IntPtr buf = Marshal.AllocHGlobal(len);
                try
                {
                    if (NtQueryInformationProcess(h, 60, buf, len, out len) != 0) return null;
                    int bytes = Marshal.ReadInt16(buf) & 0xFFFF;   // UNICODE_STRING.Length
                    IntPtr s = Marshal.ReadIntPtr(buf, IntPtr.Size);
                    return s == IntPtr.Zero ? "" : Marshal.PtrToStringUni(s, bytes / 2);
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
            catch { return null; }
            finally { CloseHandle(h); }
        }

        /// <summary>설정 파일에서 언어만 먼저 읽음 (창보다 먼저 묻는 경우)</summary>
        public static string LanguageFrom(string jsonPath)
        {
            try
            {
                if (!File.Exists(jsonPath)) return "auto";
                var m = Regex.Match(File.ReadAllText(jsonPath), @"""language""\s*:\s*""(\w+)""", RegexOptions.IgnoreCase);
                return m.Success ? m.Groups[1].Value : "auto";
            }
            catch { return "auto"; }
        }
    }
}
