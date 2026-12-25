using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;

namespace ReplayLite
{
    /// <summary>편집 창에서 하던 것 (구간 · 화면 자르기 · 소리)을 클립마다 기억한다: 창을 닫거나 Windows 가 꺼져도 다음에 열면 이어진다. 영상 파일은 건드리지 않는다</summary>
    public static class EditMemory
    {
        public sealed class State
        {
            public List<(double a, double b, bool keep)> Segs = new List<(double a, double b, bool keep)>(); public Rectangle Crop; public int[] Vol; public bool[] Mute;
            public bool Empty => Segs.All(x => x.keep) && Segs.Count <= 1 && Crop.IsEmpty && (Vol == null || Vol.All(v => v == 100)) && (Mute == null || Mute.All(m => !m));
        }

        const int Keep = 60;
        static string FilePath => Path.Combine(AppSettings.AppDataDir, "edits.json");
        static string KeyOf(string path) { var f = new FileInfo(path); return f.Length + "|" + f.LastWriteTimeUtc.Ticks; }

        static List<object> Load()
        {
            try { return MiniJson.Arr(MiniJson.Get(MiniJson.Parse(File.ReadAllText(FilePath, Encoding.UTF8)), "edits")) ?? new List<object>(); } catch { return new List<object>(); }
        }

        /// <summary>지난번에 하던 편집 (없거나 이 영상과 맞지 않으면 null)</summary>
        public static State Get(string path, double dur)
        {
            try
            {
                string k = KeyOf(path); var o = Load().FirstOrDefault(x => MiniJson.Str(x, "key") == k); if (o == null) return null;
                var s = new State(); double end = 0;
                foreach (var x in MiniJson.Arr(MiniJson.Get(o, "segs")).Select(MiniJson.Arr)) { double a = (double)x[0], b = (double)x[1]; if (Math.Abs(a - end) > 0.01 || b <= a) return null; s.Segs.Add((a, b, (bool)x[2])); end = b; }
                if (s.Segs.Count == 0 || Math.Abs(end - dur) > 0.1 || !s.Segs.Any(x => x.keep)) return null;
                var c = MiniJson.Arr(MiniJson.Get(o, "crop")); if (c != null && c.Count == 4) s.Crop = new Rectangle((int)(double)c[0], (int)(double)c[1], (int)(double)c[2], (int)(double)c[3]);
                s.Vol = MiniJson.Arr(MiniJson.Get(o, "vol"))?.Select(v => (int)(double)v).ToArray(); s.Mute = MiniJson.Arr(MiniJson.Get(o, "mute"))?.Select(v => (bool)v).ToArray();
                return s.Empty ? null : s;
            }
            catch { return null; }
        }

        public static void Set(string path, State s)
        {
            try
            {
                string k = KeyOf(path); var all = Load(); int had = all.RemoveAll(x => MiniJson.Str(x, "key") == k); if (s.Empty && had == 0) return;
                if (!s.Empty) all.Add(MiniJson.O("key", k, "segs", s.Segs.Select(x => (object)new List<object> { x.a, x.b, x.keep }).ToList(), "crop", s.Crop.IsEmpty ? null : new List<object> { (double)s.Crop.X, (double)s.Crop.Y, (double)s.Crop.Width, (double)s.Crop.Height },
                    "vol", s.Vol?.Select(v => (object)(double)v).ToList(), "mute", s.Mute?.Select(v => (object)v).ToList()));
                if (all.Count > Keep) all.RemoveRange(0, all.Count - Keep);
                string tmp = FilePath + ".tmp"; File.WriteAllText(tmp, MiniJson.Write(MiniJson.O("edits", all)), new UTF8Encoding(false));
                if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null); else File.Move(tmp, FilePath);
            }
            catch (Exception ex) { Log.Write("편집 기억하지 못함: " + ex.Message); }
        }
    }
}
