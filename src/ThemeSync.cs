using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace ReplayLite
{
    /// <summary>
    /// DeckNow ↔ ReNow 테마 맞추기: 두 앱이 같은 작은 파일(%APPDATA%\DeckNow-ReNow\theme-sync.json)을 본다.
    ///  - 어느 쪽에서 켜면 두 앱 모두 켜지고, 켠 쪽의 테마가 다른 쪽으로 간다.
    ///  - 켜져 있는 동안 한쪽에서 테마(또는 'Windows 밝은/어두운 모드 따라가기')를 바꾸면 다른 쪽도 바로 바뀐다.
    ///  - 꺼져 있던 앱은 다음에 켤 때 맞춘다. --profile 은 프로필마다 따로.
    /// </summary>
    static class ThemeSync
    {
        public const string Me = "Rewynd";
        public sealed class State { public bool On; public string Theme = ""; public bool Follow; public string From = ""; }

        public static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DeckNow-ReNow", "theme-sync" + Program.Profile + ".json");

        public static State Read()
        {
            try
            {
                if (!File.Exists(FilePath)) return new State();
                string j = "";
                for (int i = 0; i < 5; i++) { try { j = File.ReadAllText(FilePath, Encoding.UTF8); break; } catch (IOException) { Thread.Sleep(60); } }
                return new State
                {
                    On = Regex.IsMatch(j, @"""on""\s*:\s*true"),
                    Follow = Regex.IsMatch(j, @"""follow""\s*:\s*true"),
                    Theme = Str(j, "theme"),
                    From = Str(j, "from"),
                };
            }
            catch { return new State(); }
        }

        static string Str(string j, string key)
        {
            var m = Regex.Match(j, "\"" + key + "\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
            return m.Success ? Regex.Unescape(m.Groups[1].Value) : "";
        }

        static string Esc(string s) => (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"");

        public static void Write(bool on, string theme, bool follow)
        {
            try
            {
                string path = FilePath;
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                string json = "{\n  \"on\": " + (on ? "true" : "false") + ",\n  \"theme\": \"" + Esc(theme) + "\",\n  \"follow\": " + (follow ? "true" : "false") +
                              ",\n  \"from\": \"" + Me + "\",\n  \"time\": \"" + DateTime.Now.ToString("s") + "\"\n}\n";
                string tmp = path + ".tmp";
                File.WriteAllText(tmp, json, new UTF8Encoding(false));
                if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
            }
            catch { }
        }

        /// <summary>이 앱에서 테마를 바꿨을 때: 맞추기가 켜져 있으면 다른 앱에 알림</summary>
        public static void Push(string theme, bool follow)
        {
            var s = Read();
            if (s.On && (s.Theme != theme || s.Follow != follow)) Write(true, theme, follow);
        }

        static FileSystemWatcher _w;
        static System.Threading.Timer _debounce;

        /// <summary>다른 앱이 바꾼 것을 받는다 (스레드 풀에서 부름 → 받는 쪽이 UI 스레드로 넘길 것)</summary>
        public static void Watch(Action<State> changed)
        {
            try
            {
                string dir = Path.GetDirectoryName(FilePath);
                Directory.CreateDirectory(dir);
                _debounce = new System.Threading.Timer(_ =>
                {
                    var s = Read();
                    if (s.From != Me) changed(s);
                }, null, Timeout.Infinite, Timeout.Infinite);
                _w = new FileSystemWatcher(dir, Path.GetFileName(FilePath))
                {
                    NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.CreationTime,
                };
                FileSystemEventHandler h = (s, e) => _debounce.Change(250, Timeout.Infinite);
                _w.Changed += h; _w.Created += h;
                _w.Renamed += (s, e) => _debounce.Change(250, Timeout.Infinite);
                _w.EnableRaisingEvents = true;
            }
            catch { }
        }
    }
}
