using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace ReplayLite
{
    /// <summary>
    /// 외부 이벤트 API (POST /api/event): 모드 · 스크립트가 { "game": "...", "event": "...", "name": "..." } 로 클립을 요청한다.
    /// 태그가 파일 이름에 들어가므로 글자 · 길이 · 횟수를 여기서 모두 거른다.
    /// </summary>
    public sealed class ExternalEvents
    {
        public const int MaxBody = 2048, MaxTag = 24, MaxName = 40, PerWindow = 10, WindowSec = 10;
        readonly Queue<DateTime> _hits = new Queue<DateTime>(); readonly object _gate = new object();

        /// <summary>파일 이름에 써도 되는 이벤트 이름 (글자 · 숫자 · '-' 만, 24자까지). 안 되면 null</summary>
        public static string SafeTag(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return null;
            s = s.Trim().Normalize(NormalizationForm.FormC);
            var sb = new StringBuilder();
            foreach (char c in s) { if (char.IsLetterOrDigit(c) && !char.IsSurrogate(c)) sb.Append(c); else if ((c == ' ' || c == '-' || c == '_') && sb.Length > 0 && sb[sb.Length - 1] != '-') sb.Append('-'); if (sb.Length >= MaxTag) break; }
            string r = sb.ToString().Trim('-');
            return r.Length == 0 ? null : r;
        }

        static bool Clean(string s, int max) => s == null || (s.Length <= max && !s.Any(c => char.IsControl(c) || char.IsSurrogate(c) || "\\/:*?\"<>|\u202A\u202B\u202D\u202E\u2066\u2067\u2068\u2069".IndexOf(c) >= 0));

        /// <returns>(HTTP 상태, 이유, 태그). 200 일 때만 태그가 있다</returns>
        public (int code, string msg, string tag) Accept(string body, DateTime now)
        {
            lock (_gate)
            {
                while (_hits.Count > 0 && (now - _hits.Peek()).TotalSeconds >= WindowSec) _hits.Dequeue();
                if (_hits.Count >= PerWindow) return (429, "too many events", null);
                _hits.Enqueue(now);   // 잘못된 요청도 센다
            }
            if (body == null || body.Length == 0) return (400, "empty body", null);
            if (body.Length > MaxBody) return (413, "body too large", null);
            Dictionary<string, object> j;
            try { j = MiniJson.Obj(MiniJson.Parse(body)); } catch (Exception) { return (400, "bad json", null); }
            if (j == null) return (400, "bad json", null);
            string ev = MiniJson.Str(j, "event"), game = MiniJson.Str(j, "game"), name = MiniJson.Str(j, "name");
            if (!Clean(ev, MaxTag) || !Clean(game, 60) || !Clean(name, MaxName)) return (400, "name too long or has characters that are not allowed", null);
            string tag = SafeTag(ev); if (tag == null) return (400, "event is required", null);
            tag = ClipTags.Canon(tag) ?? tag;
            string label = string.IsNullOrWhiteSpace(name) ? ev.Trim() : name.Trim();
            ClipTags.Label(tag, string.IsNullOrWhiteSpace(game) ? label : game.Trim() + " · " + label);
            return (200, "ok", tag);
        }
    }
}
