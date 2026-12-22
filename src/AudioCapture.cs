using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Threading;

namespace ReplayLite
{
    /// <summary>
    /// WASAPI 로 시스템 소리(루프백) 또는 마이크를 캡처해서
    /// 48kHz / 스테레오 / float32 로 맞춘 뒤 이름 있는 파이프(\\.\pipe\...)로 FFmpeg 에 넘긴다.
    /// - 아무 소리도 안 날 때(루프백은 데이터가 안 옴) 무음을 채워 넣어 영상과 싱크를 유지
    /// - 패킷마다 캡처 시각(QPC)을 보고 영상 시간축(VideoClock)의 제자리에 놓는다: 늦게 시작한 영상 · 장치 시계 오차 · 끊김을
    ///   무음 채우기 / 앞당겨 버리기로 맞춤 (이게 없으면 소리가 0.2~0.5초 이상 밀리거나, 오래 켜 두면 점점 어긋났다)
    /// - 기본 장치가 바뀌면(헤드셋 연결 등) 자동으로 새 장치로 전환
    /// 외부 라이브러리 없이 COM 인터롭만 사용.
    /// </summary>
    public sealed class AudioPipeSource : IDisposable
    {
        public const int OutRate = 48000;
        public const int OutChannels = 2;

        readonly AudioSpec _spec;
        readonly bool _loopback;
        readonly string _name;
        NamedPipeServerStream _pipe;
        Thread _thread;
        volatile bool _stop;

        public AudioPipeSource(string name, AudioSpec spec)
        {
            _name = name;
            _spec = spec;
            _loopback = spec.Kind != AudioKind.Microphone && spec.Kind != AudioKind.Input;
        }

        public AudioSpec Spec => _spec;
        /// <summary>편집용 게임 소리(Stem.Game)가 떼어 낸 통화 소리를 대신 써 넣는 곳. 이 소스 자신은 녹음하지 않는다</summary>
        public AudioPipeSource Fed;
        bool _isFed; volatile bool _connected;
        public void FeedTo(AudioPipeSource other) { Fed = other; other._isFed = true; }
        /// <summary>영상 시간축 (null 이면 FFmpeg 가 연결한 순간이 0초)</summary>
        public VideoClock Clock;
        /// <summary>지금 캡처 중인 장치 이름 (화면 표시용)</summary>
        public string DeviceName => _deviceName;
        volatile string _deviceName = "";

        public string FfmpegInput => @"\\.\pipe\" + _name;

        public void Start()
        {
            _pipe = new NamedPipeServerStream(_name, PipeDirection.Out, 1, PipeTransmissionMode.Byte,
                                              PipeOptions.Asynchronous, 0, 1 << 20);
            _thread = new Thread(Run) { IsBackground = true, Name = "Audio " + _name, Priority = ThreadPriority.AboveNormal };
            _thread.SetApartmentState(ApartmentState.MTA);
            _thread.Start();
        }

        public void Dispose()
        {
            _stop = true;
            try { _pipe?.Dispose(); } catch { }
            try { _thread?.Join(1000); } catch { }
        }

        void Run()
        {
            // 성능 프리셋: 게임이 CPU 를 다 써도 소리가 끊기지 않게 MMCSS(Pro Audio)에 올림
            IntPtr mm = ResourceLimits.UseMmcss ? SystemTuning.MmcssBegin() : IntPtr.Zero;
            try { RunCore(); } finally { SystemTuning.MmcssEnd(mm); }
        }

        void RunCore()
        {
            try
            {
                var ar = _pipe.BeginWaitForConnection(null, null);
                while (!ar.AsyncWaitHandle.WaitOne(200))
                    if (_stop) return;
                _pipe.EndWaitForConnection(ar);
            }
            catch { return; }

            WasapiClient client = null;
            var clock = Stopwatch.StartNew();
            _start = VideoClock.Now;
            _connected = true;
            if (_isFed) { while (!_stop) Thread.Sleep(100); return; }
            if (Fed != null) { RunSplit(); return; }
            long retryAt = 0, nextDeviceCheck = 2000;

            try
            {
                while (!_stop)
                {
                    long nowMs = clock.ElapsedMilliseconds;
                    if (client == null && nowMs >= retryAt)
                    {
                        try { client = new WasapiClient(_spec); _deviceName = client.Name; }
                        catch (Exception ex)
                        {
                            Log.Write(_spec.Label + " 장치 열기 실패: " + ex.Message);
                            retryAt = nowMs + 3000;
                        }
                    }

                    int got = 0;
                    if (client != null)
                    {
                        try { got = client.Read(WritePacket); }
                        catch (IOException) { throw; }
                        catch (Exception ex)
                        {
                            Log.Write("오디오 장치 재연결: " + ex.Message);
                            client.Dispose(); client = null; retryAt = nowMs + 500;
                        }
                        if (client != null && nowMs >= nextDeviceCheck)
                        {
                            nextDeviceCheck = nowMs + 2000;
                            if (client.SourceChanged()) { client.Dispose(); client = null; }
                        }
                    }

                    // 소리가 없는 구간(루프백은 데이터가 안 옴 · 장치 없음) → 무음으로 채워 시간축 유지
                    long deficit = Expected(VideoClock.Now) - _written;
                    if (got == 0 && deficit > OutRate * 30 / 1000)
                        WriteSilence(deficit - OutRate / 100); // 10ms 여유

                    Thread.Sleep(10);
                }
            }
            catch (IOException) { /* FFmpeg 종료 → 파이프 끊김 */ }
            catch (ObjectDisposedException) { }
            catch (Exception ex) { Log.Write("오디오 스레드 오류: " + ex); }
            finally { client?.Dispose(); }
        }

        static bool Alive(int pid) { try { using (var p = Process.GetProcessById(pid)) return !p.HasExited; } catch { return false; } }

        /// <summary>장치 소리와 통화 앱 소리를 같이 받아 게임 / 통화로 나눠 두 파이프에 쓴다 (VoiceSplitter)</summary>
        void RunSplit()
        {
            WasapiClient dev = null, call = null;
            var vs = new AudioSpec { Kind = AudioKind.ProcessInclude, AppExe = "통화 앱", Label = "편집용 통화 소리" };
            int pid = 0; vs.PidProvider = () => pid;
            var clock = Stopwatch.StartNew();
            long devRetry = 0, callCheck = 0, callFind = 0, lastDev = 0; bool idle = true;
            try
            {
                while (!Fed._connected && !_stop && clock.ElapsedMilliseconds < 10000) Thread.Sleep(10);
                var split = new VoiceSplitter((game, voice, n, t) =>
                {
                    WritePacket(game, n, t);
                    Fed.WritePacket(voice, n, t);
                });
                while (!_stop)
                {
                    long now = clock.ElapsedMilliseconds;
                    if (dev == null && now >= devRetry)
                    {
                        try { dev = new WasapiClient(_spec); _deviceName = dev.Name; }
                        catch (Exception ex) { Log.Write(_spec.Label + " 장치 열기 실패: " + ex.Message); devRetry = now + 3000; }
                    }
                    if (now >= callCheck)
                    {
                        callCheck = now + 1000;
                        if (dev != null && dev.SourceChanged()) { split.Drain(true); dev.Dispose(); dev = null; }
                        // 켜져 있으면 살아 있는지만 보고, 꺼져 있을 때만 3초마다 찾는다 (프로세스 목록을 훑는 일이 가볍지 않음)
                        int p = pid > 0 && Alive(pid) ? pid : now >= callFind ? AudioDevices.FindVoicePid(_spec.VoiceApps) : 0;
                        if (p == 0 && now >= callFind) callFind = now + 3000;
                        if (p != pid) { call?.Dispose(); call = null; split.VoiceLost(); }
                        pid = p;
                        if (call == null && pid > 0)
                            try { call = new WasapiClient(vs); } catch (Exception ex) { Log.Write("편집용 통화 소리 열기 실패: " + ex.Message); callCheck = now + 10000; }
                    }
                    // 통화 소리를 먼저 읽어 둬야 같은 때의 장치 소리와 맞춰 볼 수 있다
                    if (call != null) try { call.Read(split.Voice); } catch (Exception ex) when (!(ex is IOException)) { call.Dispose(); call = null; split.VoiceLost(); callCheck = now + 500; }
                    if (dev != null)
                    {
                        try { if (dev.Read(split.Device) > 0) { lastDev = now; idle = false; } }
                        catch (IOException) { throw; }
                        catch (Exception ex) { Log.Write("오디오 장치 재연결: " + ex.Message); split.Drain(true); dev.Dispose(); dev = null; devRetry = now + 500; }
                    }
                    if (!idle && now - lastDev > 60) { split.Drain(true); idle = true; }   // 아무 소리도 안 나는 구간
                    if (idle)
                    {
                        double t = VideoClock.Now;
                        long lack = Expected(t) - _written; if (lack > OutRate * 30 / 1000) WriteSilence(lack - OutRate / 100);
                        lack = Fed.Expected(t) - Fed._written; if (lack > OutRate * 30 / 1000) Fed.WriteSilence(lack - OutRate / 100);
                    }
                    Thread.Sleep(10);
                }
            }
            catch (IOException) { }
            catch (ObjectDisposedException) { }
            catch (Exception ex) { Log.Write("오디오 스레드 오류: " + ex); }
            finally { dev?.Dispose(); call?.Dispose(); }
        }

        /// <summary>최근 소리 크기 (0~1, 음량 적용 후) · 믹서 막대용</summary>
        public float Peak => Environment.TickCount - _peakAt < 400 ? _peak : 0f;
        float _peak; int _peakAt;

        // ── 시간축 맞추기 ──
        double _start;          // FFmpeg 가 연결한 시각 (영상 시계가 아직 없을 때의 0초)
        long _written;          // 지금까지 보낸 샘플(프레임) 수 = FFmpeg 쪽 오디오 시각 × 48000
        long _padded, _dropped; double _lastSyncLog;
        const int Tolerance = OutRate * 20 / 1000;   // 20ms 안쪽 어긋남은 그냥 둠 (떨림)

        double Origin()
        {
            double o = Clock?.Origin ?? double.NaN;
            return double.IsNaN(o) ? _start : o;
        }

        /// <summary>소리 싱크 보정(초): + 면 소리를 이만큼 앞당겨 놓는다 (설정 › 오디오)</summary>
        public static double AdvanceSec;
        long Expected(double t) => (long)((t - Origin() - AdvanceSec) * OutRate);

        byte[] _silence = new byte[OutRate / 10 * OutChannels * 4]; // 100ms
        void WriteSilence(long frames)
        {
            while (frames > 0)
            {
                int n = (int)Math.Min(frames, _silence.Length / (OutChannels * 4));
                _pipe.Write(_silence, 0, n * OutChannels * 4);
                frames -= n; _written += n;
            }
        }

        /// <summary>패킷 하나: time = 첫 샘플의 캡처 시각(QPC 초)</summary>
        void WritePacket(float[] stereo, int frames, double time)
        {
            float g = _spec.Gain;
            if (Math.Abs(g - 1f) > 0.001f)
                for (int i = 0; i < frames * OutChannels; i++) stereo[i] *= g;
            float p = 0f;
            for (int i = 0; i < frames * OutChannels; i++) { float a = Math.Abs(stereo[i]); if (a > p) p = a; }
            int tick = Environment.TickCount;
            if (p >= _peak || tick - _peakAt > 120) { _peak = p; _peakAt = tick; }

            // 이 패킷이 놓일 자리 vs 지금까지 보낸 양
            long diff = Expected(time) - _written;
            int skip = 0;
            if (diff > Tolerance) { WriteSilence(diff); _padded += diff; }                         // 늦음(끊김 · 장치 느림) → 무음
            else if (diff < -Tolerance) { skip = (int)Math.Min(frames, -diff); _dropped += skip; } // 앞섬(영상이 늦게 시작 · 장치 빠름) → 버림
            int send = frames - skip;
            if (send > 0)
            {
                int bytes = send * OutChannels * 4;
                if (_outBytes.Length < bytes) _outBytes = new byte[bytes];
                Buffer.BlockCopy(stereo, skip * OutChannels * 4, _outBytes, 0, bytes);
                _pipe.Write(_outBytes, 0, bytes);
                _written += send;
            }
            if ((_padded | _dropped) != 0 && time - _lastSyncLog > 60)
            {
                _lastSyncLog = time;
                Log.Write($"{_spec.Label} 싱크 맞춤: 무음 {_padded * 1000 / OutRate}ms · 버림 {_dropped * 1000 / OutRate}ms");
                _padded = _dropped = 0;
            }
        }

        byte[] _outBytes = new byte[0];
    }

    /// <summary>공유 모드 WASAPI 캡처 클라이언트 (폴링 방식)</summary>
    sealed class WasapiClient : IDisposable
    {
        IMMDeviceEnumerator _en;
        IMMDevice _dev;
        IAudioClient _ac;
        IAudioCaptureClient _cc;
        readonly string _id;
        readonly int _flow;
        readonly int _channels, _rate, _bits;
        readonly bool _float;

        float[] _stereo = new float[4096];
        float[] _resampled = new float[4096];
        double _pos;            // 리샘플러 위치
        float _prevL, _prevR;

        readonly AudioSpec _spec;
        readonly int _pid;
        readonly bool _fallback;
        bool _wantedMissing;     // 고른 장치가 없거나 꺼져 있어 기본 장치를 쓰는 중 → 다시 생기면 바꿈
        public string Name = "";

        readonly bool _quiet;
        public WasapiClient(AudioSpec spec, bool quiet = false)
        {
            _spec = spec;
            _quiet = quiet;
            bool loopback = spec.Kind != AudioKind.Microphone && spec.Kind != AudioKind.Input;
            _flow = loopback ? 0 : 1; // eRender / eCapture
            _en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
            const int AUDCLNT_STREAMFLAGS_LOOPBACK = 0x00020000;
            const int AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM = unchecked((int)0x80000000);
            const int AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY = 0x08000000;

            bool proc = spec.Kind == AudioKind.ProcessInclude || spec.Kind == AudioKind.ProcessExclude;
            if (proc) _pid = spec.ResolvePid();
            // '특정 앱 제외' 인데 그 앱이 꺼져 있으면 → 그냥 전체 시스템 소리
            if (spec.Kind == AudioKind.ProcessExclude && _pid <= 0) { proc = false; _fallback = true; }
            if (proc)
            {
                // ── 프로세스 루프백 (Windows 10 2004+): 특정 앱 소리만 / 특정 앱 제외 ──
                if (_pid <= 0) throw new InvalidOperationException("대상 앱이 실행 중이 아닙니다: " + spec.AppExe);
                _ac = ProcessLoopback.Activate(_pid, spec.Kind == AudioKind.ProcessInclude);
                _id = "pid:" + _pid;
                Name = spec.AppExe ?? "";
                _channels = 2; _rate = 48000; _bits = 32; _float = true;
                IntPtr wf = ProcessLoopback.MakeFloatFormat(48000, 2);
                try
                {
                    Check(_ac.Initialize(0, AUDCLNT_STREAMFLAGS_LOOPBACK | AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM | AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY,
                                         2_000_000, 0, wf, IntPtr.Zero));
                }
                finally { Marshal.FreeCoTaskMem(wf); }
            }
            else
            {
                if (!string.IsNullOrEmpty(spec.DeviceId) && !_fallback)
                {
                    // 고른 장치가 빠져 있거나(헤드셋 끔 · USB 뺌) 사용 안 함이면 GetDevice 는 성공해도 열리지 않는다 → 기본 장치로
                    if (_en.GetDevice(spec.DeviceId, out _dev) < 0 || _dev == null || !IsActive(_dev))
                    {
                        if (_dev != null) { try { Marshal.ReleaseComObject(_dev); } catch { } _dev = null; }
                        if (!quiet) Log.Write(spec.Label + ": 고른 장치가 연결돼 있지 않아 기본 장치를 사용합니다 (다시 연결되면 바꿈)");
                        _wantedMissing = true;
                        _dev = DefaultEndpoint(quiet);
                    }
                }
                else _dev = DefaultEndpoint(quiet);
                Check(_dev.GetId(out _id));
                Name = AudioDevices.FriendlyName(_dev) ?? "";
                Guid iid = typeof(IAudioClient).GUID;
                Check(_dev.Activate(ref iid, 23, IntPtr.Zero, out object o));
                _ac = (IAudioClient)o;

                Check(_ac.GetMixFormat(out IntPtr pwfx));
                try
                {
                    int tag = Marshal.ReadInt16(pwfx, 0) & 0xFFFF;
                    _channels = Marshal.ReadInt16(pwfx, 2);
                    _rate = Marshal.ReadInt32(pwfx, 4);
                    _bits = Marshal.ReadInt16(pwfx, 14);
                    if (tag == 0xFFFE) tag = Marshal.ReadInt16(pwfx, 24) & 0xFFFF; // SubFormat GUID 의 앞부분
                    _float = tag == 3;
                    if (!_float && tag != 1) throw new NotSupportedException("지원하지 않는 오디오 형식: " + tag);
                    Check(_ac.Initialize(0, loopback ? AUDCLNT_STREAMFLAGS_LOOPBACK : 0, 2_000_000, 0, pwfx, IntPtr.Zero));
                }
                finally { Marshal.FreeCoTaskMem(pwfx); }
            }

            Guid cid = typeof(IAudioCaptureClient).GUID;
            Check(_ac.GetService(ref cid, out object c));
            _cc = (IAudioCaptureClient)c;
            Check(_ac.Start());
            if (!quiet) Log.Write($"오디오 연결 ({spec.Label}): {Name} · {_rate}Hz {_channels}ch {_bits}bit {(_float ? "float" : "pcm")} [{_id}]");
        }

        static void Check(int hr) { if (hr < 0) Marshal.ThrowExceptionForHR(hr); }

        /// <summary>
        /// 'Windows 기본' 장치. 녹음(마이크)일 때 기본 장치가 DeckNow 가상 마이크(VB-CABLE)인데 DeckNow 의 마이크 모드가 꺼져 있으면
        /// 그 장치는 소리가 없다 (VB-CABLE 을 설치하면 Windows 가 기본 녹음 장치로 잡는 경우가 많음) → 실제 마이크를 대신 쓴다.
        /// 이 때문에 '가끔 마이크가 안 잡히고 영상에 마이크만 녹음이 안 되던' 문제가 있었다.
        /// </summary>
        IMMDevice DefaultEndpoint(bool quiet)
        {
            Check(_en.GetDefaultAudioEndpoint(_flow, 0, out IMMDevice d));
            if (_flow != 1 || !MicMonitor.IsDeckNowCable(AudioDevices.FriendlyName(d)) || DeckNowMicOn()) return d;
            IMMDevice pick = null;
            try
            {
                if (_en.GetDefaultAudioEndpoint(_flow, 1 /* eCommunications */, out IMMDevice c) >= 0 && c != null)
                {
                    if (!MicMonitor.IsDeckNowCable(AudioDevices.FriendlyName(c)) && IsActive(c)) pick = c; else Marshal.ReleaseComObject(c);
                }
                if (pick == null && _en.EnumAudioEndpoints(_flow, 1 /* ACTIVE */, out IMMDeviceCollection col) >= 0 && col != null)
                {
                    col.GetCount(out int n);
                    for (int i = 0; i < n && pick == null; i++)
                    {
                        if (col.Item(i, out IMMDevice x) < 0 || x == null) continue;
                        string nm = AudioDevices.FriendlyName(x) ?? "";
                        if (!MicMonitor.IsDeckNowCable(nm) && nm.IndexOf("Steam Streaming", StringComparison.OrdinalIgnoreCase) < 0) pick = x; else Marshal.ReleaseComObject(x);
                    }
                    Marshal.ReleaseComObject(col);
                }
            }
            catch { }
            if (pick == null) return d;
            Marshal.ReleaseComObject(d);
            if (!quiet && !_warnedCable) { _warnedCable = true; Log.Write(_spec.Label + ": Windows 기본 녹음 장치가 DeckNow 가상 마이크인데 DeckNow 마이크 모드가 꺼져 있어 실제 마이크(" + AudioDevices.FriendlyName(pick) + ")를 씁니다"); }
            return pick;
        }
        static bool _warnedCable;

        /// <summary>DeckNow 의 마이크 모드(내 마이크 + 사운드보드 → 가상 마이크)가 켜져 있나 — DeckNow 설정 파일로 판단</summary>
        static bool DeckNowMicOn()
        {
            try
            {
                string f = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PCLink", "config.json");
                if (!System.IO.File.Exists(f)) return false;
                string j = System.IO.File.ReadAllText(f);
                return System.Text.RegularExpressions.Regex.IsMatch(j, "\"voice\"\\s*:\\s*\\{[^{}]*?\"mode\"\\s*:\\s*\"mic\"", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            }
            catch { return false; }
        }

        static bool IsActive(IMMDevice d)
        {
            try { return d.GetState(out int st) >= 0 && st == 1; } catch { return false; }   // DEVICE_STATE_ACTIVE
        }

        /// <summary>기본 장치가 바뀌었거나(헤드셋 연결 등) 대상 앱이 종료/재시작되면 true → 다시 연결</summary>
        public bool SourceChanged()
        {
            if (_fallback) return _spec.ResolvePid() > 0;
            if (_spec.Kind == AudioKind.ProcessInclude || _spec.Kind == AudioKind.ProcessExclude)
            {
                try { using (var p = Process.GetProcessById(_pid)) return p.HasExited || _spec.ResolvePid() != _pid; }
                catch { return true; }
            }
            if (!string.IsNullOrEmpty(_spec.DeviceId) && !_wantedMissing) return false;
            try
            {
                if (_wantedMissing)
                {
                    // 고른 장치가 다시 연결됐나?
                    if (_en.GetDevice(_spec.DeviceId, out IMMDevice w) >= 0 && w != null)
                    {
                        bool back = IsActive(w);
                        Marshal.ReleaseComObject(w);
                        if (back) { if (!_quiet) Log.Write(_spec.Label + ": 고른 장치가 다시 연결됨 → 바꿈"); return true; }
                    }
                }
                IMMDevice d;
                try { d = DefaultEndpoint(true); } catch { return true; }
                if (d == null) return true;
                d.GetId(out string id);
                Marshal.ReleaseComObject(d);
                return id != _id;
            }
            catch { return true; }
        }

        /// <summary>쌓인 패킷을 모두 읽어 48k 스테레오로 변환 후 sink(샘플, 프레임 수, 첫 샘플의 캡처 시각 QPC 초) 로 넘김. 반환: 출력 프레임 수</summary>
        public int Read(Action<float[], int, double> sink)
        {
            int total = 0;
            Check(_cc.GetNextPacketSize(out uint packet));
            while (packet > 0)
            {
                Check(_cc.GetBuffer(out IntPtr data, out uint frames, out uint flags, out _, out ulong qpc));
                double now = VideoClock.Now;
                double time = qpc / 1e7;   // 100ns 단위 QPC 시각
                if (qpc == 0 || Math.Abs(time - now) > 2) time = now - frames / (double)_rate;   // 시각을 안 주는 장치
                _pktTime = time;
                int n = (int)frames;
                EnsureStereo(n);
                if ((flags & 0x2) != 0 || data == IntPtr.Zero) Array.Clear(_stereo, 0, n * 2);  // AUDCLNT_BUFFERFLAGS_SILENT
                else ConvertToStereo(data, n);
                _cc.ReleaseBuffer(frames);
                total += Resample(n, sink);
                Check(_cc.GetNextPacketSize(out packet));
            }
            return total;
        }

        void EnsureStereo(int frames)
        {
            if (_stereo.Length < frames * 2) _stereo = new float[frames * 2];
        }

        float[] _f; short[] _s; int[] _i; byte[] _b;
        void ConvertToStereo(IntPtr data, int frames)
        {
            int samples = frames * _channels;
            float Get(int idx)
            {
                if (_float) return _f[idx];
                switch (_bits)
                {
                    case 16: return _s[idx] / 32768f;
                    case 24: { int o = idx * 3; int v = (_b[o] | (_b[o + 1] << 8) | (_b[o + 2] << 16)) << 8; return v / 2147483648f; }
                    default: return _i[idx] / 2147483648f;
                }
            }

            if (_float) { if (_f == null || _f.Length < samples) _f = new float[samples]; Marshal.Copy(data, _f, 0, samples); }
            else if (_bits == 16) { if (_s == null || _s.Length < samples) _s = new short[samples]; Marshal.Copy(data, _s, 0, samples); }
            else if (_bits == 24) { if (_b == null || _b.Length < samples * 3) _b = new byte[samples * 3]; Marshal.Copy(data, _b, 0, samples * 3); }
            else { if (_i == null || _i.Length < samples) _i = new int[samples]; Marshal.Copy(data, _i, 0, samples); }

            for (int f = 0; f < frames; f++)
            {
                int b = f * _channels;
                float l, r;
                if (_channels == 1) l = r = Get(b);
                else
                {
                    l = Get(b); r = Get(b + 1);
                    if (_channels >= 3) { float c = Get(b + 2) * 0.707f; l += c; r += c; }   // 5.1/7.1 → 센터 섞기
                }
                _stereo[f * 2] = l;
                _stereo[f * 2 + 1] = r;
            }
        }

        double _pktTime;
        int Resample(int frames, Action<float[], int, double> sink)
        {
            if (frames == 0) return 0;
            if (_rate == AudioPipeSource.OutRate)
            {
                sink(_stereo, frames, _pktTime);
                return frames;
            }
            double step = (double)_rate / AudioPipeSource.OutRate;
            int maxOut = (int)(frames / step) + 4;
            if (_resampled.Length < maxOut * 2) _resampled = new float[maxOut * 2];
            int o = 0;
            double p = _pos;
            while (p < frames - 1 && o < maxOut)
            {
                int i = (int)Math.Floor(p);
                double t = p - i;
                float l0, r0;
                if (i < 0) { l0 = _prevL; r0 = _prevR; i = -1; }
                else { l0 = _stereo[i * 2]; r0 = _stereo[i * 2 + 1]; }
                float l1 = _stereo[(i + 1) * 2], r1 = _stereo[(i + 1) * 2 + 1];
                _resampled[o * 2] = (float)(l0 + (l1 - l0) * t);
                _resampled[o * 2 + 1] = (float)(r0 + (r1 - r0) * t);
                o++;
                p += step;
            }
            _pos = p - frames;
            _prevL = _stereo[(frames - 1) * 2];
            _prevR = _stereo[(frames - 1) * 2 + 1];
            if (o > 0) sink(_resampled, o, _pktTime);
            return o;
        }

        public void Dispose()
        {
            try { _ac?.Stop(); } catch { }
            foreach (object o in new object[] { _cc, _ac, _dev, _en })
                if (o != null) try { Marshal.ReleaseComObject(o); } catch { }
            _cc = null; _ac = null; _dev = null; _en = null;
        }
    }

    // ── COM 인터페이스 정의 (Windows SDK mmdeviceapi.h / audioclient.h) ──
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    class MMDeviceEnumeratorCom { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
        [PreserveSig] int RegisterEndpointNotificationCallback(IntPtr client);
        [PreserveSig] int UnregisterEndpointNotificationCallback(IntPtr client);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int Item(int index, out IMMDevice device);
    }

    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyStore
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetAt(int index, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
        [PreserveSig] int SetValue(ref PropertyKey key, ref PropVariant value);
        [PreserveSig] int Commit();
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PropertyKey { public Guid fmtid; public int pid; }

    [StructLayout(LayoutKind.Explicit)]
    struct PropVariant
    {
        [FieldOffset(0)] public ushort vt;
        [FieldOffset(8)] public IntPtr p;
        [FieldOffset(16)] public IntPtr p2;
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
        [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore props);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetState(out int state);
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioClient
    {
        [PreserveSig] int Initialize(int shareMode, int streamFlags, long bufferDuration, long periodicity, IntPtr format, IntPtr sessionGuid);
        [PreserveSig] int GetBufferSize(out uint frames);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out uint padding);
        [PreserveSig] int IsFormatSupported(int shareMode, IntPtr format, out IntPtr closest);
        [PreserveSig] int GetMixFormat(out IntPtr format);
        [PreserveSig] int GetDevicePeriod(out long defaultPeriod, out long minPeriod);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr handle);
        [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong devicePosition, out ulong qpcPosition);
        [PreserveSig] int ReleaseBuffer(uint frames);
        [PreserveSig] int GetNextPacketSize(out uint frames);
    }
}
