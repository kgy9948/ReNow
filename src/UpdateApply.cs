using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using ReplayLite.UI;

namespace ReplayLite
{
    /// <summary>
    /// 앱 안에서 업데이트: 받은 파일을 설치하고 ReNow 를 다시 연다.
    /// 실행 중인 exe 는 자기 자신을 바꿀 수 없으므로 임시 폴더에 복사한 ReNow 를 도우미(--apply-update)로 띄우고 ReNow 는 끝낸다.
    /// 도우미가 ReNow 가 완전히 끝나길 기다려 설치판은 설치 파일을 조용히 실행하고, 포터블판은 파일을 바꿔 넣는다.
    /// 설치하지 못해도 (UAC 취소 등) 이유를 보여 주고 쓰던 ReNow 를 다시 연다.
    /// </summary>
    public static class UpdateApply
    {
        /// <summary>업데이트 직후 처음 켜졌으면 그 전 버전 (아니면 null)</summary>
        public static string UpdatedFrom;

        static string ExeDir => Path.GetDirectoryName(Application.ExecutablePath);
        static string WorkDir => Path.Combine(Path.GetTempPath(), UpdateCheck.App + "-update");
        const string HelperName = "Rewynd-Updater.exe";
        /// <summary>도우미에게: 설치한 뒤 ReNow 를 다시 열지 않음 (설정 '업데이트한 뒤 다시 켜기' 를 껐을 때)</summary>
        const string Stay = "--no-reopen";

        /// <summary>설치 기록이 없는 폴더에서 실행 중 = 포터블판 (예전에 DeckNow 가 복사해 둔 폴더는 설치 파일로 업데이트)</summary>
        public static bool Portable
        {
            get
            {
                if (File.Exists(Path.Combine(ExeDir, "uninstall.dat"))) return false;
                string programs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs");
                return !new[] { UpdateCheck.App, Brand.Was }.Any(n => string.Equals(ExeDir.TrimEnd('\\'), Path.Combine(programs, n), StringComparison.OrdinalIgnoreCase));
            }
        }

        /// <summary>도우미를 띄운다. 성공하면 부른 쪽이 ReNow 를 끝내야 한다</summary>
        public static void Start(string file, string version, string theme, bool reopen = true)
        {
            string helper = Path.Combine(WorkDir, HelperName);
            Directory.CreateDirectory(WorkDir);
            File.Copy(Application.ExecutablePath, helper, true);
            if (File.Exists(Application.ExecutablePath + ".config")) File.Copy(Application.ExecutablePath + ".config", helper + ".config", true);
            var a = new List<string> { "--apply-update", Process.GetCurrentProcess().Id.ToString(), file, Application.ExecutablePath, version, theme ?? "", I18n.En ? "en" : "ko" };
            // 지금 실행 옵션(--profile 등)은 다시 열 때 그대로
            var mine = Environment.GetCommandLineArgs().Skip(1).ToList();
            foreach (var two in new[] { "--wait-pid", "--updated" })
                for (int i = mine.IndexOf(two); i >= 0; i = mine.IndexOf(two)) mine.RemoveRange(i, Math.Min(2, mine.Count - i));
            mine.Remove("--tray"); mine.Remove(Stay);
            if (!reopen) mine.Add(Stay);
            a.AddRange(mine);
            Process.Start(new ProcessStartInfo(helper, string.Join(" ", a.Select(Quote))) { UseShellExecute = false, WorkingDirectory = WorkDir });
        }

        static string Quote(string s) => s.Length > 0 && s.IndexOfAny(new[] { ' ', '"', '\t' }) < 0 ? s : "\"" + s.Replace("\"", "\\\"") + "\"";

        /// <summary>업데이트가 끝나고 새 ReNow 가 켜진 뒤: 받은 설치 파일 · 도우미를 지운다 (받기만 하고 설치하지 않은 것은 하루 뒤)</summary>
        public static void CleanLater()
        {
            try { if (UpdatedFrom == null && (!Directory.Exists(WorkDir) || DateTime.Now - Directory.GetLastWriteTime(WorkDir) < TimeSpan.FromDays(1))) return; } catch { return; }
            Task.Run(() =>
            {
                Thread.Sleep(20000);
                try { if (Directory.Exists(WorkDir)) Directory.Delete(WorkDir, true); } catch { }   // 아직 쓰는 중이면 다음에
            });
        }

        // ── 도우미 (임시 폴더의 복사본) ──

        public static int HelperMain(string[] args)
        {
            int.TryParse(args[1], out int pid);
            string file = args[2], exe = args[3], ver = args[4], theme = args[5];
            I18n.Init(args.Length > 6 ? args[6] : "ko");
            var rest = args.Skip(7).ToList(); bool stay = rest.Remove(Stay);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            try { T.Cur = Theme.Get(theme); } catch { }
            string err = null;
            using (var f = new InstallingForm(ver) { Stay = stay })
            {
                f.Shown += async (s, e) =>
                {
                    err = await Task.Run(() => { try { return Apply(pid, file, exe, rest, m => f.Say(m)); } catch (Exception ex) { return ex.Message; } });
                    f.Done = true; f.Close();
                };
                Application.Run(f);
            }
            if (err != null)
                MessageBox.Show(I18n.T("Rewynd 를 업데이트하지 못했습니다. 쓰던 버전을 다시 엽니다.") + "\n\n" + I18n.T(err), I18n.T("Rewynd 업데이트"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            if (stay && err == null) return 0;   // 설치하지 못했으면 쓰던 버전은 다시 엽니다
            try
            {
                if (err == null) { rest.Add("--updated"); rest.Add(UpdateCheck.CurrentText); }
                Process.Start(new ProcessStartInfo(exe, string.Join(" ", rest.Select(Quote))) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe) });
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "Rewynd", MessageBoxButtons.OK, MessageBoxIcon.Error); return 1; }
            return err == null ? 0 : 1;
        }

        /// <summary>null = 성공, 아니면 이유</summary>
        static string Apply(int pid, string file, string exe, List<string> rest, Action<string> say)
        {
            say("Rewynd 를 닫는 중…");
            try { using (var p = Process.GetProcessById(pid)) if (!p.WaitForExit(130000)) return "Rewynd 가 닫히지 않았습니다. 잠시 뒤 다시 해 주세요."; }
            catch (ArgumentException) { }   // 이미 끝남
            say("새 버전을 설치하는 중…");
            string dir = Path.GetDirectoryName(exe);
            return file.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ? ApplyZip(file, dir) : ApplySetup(file, dir, rest);
        }

        static string ApplySetup(string file, string dir, List<string> rest)
        {
            string a = "/S \"/D=" + dir.TrimEnd('\\') + "\" /lang=" + (I18n.En ? "en" : "ko");
            try
            {
                string dat = Path.Combine(dir, "uninstall.dat");
                if (File.Exists(dat)) a += File.ReadAllLines(dat, Encoding.UTF8).Any(l => l.Trim() == "scope=all") ? " /allusers" : " /me";
            }
            catch { }
            // 개발 시험용: 별도 프로필로 켠 경우에만 설치 등록 이름을 따로 (실제 설치 등록을 건드리지 않게)
            int t = rest.IndexOf("--update-tag");
            if (t >= 0 && t + 1 < rest.Count && rest.Contains("--profile")) a += " /tag=" + rest[t + 1] + " /noautorun /nodesktop /nostartmenu";
            try
            {
                using (var p = Process.Start(new ProcessStartInfo(file, a) { UseShellExecute = true, WorkingDirectory = Path.GetTempPath() }))
                {
                    if (!p.WaitForExit(10 * 60 * 1000)) return "설치가 10분 안에 끝나지 않았습니다.";
                    return p.ExitCode == 0 ? null : p.ExitCode == 1223 ? "관리자 권한 확인을 취소했습니다." : I18n.T("설치 프로그램이 끝나지 못했습니다. 코드: ") + p.ExitCode;
                }
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { return "관리자 권한 확인을 취소했습니다."; }
        }

        static string ApplyZip(string zip, string dir)
        {
            string src = Path.Combine(WorkDir, "new");
            if (Directory.Exists(src)) Directory.Delete(src, true);
            ZipFile.ExtractToDirectory(zip, src);
            string exe = Directory.GetFiles(src, "Rewynd.exe", SearchOption.AllDirectories).FirstOrDefault();
            if (exe == null) return "받은 파일에 Rewynd.exe 가 없습니다.";
            src = Path.GetDirectoryName(exe);
            var done = new List<string>();   // 바꾼 파일 (실패하면 되돌림)
            try
            {
                foreach (var f in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
                {
                    string to = Path.Combine(dir, f.Substring(src.Length).TrimStart('\\'));
                    Directory.CreateDirectory(Path.GetDirectoryName(to));
                    if (File.Exists(to)) File.Copy(to, to + ".old", true);
                    done.Add(to);
                    for (int n = 0; ; n++)
                    {
                        try { File.Copy(f, to, true); break; }
                        catch (IOException) when (n < 20) { Thread.Sleep(500); }   // 백신 등이 잠깐 잡고 있음
                    }
                }
            }
            catch (Exception ex)
            {
                foreach (var to in done) try { if (File.Exists(to + ".old")) File.Copy(to + ".old", to, true); } catch { }
                return ex.Message;
            }
            finally { foreach (var to in done) try { File.Delete(to + ".old"); } catch { } }
            return null;
        }

        /// <summary>설치하는 동안 보이는 작은 창</summary>
        sealed class InstallingForm : ThemedForm
        {
            readonly Label _what;
            readonly TProgress _bar;
            readonly System.Windows.Forms.Timer _t = new System.Windows.Forms.Timer { Interval = 30 };
            public bool Done, Stay;

            public InstallingForm(string ver)
            {
                T.DpiScale = T.FormScale(this);
                var t = T.Cur;
                Text = "Rewynd 업데이트";
                Subtitle = "v" + UpdateCheck.CurrentText + " → v" + ver;
                ShowMinMax = false;
                FormBorderStyle = FormBorderStyle.FixedSingle;
                StartPosition = FormStartPosition.CenterScreen;
                ClientSize = new Size(T.Dpi(440), T.Dpi(170));
                try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
                var p = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = t.Window, Padding = new Padding(T.Dpi(24), T.Dpi(18), T.Dpi(24), T.Dpi(14)) };
                p.Controls.Add(new Label { AutoSize = true, Font = t.Header, ForeColor = t.Text, BackColor = Color.Transparent, Text = I18n.T("Rewynd 를 업데이트하는 중") });
                _bar = new TProgress(390) { Margin = new Padding(0, T.Dpi(14), 0, T.Dpi(8)) };
                p.Controls.Add(_bar);
                _what = new Label { AutoSize = true, ForeColor = t.SubText, BackColor = Color.Transparent };
                p.Controls.Add(_what);
                Controls.Add(p);
                var sw = Stopwatch.StartNew();
                _t.Tick += (s, e) => _bar.Value = 1 - Math.Exp(-sw.Elapsed.TotalSeconds / 4);   // 설치 프로그램이 진행률을 알려 주지 않아 시간으로 채움
                _t.Start();
            }

            public void Say(string m) { try { BeginInvoke((Action)(() => _what.Text = I18n.T(m) + (Stay ? "" : "  " + I18n.T("끝나면 Rewynd 가 다시 열립니다.")))); } catch { } }
            protected override void OnFormClosing(FormClosingEventArgs e) { if (!Done && e.CloseReason == CloseReason.UserClosing) e.Cancel = true; base.OnFormClosing(e); }
            protected override void Dispose(bool d) { if (d) _t.Dispose(); base.Dispose(d); }
        }
    }
}
