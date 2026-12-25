using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ReplayLite.Tests
{
    static partial class Runner
    {
        static void T_EventLine()
        {
            var s = new AppSettings(); var t0 = new DateTime(2026, 5, 1, 10, 0, 0, DateTimeKind.Utc); EventLine.UtcNow = () => t0; EventLine.Clear();
            string clip = Path.Combine(Tmp, "line.mp4"); File.WriteAllText(clip, "x"); void Add(string k, double min, string n = null, string p = null, double len = 0) => EventLine.Add(s, k, n, p, len, t0.AddMinutes(min));
            Add("on", 0); Add("event", 5, "Ace\n이상한 줄"); Add("save", 5.2, "Ace", clip, 30); Add("loud", 9); Add("off", 20); Add("on", 25); Add("save", 30, null, clip, 15); Add("off", 40); Add("on", 120); Add("off", 130); Add("on", 300); Add("loud", 301);
            var all = EventLine.Load(); Eq(12, all.Count, "모두 적힘"); Eq("Ace 이상한 줄", all[1].Name.Replace("\n", " "), "줄바꿈이 있어도 한 줄"); Eq(true, all.First(e => e.Kind == "save").Key.Contains("|"), "파일을 알아볼 열쇠"); Eq(30.0, all.First(e => e.Kind == "save").Len);
            var p = EventLine.Sessions(all, t0.AddMinutes(310), true); Eq(2, p.Count, "켜 두기만 한 판은 뺌"); Eq(2, p[0].Saves); Eq(4, p[0].Events.Count); Eq(2, p[0].On.Count, "5분 끊긴 것은 같은 판"); Eq(t0.AddMinutes(310), p[1].End, "지금 하는 판은 지금까지"); Eq(t0.AddMinutes(301), EventLine.Sessions(all, t0.AddMinutes(900), false)[1].End, "갑자기 꺼진 판은 마지막 일까지");
            Eq(0, EventLine.Sessions(new List<LineEvent>(), t0, true).Count); Eq(1, EventLine.Sessions(new List<LineEvent> { new LineEvent { Utc = t0, Kind = "off" }, new LineEvent { Utc = t0, Kind = "save" } }, t0, false).Count, "짝 없는 off");
            var two = EventLine.Sessions(new List<LineEvent> { new LineEvent { Utc = t0, Kind = "on" }, new LineEvent { Utc = t0.AddMinutes(1), Kind = "loud" }, new LineEvent { Utc = t0.AddHours(5), Kind = "on" }, new LineEvent { Utc = t0.AddHours(5.1), Kind = "loud" } }, t0.AddHours(6), true); Eq(2, two.Count, "off 없이 꺼진 뒤 다시 켬"); Eq(t0.AddMinutes(1), two[0].End);
            // 자리: 순서가 뒤집히지 않고 되짚으면 같은 때
            var k = new LineScale(p[0], 10, 1000, 30); Eq(2, k.Runs.Count, "빈 5분은 접음"); float last = -1; for (int m = 0; m <= 40; m++) { float x = k.X(t0.AddMinutes(m)); if (x < last || x < 10 || x > 1010) Eq("오른쪽으로만", x, m + "분"); last = x; }
            foreach (int m in new[] { 1, 7, 19, 26, 39 }) Eq(true, Math.Abs((k.At(k.X(t0.AddMinutes(m))) - t0.AddMinutes(m)).TotalSeconds) < 2, m + "분 되짚기");
            Eq(1, new LineScale(new PlaySession { Events = { new LineEvent { Utc = t0, Kind = "loud" } } }, 0, 50, 30).Runs.Count);
            // 14일이 지나면 지움 · 망가진 줄 · 끄기
            string f = Path.Combine(AppSettings.AppDataDir, "events.log"); File.AppendAllText(f, "{깨진 줄\n{\"t\":1,\"k\":\"on\"}\n"); Eq(12, EventLine.Load().Count); Eq(12, File.ReadAllLines(f).Length, "망가진 줄 · 오래된 줄은 치움");
            EventLine.UtcNow = () => t0.AddDays(14).AddMinutes(200); Eq(2, EventLine.Load().Count, "14일"); Eq(2, File.ReadAllLines(f).Length); s.NoEventLine = true; Add("loud", 400); Eq(2, EventLine.Load().Count, "끄면 적지 않음");
            EventLine.Clear(); Eq(false, File.Exists(f)); Eq(0, EventLine.Load().Count); EventLine.UtcNow = () => DateTime.UtcNow;
        }

        static void T_LoudSense()
        {
            var t = new DateTime(2026, 1, 1); int Run(IEnumerable<double> v) { var l = new LoudSense(); int n = 0, i = 0; foreach (var x in v) if (l.Feed((float)x, t.AddSeconds(2 * i++))) n++; return n; }
            Eq(1, Run(Enumerable.Repeat(0.05, 20).Concat(new[] { 0.8 }).Concat(Enumerable.Repeat(0.05, 20))), "조용하다가 갑자기"); Eq(0, Run(Enumerable.Repeat(0.7, 60)), "늘 큰 소리"); Eq(0, Run(Enumerable.Repeat(0.0, 20).Concat(new[] { 0.05 })), "커졌어도 작은 소리");
            Eq(1, Run(Enumerable.Repeat(0.05, 20).Concat(Enumerable.Repeat(0.8, 8))), "이어지면 한 번"); Eq(0, Run(new[] { 0.9, 0.9 }), "켜자마자는 모름"); Eq(2, Run(Enumerable.Range(0, 60).Select(i => i == 15 || i == 45 ? 0.9 : 0.04)), "따로 난 두 번");
        }
    }
}
