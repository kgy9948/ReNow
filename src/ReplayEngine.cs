using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ReplayLite
{
    public enum EngineState { Stopped, Waiting, Starting, Buffering, Error }

    public sealed class SaveResult
    {
        public bool Ok;
        public string Path;
        public string Message;
        public double Seconds;
        public string Tag;
        public string Target;
        /// <summary>녹화: 달린 킬 책갈피 수</summary>
        public int Marks;
        /// <summary>영상의 끝이 실제로 언제였는지 (비어 있으면 저장한 때)</summary>
        public DateTime? EndUtc;
        /// <summary>한 번에 저장했지만 나뉜 파일들 (그 사이에 화면 크기 · 게임이 바뀌어 한 영상으로 이을 수 없음)</summary>
        public System.Collections.Generic.List<SaveResult> More = new System.Collections.Generic.List<SaveResult>();
        /// <summary>저장은 됐지만 꼭 알려야 함 (다른 폴더에 저장함)</summary>
        public bool Warn;
        /// <summary>저장하지 못한 장면 (붙들어 둠 → 되감아 고르기에서 다시 저장)</summary>
        public System.Collections.Generic.List<HeldReel> Kept;
    }

    /// <summary>붙들어 둔 버퍼 (잡아 두기 · 되감아 고르기)</summary>
    public sealed class HeldReel
    {
        public Reel Reel; public string Target, Encoder; public DateTime At;
        /// <summary>저장에 실패해 붙들어 둔 것</summary>
        public bool Failed;
        public string Label => At.ToString("HH:mm:ss") + (string.IsNullOrEmpty(Target) ? "" : " · " + Target) + " · " + I18n.T($"{Reel.Seconds:0}초");
    }

    /// <summary>
    /// 캡처/인코딩 파이프라인:
    ///   gfxcapture(Windows.Graphics.Capture, GPU) → 하드웨어/소프트웨어 인코더 → MPEG-TS(stdout)
    ///   → ReplayBuffer(메모리 링 버퍼)
    /// 저장 시: 버퍼 스냅샷 → ffmpeg -c copy 로 mp4/mkv/mov 리먹스(재인코딩 없음, 수백 ms).
    /// </summary>
    public sealed class ReplayEngine : IDisposable
    {
        public event Action StateChanged;
        public event Action<SaveResult> ClipSaved;

        public EngineState State { get; private set; } = EngineState.Stopped;
        public string StatusText { get; private set; } = "중지됨";
        public string LastError { get; private set; } = "";
        public string ActiveEncoder { get; private set; } = "";
        public int ActiveBitrateKbps { get; private set; }
        public string ActiveResolution { get; private set; } = "";
        public string ActiveAudio { get; private set; } = "";
        public string TargetName { get; private set; } = "";
        public int TargetPid { get; private set; }
        public bool TargetIsGame { get; private set; }
        public bool TargetNeedsAdmin { get; private set; }
        public readonly ReplayBuffer Buffer = new ReplayBuffer();

        AppSettings _s;
        Encoders.ProbeResult _probe = new Encoders.ProbeResult();
        Thread _thread;
        volatile bool _stop, _switch;
        Process _proc;
        readonly object _procLock = new object();
        readonly AutoResetEvent _wake = new AutoResetEvent(false);
        readonly Dictionary<string, int> _workingVariant = new Dictionary<string, int>();
        EncoderDef _encoder;

        public bool Running => _thread != null;
        public AppSettings CurrentSettings => _s;

        public void UpdateProbe(Encoders.ProbeResult p) { _probe = p ?? new Encoders.ProbeResult(); }

        public static string FindFfmpeg(AppSettings s)
        {
            var cands = new List<string>();
            if (!string.IsNullOrWhiteSpace(s.FfmpegPath)) cands.Add(s.FfmpegPath.Trim('"', ' '));
            string exeDir = AppDomain.CurrentDomain.BaseDirectory;
            cands.Add(Path.Combine(exeDir, "ffmpeg.exe"));
            cands.Add(Path.Combine(exeDir, "ffmpeg", "bin", "ffmpeg.exe"));
            cands.Add(Path.Combine(exeDir, "ffmpeg", "ffmpeg.exe"));
            cands.Add(Path.Combine(FfmpegDownloader.InstallDir, "ffmpeg.exe"));
            foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
            {
                try { if (dir.Length > 0) cands.Add(Path.Combine(dir.Trim('"'), "ffmpeg.exe")); } catch { }
            }
            return cands.FirstOrDefault(File.Exists);
        }

        public void Start(AppSettings settings)
        {
            Stop();
            _s = settings.Clone();
            bool hw = true;
            try { hw = Encoders.Resolve(_s.Encoder, _probe.Available, _s.Codec).Hardware; } catch { }
            ResourceLimits.Apply(_s, hw);
            Buffer.WindowSeconds = Math.Max(5, _s.ReplaySeconds + Math.Max(0, _s.SaveDelaySec));   // 저장 지연만큼 더 담아 둠
            Buffer.CutMode = _s.CutAfterSave;
            Buffer.MaxBytes = Math.Max(64, _s.MaxMemoryMB) * 1024L * 1024L;
            _stop = false;
            _thread = new Thread(Loop) { IsBackground = true, Name = "ReplayEngine" };
            _thread.Start();
        }

        /// <summary>녹화를 끊지 않고 바꿀 수 있는 것 (길이 · 저장 방식 · 음량)</summary>
        public void UpdateLive(AppSettings s)
        {
            Buffer.WindowSeconds = Math.Max(5, s.ReplaySeconds + Math.Max(0, s.SaveDelaySec)); Buffer.CutMode = s.CutAfterSave; RecMixer.Apply();
        }

        public void Stop()
        {
            if (_thread == null) return;
            _stop = true;
            _wake.Set();
            KillProcess();
            _thread.Join(5000);
            _thread = null;
            Buffer.EndSession();
            SetState(EngineState.Stopped, "일시정지됨");
        }

        public void Dispose() => Stop();

        void SetState(EngineState st, string text)
        {
            State = st;
            StatusText = text;
            try { StateChanged?.Invoke(); } catch { }
        }

        void KillProcess()
        {
            lock (_procLock)
            {
                try { if (_proc != null && !_proc.HasExited) _proc.Kill(); } catch { }
            }
        }

        /// <summary>대상이 바뀌어 일부러 다시 시작: 실패로 세지 않고 바로 이어 간다</summary>
        void Switch(string why) { Log.Write(why); _switch = true; KillProcess(); }

        bool Sleep(int ms) { _wake.WaitOne(ms); return !_stop; }

        // ─────────────────────────────────────────────────────────────
        void Loop()
        {
            // 준비하다 난 뜻밖의 오류로 앱이 통째로 꺼지지 않게: 적어 두고 다시 시작한다
            while (!_stop)
                try { Run(); return; }
                catch (Exception ex) { Log.Write("녹화 준비 중 오류: " + ex); LastError = ex.Message; SetState(EngineState.Error, "캡처 시작 실패\n" + ex.Message); if (!Sleep(3000)) return; }
        }

        void Run()
        {
            try { Native.SetThreadDpiAwarenessContext(Native.DPI_PER_MONITOR_V2); } catch { }
            int failures = 0;
            int variant = -1;

            while (!_stop)
            {
                string ffmpeg = FindFfmpeg(_s);
                if (ffmpeg == null)
                {
                    SetState(EngineState.Error, "FFmpeg를 찾을 수 없습니다 (설정 › 일반에서 지정/다운로드)");
                    if (!Sleep(3000)) break;
                    continue;
                }
                if (!_probe.HasGfxCapture && _probe.Version.Length > 0)
                {
                    SetState(EngineState.Error, "FFmpeg 8.1 이상이 필요합니다 (gfxcapture 미지원 버전)");
                    if (!Sleep(5000)) break;
                    continue;
                }

                // ── 캡처 대상 결정 ──
                string src; int srcW, srcH;
                IntPtr watchHwnd = IntPtr.Zero;      // 자동 감지 모드: 이 창이 바뀌면 재시작
                bool autoMonitor = false;
                string targetExe = null;             // 화면 인식용: 녹화하는 게임의 실행 파일
                if (_s.Target == TargetKind.AutoGame)
                {
                    var g = GameDetector.FindGame(_s);
                    if (g == null && !_s.AutoGameFallbackMonitor)
                    {
                        TargetName = ""; TargetPid = 0; TargetIsGame = false;
                        SetState(EngineState.Waiting, "게임 실행을 기다리는 중… (자동 감지)");
                        if (!Sleep(2000)) break;
                        continue;
                    }
                    if (g != null)
                    {
                        src = "hwnd=" + g.Hwnd.ToInt64().ToString(CultureInfo.InvariantCulture);
                        WindowEnumerator.GetClientSize(g.Hwnd, out srcW, out srcH);
                        TargetName = g.DisplayName; TargetPid = g.Pid; TargetIsGame = true; targetExe = g.ExeName;
                        TargetNeedsAdmin = g.NeedsAdmin;
                        watchHwnd = g.Hwnd;
                    }
                    else
                    {
                        if (!MonitorSource(out src, out srcW, out srcH)) { if (!Sleep(3000)) break; continue; }
                        autoMonitor = true;
                    }
                }
                else if (_s.Target == TargetKind.Monitor)
                {
                    if (!MonitorSource(out src, out srcW, out srcH)) { if (!Sleep(3000)) break; continue; }
                }
                else if (_s.Target == TargetKind.Device)
                {
                    if (string.IsNullOrEmpty(_s.VideoDevice))
                    {
                        TargetName = ""; TargetPid = 0;
                        SetState(EngineState.Waiting, "캡처보드 · 웹캠을 고르세요");
                        if (!Sleep(2000)) break;
                        continue;
                    }
                    src = "device";
                    VideoDevices.Size(_s, out srcW, out srcH);
                    _s.TenBit = false; _s.Hdr = false;    // 장치 영상은 8비트
                    TargetName = _s.VideoDevice; TargetPid = 0; TargetIsGame = false; TargetNeedsAdmin = false;
                }
                else
                {
                    var w = WindowEnumerator.FindTarget(_s);
                    string want = _s.Match == MatchMode.Exe ? _s.WindowExe : _s.WindowTitle;
                    if (w == null)
                    {
                        TargetName = string.IsNullOrEmpty(want) ? "" : (_s.Match == MatchMode.Exe ? Path.GetFileNameWithoutExtension(want) : want);
                        TargetPid = 0;
                        SetState(EngineState.Waiting, string.IsNullOrEmpty(want) ? "캡처할 창을 선택하세요" : $"'{want}' 실행을 기다리는 중…");
                        if (!Sleep(2000)) break;
                        continue;
                    }
                    src = "hwnd=" + w.Hwnd.ToInt64().ToString(CultureInfo.InvariantCulture);
                    watchHwnd = w.Hwnd;
                    WindowEnumerator.GetClientSize(w.Hwnd, out srcW, out srcH);
                    TargetName = _s.Match == MatchMode.Exe ? w.DisplayName : w.Title;
                    TargetPid = w.Pid;
                    TargetIsGame = GameDetector.IsGame(w, _s); targetExe = w.ExeName;
                    TargetNeedsAdmin = w.NeedsAdmin;
                }

                // ── 인코더/파이프라인 ──
                _encoder = Encoders.Resolve(_s.Encoder, _probe.Available, _s.Codec);
                int variants = Encoders.VariantCount(_encoder, _s.ZeroCopy);
                if (variant < 0) variant = _workingVariant.TryGetValue(_encoder.Id, out int v) ? v : 0;
                if (variant >= variants) variant = variants - 1;

                AudioPipeSource.AdvanceSec = Math.Max(-1000, Math.Min(1000, _s.AudioSyncMs)) / 1000.0;
                string runName = "ReNow_" + Process.GetCurrentProcess().Id + "_" + Environment.TickCount;
                var audio = BuildAudio(runName);
                foreach (var a in audio) a.Spec.Gain = RecMixer.GainFor(a.Spec, _s);
                // 영상 시계: 오디오를 영상 0초에 맞춘다 (소리 밀림 방지)
                var vclock = audio.Count > 0 && !VideoClock.Disabled ? new VideoClock(runName + "_vclk") : null;
                foreach (var a in audio) a.Clock = vclock;
                _clockFilter = vclock?.Filter ?? "";
                _preview = _s.Preview ? new PreviewPipe(runName + "_prev") : null;
                // 화면 인식: 정의가 완성된 게임을 녹화할 때만 (정의가 없으면 갈래도 만들지 않음)
                _screen = _s.LayoutActive ? null : ScreenDef.For(_s, targetExe, srcW, srcH);
                if (_screen != null) { var rd = new ScreenReader(_screen, (t, sp) => ScreenEvent?.Invoke(t, sp), null, GameDef.Get(_screen.Id)?.Clip(_s).Length ?? 0); _screenPipe = new PreviewPipe(runName + "_scr", rd.Jpeg); }

                // 레이아웃: 화면 · 카메라를 따로 받아 합성기가 한 화면으로 만들고, 인코더에는 그 결과만 보낸다
                bool lay = _s.LayoutActive;
                Compositor comp = null;
                Encoders.OutputSize(_s, srcW, srcH, out int outW, out int outH);
                if (lay)
                {
                    _s.Layout.Normalize();
                    _s.TenBit = false; _s.Hdr = false;   // 합성은 8비트
                    var cv = LayoutMath.Canvas(_s.Layout, srcW, srcH, _s.OutputHeight);
                    outW = cv.Width; outH = cv.Height;
                    _clockFilter = "";                   // 영상 0초는 합성기가 정함
                    variants = 1; variant = 0;
                    comp = new Compositor(ffmpeg, runName + "_comp", _s, cv, src, srcW, srcH);
                    comp.MainEnded += KillProcess;
                }
                ActiveBitrateKbps = Encoders.EffectiveBitrate(_s, outW, outH, _encoder.Codec);
                if (_s.ResCapKbps > 0) ActiveBitrateKbps = Math.Min(ActiveBitrateKbps, _s.ResCapKbps);
                ActiveResolution = outW > 0 ? $"{outW}×{outH}@{_s.FpsLabel}" : "";
                string args = lay ? BuildArgs(src, outW, outH, variant, audio, comp) : BuildArgs(src, srcW, srcH, variant, audio);
                bool zero = _s.ZeroCopy && variant == 0 && _encoder.Family != EncoderFamily.Amf;
                ActiveEncoder = _encoder.Display + (lay ? " · 레이아웃" : zero ? " · GPU 직결" : (_encoder.Hardware ? " · 호환 모드" : ""))
                                + (Encoders.Wants10Bit(_s, _encoder) ? (_s.Hdr ? " · HDR" : " · 10bit") : "");
                ActiveAudio = string.Join(" + ", audio.Select(a => a.Spec.Label));
                Log.Write("FFmpeg 시작: " + args);

                SetState(EngineState.Starting, "시작 중… (" + TargetName + ")");
                var stderr = new Queue<string>();
                long received = 0;
                var sw = Stopwatch.StartNew();
                Timer watcher = null, sizeWatcher = null, starve = null;
                try
                {
                    if (comp != null) { comp.Open(() => _stop); if (_stop) break; }
                    else vclock?.Start();
                    _preview?.Start(); _screenPipe?.Start();
                    foreach (var a in audio) a.Start();
                    comp?.Start(vclock);
                    RecMixer.Attach(audio);
                    var psi = new ProcessStartInfo(ffmpeg, args)
                    {
                        UseShellExecute = false, CreateNoWindow = true,
                        RedirectStandardOutput = true, RedirectStandardError = true,
                        StandardErrorEncoding = Encoding.UTF8
                    };
                    Process p;
                    lock (_procLock)
                    {
                        if (_stop) break;
                        p = _proc = Process.Start(psi);
                    }
                    Native.AttachToKillJob(p.Handle);
                    ResourceLimits.ApplyEncoder(p, _s);   // 성능 프리셋: CPU · GPU 우선순위, 코어, 메모리 우선순위
                    p.ErrorDataReceived += (o, e) =>
                    {
                        if (e.Data == null) return;
                        lock (stderr) { stderr.Enqueue(e.Data); while (stderr.Count > 30) stderr.Dequeue(); }
                    };
                    p.BeginErrorReadLine();

                    // CPU 가 꽉 찬 PC 에서 낮은 우선순위의 녹화가 한 장도 못 만드는 일이 있었다 → 5초 동안 아무것도 안 들어오면 보통으로 올린다
                    long seen = -1; bool raised = false;
                    starve = new Timer(_ =>
                    {
                        try { long r = Interlocked.Read(ref received); if (r == seen && !raised) { raised = true; p.Refresh(); if (p.PriorityClass == ProcessPriorityClass.BelowNormal || p.PriorityClass == ProcessPriorityClass.Idle) { p.PriorityClass = ProcessPriorityClass.Normal; Log.Write("녹화가 CPU 를 받지 못해 우선순위를 보통으로 올림"); } } seen = r; }
                        catch { }
                    }, null, 2500, 5000);

                    // 자동 감지: 다른 게임이 앞으로 오거나 게임이 새로 켜지면 파이프라인 재시작
                    if (_s.Target == TargetKind.AutoGame)
                    {
                        watcher = new Timer(_ =>
                        {
                            try
                            {
                                var g = GameDetector.FindGame(_s);
                                bool changed = autoMonitor ? g != null : (g == null ? !Native.IsWindow(watchHwnd) : g.Hwnd != watchHwnd);
                                if (changed) Switch("자동 감지: 대상 변경 → 재시작");
                            }
                            catch { }
                        }, null, 3000, 3000);
                    }

                    // 창 하나를 녹화 중: 그 창이 닫히면(게임 · 프로그램 종료, 다시 실행) 빈 화면을 계속 모으지 않고 다시 찾기
                    else if (_s.Target == TargetKind.Window && watchHwnd != IntPtr.Zero)
                    {
                        watcher = new Timer(_ =>
                        {
                            try { if (!Native.IsWindow(watchHwnd)) Switch("녹화하던 창이 닫힘 → 다시 찾기"); }
                            catch { }
                        }, null, 2000, 2000);
                    }

                    // 창 · 모니터 크기가 바뀌면 (두 번 연속 같은 새 크기): 레이아웃은 화면 소스만 새 비율로, 아니면 새 크기로 다시 시작.
                    // 그냥 두면 처음 크기 그대로라 게임 해상도를 바꾼 뒤로는 화면이 잘리거나 작게 녹화됐다. 앞부분은 저장할 때 함께 들어간다 (TakeSnapshots)
                    if (_s.Target != TargetKind.Device)
                    {
                        int lw = srcW, lh = srcH, w0 = srcW, h0 = srcH, mon = _s.MonitorIndex; IntPtr hw = watchHwnd;
                        sizeWatcher = new Timer(_ =>
                        {
                            try
                            {
                                int w, h;
                                if (hw != IntPtr.Zero) { if (Native.IsIconic(hw)) return; WindowEnumerator.GetClientSize(hw, out w, out h); }
                                else { var ms = WindowEnumerator.GetMonitors(); var m = ms.FirstOrDefault(x => x.Index == mon) ?? ms.FirstOrDefault(); if (m == null) return; w = m.Width; h = m.Height; }
                                if (comp == null) { if (w == lw && h == lh && w >= 64 && h >= 64 && w0 > 0 && (w != w0 || h != h0)) { w0 = w; h0 = h; Switch($"화면 크기가 바뀜: {srcW}×{srcH} → {w}×{h} → 재시작"); } }
                                else if (w == lw && h == lh) comp.ResizeMain(w, h);
                                lw = w; lh = h;
                            }
                            catch { }
                        }, null, 1000, 1000);
                    }

                    // 형식이 같은 세션끼리는 저장할 때 한 파일로 이어진다
                    Buffer.BeginSession(string.Join("|", _encoder.Id, outW + "x" + outH, _s.FpsRational, _s.Profile, _s.BFrames, Encoders.Wants10Bit(_s, _encoder), _s.Hdr, _s.FullRange, audio.Count == 0 ? 0 : _s.MultiTrack && audio.Any(x => x.Spec.IsMic) && audio.Any(x => !x.Spec.IsMic) ? 3 : 1), TargetName, _encoder.Short);
                    var stdout = p.StandardOutput.BaseStream;
                    var buf = new byte[188 * 512];
                    int n;
                    while ((n = stdout.Read(buf, 0, buf.Length)) > 0)
                    {
                        Buffer.Write(buf, 0, n);
                        if (received == 0)
                        {
                            failures = 0;
                            _workingVariant[_encoder.Id] = variant;
                            SetState(EngineState.Buffering, "리플레이 버퍼 동작 중 · " + TargetName);
                        }
                        received += n;
                    }
                    p.WaitForExit(3000);
                }
                catch (Exception ex)
                {
                    lock (stderr) stderr.Enqueue(ex.Message);
                }
                finally
                {
                    watcher?.Dispose(); sizeWatcher?.Dispose(); starve?.Dispose();
                    comp?.Dispose();
                    Buffer.EndSession();
                    RecMixer.Detach(audio);
                    foreach (var a in audio) a.Dispose();
                    vclock?.Dispose();
                    _preview?.Dispose(); _preview = null;
                    _screenPipe?.Dispose(); _screenPipe = null; _screen = null;
                    lock (_procLock) { try { _proc?.Dispose(); } catch { } _proc = null; }
                }

                if (_stop) break;
                if (_switch)
                {
                    _switch = false;
                    if (received > 0) { SetState(EngineState.Waiting, "대상이 바뀌었거나 닫혔습니다. 다시 연결 중…"); if (!Sleep(200)) break; continue; }
                }

                string errText;
                lock (stderr) errText = string.Join("\n", stderr);
                if (errText.Length > 0) Log.Write("FFmpeg 종료 메시지:\n" + errText);
                if (received == 0 && vclock != null && errText.IndexOf("Parsed_metadata", StringComparison.Ordinal) >= 0)
                {
                    Log.Write("영상 시계를 쓸 수 없어 끕니다 (이 FFmpeg 에서 metadata 필터 실패)");
                    VideoClock.Disabled = true;
                    continue;
                }

                if (received > 0 && sw.Elapsed.TotalSeconds > 5)
                {
                    // 정상 동작하다 끊김 (게임 종료/창 닫힘/대상 변경 등) → 바로 재시도
                    SetState(EngineState.Waiting, "대상이 바뀌었거나 닫혔습니다. 다시 연결 중…");
                    if (!Sleep(1500)) break;
                    continue;
                }

                // 시작 실패
                if (variant + 1 < variants)
                {
                    Log.Write($"파이프라인 {variant} 실패 → 호환 모드로 재시도");
                    variant++;
                    continue;
                }

                failures++;
                LastError = LastLines(errText, 3);
                string hint = "";
                if (errText.IndexOf("0x80070005", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    errText.IndexOf("Access", StringComparison.OrdinalIgnoreCase) >= 0 || TargetNeedsAdmin)
                    hint = " — 관리자 권한으로 다시 실행해 보세요";
                SetState(EngineState.Error, "캡처 시작 실패" + hint + (LastError.Length > 0 ? "\n" + LastError : ""));
                variant = 0;
                if (!Sleep(Math.Min(30000, 3000 * failures))) break;
            }
        }

        /// <summary>편집 화면용: 지금 설정이면 무엇을 녹화하게 되는지 (모니터 · 창만, 없으면 false)</summary>
        public static bool ResolveScreen(AppSettings s, out string src, out int w, out int h, out string name)
        {
            src = null; w = h = 0; name = "";
            WindowInfo win = s.Target == TargetKind.AutoGame ? GameDetector.FindGame(s) : s.Target == TargetKind.Window ? WindowEnumerator.FindTarget(s) : null;
            if (win != null)
            {
                src = "hwnd=" + win.Hwnd.ToInt64().ToString(CultureInfo.InvariantCulture);
                WindowEnumerator.GetClientSize(win.Hwnd, out w, out h);
                name = win.DisplayName;
                return w > 0 && h > 0;
            }
            if (s.Target == TargetKind.Window || s.Target == TargetKind.Device) return false;
            var mons = WindowEnumerator.GetMonitors();
            var m = mons.FirstOrDefault(x => x.Index == s.MonitorIndex) ?? mons.FirstOrDefault();
            if (m == null) return false;
            src = "monitor_idx=" + m.Index; w = m.Width; h = m.Height; name = "Display" + (m.Index + 1);
            return true;
        }

        bool MonitorSource(out string src, out int w, out int h)
        {
            var mons = WindowEnumerator.GetMonitors();
            var m = mons.FirstOrDefault(x => x.Index == _s.MonitorIndex) ?? mons.FirstOrDefault();
            src = null; w = h = 0;
            if (m == null) { SetState(EngineState.Error, "모니터를 찾을 수 없습니다"); return false; }
            src = "monitor_idx=" + m.Index;
            w = m.Width; h = m.Height;
            TargetName = "Display" + (m.Index + 1);
            TargetPid = 0; TargetIsGame = false;
            TargetNeedsAdmin = false;
            return true;
        }

        // ─────────────────────────────────────────────────────────────
        //  오디오 구성: 시스템 소리(장치/앱) + 마이크
        // ─────────────────────────────────────────────────────────────
        List<AudioPipeSource> BuildAudio(string runName)
        {
            var list = new List<AudioPipeSource>();
            float dg = Math.Max(0, Math.Min(400, _s.DesktopVolume)) / 100f;
            float mg = Math.Max(0, Math.Min(400, _s.MicVolume)) / 100f;
            if (_s.DesktopAudio)
            {
                var apps = (_s.AudioApps ?? "").Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
                switch (_s.DesktopMode)
                {
                    case DesktopAudioMode.Device:
                        list.Add(new AudioPipeSource(runName + "_desk", new AudioSpec { Kind = AudioKind.Loopback, DeviceId = _s.DesktopDeviceId ?? "", Label = "출력 장치", Gain = dg }));
                        break;
                    case DesktopAudioMode.TargetApp:
                        if (TargetPid > 0 && AudioDevices.ProcessLoopbackSupported)
                        {
                            int pid = TargetPid;
                            list.Add(new AudioPipeSource(runName + "_game", new AudioSpec { Kind = AudioKind.ProcessInclude, PidProvider = () => pid, AppExe = TargetName, Label = "게임 소리(" + TargetName + ")", Gain = dg }));
                        }
                        else list.Add(new AudioPipeSource(runName + "_desk", new AudioSpec { Kind = AudioKind.Loopback, Label = "시스템 소리", Gain = dg }));
                        break;
                    case DesktopAudioMode.SelectedApps:
                        int i = 0;
                        foreach (var exe in apps.Take(6))
                            list.Add(new AudioPipeSource(runName + "_app" + (i++), new AudioSpec { Kind = AudioKind.ProcessInclude, AppExe = exe, Label = Path.GetFileNameWithoutExtension(exe), Gain = dg }));
                        if (list.Count == 0) list.Add(new AudioPipeSource(runName + "_desk", new AudioSpec { Kind = AudioKind.Loopback, Label = "시스템 소리", Gain = dg }));
                        break;
                    case DesktopAudioMode.ExcludeApp:
                        if (apps.Count > 0)
                            list.Add(new AudioPipeSource(runName + "_excl", new AudioSpec { Kind = AudioKind.ProcessExclude, AppExe = apps[0], Label = "시스템 소리(" + Path.GetFileNameWithoutExtension(apps[0]) + " 제외)", Gain = dg }));
                        else list.Add(new AudioPipeSource(runName + "_desk", new AudioSpec { Kind = AudioKind.Loopback, Label = "시스템 소리", Gain = dg }));
                        break;
                    default:
                        list.Add(new AudioPipeSource(runName + "_desk", new AudioSpec { Kind = AudioKind.Loopback, Label = "시스템 소리", Gain = dg }));
                        break;
                }
            }
            if (_s.LayoutActive && !string.IsNullOrEmpty(_s.LayoutCam) && !string.IsNullOrEmpty(_s.LayoutCamAudioId) && _s.Layout.Get(LayoutItem.Cam)?.Hidden == false
                && !(_s.Target == TargetKind.Device && _s.DeviceAudioId == _s.LayoutCamAudioId))
                list.Add(new AudioPipeSource(runName + "_cam", new AudioSpec { Kind = AudioKind.Input, DeviceId = _s.LayoutCamAudioId, Label = "캡처보드 소리", Gain = dg }));
            if (_s.Target == TargetKind.Device && !string.IsNullOrEmpty(_s.DeviceAudioId))
                list.Add(new AudioPipeSource(runName + "_dev", new AudioSpec { Kind = AudioKind.Input, DeviceId = _s.DeviceAudioId, Label = "캡처보드 소리", Gain = dg }));
            if (_s.Microphone)
                list.Add(new AudioPipeSource(runName + "_mic", new AudioSpec { Kind = AudioKind.Microphone, DeviceId = _s.MicDeviceId ?? "", Label = "마이크", Gain = mg }));
            return list;
        }

        static string LastLines(string s, int n)
        {
            var lines = s.Split('\n').Where(l => l.Trim().Length > 0).ToArray();
            return string.Join("\n", lines.Skip(Math.Max(0, lines.Length - n)));
        }

        string _clockFilter = "";
        PreviewPipe _preview, _screenPipe;
        ScreenDef _screen;
        /// <summary>녹화 화면에서 알아낸 이벤트 (태그, 저장할 구간)</summary>
        public event Action<string, ClipSpan> ScreenEvent;
        string BuildArgs(string src, int srcW, int srcH, int variant, List<AudioPipeSource> audio, Compositor comp = null)
        {
            var inv = CultureInfo.InvariantCulture;
            bool dev = _s.Target == TargetKind.Device || comp != null;
            bool ten = !dev && Encoders.Wants10Bit(_s, _encoder);
            var g = new List<string> { src };
            g.Add("capture_cursor=" + (_s.CaptureCursor ? "1" : "0"));
            g.Add("max_framerate=" + (_s.Fps >= 10 ? _s.FpsRational : "10"));
            if (ten) g.Add("output_fmt=10bit");

            Encoders.OutputSize(_s, srcW, srcH, out int ow, out int oh);
            if (oh != srcH && ow > 0)
            {
                g.Add("width=" + ow.ToString(inv));
                g.Add("height=" + oh.ToString(inv));
                g.Add("resize_mode=scale_aspect");
            }
            else
            {
                g.Add("width=-2");   // 인코더 요구사항(짝수 해상도)에 맞춰 내림
                g.Add("height=-2");
                // 크기가 바뀐 뒤 다시 시작하기까지 1~2초 동안 화면이 잘리지 않게 (홀수 크기는 1픽셀 늘리면 흐려지므로 그대로)
                if (srcW > 0 && srcW % 2 == 0 && srcH % 2 == 0) g.Add("resize_mode=scale_aspect");
            }
            if (_probe.HasDupFrames) g.Add("dup_frames=1");
            string gfx = "gfxcapture=" + string.Join(":", g) + _clockFilter;

            var sb = new StringBuilder();
            sb.Append("-hide_banner -nostdin -nostats -loglevel warning -y ");   // -y: 미리 보기 파이프(이미 있는 파일로 보임)를 그대로 씀
            // 주의: -use_wallclock_as_timestamps 는 FFmpeg 8.x 에서 절대 시각(1.7e9초)이 그대로 들어가 오디오 패킷이 하나도 기록되지 않음.
            //       파이프 쪽에서 무음을 채워 실시간 연속성을 보장하므로 샘플 수 기반 타임스탬프로 충분하다.
            foreach (var a in audio)
                sb.Append("-thread_queue_size 1024 -f f32le -ar 48000 -ch_layout stereo -i \"")
                  .Append(a.FfmpegInput).Append("\" ");

            // 영상과 오디오는 서로 다른 필터 그래프(= 서로 다른 스레드)로: 한 그래프에 두면 늦게 오는 오디오 파이프를 기다리는 동안
            // gfxcapture 프레임을 못 꺼내 캡처가 프레임을 버렸다 (실측: 소리를 켜면 60fps 창이 23fps 로 녹화됨, 끄면 45fps 그대로)
            // 미리 보기: 같은 캡처를 둘로 갈라 한쪽을 작게 · 초당 5장 JPEG 로
            string split = _preview == null && _screen == null ? "" : ",split=" + (1 + (_preview != null ? 1 : 0) + (_screen != null ? 1 : 0)) + (_preview != null ? "[pv]" : "") + (_screen != null ? "[sr]" : "") + "[vs];[vs]null";
            string vgraph;
            if (comp != null)
            {
                // 합성 결과는 이미 결과 크기 · NV12 · BT.709 · 프레임 시각이 맞춰져 있다
                vgraph = "[" + audio.Count + ":v]setparams=range=tv:color_primaries=bt709:color_trc=bt709:colorspace=bt709" + split
                       + ",format=" + (_encoder.Family == EncoderFamily.Software ? "yuv420p" : "nv12") + "[v]";
            }
            else if (dev)
            {
                // 캡처보드 · 웹캠: 오디오 파이프 다음 입력. 장치 시각을 0초부터로, 영상 시계(소리 맞춤)는 화면 캡처와 같게
                string scale = ow > 0 && oh != srcH ? ",scale=" + ow.ToString(inv) + ":" + oh.ToString(inv) : "";
                vgraph = "[" + audio.Count + ":v]setpts=PTS-STARTPTS" + _clockFilter + split + scale
                       + ",format=" + (_encoder.Family == EncoderFamily.Software ? "yuv420p" : "nv12") + "[v]";
            }
            else vgraph = Encoders.VideoChain(_encoder, variant, _s.ZeroCopy, gfx + split, ten) + "[v]";
            if (_preview != null)
                vgraph += ";[pv]fps=5," + (dev ? "" : "hwdownload,format=" + (ten ? "x2bgr10le" : "bgra") + ",")
                        + "scale=480:-2:flags=fast_bilinear,format=yuvj420p[pvo]";
            if (_screen != null) vgraph += ";[sr]" + _screen.Filter(!dev, ten ? "x2bgr10le" : "bgra") + "[sro]";
            if (comp != null) sb.Append(comp.InputArgs);
            else if (dev) sb.Append(VideoDevices.InputArgs(_s));
            var fc = new StringBuilder();

            // ── 오디오 그래프 ──
            var desk = new List<int>(); int mic = -1;
            for (int i = 0; i < audio.Count; i++) { if (audio[i].Spec.IsMic) mic = i; else desk.Add(i); }
            for (int i = 0; i < audio.Count; i++) fc.Append(i == 0 ? "" : ";").Append($"[{i}:a]aresample=async=1000[r{i}]");
            string deskLabel = null;
            if (desk.Count == 1) deskLabel = "r" + desk[0];
            else if (desk.Count > 1)
            {
                fc.Append(";");
                foreach (var i in desk) fc.Append($"[r{i}]");
                fc.Append($"amix=inputs={desk.Count}:duration=longest:dropout_transition=0:normalize=0[dmix]");
                deskLabel = "dmix";
            }
            string micLabel = mic >= 0 ? "r" + mic : null;
            var tracks = new List<KeyValuePair<string, string>>();   // (label, title)
            bool multi = _s.MultiTrack && deskLabel != null && micLabel != null;
            if (deskLabel != null && micLabel != null)
            {
                if (multi)
                {
                    fc.Append($";[{deskLabel}]asplit=2[d1][d2];[{micLabel}]asplit=2[m1][m2]");
                    fc.Append(";[d1][m1]amix=inputs=2:duration=longest:dropout_transition=0:normalize=0[amix]");
                    tracks.Add(new KeyValuePair<string, string>("amix", "전체 믹스"));
                    tracks.Add(new KeyValuePair<string, string>("d2", "시스템/게임"));
                    tracks.Add(new KeyValuePair<string, string>("m2", "마이크"));
                }
                else
                {
                    fc.Append($";[{deskLabel}][{micLabel}]amix=inputs=2:duration=longest:dropout_transition=0:normalize=0[amix]");
                    tracks.Add(new KeyValuePair<string, string>("amix", "전체 믹스"));
                }
            }
            else if (deskLabel != null) tracks.Add(new KeyValuePair<string, string>(deskLabel, "시스템/게임"));
            else if (micLabel != null) tracks.Add(new KeyValuePair<string, string>(micLabel, "마이크"));

            sb.Append("-filter_complex_threads 1 -filter_complex \"").Append(vgraph).Append("\" ");
            if (fc.Length > 0) sb.Append("-filter_complex \"").Append(fc).Append("\" ");
            sb.Append("-map \"[v]\" ");
            // PAL·NTSC 규격 프레임(25 · 29.97 · 59.94 …)을 고르면 편집 프로그램과 맞도록 고정 프레임으로 저장
            if (_s.BroadcastFps) sb.Append("-fps_mode cfr -r ").Append(_s.FpsRational).Append(' ');
            foreach (var t in tracks) sb.Append("-map \"[").Append(t.Key).Append("]\" ");
            sb.Append(Encoders.EncoderArgs(_encoder, _s, ActiveBitrateKbps));
            if (tracks.Count > 0)
            {
                sb.Append("-c:a aac -b:a ").Append(Math.Max(64, _s.AudioBitrateKbps).ToString(inv)).Append("k -ar 48000 -ac 2 ");
                for (int i = 0; i < tracks.Count; i++)
                    sb.Append($"-metadata:s:a:{i} title=\"{tracks[i].Value}\" ");
            }
            sb.Append("-max_interleave_delta 500000 -flush_packets 1 -muxdelay 0 -muxpreload 0 -f mpegts pipe:1");
            if (_preview != null) sb.Append(" -map \"[pvo]\" -c:v mjpeg -q:v 7 -f image2pipe \"").Append(_preview.Path).Append('"');
            if (_screen != null) sb.Append(" -map \"[sro]\" -c:v mjpeg -q:v 4 -f image2pipe \"").Append(_screenPipe.Path).Append('"');
            return sb.ToString();
        }

        // ─────────────────────────────────────────────────────────────
        //  저장
        // ─────────────────────────────────────────────────────────────
        /// <param name="seconds">0 = 설정한 리플레이 길이 전체, 그 외 = 최근 N초만</param>
        /// <param name="tag">파일명 뒤에 붙일 이벤트 이름 (자동 클립: PentaKill 등)</param>
        public Task<SaveResult> SaveAsync(AppSettings live, int seconds = 0, string tag = null)
        {
            long cut = Buffer.CutAt;
            var snaps = Buffer.TakeSnapshots(seconds).Where(x => x.Bytes > 0).ToList();
            if (snaps.Count > 1) { var all = snaps; snaps = snaps.Where(x => x.Seconds >= 0.3).ToList(); if (snaps.Count == 0) snaps.Add(all.Last()); }
            long cutNow = Buffer.CutAt;
            var held = snaps.Count == 0 ? null : HoldAll(Math.Max(1, (int)Math.Ceiling(snaps.Sum(x => x.Seconds) + 1)));   // 저장하지 못하면 이 장면을 붙들어 둔다 (참조만)
            var s = live.Clone();
            int count = ++live.SaveCounter;
            var now = DateTime.Now;

            return Task.Run(() => SafeSave.Count(() =>
            {
                SaveResult r;
                if (snaps.Count == 0)
                    r = new SaveResult { Ok = false, Message = s.CutAfterSave && Buffer.TotalBytes > 0
                        ? "마지막 저장 뒤로 새로 모은 영상이 없습니다 (저장 후 새로 시작 방식)"
                        : "아직 저장할 영상이 없습니다 (버퍼가 비어 있음)" };
                else
                {
                    var done = new List<SaveResult>(); string fail = null;
                    // 형식이 같은 것끼리 한 파일로
                    var groups = new List<List<ReplayBuffer.Snapshot>>();
                    foreach (var x in snaps) { if (groups.Count == 0 || groups[groups.Count - 1][0].Format != x.Format) groups.Add(new List<ReplayBuffer.Snapshot>()); groups[groups.Count - 1].Add(x); }
                    foreach (var g in groups)
                    {
                        var most = g.OrderByDescending(x => x.Seconds).First(); bool last = g == groups[groups.Count - 1]; var end = g[g.Count - 1].EndUtc;
                        string target = most.Target.Length > 0 ? most.Target : TargetName, enc = most.Encoder.Length > 0 ? most.Encoder : _encoder?.Short ?? "";
                        try { var x = SaveSnapshot(s, g, target, enc, count, last ? now : end.ToLocalTime(), tag); x.Target = target; x.Tag = tag; x.EndUtc = end; done.Add(x); }
                        catch (Exception ex) { Log.Write("저장 실패: " + ex); fail = ex.Message; }
                    }
                    if (done.Count == 0) r = new SaveResult { Ok = false };
                    else
                    {
                        r = done.OrderByDescending(x => x.Seconds).First(); done.Remove(r); r.More = done;
                        if (done.Count > 0) r.Message = Recorder.Join(r.Message, $"그 사이에 화면 크기나 녹화 대상이 바뀌어 파일 {done.Count + 1}개로 나눠 저장했습니다");
                    }
                    if (fail != null)
                    {
                        r.Message = Recorder.Join(done.Count == 0 && !r.Ok ? null : r.Message, "저장 실패: " + fail); r.Kept = held; r.Warn = true;
                        if (!r.Ok && Buffer.CutAt == cutNow) Buffer.CutAt = cut;
                    }
                }
                r.Tag = tag; r.Target = r.Target ?? TargetName; r.EndUtc = r.EndUtc ?? now.ToUniversalTime();
                if (r.Ok) try { ClipSaved?.Invoke(r); } catch { }
                return r;
            }));
        }

        /// <summary>되감아 고르기: 잡아 둔 버퍼에서 from ~ to 초만. exact = 고른 화면부터 정확히 (다시 압축), 아니면 그 앞 키프레임부터 화질 그대로</summary>
        public Task<SaveResult> SaveReelAsync(AppSettings live, HeldReel h, double from, double to, bool exact)
        {
            var s = live.Clone(); int count = ++live.SaveCounter; var now = h.Reel.Utc.ToLocalTime().AddSeconds(to);
            return Task.Run(() => SafeSave.Count(() =>
            {
                SaveResult r;
                try
                {
                    h.Reel.Range(from, to, out int a, out int b);
                    double start = exact ? from : h.Reel.Parts[a].At, lead = Math.Max(0, h.Reel.Lead(a)); string inv(double d) => d.ToString("0.####", CultureInfo.InvariantCulture);
                    string cut = exact ? $"-ss {inv(Math.Max(0, lead + from - h.Reel.Parts[a].At - ReelScan.Slack))} -t {inv(to - from)} " : $"-t {inv(lead + to - start)} ";
                    r = SaveSnapshot(s, new List<ReplayBuffer.Snapshot> { h.Reel.Snap(a, b, to - start) }, h.Target, h.Encoder, count, now, null, cut, exact);
                }
                catch (Exception ex) { Log.Write("고른 곳 저장 실패: " + ex); r = new SaveResult { Ok = false, Message = "저장 실패: " + ex.Message }; }
                r.Target = h.Target; r.EndUtc = h.Reel.Utc.AddSeconds(to);
                if (r.Ok) try { ClipSaved?.Invoke(r); } catch { }
                return r;
            }));
        }

        /// <summary>지금 버퍼를 붙들어 둔다 (비어 있으면 null)</summary>
        public HeldReel Hold(int seconds = 0) { var r = Buffer.TakeReel(seconds); return r == null || r.Seconds < 0.2 ? null : Held(r); }
        /// <summary>지금 버퍼 전부: 도중에 화면 크기 · 게임이 바뀌었으면 앞 것도 하나씩 (오래된 것부터)</summary>
        public List<HeldReel> HoldAll(int seconds = 0) => Buffer.TakeReels(seconds).Where(r => r.Seconds >= 0.2).Select(Held).ToList();
        HeldReel Held(Reel r) => new HeldReel { Reel = r, Target = r.Target.Length > 0 ? r.Target : TargetName, Encoder = r.Encoder.Length > 0 ? r.Encoder : _encoder?.Short ?? "", At = r.Utc.AddSeconds(r.Seconds).ToLocalTime() };

        public static string ClipRoot(AppSettings s) => string.IsNullOrWhiteSpace(s.SaveDirectory)
            ? Brand.VideosDir()
            : Environment.ExpandEnvironmentVariables(s.SaveDirectory);

        /// <summary>형식이 같은 조각들을 한 파일로. 고른 폴더에 쓸 수 없으면 다른 폴더에. 어디에도 못 쓰면 던진다</summary>
        static SaveResult SaveSnapshot(AppSettings s, List<ReplayBuffer.Snapshot> snaps, string target, string enc, int count, DateTime now, string tag, string cut = null, bool encode = false)
        {
            double seconds = snaps.Sum(x => x.Seconds); string safeTarget = FileNamer.Sanitize(target), ffmpeg = FindFfmpeg(s);
            string ext = (s.Extension ?? "mp4").Trim('.', ' ').ToLowerInvariant();
            if (ext != "mp4" && ext != "mkv" && ext != "mov" && ext != "ts") ext = "mp4";
            string suffix = s.FileSuffix + (string.IsNullOrEmpty(tag) ? "" : "_" + FileNamer.Sanitize(tag));
            var r = SafeSave.InFolders(s, root =>
            {
                string dir = s.SubfolderPerTarget && safeTarget.Length > 0 ? Path.Combine(root, safeTarget) : root;
                string rel = FileNamer.BuildRelativePath(s.FileNamePattern, s.FilePrefix, suffix, safeTarget, now, count, seconds, enc);
                dir = Path.Combine(dir, Path.GetDirectoryName(rel) ?? ""); Directory.CreateDirectory(dir);
                string name = Path.GetFileName(rel), path = FileNamer.MakeUnique(dir, name, ext);
                try
                {
                    if (snaps.Count > 1) { if (ffmpeg != null && Join(ffmpeg, snaps, path, ext)) return new SaveResult { Ok = true, Path = path, Seconds = seconds }; }
                    else if (ext == "ts" && cut == null)
                    {
                        SafeSave.WriteWhole(path, snaps[0].WriteTo);
                        return new SaveResult { Ok = true, Path = path, Seconds = seconds };
                    }
                    else if (ffmpeg != null && Remux(ffmpeg, snaps[0], path, ext, cut, encode ? ClipLibrary.H264Args(s, 0) + $"-c:a aac -b:a {Math.Max(128, s.AudioBitrateKbps)}k " : null))
                        return new SaveResult { Ok = true, Path = path, Seconds = seconds };
                }
                finally { FileNamer.Release(path); }

                // 리먹스 실패 시에도 영상은 잃지 않도록 .ts 로 저장 (여러 조각이면 하나씩)
                SaveResult main = null;
                foreach (var x in snaps)
                {
                    string fallback = FileNamer.MakeUnique(dir, name, "ts");
                    try { SafeSave.WriteWhole(fallback, x.WriteTo); } finally { FileNamer.Release(fallback); }
                    var one = new SaveResult { Ok = true, Path = fallback, Seconds = x.Seconds, Message = "변환 실패로 .ts 형식으로 저장했습니다" };
                    if (main == null) main = one; else main.More.Add(one);
                }
                return main;
            }, out string note);
            if (note != null) { r.Message = Recorder.Join(r.Message, note); r.Warn = true; }
            return r;
        }

        /// <summary>다시 시작하느라 끊긴 조각들을 저장 폴더에 잠깐 쓰고 한 파일로 잇는다</summary>
        static bool Join(string ffmpeg, List<ReplayBuffer.Snapshot> snaps, string path, string ext)
        {
            string tmp = Path.Combine(Path.GetDirectoryName(path), ".rewynd-" + Guid.NewGuid().ToString("N").Substring(0, 12)); var files = new List<string>();
            try
            {
                Directory.CreateDirectory(tmp);
                foreach (var x in snaps) { string f = Path.Combine(tmp, files.Count + ".ts"); using (var fs = File.Create(f)) x.WriteTo(fs); files.Add(f); }
                return SafeSave.Concat(ffmpeg, files, tmp, path, ext, snaps[0].IsHevc);
            }
            catch (Exception ex) { Log.Write("조각 잇기 실패: " + ex.Message); return false; }
            finally { try { Directory.Delete(tmp, true); } catch { } }
        }

        static bool Remux(string ffmpeg, ReplayBuffer.Snapshot snap, string path, string ext, string cut = null, string encode = null)
        {
            string fmt = ext == "mkv" ? "matroska" : ext == "ts" ? "mpegts" : ext;
            string tmp = path + SafeSave.Part;
            // probesize: 비트레이트가 높으면 기본값(5MB) 안에 소리가 한 번도 안 나와 소리 정보를 모른 채 실패할 수 있음
            var a = new StringBuilder("-hide_banner -loglevel error -y -probesize 100M -analyzeduration 20M -f mpegts -i pipe:0 -map 0:v:0 ").Append(snap.HasSound ? "-map 0:a? " : "").Append(encode ?? "-c copy ").Append(cut);
            if (ext == "mp4" || ext == "mov")
            {
                a.Append("-movflags +faststart ");
                if (snap.IsHevc && encode == null) a.Append("-tag:v hvc1 ");
            }
            a.Append("-avoid_negative_ts make_zero -f ").Append(fmt).Append(" \"").Append(tmp).Append('"');

            try
            {
                var psi = new ProcessStartInfo(ffmpeg, a.ToString())
                {
                    UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardInput = true, RedirectStandardError = true
                };
                using (var p = Process.Start(psi))
                {
                    Native.AttachToKillJob(p.Handle);
                    var err = p.StandardError.ReadToEndAsync();
                    try
                    {
                        snap.WriteTo(p.StandardInput.BaseStream);
                        p.StandardInput.Close();
                    }
                    catch (IOException) { }
                    if (!p.WaitForExit(encode != null ? 600000 : 60000)) { try { p.Kill(); } catch { } return false; }
                    if (p.ExitCode != 0 || !File.Exists(tmp))
                    {
                        Log.Write("리먹스 실패: " + err.Result);
                        try { File.Delete(tmp); } catch { }
                        return false;
                    }
                }
                File.Move(tmp, path);
                return true;
            }
            catch (Exception ex)
            {
                Log.Write("리먹스 오류: " + ex.Message);
                try { File.Delete(tmp); } catch { }
                return false;
            }
        }
    }
}
