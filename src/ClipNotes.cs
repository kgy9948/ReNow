using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace ReplayLite
{
    /// <summary>
    /// 클립에 붙이는 한 줄 메모와 색 표시. 영상 파일은 건드리지 않고 notes.json 에만 적는다.
    /// 크기와 고친 시각으로 알아보므로(킬 책갈피와 같음) 이름을 바꾸거나 옮겨도 따라간다.
    /// </summary>
    public static class ClipNotes
    {
        public sealed class Note { public string Text = ""; public int Color; public bool Empty => Text.Length == 0 && Color == 0; }

        /// <summary>색 이름 (0 = 없음). 색만으로 구분하지 않게 이름으로도 찾고 보여 준다</summary>
        public static readonly string[] Colors = { "표시 없음", "빨강", "주황", "초록", "파랑", "보라" };
        static readonly int[] Rgb = { 0, 0xE5484D, 0xF08C1A, 0x2FA866, 0x3B82F6, 0x9B5DE5 };
        public static System.Drawing.Color Rgb_(int c) => System.Drawing.Color.FromArgb(unchecked((int)0xFF000000) | Rgb[Math.Max(0, Math.Min(Rgb.Length - 1, c))]);
        public const int MaxText = 80;

        static readonly object Gate = new object();
        static Dictionary<string, Note> _all; static bool _broken;
        static string FilePath => Path.Combine(AppSettings.AppDataDir, "notes.json");
        static string KeyOf(FileInfo f) => f.Length + "|" + f.LastWriteTimeUtc.Ticks;

        /// <summary>줄바꿈 없이 한 줄, 80자까지</summary>
        public static string Clean(string s)
        {
            s = System.Text.RegularExpressions.Regex.Replace(s ?? "", @"\s+", " ").Trim();
            if (s.Length <= MaxText) return s;
            int n = char.IsHighSurrogate(s[MaxText - 1]) ? MaxText - 1 : MaxText;      // 이모지를 반으로 자르지 않게
            return s.Substring(0, n).TrimEnd();
        }

        public static Note Get(FileInfo f) { lock (Gate) { Load(); return _all.TryGetValue(KeyOf(f), out var n) ? n : null; } }
        public static Note Get(string path) { try { var f = new FileInfo(path); return f.Exists ? Get(f) : null; } catch { return null; } }

        /// <summary>메모를 붙인다 (둘 다 비면 지운다). 저장하지 못했으면 false</summary>
        public static bool Set(string path, string text, int color)
        {
            try
            {
                var f = new FileInfo(path); if (!f.Exists) return false;
                var n = new Note { Text = Clean(text), Color = color > 0 && color < Colors.Length ? color : 0 };
                lock (Gate) { Load(); if (n.Empty) { if (!_all.Remove(KeyOf(f))) return true; } else _all[KeyOf(f)] = n; return Save(); }
            }
            catch (Exception ex) { Log.Write("메모 저장 실패: " + ex.Message); return false; }
        }

        /// <summary>찾기: 띄어 쓴 낱말이 모두 이름 · 게임 · 메모 · 색 이름 · 이벤트 가운데 어딘가에 있으면</summary>
        public static bool Match(ClipInfo c, string query)
        {
            var words = (query ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries); if (words.Length == 0) return true;
            string hay = string.Join("\n", c.Name, c.Game, c.Note, c.Color > 0 ? Colors[c.Color] + "\n" + I18n.T(Colors[c.Color]) : "", string.IsNullOrEmpty(c.Tag) ? "" : c.Tag + "\n" + ClipTags.Name(c.Tag) + "\n" + I18n.T(ClipTags.Name(c.Tag)));
            return words.All(w => hay.IndexOf(w, StringComparison.CurrentCultureIgnoreCase) >= 0);
        }

        internal static void ResetForTest() { lock (Gate) { _all = null; _broken = false; } }

        static void Load()
        {
            if (_all != null) return;
            _all = new Dictionary<string, Note>();
            try
            {
                if (!File.Exists(FilePath)) return;
                foreach (var o in MiniJson.Arr(MiniJson.Get(MiniJson.Parse(File.ReadAllText(FilePath, Encoding.UTF8)), "clips")) ?? new List<object>())
                {
                    string k = MiniJson.Str(o, "key"); int c = (int)MiniJson.Num(o, 0, "color"); if (k == null) continue;
                    var n = new Note { Text = Clean(MiniJson.Str(o, "note")), Color = c > 0 && c < Colors.Length ? c : 0 }; if (!n.Empty) _all[k] = n;
                }
            }
            catch (Exception ex) { _broken = true; Log.Write("메모 파일을 읽지 못함: " + ex.Message); }
        }

        static bool Save()
        {
            try
            {
                // 읽지 못한 파일을 덮어쓰기 전에 원본을 남긴다
                if (_broken && File.Exists(FilePath)) { File.Copy(FilePath, FilePath + ".bad", true); _broken = false; }
                string tmp = FilePath + ".tmp"; File.WriteAllText(tmp, MiniJson.Write(MiniJson.O("clips", _all.Select(kv => (object)MiniJson.O("key", kv.Key, "note", kv.Value.Text, "color", kv.Value.Color)).ToList())), new UTF8Encoding(false));
                if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null); else File.Move(tmp, FilePath);
                return true;
            }
            catch (Exception ex) { Log.Write("메모 저장 실패: " + ex.Message); return false; }
        }
    }
}
