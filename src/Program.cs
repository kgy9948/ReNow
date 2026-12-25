using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace ReplayLite
{
    /// <summary>이름: ReplayLite → ReNow → Rewynd. 예전 이름의 설정 폴더는 처음 실행할 때 새 폴더로 옮긴다 (TakeOver)</summary>
    static class Brand
    {
        public const string Name = "Rewynd";
        public const string Old = "ReplayLite";
        /// <summary>바로 앞 이름: 설정 · 자동 시작 · 업데이트를 이어받음</summary>
        public const string Was = "ReNow";

        /// <summary>GitHub 저장소: 늘 이 주소 (업데이트 확인 · GitHub 버튼)</summary>
        public const string BuiltInGitHubRepo = UpdateCheck.RepoUrl;
        public static string GitHubRepo(AppSettings s)
        {
            return BuiltInGitHubRepo;
        }

        /// <summary>실행 파일에 넣은 app.ico 에서 큰 그림을 꺼낸 로고</summary>
        public static System.Drawing.Bitmap Logo(int px)
        {
            try
            {
                using (var s = typeof(Brand).Assembly.GetManifestResourceStream("app.ico"))
                    if (s != null) using (var ico = new System.Drawing.Icon(s, new System.Drawing.Size(Math.Max(64, px), Math.Max(64, px)))) return ico.ToBitmap();
            }
            catch { }
            try { return System.Drawing.Icon.ExtractAssociatedIcon(System.Windows.Forms.Application.ExecutablePath).ToBitmap(); } catch { return new System.Drawing.Bitmap(px, px); }
        }

        /// <summary>포터블(exe 옆 portable.txt): 설정 · 기록을 두는 exe 옆 data{profile} 폴더. 포터블이 아니거나 그 폴더에 쓸 수 없으면 null</summary>
        public static string PortableDir => _portable.Value;
        static readonly Lazy<string> _portable = new Lazy<string>(FindPortable);   // 처음 쓰는 때 = Main 이 프로필 이름을 정한 뒤

        static string FindPortable()
        {
            try
            {
                string exeDir = AppDomain.CurrentDomain.BaseDirectory;
                if (!System.IO.File.Exists(System.IO.Path.Combine(exeDir, "portable.txt"))) return null;
                string d = System.IO.Path.Combine(exeDir, "data" + Program.Profile);
                bool first = !System.IO.Directory.Exists(d);
                System.IO.Directory.CreateDirectory(d);
                string probe = System.IO.Path.Combine(d, ".write-test");
                System.IO.File.WriteAllText(probe, ""); System.IO.File.Delete(probe);
                // 1.5.2 까지는 포터블도 %APPDATA%\ReNow 를 썼다 → 처음 한 번 그 설정을 복사해 온다 (원본은 그대로)
                if (first && !System.IO.File.Exists(System.IO.Path.Combine(exeDir, "settings.json")))
                {
                    string ad = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                    foreach (var n in new[] { Name, Was, Old })
                    {
                        string from = System.IO.Path.Combine(ad, n + Program.Profile);
                        if (!System.IO.File.Exists(System.IO.Path.Combine(from, "settings.json"))) continue;
                        Copy(from, d);
                        try { System.IO.File.Delete(System.IO.Path.Combine(d, "api.json")); } catch { }   // 실행 중에만 쓰는 파일
                        break;
                    }
                }
                return d;
            }
            catch { return null; }   // 쓸 수 없는 폴더(Program Files · 읽기 전용)면 예전처럼 사용자 폴더에
        }

        /// <summary>설정 · 기록 폴더: 포터블이면 exe 옆 data, 아니면 root\ReNow{profile}</summary>
        public static string Dir(Environment.SpecialFolder root) => PortableDir ?? UserDir(root);

        /// <summary>root\ReNow{profile} (없고 예전 폴더가 있으면 복사해 옮김). DeckNow 와 같이 쓰는 api.json · FFmpeg 는 포터블이어도 여기</summary>
        public static string UserDir(Environment.SpecialFolder root, bool create = true)
        {
            string baseDir = Environment.GetFolderPath(root);
            string d = System.IO.Path.Combine(baseDir, Name + Program.Profile), was = System.IO.Path.Combine(baseDir, Was + Program.Profile);
            if (!create && PortableDir != null) return !System.IO.Directory.Exists(d) && System.IO.Directory.Exists(was) ? was : d;   // 자리만 알려 줌 (포터블이 빈 폴더를 남기거나 설치본의 폴더를 옮기지 않게)
            lock (_dirs)
            {
                if (_dirs.TryGetValue(d, out var use)) d = use;
                else
                {
                    // %LOCALAPPDATA% (FFmpeg · 기록)는 옛 폴더가 있으면 옮기지 않고 그대로 씀: FarHand(RemoteNow) 서비스 · TapDeck(DeckNow) 이 그 안의 ffmpeg.exe 를 경로로 기억하고 있음
                    string to = d; _dirs[to] = d = root == Environment.SpecialFolder.LocalApplicationData ? (!System.IO.Directory.Exists(to) && System.IO.Directory.Exists(was) ? was : to) : NowKit.TakeOver.Folder(was, to);   // 한 번 정한 자리는 끝날 때까지 그대로
                }
            }
            if (!create) return d;
            string old = System.IO.Path.Combine(baseDir, Old + Program.Profile);
            if (!System.IO.Directory.Exists(d) && System.IO.Directory.Exists(old))
            {
                try { Copy(old, d); } catch { }
            }
            try { System.IO.Directory.CreateDirectory(d); } catch { }
            return d;
        }

        static readonly System.Collections.Generic.Dictionary<string, string> _dirs = new System.Collections.Generic.Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        /// <summary>이어받은 설정 폴더들 (옛 자리, 새 자리)</summary>
        public static (string, string)[] Moved() => new[] { Environment.SpecialFolder.ApplicationData }.Select(r => Environment.GetFolderPath(r)).Select(b => (System.IO.Path.Combine(b, Was + Program.Profile), System.IO.Path.Combine(b, Name + Program.Profile))).ToArray();

        static void Copy(string from, string to)
        {
            System.IO.Directory.CreateDirectory(to);
            foreach (var f in System.IO.Directory.GetFiles(from))
            {
                string n = System.IO.Path.GetFileName(f);
                if (n.EndsWith(".log", StringComparison.OrdinalIgnoreCase)) continue;
                try { System.IO.File.Copy(f, System.IO.Path.Combine(to, n), false); } catch { }
            }
            foreach (var sub in System.IO.Directory.GetDirectories(from)) Copy(sub, System.IO.Path.Combine(to, System.IO.Path.GetFileName(sub)));
        }

        /// <summary>기본 저장 폴더: 동영상\Rewynd (예전 이름의 폴더가 이미 있으면 그대로 씀)</summary>
        public static string VideosDir()
        {
            string v = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
            return new[] { Name, Was, Old }.Select(x => System.IO.Path.Combine(v, x)).FirstOrDefault(System.IO.Directory.Exists) ?? System.IO.Path.Combine(v, Name);
        }
    }

    static class Program
    {
        /// <summary>--profile 이름: 설정 폴더·단일 실행 잠금을 분리 (여러 설정으로 동시 실행·테스트용)</summary>
        public static string Profile = "";
        public static string ShowEventName => "Local\\ReplayLite.Show" + Profile;
        static void ShowExisting()
        {
            try { EventWaitHandle.OpenExisting(ShowEventName).Set(); }
            catch
            {
                I18n.Box("Rewynd 가 이미 (관리자 권한으로) 실행 중입니다.\n작업 표시줄 오른쪽 트레이 아이콘을 확인하세요.",
                         "Rewynd", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        [STAThread]
        static void Main(string[] args)
        {
            // 옛 이름(ReNow.exe)으로 켜졌으면 새 exe 로 (옛 버전의 업데이트 · 옛 이름으로 등록된 작업이 부름)
            bool cmd = args.Length > 0 && (!args[0].StartsWith("-") || args[0] == "--startup-task" || args[0] == "--lab-reg" || args[0] == "--labs-restore");
            if (NowKit.Renamed.Handover(args, Brand.Name, new[] { Brand.Was }, out int hc, cmd)) { Environment.Exit(hc); return; }
            // 시작 방식 '관리자 · UAC 없음' 등록/해제 (UAC 로 한 번 실행된 도우미)
            if (args.Length >= 3 && args[0] == "--startup-task") { Environment.Exit(StartupManager.ElevatedMain(args)); return; }
            // 실험실 시스템 튜닝: 관리자 도우미 (허용된 HKLM 값만) · 설치 프로그램이 제거 전에 부르는 '모두 되돌리기'
            if (args.Length >= 2 && args[0] == "--lab-reg") { Environment.Exit(LabTweaks.ElevatedMain(args[1])); return; }
            if (args.Length >= 1 && args[0] == "--labs-restore") { Environment.Exit(LabTweaks.RestoreAllCli()); return; }
            // 업데이트 도우미 (임시 폴더의 ReNow 복사본): ReNow 가 꺼지면 새 버전을 설치하고 다시 연다
            if (args.Length >= 6 && args[0] == "--apply-update") { Environment.Exit(UpdateApply.HelperMain(args)); return; }
            // 명령줄 (status · buffer · record · clip): 켜져 있는 ReNow 에게 묻고 창 없이 끝
            if (args.Length > 0 && !args[0].StartsWith("-"))
            {
                int pn = Array.IndexOf(args, "--profile"); if (pn > 0 && pn + 1 < args.Length) Profile = "-" + string.Concat(args[pn + 1].Where(char.IsLetterOrDigit));
                int code = Commands.Handle(args); if (code >= 0) { Environment.Exit(code); return; }
            }
            // 관리자 권한 재시작 시: 이전 인스턴스가 완전히 종료될 때까지 대기
            int wi = Array.IndexOf(args, "--wait-pid");
            if (wi >= 0 && wi + 1 < args.Length && int.TryParse(args[wi + 1], out int pid))
            {
                try { Process.GetProcessById(pid).WaitForExit(130000); } catch { }   // 녹화 · 저장을 마저 끝내느라 오래 걸릴 수 있음 (업데이트 도우미와 같은 시간)
            }

            int pi = Array.IndexOf(args, "--profile");
            if (pi >= 0 && pi + 1 < args.Length) Profile = "-" + string.Concat(args[pi + 1].Where(char.IsLetterOrDigit));
            // 시작 방식 '관리자 (UAC 창)': 관리자가 아니면 UAC 로 다시 실행하고 끝 (취소하면 일반 권한으로 계속)
            if (StartupManager.ElevateIfAsked(args, Application.ExecutablePath)) return;

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            // 하나만 실행: 이미 실행 중이면 '열기 · 강제 종료 후 새로 시작 · 닫기' (로그온 자동 시작이 겹치면 조용히 끝)
            I18n.Init(InstanceGuard.LanguageFrom(AppSettings.SettingsPath));
            if (Profile.Length > 0 && args.Contains("--dev")) InstanceGuard.ParseDev(args);
            int dvo = Array.IndexOf(args, "--dev-out"); if (Profile.Length > 0 && dvo >= 0 && dvo + 1 < args.Length) StemPlayer.DevDevice = args[dvo + 1];   // 개발용: 편집 미리 듣기를 낼 장치
            InstanceGuard.Verbs = Commands.Verbs;
            if (!InstanceGuard.Acquire("Local\\ReplayLite.SingleInstance" + Profile, new[] { "Rewynd", "ReNow", "ReplayLite" }, Profile,
                    new[] { "--startup-task" }, "Rewynd", I18n.T("Rewynd 가 이미 실행 중입니다"), ShowExisting, args.Contains("--tray"), out var single))
                return;
            using (var mutex = single)
            {
                Application.ThreadException += (s, e) => Log.Write("UI 예외: " + e.Exception);
                AppDomain.CurrentDomain.UnhandledException += (s, e) => Log.Write("치명적 예외: " + e.ExceptionObject);

                int ui = Array.IndexOf(args, "--updated"); if (ui >= 0 && ui + 1 < args.Length) UpdateApply.UpdatedFrom = args[ui + 1];
                bool showSettings = !args.Contains("--tray");
                int si = Array.IndexOf(args, "--shot");   // 개발용: 모든 테마·페이지 스크린샷
                string shotDir = si >= 0 && si + 1 < args.Length ? args[si + 1] : null;
                TrayApp.NoFirstRunUi = shotDir != null;
                TrayApp.StartedHidden = !showSettings && shotDir == null;
                var app = new TrayApp(showSettings && shotDir == null);
                if (shotDir != null)
                {
                    var tm = new System.Windows.Forms.Timer { Interval = 2500 };
                    UI.DevShots.Hidden = args.Contains("--shot-hidden");
                    int sci = Array.IndexOf(args, "--shot-scale"); if (sci >= 0 && sci + 1 < args.Length) int.TryParse(args[sci + 1], out UI.DevShots.Scale);
                    UI.DevShots.Dump = args.Contains("--shot-dump");
                    int szi = Array.IndexOf(args, "--shot-size"); if (szi >= 0 && szi + 1 < args.Length) { var wh = args[szi + 1].Split('x'); UI.DevShots.WinSize = new System.Drawing.Size(int.Parse(wh[0]), int.Parse(wh[1])); }
                    int thi = Array.IndexOf(args, "--shot-themes"); if (thi >= 0 && thi + 1 < args.Length) UI.DevShots.Themes = args[thi + 1].Split(',').Select(int.Parse).ToArray();
                    tm.Tick += (s, e) => { tm.Stop(); if (args.Contains("--shot-wizard")) { UI.DevShots.RunWizard(app, shotDir); return; } int oi = Array.IndexOf(args, "--shot-pages"); UI.DevShots.Run(app, shotDir, args.Contains("--shot-max"), oi >= 0 && oi + 1 < args.Length ? args[oi + 1].Split(',') : null); };
                    tm.Start();
                }
                Application.ApplicationExit += (s, e) => SentCleanup.Flush();
                if (shotDir == null) NowKit.Renamed.Settle(Brand.Name, new[] { Brand.Was }, Brand.PortableDir == null ? Brand.Moved() : new (string, string)[0], () => Profile.Length > 0 || StartupManager.TaskExists(Brand.Was), m => Log.Write(m));
                Application.Run(app);
                GC.KeepAlive(mutex);
            }
        }
    }
}
