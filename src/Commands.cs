using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using NamuLabs;

namespace ReplayLite
{
    /// <summary>
    /// 명령줄: ReNow.exe status | buffer on|off | record start|stop | clip save [--seconds 30]  (--json 이면 한 줄 JSON).
    /// 켜져 있는 ReNow 에게 묻고 바로 끝난다. 창을 띄우지 않고, 클립 이름 · 폴더는 알려 주지 않는다 (개수 · 크기 · 시각만).
    /// </summary>
    static class Commands
    {
        internal static readonly string[] Verbs = { "status", "buffer", "record", "clip" };
        static string PipeApp => "Rewynd" + Program.Profile;

        /// <summary>명령이면 처리하고 종료 코드, 아니면 -1</summary>
        public static int Handle(string[] args)
        {
            if (!CmdPipe.IsCommand(args, Verbs)) return -1;
            var a = args.ToList(); int i = a.IndexOf("--profile"); if (i > 0) a.RemoveRange(i, Math.Min(2, a.Count - i));
            I18n.Init(InstanceGuard.LanguageFrom(AppSettings.SettingsPath));
            return CmdPipe.Run(PipeApp, a.ToArray(), ApiServer.Version, !I18n.En, a[0] == "status" ? 8000 : 60000, "Rewynd");
        }

        public static void Serve(TrayApp app) => CmdPipe.Serve(PipeApp, a => Answer(app, a), Log.Write);

        static Dictionary<string, object> Answer(TrayApp app, string[] a)
        {
            string what = string.Join(" ", a.Take(2));
            if (what == "status") return app.CommandStatus();
            if (a.Length == 2 && (what == "buffer on" || what == "buffer off"))
            {
                app.BufferFromApi(what == "buffer on" ? "start" : "stop");
                bool on = app.Engine.Running;
                return on == (what == "buffer on") ? CmdPipe.Ok("buffer", on, "message", I18n.T(on ? "리플레이 버퍼를 켰습니다." : "리플레이 버퍼를 껐습니다."))
                                                   : CmdPipe.Fail("failed", I18n.T(on ? "리플레이 버퍼를 끄지 못했습니다." : "리플레이 버퍼를 켜지 못했습니다."));
            }
            if (a.Length == 2 && what == "record start")
            {
                if (app.Rec.Active) return CmdPipe.Ok("recording", true, "message", I18n.T("이미 녹화하고 있습니다."));
                var r = Wait(app.RecordFromApi("start"), 20);
                return r != null && r.Ok && app.Rec.Active ? CmdPipe.Ok("recording", true, "message", I18n.T("녹화를 시작했습니다."))
                                                          : CmdPipe.Fail("failed", I18n.T("녹화를 시작하지 못했습니다. Rewynd 창에서 상태를 확인해 주세요."));
            }
            if (a.Length == 2 && what == "record stop")
            {
                if (!app.Rec.Active) return CmdPipe.Fail("not-recording", I18n.T("녹화하고 있지 않습니다."));
                var r = Wait(app.RecordFromApi("stop"), 50);
                if (r == null) return CmdPipe.Ok("recording", app.Rec.Active, "saving", true, "message", I18n.T("녹화를 멈췄고 파일로 저장하는 중입니다."));
                return r.Ok ? CmdPipe.Ok("recording", false, "seconds", Math.Round(r.Seconds, 1), "message", I18n.T("녹화를 저장했습니다.")) : CmdPipe.Fail("failed", I18n.T("녹화를 저장하지 못했습니다. Rewynd 창에서 상태를 확인해 주세요."));
            }
            if (what == "clip save" && (a.Length == 2 || a.Length == 4 && a[2] == "--seconds"))
            {
                int sec = 0;
                if (a.Length == 4 && (!int.TryParse(a[3], out sec) || sec < 1 || sec > 300)) return CmdPipe.Fail("bad-value", I18n.T("길이는 1초에서 300초 사이로 적어 주세요."));
                if (app.Engine.Buffer.TotalBytes == 0) return CmdPipe.Fail("nothing-to-save", I18n.T(app.Engine.Running ? "버퍼가 아직 채워지는 중입니다." : "리플레이 버퍼가 꺼져 있어 저장할 영상이 없습니다."));
                var r = Wait(app.SaveFromApi(sec, null), 50);
                if (r == null) return CmdPipe.Fail("timeout", I18n.T("클립을 저장하는 데 오래 걸리고 있습니다."));
                return r.Ok ? CmdPipe.Ok("seconds", Math.Round(r.Seconds, 1), "message", I18n.T("클립을 저장했습니다.")) : CmdPipe.Fail("failed", I18n.T("클립을 저장하지 못했습니다. Rewynd 창에서 상태를 확인해 주세요."));
            }
            return null;
        }
        static T Wait<T>(Task<T> t, int sec) where T : class => t.Wait(sec * 1000) ? t.Result : null;

        // ── 저장 공간 (1분에 한 번만 다시 잼) ──
        static long _bytes; static int _count; static string _root; static DateTime _at;
        public static void Usage(string root, out int count, out long bytes, out long free)
        {
            free = -1;
            try { free = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(root))).AvailableFreeSpace; } catch { }
            if (root != _root || (DateTime.UtcNow - _at).TotalSeconds > 60)
            {
                long b = 0; int n = 0;
                try
                {
                    if (Directory.Exists(root))
                        foreach (var f in new DirectoryInfo(root).EnumerateFiles("*", SearchOption.AllDirectories))
                            if (ClipLibrary.IsClip(f.Extension)) { b += f.Length; n++; }
                }
                catch { }
                _bytes = b; _count = n; _root = root; _at = DateTime.UtcNow;
            }
            count = _count; bytes = _bytes;
        }
        public static void Changed() => _root = null;
    }
}
