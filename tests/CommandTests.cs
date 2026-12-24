using System;
using System.Linq;
using System.Threading;
using NamuLabs;

namespace ReplayLite.Tests
{
    static partial class Runner
    {
        static void T_Commands()
        {
            Environment.SetEnvironmentVariable("NAMULABS_CMD_TEST", "unit" + System.Diagnostics.Process.GetCurrentProcess().Id);
            Eq(true, CmdPipe.IsCommand(new[] { "status", "--json" }, "status"), "명령"); Eq(false, CmdPipe.IsCommand(new[] { "Status.mp4" }, "status"), "파일 이름");
            Eq("{\"ok\":true,\"a\":\"x\\\"\\n\",\"n\":1.5,\"z\":null,\"l\":[1,2]}", CmdPipe.Json(CmdPipe.Ok("a", "x\"\n", "n", 1.5, "z", null, "l", new[] { 1, 2 })), "JSON");
            Eq(null, CmdPipe.Ask("CmdTest", new[] { "status" }, 2000, out _, out bool late), "꺼져 있음"); Eq(false, late);
            CmdPipe.Serve("CmdTest", a => a[0] == "status" ? CmdPipe.Ok("n", a.Length) : a[0] == "boom" ? throw new Exception("C:\\비밀") : null);
            try
            {
                string j = null, text = null;
                for (int i = 0; i < 20 && j == null; i++) { j = CmdPipe.Ask("CmdTest", new[] { "status", "둘" }, 2000, out text, out _); if (j == null) Thread.Sleep(100); }
                Eq("{\"ok\":true,\"n\":2}", j, "대답"); Eq("n              2", text, "글");
                Eq("{\"ok\":false,\"error\":\"unknown-command\",\"message\":null}", CmdPipe.Ask("CmdTest", new[] { "rm" }, 2000, out _, out _), "모르는 명령");
                Eq(false, CmdPipe.Ask("CmdTest", new[] { "boom" }, 2000, out _, out _).Contains("비밀"), "오류 내용은 밖으로 안 나감");
                Eq(8, Enumerable.Range(0, 8).AsParallel().Count(i => { for (int k = 0; k < 10; k++) if (CmdPipe.Ask("CmdTest", new[] { "status" }, 3000, out _, out _) != null) return true; return false; }), "동시에");
            }
            finally { CmdPipe.Stop(); }
        }
    }
}
