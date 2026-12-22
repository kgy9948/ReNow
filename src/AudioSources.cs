using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace ReplayLite
{
    /// <remarks>Input = 마이크가 아닌 녹음 장치(캡처보드 소리 등): 마이크 트랙이 아니라 게임 소리 쪽에 섞는다</remarks>
    /// <summary>전체 믹스에 넣는 소리 / 편집용으로만 따로 담는 소리 (통화 앱 · 장치 소리에서 통화 앱을 뺀 나머지)</summary>
    public enum StemKind { None, Voice, Game }

    public enum AudioKind { Loopback, Microphone, ProcessInclude, ProcessExclude, Input }

    /// <summary>캡처할 오디오 하나 (장치 루프백 / 마이크 / 특정 앱만 / 특정 앱 제외)</summary>
    public sealed class AudioSpec
    {
        public AudioKind Kind;
        public string DeviceId = "";      // Loopback / Microphone: "" = 기본 장치
        public string AppExe = "";        // Process*: exe 이름
        public Func<int> PidProvider;     // Process*: 캡처 대상 게임의 PID 등
        public string Label = "오디오";
        /// <summary>음량 배율. 녹음 믹서가 녹화 중에도 바꾼다</summary>
        public volatile float Gain = 1f;
        public bool IsMic => Kind == AudioKind.Microphone;
        public StemKind Stem;
        public string VoiceApps;          // Stem.Game: 장치 소리에서 떼어 낼 통화 앱들

        public int ResolvePid()
        {
            if (PidProvider != null) { try { return PidProvider(); } catch { return 0; } }
            return AudioDevices.FindRootPid(AppExe);
        }
    }

    public sealed class AudioDeviceInfo
    {
        public string Id, Name;
        public override string ToString() => Name;
    }

    public sealed class AudioAppInfo
    {
        public int Pid;
        public string Exe, Title;
        public bool Active;
        public override string ToString() => Title;
    }

    public static class AudioDevices
    {
        /// <summary>활성 출력(render=true) / 입력 장치 목록</summary>
        public static List<AudioDeviceInfo> List(bool render)
        {
            var list = new List<AudioDeviceInfo>();
            object enObj = null;
            try
            {
                enObj = new MMDeviceEnumeratorCom();
                var en = (IMMDeviceEnumerator)enObj;
                if (en.EnumAudioEndpoints(render ? 0 : 1, 1, out IMMDeviceCollection col) < 0 || col == null) return list;
                col.GetCount(out int n);
                for (int i = 0; i < n; i++)
                {
                    if (col.Item(i, out IMMDevice d) < 0 || d == null) continue;
                    try
                    {
                        d.GetId(out string id);
                        list.Add(new AudioDeviceInfo { Id = id, Name = FriendlyName(d) ?? id });
                    }
                    finally { Marshal.ReleaseComObject(d); }
                }
                Marshal.ReleaseComObject(col);
            }
            catch (Exception ex) { Log.Write("오디오 장치 목록 오류: " + ex.Message); }
            finally { if (enObj != null) try { Marshal.ReleaseComObject(enObj); } catch { } }
            return list;
        }

        [DllImport("ole32.dll")] static extern int PropVariantClear(ref PropVariant pv);

        internal static string FriendlyName(IMMDevice d)
        {
            if (d.OpenPropertyStore(0, out IPropertyStore ps) < 0 || ps == null) return null;
            try
            {
                var key = new PropertyKey { fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), pid = 14 };
                if (ps.GetValue(ref key, out PropVariant pv) < 0) return null;
                string s = pv.vt == 31 ? Marshal.PtrToStringUni(pv.p) : null;
                PropVariantClear(ref pv);
                return s;
            }
            finally { Marshal.ReleaseComObject(ps); }
        }

        /// <summary>
        /// 같은 이름의 프로세스가 여러 개(크롬·디스코드처럼 다중 프로세스)면
        /// 가장 먼저 시작된 것(대개 부모)을 고른다. 프로세스 트리 단위로 캡처하므로 자식 소리도 포함된다.
        /// </summary>
        public static int FindRootPid(string exe)
        {
            if (string.IsNullOrWhiteSpace(exe)) return 0;
            string name = Path.GetFileNameWithoutExtension(exe.Trim());
            Process[] ps = null;
            try
            {
                ps = Process.GetProcessesByName(name);
                int best = 0; DateTime bestT = DateTime.MaxValue;
                foreach (var p in ps)
                {
                    DateTime t;
                    try { t = p.StartTime; } catch { t = DateTime.MaxValue.AddDays(-1); }
                    if (t < bestT) { bestT = t; best = p.Id; }
                }
                return best;
            }
            catch { return 0; }
            finally { if (ps != null) foreach (var p in ps) p.Dispose(); }
        }

        /// <summary>오디오 세션이 있는 앱 목록 (지금 소리를 내는 앱은 Active)</summary>
        public static List<AudioAppInfo> ListAudioApps()
        {
            var result = new Dictionary<string, AudioAppInfo>(StringComparer.OrdinalIgnoreCase);
            object enObj = null;
            try
            {
                enObj = new MMDeviceEnumeratorCom();
                var en = (IMMDeviceEnumerator)enObj;
                if (en.EnumAudioEndpoints(0, 1, out IMMDeviceCollection col) < 0 || col == null) return new List<AudioAppInfo>();
                col.GetCount(out int n);
                for (int i = 0; i < n; i++)
                {
                    if (col.Item(i, out IMMDevice d) < 0 || d == null) continue;
                    try
                    {
                        Guid iid = typeof(IAudioSessionManager2).GUID;
                        if (d.Activate(ref iid, 23, IntPtr.Zero, out object o) < 0) continue;
                        var mgr = (IAudioSessionManager2)o;
                        if (mgr.GetSessionEnumerator(out IAudioSessionEnumerator se) >= 0 && se != null)
                        {
                            se.GetCount(out int sc);
                            for (int k = 0; k < sc; k++)
                            {
                                if (se.GetSession(k, out IAudioSessionControl2 ctl) < 0 || ctl == null) continue;
                                try
                                {
                                    ctl.GetProcessId(out uint pid);
                                    ctl.GetState(out int state);
                                    if (pid == 0) continue;
                                    string exe = "", title = "";
                                    try
                                    {
                                        using (var p = Process.GetProcessById((int)pid))
                                        {
                                            exe = p.ProcessName + ".exe";
                                            title = string.IsNullOrWhiteSpace(p.MainWindowTitle) ? p.ProcessName : p.MainWindowTitle;
                                        }
                                    }
                                    catch { continue; }
                                    if (!result.TryGetValue(exe, out var a))
                                        result[exe] = a = new AudioAppInfo { Pid = (int)pid, Exe = exe, Title = title };
                                    if (state == 1) a.Active = true;
                                    if (a.Title == Path.GetFileNameWithoutExtension(exe) && title.Length > a.Title.Length) a.Title = title;
                                }
                                finally { Marshal.ReleaseComObject(ctl); }
                            }
                            Marshal.ReleaseComObject(se);
                        }
                        Marshal.ReleaseComObject(mgr);
                    }
                    catch { }
                    finally { Marshal.ReleaseComObject(d); }
                }
                Marshal.ReleaseComObject(col);
            }
            catch (Exception ex) { Log.Write("오디오 앱 목록 오류: " + ex.Message); }
            finally { if (enObj != null) try { Marshal.ReleaseComObject(enObj); } catch { } }
            return result.Values.OrderByDescending(a => a.Active).ThenBy(a => a.Exe).ToList();
        }

        /// <summary>목록(쉼표 구분)에서 지금 켜져 있는 첫 앱의 프로세스 번호 (없으면 0)</summary>
        public static int FindVoicePid(string apps)
        {
            foreach (var a in (apps ?? "").Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
            { int pid = FindRootPid(a); if (pid > 0) return pid; }
            return 0;
        }

        public static bool ProcessLoopbackSupported => Environment.OSVersion.Version.Build >= 19041;
    }

    /// <summary>Windows 10 2004+ 프로세스 루프백 (AUDIOCLIENT_PROCESS_LOOPBACK_PARAMS)</summary>
    static class ProcessLoopback
    {
        const string VirtualDevice = "VAD\\Process_Loopback";

        [DllImport("Mmdevapi.dll", ExactSpelling = true)]
        static extern int ActivateAudioInterfaceAsync([MarshalAs(UnmanagedType.LPWStr)] string path,
            [MarshalAs(UnmanagedType.LPStruct)] Guid riid, IntPtr activationParams,
            IActivateAudioInterfaceCompletionHandler handler, out IActivateAudioInterfaceAsyncOperation op);

        sealed class Handler : IActivateAudioInterfaceCompletionHandler, IAgileObject
        {
            public readonly ManualResetEvent Done = new ManualResetEvent(false);
            public void ActivateCompleted(IActivateAudioInterfaceAsyncOperation op) { Done.Set(); }
        }

        public static IAudioClient Activate(int pid, bool include)
        {
            if (!AudioDevices.ProcessLoopbackSupported)
                throw new NotSupportedException("앱별 오디오 캡처는 Windows 10 2004 이상에서만 지원됩니다");

            // AUDIOCLIENT_ACTIVATION_PARAMS { type=PROCESS_LOOPBACK(1), pid, mode(0=include tree,1=exclude tree) }
            IntPtr prm = Marshal.AllocCoTaskMem(12);
            IntPtr pv = Marshal.AllocCoTaskMem(24);
            try
            {
                Marshal.WriteInt32(prm, 0, 1);
                Marshal.WriteInt32(prm, 4, pid);
                Marshal.WriteInt32(prm, 8, include ? 0 : 1);
                for (int i = 0; i < 24; i++) Marshal.WriteByte(pv, i, 0);
                Marshal.WriteInt16(pv, 0, 65);                // VT_BLOB
                Marshal.WriteInt32(pv, 8, 12);                // blob.cbSize
                Marshal.WriteIntPtr(pv, IntPtr.Size == 8 ? 16 : 12, prm); // blob.pBlobData

                var h = new Handler();
                int hr = ActivateAudioInterfaceAsync(VirtualDevice, typeof(IAudioClient).GUID, pv, h, out var op);
                if (hr < 0) Marshal.ThrowExceptionForHR(hr);
                if (!h.Done.WaitOne(5000)) throw new TimeoutException("앱 오디오 연결 시간 초과");
                op.GetActivateResult(out int ahr, out object iface);
                if (ahr < 0) Marshal.ThrowExceptionForHR(ahr);
                Marshal.ReleaseComObject(op);
                return (IAudioClient)iface;
            }
            finally
            {
                Marshal.FreeCoTaskMem(pv);
                Marshal.FreeCoTaskMem(prm);
            }
        }

        public static IntPtr MakeFloatFormat(int rate, int ch)
        {
            // WAVEFORMATEX (IEEE float)
            IntPtr p = Marshal.AllocCoTaskMem(18);
            Marshal.WriteInt16(p, 0, 3);
            Marshal.WriteInt16(p, 2, (short)ch);
            Marshal.WriteInt32(p, 4, rate);
            Marshal.WriteInt32(p, 8, rate * ch * 4);
            Marshal.WriteInt16(p, 12, (short)(ch * 4));
            Marshal.WriteInt16(p, 14, 32);
            Marshal.WriteInt16(p, 16, 0);
            return p;
        }
    }

    // ── COM (audioclientactivationparams.h / audiopolicy.h) ──
    [ComImport, Guid("41D949AB-9862-444A-80F6-C261334DA5EB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IActivateAudioInterfaceCompletionHandler
    {
        void ActivateCompleted(IActivateAudioInterfaceAsyncOperation op);
    }

    [ComImport, Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IActivateAudioInterfaceAsyncOperation
    {
        void GetActivateResult(out int hr, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
    }

    [ComImport, Guid("94ea2b94-e9cc-49e0-c0ff-ee64ca8f5b90"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAgileObject { }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionManager2
    {
        [PreserveSig] int GetAudioSessionControl(IntPtr guid, int flags, out IntPtr ctl);
        [PreserveSig] int GetSimpleAudioVolume(IntPtr guid, int flags, out IntPtr vol);
        [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator e);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionEnumerator
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetSession(int index, out IAudioSessionControl2 session);
    }

    [ComImport, Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionControl2
    {
        [PreserveSig] int GetState(out int state);
        [PreserveSig] int GetDisplayName(out IntPtr name);
        [PreserveSig] int SetDisplayName(IntPtr name, IntPtr ctx);
        [PreserveSig] int GetIconPath(out IntPtr path);
        [PreserveSig] int SetIconPath(IntPtr path, IntPtr ctx);
        [PreserveSig] int GetGroupingParam(out Guid g);
        [PreserveSig] int SetGroupingParam(IntPtr g, IntPtr ctx);
        [PreserveSig] int RegisterAudioSessionNotification(IntPtr n);
        [PreserveSig] int UnregisterAudioSessionNotification(IntPtr n);
        [PreserveSig] int GetSessionIdentifier(out IntPtr id);
        [PreserveSig] int GetSessionInstanceIdentifier(out IntPtr id);
        [PreserveSig] int GetProcessId(out uint pid);
        [PreserveSig] int IsSystemSoundsSession();
        [PreserveSig] int SetDuckingPreference(bool optOut);
    }
}
