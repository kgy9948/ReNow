using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows.Forms;

namespace ReplayLite
{
    /// <summary>
    /// ReNow 성능 프리셋 (DeckNow 와 같은 7단계):
    ///  고효율 · 효율 · 균형(자동, 기본) · 성능 · 고성능 · 최고 · 사용자 지정.
    /// 녹화 상한(fps · 해상도 · 비트레이트 · 메모리 · 인코더 속도)은 버퍼를 (다시) 켤 때 적용되고,
    /// 시스템 쪽(우선순위 · GPU 우선순위 · 코어 · 효율 모드 · 타이머 · 전원 관리)은 2초마다 맞춘다.
    /// </summary>
    public static class ResourceLimits
    {
        public static readonly string[] Modes = { "eco2", "eco", "balanced", "perf", "perf2", "max", "custom" };

        /// <summary>예전 값(자동 · 극한 · 직접 설정 · 제한 없음)을 새 프리셋으로</summary>
        public static string Migrate(string mode)
        {
            switch (mode)
            {
                case "auto": return "balanced";
                case "extreme": return "eco2";
                case "off": return "perf";
                default: return Array.IndexOf(Modes, mode) >= 0 ? mode : "balanced";
            }
        }

        public static string Label(string mode)
        {
            switch (Migrate(mode))
            {
                case "eco2": return "고효율";
                case "eco": return "효율";
                case "perf": return "성능";
                case "perf2": return "고성능";
                case "max": return "최고";
                case "custom": return "사용자 지정";
                default: return "균형";
            }
        }

        public static string Desc(string mode)
        {
            switch (Migrate(mode))
            {
                case "eco2": return "전력 · 발열 최소. 30fps · 720p · 6Mbps, 녹화는 효율 코어에서 낮은 우선순위로";
                case "eco": return "노트북 · 저사양 PC. 60fps · 1080p · 12Mbps 까지, 게임 우선";
                case "perf": return "고른 화질 그대로. 녹화 우선순위 · GPU 우선순위 높임, 1ms 타이머";
                case "perf2": return "녹화 중 Windows 전원 '고성능', GPU 우선순위 매우 높음, 성능 코어(P) 우선";
                case "max": return "녹화 중 전원 '최고의 성능', 녹화를 게임보다 우선 (프레임 드롭 최소, 전력 · 발열 많음)";
                case "custom": return "아래 값을 그대로 씁니다";
                default: return "권장. 평소엔 고른 설정 그대로, 배터리 · CPU 인코더일 때만 낮추고 쉬는 동안 효율 모드";
            }
        }

        /// <summary>마지막으로 적용한 내용 (상태 표시용)</summary>
        public static string LastNote { get; private set; } = "";
        /// <summary>오디오 캡처 스레드를 MMCSS 에 올릴지 (AudioCapture 가 시작할 때 봄)</summary>
        public static bool UseMmcss { get; private set; } = true;

        public sealed class Caps
        {
            public int Fps, Height, Kbps, MemMB;
            /// <summary>-1 = 고른 값 그대로, 0 가장 빠르게, 1 균형, 2 품질</summary>
            public int Speed = -1;
            /// <summary>0 가장 낮음 ~ 4 매우 높음</summary>
            public int FfPri = 2, GpuPri = 2, SelfPri = 2;
            public bool Cbr, EcoIdle, Trim, MemLow, Timer, Mmcss = true;
            public string Power = "keep", Cores = "auto";
            public string Why = "";
        }

        public static Caps Compute(AppSettings s, bool hardwareEncoder)
        {
            switch (Migrate(s.ResMode))
            {
                case "eco2":
                    return new Caps { Fps = 30, Height = 720, Kbps = 6000, MemMB = 512, Speed = 0, FfPri = 1, GpuPri = 1, SelfPri = 1, Cbr = true, EcoIdle = true, Trim = true, MemLow = true, Mmcss = false, Cores = "efficient", Why = "고효율" };
                case "eco":
                    return new Caps { Fps = 60, Height = 1080, Kbps = 12000, MemMB = 768, Speed = 0, FfPri = 1, GpuPri = 1, SelfPri = 2, Cbr = true, EcoIdle = true, Trim = true, MemLow = true, Mmcss = false, Cores = "efficient", Why = "효율" };
                case "perf":
                    return new Caps { FfPri = 3, GpuPri = 3, Trim = true, Timer = true, Why = "성능" };
                case "perf2":
                    return new Caps { FfPri = 3, GpuPri = 4, SelfPri = 3, Timer = true, Power = "high", Cores = "performance", Why = "고성능" };
                case "max":
                    return new Caps { FfPri = 4, GpuPri = 4, SelfPri = 3, Timer = true, Power = "ultimate", Cores = "performance", Why = "최고" };
                case "custom":
                    return new Caps
                    {
                        Fps = s.ResMaxFps, Height = s.ResMaxHeight, Kbps = s.ResMaxKbps, MemMB = s.ResMaxMemoryMB, Speed = s.ResSpeed,
                        FfPri = s.ResFfPriority, GpuPri = s.ResGpuPriority, SelfPri = s.ResSelfPriority, Cbr = s.ResCbr,
                        EcoIdle = s.ResEco, Trim = s.ResTrim, MemLow = s.ResMemLow, Timer = s.ResTimer, Mmcss = s.ResMmcss,
                        Power = s.ResPower ?? "keep", Cores = s.ResCores ?? "auto", Why = "사용자 지정"
                    };
            }
            // 균형 (자동)
            int userPri = Math.Max(0, Math.Min(2, s.FfmpegPriority)) + 1;   // 예전 '녹화 우선순위' 0 낮음 · 1 보통 · 2 높음
            bool battery = false;
            try { battery = SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Offline; } catch { }
            if (battery) return new Caps { Fps = 30, Height = 1080, Kbps = 10000, MemMB = 768, FfPri = 1, EcoIdle = true, Trim = true, MemLow = true, Why = "균형 · 배터리 사용 중" };
            if (!hardwareEncoder) return new Caps { Fps = 60, Height = 1080, Kbps = 12000, FfPri = 1, Trim = true, Why = "균형 · CPU 인코더" };
            return new Caps { FfPri = userPri, EcoIdle = true, Trim = true, Why = "균형" };
        }

        /// <summary>버퍼를 켤 때: 설정 사본에 상한을 씌운다</summary>
        public static AppSettings Apply(AppSettings s, bool hardwareEncoder)
        {
            var c = Compute(s, hardwareEncoder);
            var parts = new List<string>();
            if (c.Fps > 0 && s.Fps > c.Fps) { s.Fps = c.Fps; s.FpsNtsc = false; parts.Add(c.Fps + "fps"); }
            if (c.Height > 0 && (s.OutputHeight == 0 || s.OutputHeight > c.Height)) { s.OutputHeight = c.Height; parts.Add(c.Height + "p"); }
            if (c.Kbps > 0) { s.ResCapKbps = c.Kbps; parts.Add("최대 " + (c.Kbps / 1000.0).ToString("0.#") + "Mbps"); }
            if (c.MemMB > 0 && s.MaxMemoryMB > c.MemMB) { s.MaxMemoryMB = c.MemMB; parts.Add("메모리 " + c.MemMB + "MB"); }
            if (c.Speed >= 0 && (int)s.Preset != c.Speed) { s.Preset = (SpeedPreset)c.Speed; parts.Add("인코더 " + (c.Speed == 0 ? "가장 빠르게" : c.Speed == 1 ? "균형" : "품질")); }
            if (c.Cbr && s.Rate != RateMode.Cbr) { s.Rate = RateMode.Cbr; parts.Add("CBR"); }
            s.FfPriLevel = c.FfPri; s.FfGpuLevel = c.GpuPri; s.FfCores = c.Cores; s.FfMemLow = c.MemLow;
            parts.Add("녹화 CPU " + SystemTuning.PriorityNames[c.FfPri] + " · GPU " + SystemTuning.PriorityNames[c.GpuPri]);
            if (c.Cores != "auto" && SystemTuning.IsHybrid) parts.Add(c.Cores == "efficient" ? "E 코어" : "P 코어");
            if (c.Timer) parts.Add("1ms 타이머");
            if (c.Power != "keep") parts.Add("전원 " + SystemTuning.PowerNames[Array.IndexOf(SystemTuning.PowerModes, c.Power)]);
            UseMmcss = c.Mmcss;
            LastNote = c.Why + ": " + string.Join(" · ", parts);
            Log.Write("성능 프리셋 " + LastNote);
            return s;
        }

        /// <summary>녹화(FFmpeg) 프로세스를 띄운 직후: CPU · GPU 우선순위, 코어, 메모리 우선순위</summary>
        public static void ApplyEncoder(Process p, AppSettings s)
        {
            if (p == null) return;
            try
            {
                SystemTuning.SetCpuPriority(p, s.FfPriLevel < 0 ? 2 : s.FfPriLevel);
                IntPtr h = p.Handle;
                if (s.FfGpuLevel >= 0 && s.FfGpuLevel != 2)
                {
                    // 프로세스가 GPU 장치를 만든 뒤에야 받아 준다 (바로 하면 STATUS_INVALID_PARAMETER) → 몇 초 동안 다시 시도
                    int lvl = s.FfGpuLevel;
                    System.Threading.Tasks.Task.Run(() =>
                    {
                        for (int i = 0; i < 20; i++)
                        {
                            try { if (p.HasExited) return; } catch { return; }
                            if (SystemTuning.SetGpuPriority(h, lvl)) { Log.Write("녹화 GPU 우선순위: " + SystemTuning.PriorityNames[lvl]); return; }
                            System.Threading.Thread.Sleep(500);
                        }
                        Log.Write("녹화 GPU 우선순위를 바꾸지 못했습니다");
                    });
                }
                if (!string.IsNullOrEmpty(s.FfCores) && s.FfCores != "auto") SystemTuning.SetCores(h, s.FfCores);
                if (s.FfMemLow) SystemTuning.SetMemoryPriority(h, true);
            }
            catch { }
        }

        // ── ReNow 자신: 우선순위 · 코어 · 효율 모드 · 타이머 · 전원 관리 · 메모리 반납 ──

        static bool? _eco;
        static int _selfPri = -1;
        static string _cores, _powerNote;
        static DateTime _trimmed = DateTime.MinValue;

        /// <summary>전원 관리 결과 메시지 (실패 · 대체 이유)</summary>
        public static string PowerNote => _powerNote;

        /// <summary>2초마다 (TrayApp 타이머). 녹화(오디오 캡처) 중에는 효율 모드를 쓰지 않는다 → 소리 끊김 방지</summary>
        public static void Tick(AppSettings s, bool recording, bool windowOpen)
        {
            var c = Compute(s, true);
            using (var me = Process.GetCurrentProcess())
            {
                bool eco = c.EcoIdle && !recording && !windowOpen;
                if (_eco != eco) { _eco = eco; SystemTuning.SetEco(me.Handle, eco); }
                if (_selfPri != c.SelfPri) { _selfPri = c.SelfPri; SystemTuning.SetCpuPriority(me, c.SelfPri); }
                if (_cores != c.Cores) { _cores = c.Cores; SystemTuning.SetCores(me.Handle, c.Cores); }
            }
            SystemTuning.SetTimer(c.Timer && recording);
            string want = recording ? c.Power : "keep";
            if (want != SystemTuning.PowerApplied)
            {
                string r = SystemTuning.SetPower(want);
                _powerNote = r;
                Log.Write("전원 관리: " + (want == "keep" ? "원래대로" : SystemTuning.PowerNames[Array.IndexOf(SystemTuning.PowerModes, want)]) + (r != null ? " (" + r + ")" : ""));
            }
            // 녹화 중에는 리플레이 버퍼가 메모리에 있으므로 반납하지 않는다 (디스크로 밀려나면 저장이 느려짐)
            if (c.Trim && !windowOpen && !recording && (DateTime.UtcNow - _trimmed).TotalSeconds > 120)
            {
                _trimmed = DateTime.UtcNow;
                SystemTuning.Trim();
            }
        }

        /// <summary>앱이 끝날 때: 바꾼 시스템 설정을 되돌린다</summary>
        public static void Shutdown()
        {
            try { SystemTuning.SetTimer(false); SystemTuning.RestorePower(); } catch { }
        }
    }
}
