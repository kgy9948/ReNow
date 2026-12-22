using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;

namespace ReplayLite
{
    /// <summary>
    /// 영상 시간축 ↔ 이 PC 의 시계(QPC) 연결.
    /// 오디오 파이프는 FFmpeg 가 연결한 순간부터 샘플을 세지만, 영상(gfxcapture)은 필터 그래프가 준비된 뒤의 첫 프레임이 0초다.
    /// 그 사이(측정: 0.24 ~ 0.46초, 게임 중엔 더 김)만큼 소리가 영상보다 늦게 들렸다.
    /// → 영상 바로 뒤에 metadata=print 필터를 넣어 프레임마다 "pts_time" 을 이 파이프로 받고,
    ///    (받은 시각 − pts_time) 의 최솟값 = 영상 0초의 QPC 시각(Origin). 오디오는 이 시각 기준으로 샘플 위치를 맞춘다.
    /// FFmpeg 는 필터를 두 번 초기화하며 파일을 두 번 연다 → 연결을 여러 번 받는다.
    /// </summary>
    public sealed class VideoClock : IDisposable
    {
        /// <summary>FFmpeg 가 metadata 필터를 열지 못한 적이 있으면 이후엔 쓰지 않는다 (옛 FFmpeg 등)</summary>
        public static bool Disabled;

        readonly string _name;
        volatile bool _stop;
        NamedPipeServerStream _waiting;
        readonly object _gate = new object();
        double _origin = double.NaN;
        long _frames;
        double _lastLog;

        public VideoClock(string name) { _name = name; }

        public static double Now => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

        /// <summary>영상 0초의 QPC 시각(초). 아직 첫 프레임 전이면 NaN</summary>
        public double Origin { get { lock (_gate) return _origin; } }

        /// <summary>영상 체인 gfxcapture 바로 뒤에 붙일 필터 (앞에 쉼표 포함)</summary>
        public string Filter
        {
            get
            {
                // 필터 그래프 → 필터 옵션, 두 번 풀리므로 \ 하나를 \\\\ 로
                string path = (@"\\.\pipe\" + _name).Replace(@"\", @"\\\\");
                return ",metadata=mode=add:key=renow:value=1,metadata=mode=print:direct=1:file=" + path;
            }
        }

        /// <summary>영상 0초를 직접 정함 (레이아웃 녹화: 합성기가 첫 프레임을 보낸 시각)</summary>
        public void SetOrigin(double t) { lock (_gate) _origin = t; }

        public void Start()
        {
            Listen();
        }

        void Listen()
        {
            if (_stop) return;
            NamedPipeServerStream p;
            try
            {
                p = new NamedPipeServerStream(_name, PipeDirection.In, NamedPipeServerStream.MaxAllowedServerInstances,
                                              PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 1 << 16, 1 << 16);
            }
            catch (Exception ex) { Log.Write("영상 시계 파이프 실패: " + ex.Message); return; }
            lock (_gate) _waiting = p;
            try
            {
                p.BeginWaitForConnection(ar =>
                {
                    try { p.EndWaitForConnection(ar); }
                    catch { try { p.Dispose(); } catch { } return; }
                    Listen();   // 다음 연결 대기 (FFmpeg 가 다시 열 수 있게)
                    var t = new Thread(() => ReadLoop(p)) { IsBackground = true, Name = "VideoClock", Priority = ThreadPriority.AboveNormal };
                    t.Start();
                }, null);
            }
            catch { try { p.Dispose(); } catch { } }
        }

        void ReadLoop(NamedPipeServerStream p)
        {
            var buf = new byte[8192];
            var line = new StringBuilder();
            try
            {
                int n;
                while (!_stop && (n = p.Read(buf, 0, buf.Length)) > 0)
                {
                    double now = Now;
                    for (int i = 0; i < n; i++)
                    {
                        char c = (char)buf[i];
                        if (c == '\n') { Parse(line.ToString(), now); line.Clear(); }
                        else if (c != '\r' && line.Length < 512) line.Append(c);
                    }
                }
            }
            catch { }
            finally { try { p.Dispose(); } catch { } }
        }

        void Parse(string l, double now)
        {
            // "frame:0    pts:0       pts_time:0"
            if (!l.StartsWith("frame:", StringComparison.Ordinal)) return;
            int k = l.IndexOf("pts_time:", StringComparison.Ordinal);
            if (k < 0) return;
            string v = l.Substring(k + 9).Trim();
            int sp = v.IndexOf(' '); if (sp > 0) v = v.Substring(0, sp);
            if (!double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double pts)) return;
            double o = now - pts;
            lock (_gate)
            {
                bool first = double.IsNaN(_origin);
                if (first || o < _origin) _origin = o;   // 받은 시각 ≥ 실제 시각 → 최솟값이 가장 정확
                _frames++;
                if (first) Log.Write("영상 시계: 첫 프레임");
                if (now - _lastLog > 600) { _lastLog = now; if (!first) Log.Write($"영상 시계: 프레임 {_frames} · 지연 {(o - _origin) * 1000:0}ms"); }
            }
        }

        public void Dispose()
        {
            _stop = true;
            lock (_gate) { try { _waiting?.Dispose(); } catch { } _waiting = null; }
        }
    }
}
