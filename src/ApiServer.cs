using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

namespace ReplayLite
{
    /// <summary>
    /// 로컬 HTTP API (http://localhost:48200, 이 PC 안에서만 접속 가능).
    /// DeckNow 호스트가 이 API 를 통해 태블릿 앱에 상태/저장/클립 목록·재생을 중계한다.
    /// 인증: X-Api-Key 헤더 또는 ?key= (키는 %APPDATA%\ReNow\api.json 에 기록)
    /// </summary>
    public sealed class ApiServer : IDisposable
    {
        /// <summary>실행 파일 버전 = 설치 프로그램 · GitHub 릴리스 태그와 같은 번호 (ReplayLite.csproj 의 Version)</summary>
        public static string Version => UpdateCheck.CurrentText;
        readonly TrayApp _app;
        HttpListener _http;
        public bool Running => _http != null && _http.IsListening;
        public string Error { get; private set; } = "";
        public int Port { get; private set; }

        public ApiServer(TrayApp app) { _app = app; }

        public static string ApiFilePath => Path.Combine(Brand.PortableDir != null ? Brand.UserDir(Environment.SpecialFolder.ApplicationData) : AppSettings.AppDataDir, "api.json");   // DeckNow 가 찾는 자리

        public static string NewKey()
        {
            var b = new byte[24];
            using (var r = RandomNumberGenerator.Create()) r.GetBytes(b);
            return Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }

        public void Restart()
        {
            Stop();
            var s = _app.Settings;
            if (!s.ApiEnabled) { TryDeleteApiFile(); return; }
            if (string.IsNullOrEmpty(s.ApiKey)) { s.ApiKey = NewKey(); s.Save(); }
            Port = s.ApiPort;
            try
            {
                _http = new HttpListener();
                _http.Prefixes.Add($"http://localhost:{Port}/");
                _http.Start();
                try { _http.Prefixes.Add($"http://127.0.0.1:{Port}/"); } catch { }
                _http.BeginGetContext(OnContext, _http);
                File.WriteAllText(ApiFilePath, MiniJson.Write(MiniJson.O("port", Port, "key", s.ApiKey, "pid", System.Diagnostics.Process.GetCurrentProcess().Id, "version", Version)), Encoding.UTF8);
                OldApiFile(s);
                Error = "";
                Log.Write("API 시작: http://localhost:" + Port);
            }
            catch (Exception ex)
            {
                Error = ex.Message;
                Log.Write("API 시작 실패: " + ex.Message);
                try { _http?.Close(); } catch { }
                _http = null;
            }
        }

        static void TryDeleteApiFile() { foreach (var f in new[] { ApiFilePath, OldApiPath }) try { if (File.Exists(f)) File.Delete(f); } catch { } }
        /// <summary>아직 새 이름을 모르는 버전의 TapDeck(DeckNow) · GripOn(ControlNow) 이 읽는 옛 자리. 옛 설정 폴더 정리(30초)가 끝난 뒤에 씀</summary>
        static string OldApiPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Brand.Was + Program.Profile, "api.json");
        void OldApiFile(AppSettings s)
        {
            int port = Port; string key = s.ApiKey; var mine = _http;
            System.Threading.Tasks.Task.Delay(45000).ContinueWith(_ =>
            {
                try
                {
                    if (!ReferenceEquals(mine, _http) || string.Equals(OldApiPath, ApiFilePath, StringComparison.OrdinalIgnoreCase)) return;
                    if (File.Exists(Path.Combine(Path.GetDirectoryName(ApiFilePath), ".takeover"))) return;   // 옛 설정 폴더를 아직 정리하지 못함: 건드리지 않음 (다음에 켤 때)
                    Directory.CreateDirectory(Path.GetDirectoryName(OldApiPath));
                    File.WriteAllText(OldApiPath, MiniJson.Write(MiniJson.O("port", port, "key", key, "pid", System.Diagnostics.Process.GetCurrentProcess().Id, "version", Version)), Encoding.UTF8);
                }
                catch { }
            });
        }

        public void Stop()
        {
            try { _http?.Close(); } catch { }
            _http = null;
        }

        public void Dispose() { Stop(); TryDeleteApiFile(); }

        void OnContext(IAsyncResult ar)
        {
            var l = (HttpListener)ar.AsyncState;
            HttpListenerContext ctx;
            try { ctx = l.EndGetContext(ar); } catch { return; }
            try { l.BeginGetContext(OnContext, l); } catch { }
            Task.Run(() => Handle(ctx));
        }

        async Task Handle(HttpListenerContext ctx)
        {
            var req = ctx.Request;
            var res = ctx.Response;
            try
            {
                string key = req.Headers["X-Api-Key"] ?? req.QueryString["key"];
                if (key != _app.Settings.ApiKey) { await Json(res, 401, MiniJson.O("error", "unauthorized")); return; }

                string path = req.Url.AbsolutePath.TrimEnd('/');
                string m = req.HttpMethod;
                var s = _app.Settings;

                if (path == "/api/status" && m == "GET") { await Json(res, 200, _app.StatusObject()); return; }

                if (path == "/api/save" && m == "POST")
                {
                    int.TryParse(req.QueryString["seconds"], out int sec);
                    var r = await _app.SaveFromApi(sec, req.QueryString["tag"]);
                    await Json(res, r.Ok ? 200 : 409, MiniJson.O("ok", r.Ok, "path", r.Path, "id", r.Ok ? ClipLibrary.MakeId(ReplayEngine.ClipRoot(s), r.Path) : null,
                                                                   "seconds", r.Seconds, "message", r.Message));
                    return;
                }

                // 외부 이벤트: 모드 · 스크립트가 자동 클립을 요청 { "game": "...", "event": "...", "name": "..." } (이 PC 안에서만 · 길이 · 글자 · 횟수 제한)
                if (path == "/api/event" && m == "POST")
                {
                    if (req.RemoteEndPoint == null || !IPAddress.IsLoopback(req.RemoteEndPoint.Address)) { await Json(res, 403, MiniJson.O("error", "local only")); return; }
                    var (code, msg) = _app.Events.FromApi(ReadLimited(req, ExternalEvents.MaxBody));
                    await Json(res, code, code == 200 ? MiniJson.O("ok", true) : MiniJson.O("ok", false, "error", msg));
                    return;
                }

                // 스크린샷: 버퍼의 마지막 장면 (버퍼가 꺼져 있으면 화면)
                if (path == "/api/screenshot" && m == "POST")
                {
                    var r = await _app.ScreenshotFromApi();
                    await Json(res, r.Ok ? 200 : 409, MiniJson.O("ok", r.Ok, "path", r.Path, "message", r.Message));
                    return;
                }

                // 녹음 믹서: GET = 채널 목록(음량·음소거·소리 크기), POST ?id=desktop|mic|app:이름&volume=0~200&mute=0|1
                if (path == "/api/mixer")
                {
                    if (m == "POST")
                    {
                        int? vol = int.TryParse(req.QueryString["volume"], out int vv) ? vv : (int?)null;
                        string mu = req.QueryString["mute"];
                        bool? mute = mu == "1" || mu == "true" ? true : mu == "0" || mu == "false" ? false : (bool?)null;
                        if (mu == "toggle") mute = !RecMixer.Channels().Where(c => (string)c["id"] == req.QueryString["id"]).Select(c => (bool)c["muted"]).FirstOrDefault();
                        try { RecMixer.Set(req.QueryString["id"], vol, mute); }
                        catch (ArgumentException ex) { await Json(res, 400, MiniJson.O("error", ex.Message)); return; }
                    }
                    await Json(res, 200, RecMixer.StatusObject());
                    return;
                }

                // 녹화: POST ?action=start|stop|toggle|pause|resume|pausetoggle
                if (path == "/api/record" && m == "POST")
                {
                    var r = await _app.RecordFromApi(req.QueryString["action"] ?? "toggle");
                    await Json(res, r.Ok ? 200 : 409, MiniJson.O("ok", r.Ok, "path", r.Path, "seconds", r.Seconds, "message", r.Message,
                                                                   "recording", _app.Rec.State.ToString().ToLowerInvariant()));
                    return;
                }

                if (path == "/api/buffer" && m == "POST")
                {
                    _app.BufferFromApi(req.QueryString["action"] ?? "toggle");
                    await Json(res, 200, _app.StatusObject());
                    return;
                }

                if (path == "/api/settings")
                {
                    if (m == "POST")
                    {
                        string body;
                        using (var sr = new StreamReader(req.InputStream, Encoding.UTF8)) body = sr.ReadToEnd();
                        _app.QuickSettingsFromApi(MiniJson.Obj(MiniJson.Parse(body)));
                    }
                    await Json(res, 200, _app.QuickSettingsObject());
                    return;
                }

                if (path == "/api/clips" && m == "GET")
                {
                    int.TryParse(req.QueryString["limit"], out int limit);
                    var clips = ClipLibrary.Scan(s, limit > 0 ? limit : 100);
                    await Json(res, 200, clips.Select(c => (object)ClipObject(c)).ToList());
                    return;
                }

                if (path.StartsWith("/api/clips/"))
                {
                    var parts = path.Substring("/api/clips/".Length).Split('/');
                    string file = ClipLibrary.PathFromId(s, parts[0]);
                    if (file == null) { await Json(res, 404, MiniJson.O("error", "not found")); return; }
                    string op = parts.Length > 1 ? parts[1] : "";
                    var clip = new ClipInfo { Path = file, Name = Path.GetFileName(file) };

                    if (op == "" && m == "DELETE")
                    {
                        ClipLibrary.Recycle(file);
                        await Json(res, 200, MiniJson.O("ok", true));
                        return;
                    }
                    if (op == "thumb" && m == "GET")
                    {
                        string jpg = ClipLibrary.Thumbnail(s, clip);
                        if (jpg == null) { await Json(res, 404, MiniJson.O("error", "no thumbnail")); return; }
                        await SendFile(req, res, jpg, "image/jpeg");
                        return;
                    }
                    if (op == "file" && (m == "GET" || m == "HEAD"))
                    {
                        string ext = Path.GetExtension(file).ToLowerInvariant();
                        string mime = ext == ".mp4" ? "video/mp4" : ext == ".mkv" ? "video/x-matroska" : ext == ".mov" ? "video/quicktime" : "video/mp2t";
                        await SendFile(req, res, file, mime);
                        return;
                    }
                    if (op == "trim" && m == "POST")
                    {
                        double st = ParseD(req.QueryString["start"]), en = ParseD(req.QueryString["end"]);
                        string outp = await ClipLibrary.Trim(s, file, st, en, req.QueryString["precise"] == "1");
                        await Json(res, 200, MiniJson.O("ok", true, "id", ClipLibrary.MakeId(ReplayEngine.ClipRoot(s), outp), "name", Path.GetFileName(outp)));
                        return;
                    }
                    if (op == "compress" && m == "POST")
                    {
                        int.TryParse(req.QueryString["mb"], out int mb);
                        string outp = await ClipLibrary.Compress(s, file, mb > 0 ? mb : s.ShareTargetMB);
                        await Json(res, 200, MiniJson.O("ok", true, "id", ClipLibrary.MakeId(ReplayEngine.ClipRoot(s), outp), "name", Path.GetFileName(outp)));
                        return;
                    }
                    if (op == "share" && m == "POST")
                    {
                        string msg = await Share.ToDiscord(s, file, null);
                        await Json(res, 200, MiniJson.O("ok", true, "message", msg));
                        return;
                    }
                }

                await Json(res, 404, MiniJson.O("error", "unknown endpoint"));
            }
            catch (Exception ex)
            {
                Log.Write("API 오류: " + ex.Message);
                try { await Json(res, 500, MiniJson.O("error", ex.Message)); } catch { }
            }
        }

        /// <summary>본문을 max 바이트까지만 읽는다 (넘으면 한 글자 더 길게 돌려줘 거절되게)</summary>
        static string ReadLimited(HttpListenerRequest req, int max)
        {
            var b = new byte[max + 1]; int n = 0, r;
            while (n < b.Length && (r = req.InputStream.Read(b, n, b.Length - n)) > 0) n += r;
            return n > max ? new string('x', max + 1) : Encoding.UTF8.GetString(b, 0, n);
        }

        static double ParseD(string s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? d : 0;

        public static Dictionary<string, object> ClipObject(ClipInfo c) => MiniJson.O(
            "id", c.Id, "name", c.Name, "game", c.Game, "size", c.Size, "created", c.Created.ToString("yyyy-MM-ddTHH:mm:ss"),
            "duration", c.Duration, "tag", c.Tag);

        static async Task Json(HttpListenerResponse res, int code, object body)
        {
            byte[] b = Encoding.UTF8.GetBytes(MiniJson.Write(body));
            res.StatusCode = code;
            res.ContentType = "application/json; charset=utf-8";
            res.ContentLength64 = b.Length;
            await res.OutputStream.WriteAsync(b, 0, b.Length);
            res.Close();
        }

        /// <summary>Range 요청 지원 (영상 탐색/스트리밍 재생용)</summary>
        static async Task SendFile(HttpListenerRequest req, HttpListenerResponse res, string path, string mime)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, true))
            {
                long len = fs.Length, start = 0, end = len - 1;
                string range = req.Headers["Range"];
                res.Headers["Accept-Ranges"] = "bytes";
                res.ContentType = mime;
                if (!string.IsNullOrEmpty(range) && range.StartsWith("bytes="))
                {
                    var r = range.Substring(6).Split(',')[0].Split('-');
                    if (r[0].Length > 0) long.TryParse(r[0], out start);
                    if (r.Length > 1 && r[1].Length > 0) long.TryParse(r[1], out end);
                    else if (r[0].Length == 0 && r.Length > 1) { long.TryParse(r[1], out long suf); start = Math.Max(0, len - suf); end = len - 1; }
                    if (start >= len || end < start) { res.StatusCode = 416; res.Headers["Content-Range"] = "bytes */" + len; res.Close(); return; }
                    end = Math.Min(end, len - 1);
                    res.StatusCode = 206;
                    res.Headers["Content-Range"] = $"bytes {start}-{end}/{len}";
                }
                else res.StatusCode = 200;
                long count = end - start + 1;
                res.ContentLength64 = count;
                if (req.HttpMethod == "HEAD") { res.Close(); return; }
                fs.Position = start;
                var buf = new byte[1 << 16];
                try
                {
                    while (count > 0)
                    {
                        int n = await fs.ReadAsync(buf, 0, (int)Math.Min(buf.Length, count));
                        if (n <= 0) break;
                        await res.OutputStream.WriteAsync(buf, 0, n);
                        count -= n;
                    }
                }
                catch (HttpListenerException) { }   // 재생기가 탐색하며 연결을 끊음
                catch (IOException) { }
                try { res.Close(); } catch { }
            }
        }
    }
}
