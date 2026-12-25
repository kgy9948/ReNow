using System;
using System.Collections.Specialized;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ReplayLite
{
    /// <summary>공유: 파일을 클립보드로 복사(디스코드·카톡에 바로 붙여넣기), 디스코드 웹훅 업로드</summary>
    public static class Share
    {
        /// <remarks>다른 프로그램이 클립보드를 잡고 있으면 던진다. (전에는 이 예외가 스레드 밖으로 나가 앱이 통째로 꺼지고 버퍼까지 사라졌다)</remarks>
        public static void CopyFileToClipboard(string path)
        {
            Exception err = null; bool done = false;
            var t = new Thread(() =>
            {
                try { SetClipboard(new StringCollection { path }); done = true; } catch (Exception ex) { err = ex; }
            }) { IsBackground = true };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            t.Join(3000);
            if (done) return;
            Log.Write("클립보드에 넣지 못함: " + (err?.Message ?? "시간 초과")); throw new IOException(I18n.T("다른 프로그램이 클립보드를 쓰고 있습니다. 잠시 뒤 다시 해 주세요."));
        }
        internal static Action<StringCollection> SetClipboard = Clipboard.SetFileDropList;

        /// <summary>디스코드 웹훅으로 업로드. 무료 서버 한도(10MB)를 넘으면 자동으로 압축한 사본을 보낸다.</summary>
        public static async Task<string> ToDiscord(AppSettings s, string path, IProgress<double> progress)
        {
            string hook = (s.DiscordWebhook ?? "").Trim();
            if (!hook.StartsWith("https://discord.com/api/webhooks/") && !hook.StartsWith("https://discordapp.com/api/webhooks/"))
                throw new InvalidOperationException("설정 › 연동에서 디스코드 웹훅 주소를 먼저 입력하세요");
            int limitMB = Math.Max(1, Math.Min(s.ShareTargetMB, 500));
            string send = path;
            if (new FileInfo(path).Length > limitMB * 1024L * 1024L)
                send = await ClipLibrary.Compress(s, path, Math.Max(1, limitMB - 1), progress);

            return await Task.Run(() =>
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                string boundary = "----Rewynd" + DateTime.Now.Ticks.ToString("x");
                var req = (HttpWebRequest)WebRequest.Create(hook);
                req.Method = "POST";
                req.ContentType = "multipart/form-data; boundary=" + boundary;
                req.UserAgent = "Rewynd/" + ApiServer.Version;
                req.Timeout = 300000;
                req.ReadWriteTimeout = 300000;
                req.AllowWriteStreamBuffering = false;
                string fname = Path.GetFileName(send);
                string payload = MiniJson.Write(MiniJson.O("content", "🎬 " + Path.GetFileNameWithoutExtension(fname)));
                var head = new StringBuilder();
                head.Append("--").Append(boundary).Append("\r\n")
                    .Append("Content-Disposition: form-data; name=\"payload_json\"\r\n")
                    .Append("Content-Type: application/json\r\n\r\n").Append(payload).Append("\r\n")
                    .Append("--").Append(boundary).Append("\r\n")
                    .Append("Content-Disposition: form-data; name=\"files[0]\"; filename=\"").Append(fname.Replace("\"", "")).Append("\"\r\n")
                    .Append("Content-Type: application/octet-stream\r\n\r\n");
                byte[] h = Encoding.UTF8.GetBytes(head.ToString());
                byte[] tail = Encoding.UTF8.GetBytes("\r\n--" + boundary + "--\r\n");
                long fileLen = new FileInfo(send).Length;
                req.ContentLength = h.Length + fileLen + tail.Length;
                using (var rs = req.GetRequestStream())
                {
                    rs.Write(h, 0, h.Length);
                    using (var fs = File.OpenRead(send))
                    {
                        var buf = new byte[1 << 16]; int n; long sent = 0;
                        while ((n = fs.Read(buf, 0, buf.Length)) > 0) { rs.Write(buf, 0, n); sent += n; progress?.Report((double)sent / fileLen); }
                    }
                    rs.Write(tail, 0, tail.Length);
                }
                try
                {
                    using (var resp = (HttpWebResponse)req.GetResponse())
                        return "디스코드에 업로드했습니다 (" + (fileLen / 1048576.0).ToString("0.0") + "MB)";
                }
                catch (WebException ex) when (ex.Response is HttpWebResponse r)
                {
                    string body = new StreamReader(r.GetResponseStream()).ReadToEnd();
                    throw new IOException("디스코드 업로드 실패 (" + (int)r.StatusCode + "): " + body);
                }
            });
        }
    }
}
