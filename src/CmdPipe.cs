// NAMU.LABS 공용: 켜져 있는 앱에게 묻는 명령줄 (<앱>.exe status --json 처럼). NowKit 을 쓰지 않는 앱용 — .NET Framework 4.8 · .NET 10 둘 다
// 원본: G:\as\github\NowKit\Shared\CmdPipe.cs  (고치면 각 앱에 복사)
//  앱(켜질 때) : CmdPipe.Serve("MyApp", args => CmdPipe.Ok("version", "1.2.3", "running", true), log);   끝낼 때 CmdPipe.Stop();
//  명령(Main 맨 앞): if (CmdPipe.IsCommand(args, "status", "clip")) return CmdPipe.Run("MyApp", args, "1.2.3", T, 정해진말);
//  · 창을 띄우지 않고 묻지 않음. 한 줄 JSON, 종료 코드 0 = 됨, 1 = 안 됨, 2 = 모르는 명령, 3 = 앱이 꺼져 있음
//  · 같은 Windows 사용자만, 이 PC 안에서만. 비밀번호 · 토큰 · 파일 이름은 답에 넣지 말 것 (개수 · 시각만)
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace NamuLabs
{
    public static class CmdPipe
    {
        const int MaxAsk = 4096, MaxReply = 256 * 1024;
        [DllImport("kernel32.dll")] static extern bool AttachConsole(int pid);
        [DllImport("kernel32.dll")] static extern IntPtr GetStdHandle(int n);
        static CancellationTokenSource _stop;

        /// <summary>시험할 때 사용자가 켜 둔 진짜 앱과 섞이지 않게 이름 뒤에 붙임 (환경 변수 NAMULABS_CMD_TEST, 영문 · 숫자만)</summary>
        static string NameOf(string app)
        {
            string t = string.Concat((Environment.GetEnvironmentVariable("NAMULABS_CMD_TEST") ?? "").Where(c => c < 128 && char.IsLetterOrDigit(c)).Take(20));
            using (var me = Process.GetCurrentProcess()) using (var id = WindowsIdentity.GetCurrent())
                return "NAMU.LABS." + app + ".cmd." + me.SessionId + "." + id.User.Value + (t.Length > 0 ? "." + t : "");
        }

        // ── 답 만들기 ──
        public static Dictionary<string, object> Ok(params object[] kv) => Make(true, kv);
        public static Dictionary<string, object> Fail(string code, string message) => Make(false, new object[] { "error", code, "message", message });
        static Dictionary<string, object> Make(bool ok, object[] kv)
        {
            var d = new Dictionary<string, object> { ["ok"] = ok };
            for (int i = 0; i + 1 < kv.Length; i += 2) d[(string)kv[i]] = kv[i + 1];
            return d;
        }

        public static string Json(object v)
        {
            switch (v)
            {
                case null: return "null";
                case bool b: return b ? "true" : "false";
                case string s: return Quote(s);
                case DateTime t: return Quote(t.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture));
                case IDictionary d: return "{" + string.Join(",", d.Keys.Cast<object>().Select(k => Quote(k.ToString()) + ":" + Json(d[k]))) + "}";
                case IEnumerable e: return "[" + string.Join(",", e.Cast<object>().Select(Json)) + "]";
                case double n when double.IsNaN(n) || double.IsInfinity(n): return "null";
                case IFormattable f: return f.ToString(null, CultureInfo.InvariantCulture);
                default: return Quote(v.ToString());
            }
        }
        static string Quote(string s)
        {
            var b = new StringBuilder("\"");
            foreach (char c in s) if (c == '"' || c == '\\') b.Append('\\').Append(c); else if (c == '\n') b.Append("\\n"); else if (c < ' ' || c == '\u2028' || c == '\u2029' || char.IsSurrogate(c)) b.Append("\\u").Append(((int)c).ToString("x4")); else b.Append(c);
            return b.Append('"').ToString();
        }
        /// <summary>사람이 읽는 글: message 가 있으면 그것만, 아니면 '이름  값' 줄들</summary>
        static string Plain(Dictionary<string, object> d) =>
            d.TryGetValue("message", out var m) && m is string s && s.Length > 0 ? s
            : string.Join("\n", d.Where(x => x.Key != "ok").Select(x => x.Key.PadRight(14) + " " + (x.Value is string v ? v : x.Value == null ? "-" : Json(x.Value))));

        // ── 앱 쪽 ──
        /// <summary>묻는 것을 받기 시작. handle 은 뒤 스레드에서 불림 (느린 일은 스스로 시간을 제한할 것). null 을 돌려주면 모르는 명령</summary>
        public static void Serve(string app, Func<string[], Dictionary<string, object>> handle, Action<string> log = null)
        {
            Stop();
            var cts = _stop = new CancellationTokenSource(); string name = NameOf(app);
            for (int i = 0; i < 2; i++) Task.Run(() => Loop(name, handle, log, cts.Token));
        }
        public static void Stop() { try { _stop?.Cancel(); } catch { } _stop = null; }

        static async Task Loop(string name, Func<string[], Dictionary<string, object>> handle, Action<string> log, CancellationToken stop)
        {
            int bad = 0;
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    using (var p = Open(name))
                    {
                        await p.WaitForConnectionAsync(stop).ConfigureAwait(false); bad = 0;
                        using (var cut = CancellationTokenSource.CreateLinkedTokenSource(stop))
                        {
                            cut.CancelAfter(3000);
                            string ask = null;
                            // 말을 걸어 놓고 가만히 있는 상대는 3초 뒤 끊음 (.NET Framework 는 읽기를 취소하지 못해 파이프를 닫음)
                            using (cut.Token.Register(() => { try { p.Dispose(); } catch { } })) ask = await ReadLine(p, MaxAsk).ConfigureAwait(false);
                            if (ask == null) continue;
                            Dictionary<string, object> r;
                            try { r = handle(ask.Split('\u001f')) ?? Fail("unknown-command", null); }
                            catch (Exception ex) { log?.Invoke("명령 오류: " + ex.GetType().Name + " " + ex.Message); r = Fail("failed", null); }
                            byte[] b = new UTF8Encoding(false).GetBytes(Json(r) + "\n" + Plain(r).Replace("\0", "") + "\0");
                            var w = p.WriteAsync(b, 0, b.Length);
                            if (await Task.WhenAny(w, Task.Delay(5000)).ConfigureAwait(false) == w) { await w.ConfigureAwait(false); await ReadLine(p, 1, 2000).ConfigureAwait(false); }   // 다 읽고 끊을 때까지
                        }
                    }
                }
                catch (OperationCanceledException) { }
                catch (Exception ex) when (ex is IOException || ex is ObjectDisposedException || ex is InvalidOperationException || ex is UnauthorizedAccessException)
                {
                    if (stop.IsCancellationRequested) return;
                    if (++bad == 5) { log?.Invoke("명령 받기를 멈춤: " + ex.Message); return; }
                    await Task.Delay(300).ConfigureAwait(false);
                }
            }
        }

        static NamedPipeServerStream Open(string name)
        {
            var ps = new PipeSecurity();
            using (var id = WindowsIdentity.GetCurrent()) ps.AddAccessRule(new PipeAccessRule(id.User, PipeAccessRights.FullControl, AccessControlType.Allow));
            ps.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));   // 다른 PC 에서는 못 씀
#if NETFRAMEWORK
            return new NamedPipeServerStream(name, PipeDirection.InOut, 4, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 4096, 4096, ps);
#else
            return NamedPipeServerStreamAcl.Create(name, PipeDirection.InOut, 4, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 4096, 4096, ps);
#endif
        }

        /// <summary>\n 또는 \0 까지 (없이 끊기면 null)</summary>
        static async Task<string> ReadLine(Stream s, int max, int ms = 0)
        {
            var got = new MemoryStream(); var b = new byte[1024];
            while (got.Length <= max)
            {
                var t = s.ReadAsync(b, 0, b.Length);
                if (ms > 0 && await Task.WhenAny(t, Task.Delay(ms)).ConfigureAwait(false) != t) { _ = t.ContinueWith(x => x.Exception, TaskContinuationOptions.OnlyOnFaulted); return null; }
                int n = await t.ConfigureAwait(false); if (n <= 0) return null;
                int end = Array.FindIndex(b, 0, n, c => c == 0 || c == (byte)'\n');
                got.Write(b, 0, end >= 0 ? end : n);
                if (end >= 0) return Encoding.UTF8.GetString(got.ToArray());
            }
            return null;
        }

        // ── 명령 쪽 ──
        /// <summary>첫 인자가 정해진 명령인지 (파일 이름 · 창 여는 인자와 섞이지 않게 정확히 같은 말만)</summary>
        public static bool IsCommand(string[] args, params string[] verbs) => args.Length > 0 && verbs.Contains(args[0]);

        /// <summary>켜져 있는 앱에게 묻기. json = null 이면 꺼져 있음(또는 답 없음 = timedOut)</summary>
        public static string Ask(string app, string[] args, int ms, out string text, out bool timedOut)
        {
            text = null; timedOut = false; string line = null, rest = null;
            using (var p = new NamedPipeClientStream(".", NameOf(app), PipeDirection.InOut, PipeOptions.Asynchronous))
            {
                try { p.Connect(700); } catch { return null; }
                var t = Task.Run(async () =>
                {
                    byte[] b = Encoding.UTF8.GetBytes(string.Join("\u001f", args).Replace("\n", " ").Replace("\0", "") + "\n");
                    await p.WriteAsync(b, 0, b.Length).ConfigureAwait(false);
                    var got = new MemoryStream(); var buf = new byte[4096]; int n;
                    while (got.Length < MaxReply && (n = await p.ReadAsync(buf, 0, buf.Length).ConfigureAwait(false)) > 0) { got.Write(buf, 0, n); if (buf[n - 1] == 0) break; }
                    string s = Encoding.UTF8.GetString(got.ToArray()).TrimEnd('\0'); int i = s.IndexOf('\n');
                    if (i > 0) { line = s.Substring(0, i); rest = s.Substring(i + 1); }
                });
                try { timedOut = !t.Wait(ms); } catch { }
                if (timedOut) return null;
            }
            text = rest; return line;
        }

        /// <summary>명령 하나를 처리하고 종료 코드를 돌려줌. korean = 앱의 언어 설정. ms = 답을 기다리는 시간. name = 사람에게 보일 이름</summary>
        public static int Run(string app, string[] args, string version, bool korean, int ms = 8000, string name = null)
        {
            name = name ?? app;
            var a = args.ToList(); bool json = a.RemoveAll(x => x == "--json") > 0;
            string line = Ask(app, a.ToArray(), ms, out string text, out bool late); int code = 0;
            string T(string ko, string en) => korean ? ko : en;
            Dictionary<string, object> own = null;
            if (late) own = Fail("timeout", T(name + " 이(가) 제때 답하지 않았습니다. 잠시 뒤 다시 해 주세요.", name + " did not answer in time. Please try again in a moment."));
            else if (line == null && a[0] == "status" && a.Count == 1) own = Ok("version", version, "running", false);
            else if (line == null) { own = Fail("not-running", T(name + " 이(가) 꺼져 있습니다. 켠 다음 다시 해 주세요.", name + " is not open. Open it and try again.")); code = 3; }
            else if (line.Contains("\"error\":\"unknown-command\"") && line.EndsWith("\"message\":null}")) { own = Fail("unknown-command", T("모르는 명령입니다: ", "Unknown command: ") + string.Join(" ", a)); code = 2; }
            else if (line.Contains("\"error\":\"failed\"") && line.EndsWith("\"message\":null}")) own = Fail("failed", T("하지 못했습니다. 앱의 기록을 확인해 주세요.", "It did not work. Please check the app's log."));
            if (own != null) { line = Json(own); text = Plain(own); }
            bool ok = line.StartsWith("{\"ok\":true"); if (!ok && code == 0) code = 1;
            Print(json ? line : text, !json && !ok); return code;
        }

        /// <summary>창 앱이어도 터미널 · 파이프로 UTF-8 출력</summary>
        public static void Print(string s, bool error = false)
        {
            var h = GetStdHandle(error ? -12 : -11);
            if (h == IntPtr.Zero || h == new IntPtr(-1)) AttachConsole(-1);
            try { Console.OutputEncoding = new UTF8Encoding(false); } catch { }
            try { using (var o = new StreamWriter(error ? Console.OpenStandardError() : Console.OpenStandardOutput(), new UTF8Encoding(false))) { o.Write(s + Environment.NewLine); } } catch { }
        }
    }
}
