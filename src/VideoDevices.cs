using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;

namespace ReplayLite
{
    /// <summary>
    /// 캡처보드 · 웹캠 (DirectShow 영상 장치). 이름은 FFmpeg 로 읽는다 (-list_devices) — 장치를 여는 것도 FFmpeg 라 이름이 정확히 맞는다.
    /// </summary>
    public static class VideoDevices
    {
        public static readonly string[] Sizes = { "", "1280x720", "1920x1080", "2560x1440", "3840x2160" };
        public static readonly int[] Rates = { 0, 30, 60, 120 };

        /// <summary>영상 장치 이름 목록 (없거나 FFmpeg 가 없으면 빈 목록)</summary>
        public static List<string> List(string ffmpeg)
        {
            var list = new List<string>();
            if (string.IsNullOrEmpty(ffmpeg) || !File.Exists(ffmpeg)) return list;
            try
            {
                var psi = new ProcessStartInfo(ffmpeg, "-hide_banner -list_devices true -f dshow -i dummy")
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, StandardErrorEncoding = Encoding.UTF8 };
                using (var p = Process.Start(psi))
                {
                    string err = p.StandardError.ReadToEnd();
                    p.WaitForExit(8000);
                    foreach (var raw in err.Split('\n'))
                    {
                        string l = raw.Trim();
                        // [in#0 @ …] "USB3.0 Capture" (video)
                        if (!l.EndsWith("(video)", StringComparison.Ordinal)) continue;
                        int a = l.IndexOf('"'), b = a >= 0 ? l.IndexOf('"', a + 1) : -1;
                        if (b > a + 1) { string n = l.Substring(a + 1, b - a - 1); if (!list.Contains(n)) list.Add(n); }
                    }
                }
            }
            catch (Exception ex) { Log.Write("영상 장치 목록 실패: " + ex.Message); }
            return list;
        }

        /// <summary>FFmpeg 입력 인자 (-f dshow … -i video="이름")</summary>
        public static string InputArgs(AppSettings s) => InputArgs(s.VideoDevice, s.VideoDeviceSize, s.VideoDeviceFps);
        public static string InputArgs(string device, string size, int fps)
        {
            var a = new StringBuilder("-f dshow -rtbufsize 512M -thread_queue_size 1024 ");
            if (!string.IsNullOrEmpty(size)) a.Append("-video_size ").Append(size).Append(' ');
            if (fps > 0) a.Append("-framerate ").Append(fps).Append(' ');
            a.Append("-i video=\"").Append((device ?? "").Replace("\"", "")).Append("\" ");
            return a.ToString();
        }

        /// <summary>고른 해상도 (자동이면 1920×1080 으로 보고 비트레이트를 계산)</summary>
        public static void Size(AppSettings s, out int w, out int h)
        {
            w = 1920; h = 1080;
            var p = (s.VideoDeviceSize ?? "").Split('x');
            if (p.Length == 2 && int.TryParse(p[0], out int x) && int.TryParse(p[1], out int y) && x > 0 && y > 0) { w = x; h = y; }
        }
    }

    /// <summary>
    /// 녹화 화면 미리 보기: FFmpeg 가 같은 캡처에서 갈라 낸 작은 JPEG(초당 5장)를 이 파이프로 보낸다.
    /// 화면을 따로 한 번 더 캡처하지 않는다. 받는 쪽은 늘 바로 읽어 버린다 (멈추면 FFmpeg 가 기다리며 녹화가 끊기므로).
    /// </summary>
    public sealed class PreviewPipe : IDisposable
    {
        /// <summary>가장 최근 JPEG (없으면 null) · 바뀔 때마다 늘어나는 번호</summary>
        public static volatile byte[] Latest;
        public static long Seq;

        readonly string _name;
        volatile bool _stop;
        NamedPipeServerStream _pipe;

        readonly Action<byte[]> _sink;

        /// <param name="sink">받을 곳 (없으면 홈 화면 미리 보기 = Latest)</param>
        public PreviewPipe(string name, Action<byte[]> sink = null) { _name = name; _sink = sink; }
        public string Path => @"\\.\pipe\" + _name;

        /// <summary>FFmpeg 를 띄우기 전에: 파이프를 먼저 열어 둬야 FFmpeg 가 출력 파일을 열 수 있다</summary>
        public void Start()
        {
            try { _pipe = new NamedPipeServerStream(_name, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.None, 1 << 16, 1 << 16); }
            catch (Exception ex) { Log.Write("미리 보기 파이프 실패: " + ex.Message); return; }
            new Thread(Loop) { IsBackground = true, Name = "Preview" }.Start();
        }

        void Loop()
        {
            var p = _pipe;
            try
            {
                p.WaitForConnection();
                var buf = new byte[1 << 16];
                var acc = new MemoryStream();
                int n, scanFrom = 0, start = -1;
                while (!_stop && (n = p.Read(buf, 0, buf.Length)) > 0)
                {
                    acc.Write(buf, 0, n);
                    byte[] a = acc.GetBuffer(); int len = (int)acc.Length, lastEnd = -1;
                    for (int i = Math.Max(0, scanFrom - 1); i + 1 < len; i++)
                    {
                        if (a[i] != 0xFF) continue;
                        if (a[i + 1] == 0xD8 && start < 0) start = i;
                        else if (a[i + 1] == 0xD9 && start >= 0)
                        {
                            var jpg = new byte[i + 2 - start];
                            Buffer.BlockCopy(a, start, jpg, 0, jpg.Length);
                            if (_sink != null) _sink(jpg); else { Latest = jpg; Interlocked.Increment(ref Seq); }
                            start = -1; lastEnd = i + 2;
                        }
                    }
                    if (lastEnd > 0)
                    {
                        var rest = new MemoryStream();
                        rest.Write(a, lastEnd, len - lastEnd);
                        acc = rest; scanFrom = 0;
                        if (start >= 0) start -= lastEnd;
                    }
                    else scanFrom = len;
                    if (acc.Length > 8 << 20) { acc = new MemoryStream(); start = -1; scanFrom = 0; }
                }
            }
            catch { }
            finally { try { p.Dispose(); } catch { } }
        }

        public void Dispose()
        {
            _stop = true;
            try { using (var c = new NamedPipeClientStream(".", _name, PipeDirection.Out)) c.Connect(50); } catch { }   // WaitForConnection 깨우기
            try { _pipe?.Dispose(); } catch { }
            if (_sink == null) Latest = null;
        }
    }
}
