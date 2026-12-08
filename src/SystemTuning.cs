// ReNow(net48) 와 DeckNow 호스트(net10) 가 같이 쓰는 파일 — 고치면 두 곳에 똑같이 복사한다
//   replaylite\src\SystemTuning.cs  ↔  host\src\SystemTuning.cs
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

#if NETFRAMEWORK
namespace ReplayLite
#else
namespace PcLink
#endif
{
    /// <summary>
    /// 성능 프리셋이 쓰는 시스템 제어:
    ///  CPU 우선순위 · GPU 스케줄링 우선순위 · Windows 효율 모드(EcoQoS) · 메모리 우선순위 · 메모리 반납 ·
    ///  P/E 코어 선택(CPU Sets) · 정밀 타이머(1ms) · 오디오 스레드 MMCSS · 전원 관리 옵션(전원 계획 / 전원 모드).
    /// 모두 실패해도 조용히 넘어간다 (권한·Windows 버전에 따라 안 되는 것이 있음).
    /// </summary>
    public static class SystemTuning
    {
        // ─────────────── 우선순위 (0 가장 낮음 · 1 낮음 · 2 보통 · 3 높음 · 4 매우 높음) ───────────────
        public static readonly string[] PriorityNames = { "가장 낮음", "낮음", "보통", "높음", "매우 높음" };

        public static ProcessPriorityClass CpuClass(int level)
        {
            switch (level)
            {
                case 0: return ProcessPriorityClass.Idle;
                case 1: return ProcessPriorityClass.BelowNormal;
                case 3: return ProcessPriorityClass.AboveNormal;
                case 4: return ProcessPriorityClass.High;
                default: return ProcessPriorityClass.Normal;
            }
        }

        public static void SetCpuPriority(Process p, int level)
        {
            try { if (p != null && !p.HasExited) p.PriorityClass = CpuClass(level); } catch { }
        }

        [DllImport("gdi32.dll")] static extern int D3DKMTSetProcessSchedulingPriorityClass(IntPtr hProcess, int priority);

        /// <summary>GPU 스케줄링 우선순위 (D3DKMT: 0 IDLE · 1 BELOW · 2 NORMAL · 3 ABOVE · 4 HIGH). 매우 높음이 거부되면 높음으로</summary>
        public static bool SetGpuPriority(IntPtr process, int level)
        {
            try
            {
                level = Math.Max(0, Math.Min(4, level));
                if (D3DKMTSetProcessSchedulingPriorityClass(process, level) == 0) return true;
                return level == 4 && D3DKMTSetProcessSchedulingPriorityClass(process, 3) == 0;
            }
            catch { return false; }
        }

        // ─────────────── 효율 모드 · 메모리 ───────────────
        [StructLayout(LayoutKind.Sequential)] struct PowerThrottling { public uint Version, ControlMask, StateMask; }
        [StructLayout(LayoutKind.Sequential)] struct MemoryPriorityInfo { public uint MemoryPriority; }
        [DllImport("kernel32.dll")] static extern bool SetProcessInformation(IntPtr h, int cls, ref PowerThrottling info, int size);
        [DllImport("kernel32.dll")] static extern bool SetProcessInformation(IntPtr h, int cls, ref MemoryPriorityInfo info, int size);
        [DllImport("kernel32.dll")] static extern bool SetProcessWorkingSetSize(IntPtr h, IntPtr min, IntPtr max);

        /// <summary>Windows 11 효율 모드 (EcoQoS: 낮은 클럭 · 효율 코어 쪽으로)</summary>
        public static void SetEco(IntPtr process, bool on)
        {
            try
            {
                var st = new PowerThrottling { Version = 1, ControlMask = 1, StateMask = on ? 1u : 0u };
                SetProcessInformation(process, 4, ref st, Marshal.SizeOf(typeof(PowerThrottling)));
            }
            catch { }
        }

        /// <summary>메모리 우선순위: 낮추면 메모리가 모자랄 때 이 프로세스 페이지부터 내보냄 (게임 우선)</summary>
        public static void SetMemoryPriority(IntPtr process, bool low)
        {
            try
            {
                var m = new MemoryPriorityInfo { MemoryPriority = low ? 2u : 5u };   // 2 LOW · 5 NORMAL
                SetProcessInformation(process, 0, ref m, Marshal.SizeOf(typeof(MemoryPriorityInfo)));
            }
            catch { }
        }

        public static void Trim()
        {
            try
            {
                GC.Collect(2, GCCollectionMode.Optimized, false);
                using (var p = Process.GetCurrentProcess()) SetProcessWorkingSetSize(p.Handle, (IntPtr)(-1), (IntPtr)(-1));
            }
            catch { }
        }

        // ─────────────── P/E 코어 (CPU Sets) ───────────────
        public static readonly string[] CoreModes = { "auto", "efficient", "performance" };
        public static readonly string[] CoreNames = { "Windows 에 맡김", "효율 코어(E) 우선", "성능 코어(P) 우선" };

        [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetSystemCpuSetInformation(IntPtr info, uint len, out uint returned, IntPtr process, uint flags);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetProcessDefaultCpuSets(IntPtr process, uint[] ids, uint count);

        static List<(uint id, byte cls)> _cpuSets;
        static List<(uint id, byte cls)> CpuSets()
        {
            if (_cpuSets != null) return _cpuSets;
            var list = new List<(uint, byte)>();
            try
            {
                GetSystemCpuSetInformation(IntPtr.Zero, 0, out uint need, IntPtr.Zero, 0);
                if (need > 0)
                {
                    IntPtr buf = Marshal.AllocHGlobal((int)need);
                    try
                    {
                        if (GetSystemCpuSetInformation(buf, need, out uint got, IntPtr.Zero, 0))
                        {
                            int off = 0;
                            while (off + 24 <= got)
                            {
                                int size = Marshal.ReadInt32(buf, off);
                                int type = Marshal.ReadInt32(buf, off + 4);
                                if (size <= 0) break;
                                if (type == 0) list.Add(((uint)Marshal.ReadInt32(buf, off + 8), Marshal.ReadByte(buf, off + 18)));
                                off += size;
                            }
                        }
                    }
                    finally { Marshal.FreeHGlobal(buf); }
                }
            }
            catch { }
            return _cpuSets = list;
        }

        /// <summary>P 코어와 E 코어가 섞인 CPU 인지 (인텔 12세대 이후 등)</summary>
        public static bool IsHybrid => CpuSets().Select(x => x.cls).Distinct().Count() > 1;

        /// <summary>코어 설명 (예: "P 코어 16 · E 코어 8 스레드")</summary>
        public static string CoreSummary()
        {
            var s = CpuSets();
            if (s.Count == 0) return "";
            if (!IsHybrid) return "모든 코어가 같은 종류 (" + s.Count + " 스레드)";
            byte hi = s.Max(x => x.cls), lo = s.Min(x => x.cls);
            return "P 코어 " + s.Count(x => x.cls == hi) + " · E 코어 " + s.Count(x => x.cls == lo) + " 스레드";
        }

        /// <summary>프로세스가 쓸 코어. 코어 종류가 하나뿐인 CPU 에서는 아무것도 바꾸지 않는다</summary>
        public static void SetCores(IntPtr process, string mode)
        {
            try
            {
                var s = CpuSets();
                if (s.Count == 0) return;
                if (mode == "auto" || !IsHybrid) { SetProcessDefaultCpuSets(process, null, 0); return; }
                byte want = mode == "efficient" ? s.Min(x => x.cls) : s.Max(x => x.cls);
                var ids = s.Where(x => x.cls == want).Select(x => x.id).ToArray();
                SetProcessDefaultCpuSets(process, ids, (uint)ids.Length);
            }
            catch { }
        }

        // ─────────────── 정밀 타이머 ───────────────
        [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint ms);
        [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint ms);
        static bool _timer;

        /// <summary>1ms 타이머 (프레임 간격이 고르게 · 전력은 조금 더 씀)</summary>
        public static void SetTimer(bool on)
        {
            if (on == _timer) return;
            try { if (on) timeBeginPeriod(1); else timeEndPeriod(1); _timer = on; } catch { }
        }

        // ─────────────── MMCSS (오디오 스레드) ───────────────
        [DllImport("avrt.dll", CharSet = CharSet.Unicode)] static extern IntPtr AvSetMmThreadCharacteristicsW(string task, ref uint index);
        [DllImport("avrt.dll")] static extern bool AvRevertMmThreadCharacteristics(IntPtr h);

        /// <summary>지금 스레드를 멀티미디어 클래스 스케줄러(MMCSS)에 등록 → 게임이 CPU 를 다 써도 소리가 끊기지 않게</summary>
        public static IntPtr MmcssBegin(string task = "Pro Audio")
        {
            try { uint i = 0; return AvSetMmThreadCharacteristicsW(task, ref i); } catch { return IntPtr.Zero; }
        }
        public static void MmcssEnd(IntPtr h)
        {
            try { if (h != IntPtr.Zero) AvRevertMmThreadCharacteristics(h); } catch { }
        }

        // ─────────────── 전원 관리 옵션 ───────────────
        public static readonly string[] PowerModes = { "keep", "efficiency", "balanced", "high", "ultimate" };
        public static readonly string[] PowerNames = { "바꾸지 않음", "최고의 전원 효율", "균형 조정", "고성능", "최고의 성능 (Ultimate)" };

        static readonly Guid Balanced = new Guid("381b4222-f694-41f0-9685-ff5bb260df2e");
        static readonly Guid HighPerf = new Guid("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");
        static readonly Guid UltimateBase = new Guid("e9a42b02-d5df-448d-aa00-03f14749eb61");
        /// <summary>'최고의 성능' 을 복제할 때 쓰는 고정 GUID (한 번만 만들고 다시 씀)</summary>
        static readonly Guid UltimateCopy = new Guid("d3c0a7e1-5b2e-4c11-9f3a-7e6b0c4d2a91");
        static readonly Guid OverlayEfficiency = new Guid("961cc777-2547-4f9d-8174-7d86181b8a7a");
        static readonly Guid OverlayBalanced = Guid.Empty;
        static readonly Guid OverlayPerformance = new Guid("ded574b5-45a0-4f42-8737-46345c09c238");

        [DllImport("powrprof.dll")] static extern uint PowerGetActiveScheme(IntPtr root, out IntPtr guid);
        [DllImport("powrprof.dll")] static extern uint PowerSetActiveScheme(IntPtr root, ref Guid guid);
        [DllImport("powrprof.dll")] static extern uint PowerGetEffectiveOverlayScheme(out Guid guid);
        [DllImport("powrprof.dll")] static extern uint PowerSetActiveOverlayScheme(Guid guid);
        [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr p);

        static Guid ActiveScheme()
        {
            try
            {
                if (PowerGetActiveScheme(IntPtr.Zero, out IntPtr p) != 0) return Guid.Empty;
                var g = (Guid)Marshal.PtrToStructure(p, typeof(Guid));
                LocalFree(p);
                return g;
            }
            catch { return Guid.Empty; }
        }

        static Guid ActiveOverlay()
        {
            try { return PowerGetEffectiveOverlayScheme(out Guid g) == 0 ? g : Guid.Empty; } catch { return Guid.Empty; }
        }

        static bool SetScheme(Guid g) { try { return PowerSetActiveScheme(IntPtr.Zero, ref g) == 0; } catch { return false; } }
        static bool SetOverlay(Guid g) { try { return PowerSetActiveOverlayScheme(g) == 0; } catch { return false; } }

        /// <summary>앱이 바꾸기 전 전원 설정을 적어 두는 파일 (비정상 종료 뒤 다음 실행 때 되돌림)</summary>
        public static string PowerStateFile;
        static string _powerNow = "keep";
        static Guid _origScheme, _origOverlay, _setScheme, _setOverlay;
        static readonly object PowerGate = new object();

        /// <summary>지금 적용한 전원 단계 (keep 이면 건드리지 않은 상태)</summary>
        public static string PowerApplied => _powerNow;

        /// <summary>전원 관리 옵션을 바꾼다. keep 으로 바꾸면 원래대로 되돌린다. 결과 메시지 (실패 이유 포함)</summary>
        public static string SetPower(string mode)
        {
            lock (PowerGate)
            {
                if (Array.IndexOf(PowerModes, mode) < 0) mode = "keep";
                if (mode == _powerNow) return null;
                if (mode == "keep") { RestorePowerLocked(); return null; }
                if (_powerNow == "keep") { _origScheme = ActiveScheme(); _origOverlay = ActiveOverlay(); }
                Guid scheme = Balanced, overlay = OverlayBalanced; bool useOverlay = true;
                string note = null;
                switch (mode)
                {
                    case "efficiency": overlay = OverlayEfficiency; break;
                    case "balanced": break;
                    case "high":
                        if (SchemeWorks(HighPerf)) { scheme = HighPerf; useOverlay = false; }
                        else { overlay = OverlayPerformance; note = "고성능 전원 계획이 없어 Windows 전원 모드 '최고 성능' 을 씀"; }
                        break;
                    case "ultimate":
                        if (SchemeWorks(UltimateCopy) || (DuplicateUltimate() && SchemeWorks(UltimateCopy))) { scheme = UltimateCopy; useOverlay = false; }
                        else if (SchemeWorks(HighPerf)) { scheme = HighPerf; useOverlay = false; note = "'최고의 성능' 계획을 만들 수 없어 고성능을 씀"; }
                        else { overlay = OverlayPerformance; note = "'최고의 성능' 계획을 만들 수 없어 Windows 전원 모드 '최고 성능' 을 씀"; }
                        break;
                }
                bool ok = SetScheme(scheme);
                if (useOverlay) ok &= SetOverlay(overlay);
                _setScheme = ActiveScheme(); _setOverlay = ActiveOverlay();
                _powerNow = mode;
                SaveState();
                return ok ? note : "전원 설정을 바꾸지 못했습니다 (회사·학교 PC 정책 등)";
            }
        }

        /// <summary>전원 계획이 있는지: 같은 계획을 한 번 더 켜 보는 대신 목록에서 찾는다</summary>
        static bool SchemeWorks(Guid g)
        {
            try
            {
                uint i = 0, size = 16;
                var buf = new byte[16];
                while (PowerEnumerate(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 16 /*ACCESS_SCHEME*/, i++, buf, ref size) == 0)
                    if (new Guid(buf) == g) return true;
            }
            catch { }
            return false;
        }
        [DllImport("powrprof.dll")] static extern uint PowerEnumerate(IntPtr root, IntPtr scheme, IntPtr sub, uint flags, uint index, byte[] buffer, ref uint size);

        static bool DuplicateUltimate()
        {
            try
            {
                using (var p = Process.Start(new ProcessStartInfo("powercfg.exe", "/duplicatescheme " + UltimateBase + " " + UltimateCopy) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true }))
                {
                    p.StandardOutput.ReadToEnd(); p.StandardError.ReadToEnd();
                    p.WaitForExit(10000);
                    return p.ExitCode == 0;
                }
            }
            catch { return false; }
        }

        /// <summary>원래 전원 설정으로 (사용자가 그사이 직접 바꿨으면 건드리지 않음)</summary>
        public static void RestorePower() { lock (PowerGate) RestorePowerLocked(); }

        static void RestorePowerLocked()
        {
            if (_powerNow == "keep") return;
            if (ActiveScheme() == _setScheme)
            {
                if (_origScheme != Guid.Empty) SetScheme(_origScheme);
                if (ActiveOverlay() == _setOverlay) SetOverlay(_origOverlay);
            }
            _powerNow = "keep";
            try { if (PowerStateFile != null) File.Delete(PowerStateFile); } catch { }
        }

        static void SaveState()
        {
            try { if (PowerStateFile != null) File.WriteAllText(PowerStateFile, string.Join("|", _origScheme, _origOverlay, _setScheme, _setOverlay)); } catch { }
        }

        /// <summary>앱 시작 때: 지난번에 되돌리지 못하고 끝났으면 (강제 종료 · 정전) 원래 전원 설정으로</summary>
        public static void RecoverPower()
        {
            try
            {
                if (PowerStateFile == null || !File.Exists(PowerStateFile)) return;
                var a = File.ReadAllText(PowerStateFile).Split('|');
                File.Delete(PowerStateFile);
                if (a.Length < 4) return;
                Guid os = new Guid(a[0]), oo = new Guid(a[1]), ss = new Guid(a[2]), so = new Guid(a[3]);
                if (ActiveScheme() == ss)
                {
                    if (os != Guid.Empty) SetScheme(os);
                    if (ActiveOverlay() == so) SetOverlay(oo);
                }
            }
            catch { }
        }

        /// <summary>지금 전원 설정 이름 (상태 표시용)</summary>
        public static string PowerNow()
        {
            var s = ActiveScheme();
            string n = s == HighPerf ? "고성능" : s == UltimateCopy || s == UltimateBase ? "최고의 성능" : s == Balanced ? "균형 조정" : "사용자 계획";
            if (s == Balanced)
            {
                var o = ActiveOverlay();
                if (o == OverlayEfficiency) n += " · 최고의 전원 효율";
                else if (o == OverlayPerformance) n += " · 최고 성능";
            }
            return n;
        }

        // ─────────────── Windows 게임 바 백그라운드 녹화 ───────────────
        const string DvrKey = @"Software\Microsoft\Windows\CurrentVersion\GameDVR";
        const string DvrStore = @"System\GameConfigStore";

        /// <summary>Windows 게임 바의 '백그라운드 녹화' 가 켜져 있는지 (ReNow 와 두 번 녹화하게 됨)</summary>
        public static bool GameDvrOn
        {
            get
            {
                try
                {
                    using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(DvrKey))
                    using (var s = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(DvrStore))
                    {
                        bool app = k?.GetValue("AppCaptureEnabled") is int a ? a != 0 : false;
                        bool hist = k?.GetValue("HistoricalCaptureEnabled") is int h ? h != 0 : false;
                        bool en = s?.GetValue("GameDVR_Enabled") is int e ? e != 0 : true;
                        return en && (app || hist);
                    }
                }
                catch { return false; }
            }
        }

        /// <summary>게임 바 녹화 켜기/끄기 (현재 사용자 레지스트리 · 로그아웃 없이 바로 적용)</summary>
        public static void SetGameDvr(bool on)
        {
            using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(DvrKey))
            {
                k.SetValue("AppCaptureEnabled", on ? 1 : 0, Microsoft.Win32.RegistryValueKind.DWord);
                if (!on) k.SetValue("HistoricalCaptureEnabled", 0, Microsoft.Win32.RegistryValueKind.DWord);
            }
            using (var s = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(DvrStore))
                s.SetValue("GameDVR_Enabled", on ? 1 : 0, Microsoft.Win32.RegistryValueKind.DWord);
        }
    }
}
