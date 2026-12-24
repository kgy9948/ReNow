// 앱 이름이 바뀐 뒤: 옛 이름의 exe 로 켜졌을 때 새 exe 로 넘겨주고, 자리를 잡으면 옛 exe 를 치움
// 원본: G:\as\github\NowKit\Shared\Renamed.cs (Kit 을 쓰지 않는 앱용: ReNow · DeckNow · RemoteNow · ShareNow · ClaNotiNow. NowKit/Kit/TakeOver.cs 와 같이 넣을 것)
//   옛 버전의 업데이트는 끝난 뒤 옛 이름의 exe 를 다시 켠다 → 포터블 zip 의 옛이름.exe (rename.py bridge) 또는 설치 폴더에 남겨 둔 옛 exe (setup.ini 의 replaces.keepexe=1)
//   옛 이름으로 등록된 작업 스케줄러 항목도 옛 exe 를 부르므로, 새로 등록할 때까지 옛 exe 를 지우면 안 된다 (Settle 의 keep)
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

namespace NowKit
{
    public static class Renamed
    {
        static string Self { get { using (var p = Process.GetCurrentProcess()) return p.MainModule.FileName; } }

        /// <summary>Main 맨 처음에: 옛 이름의 exe 로 켜졌고 옆에 새 exe 가 있으면 그것을 같은 옵션으로 켜고 true (부른 쪽은 바로 끝냄). wait = 끝날 때까지 기다려 끝 코드를 돌려줌 (명령줄)</summary>
        public static bool Handover(string[] args, string newName, string[] oldNames, out int code, bool wait = false)
        {
            code = 0;
            try
            {
                string me = Self, dir = Path.GetDirectoryName(me), to = Path.Combine(dir, newName + ".exe");
                if (!oldNames.Contains(Path.GetFileNameWithoutExtension(me), StringComparer.OrdinalIgnoreCase) || !File.Exists(to)) return false;
                using (var p = Process.Start(new ProcessStartInfo(to, string.Join(" ", args.Select(Quote))) { UseShellExecute = false, WorkingDirectory = dir }))
                    if (wait) { p.WaitForExit(); code = p.ExitCode; }
                return true;
            }
            catch { return false; }   // 넘겨주지 못하면 옛 이름인 채로 그대로 켬
        }
        internal static string Quote(string s) => s.Length > 0 && s.IndexOfAny(new[] { ' ', '"', '\t' }) < 0 ? s : "\"" + s.Replace("\"", "\\\"") + (s.EndsWith("\\") ? "\\" : "") + "\"";

        /// <summary>새 이름으로 잘 켜진 뒤 (30초쯤) 한 번: 옛 설정 폴더 정리 · 옛 exe 를 가리키던 자동 실행 값과 바로 가기를 돌리고 옛 exe 를 지움. keep = 아직 옛 exe 를 부르는 것이 있음 (작업 스케줄러). busy = 옛 이름의 앱이 돌고 있음 (안 주면 프로세스 이름으로 봄)</summary>
        public static void Settle(string newName, string[] oldNames, (string oldDir, string newDir)[] folders, Func<bool> keep, Action<string> log, int delayMs = 30000, bool? busy = null)
        {
            var t = new Thread(() =>
            {
                try
                {
                    Thread.Sleep(delayMs);
                    bool still = busy ?? oldNames.Any(n => { var ps = Process.GetProcessesByName(n); foreach (var p in ps) p.Dispose(); return ps.Length > 0; });
                    foreach (var f in folders) TakeOver.Done(f.oldDir, f.newDir, still);
                    string dir = Path.GetDirectoryName(Self);
                    if (!still && !(keep?.Invoke() ?? false)) foreach (var n in oldNames) if (File.Exists(Path.Combine(dir, n + ".exe"))) TakeOver.Exe(dir, n, newName);
                }
                catch (Exception ex) { log?.Invoke("옛 이름 정리: " + ex.Message); }
                lock (TakeOver.Notes) { foreach (var n in TakeOver.Notes) log?.Invoke(n); TakeOver.Notes.Clear(); }
            }) { IsBackground = true, Name = "renamed" };
            t.SetApartmentState(ApartmentState.STA); t.Start();   // 바로 가기는 WScript.Shell (STA)
        }
    }
}
