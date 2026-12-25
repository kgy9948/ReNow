using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace ReplayLite
{
    /// <summary>한 판의 일 하나. Kind: on · off(버퍼) · save · rec(녹화) · shot · event(게임 이벤트) · loud(큰 소리) · mark(소리 신호)</summary>
    public sealed class LineEvent
    {
        public DateTime Utc; public string Kind = "", Name = "", Path = "", Key = ""; public double Len;
        public DateTime Start => Utc.AddSeconds(-Len);
    }

    /// <summary>
    /// 사건 줄: 저장 · 게임 이벤트 · 큰 소리가 난 때를 시각만 적어 둔다 (소리나 화면은 적지 않음). 이 PC 의 events.log 에만, 14일 동안.
    /// 쓸 때는 한 줄 덧붙이기만 하고, 읽는 것은 클립 보관함을 열 때만 한다.
    /// </summary>
    public static class EventLine
    {
        public const int Days = 14; static readonly object Gate = new object();
        static readonly Queue<LineEvent> _wait = new Queue<LineEvent>(); static bool _writing;
        internal static Func<DateTime> UtcNow = () => DateTime.UtcNow;
        static string FilePath => Path.Combine(AppSettings.AppDataDir, "events.log");
        /// <summary>새 일이 적힘 (다른 스레드에서 부름)</summary>
        public static event Action Changed;

        public static void Add(AppSettings s, string kind, string name = null, string path = null, double len = 0, DateTime? utc = null)
        {
            if (s.NoEventLine) return;
            var e = new LineEvent { Utc = utc ?? UtcNow(), Kind = kind, Name = name ?? "", Path = path ?? "", Len = Math.Max(0, len) };
            if (e.Path.Length > 0) try { var f = new FileInfo(e.Path); if (f.Exists) e.Key = f.Length + "|" + f.LastWriteTimeUtc.Ticks; } catch { }
            lock (_wait) { _wait.Enqueue(e); if (_writing) return; _writing = true; }
            ThreadPool.QueueUserWorkItem(_ => Drain());
        }

        static void Drain()
        {
            while (true)
            {
                List<LineEvent> l; lock (_wait) { if (_wait.Count == 0) { _writing = false; Monitor.PulseAll(_wait); break; } l = _wait.ToList(); _wait.Clear(); }
                lock (Gate) try { File.AppendAllText(FilePath, string.Concat(l.Select(Line)), new UTF8Encoding(false)); } catch (Exception ex) { Log.Write("사건 줄 쓰기 실패: " + ex.Message); }
            }
            try { Changed?.Invoke(); } catch { }
        }

        /// <summary>끌 때: 아직 못 쓴 것을 마저 쓴다</summary>
        public static void Flush() { lock (_wait) for (int i = 0; i < 20 && _writing; i++) Monitor.Wait(_wait, 100); }

        static string Line(LineEvent e)
        {
            var o = MiniJson.O("t", Math.Round((e.Utc - RecMarks.Epoch).TotalMilliseconds), "k", e.Kind);
            if (e.Name.Length > 0) o["n"] = e.Name; if (e.Path.Length > 0) { o["p"] = e.Path; o["key"] = e.Key; } if (e.Len > 0) o["len"] = Math.Round(e.Len, 2);
            return MiniJson.Write(o).Replace("\r", "").Replace("\n", " ") + "\n";
        }

        /// <summary>적힌 것 전부 (시각 순). 14일이 지난 것은 이때 지운다. 망가진 줄은 건너뛴다</summary>
        public static List<LineEvent> Load()
        {
            Flush(); var list = new List<LineEvent>(); bool old = false; var from = UtcNow().AddDays(-Days);
            lock (Gate)
            {
                try
                {
                    if (!File.Exists(FilePath)) return list;
                    foreach (var l in File.ReadAllLines(FilePath, Encoding.UTF8))
                    {
                        if (l.Length < 2) continue;
                        try
                        {
                            var o = MiniJson.Parse(l); var e = new LineEvent { Utc = RecMarks.Epoch.AddMilliseconds(MiniJson.Num(o, 0, "t")), Kind = MiniJson.Str(o, "k") ?? "", Name = MiniJson.Str(o, "n") ?? "", Path = MiniJson.Str(o, "p") ?? "", Key = MiniJson.Str(o, "key") ?? "", Len = MiniJson.Num(o, 0, "len") };
                            if (e.Utc < from) { old = true; continue; }
                            if (e.Kind.Length > 0) list.Add(e);
                        }
                        catch { old = true; }
                    }
                    if (old) { string tmp = FilePath + ".tmp"; File.WriteAllText(tmp, string.Concat(list.Select(Line)), new UTF8Encoding(false)); File.Replace(tmp, FilePath, null); }
                }
                catch (Exception ex) { Log.Write("사건 줄 읽기 실패: " + ex.Message); }
            }
            return list.OrderBy(e => e.Utc).ToList();
        }

        public static void Clear() { Flush(); lock (Gate) try { File.Delete(FilePath); } catch (Exception ex) { Log.Write("사건 줄 지우기 실패: " + ex.Message); } }

        /// <summary>30분 넘게 아무 일 없이 버퍼도 꺼져 있으면 다른 판으로 나눈다 (최근 것이 뒤)</summary>
        public static List<PlaySession> Sessions(List<LineEvent> all, DateTime now, bool running)
        {
            var r = new List<PlaySession>(); PlaySession s = null; DateTime? on = null; DateTime last = DateTime.MinValue;
            foreach (var e in all)
            {
                if (s == null || on == null && (e.Start - last).TotalMinutes > 30) { s = new PlaySession(); r.Add(s); }
                // 앱이 갑자기 꺼져 off 가 없으면 on 이 두 번 이어진다 → 앞의 것은 마지막 일까지로
                if (e.Kind == "on") { if (on != null) { s.On.Add((on.Value, last)); if ((e.Utc - last).TotalMinutes > 30) { s = new PlaySession(); r.Add(s); } } on = e.Utc; }
                else if (e.Kind == "off") { if (on != null) s.On.Add((on.Value, e.Utc)); on = null; }
                else s.Events.Add(e);
                if (e.Utc > last) last = e.Utc;
            }
            if (on != null) s.On.Add((on.Value, running ? now : last));
            // 저장도 사건도 없는 판(켜 두기만 한 때)은 보여 줄 것이 없다. 지금 하고 있는 판은 남긴다
            var cur = running && r.Count > 0 ? r[r.Count - 1] : null;
            r.RemoveAll(x => x != cur && x.Events.Count == 0);
            return r;
        }
    }

    /// <summary>한 판: 버퍼가 켜져 있던 때와 그동안 있던 일</summary>
    public sealed class PlaySession
    {
        public readonly List<(DateTime a, DateTime b)> On = new List<(DateTime, DateTime)>(); public readonly List<LineEvent> Events = new List<LineEvent>();
        public DateTime Start => On.Select(x => x.a).Concat(Events.Select(e => e.Start)).DefaultIfEmpty(DateTime.MinValue).Min();
        public DateTime End => On.Select(x => x.b).Concat(Events.Select(e => e.Utc)).DefaultIfEmpty(DateTime.MinValue).Max();
        public int Saves => Events.Count(e => e.Kind == "save");
    }

    /// <summary>시각 ↔ 가로 자리. 3분 넘게 빈 곳은 접어서 짧은 틈으로 그린다</summary>
    public sealed class LineScale
    {
        public readonly List<(DateTime a, DateTime b, float x0, float x1)> Runs = new List<(DateTime, DateTime, float, float)>();

        public LineScale(PlaySession s, float left, float width, float gap)
        {
            var spans = s.On.Concat(s.Events.Select(e => (a: e.Start.AddSeconds(-20), b: e.Utc.AddSeconds(20)))).OrderBy(x => x.a).ToList(); if (spans.Count == 0) return;
            var runs = new List<(DateTime a, DateTime b)>();
            foreach (var x in spans) { if (runs.Count > 0 && (x.a - runs[runs.Count - 1].b).TotalMinutes < 3) { var l = runs[runs.Count - 1]; runs[runs.Count - 1] = (l.a, x.b > l.b ? x.b : l.b); } else runs.Add(x); }
            double sum = runs.Sum(x => Math.Max(20, (x.b - x.a).TotalSeconds)); float use = Math.Max(10, width - gap * (runs.Count - 1)), at = left;
            foreach (var x in runs) { float w = (float)(use * Math.Max(20, (x.b - x.a).TotalSeconds) / sum); Runs.Add((x.a, x.b, at, at + w)); at += w + gap; }
        }

        public float X(DateTime t)
        {
            if (Runs.Count == 0) return 0; if (t <= Runs[0].a) return Runs[0].x0;
            foreach (var r in Runs) { if (t < r.a) return r.x0; if (t <= r.b) return r.x0 + (float)((t - r.a).TotalSeconds / Math.Max(0.001, (r.b - r.a).TotalSeconds)) * (r.x1 - r.x0); }
            return Runs[Runs.Count - 1].x1;
        }
        public DateTime At(float x)
        {
            if (Runs.Count == 0) return DateTime.MinValue; var r = Runs.OrderBy(q => x < q.x0 ? q.x0 - x : x > q.x1 ? x - q.x1 : 0).First();
            return r.a.AddSeconds(Math.Max(0, Math.Min(1, (x - r.x0) / Math.Max(1, r.x1 - r.x0))) * (r.b - r.a).TotalSeconds);
        }
    }

    /// <summary>평소보다 갑자기 큰 소리를 알아챈다: 2초마다 그동안의 가장 큰 값만 받는다 (소리를 따로 풀거나 담지 않음)</summary>
    public sealed class LoudSense
    {
        readonly Queue<double> _db = new Queue<double>(); DateTime _last = DateTime.MinValue;
        /// <summary>peak 0~1. 최근 1분의 보통 크기보다 10dB 넘게 크고 -14dB 이상이면 true (20초에 한 번까지)</summary>
        public bool Feed(float peak, DateTime now)
        {
            double db = 20 * Math.Log10(Math.Max(1e-5, peak)); bool hit = false;
            if (_db.Count >= 5 && db >= -14)
            {
                var a = _db.OrderBy(x => x).ToArray(); double mid = Math.Max(-60, a[a.Length / 2]);
                if (db - mid >= 10 && (now - _last).TotalSeconds >= 20) { hit = true; _last = now; }
            }
            _db.Enqueue(db); while (_db.Count > 30) _db.Dequeue();
            return hit;
        }
        public void Reset() => _db.Clear();
    }
}
