// NAMU.LABS 공용: 문의 · 후원 · 버그 리포트 (NowKit 을 쓰지 않는 앱용 — ReNow · DeckNow · RemoteNow · ClaNotiNow)
// 원본: G:\as\github\NowKit\Shared\SupportCore.cs  (net48 · net10 둘 다 빌드됨, 고치면 각 앱에 복사)
//  - 버그 리포트: 개인정보(사용자 이름 · 사용자 경로 · 이메일 · 토큰 · 컴퓨터 이름)를 가린 로그 ZIP → 폴더 열기 → 요약이 채워진 메일 창(mailto)
//  - 후원: kgy9948.github.io/#support 한 곳 · 디스코드: 초대 링크가 생길 때까지 숨김
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Microsoft.Win32;

namespace NamuLabs
{
    public sealed class SupportInfo
    {
        public string App = "", Version = "";
        /// <summary>ZIP 을 만들 폴더 (보통 앱 데이터 폴더\reports)</summary>
        public string ReportDir = "";
        /// <summary>넣을 로그 · 설정 파일 (가려서 넣음, 없으면 건너뜀)</summary>
        public List<string> Files = new List<string>();
        public bool English, Dark = true;
        public Color Accent = Color.FromArgb(79, 107, 255);
        public Font Font;
    }

    public static class SupportCore
    {
        public const string Email = "kgy9948@naver.com";
        public const string XUrl = "https://x.com/daenamu_Labs";
        public const string DonateUrl = "https://kgy9948.github.io/#support";
        /// <summary>디스코드 초대 링크 (비면 버튼 숨김)</summary>
        public const string DiscordUrl = "";
        public static bool HasDiscord => DiscordUrl.Length > 0;

        public static void Open(string target) { try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); } catch { } }
        public static void OpenEmail() => Open("mailto:" + Email);
        public static void OpenX() => Open(XUrl);
        public static void OpenDonate() => Open(DonateUrl);
        public static void OpenDiscord() { if (HasDiscord) Open(DiscordUrl); }

        // ───────────────────────── 대화 상자 ─────────────────────────

        public static void ShowBugReport(IWin32Window owner, SupportInfo info)
        {
            bool en = info.English;
            string Tx(string ko, string e) => en ? e : ko;
            Color back = info.Dark ? Color.FromArgb(32, 32, 34) : Color.FromArgb(249, 249, 250);
            Color field = info.Dark ? Color.FromArgb(45, 45, 48) : Color.White;
            Color text = info.Dark ? Color.FromArgb(235, 235, 238) : Color.FromArgb(28, 28, 30);
            Color sub = info.Dark ? Color.FromArgb(160, 160, 166) : Color.FromArgb(96, 96, 102);
            var font = info.Font ?? new Font("Segoe UI", 9.5f);
            string auto = AutoSummary(info, false);

            using (var f = new Form
            {
                Text = Tx("버그 리포트", "Bug report") + " — " + info.App, StartPosition = FormStartPosition.CenterParent,
                FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false,
                BackColor = back, ForeColor = text, Font = font, AutoScaleMode = AutoScaleMode.Dpi, AutoScaleDimensions = new SizeF(96, 96),
                ClientSize = new Size(600, 600), KeyPreview = true
            })
            {
                try { f.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
                if (info.Dark) TryDarkTitle(f);
                f.KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) f.Close(); };
                var root = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(20, 14, 20, 8), BackColor = back };
                Label Lbl(string s, Color c, int top = 0) => new Label { Text = s, AutoSize = true, MaximumSize = new Size(556, 0), ForeColor = c, BackColor = back, Margin = new Padding(0, top, 0, 4) };
                TextBox Box(int lines)
                {
                    var b = new TextBox { Width = 556, Multiline = lines > 1, AcceptsReturn = lines > 1, BorderStyle = BorderStyle.FixedSingle, BackColor = field, ForeColor = text, Margin = new Padding(0, 0, 0, 8) };
                    if (lines > 1) b.Height = font.Height * lines + 10;
                    return b;
                }
                root.Controls.Add(Lbl(Tx("무엇을 하다가 어떤 문제가 생겼는지 적어 주세요. 로그는 개인정보(사용자 이름 · 경로 · 이메일 · 토큰)를 가려서 ZIP 으로 만듭니다. 메일 창이 열리면 열린 폴더의 ZIP 을 메일에 끌어다 첨부해 주세요.",
                    "Describe what you were doing and what went wrong. Logs are zipped with personal data (user name, paths, emails, tokens) removed. When the mail window opens, drag the ZIP from the opened folder into it."), text));
                root.Controls.Add(Lbl(Tx("어떤 조건에서 (무엇을 하다가)", "Conditions (what you were doing)"), sub, 8));
                var what = Box(3); root.Controls.Add(what);
                root.Controls.Add(Lbl(Tx("어떤 오류가 (무엇이 잘못됐는지)", "What went wrong"), sub));
                var err = Box(3); root.Controls.Add(err);
                root.Controls.Add(Lbl(Tx("언제", "When"), sub));
                var when = Box(1); when.Text = DateTime.Now.ToString("yyyy-MM-dd HH:mm"); root.Controls.Add(when);
                root.Controls.Add(Lbl(Tx("자동으로 넣는 정보", "Added automatically") + "\n" + auto, sub, 4));

                var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 52, Padding = new Padding(16, 8, 16, 8), BackColor = back };
                Button Btn(string s, bool primary)
                {
                    var b = new Button { Text = s, AutoSize = true, MinimumSize = new Size(88, 34), FlatStyle = FlatStyle.Flat, Margin = new Padding(8, 0, 0, 0), Padding = new Padding(10, 0, 10, 0),
                        BackColor = primary ? info.Accent : field, ForeColor = primary ? (info.Dark ? Color.FromArgb(16, 17, 20) : Color.White) : text, UseVisualStyleBackColor = false };
                    b.FlatAppearance.BorderColor = primary ? info.Accent : (info.Dark ? Color.FromArgb(70, 70, 74) : Color.FromArgb(205, 205, 210));
                    return b;
                }
                var close = Btn(Tx("닫기", "Close"), false); close.Click += (s, e) => f.Close();
                var copy = Btn(Tx("요약 복사", "Copy summary"), false);
                copy.Click += (s, e) =>
                {
                    try { Clipboard.SetText(Summary(info, what.Text, err.Text, when.Text, auto)); copy.Text = Tx("복사됨 ✓", "Copied ✓"); } catch { }
                };
                var send = Btn(Tx("ZIP 만들고 메일 쓰기", "Create ZIP and write email"), true);
                send.Click += (s, e) =>
                {
                    string sum = Summary(info, what.Text, err.Text, when.Text, auto);
                    string zip;
                    try { zip = MakeZip(info, sum); }
                    catch (Exception ex) { MessageBox.Show(f, Tx("로그 ZIP 을 만들지 못했습니다: ", "Could not create the log ZIP: ") + ex.Message, info.App); return; }
                    try { Process.Start("explorer.exe", "/select,\"" + zip + "\""); } catch { Open(Path.GetDirectoryName(zip)); }
                    Open(Mailto(info, sum));
                    try { Clipboard.SetText(sum); } catch { }
                    f.Close();
                };
                bar.Controls.Add(send); bar.Controls.Add(copy); bar.Controls.Add(close);
                f.Controls.Add(root); f.Controls.Add(bar);
                f.AcceptButton = null; f.CancelButton = close;
                if (owner != null) f.ShowDialog(owner); else { f.StartPosition = FormStartPosition.CenterScreen; f.ShowDialog(); }
            }
        }

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);
        static void TryDarkTitle(Form f) { f.HandleCreated += (s, e) => { try { int on = 1; DwmSetWindowAttribute(f.Handle, 20, ref on, 4); } catch { } }; }

        // ───────────────────────── 요약 · ZIP · 메일 ─────────────────────────

        public static string Summary(SupportInfo info, string what, string error, string when, string auto = null)
        {
            bool en = info.English;
            string Tx(string ko, string e) => en ? e : ko;
            string Clean(string s) { s = Redact((s ?? "").Trim()); return s == "" ? "-" : s; }
            string lastErr = LastError(info);
            var hints = new List<string>();
            if (ListeningMics(en).Count > 0) hints.Add(Tx("Windows '이 장치로 듣기'가 켜진 마이크가 있어 목소리가 스피커로도 나갑니다 (방송 · 녹화에서 울림)", "A mic has Windows 'Listen to this device' on, so your voice also plays to speakers (echo in streams)"));
            string t = ((error ?? "") + " " + lastErr).ToLowerInvariant();
            if (t.Contains("access") || t.Contains("권한") || t.Contains("denied")) hints.Add(Tx("권한 부족", "Insufficient permissions"));
            if (t.Contains("network") || t.Contains("socket") || t.Contains("연결") || t.Contains("timeout")) hints.Add(Tx("네트워크 · 연결 문제", "Network / connection problem"));
            string sum = string.Join(Environment.NewLine, new[]
            {
                "[" + info.App + " v" + info.Version + "] " + Tx("버그 리포트", "Bug report"), "",
                Tx("■ 어떤 기기", "■ Device") + Environment.NewLine + (auto ?? AutoSummary(info, false)),
                Tx("■ 어느 조건에서", "■ Conditions") + ": " + Clean(what),
                Tx("■ 어떤 오류가", "■ Error") + ": " + Clean(error) + (lastErr != "" ? Environment.NewLine + Tx("  최근 기록된 오류: ", "  Last logged error: ") + lastErr : ""),
                Tx("■ 언제", "■ When") + ": " + Clean(when),
                Tx("■ 왜 (추정)", "■ Why (guess)") + ": " + (hints.Count == 0 ? Tx("확인 전", "Unknown yet") : string.Join("; ", hints)), "",
                Tx("(로그 ZIP 을 첨부해 주세요)", "(Please attach the log ZIP)")
            });
            return RedactAll(sum);
        }

        public static string Mailto(SupportInfo info, string summary)
        {
            string subject = "[" + info.App + " v" + info.Version + "] " + (info.English ? "Bug report" : "버그 리포트");
            string body = summary.Length > 1500 ? summary.Substring(0, 1500) + "…" : summary;
            return "mailto:" + Email + "?subject=" + Uri.EscapeDataString(subject) + "&body=" + Uri.EscapeDataString(body);
        }

        public static string MakeZip(SupportInfo info, string summary)
        {
            Directory.CreateDirectory(info.ReportDir);
            string path = Path.Combine(info.ReportDir, info.App + "-report-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".zip");
            using (var fs = new FileStream(path, FileMode.Create))
            using (var z = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                Entry(z, "summary.txt", RedactAll(summary));
                Entry(z, "system.txt", AutoSummary(info, true));
                var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var file in info.Files)
                {
                    string text = ReadShared(file, 2 * 1024 * 1024);
                    if (text == null) continue;
                    string name = Path.GetFileName(file);
                    for (int i = 2; !used.Add(name); i++) name = Path.GetFileNameWithoutExtension(file) + "-" + i + Path.GetExtension(file);
                    Entry(z, "logs/" + name, RedactAll(text));
                }
            }
            return path;
        }

        static void Entry(ZipArchive z, string name, string text)
        {
            using (var w = new StreamWriter(z.CreateEntry(name).Open(), new UTF8Encoding(false))) w.Write(text);
        }

        static string ReadShared(string path, int max)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
                using (var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    if (s.Length > max) s.Seek(-max, SeekOrigin.End);
                    using (var r = new StreamReader(s, Encoding.UTF8)) return r.ReadToEnd();
                }
            }
            catch { return null; }
        }

        static string LastError(SupportInfo info)
        {
            foreach (var f in info.Files.Where(x => x.EndsWith(".log", StringComparison.OrdinalIgnoreCase) || x.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)))
            {
                var line = (ReadShared(f, 256 * 1024) ?? "").Split('\n').LastOrDefault(l => Regex.IsMatch(l, @"\b(error|failed|exception)\b|오류|실패", RegexOptions.IgnoreCase));
                if (line != null) return Redact(line.Trim());
            }
            return "";
        }

        // ───────────────────────── 개인정보 가리기 ─────────────────────────

        public static string RedactAll(string text) =>
            string.Join(Environment.NewLine, (text ?? "").Replace("\r\n", "\n").Split('\n').Select(Redact));

        public static string Redact(string line)
        {
            if (string.IsNullOrEmpty(line)) return line;
            line = Regex.Replace(line, @"(?i)((?:token|secret|password|passwd|authorization|api[-_ ]?key|cookie|bearer|pin)\s*[""']?\s*[:=]\s*[""']?)[^""',;\s}]+", "$1[가림]");
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrEmpty(home))
            {
                line = ReplaceCi(line, home, "%USERPROFILE%");
                line = ReplaceCi(line, home.Replace('\\', '/'), "%USERPROFILE%");
                line = ReplaceCi(line, home.Replace("\\", "\\\\"), "%USERPROFILE%");
            }
            line = Regex.Replace(line, @"(?i)([A-Z]:(?:\\\\|[\\/])Users(?:\\\\|[\\/]))[^\\/""\r\n]+", "$1<user>");
            foreach (var who in new[] { Environment.UserName, Environment.MachineName })
                if (!string.IsNullOrEmpty(who) && who.Length >= 3) line = Regex.Replace(line, @"(?i)(?<![A-Za-z0-9])" + Regex.Escape(who) + @"(?![A-Za-z0-9])", "<user>");
            line = Regex.Replace(line, @"(?i)\b[A-Z0-9._%+-]+@[A-Z0-9.-]+\.[A-Z]{2,}\b", "[email]");
            line = Regex.Replace(line, @"\b[A-Za-z0-9_\-]{32,}\b", "[긴 키 가림]");
            line = Regex.Replace(line, @"\b(\d{1,3})\.(\d{1,3})\.\d{1,3}\.\d{1,3}\b", "$1.$2.x.x");
            return line;
        }

        static string ReplaceCi(string s, string find, string with)
        {
            int i, from = 0;
            while ((i = s.IndexOf(find, from, StringComparison.OrdinalIgnoreCase)) >= 0) { s = s.Substring(0, i) + with + s.Substring(i + find.Length); from = i + with.Length; }
            return s;
        }

        // ───────────────────────── 기기 정보 ─────────────────────────

        [StructLayout(LayoutKind.Sequential)]
        struct MemStatus { public uint Length, Load; public ulong Total, Avail, TotalPage, AvailPage, TotalVirt, AvailVirt, AvailExt; }
        [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MemStatus m);
        [DllImport("kernel32.dll")] static extern ulong GetTickCount64();

        public static string AutoSummary(SupportInfo info, bool full)
        {
            bool en = info.English;
            string Tx(string ko, string e) => en ? e : ko;
            var sb = new StringBuilder();
            sb.AppendLine(Tx("앱", "App") + ": " + info.App + " v" + info.Version + (IsAdmin() ? " · admin" : ""));
            sb.AppendLine("Windows: " + WinName() + " (" + Environment.OSVersion.Version + ", " + (Environment.Is64BitOperatingSystem ? "64-bit" : "32-bit") + ")");
            string model = (Reg(@"HARDWARE\DESCRIPTION\System\BIOS", "SystemManufacturer") + " " + Reg(@"HARDWARE\DESCRIPTION\System\BIOS", "SystemProductName")).Trim();
            if (model != "") sb.AppendLine(Tx("기기", "Device") + ": " + model);
            sb.AppendLine("CPU: " + Reg(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString").Trim() + " · " + Environment.ProcessorCount + " threads");
            try { var m = new MemStatus { Length = (uint)Marshal.SizeOf(typeof(MemStatus)) }; if (GlobalMemoryStatusEx(ref m)) sb.AppendLine("RAM: " + (m.Total / (1024 * 1024 * 1024.0)).ToString("0.0") + " GB"); } catch { }
            try { sb.AppendLine(Tx("화면", "Screens") + ": " + string.Join(", ", Screen.AllScreens.Select(s => s.Bounds.Width + "x" + s.Bounds.Height + (s.Primary ? "*" : "")))); } catch { }
            sb.AppendLine(Tx("언어", "Language") + ": " + System.Globalization.CultureInfo.CurrentUICulture.Name);
            var listen = ListeningMics(en);
            if (listen.Count > 0) sb.AppendLine(Tx("⚠ '이 장치로 듣기' 켜진 마이크: ", "⚠ Mics with 'Listen to this device' on: ") + string.Join(", ", listen));
            if (full)
            {
                sb.AppendLine(".NET: " + Environment.Version);
                try { sb.AppendLine(Tx("가동 시간", "Uptime") + ": " + TimeSpan.FromMilliseconds(GetTickCount64()).ToString(@"d\.hh\:mm")); } catch { }
            }
            return RedactAll(sb.ToString().TrimEnd());
        }

        static bool IsAdmin()
        {
            try { using (var id = System.Security.Principal.WindowsIdentity.GetCurrent()) return new System.Security.Principal.WindowsPrincipal(id).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator); }
            catch { return false; }
        }

        static string WinName()
        {
            const string K = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";
            string n = Reg(K, "ProductName");
            if (int.TryParse(Reg(K, "CurrentBuild"), out int b) && b >= 22000) n = n.Replace("Windows 10", "Windows 11");
            return (n + " " + Reg(K, "DisplayVersion")).Trim();
        }

        static string Reg(string key, string name)
        {
            try { using (var k = Registry.LocalMachine.OpenSubKey(key)) return Convert.ToString(k?.GetValue(name) ?? ""); } catch { return ""; }
        }

        /// <summary>
        /// Windows '이 장치로 듣기'가 켜진 (연결된) 마이크 목록: "마이크 → 재생 장치".
        /// 켜져 있으면 목소리가 스피커로도 나가 OBS 데스크톱 오디오 · Discord 화면 공유가 한 번 더 잡아 울린다.
        /// </summary>
        public static List<string> ListeningMics(bool en = false)
        {
            var r = new List<string>();
            const string Base = @"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\";
            const string ListenOn = "{24dbb0fc-9311-4b3d-9cf0-18ff155639d4},1", ListenTo = "{24dbb0fc-9311-4b3d-9cf0-18ff155639d4},0";
            const string Name = "{a45c254e-df1c-4efd-8020-67d146a850e0},2", Adapter = "{b3f8fa53-0004-438e-9003-51a46e139bfc},6";
            try
            {
                using (var cap = Registry.LocalMachine.OpenSubKey(Base + "Capture"))
                {
                    if (cap == null) return r;
                    foreach (var id in cap.GetSubKeyNames())
                        using (var dev = cap.OpenSubKey(id))
                        using (var props = cap.OpenSubKey(id + @"\Properties"))
                        {
                            if (dev == null || props == null) continue;
                            if (!(dev.GetValue("DeviceState") is int st) || st != 1) continue;   // 1 = 연결돼 사용 중
                            if (!(props.GetValue(ListenOn) is byte[] v) || v.Length < 10 || (v[8] == 0 && v[9] == 0)) continue;
                            string target = Convert.ToString(props.GetValue(ListenTo) ?? "");
                            string to = en ? "default output" : "기본 재생 장치";
                            int brace = target.LastIndexOf('{');
                            if (brace >= 0)
                                using (var rp = Registry.LocalMachine.OpenSubKey(Base + @"Render\" + target.Substring(brace) + @"\Properties"))
                                    if (rp != null) to = rp.GetValue(Name) + " (" + rp.GetValue(Adapter) + ")";
                            r.Add(props.GetValue(Name) + " (" + props.GetValue(Adapter) + ") → " + to);
                        }
                }
            }
            catch { }
            return r;
        }
    }
}
