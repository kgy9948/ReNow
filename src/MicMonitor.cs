using System;
using System.Linq;
using System.Threading;

namespace ReplayLite
{
    /// <summary>
    /// 실시간 마이크 보기: 지금 마이크 소리 크기와 실제로 듣고 있는 장치 이름.
    /// 녹화 중이면 녹화의 마이크 값을 그대로, 아니면(마이크 녹음 꺼짐 · 버퍼 정지) 화면이 보는 동안만 가볍게 미리 듣는다.
    /// </summary>
    public static class MicMonitor
    {
        static readonly object Gate = new object();
        static Thread _thread;
        static int _lastTouch;
        static volatile float _peak;
        static volatile int _peakAt;
        static volatile string _device = "";
        static volatile string _error = "";
        static string _wantId;

        /// <summary>화면이 마이크 값을 볼 때마다 부른다 (2초 동안 안 부르면 미리 듣기 멈춤)</summary>
        public static void Touch(AppSettings s)
        {
            _lastTouch = Environment.TickCount;
            if (Live() != null) return;
            lock (Gate)
            {
                _wantId = s.MicDeviceId ?? "";
                if (_thread != null) return;
                _thread = new Thread(Run) { IsBackground = true, Name = "MicMonitor" };
                _thread.SetApartmentState(ApartmentState.MTA);
                _thread.Start();
            }
        }

        static AudioPipeSource Live() => RecMixer.LiveSources().FirstOrDefault(a => a.Spec.IsMic);

        /// <summary>녹화가 이 마이크를 쓰는 중인가</summary>
        public static bool Recording => Live() != null;

        /// <summary>최근 소리 크기 0~1</summary>
        public static float Peak
        {
            get
            {
                var l = Live();
                if (l != null) return l.Peak;
                return Environment.TickCount - _peakAt < 400 ? _peak : 0f;
            }
        }

        /// <summary>듣고 있는 장치 이름 (모르면 "")</summary>
        public static string Device
        {
            get
            {
                var l = Live();
                if (l != null) return l.DeviceName;
                return _device;
            }
        }

        public static string Error => Live() != null ? "" : _error;

        /// <summary>DeckNow 의 가상 마이크(VB-CABLE)인가 — 사운드보드 · 음성 변조가 섞인 소리</summary>
        public static bool IsDeckNowCable(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            return name.IndexOf("DeckNow", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("TapDeck", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("VB-Audio Virtual Cable", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("CABLE Output", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static void Run()
        {
            WasapiClient c = null;
            string openId = null;
            try
            {
                while (Environment.TickCount - _lastTouch < 2000)
                {
                    if (Live() != null) { Thread.Sleep(200); Close(ref c); continue; }   // 녹화가 마이크를 열었으면 그 값을 씀
                    string want; lock (Gate) want = _wantId;
                    if (c != null && (want != openId || c.SourceChanged())) Close(ref c);
                    if (c == null)
                    {
                        try
                        {
                            c = new WasapiClient(new AudioSpec { Kind = AudioKind.Microphone, DeviceId = want, Label = "마이크 미리 듣기" }, quiet: true);
                            openId = want; _device = c.Name; _error = "";
                        }
                        catch (Exception ex) { _error = ex.Message; _device = ""; Thread.Sleep(1000); continue; }
                    }
                    try
                    {
                        c.Read((buf, frames, time) =>
                        {
                            float p = 0f;
                            for (int i = 0; i < frames * 2; i++) { float a = Math.Abs(buf[i]); if (a > p) p = a; }
                            int now = Environment.TickCount;
                            if (p >= _peak || now - _peakAt > 120) { _peak = p; _peakAt = now; }
                        });
                    }
                    catch (Exception ex) { _error = ex.Message; Close(ref c); }
                    Thread.Sleep(30);
                }
            }
            finally
            {
                Close(ref c);
                lock (Gate) _thread = null;
            }
        }

        static void Close(ref WasapiClient c)
        {
            try { c?.Dispose(); } catch { }
            c = null;
        }
    }
}
