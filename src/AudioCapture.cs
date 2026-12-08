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
            _loopback = spec.Kind != AudioKind.Microphone;
        }

        public AudioSpec Spec => _spec;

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
            long written = 0;
            long retryAt = 0, nextDeviceCheck = 2000;
            byte[] silence = new byte[OutRate / 10 * OutChannels * 4]; // 100ms

            try
            {
                while (!_stop)
                {
                    long nowMs = clock.ElapsedMilliseconds;
                    if (client == null && nowMs >= retryAt)
                    {
                        try { client = new WasapiClient(_spec); }
                        catch (Exception ex)
                        {
                            Log.Write(_spec.Label + " 장치 열기 실패: " + ex.Message);
                            retryAt = nowMs + 3000;
                        }
                    }

                    int got = 0;
                    if (client != null)
                    {
                        try { got = client.Read(WriteFloat); }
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
                    written += got;

                    // 소리가 없는 구간 → 무음으로 채워 시간축 유지
                    long expected = (long)(clock.Elapsed.TotalSeconds * OutRate);
                    long deficit = expected - written;
                    if (got == 0 && deficit > OutRate * 30 / 1000)
                    {
                        long frames = deficit - OutRate / 100; // 10ms 여유
                        while (frames > 0)
                        {
                            int n = (int)Math.Min(frames, silence.Length / (OutChannels * 4));
                            _pipe.Write(silence, 0, n * OutChannels * 4);
                            frames -= n; written += n;
                        }
                    }

                    Thread.Sleep(10);
                }
            }
            catch (IOException) { /* FFmpeg 종료 → 파이프 끊김 */ }
            catch (ObjectDisposedException) { }
            catch (Exception ex) { Log.Write("오디오 스레드 오류: " + ex); }
            finally { client?.Dispose(); }
        }

        /// <summary>최근 소리 크기 (0~1, 음량 적용 후) · 믹서 막대용</summary>
        public float Peak => Environment.TickCount - _peakAt < 400 ? _peak : 0f;
        float _peak; int _peakAt;

        byte[] _outBytes = new byte[0];
        void WriteFloat(float[] stereo, int frames)
        {
            int bytes = frames * OutChannels * 4;
            float g = _spec.Gain;
            if (Math.Abs(g - 1f) > 0.001f)
                for (int i = 0; i < frames * OutChannels; i++) stereo[i] *= g;
            float p = 0f;
            for (int i = 0; i < frames * OutChannels; i++) { float a = Math.Abs(stereo[i]); if (a > p) p = a; }
            int now = Environment.TickCount;
            if (p >= _peak || now - _peakAt > 120) { _peak = p; _peakAt = now; }
            if (_outBytes.Length < bytes) _outBytes = new byte[bytes];
            Buffer.BlockCopy(stereo, 0, _outBytes, 0, bytes);
            _pipe.Write(_outBytes, 0, bytes);
        }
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

        public WasapiClient(AudioSpec spec)
        {
            _spec = spec;
            bool loopback = spec.Kind != AudioKind.Microphone;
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
                    if (_en.GetDevice(spec.DeviceId, out _dev) < 0 || _dev == null)
                    {
                        Log.Write(spec.Label + ": 지정한 장치를 찾을 수 없어 기본 장치를 사용합니다");
                        Check(_en.GetDefaultAudioEndpoint(_flow, 0, out _dev));
                    }
                }
                else Check(_en.GetDefaultAudioEndpoint(_flow, 0, out _dev));
                Check(_dev.GetId(out _id));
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
            Log.Write($"오디오 연결 ({spec.Label}): {_rate}Hz {_channels}ch {_bits}bit {(_float ? "float" : "pcm")} [{_id}]");
        }

        static void Check(int hr) { if (hr < 0) Marshal.ThrowExceptionForHR(hr); }

        /// <summary>기본 장치가 바뀌었거나(헤드셋 연결 등) 대상 앱이 종료/재시작되면 true → 다시 연결</summary>
        public bool SourceChanged()
        {
            if (_fallback) return _spec.ResolvePid() > 0;
            if (_spec.Kind == AudioKind.ProcessInclude || _spec.Kind == AudioKind.ProcessExclude)
            {
                try { using (var p = Process.GetProcessById(_pid)) return p.HasExited || _spec.ResolvePid() != _pid; }
                catch { return true; }
            }
            if (!string.IsNullOrEmpty(_spec.DeviceId)) return false;
            try
            {
                if (_en.GetDefaultAudioEndpoint(_flow, 0, out IMMDevice d) < 0 || d == null) return true;
                d.GetId(out string id);
                Marshal.ReleaseComObject(d);
                return id != _id;
            }
            catch { return true; }
        }

        /// <summary>쌓인 패킷을 모두 읽어 48k 스테레오로 변환 후 sink 로 넘김. 반환: 출력 프레임 수</summary>
        public int Read(Action<float[], int> sink)
        {
            int total = 0;
            Check(_cc.GetNextPacketSize(out uint packet));
            while (packet > 0)
            {
                Check(_cc.GetBuffer(out IntPtr data, out uint frames, out uint flags, out _, out _));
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

        int Resample(int frames, Action<float[], int> sink)
        {
            if (frames == 0) return 0;
            if (_rate == AudioPipeSource.OutRate)
            {
                sink(_stereo, frames);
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
            if (o > 0) sink(_resampled, o);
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
