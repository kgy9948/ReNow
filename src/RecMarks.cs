using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace ReplayLite
{
    /// <summary>녹화 파일의 한 구간이 실제로 언제였는지 (일시정지하면 새 구간). At · Len 은 파일 안의 초</summary>
    public sealed class RecSpan { public DateTime Utc; public double At, Len; }

    /// <summary>책갈피 하나. T = 파일 안의 위치(초)</summary>
    public sealed class RecMark
    {
        public double T; public bool Knock, Head; public string Weapon = "";
        /// <summary>눌렀을 때 갈 곳: 장면이 보이도록 조금 앞</summary>
        public double Jump => Math.Max(0, T - 4);
        public string Label => string.Join(" · ", new[] { I18n.T(Knock ? "기절" : "킬"), Weapon.Length > 0 ? I18n.T(Weapon) : null, Head ? I18n.T("헤드샷") : null }.Where(x => x != null));
    }

    /// <summary>
    /// 전체 녹화의 킬 책갈피 (배틀그라운드).
    /// 이 게임은 경기에서 나온 뒤에야 리플레이 폴더에 킬 시각을 쓴다 → 녹화가 실제로 언제였는지 적어 두었다가, 폴더가 생기면 맞춰 본다.
    /// 영상 파일은 건드리지 않는다. 크기와 고친 시각으로 알아보므로 이름을 바꾸거나 옮겨도 따라간다.
    /// </summary>
    public static class RecMarks
    {
        sealed class Entry { public string Key, Path = ""; public List<RecSpan> Spans = new List<RecSpan>(); public List<RecMark> Marks = new List<RecMark>(); public HashSet<string> Seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase); public bool Closed; public DateTime Start => Spans[0].Utc; public DateTime End => Spans.Max(x => x.Utc.AddSeconds(x.Len)); }

        const int Keep = 300;
        static readonly object Gate = new object();
        static List<Entry> _all; static Timer _timer; static Func<AppSettings> _set;
        /// <summary>녹화를 저장한 뒤에 책갈피가 달렸을 때 (파일, 킬 수). 다른 스레드에서 부름</summary>
        public static event Action<string, int> Added;
        /// <summary>시험용: 지금 시각</summary>
        public static Func<DateTime> UtcNow = () => DateTime.UtcNow;

        static string FilePath => Path.Combine(AppSettings.AppDataDir, "bookmarks.json");
        static string KeyOf(FileInfo f) => f.Length + "|" + f.LastWriteTimeUtc.Ticks;
        static bool Off(AppSettings s) => s.RecMarks == "off";
        static IEnumerable<RecMark> Shown(AppSettings s, Entry e) => Off(s) ? Enumerable.Empty<RecMark>() : e.Marks.Where(m => !m.Knock || s.RecMarks == "all");

        // ── 쓰는 쪽 ──

        /// <summary>앱을 켤 때: 지난번에 기다리던 녹화가 있으면 이어서 본다</summary>
        public static void Begin(Func<AppSettings> set)
        {
            _set = set;
            ThreadPool.QueueUserWorkItem(_ => { try { Tick(); } catch (Exception ex) { Log.Write("책갈피 확인 오류: " + ex.Message); } });
        }

        /// <summary>녹화가 파일로 만들어진 뒤. 이미 끝난 경기의 킬 수를 돌려준다</summary>
        public static int Register(AppSettings s, string path, List<RecSpan> spans)
        {
            try
            {
                if (spans == null || spans.Count == 0 || !File.Exists(path)) return 0;
                var e = new Entry { Key = KeyOf(new FileInfo(path)), Path = path, Spans = spans };
                lock (Gate)
                {
                    Load(); _all.RemoveAll(x => x.Key == e.Key); _all.Add(e);
                    if (_all.Count > Keep) _all.RemoveRange(0, _all.Count - Keep);
                    if (!Off(s)) Look(s, e);
                    Save(); Arm();
                    return Shown(s, e).Count(m => !m.Knock);
                }
            }
            catch (Exception ex) { Log.Write("책갈피 달기 실패: " + ex.Message); return 0; }
        }

        /// <summary>아직 끝나지 않은 경기를 기다리는 녹화: 끝난 지 1시간까지 10초마다 본다 (한 경기는 35분을 넘지 않음)</summary>
        static bool Waiting(Entry e) => !e.Closed && (UtcNow() - e.End).TotalMinutes < 60;

        static void Arm()
        {
            var s = _set?.Invoke();
            bool on = s != null && !Off(s) && Directory.Exists(PubgReplay.Dir(s)) && _all.Any(Waiting);
            if (on && _timer == null) _timer = new Timer(_ => { try { Tick(); } catch (Exception ex) { Log.Write("책갈피 확인 오류: " + ex.Message); } }, null, 10000, 10000);
            else if (!on && _timer != null) { _timer.Dispose(); _timer = null; }
        }

        static bool _first = true;
        static void Tick()
        {
            var s = _set?.Invoke(); if (s == null) return;
            var news = new List<(string, int)>();
            lock (Gate)
            {
                Load(); bool changed = false;
                if (!Off(s)) foreach (var e in _all)
                {
                    // 켠 뒤 처음에는 앱을 꺼 둔 동안 끝난 경기도 (사흘 안)
                    if (!(_first ? !e.Closed && (UtcNow() - e.End).TotalDays < 3 : Waiting(e))) continue;
                    int was = Shown(s, e).Count(m => !m.Knock);
                    if (!Look(s, e)) continue;
                    changed = true; int n = Shown(s, e).Count(m => !m.Knock);
                    if (n > was) news.Add((e.Path, n));
                }
                _first = false;
                if (changed) Save();
                Arm();
            }
            foreach (var (p, n) in news) try { Added?.Invoke(p, n); } catch { }
        }

        /// <summary>시험용: 타이머 없이 한 번</summary>
        internal static void TickNow(Func<AppSettings> set) { _set = set; Tick(); }
        internal static void ResetForTest() { lock (Gate) { _all = null; _first = true; _timer?.Dispose(); _timer = null; } }

        /// <summary>이 녹화와 겹치는 경기를 찾아 책갈피를 단다. 달라진 것이 있으면 true</summary>
        static bool Look(AppSettings s, Entry e)
        {
            bool changed = false; DateTime a = e.Start, b = e.End;
            foreach (var m in PubgReplay.Matches(PubgReplay.Dir(s), a, UtcNow()))
            {
                if (e.Seen.Contains(m.Name) || m.End <= a || m.Start >= b) continue;
                e.Seen.Add(m.Name); changed = true; int n = 0;
                foreach (var k in m.Kills())
                {
                    double? t = At(e.Spans, k.utc); if (t == null) continue;   // 녹화하지 않은 때 (일시정지 등)
                    e.Marks.Add(new RecMark { T = t.Value, Knock = k.knock, Head = k.head, Weapon = k.weapon }); n++;
                }
                if (m.End >= b) e.Closed = true;
                Log.Write($"책갈피: 배틀그라운드 경기 1개에서 {n}개 (킬 {e.Marks.Count(x => !x.Knock)})");
            }
            if (changed) e.Marks.Sort((x, y) => x.T.CompareTo(y.T));
            return changed;
        }

        /// <summary>실제 시각 → 파일 안의 위치. 녹화하지 않은 때면 null</summary>
        public static double? At(List<RecSpan> spans, DateTime utc)
        {
            foreach (var x in spans) { double d = (utc - x.Utc).TotalSeconds; if (d >= 0 && d <= x.Len) return x.At + d; }
            return null;
        }

        // ── 보는 쪽 ──

        static Entry Find(FileInfo f) { Load(); string k = KeyOf(f); return _all.LastOrDefault(x => x.Key == k); }

        public static List<RecMark> For(AppSettings s, string path)
        {
            try { var f = new FileInfo(path); if (f.Exists) lock (Gate) { var e = Find(f); if (e != null) { if (!Off(s) && !e.Closed && (UtcNow() - e.End).TotalDays < 3 && Look(s, e)) Save(); return Shown(s, e).ToList(); } } }
            catch (Exception ex) { Log.Write("책갈피 읽기 실패: " + ex.Message); }
            return new List<RecMark>();
        }

        /// <summary>보관함에 보일 킬 수</summary>
        public static int Kills(AppSettings s, FileInfo f) { lock (Gate) { var e = Find(f); return e == null ? 0 : Shown(s, e).Count(m => !m.Knock); } }

        /// <summary>전체 녹화들이 실제로 언제였는지 (사건 줄에서 그 장면으로 갈 때). 지금 있는 파일만, 옮겼어도 list 에서 찾는다</summary>
        public static List<(string path, List<RecSpan> spans)> Recordings(IEnumerable<ClipInfo> list)
        {
            var r = new List<(string, List<RecSpan>)>(); var by = new Dictionary<string, string>();
            foreach (var c in list) try { by[KeyOf(new FileInfo(c.Path))] = c.Path; } catch { }
            lock (Gate) { Load(); foreach (var e in _all) if (by.TryGetValue(e.Key, out var p)) r.Add((p, e.Spans.ToList())); }
            return r;
        }

        // ── 저장 ──

        static double Ms(DateTime d) => (d - Epoch).TotalMilliseconds;
        internal static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        static void Load()
        {
            if (_all != null) return;
            _all = new List<Entry>();
            try
            {
                if (!File.Exists(FilePath)) return;
                foreach (var o in MiniJson.Arr(MiniJson.Get(MiniJson.Parse(File.ReadAllText(FilePath, Encoding.UTF8)), "recordings")) ?? new List<object>())
                {
                    var e = new Entry { Key = MiniJson.Str(o, "key"), Path = MiniJson.Str(o, "path") ?? "", Closed = MiniJson.Bool(o, false, "closed") };
                    foreach (var x in MiniJson.Arr(MiniJson.Get(o, "spans")) ?? new List<object>()) e.Spans.Add(new RecSpan { Utc = Epoch.AddMilliseconds(MiniJson.Num(x, 0, "utc")), At = MiniJson.Num(x, 0, "at"), Len = MiniJson.Num(x, 0, "len") });
                    foreach (var x in MiniJson.Arr(MiniJson.Get(o, "marks")) ?? new List<object>()) e.Marks.Add(new RecMark { T = MiniJson.Num(x, 0, "t"), Knock = MiniJson.Bool(x, false, "knock"), Head = MiniJson.Bool(x, false, "head"), Weapon = MiniJson.Str(x, "weapon") ?? "" });
                    foreach (var x in MiniJson.Arr(MiniJson.Get(o, "matches")) ?? new List<object>()) if (x is string n) e.Seen.Add(n);
                    if (e.Key != null && e.Spans.Count > 0) _all.Add(e);
                }
            }
            catch (Exception ex) { Log.Write("책갈피 파일을 읽지 못함: " + ex.Message); }
        }

        static void Save()
        {
            try
            {
                var list = _all.Select(e => (object)MiniJson.O("key", e.Key, "path", e.Path, "closed", e.Closed,
                    "spans", e.Spans.Select(x => (object)MiniJson.O("utc", Math.Round(Ms(x.Utc)), "at", Math.Round(x.At, 3), "len", Math.Round(x.Len, 3))).ToList(),
                    "marks", e.Marks.Select(x => (object)MiniJson.O("t", Math.Round(x.T, 2), "knock", x.Knock, "head", x.Head, "weapon", x.Weapon)).ToList(),
                    "matches", e.Seen.Select(x => (object)x).ToList())).ToList();
                string tmp = FilePath + ".tmp"; File.WriteAllText(tmp, MiniJson.Write(MiniJson.O("recordings", list)), new UTF8Encoding(false));
                if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null); else File.Move(tmp, FilePath);
            }
            catch (Exception ex) { Log.Write("책갈피 저장 실패: " + ex.Message); }
        }
    }

    /// <summary>
    /// 배틀그라운드가 경기 뒤에 남기는 리플레이 폴더에서 내 킬 시각만 읽는다 (읽기 전용).
    /// PUBG.replayinfo: Timestamp = 시작(유닉스 ms), LengthInMS, RecordUserNickName · events\killN, DBNON: time1 = 시작부터 ms, data = base64 JSON.
    /// 상대 이름과 번호는 저장하지 않는다.
    /// </summary>
    public static class PubgReplay
    {
        public static string DefaultDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"TslGame\Saved\Demos");
        public static string Dir(AppSettings s) { try { string p = GameDef.Get("pubg").Clip(s).Path; if (!string.IsNullOrWhiteSpace(p) && Directory.Exists(p)) return p; } catch { } return DefaultDir; }

        public sealed class Match
        {
            public string Folder, Name, Me, MeId; public DateTime Start, End;
            public IEnumerable<(DateTime utc, bool knock, bool head, string weapon)> Kills()
            {
                string dir = Path.Combine(Folder, "events"); if (!Directory.Exists(dir)) yield break;
                foreach (var f in Directory.GetFiles(dir))
                {
                    var n = Regex.Match(Path.GetFileName(f), @"^(kill|DBNO)\d+$", RegexOptions.IgnoreCase); if (!n.Success) continue;
                    object j, d;
                    try { j = Read(f); d = MiniJson.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(MiniJson.Str(j, "data") ?? ""))); }
                    catch (Exception ex) { Log.Write("배틀그라운드 기록 한 줄을 읽지 못함: " + ex.Message); continue; }
                    // RecordUserId 는 킬 기록의 번호와 종류가 달라 이름으로 본다 (클랜 표시는 빼고)
                    if (!IsMe(d, "instigator") || IsMe(d, "victim")) continue;
                    double t = MiniJson.Num(j, -1, "time1"); if (t < 0) continue;
                    yield return (Start.AddMilliseconds(t), n.Groups[1].Value[0] != 'k' && n.Groups[1].Value[0] != 'K', MiniJson.Str(d, "damageReason") == "HeadShot", Weapon(MiniJson.Str(d, "damageCauseClassName"), MiniJson.Str(d, "damageTypeCategory")));
                }
            }
            bool IsMe(object d, string who) => Bare(MiniJson.Str(d, who + "Name")) == Me || (!string.IsNullOrEmpty(MeId) && MiniJson.Str(d, who + "NetId") == MeId);
        }

        static string Bare(string n) => Regex.Replace(n ?? "", @"^\[[^\]]*\]\s*", "").Trim();

        /// <summary>앞에 길이 4바이트가 붙은 JSON</summary>
        static object Read(string f)
        {
            byte[] b; using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) { b = new byte[fs.Length]; int n = 0, r; while (n < b.Length && (r = fs.Read(b, n, b.Length - n)) > 0) n += r; }
            int a = Array.IndexOf(b, (byte)'{'), z = Array.LastIndexOf(b, (byte)'}'); if (a < 0 || z < a) throw new InvalidDataException("JSON 이 없음");
            return MiniJson.Parse(Encoding.UTF8.GetString(b, a, z - a + 1));
        }

        /// <summary>since 뒤에 폴더가 생긴 경기들. 쓰는 중일 수 있는 것(3초 안)은 다음에</summary>
        public static List<Match> Matches(string dir, DateTime since, DateTime now)
        {
            var list = new List<Match>();
            if (!Directory.Exists(dir)) return list;
            foreach (var d in new DirectoryInfo(dir).EnumerateDirectories("match.*"))
            {
                try
                {
                    var info = new FileInfo(Path.Combine(d.FullName, "PUBG.replayinfo"));
                    if (!info.Exists || info.LastWriteTimeUtc < since || (now - info.LastWriteTimeUtc).TotalSeconds < 3) continue;
                    var j = Read(info.FullName); double ts = MiniJson.Num(j, 0, "Timestamp"), len = MiniJson.Num(j, 0, "LengthInMS"); string me = Bare(MiniJson.Str(j, "RecordUserNickName"));
                    if (ts <= 0 || len <= 0 || me.Length == 0) continue;
                    var st = RecMarks.Epoch.AddMilliseconds(ts);
                    list.Add(new Match { Folder = d.FullName, Name = d.Name, Me = me, MeId = MiniJson.Str(j, "RecordUserId"), Start = st, End = st.AddMilliseconds(len) });
                }
                catch (Exception ex) { Log.Write("배틀그라운드 경기 기록을 읽지 못함: " + ex.Message); }
            }
            list.Sort((x, y) => x.Start.CompareTo(y.Start));
            return list;
        }

        // 게임 안의 이름과 많이 다른 것만 (PUBG 가 공개한 api-assets 의 무기 이름 표). 나머지는 Weap · _C 만 떼면 그대로다
        static readonly Dictionary<string, string> Names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["HK416"] = "M416", ["AK47"] = "AKM", ["ACE32"] = "ACE32", ["BerylM762"] = "Beryl M762", ["Mk47Mutant"] = "Mk47 Mutant", ["FNFal"] = "SLR", ["SCAR-L"] = "SCAR-L", ["FamasG2"] = "FAMAS", ["QBZ95"] = "QBZ", ["QBU88"] = "QBU",
            ["UMP"] = "UMP45", ["UZI"] = "Micro UZI", ["Thompson"] = "Tommy Gun", ["BizonPP19"] = "PP-19 Bizon", ["vz61Skorpion"] = "Skorpion", ["Saiga12"] = "S12K", ["Winchester"] = "S1897", ["Berreta686"] = "S686", ["OriginS12"] = "O12",
            ["Win1894"] = "Win94", ["Win94"] = "Win94", ["Mosin"] = "Mosin Nagant", ["L6"] = "Lynx AMR", ["DesertEagle"] = "Deagle", ["M9"] = "P92", ["M1911"] = "P1911", ["G18"] = "P18C", ["NagantM1895"] = "R1895", ["Rhino"] = "R45", ["Crossbow_1"] = "Crossbow", ["PanzerFaust100M"] = "Panzerfaust",
        };

        public static string Weapon(string cls, string category)
        {
            if (string.IsNullOrEmpty(cls)) return "";
            if (cls.StartsWith("Player", StringComparison.OrdinalIgnoreCase)) return category == "Damage_DBNO" ? "" : category != null && category.StartsWith("Damage_Punch") ? "주먹" : "";
            if (cls.IndexOf("Grenade", StringComparison.OrdinalIgnoreCase) >= 0) return "수류탄";
            if (cls.IndexOf("Molotov", StringComparison.OrdinalIgnoreCase) >= 0) return "화염병";
            if (category != null && category.IndexOf("Vehicle", StringComparison.OrdinalIgnoreCase) >= 0) return "차량";
            string n = Regex.Replace(cls.Substring(cls.LastIndexOf('.') + 1), @"^Weap|_C$", "");
            n = Regex.Replace(n, @"^Weap|_C$", "");
            return Names.TryGetValue(n, out var x) ? x : Regex.IsMatch(n, @"^[\w \-]{1,24}$") ? n.Replace('_', ' ') : "";
        }
    }
}
