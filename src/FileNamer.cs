using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace ReplayLite
{
    /// <summary>
    /// 파일명 생성 규칙.
    /// 사용 가능한 토큰:
    ///   {prefix} {suffix}       앞/뒤 수식어
    ///   {target}                캡처 대상 이름 (게임 exe 이름 / 창 제목 / Display1)
    ///   {date} {time}           2026-12-06 / 21-30-15
    ///   {datetime}              20261206_213015
    ///   {yyyy} {yy} {MM} {dd} {HH} {mm} {ss} {ms}
    ///   {count}                 저장 번호 (0001, 0002 …)
    ///   {length}                리플레이 길이(초)
    ///   {encoder}               사용한 인코더 (NVENC 등)
    /// </summary>
    public static class FileNamer
    {
        public const string TokenHelp =
            "{prefix} {suffix} {target} {date} {time} {datetime} {yyyy} {MM} {dd} {HH} {mm} {ss} {ms} {count} {length} {encoder}";

        public static string BuildName(string pattern, string prefix, string suffix, string target,
                                       DateTime now, int count, double lengthSec, string encoder)
        {
            if (string.IsNullOrWhiteSpace(pattern)) pattern = "{prefix}_{target}_{date}_{time}{suffix}";
            prefix = prefix ?? "";
            suffix = suffix ?? "";

            // 패턴에 {prefix}/{suffix} 가 없으면 앞/뒤에 자동으로 붙인다
            // (수식어가 글자/숫자로 끝나면 '_' 로 구분)
            if (pattern.IndexOf("{prefix}", StringComparison.OrdinalIgnoreCase) < 0 && prefix.Length > 0)
                pattern = "{prefix}" + (char.IsLetterOrDigit(prefix[prefix.Length - 1]) ? "_" : "") + pattern;
            if (pattern.IndexOf("{suffix}", StringComparison.OrdinalIgnoreCase) < 0 && suffix.Length > 0)
                pattern = pattern + (char.IsLetterOrDigit(suffix[0]) ? "_" : "") + "{suffix}";

            string result = Regex.Replace(pattern, @"\{(\w+)\}", m =>
            {
                switch (m.Groups[1].Value)
                {
                    case "prefix": return prefix;
                    case "suffix": return suffix;
                    case "target": return string.IsNullOrEmpty(target) ? "Replay" : target;
                    case "date": return now.ToString("yyyy-MM-dd");
                    case "time": return now.ToString("HH-mm-ss");
                    case "datetime": return now.ToString("yyyyMMdd_HHmmss");
                    case "yyyy": return now.ToString("yyyy");
                    case "yy": return now.ToString("yy");
                    case "MM": return now.ToString("MM");
                    case "dd": return now.ToString("dd");
                    case "HH": return now.ToString("HH");
                    case "mm": return now.ToString("mm");
                    case "ss": return now.ToString("ss");
                    case "ms": return now.ToString("fff");
                    case "count": return count.ToString("0000");
                    case "length": return ((int)Math.Round(lengthSec)).ToString() + "s";
                    case "encoder": return encoder ?? "";
                    default: return m.Value;
                }
            });

            result = Sanitize(result);
            // 수식어가 비었을 때 생기는 "__", 앞뒤 "_" 정리
            result = Regex.Replace(result, @"_{2,}", "_");
            result = result.Trim(' ', '_', '-', '.');
            if (result.Length == 0) result = "Replay_" + now.ToString("yyyyMMdd_HHmmss");
            if (result.Length > 150) result = result.Substring(0, 150).TrimEnd();
            return result;
        }

        /// <summary>
        /// 패턴에 '/' 또는 '\' 가 있으면 앞부분은 하위 폴더로 사용. 반환값은 확장자 없는 상대 경로.
        /// 예) "{date}/{prefix}_{time}" → "2026-12-06\Replay_21-30-15"
        /// </summary>
        public static string BuildRelativePath(string pattern, string prefix, string suffix, string target,
                                               DateTime now, int count, double lengthSec, string encoder)
        {
            var parts = (pattern ?? "").Replace('\\', '/').Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return BuildName(pattern, prefix, suffix, target, now, count, lengthSec, encoder);
            var sb = new StringBuilder();
            for (int i = 0; i < parts.Length - 1; i++)
            {
                string d = BuildName(parts[i], "", "", target, now, count, lengthSec, encoder);
                if (d.Length > 0 && d != "." && d != "..") sb.Append(d).Append(Path.DirectorySeparatorChar);
            }
            sb.Append(BuildName(parts[parts.Length - 1], prefix, suffix, target, now, count, lengthSec, encoder));
            return sb.ToString();
        }

        public static string Sanitize(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var invalid = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder(s.Length);
            foreach (char ch in s)
            {
                if (Array.IndexOf(invalid, ch) >= 0 || ch == '\\' || ch == '/' || ch == ':' || ch == '*' ||
                    ch == '?' || ch == '"' || ch == '<' || ch == '>' || ch == '|' || char.IsControl(ch))
                    sb.Append('_');
                else sb.Append(ch);
            }
            string r = sb.ToString().Trim();
            string upper = r.ToUpperInvariant();
            string[] reserved = { "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "LPT1", "LPT2", "LPT3" };
            if (Array.IndexOf(reserved, upper) >= 0) r = "_" + r;
            return r;
        }

        /// <summary>같은 이름이 있으면 " (2)", " (3)" … 를 붙인다. 돌려준 이름은 파일이 생길 때까지 맡아 둔다:
        /// 같은 순간에 두 번 저장하면 둘 다 같은 이름을 받아 서로의 파일을 망가뜨렸다</summary>
        public static string MakeUnique(string dir, string name, string ext)
        {
            lock (Taken)
            {
                int now = Environment.TickCount;
                foreach (var k in new List<string>(Taken.Keys)) if (unchecked(now - Taken[k]) > 30 * 60000) Taken.Remove(k);
                string path = Path.Combine(dir, name + "." + ext);
                for (int i = 2; File.Exists(path) || Taken.ContainsKey(path); i++)
                    path = Path.Combine(dir, name + " (" + i + ")." + ext);
                Taken[path] = now;
                return path;
            }
        }
        static readonly Dictionary<string, int> Taken = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        /// <summary>맡아 둔 이름을 놓는다 (다 썼거나 만들지 않게 됐을 때)</summary>
        public static void Release(string path) { if (path != null) lock (Taken) Taken.Remove(path); }
    }
}
