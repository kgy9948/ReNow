using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace ReplayLite.UI
{
    public sealed partial class MainForm
    {
        static List<string> _devCache;   // 영상 장치 목록 (다음에 설정을 열 때 바로 보이게)
        // ═════════════════════════════════════════════════════════════
        //  캡처 대상
        // ═════════════════════════════════════════════════════════════
        TCard _cardMonitor, _cardWindow, _cardAuto, _cardVideoDev;
        ListView _lvWindows;
        Panel _preview;
        Label _selected, _adminWarn, _autoNow;
        TCheck _rbExe, _rbTitle;
        TCombo _cbMonitor;
        List<WindowInfo> _windows = new List<WindowInfo>();
        IntPtr _thumb, _thumbSrc;

        void BuildCapture(FlowLayoutPanel f)
        {
            var t = T.Cur;
            PageHeader(f, "캡처 대상", "무엇을 녹화할지 고릅니다. 게임 자동 감지는 실행 중인 게임을 찾아 자동으로 녹화 대상을 바꿉니다.");
            var c = Card(f, "무엇을 녹화할까요?");
            var seg = new TSegment("모니터 전체", "특정 창 / 게임", "게임 자동 감지", "캡처보드 · 웹캠");
            seg.SelectedIndex = (int)_s.Target;
            seg.SelectedIndexChanged += (s, e) => { _s.Target = (TargetKind)seg.SelectedIndex; MarkDirty(); UpdateTargetUi(); };
            Row(c, "캡처 대상", seg);
            Row(c, "커서", Switch("마우스 커서 포함", _s.CaptureCursor, v => _s.CaptureCursor = v));
            Row(c, "미리 보기", L.Stack(Switch("녹화 화면 미리 보기 (홈 화면)", _s.Preview, v => _s.Preview = v),
                L.Text("지금 녹화되는 화면을 홈에서 작게(초당 5장) 보여 줍니다. 같은 캡처를 나눠 쓰므로 부담은 아주 적습니다. 기본은 꺼짐.", true)));

            // 녹화 레이아웃: 화면 + 카메라 배치
            var lay = Card(f, "녹화 레이아웃", "게임 화면과 카메라(캡처보드)를 원하는 자리 · 크기로 놓고, 가로 · 세로 영상 비율을 고릅니다.");
            _layoutSwitch = Switch("레이아웃 사용", _s.LayoutOn, v =>
            {
                _s.LayoutOn = v;
                if (v && _s.Layout == null) _s.Layout = RecLayout.Default();
                UpdateLayoutText();
            });
            Row(lay, "사용", _layoutSwitch);
            var layEdit = new TButton("레이아웃 편집…", BtnKind.Primary, "\uE8A9");
            layEdit.Click += (s, e) => EditLayout();
            _layoutText = L.Text("", true, 520);
            Row(lay, "배치", L.Stack(layEdit, _layoutText));
            UpdateLayoutText();

            // 캡처보드 · 웹캠
            _cardVideoDev = Card(f, "캡처보드 · 웹캠", "콘솔(캡처보드)이나 웹캠 영상을 화면 대신 리플레이로 모읍니다.");
            var devNames = new List<string>(_devCache ?? new List<string>());
            if (!string.IsNullOrEmpty(_s.VideoDevice) && !devNames.Contains(_s.VideoDevice)) devNames.Insert(0, _s.VideoDevice);
            var cbDev = Combo(420, Math.Max(0, devNames.IndexOf(_s.VideoDevice ?? "")), v => { if (v >= 0 && v < devNames.Count) _s.VideoDevice = devNames[v]; },
                devNames.Count > 0 ? devNames.Cast<object>().ToArray() : new object[] { I18n.T("불러오는 중…") });
            var devRefresh = new TButton("새로 고침", BtnKind.Normal, "");
            void LoadDevices()
            {
                string ff = ReplayEngine.FindFfmpeg(_app.Settings);
                devRefresh.Enabled = false;
                System.Threading.Tasks.Task.Run(() => VideoDevices.List(ff)).ContinueWith(tk =>
                {
                    if (cbDev.IsDisposed) return;
                    try { BeginInvoke((Action)(() =>
                    {
                        if (cbDev.IsDisposed) return;
                        devRefresh.Enabled = true;
                        _devCache = new List<string>(tk.Result);
                        if (devNames.SequenceEqual(tk.Result)) return;
                        devNames.Clear(); devNames.AddRange(tk.Result);
                        if (!string.IsNullOrEmpty(_s.VideoDevice) && !devNames.Contains(_s.VideoDevice)) devNames.Insert(0, _s.VideoDevice);
                        cbDev.Items.Clear();
                        if (devNames.Count == 0) cbDev.Items.Add(I18n.T("영상 장치가 없습니다 (연결 후 새로 고침)"));
                        else foreach (var n in devNames) cbDev.Items.Add(n);
                        int sel = Math.Max(0, devNames.IndexOf(_s.VideoDevice ?? ""));
                        cbDev.SelectedIndex = cbDev.Items.Count > 0 ? Math.Min(sel, cbDev.Items.Count - 1) : -1;
                        if (devNames.Count > 0 && string.IsNullOrEmpty(_s.VideoDevice)) { _s.VideoDevice = devNames[0]; MarkDirty(); }
                    })); } catch (InvalidOperationException) { }
                });
            }
            devRefresh.Click += (s, e) => LoadDevices();
            Row(_cardVideoDev, "장치", L.Row(cbDev, devRefresh));
            var sizes = VideoDevices.Sizes;
            Row(_cardVideoDev, "해상도", Combo(200, Math.Max(0, Array.IndexOf(sizes, _s.VideoDeviceSize ?? "")), v => _s.VideoDeviceSize = sizes[v],
                sizes.Select(x => (object)(x.Length == 0 ? I18n.T("장치 기본") : x.Replace("x", " × "))).ToArray()));
            var rates = VideoDevices.Rates;
            Row(_cardVideoDev, "프레임", Combo(200, Math.Max(0, Array.IndexOf(rates, _s.VideoDeviceFps)), v => _s.VideoDeviceFps = rates[v],
                rates.Select(x => (object)(x == 0 ? I18n.T("장치 기본") : x + " fps")).ToArray()));
            var devIns = AudioDevices.List(false);
            var devAud = new List<object> { I18n.T("없음 (시스템 소리 · 마이크 설정만)") };
            devAud.AddRange(devIns);
            Row(_cardVideoDev, "장치 소리", L.Stack(Combo(420, Math.Max(0, devIns.FindIndex(d => d.Id == _s.DeviceAudioId) + 1), v => _s.DeviceAudioId = v == 0 ? "" : devIns[v - 1].Id, devAud.ToArray()),
                L.Text("캡처보드의 소리는 보통 녹음 장치(예: 'Digital Audio Interface')로 보입니다. 고르면 게임 소리 트랙에 섞입니다.", true)));
            LoadDevices();

            // 모니터
            _cardMonitor = Card(f, "모니터");
            var mons = WindowEnumerator.GetMonitors();
            _cbMonitor = Combo(320, _s.MonitorIndex, v => { _s.MonitorIndex = v; _preview?.Invalidate(); }, mons.Cast<object>().ToArray());
            Row(_cardMonitor, "모니터", _cbMonitor);

            // 창 선택
            _cardWindow = Card(f, "녹화할 창", "★ = 게임으로 추정. 프로그램(exe) 기준으로 연결하면 게임을 다시 켜도 자동으로 다시 연결됩니다.");
            var area = new Panel { Height = T.Dpi(260), Width = T.Dpi(760), BackColor = TCard.CardFill, Margin = new Padding(0, T.Dpi(4), 0, T.Dpi(4)) };
            _lvWindows = new ListView
            {
                View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = false,
                BackColor = !t.Dark && (t.Chrome == Chrome.Win7 || t.Chrome == Chrome.Win10) ? Color.White : t.Dark ? t.Surface2 : t.Surface,
                ForeColor = t.Text, BorderStyle = BorderStyle.FixedSingle, HeaderStyle = ColumnHeaderStyle.Nonclickable,
                OwnerDraw = true, Dock = DockStyle.Left, Width = T.Dpi(400), Font = t.Font
            };
            _lvWindows.Columns.Add("창 제목", T.Dpi(200));
            _lvWindows.Columns.Add("프로그램", T.Dpi(120));
            _lvWindows.Columns.Add("상태", T.Dpi(72));
            _lvWindows.DrawColumnHeader += (s, e) =>
            {
                using (var b = new SolidBrush(t.Dark ? t.Surface : t.Surface2)) e.Graphics.FillRectangle(b, e.Bounds);
                using (var pen = new Pen(t.Border)) e.Graphics.DrawLine(pen, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
                TextRenderer.DrawText(e.Graphics, I18n.T(e.Header.Text), t.Small, Rectangle.Inflate(e.Bounds, -6, 0), t.SubText, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
            };
            _lvWindows.DrawItem += (s, e) => { };
            _lvWindows.DrawSubItem += (s, e) =>
            {
                var w = (WindowInfo)e.Item.Tag;
                bool sel = e.Item.Selected;
                using (var b = new SolidBrush(sel ? (t.Chrome == Chrome.XP || t.Chrome == Chrome.Win10 ? t.Accent : Theme.Mix(_lvWindows.BackColor, t.Accent, t.Dark ? 0.35f : 0.18f)) : _lvWindows.BackColor))
                    e.Graphics.FillRectangle(b, e.Bounds);
                Color fg = sel && (t.Chrome == Chrome.XP || t.Chrome == Chrome.Win10) ? Color.White : e.ColumnIndex == 0 ? t.Text : (e.ColumnIndex == 2 && w.NeedsAdmin ? t.Warn : t.SubText);
                TextRenderer.DrawText(e.Graphics, I18n.T(e.SubItem.Text), t.Font, Rectangle.Inflate(e.Bounds, -6, 0), fg, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
            };
            _lvWindows.SelectedIndexChanged += (s, e) => OnWindowSelected();
            _lvWindows.HandleCreated += (s, e) => { if (t.Dark) SetWindowTheme(_lvWindows.Handle, "DarkMode_Explorer", null); };
            _preview = new Panel { Dock = DockStyle.Fill, BackColor = Color.Black };
            _preview.Paint += PaintPreview;
            _preview.Resize += (s, e) => UpdateThumb();
            area.Controls.Add(_preview);
            area.Controls.Add(new Panel { Dock = DockStyle.Left, Width = T.Dpi(10), BackColor = TCard.CardFill });
            area.Controls.Add(_lvWindows);
            Span(_cardWindow, area);
            var refresh = new TButton("새로고침", BtnKind.Normal, "");
            refresh.Click += (s, e) => RefreshWindows();
            _selected = L.Text("", true, 700);
            Span(_cardWindow, L.Row(refresh, _selected));
            _rbExe = new TCheck("프로그램(exe) 기준 (권장)", true, "match") { Checked = _s.Match == MatchMode.Exe };
            _rbTitle = new TCheck("창 제목 기준", true, "match") { Checked = _s.Match == MatchMode.Title };
            _rbExe.CheckedChanged += (s, e) => { if (_rbExe.Checked) { _s.Match = MatchMode.Exe; MarkDirty(); UpdateSelectedLabel(); } };
            _rbTitle.CheckedChanged += (s, e) => { if (_rbTitle.Checked) { _s.Match = MatchMode.Title; MarkDirty(); UpdateSelectedLabel(); } };
            Row(_cardWindow, "연결 방식", L.Row(_rbExe, _rbTitle));
            _adminWarn = L.Color_("", t.Warn, true);
            Span(_cardWindow, _adminWarn);

            // 자동 감지
            _cardAuto = Card(f, "게임 자동 감지", "알려진 게임 목록 · 게임 런처 설치 폴더 · 전체 화면 여부로 게임을 찾습니다. 앞에 있는 게임이 우선입니다.");
            Row(_cardAuto, "게임이 없을 때", Switch("모니터 전체를 녹화 (끄면 게임을 기다림)", _s.AutoGameFallbackMonitor, v => _s.AutoGameFallbackMonitor = v));
            Row(_cardAuto, "추가 게임", L.Stack(Input(_s.ExtraGameExes, v => _s.ExtraGameExes = v, 420), L.Text("게임으로 인식시킬 exe 이름 (쉼표로 구분) 예: MyGame.exe, emulator.exe", true)));
            _autoNow = L.Text("", true);
            var detect = new TButton("지금 감지해 보기", BtnKind.Normal, "");
            detect.Click += (s, e) =>
            {
                var g = GameDetector.FindGame(_s);
                _autoNow.Text = g == null ? "감지된 게임 없음" + (_s.AutoGameFallbackMonitor ? " → 모니터 전체를 녹화합니다" : " → 게임이 켜질 때까지 기다립니다") : $"감지됨: {g.DisplayName}  ({g.ExeName}, {g.Width}×{g.Height})";
            };
            Row(_cardAuto, "", L.Row(detect, _autoNow));

            // 관리자 권한
            var adm = Card(f, "관리자 권한", "목록에 안 보이거나 녹화 화면이 검게 나오면, 그 게임이 관리자 권한으로 실행 중일 수 있습니다.");
            if (WindowEnumerator.IsAdmin) Span(adm, L.Color_("✓ 관리자 권한으로 실행 중", t.Good, true));
            else
            {
                var b = new TButton("관리자 권한으로 재시작", BtnKind.Primary, "");
                b.Click += (s, e) => { Apply(); _app.RestartAsAdmin(); };
                Span(adm, b);
            }
            UpdateTargetUi();
        }

        TCheck _layoutSwitch;
        Label _layoutText;

        void UpdateLayoutText()
        {
            if (_layoutText == null || _layoutText.IsDisposed) return;
            if (!_s.LayoutActive) { _layoutText.Text = "꺼져 있으면 캡처 대상만 지금처럼 녹화합니다."; return; }
            var sz = LayoutCanvasSize();
            var cam = _s.Layout.Get(LayoutItem.Cam);
            bool hasCam = cam != null && !cam.Hidden && !string.IsNullOrEmpty(_s.LayoutCam);
            _layoutText.Text = I18n.T($"녹화 크기 {sz.Width} × {sz.Height}") + " · " + (hasCam ? I18n.T("화면 + 카메라") + " (" + _s.LayoutCam + ")" : I18n.T("화면만"))
                + "\n" + I18n.T("켜면 화면을 합치는 만큼 CPU 를 조금 더 쓰고, 10비트 · HDR 은 쓰지 않습니다.");
        }

        Size LayoutCanvasSize()
        {
            if (!ReplayEngine.ResolveScreen(_s, out _, out int w, out int h, out _)) { if (_s.Target == TargetKind.Device) VideoDevices.Size(_s, out w, out h); else { w = 1920; h = 1080; } }
            var enc = Encoders.Resolve(_s.Encoder, _app.Probe.Available, _s.Codec);
            _s.Layout.Normalize();
            return LayoutMath.Canvas(_s.Layout, w, h, LayoutMath.Cap(_s, enc.Hardware));
        }

        const string LayoutBusy = "녹화 중에는 레이아웃을 바꿀 수 없습니다. 녹화를 정지한 뒤 적용해 주세요.";

        /// <summary>레이아웃 편집 창 → [저장하고 적용] 하면 바로 적용</summary>
        void EditLayout()
        {
            using (var ed = new LayoutEditor(_s, _app.Engine))
            {
                ed.CanApply = _ => _app.Rec.Active ? LayoutBusy : null;
                ed.SavedChanged += list =>
                {
                    _s.SavedLayouts = list.Select(x => { var c = x.Copy(); return c; }).ToList();
                    _app.Settings.SavedLayouts = _s.SavedLayouts.Select(x => x.Copy()).ToList();
                    _app.Settings.Save();
                };
                if (ed.ShowDialog(this) != DialogResult.OK) return;
                var r = ed.Result;
                _s.Layout = r.Layout; _s.LayoutOn = true;
                _s.LayoutCam = r.LayoutCam; _s.LayoutCamSize = r.LayoutCamSize; _s.LayoutCamFps = r.LayoutCamFps; _s.LayoutCamAudioId = r.LayoutCamAudioId;
            }
            if (_layoutSwitch != null && !_layoutSwitch.IsDisposed) _layoutSwitch.Checked = true;
            Apply();
            UpdateLayoutText();
        }

        void RefreshWindows()
        {
            if (_lvWindows == null || _lvWindows.IsDisposed) return;
            string selExe = _s.WindowExe, selTitle = _s.WindowTitle;
            _windows = WindowEnumerator.GetWindows();
            _lvWindows.BeginUpdate();
            _lvWindows.Items.Clear();
            ListViewItem toSelect = null;
            foreach (var w in _windows)
            {
                var it = new ListViewItem((w.LikelyGame || GameDetector.IsKnownGame(w.ExeName, _s) ? "★ " : "") + (w.Minimized ? "(최소화) " : "") + w.Title) { Tag = w };
                it.SubItems.Add(w.ExeName ?? "?");
                it.SubItems.Add(w.NeedsAdmin ? "관리자 필요" : (w.Elevated ? "관리자" : ""));
                _lvWindows.Items.Add(it);
                if (toSelect == null && !string.IsNullOrEmpty(selExe) && string.Equals(w.ExeName, selExe, StringComparison.OrdinalIgnoreCase)
                    && (_s.Match == MatchMode.Exe || w.Title == selTitle))
                    toSelect = it;
            }
            if (toSelect == null && !string.IsNullOrEmpty(selTitle))
                toSelect = _lvWindows.Items.Cast<ListViewItem>().FirstOrDefault(i => ((WindowInfo)i.Tag).Title == selTitle);
            _lvWindows.EndUpdate();
            if (toSelect != null) { toSelect.Selected = true; toSelect.EnsureVisible(); }
            UpdateSelectedLabel();
            UpdateThumb();
        }

        WindowInfo SelectedWindow() => _lvWindows != null && !_lvWindows.IsDisposed && _lvWindows.SelectedItems.Count > 0 ? (WindowInfo)_lvWindows.SelectedItems[0].Tag : null;

        void OnWindowSelected()
        {
            var w = SelectedWindow();
            if (w != null)
            {
                if (_s.WindowExe != (w.ExeName ?? "") || _s.WindowTitle != w.Title) MarkDirty();
                _s.WindowExe = w.ExeName ?? "";
                _s.WindowTitle = w.Title;
            }
            UpdateSelectedLabel();
            UpdateThumb();
        }

        void UpdateSelectedLabel()
        {
            if (_selected == null || _selected.IsDisposed) return;
            bool byExe = _s.Match == MatchMode.Exe;
            string what = byExe ? _s.WindowExe : _s.WindowTitle;
            _selected.Text = string.IsNullOrEmpty(what) ? "↑ 목록에서 녹화할 창을 선택하세요" : "선택됨: " + what;
            _selected.ForeColor = string.IsNullOrEmpty(what) ? T.Cur.Warn : T.Cur.SubText;
            var w = SelectedWindow();
            bool needAdmin = w != null && w.NeedsAdmin;
            _adminWarn.Visible = needAdmin;
            _adminWarn.Text = needAdmin ? "선택한 창은 관리자 권한으로 실행 중입니다. 화면이 안 보이면 [관리자 권한으로 재시작]을 눌러 주세요." : "";
        }

        void UpdateTargetUi()
        {
            if (_cardMonitor == null || _cardMonitor.IsDisposed) return;
            _cardMonitor.Visible = _s.Target == TargetKind.Monitor || _s.Target == TargetKind.AutoGame;
            if (_cardVideoDev != null) _cardVideoDev.Visible = _s.Target == TargetKind.Device;
            _cardWindow.Visible = _s.Target == TargetKind.Window;
            _cardAuto.Visible = _s.Target == TargetKind.AutoGame;
            UpdateLayoutText();
            UpdateSelectedLabel();
            UpdateThumb();
        }

        void PaintPreview(object sender, PaintEventArgs e)
        {
            string msg = null;
            if (SelectedWindow() == null) msg = "미리보기\n창을 선택하세요";
            else if (_thumb == IntPtr.Zero) msg = "미리보기를 표시할 수 없습니다";
            if (msg != null)
                TextRenderer.DrawText(e.Graphics, I18n.T(msg), T.Cur.Font, _preview.ClientRectangle, Color.FromArgb(160, 160, 170),
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
        }

        /// <summary>DWM 썸네일 — 대상 창의 실시간 미리보기 (GPU 합성, CPU 부담 없음)</summary>
        void UpdateThumb()
        {
            if (_preview == null || _preview.IsDisposed || !IsHandleCreated) return;
            var w = SelectedWindow();
            bool show = _page == "capture" && _s.Target == TargetKind.Window && w != null && _cardWindow.Visible && Native.IsWindow(w.Hwnd);
            // 스크롤로 미리보기 영역이 화면 밖에 나가면 숨김 (썸네일은 다른 컨트롤 위에 그려지므로)
            if (show)
            {
                var host = _pages.Values.FirstOrDefault();
                if (host != null)
                {
                    var pv = host.RectangleToClient(_preview.RectangleToScreen(_preview.ClientRectangle));
                    if (pv.Top < 0 || pv.Bottom > host.ClientSize.Height) show = false;
                }
            }
            if (!show) { UnregisterThumb(); _preview.Invalidate(); return; }

            if (_thumb == IntPtr.Zero || _thumbSrc != w.Hwnd)
            {
                UnregisterThumb();
                if (Native.DwmRegisterThumbnail(Handle, w.Hwnd, out _thumb) != 0) { _thumb = IntPtr.Zero; _preview.Invalidate(); return; }
                _thumbSrc = w.Hwnd;
            }
            Native.DwmQueryThumbnailSourceSize(_thumb, out var src);
            var r = _preview.ClientRectangle;
            if (src.cx <= 0 || src.cy <= 0) return;
            double scale = Math.Min((double)r.Width / src.cx, (double)r.Height / src.cy);
            int tw = (int)(src.cx * scale), th = (int)(src.cy * scale);
            var topLeft = PointToClient(_preview.PointToScreen(new Point((r.Width - tw) / 2, (r.Height - th) / 2)));
            var props = new Native.DWM_THUMBNAIL_PROPERTIES
            {
                dwFlags = Native.DWM_TNP_RECTDESTINATION | Native.DWM_TNP_VISIBLE | Native.DWM_TNP_OPACITY | Native.DWM_TNP_SOURCECLIENTAREAONLY,
                rcDestination = new Native.RECT { Left = topLeft.X, Top = topLeft.Y, Right = topLeft.X + tw, Bottom = topLeft.Y + th },
                opacity = 255, fVisible = true, fSourceClientAreaOnly = true
            };
            Native.DwmUpdateThumbnailProperties(_thumb, ref props);
            _preview.Invalidate();
        }

        void UnregisterThumb()
        {
            if (_thumb != IntPtr.Zero) { Native.DwmUnregisterThumbnail(_thumb); _thumb = IntPtr.Zero; _thumbSrc = IntPtr.Zero; }
        }

        protected override void WndProc(ref Message m)
        {
            KeepFocusAway(ref m);
            base.WndProc(ref m);
            if (m.Msg == 0x0115 /*WM_VSCROLL*/ || m.Msg == 0x020A /*WM_MOUSEWHEEL*/) { if (_page == "capture") BeginInvoke((Action)UpdateThumb); }
        }

        // ═════════════════════════════════════════════════════════════
        //  오디오
        // ═════════════════════════════════════════════════════════════
        TCard _cardDevice, _cardApps;
        FlowLayoutPanel _appList;
        TInput _appsInput;

        void BuildAudio(FlowLayoutPanel f)
        {
            var t = T.Cur;
            PageHeader(f, "오디오", "어떤 소리를 녹화할지 고릅니다. 게임 소리만, 특정 앱만, 또는 디스코드처럼 특정 앱을 빼고 녹화할 수 있습니다.");

            var c = Card(f, "시스템 소리 (게임 · PC 소리)");
            Row(c, "녹음", Switch("시스템 소리 녹음", _s.DesktopAudio, v => _s.DesktopAudio = v));
            bool procOk = AudioDevices.ProcessLoopbackSupported;
            var mode = Combo(420, (int)_s.DesktopMode, v => { _s.DesktopMode = (DesktopAudioMode)v; UpdateAudioUi(); },
                "PC 전체 소리 (기본 출력 장치)",
                "특정 출력 장치의 소리",
                "캡처 중인 게임/창의 소리만" + (procOk ? "" : " (Win10 2004 이상 필요)"),
                "선택한 앱의 소리만" + (procOk ? "" : " (Win10 2004 이상 필요)"),
                "특정 앱 소리 빼고 전부 (예: 디스코드 제외)" + (procOk ? "" : " (Win10 2004 이상 필요)"));
            Row(c, "캡처 방식", mode);
            Row(c, "음량", Slider(_s.DesktopVolume, v => _s.DesktopVolume = v));
            Span(c, L.Text("'게임 소리만'은 캡처 대상이 창/게임(또는 자동 감지된 게임)일 때 적용되고, 모니터 전체를 녹화할 때는 PC 전체 소리를 녹음합니다.", true, 760));

            _cardDevice = Card(f, "출력 장치");
            var outs = AudioDevices.List(true);
            var outItems = new List<object> { "기본 출력 장치 (따라가기)" };
            outItems.AddRange(outs);
            int outSel = Math.Max(0, outs.FindIndex(d => d.Id == _s.DesktopDeviceId) + 1);
            Row(_cardDevice, "장치", Combo(420, outSel, v => _s.DesktopDeviceId = v == 0 ? "" : outs[v - 1].Id, outItems.ToArray()));

            _cardApps = Card(f, "앱 선택", "지금 소리를 내고 있는 앱이 위에 표시됩니다. 앱을 껐다 켜도 자동으로 다시 연결됩니다.");
            _appsInput = Input(_s.AudioApps, v => { _s.AudioApps = v; }, 420);
            Row(_cardApps, "앱 (exe)", L.Stack(_appsInput, L.Text("쉼표로 구분. '선택한 앱만'은 최대 6개까지, '빼고 전부'는 첫 번째 앱만 적용됩니다.", true)));
            _appList = new FlowLayoutPanel { AutoSize = true, WrapContents = true, BackColor = Color.Transparent, MaximumSize = new Size(T.Dpi(760), 0), Margin = Padding.Empty };
            var refresh = new TButton("앱 목록 새로고침", BtnKind.Normal, "");
            refresh.Click += (s, e) => FillAudioApps();
            Row(_cardApps, "소리 나는 앱", L.Stack(refresh, _appList));
            FillAudioApps();

            var m = Card(f, "마이크");
            Row(m, "녹음", Switch("마이크 녹음", _s.Microphone, v => _s.Microphone = v));
            var ins = AudioDevices.List(false);
            var inItems = new List<object> { "기본 마이크 (따라가기)" };
            inItems.AddRange(ins);
            int inSel = Math.Max(0, ins.FindIndex(d => d.Id == _s.MicDeviceId) + 1);
            Row(m, "장치", Combo(420, inSel, v => _s.MicDeviceId = v == 0 ? "" : ins[v - 1].Id, inItems.ToArray()));
            Row(m, "음량", Slider(_s.MicVolume, v => _s.MicVolume = v));
            _micMeter = new TProgress(420) { BarColor = t.Good, Margin = new Padding(0, T.Dpi(6), 0, T.Dpi(4)) };
            _micInfo = L.Text("", true, 620);
            Row(m, "실시간", L.Stack(_micMeter, _micInfo));
            Row(m, "푸시 투 토크", Combo(420, _s.PttMode, v => _s.PttMode = v,
                "끔 (늘 녹음)", "누르는 동안만 녹음 (푸시 투 토크)", "누르는 동안 음소거 (푸시 투 뮤트)"));
            Row(m, "키", L.Row(HotkeyInput((Keys)_s.PttKeys, k => _s.PttKeys = (int)k), Unit("누르고 있는 동안 동작 (다른 프로그램의 키 입력은 막지 않음)")));
            Row(m, "놓은 뒤 유지", L.Row(Number(0, 2000, _s.PttTailMs, v => _s.PttTailMs = v, 110, 50), Unit("ms (키를 뗀 뒤에도 이만큼 더 녹음해 말끝이 잘리지 않게)")));

            var tr = Card(f, "오디오 트랙 · 품질");
            Row(tr, "편집용 소리", L.Stack(Switch("편집용 소리 따로 담기 (마이크 · 게임 · 디스코드)", !_s.NoEditTracks, v => _s.NoEditTracks = !v),
                                       L.Text("저장한 영상을 '빠른 공유 · 편집'에서 열면 내 마이크 · 게임 · 디스코드 소리를 따로 줄이거나 끌 수 있습니다. 파일 안에 숨겨 두므로 일반 재생기에서는 지금처럼 하나로 들립니다. 소리 용량이 2~4배가 되지만 영상에 비하면 아주 작습니다.", true)));
            Row(tr, "통화 앱", L.Stack(Input(string.IsNullOrWhiteSpace(_s.VoiceApps) ? AppSettings.DefaultVoiceApps : _s.VoiceApps, v => _s.VoiceApps = v, 420),
                                       L.Text("게임 소리와 따로 담을 앱 (쉼표로 구분, 켜져 있는 첫 번째 앱)", true)));
            Row(tr, "트랙 분리", L.Stack(Switch("트랙 분리 (1: 전체 믹스 · 2: 시스템/게임 · 3: 마이크)", _s.MultiTrack, v => _s.MultiTrack = v),
                                       L.Text("편집할 때 목소리만 줄이거나 뺄 수 있습니다 (OBS 멀티 트랙과 같음). 시스템 소리와 마이크를 둘 다 켰을 때만 적용.", true)));
            int[] sync = { -200, -150, -100, -80, -60, -40, -20, 0, 20, 40, 60, 80, 100, 150, 200, 300 };
            int syncSel = Array.IndexOf(sync, _s.AudioSyncMs); if (syncSel < 0) syncSel = Array.IndexOf(sync, 0);
            Row(tr, "소리 싱크 보정", L.Stack(Combo(220, syncSel, v => _s.AudioSyncMs = sync[v],
                    sync.Select(x => (object)(x == 0 ? I18n.T("맞춤 (기본)") : string.Format(I18n.T(x > 0 ? "소리 {0}ms 앞당기기" : "소리 {0}ms 늦추기"), Math.Abs(x)))).ToArray()),
                L.Text("저장한 영상에서 소리가 화면보다 늦게(밀려서) 들리면 '앞당기기' 를 고릅니다. 다음 녹화부터 적용.", true)));
            int[] abr = { 96, 128, 160, 192, 256, 320 };
            Row(tr, "AAC 비트레이트", L.Row(Combo(110, Math.Max(0, Array.IndexOf(abr, _s.AudioBitrateKbps)), v => _s.AudioBitrateKbps = abr[v], abr.Select(x => (object)(x + " kbps")).ToArray())));
            UpdateAudioUi();
        }

        TSlider Slider(int value, Action<int> set)
        {
            var sl = new TSlider(0, 200, 300) { Value = value };
            sl.ValueChanged += (s, e) => { set(sl.Value); MarkDirty(); };
            return sl;
        }

        void FillAudioApps()
        {
            if (_appList == null || _appList.IsDisposed) return;
            _appList.Controls.Clear();
            var apps = AudioDevices.ListAudioApps().Where(a => !a.Exe.Equals("ReplayLite.exe", StringComparison.OrdinalIgnoreCase) && !a.Exe.Equals("ReNow.exe", StringComparison.OrdinalIgnoreCase)).Take(24).ToList();
            if (apps.Count == 0) { _appList.Controls.Add(L.Text("소리를 내는 앱이 없습니다.", true)); return; }
            var cur = new HashSet<string>((_s.AudioApps ?? "").Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()), StringComparer.OrdinalIgnoreCase);
            foreach (var a in apps)
            {
                var chk = new TCheck((a.Active ? "🔊 " : "") + Path.GetFileNameWithoutExtension(a.Exe) + (a.Title != Path.GetFileNameWithoutExtension(a.Exe) ? " · " + Trunc(a.Title, 24) : "")) { Checked = cur.Contains(a.Exe) };
                string exe = a.Exe;
                chk.CheckedChanged += (s, e) =>
                {
                    var list = (_s.AudioApps ?? "").Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
                    list.RemoveAll(x => x.Equals(exe, StringComparison.OrdinalIgnoreCase));
                    if (chk.Checked) list.Add(exe);
                    _appsInput.Text = string.Join(", ", list);
                };
                _appList.Controls.Add(chk);
            }
        }

        static string Trunc(string s, int n) => s.Length <= n ? s : s.Substring(0, n - 1) + "…";

        void UpdateAudioUi()
        {
            if (_cardDevice == null || _cardDevice.IsDisposed) return;
            _cardDevice.Visible = _s.DesktopMode == DesktopAudioMode.Device;
            _cardApps.Visible = _s.DesktopMode == DesktopAudioMode.SelectedApps || _s.DesktopMode == DesktopAudioMode.ExcludeApp;
        }

        // ═════════════════════════════════════════════════════════════
        //  녹화 화질 (간단 / 세부 / 전문가)
        // ═════════════════════════════════════════════════════════════
        Label _probeLabel, _bitrateInfo;
        TNumber _numBitrate, _numQuality;

        void BuildRecord(FlowLayoutPanel f)
        {
            var t = T.Cur;
            PageHeader(f, "녹화 화질", "녹화 모드를 고르면 그 수준에 맞는 설정만 보여 줍니다.");
            var lv = Card(f, "녹화 모드");
            var seg = new TSegment("간단", "세부", "전문가");
            seg.SelectedIndex = (int)_s.Level;
            seg.SelectedIndexChanged += (s, e) => { _s.Level = (UiLevel)seg.SelectedIndex; MarkDirty(); ShowPage("record"); };
            Row(lv, "모드", seg);
            // 리플레이 녹화 방식 (저장 · 단축키 페이지, 홈 빠른 설정과 같은 값)
            var rm = Card(f, "리플레이 녹화 방식");
            var segRm = new TSegment("버퍼 유지 (OBS)", "저장 후 새로 시작 (NVIDIA·ReLive)");
            segRm.SelectedIndex = _s.CutAfterSave ? 1 : 0;
            segRm.SelectedIndexChanged += (s, e) => { _s.ReplayMode = segRm.SelectedIndex == 1 ? "cut" : "keep"; MarkDirty(); };
            Row(rm, "방식", L.Stack(segRm,
                Unit("버퍼 유지 (OBS 리플레이 버퍼): 저장해도 버퍼가 그대로라, 연달아 저장하면 같은 장면이 겹칠 수 있습니다.\n저장 후 새로 시작 (NVIDIA 인스턴트 리플레이 · AMD ReLive): 저장한 구간은 잘라 내고 그 뒤부터 다시 모읍니다.")));
            string[] levelDesc =
            {
                "화질 단계와 프레임만 고르면 나머지는 자동으로 맞춥니다. (인코더 자동 · 비트레이트 자동)",
                "코덱(H.264/HEVC/AV1), 인코더, 비트레이트 방식, 속도/품질 균형까지 직접 고릅니다.",
                "키프레임 간격, B-프레임, 프로필, 10비트/HDR, 색 범위, 추가 FFmpeg 인자 등 모든 옵션을 보여 줍니다."
            };
            Span(lv, L.Text(levelDesc[(int)_s.Level], true, 760));

            // ── 녹화 프리셋: 해상도 · 프레임 · 비트레이트 한 번에 ──
            BuildPresetCard(f);

            // ── 화질 (모든 모드) ──
            var q = Card(f, "비트레이트", "해상도·프레임·코덱에 맞춰 비트레이트를 자동으로 계산합니다.");
            // 간단 모드라도 '사용자 지정' 비트레이트 프리셋을 골랐으면 그대로 보여 준다 (되돌리지 않음)
            bool custom = _s.Level != UiLevel.Simple || _s.BitPreset == BitratePreset.Custom;
            var bseg = custom ? new TSegment("필수", "권장", "상향", "사용자 지정") : new TSegment("필수", "권장", "상향");
            bseg.SelectedIndex = (int)_s.BitPreset;
            var hint = L.Text(Encoders.PresetHints[(int)_s.BitPreset], true, 760);
            bseg.SelectedIndexChanged += (s, e) =>
            {
                _s.BitPreset = (BitratePreset)bseg.SelectedIndex; MarkDirty();
                hint.Text = Encoders.PresetHints[bseg.SelectedIndex];
                UpdateBitrateInfo();
            };
            Row(q, "비트레이트", L.Stack(bseg, hint));
            _bitrateInfo = L.Color_("", t.Accent, true);
            Row(q, "계산 결과", _bitrateInfo);

            if (_s.Level == UiLevel.Simple)
            {
                int[] fpsS = { 30, 60, 120 };
                var fseg = new TSegment("30 fps", "60 fps", "120 fps");
                fseg.SelectedIndex = Math.Max(0, Array.IndexOf(fpsS, _s.Fps));
                if (Array.IndexOf(fpsS, _s.Fps) < 0) fseg.SelectedIndex = 1;
                fseg.SelectedIndexChanged += (s, e) => { _s.Fps = fpsS[fseg.SelectedIndex]; _s.FpsNtsc = false; MarkDirty(); UpdateBitrateInfo(); };
                Row(q, "프레임", fseg);
            }
            else
            {
                // (프레임, NTSC 여부, 이름). NTSC = × 1000/1001
                var fpsD = new (int fps, bool ntsc, string name)[] {
                    (24, true, "23.976 fps (NTSC 영화)"), (24, false, "24 fps (영화)"), (25, false, "25 fps (PAL)"), (30, true, "29.97 fps (NTSC)"), (30, false, "30 fps"),
                    (48, false, "48 fps"), (50, false, "50 fps (PAL)"), (60, true, "59.94 fps (NTSC)"), (60, false, "60 fps"), (90, false, "90 fps"),
                    (100, false, "100 fps (PAL ×4)"), (120, true, "119.88 fps (NTSC)"), (120, false, "120 fps"), (144, false, "144 fps"), (165, false, "165 fps"), (240, false, "240 fps") };
                int fi = Array.FindIndex(fpsD, x => x.fps == _s.Fps && x.ntsc == _s.FpsNtsc);
                Row(q, "프레임", L.Stack(Combo(220, fi >= 0 ? fi : 8, v => { _s.Fps = fpsD[v].fps; _s.FpsNtsc = fpsD[v].ntsc; UpdateBitrateInfo(); }, fpsD.Select(x => (object)x.name).ToArray()),
                    L.Text("PAL(25·50)·NTSC(23.976·29.97·59.94) 규격을 고르면 편집 프로그램과 맞도록 고정 프레임으로 저장합니다.", true)));
            }
            int[] res = { 0, 2160, 1800, 1600, 1440, 1200, 1080, 1050, 900, 864, 768, 720, 576, 540, 480, 360 };
            Row(q, "출력 해상도", L.Stack(Combo(260, Math.Max(0, Array.IndexOf(res, _s.OutputHeight)), v => { _s.OutputHeight = res[v]; UpdateBitrateInfo(); },
                "원본 해상도", "2160p (4K UHD)", "1800p (QHD+)", "1600p (WQXGA)", "1440p (QHD)", "1200p (WUXGA)", "1080p (FHD)", "1050p (WSXGA+)", "900p (HD+)",
                "864p", "768p", "720p (HD)", "576p (PAL SD)", "540p (qHD)", "480p (NTSC SD)", "360p"),
                L.Text("높이 기준이며 가로는 원본 비율로 맞춥니다. 원본보다 클 때만 줄이고, 크기 조절은 GPU에서 처리합니다.", true)));

            if (_s.Level == UiLevel.Simple)
            {
                var reset = new TButton("세부 설정 초기화", BtnKind.Ghost, "");
                reset.Click += (s, e) =>
                {
                    var d = new AppSettings();
                    _s.Encoder = d.Encoder; _s.Codec = d.Codec; _s.Rate = d.Rate; _s.Preset = d.Preset; _s.TenBit = false; _s.Hdr = false;
                    _s.KeyframeSec = d.KeyframeSec; _s.BFrames = d.BFrames; _s.Profile = d.Profile; _s.ExtraEncoderArgs = ""; _s.FullRange = false; _s.ZeroCopy = true;
                    MarkDirty(); UpdateBitrateInfo();
                    Msg("코덱·인코더·전문가 옵션을 기본값(자동 · H.264 · CBR)으로 되돌렸습니다. [적용]을 누르면 반영됩니다.");
                };
                Span(q, L.Row(reset, L.Text("간단 모드에서는 숨겨진 세부/전문가 설정이 그대로 유지됩니다. 기본값으로 쓰려면 초기화하세요.", true, 560)));
            }
            else
            {
                // ── 세부: 코덱 · 인코더 · 비트레이트 방식 ──
                var e1 = Card(f, "코덱 · 인코더");
                var cseg = new TSegment("H.264", "HEVC (H.265)", "AV1");
                cseg.SelectedIndex = Math.Max(0, Array.IndexOf(Encoders.Codecs, _s.Codec));
                TCombo encCombo = null;
                cseg.SelectedIndexChanged += (s, e) => { _s.Codec = Encoders.Codecs[cseg.SelectedIndex]; _s.Encoder = "auto"; MarkDirty(); FillEncoderCombo(encCombo); UpdateBitrateInfo(); };
                Row(e1, "코덱", L.Stack(cseg, L.Text("H.264: 어디서나 재생 · HEVC: 같은 화질에 용량 30%↓ · AV1: 용량 40%↓ (RTX 40 / RX 7000 / Arc 이상)", true, 700)));
                encCombo = new TCombo(380);
                FillEncoderCombo(encCombo);
                encCombo.SelectedIndexChanged += (s, e) => { _s.Encoder = (encCombo.SelectedItem as EncItem)?.Id ?? "auto"; MarkDirty(); UpdateBitrateInfo(); };
                var redetect = new TButton("다시 감지", BtnKind.Normal, "");
                redetect.Click += (s, e) => _app.EnsureProbe(true);
                Row(e1, "인코더", L.Row(encCombo, redetect));
                _probeLabel = L.Text("", true, 700);
                Span(e1, _probeLabel);
                UpdateProbeLabel();
                Row(e1, "속도 / 품질", Combo(300, (int)_s.Preset, v => _s.Preset = (SpeedPreset)v, "성능 우선 (가장 가벼움)", "균형", "품질 우선"));

                var e2 = Card(f, "비트레이트 방식");
                Row(e2, "방식", Combo(380, (int)_s.Rate, v => { _s.Rate = (RateMode)v; UpdateRateUi(); UpdateBitrateInfo(); },
                    "CBR · 고정 비트레이트 (메모리 사용량 일정, 권장)", "VBR · 가변 비트레이트 (장면에 따라)", "고정 품질 (CQ / CRF / QP)"));
                _numBitrate = Number(1, 150, Math.Max(1, _s.BitrateKbps / 1000), v => { _s.BitrateKbps = v * 1000; UpdateBitrateInfo(); });
                Row(e2, "사용자 비트레이트", L.Row(_numBitrate, Unit("Mbps  ('사용자 지정' 프리셋일 때)")));
                _numQuality = Number(1, 51, _s.Quality, v => _s.Quality = v);
                Row(e2, "품질 값", L.Row(_numQuality, Unit("낮을수록 고화질 · 18~28 권장 ('고정 품질'일 때)")));
                UpdateRateUi();
            }

            if (_s.Level == UiLevel.Expert)
            {
                var x = Card(f, "전문가", "잘못 설정하면 녹화가 시작되지 않을 수 있습니다. 문제가 생기면 '간단' 모드의 [세부 설정 초기화]를 누르세요.");
                Row(x, "키프레임 간격", L.Row(Number(1, 10, _s.KeyframeSec, v => _s.KeyframeSec = v), Unit("초 (작을수록 저장 시작점이 정확, 용량↑)")));
                int[] bf = { -1, 0, 1, 2, 3, 4 };
                Row(x, "B-프레임", Combo(130, Math.Max(0, Array.IndexOf(bf, _s.BFrames)), v => _s.BFrames = bf[v], "인코더 기본", "0 (지연 최소)", "1", "2", "3", "4"));
                string[] prof = { "auto", "baseline", "main", "high", "main10" };
                Row(x, "프로필", Combo(160, Math.Max(0, Array.IndexOf(prof, _s.Profile)), v => _s.Profile = prof[v], "자동", "baseline", "main", "high", "main10 (HEVC 10bit)"));
                Row(x, "10비트", L.Stack(Switch("10비트 색 (HEVC/AV1 전용, 밴딩 감소)", _s.TenBit, v => _s.TenBit = v),
                                         Switch("HDR (BT.2020 · PQ, 실험적) — HDR 모니터 + HEVC/AV1", _s.Hdr, v => _s.Hdr = v)));
                Row(x, "색 범위", Switch("Full range (0-255) — 기본은 Limited(16-235)", _s.FullRange, v => _s.FullRange = v));
                Row(x, "GPU 직결", Switch("캡처 화면을 GPU 메모리에서 바로 인코딩 (NVENC/QSV, 실패 시 자동 호환 모드)", _s.ZeroCopy, v => _s.ZeroCopy = v));
                Row(x, "최대 메모리", L.Row(Number(128, 32768, _s.MaxMemoryMB, v => _s.MaxMemoryMB = v, 110, 128), Unit("MB (넘으면 오래된 부분부터 버림)")));
                Row(x, "녹화 우선순위", L.Stack(Combo(240, _s.FfmpegPriority, v => _s.FfmpegPriority = v, "낮음 (게임 우선)", "보통", "높음 (녹화 끊김 방지)"), L.Text("성능 프리셋이 '균형'일 때 씁니다. 다른 프리셋은 프리셋 값을 따릅니다.", true)));
                Row(x, "추가 인자", L.Stack(Input(_s.ExtraEncoderArgs, v => _s.ExtraEncoderArgs = v, 460), L.Text("비디오 인코더 뒤에 붙는 FFmpeg 인자. 예) -rc-lookahead 20  /  -aq-mode 2", true)));
            }
            UpdateBitrateInfo();

            // ── 성능 프리셋 ──
            var rl = Card(f, "성능 프리셋", "녹화의 PC 자원 사용량과 Windows 설정(우선순위 · 코어 · 전원)을 한 번에 정합니다.");
            int rmi = Math.Max(0, Array.IndexOf(ResourceLimits.Modes, ResourceLimits.Migrate(_s.ResMode)));
            Row(rl, "프리셋", L.Stack(
                Combo(420, rmi, v => { _s.ResMode = ResourceLimits.Modes[v]; BeginInvoke(new Action(() => ShowPage("record"))); },
                    ResourceLimits.Modes.Select(m => (object)(ResourceLimits.Label(m) + (m == "balanced" ? " (권장)" : ""))).ToArray()),
                L.Text(ResourceLimits.Desc(_s.ResMode), true),
                L.Text("녹화 상한은 [적용]으로 버퍼를 다시 켤 때 반영됩니다.", true)));
            if (ResourceLimits.Migrate(_s.ResMode) == "custom")
            {
                string[] pri = SystemTuning.PriorityNames;
                Row(rl, "최대 프레임", L.Row(Number(10, 240, _s.ResMaxFps, v => _s.ResMaxFps = v), Unit("fps")));
                int[] hs = { 0, 480, 720, 1080, 1440, 2160 };
                Row(rl, "최대 해상도", Combo(160, Math.Max(0, Array.IndexOf(hs, _s.ResMaxHeight)), v => _s.ResMaxHeight = hs[v], "제한 없음", "480p", "720p", "1080p", "1440p", "2160p"));
                Row(rl, "최대 비트레이트", L.Row(Number(1, 150, Math.Max(1, _s.ResMaxKbps / 1000), v => _s.ResMaxKbps = v * 1000), Unit("Mbps")));
                Row(rl, "최대 메모리", L.Row(Number(128, 32768, _s.ResMaxMemoryMB, v => _s.ResMaxMemoryMB = v, 110, 128), Unit("MB")));
                Row(rl, "인코더 속도", Combo(260, _s.ResSpeed + 1, v => _s.ResSpeed = v - 1, "고른 값 그대로", "가장 빠르게 (가벼움)", "균형", "품질 우선"));
                Row(rl, "녹화 CPU 우선순위", Combo(200, _s.ResFfPriority, v => _s.ResFfPriority = v, pri.Cast<object>().ToArray()));
                Row(rl, "녹화 GPU 우선순위", L.Stack(Combo(200, _s.ResGpuPriority, v => _s.ResGpuPriority = v, pri.Cast<object>().ToArray()),
                    L.Text("게임이 GPU 를 다 써도 녹화 인코더가 밀리지 않게 합니다 (Windows GPU 스케줄러).", true)));
                Row(rl, "ReNow 우선순위", Combo(200, _s.ResSelfPriority, v => _s.ResSelfPriority = v, pri.Cast<object>().ToArray()));
                Row(rl, "CPU 코어", L.Stack(Combo(260, Math.Max(0, Array.IndexOf(SystemTuning.CoreModes, _s.ResCores)), v => _s.ResCores = SystemTuning.CoreModes[v], SystemTuning.CoreNames.Cast<object>().ToArray()),
                    L.Text(SystemTuning.IsHybrid ? SystemTuning.CoreSummary() : "이 CPU 는 코어 종류가 하나라 바뀌지 않습니다 (" + SystemTuning.CoreSummary() + ")", true)));
                Row(rl, "전원 관리 (녹화 중)", L.Stack(Combo(260, Math.Max(0, Array.IndexOf(SystemTuning.PowerModes, _s.ResPower)), v => _s.ResPower = SystemTuning.PowerModes[v], SystemTuning.PowerNames.Cast<object>().ToArray()),
                    L.Text("버퍼가 켜져 있는 동안만 바꾸고, 버퍼를 끄거나 ReNow 를 끄면 원래대로 되돌립니다.", true)));
                Row(rl, "그 밖에", L.Stack(
                    Switch("CBR 강제 (메모리 사용량 일정)", _s.ResCbr, v => _s.ResCbr = v),
                    Switch("쉬는 동안 Windows 효율 모드", _s.ResEco, v => _s.ResEco = v),
                    Switch("창을 닫아 두면 메모리 반납 (녹화 중 제외)", _s.ResTrim, v => _s.ResTrim = v),
                    Switch("녹화 메모리 우선순위 낮춤 (게임 우선)", _s.ResMemLow, v => _s.ResMemLow = v),
                    Switch("1ms 정밀 타이머 (프레임 간격이 고르게, 녹화 중만)", _s.ResTimer, v => _s.ResTimer = v),
                    Switch("오디오 스레드 MMCSS (게임 부하에도 소리 끊김 방지)", _s.ResMmcss, v => _s.ResMmcss = v)));
            }
            var dvr = new TCheck("Windows 게임 바 백그라운드 녹화") { Checked = SystemTuning.GameDvrOn };
            dvr.CheckedChanged += (o, e) =>
            {
                try { SystemTuning.SetGameDvr(dvr.Checked); Log.Write("Windows 게임 바 녹화: " + (dvr.Checked ? "켬" : "끔")); }
                catch (Exception ex) { MessageBox.Show(this, ex.Message, "ReNow", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            };
            Row(rl, "게임 바", L.Stack(dvr, L.Text("켜져 있으면 Windows 도 같이 녹화해 GPU 를 두 번 씁니다. ReNow 를 쓴다면 끄는 것을 권장 (바로 적용 · 언제든 다시 켤 수 있음).", true)));
            Row(rl, "지금", L.Text((string.IsNullOrEmpty(ResourceLimits.LastNote) ? "버퍼를 켜면 여기에 적용된 내용이 표시됩니다" : ResourceLimits.LastNote)
                + " · 전원: " + SystemTuning.PowerNow() + (string.IsNullOrEmpty(ResourceLimits.PowerNote) ? "" : " (" + ResourceLimits.PowerNote + ")"), true));
        }

        sealed class EncItem { public string Id, Text; public override string ToString() => Text; }

        void FillEncoderCombo(TCombo c)
        {
            if (c == null) return;
            var items = new List<object>();
            var auto = Encoders.Resolve("auto", _app.Probe.Available, _s.Codec);
            items.Add(new EncItem { Id = "auto", Text = "자동 (권장) → " + auto.Display });
            foreach (var e in Encoders.All.Where(x => x.Codec == _s.Codec))
            {
                bool ok = _app.Probe.Available.Contains(e.Id);
                items.Add(new EncItem { Id = e.Id, Text = e.Display + (ok ? "  ✓" : "  (감지 안 됨)") });
            }
            int sel = items.FindIndex(i => ((EncItem)i).Id == _s.Encoder);
            c.SetItems(items, Math.Max(0, sel));
        }

        void UpdateRateUi()
        {
            if (_numBitrate == null || _numBitrate.IsDisposed) return;
            _numBitrate.Enabled = _s.Rate != RateMode.Quality;
            _numQuality.Enabled = _s.Rate == RateMode.Quality;
        }

        /// <summary>녹화 프리셋 카드: 기본 프리셋 · 내 프리셋 버튼, 지금 설정 저장</summary>
        void BuildPresetCard(FlowLayoutPanel f)
        {
            var t = T.Cur;
            var pc = Card(f, "녹화 프리셋", "고르면 해상도 · 프레임 · 비트레이트를 한 번에 맞춥니다. 아래에서 값을 바꾸면 '직접 설정'이 됩니다.");
            var cur = QualityPresets.Current(_s);
            var builtIn = new FlowLayoutPanel { AutoSize = true, WrapContents = true, BackColor = Color.Transparent, MaximumSize = new Size(T.Dpi(640), 0), Margin = Padding.Empty };
            foreach (var p in QualityPresets.BuiltIn) builtIn.Controls.Add(PresetButton(p, cur));
            Row(pc, "기본", builtIn);

            var user = QualityPresets.UserList(_s);
            var mine = new FlowLayoutPanel { AutoSize = true, WrapContents = true, BackColor = Color.Transparent, MaximumSize = new Size(T.Dpi(780), 0), Margin = Padding.Empty };
            foreach (var p in user)
            {
                mine.Controls.Add(PresetButton(p, cur));
                var del = new TButton("", BtnKind.Ghost, "") { Margin = new Padding(0, 0, T.Dpi(12), T.Dpi(6)) };
                var name = p.Name;
                del.Click += (s, e) =>
                {
                    if (I18n.Box(this, I18n.T("'" + name + "' 프리셋을 지울까요?"), "ReNow", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                    QualityPresets.Delete(_s, name); MarkDirty(); ShowPage("record");
                };
                mine.Controls.Add(del);
            }
            var save = new TButton("지금 설정을 내 프리셋으로 저장", BtnKind.Normal, "") { Margin = new Padding(0, 0, T.Dpi(6), T.Dpi(6)) };
            save.Click += (s, e) =>
            {
                string n = Prompt.Show(this, I18n.T("내 프리셋 저장"), I18n.T("프리셋 이름 (같은 이름이면 덮어씁니다)"), cur != null && cur.User ? cur.Name : "");
                if (string.IsNullOrWhiteSpace(n)) return;
                if (QualityPresets.BuiltIn.Any(b => b.Name == n.Trim())) { Msg("기본 프리셋과 같은 이름은 쓸 수 없습니다.", true); return; }
                QualityPresets.SaveCurrent(_s, n); MarkDirty(); ShowPage("record");
            };
            mine.Controls.Add(save);
            Row(pc, "내 프리셋", mine);
            string state = cur != null ? cur.Name + " — " + cur.Summary + (cur.Hint.Length > 0 ? "\n" + cur.Hint : "") : "직접 설정 (프리셋과 다름)";
            var now = L.Color_(state, t.Accent, true); now.MaximumSize = new Size(T.Dpi(780), 0);
            Row(pc, "지금", now);
        }

        ToolTip _tips;
        void Tip(Control c, string text)
        {
            if (_tips == null) { _tips = new ToolTip { InitialDelay = 300, AutoPopDelay = 15000 }; Disposed += (s, e) => _tips.Dispose(); }
            _tips.SetToolTip(c, I18n.T(text));
        }

        TButton PresetButton(QualityPreset p, QualityPreset cur)
        {
            bool on = cur != null && cur.Name == p.Name && cur.User == p.User;
            var b = new TButton(p.Name, on ? BtnKind.Primary : BtnKind.Normal) { Margin = new Padding(0, 0, T.Dpi(6), T.Dpi(6)) };
            Tip(b, p.Summary + (p.Hint.Length > 0 ? "\n" + p.Hint : ""));
            b.Click += (s, e) => { QualityPresets.Apply(_s, p); MarkDirty(); ShowPage("record"); };
            return b;
        }

        void UpdateBitrateInfo()
        {
            UpdateEstimate();
            if (_bitrateInfo == null || _bitrateInfo.IsDisposed) return;
            int w = 1920, h = 1080;
            var mon = WindowEnumerator.GetMonitors().FirstOrDefault(m => m.Index == _s.MonitorIndex);
            if (mon != null) { w = mon.Width; h = mon.Height; }
            Encoders.OutputSize(_s, w, h, out int ow, out int oh);
            var enc = Encoders.Resolve(_s.Encoder, _app.Probe.Available, _s.Codec);
            if (_s.Rate == RateMode.Quality && _s.Level != UiLevel.Simple) { _bitrateInfo.Text = $"고정 품질 {_s.Quality} · {ow}×{oh} {_s.FpsLabel}fps · {enc.Display}"; return; }
            var parts = new List<string>();
            for (int i = 0; i < 3; i++)
                parts.Add($"{Encoders.PresetNames[i]} {Encoders.PresetBitrate((BitratePreset)i, ow, oh, _s.Fps, enc.Codec) / 1000.0:0.#}");
            int cur = Encoders.EffectiveBitrate(_s, ow, oh, enc.Codec);
            _bitrateInfo.Text = $"{cur / 1000.0:0.#} Mbps  ·  {ow}×{oh} {_s.FpsLabel}fps {Encoders.CodecName(enc.Codec)}  ·  ({string.Join(" / ", parts)} Mbps)";
        }

        // ═════════════════════════════════════════════════════════════
        //  저장 · 단축키
        // ═════════════════════════════════════════════════════════════
        static readonly string[] Patterns =
        {
            "{prefix}_{target}_{date}_{time}{suffix}",
            "{target}_{datetime}",
            "{prefix} {target} {yyyy}.{MM}.{dd} {HH}.{mm}.{ss}{suffix}",
            "{prefix}_{count}_{target}{suffix}",
            "{date}/{prefix}_{time}{suffix}"
        };
        static readonly string[] ExtValues = { "mp4", "mkv", "mov", "ts" };
        Label _namePreview;

        void BuildSave(FlowLayoutPanel f)
        {
            PageHeader(f, "저장 · 단축키", "버퍼 길이와 단축키, 파일 이름 규칙을 정합니다.");
            var c = Card(f, "리플레이");
            Row(c, "리플레이 길이", L.Row(Number(5, 300, _s.ReplaySeconds, v => _s.ReplaySeconds = v, 110, 5), Unit("초 (단축키를 누른 시점에서 이만큼 거슬러 올라가 저장)")));
            Row(c, "녹화 방식", L.Stack(
                Combo(420, _s.CutAfterSave ? 1 : 0, v => _s.ReplayMode = v == 1 ? "cut" : "keep",
                    "버퍼 유지 (OBS 리플레이 버퍼 방식)", "저장 후 새로 시작 (NVIDIA 인스턴트 리플레이 · AMD ReLive 방식)"),
                Unit("버퍼 유지: 저장해도 버퍼가 그대로라 연달아 저장하면 같은 장면이 겹칠 수 있습니다.\n저장 후 새로 시작: 저장한 구간은 잘라 내고 그 뒤부터 다시 모읍니다 (겹치지 않음).")));
            Row(c, "짧게 저장", L.Row(Number(5, 600, _s.ShortSeconds, v => _s.ShortSeconds = v, 110, 5), Unit("초 (짧게 저장 단축키 · Medal의 '클립 길이')")));
            Row(c, "저장 지연", L.Row(Number(0, 30, _s.SaveDelaySec, v => _s.SaveDelaySec = v, 110), Unit("초 (단축키를 누른 뒤 이만큼 더 담고 저장 · 0 = 바로 저장)")));
            if (_s.Level != UiLevel.Expert)
                Row(c, "최대 메모리", L.Row(Number(128, 32768, _s.MaxMemoryMB, v => _s.MaxMemoryMB = v, 110, 128), Unit("MB (넘으면 오래된 부분부터 버림)")));

            var h = Card(f, "단축키", "칸을 클릭하고 원하는 키 조합을 누르세요 (Backspace = 해제). 게임 중에도 동작합니다.");
            Row(h, "리플레이 저장", HotkeyInput((Keys)_s.HotkeyKeys, k => _s.HotkeyKeys = (int)k));
            Row(h, "짧게 저장", HotkeyInput((Keys)_s.HotkeyShortKeys, k => _s.HotkeyShortKeys = (int)k));
            Row(h, "버퍼 켜기/끄기", HotkeyInput((Keys)_s.HotkeyToggleKeys, k => _s.HotkeyToggleKeys = (int)k));
            Row(h, "녹화 시작/종료", HotkeyInput((Keys)_s.HotkeyRecordKeys, k => _s.HotkeyRecordKeys = (int)k));
            Row(h, "녹화 일시정지", HotkeyInput((Keys)_s.HotkeyRecordPauseKeys, k => _s.HotkeyRecordPauseKeys = (int)k));
            Row(h, "스크린샷", L.Row(HotkeyInput((Keys)_s.HotkeyShotKeys, k => _s.HotkeyShotKeys = (int)k),
                Combo(110, _s.ShotFormat == "jpg" ? 1 : 0, v => _s.ShotFormat = v == 1 ? "jpg" : "png", "PNG", "JPG")));
            Span(h, L.Text("스크린샷은 지금 녹화되는 화면(리플레이 버퍼의 마지막 장면)을 저장 폴더에 그림으로 저장합니다. 버퍼가 꺼져 있으면 앞에 있는 창의 모니터를 찍습니다.", true, 760));
            Row(h, "오버레이 열기", L.Row(HotkeyInput((Keys)_s.PanelKeys, k => _s.PanelKeys = (int)k), Unit("ReNow 오버레이를 켰을 때만 (오버레이 · 알림 페이지)")));

            var fl = Card(f, "파일");
            var dir = Input(_s.SaveDirectory, v => { _s.SaveDirectory = v.Trim(); UpdateNamePreview(); }, 380);
            var browse = new TButton("찾아보기", BtnKind.Normal);
            browse.Click += (s, e) =>
            {
                using (var d = new FolderBrowserDialog { SelectedPath = dir.Text, Description = "리플레이를 저장할 폴더" })
                    if (d.ShowDialog(this) == DialogResult.OK) dir.Text = d.SelectedPath;
            };
            var open = new TButton("열기", BtnKind.Normal);
            open.Click += (s, e) => { try { Directory.CreateDirectory(dir.Text); Process.Start("explorer.exe", "\"" + dir.Text + "\""); } catch { } };
            Row(fl, "저장 경로", L.Row(dir, browse, open));
            Row(fl, "게임별 폴더", Switch("게임(대상)별 하위 폴더에 저장 (Medal/ShadowPlay 방식)", _s.SubfolderPerTarget, v => { _s.SubfolderPerTarget = v; UpdateNamePreview(); }));
            Row(fl, "앞 수식어", L.Row(Input(_s.FilePrefix, v => { _s.FilePrefix = v; UpdateNamePreview(); }, 200), Unit("예) Replay, 하이라이트")));
            Row(fl, "뒤 수식어", L.Row(Input(_s.FileSuffix, v => { _s.FileSuffix = v; UpdateNamePreview(); }, 200), Unit("예) _clutch")));
            var pat = Input(_s.FileNamePattern, v => { _s.FileNamePattern = string.IsNullOrWhiteSpace(v) ? Patterns[0] : v.Trim(); UpdateNamePreview(); }, 420);
            var presets = new TCombo(150, "형식 예시…");
            foreach (var p in Patterns) presets.Items.Add(p);
            presets.SelectedIndexChanged += (s, e) => { if (presets.SelectedIndex > 0) { pat.Text = Patterns[presets.SelectedIndex - 1]; presets.SelectedIndex = 0; } };
            Row(fl, "파일명 형식", L.Stack(L.Row(pat, presets), L.Text("사용 가능: " + FileNamer.TokenHelp + "  ('/'를 넣으면 하위 폴더)", true, 700)));
            Row(fl, "파일 형식", Combo(320, Math.Max(0, Array.IndexOf(ExtValues, _s.Extension)), v => { _s.Extension = ExtValues[v]; UpdateNamePreview(); },
                "mp4 — 호환성 최고 (권장)", "mkv — 손상에 강함", "mov — 편집 프로그램용", "ts — 변환 없이 즉시 저장"));
            _namePreview = L.Color_("", T.Cur.Accent);
            _namePreview.MaximumSize = new Size(T.Dpi(700), 0);
            Row(fl, "미리보기", _namePreview);
            UpdateNamePreview();

            var st = Card(f, "저장 공간 관리");
            Span(st, L.Text("ReNow 가 저장한 클립 · 녹화 · 스크린샷만 정리합니다 (같은 폴더의 다른 파일은 건드리지 않음). 지우지 않고 휴지통으로 옮깁니다.", true, 760));
            Row(st, "최대 용량", L.Row(Number(0, 10000, _s.StorageMaxGB, v => _s.StorageMaxGB = v, 110, 10), Unit("GB (넘으면 오래된 클립부터 휴지통으로 · 0 = 끔)")));
            Row(st, "보관 기간", L.Row(Number(0, 3650, _s.StorageMaxDays, v => _s.StorageMaxDays = v, 110, 1), Unit("일 (이보다 오래된 클립은 휴지통으로 · 0 = 끔)")));
            Row(st, "녹화 파일", Switch("녹화 파일(…_녹화)은 정리하지 않고 남겨 두기", _s.StorageKeepRecordings, v => _s.StorageKeepRecordings = v));
            Row(st, "여유 공간 경고", L.Row(Number(0, 500, _s.LowDiskGB, v => _s.LowDiskGB = v, 110), Unit("GB 보다 적게 남으면 저장할 때 알림 (0 = 끔)")));
            var plan = L.Text("", true, 620);
            var check = new TButton("지금 상태 보기", BtnKind.Normal, "");
            check.Click += (s, e) =>
            {
                var rm = Storage.Plan(_s, out long total, out int tracked);
                plan.Text = I18n.T($"ReNow 가 저장한 파일 {tracked}개 · {Storage.Gb(total)}") + "\n" +
                            (Storage.Enabled(_s) ? I18n.T($"지금 설정이면 {rm.Count}개 ({Storage.Gb(rm.Sum(x => x.Length))})를 휴지통으로 옮깁니다.") : I18n.T("정리가 꺼져 있습니다 (최대 용량 · 보관 기간이 0)."));
            };
            Row(st, "", L.Stack(check, plan));
            Span(st, L.Text("ReNow 1.2.0 부터 저장한 파일만 기록되어 정리 대상이 됩니다. 만든 지 10분이 안 된 파일은 정리하지 않습니다.", true, 760));
        }

        Control HotkeyInput(Keys value, Action<Keys> set)
        {
            var hb = new HotkeyBox();
            var wrap = new TInput(240, hb);
            hb.Keys = value;
            hb.Enter += (s, e) => _app.SuspendHotkey();
            hb.Leave += (s, e) => _app.ResumeHotkey();
            hb.TextChanged += (s, e) => { if (hb.Keys != value) { value = hb.Keys; set(hb.Keys); MarkDirty(); } };
            return wrap;
        }

        void UpdateNamePreview()
        {
            if (_namePreview == null || _namePreview.IsDisposed) return;
            string target = _s.Target == TargetKind.Window
                ? (_s.Match == MatchMode.Exe ? Path.GetFileNameWithoutExtension(_s.WindowExe ?? "") : _s.WindowTitle)
                : _s.Target == TargetKind.AutoGame ? "VALORANT" : "Display" + (_s.MonitorIndex + 1);
            if (string.IsNullOrEmpty(target)) target = "Game";
            target = FileNamer.Sanitize(target);
            string rel = FileNamer.BuildRelativePath(_s.FileNamePattern, _s.FilePrefix, _s.FileSuffix, target, DateTime.Now, _s.SaveCounter + 1, _s.ReplaySeconds, "AMF");
            string d = (_s.SaveDirectory ?? "").TrimEnd('\\');
            if (_s.SubfolderPerTarget) d += "\\" + target;
            _namePreview.Text = d + "\\" + rel + "." + _s.Extension;
        }

        // ═════════════════════════════════════════════════════════════
        //  자동 클립
        // ═════════════════════════════════════════════════════════════
        Label _autoStatus;

        void BuildAuto(FlowLayoutPanel f)
        {
            var t = T.Cur;
            PageHeader(f, "자동 클립", "게임 속 이벤트(킬·멀티킬·에이스 등)가 일어나면 자동으로 저장합니다. 연속 킬은 하나의 클립으로 묶습니다.");
            var c = Card(f, "자동 클립");
            Row(c, "사용", Switch("게임 이벤트에서 자동으로 클립 저장", _s.AutoClip, v => _s.AutoClip = v));
            Row(c, "이벤트 전", L.Row(Number(3, 120, _s.ClipBeforeSec, v => _s.ClipBeforeSec = v), Unit("초 (이벤트 이전 장면)")));
            Row(c, "이벤트 후", L.Row(Number(1, 30, _s.ClipAfterSec, v => _s.ClipAfterSec = v), Unit("초 동안 기다렸다가 저장 (연속 이벤트는 최대 12초까지 이어 붙임)")));
            Row(c, "최소 간격", L.Row(Number(0, 120, _s.ClipCooldownSec, v => _s.ClipCooldownSec = v), Unit("초 (너무 잦은 저장 방지)")));
            _autoStatus = L.Text("", true, 760);
            var test = new TButton("테스트 이벤트 보내기", BtnKind.Normal, "");
            test.Click += (s, e) =>
            {
                if (!_app.Settings.AutoClip) { Msg("먼저 '사용'을 켜고 [적용]을 누르세요."); return; }
                _app.Events.Trigger("Kill");
            };
            Row(c, "상태", L.Stack(_autoStatus, test));

            var lol = Card(f, "League of Legends", "라이브 클라이언트 API (게임 안에서만 동작, 별도 설정 불필요)");
            Row(lol, "사용", Switch("리그 오브 레전드 이벤트 감지", _s.AutoClipLol, v => _s.AutoClipLol = v));
            var evs = new[] { ("ChampionKill", "킬"), ("Multikill", "멀티킬 (더블~펜타)"), ("Ace", "에이스"), ("FirstBlood", "퍼스트 블러드"), ("DragonKill", "드래곤"), ("BaronKill", "바론"), ("HeraldKill", "전령"), ("TurretKilled", "포탑 파괴"), ("InhibKilled", "억제기 파괴"), ("Death", "데스 (내가 죽은 장면)") };
            var set = new HashSet<string>((_s.LolEvents ?? "").Split(','), StringComparer.OrdinalIgnoreCase);
            var flow = new FlowLayoutPanel { AutoSize = true, WrapContents = true, MaximumSize = new Size(T.Dpi(720), 0), BackColor = Color.Transparent, Margin = Padding.Empty };
            foreach (var (key, name) in evs)
            {
                var chk = new TCheck(name) { Checked = set.Contains(key) };
                chk.CheckedChanged += (s, e) =>
                {
                    if (chk.Checked) set.Add(key); else set.Remove(key);
                    _s.LolEvents = string.Join(",", set.Where(x => x.Length > 0));
                    MarkDirty();
                };
                flow.Controls.Add(chk);
            }
            Row(lol, "저장할 이벤트", flow);

            var gsi = Card(f, "CS2 · Dota 2", "Game State Integration: 게임이 이 PC의 ReNow 로 상태를 보냅니다. 설정 파일 설치가 한 번 필요합니다.");
            Row(gsi, "CS2", Switch("CS2: 킬 · 멀티킬 · 에이스 · MVP", _s.AutoClipCs2, v => _s.AutoClipCs2 = v));
            Row(gsi, "Dota 2", Switch("Dota 2: 킬 · 연속 킬", _s.AutoClipDota, v => _s.AutoClipDota = v));
            Row(gsi, "수신 포트", Number(1024, 65535, _s.GsiPort, v => _s.GsiPort = v, 110));
            var install = new TButton("게임에 설정 파일 설치", BtnKind.Normal, "");
            var res = L.Text("", true, 700);
            install.Click += (s, e) =>
            {
                try
                {
                    var done = GameEvents.InstallGsiConfigs(_s.GsiPort);
                    res.Text = done.Count == 0 ? "Steam 라이브러리에서 CS2 / Dota 2 를 찾지 못했습니다." : "설치 완료 (게임을 다시 시작하세요):\n" + string.Join("\n", done);
                }
                catch (Exception ex) { res.Text = "설치 실패: " + ex.Message; }
            };
            Row(gsi, "", L.Stack(install, res));

            // 이벤트 고르기 (체크하면 바로 _s 에 반영 · [적용]으로 저장)
            FlowLayoutPanel Picks((string key, string name)[] list, Func<string> get, Action<string> put)
            {
                var cur = new HashSet<string>((get() ?? "").Split(','), StringComparer.OrdinalIgnoreCase);
                var fl = new FlowLayoutPanel { AutoSize = true, WrapContents = true, MaximumSize = new Size(T.Dpi(720), 0), BackColor = Color.Transparent, Margin = Padding.Empty };
                foreach (var (key, name) in list)
                {
                    var chk = new TCheck(name) { Checked = cur.Contains(key) };
                    chk.CheckedChanged += (s, e) => { if (chk.Checked) cur.Add(key); else cur.Remove(key); put(string.Join(",", cur.Where(x => x.Length > 0))); MarkDirty(); };
                    fl.Controls.Add(chk);
                }
                return fl;
            }

            var rl = Card(f, "Rocket League", "Psyonix 공식 Stats API: 게임이 이 PC 안에서만 이벤트를 보냅니다. 설정 파일을 한 번 만들고 게임을 다시 켜야 합니다.");
            Row(rl, "사용", Switch("로켓 리그 이벤트 감지 (직접 플레이하는 차 기준)", _s.AutoClipRl, v => _s.AutoClipRl = v));
            Row(rl, "저장할 이벤트", Picks(GameEvents.RlEventList, () => _s.RlEvents, v => _s.RlEvents = v));
            Row(rl, "수신 포트", Number(1024, 65535, _s.RlPort, v => _s.RlPort = v, 110));
            var rlBtn = new TButton("Stats API 켜기 (설정 파일 만들기)", BtnKind.Normal, "\uE90F");
            var rlRes = L.Text("", true, 700);
            rlBtn.Click += (s, e) =>
            {
                try { rlRes.Text = "만들었습니다 (게임을 다시 시작하세요):\n" + GameEvents.InstallRlConfig(_s.RlPort); }
                catch (Exception ex) { rlRes.Text = "실패: " + ex.Message; }
            };
            Row(rl, "", L.Stack(rlBtn, rlRes));

            var f1 = Card(f, "F1 22 · 23 · 24 · 25", "게임의 UDP 텔레메트리를 받습니다. 게임 설정 › 텔레메트리 설정: UDP 텔레메트리 켬 · IP 127.0.0.1 · 포트 아래 값 · UDP 형식 = 게임 연도.");
            Row(f1, "사용", Switch("F1 이벤트 감지 (내 차 기준)", _s.AutoClipF1, v => _s.AutoClipF1 = v));
            Row(f1, "저장할 이벤트", Picks(GameEvents.F1EventList, () => _s.F1Events, v => _s.F1Events = v));
            Row(f1, "수신 포트", Number(1024, 65535, _s.F1Port, v => _s.F1Port = v, 110));
            Span(f1, L.Text("다른 텔레메트리 앱(SimHub 등)이 같은 포트를 쓰면 한쪽만 받을 수 있습니다. 그럴 땐 그 앱의 '포워딩' 기능으로 이 포트에 보내 주세요.", true, 760));

            var gl = Card(f, "자동 클립 지원 게임", "게임이 직접 이벤트를 알려 주는 게임만 됩니다.");
            Span(gl, L.Text("리그 오브 레전드 · CS2 · Dota 2 · 로켓 리그 · F1 22~25\n" +
                            "발로란트 · 오버워치 · 배틀그라운드 · 에이펙스 등은 게임이 이벤트를 외부에 알려 주지 않아 자동 클립을 할 수 없습니다 (화면 인식 방식은 지원하지 않음). 이런 게임은 저장 단축키를 쓰세요. '게임 자동 감지' 녹화 대상에는 들어 있습니다.", true, 760));
            UpdateAutoStatus();
        }

        void UpdateAutoStatus()
        {
            if (_autoStatus == null || _autoStatus.IsDisposed) return;
            var st = _app.Events.State;
            var s = _app.Settings;
            if (!s.AutoClip) { _autoStatus.Text = "꺼짐"; return; }
            _autoStatus.Text = $"LoL: {(s.AutoClipLol ? (st.LolConnected ? "● 게임 연결됨" : "대기 중 (게임 안에서 연결)") : "끔")}   ·   " +
                               $"CS2/Dota 2: {(s.AutoClipCs2 || s.AutoClipDota ? (st.GsiListening ? "● 수신 대기 중 (포트 " + s.GsiPort + ")" : "⚠ 수신 시작 실패") : "끔")}\n" +
                               $"로켓 리그: {(s.AutoClipRl ? (st.RlConnected ? "● 게임 연결됨" : "대기 중 (게임 실행 · Stats API 필요)") : "끔")}   ·   " +
                               $"F1: {(s.AutoClipF1 ? (st.F1Receiving ? "● 텔레메트리 받는 중" : st.F1Listening ? "수신 대기 중 (포트 " + s.F1Port + ")" : "⚠ 포트 열기 실패") : "끔")}" +
                               (st.LastEvent.Length > 0 ? $"\n마지막 이벤트: {TrayApp.TagName(st.LastEvent)} ({st.LastEventTime:HH:mm:ss}) · 오늘 자동 클립 {st.ClipsToday}개" : "");
        }
    }
}
