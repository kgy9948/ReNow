using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

#pragma warning disable SYSLIB0014   // HttpWebRequest: .NET Framework(ReNow) 와 같은 코드로 쓰려고

namespace ReplayLite
{
    /// <summary>
    /// 업데이트 확인: 늘 GitHub 저장소(kgy9948/ReNow)의 최신 릴리스(releases/latest)와 비교한다.
    /// 지금 버전 = 실행 파일 버전(설치 프로그램 · 릴리스 태그와 같은 번호).
    /// </summary>
    public static class UpdateCheck
    {
        public const string Repo = "kgy9948/Rewynd";
        public const string RepoUrl = "https://github.com/" + Repo;
        public const string App = "Rewynd";

        public sealed class Release
        {
            public Version Ver; public string Tag = "", Url = RepoUrl + "/releases", Notes = "", SetupUrl, SetupName, PortableUrl, PortableName, Error;
            public bool Newer => Ver != null && Ver > Current;
        }

        /// <summary>지금 실행 중인 버전 (x.y.z)</summary>
        public static Version Current
        {
            get
            {
                var v = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0, 0);
                return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
            }
        }
        public static string CurrentText => Current.ToString(3);

        /// <summary>마지막으로 확인한 결과 (홈 화면 표시용)</summary>
        public static Release Last;
        public static event Action Checked;

        static Version ParseTag(string tag)
        {
            var m = Regex.Match(tag ?? "", @"(\d+)\.(\d+)(?:\.(\d+))?");
            if (!m.Success) return null;
            return new Version(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 0);
        }

        static string Str(string j, string key)
        {
            var m = Regex.Match(j, "\"" + key + "\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
            if (!m.Success) return "";
            try { return Regex.Unescape(m.Groups[1].Value); } catch { return m.Groups[1].Value; }
        }

        static HttpWebRequest Req(string url)
        {
            try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { }
            var r = (HttpWebRequest)WebRequest.Create(url);
            r.UserAgent = App + "/" + CurrentText;
            r.Accept = "application/vnd.github+json";
            r.Timeout = 15000; r.ReadWriteTimeout = 30000;
            r.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            return r;
        }

        /// <summary>kgy9948.github.io/releases.json 에서 이 앱의 최신 정식 릴리스 JSON 한 개 (없거나 3시간보다 오래되면 null)</summary>
        static string SiteRelease()
        {
            string all;
            using (var resp = (HttpWebResponse)Req("https://kgy9948.github.io/releases.json").GetResponse())
            using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) all = sr.ReadToEnd();
            var g = Regex.Match(all, "\"generated\"\\s*:\\s*(\\d+)");
            if (!g.Success || DateTimeOffset.UtcNow.ToUnixTimeSeconds() - long.Parse(g.Groups[1].Value) > 3 * 3600) return null;
            string name = Repo.Substring(Repo.IndexOf('/') + 1);
            var at = Regex.Match(all, "\"" + Regex.Escape(name) + "\"\\s*:\\s*\\[");
            if (!at.Success) return null;
            int i = at.Index + at.Length;
            while (i < all.Length)
            {
                while (i < all.Length && all[i] != '{' && all[i] != ']') i++;
                if (i >= all.Length || all[i] == ']') return null;
                int start = i, depth = 0; bool str = false;
                for (; i < all.Length; i++)
                {
                    char c = all[i];
                    if (str) { if (c == '\\') i++; else if (c == '"') str = false; continue; }
                    if (c == '"') str = true; else if (c == '{') depth++; else if (c == '}' && --depth == 0) { i++; break; }
                }
                string obj = all.Substring(start, i - start);
                if (!Regex.IsMatch(obj, "(?<!\\\\)\"prerelease\"\\s*:\\s*true")) return obj;
            }
            return null;
        }

        /// <summary>GitHub 의 최신 릴리스를 읽는다 (실패하면 Error 에 이유)</summary>
        public static Task<Release> Latest() => Task.Run(() =>
        {
            var r = new Release();
            try
            {
                // 사이트의 releases.json 을 먼저 (3시간 이내면 믿음): GitHub API 한도(시간당 60회)에 덜 걸림
                string j = null;
                try { j = SiteRelease(); } catch { }
                if (j == null)
                {
                    using (var resp = (HttpWebResponse)Req("https://api.github.com/repos/" + Repo + "/releases/latest").GetResponse())
                    using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) j = sr.ReadToEnd();
                }
                r.Tag = Str(j, "tag_name");
                r.Ver = ParseTag(r.Tag);
                string html = Str(j, "html_url"); if (html.Length > 0 && html.Contains("/releases/")) r.Url = html;
                r.Notes = Str(j, "body");
                foreach (Match m in Regex.Matches(j, "\"browser_download_url\"\\s*:\\s*\"([^\"]+)\""))
                {
                    string u = m.Groups[1].Value, name = Uri.UnescapeDataString(u.Substring(u.LastIndexOf('/') + 1));
                    if (name.StartsWith(App + "-", StringComparison.OrdinalIgnoreCase) && name.EndsWith("-Setup.exe", StringComparison.OrdinalIgnoreCase)) { r.SetupUrl = u; r.SetupName = name; }
                    else if (name.StartsWith(App + "-", StringComparison.OrdinalIgnoreCase) && name.EndsWith("-Portable.zip", StringComparison.OrdinalIgnoreCase)) { r.PortableUrl = u; r.PortableName = name; }
                }
                if (r.Ver == null) r.Error = "릴리스 태그에서 버전을 읽지 못했습니다: " + r.Tag;
            }
            catch (WebException ex) when (ex.Response is HttpWebResponse hr && hr.StatusCode == HttpStatusCode.NotFound)
            {
                r.Error = "아직 나온 버전이 없습니다";
            }
            catch (WebException ex) when (ex.Response is HttpWebResponse hr && (int)hr.StatusCode == 403)
            {
                r.Error = "지금은 확인할 수 없습니다. 잠시 뒤 다시 확인하세요";
            }
            catch (Exception ex) { r.Error = ex.Message; }
            Last = r;
            try { Checked?.Invoke(); } catch { }
            return r;
        });

        /// <summary>설치 파일(설치판) 또는 압축 파일(포터블판)을 %TEMP%\&lt;앱&gt;-update 에 받는다 (진행률 0~100)</summary>
        public static Task<string> Download(Release r, Action<int> progress, CancellationToken ct) => Task.Run(() =>
        {
            string url = UpdateApply.Portable ? r?.PortableUrl : r?.SetupUrl;
            if (url == null) throw new InvalidOperationException("이 버전의 설치 파일을 찾지 못했습니다");
            string dir = Path.Combine(Path.GetTempPath(), App + "-update");
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, UpdateApply.Portable ? r.PortableName : r.SetupName), part = path + ".part";
            var req = Req(url); req.Accept = "application/octet-stream";
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var src = resp.GetResponseStream())
            using (var dst = File.Create(part))
            {
                long total = resp.ContentLength, done = 0; int last = -1;
                var buf = new byte[81920]; int n;
                while ((n = src.Read(buf, 0, buf.Length)) > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    dst.Write(buf, 0, n); done += n;
                    if (total > 0) { int p = (int)(done * 100 / total); if (p != last) { last = p; progress?.Invoke(p); } }
                }
                if (total > 0 && done != total) throw new IOException("받은 크기가 맞지 않습니다 (" + done + " / " + total + ")");
            }
            if (File.Exists(path)) File.Delete(path);
            File.Move(part, path);
            return path;
        });

        /// <summary>하루에 한 번만 (설정이 켜져 있을 때) — 확인했으면 true</summary>
        public static bool Due(DateTime lastUtc) => (DateTime.UtcNow - lastUtc).TotalHours >= 20;
    }
}
