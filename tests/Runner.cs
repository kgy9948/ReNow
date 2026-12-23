using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace ReplayLite.Tests
{
    /// <summary>게임 없이 돌리는 시험. 표본의 출처는 samples.md. 인자: 이름 일부 (그 시험만)</summary>
    static partial class Runner
    {
        static int _ok, _bad; static string _name;
        public static string Tmp;

        [STAThread]
        static int Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;
            // 기록 · 설정이 사용자 폴더로 가지 않게: exe 옆 data 폴더 (포터블 방식)
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            Directory.CreateDirectory(Path.Combine(dir, "data")); File.WriteAllText(Path.Combine(dir, "portable.txt"), "");
            Tmp = Path.Combine(dir, "tmp"); if (Directory.Exists(Tmp)) Directory.Delete(Tmp, true); Directory.CreateDirectory(Tmp);
            foreach (var m in typeof(Runner).GetMethods(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic).Where(m => m.Name.StartsWith("T_")).OrderBy(m => m.Name))
            {
                if (args.Length > 0 && !args.Any(a => m.Name.IndexOf(a, StringComparison.OrdinalIgnoreCase) >= 0)) continue;
                _name = m.Name.Substring(2); int b = _bad, o = _ok;
                try { m.Invoke(null, null); } catch (Exception ex) { _bad++; Console.WriteLine("  ✗ " + _name + ": 예외 " + (ex.InnerException ?? ex)); }
                Console.WriteLine((_bad == b ? "✓ " : "✗ ") + _name + " (" + (_ok - o) + ")");
            }
            Console.WriteLine($"\n확인 {_ok + _bad}개 중 통과 {_ok} · 실패 {_bad}");
            return _bad == 0 ? 0 : 1;
        }

        static void Eq(object want, object got, string what = "")
        {
            if (Equals(want, got)) _ok++; else { _bad++; Console.WriteLine($"  ✗ {_name} {what}: 기대 [{want}] 결과 [{got}]"); }
        }

        /// <summary>통로 하나를 게임 없이: 보낸 이벤트를 모으고 시계를 손으로 움직인다</summary>
        sealed class Bench<T> where T : Feed
        {
            public readonly T F; public readonly List<string> Out = new List<string>(); public readonly List<ClipSpan> Spans = new List<ClipSpan>(); public DateTime Now = new DateTime(2026, 12, 23, 20, 0, 0);
            public readonly AppSettings S = new AppSettings();
            public Bench(string id, T f, string me = null, bool all = true, Action<GameClip> edit = null)
            {
                var d = GameDef.Get(id); if (all) d.SetEvents(S, string.Join(",", d.Events.Select(e => e.key)));
                d.Edit(S, g => { g.Name = me; edit?.Invoke(g); });
                F = f; f.C = new FeedCtx { Def = d, Set = d.Clip(S), App = S, Send = (t, sp) => { Out.Add(t); Spans.Add(sp); }, Clock = () => Now };
            }
            public string Take() { string r = string.Join(",", Out); Out.Clear(); return r; }
        }
        static Bench<T> B<T>(string id, T f, string me = null, bool all = true, Action<GameClip> edit = null) where T : Feed => new Bench<T>(id, f, me, all, edit);
        static void Lines(LogFeed f, string text, bool old = false) { foreach (var l in text.Replace("\r", "").Split('\n')) if (l.Length > 0) f.Test(l, old); }
        static object J(string s) => MiniJson.Parse(s);
        static byte[] Put(byte[] b, int o, object v) { var x = v is int i ? BitConverter.GetBytes(i) : v is uint u ? BitConverter.GetBytes(u) : v is float f ? BitConverter.GetBytes(f) : v is double d ? BitConverter.GetBytes(d) : v is short s ? BitConverter.GetBytes(s) : v is ushort w ? BitConverter.GetBytes(w) : v is ulong q ? BitConverter.GetBytes(q) : v is byte y ? new[] { y } : Encoding.ASCII.GetBytes((string)v); x.CopyTo(b, o); return b; }
    }
}
