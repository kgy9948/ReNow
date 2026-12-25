using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ReplayLite.UI
{
    /// <summary>
    /// 개발용: 모든 테마 × 모든 페이지를 실제 화면에서 캡처한다.
    ///   ReNow.exe --profile test --shot C:\shots [--shot-max]
    /// --shot-max 를 주면 테마마다 최대화 상태의 제목 표시줄도 캡처한다.
    /// --shot-hidden: 화면 밖에 창을 두고 DrawToBitmap 으로 그린다 (게임 중에도 창이 보이지 않음)
    /// --shot-scale 150: 창 배율(%) · --shot-themes 0,1: 이 테마 번호만
    /// </summary>
    static class DevShots
    {
        public static bool Hidden;
        /// <summary>--shot-pages 에 dpi: 숨은 창도 모니터 배율을 따라 다시 만들어지게 (배율 시험)</summary>
        public static bool DpiTest;
        public static int Scale;
        public static int[] Themes;
        /// <summary>--shot-size 1600x1000: 창 크기 (화면 밖 캡처)</summary>
        public static Size WinSize;
        /// <summary>--shot-dump: 페이지마다 컨트롤 트리(종류 · 위치 · 크기)를 txt 로 (빈 공간 찾기)</summary>
        public static bool Dump;

        static ScrollableControl FindScroll(Control c)
        {
            foreach (Control k in c.Controls)
            {
                if (k is ScrollableControl sc && sc.AutoScroll && k.Visible) return sc;
                var r = FindScroll(k); if (r != null) return r;
            }
            return null;
        }

        static string Tree(Control c, int depth)
        {
            if (depth > 9) return "";
            var sb = new System.Text.StringBuilder();
            sb.Append(new string(' ', depth * 2)).Append(c.GetType().Name).Append(' ').Append(c.Bounds)
              .Append(c is ScrollableControl sc && sc.AutoScroll ? " scroll=" + sc.DisplayRectangle.Size : "")
              .Append(string.IsNullOrEmpty(c.Text) || c.Text.Length > 30 ? "" : " '" + c.Text + "'").AppendLine();
            foreach (Control k in c.Controls) sb.Append(Tree(k, depth + 1));
            return sb.ToString();
        }

        static readonly string[] Pages = { "home", "clips", "capture", "audio", "record", "save", "auto", "overlay", "link", "general", "theme", "labs" };

        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out RECT r, int size);
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }

        public static async void Run(TrayApp app, string dir, bool max, string[] only = null)
        {
            Directory.CreateDirectory(dir);
            string original = app.Settings.Theme;
            if (only != null && only.Length == 1 && only[0] == "swap") { await DevSwap.Run(app, dir); app.ExitThread(); return; }
            try
            {
                DpiTest = only != null && Array.IndexOf(only, "dpi") >= 0;
                if (Scale > 0) T.UiScale = T.ScaleOf(Scale);   // 저장하지 않음
                for (int i = 0; i < Theme.All.Length; i++)
                {
                    if (Themes != null && Array.IndexOf(Themes, i) < 0) continue;
                    var th = Theme.All[i];
                    app.CurrentForm?.Close();
                    await Task.Delay(300);
                    app.SetTheme(th.Name);
                    if (Hidden) app.OpenFormAt("home", Rectangle.Empty, true);
                    else app.OpenFormAt("home", new Rectangle(60, 60, 1120, 780));
                    var f = app.CurrentForm;
                    f.TopMost = !Hidden;
                    if (!WinSize.IsEmpty) { f.Size = WinSize; await Task.Delay(300); }
                    foreach (var p in only ?? Pages)
                    {
                        if (p == "dpi")
                        {
                            // 모니터마다: 그 모니터 바깥 모서리에 1픽셀만 걸치게 (창의 배율 = 겹친 모니터) → 다시 만들어진 창을 캡처
                            var spots = Screen.AllScreens.Select(sc => (b: sc.Bounds, left: Screen.AllScreens.All(o => o.Bounds.Left >= sc.Bounds.Left), name: new string(sc.DeviceName.Where(char.IsLetterOrDigit).ToArray()))).ToList();
                            spots.Add((spots[0].b, spots[0].left, spots[0].name + "_back"));
                            foreach (var (b, left, name) in spots)
                            {
                                for (int k = 0; k < 2; k++)   // 다시 만들어져 크기가 바뀌면 한 번 더 맞춤
                                {
                                    f = app.CurrentForm; if (f == null) break;
                                    f.Location = left ? new Point(b.Left - f.Width + 1, b.Top + 100) : new Point(b.Right - 1, b.Bottom - 1);
                                    await Task.Delay(1500);
                                }
                                f = app.CurrentForm; if (f == null) continue;
                                Log.Write($"배율 시험: {name} 위치 {f.Location} → DPI {ThemedForm.WindowDpi(f.Handle)} · MonScale {T.MonScale:0.00} · 창 {f.Size}");
                                foreach (var pg in new[] { "home", "general" }) { f.ShowPage(pg); await Task.Delay(700); Capture(f, Path.Combine(dir, $"{i}_dpi_{name}_{pg}.png")); }
                            }
                            f = app.CurrentForm; if (f == null) break;
                            continue;
                        }
                        if (p == "editor")
                        {
                            // 빠른 공유 · 편집: RENOW_EDITOR_CLIP 클립으로 창을 숨긴 채 열고, 자르기 · 빼기 · 세로 자르기 · 만들기를 차례로 해 보며 캡처
                            string clip = Environment.GetEnvironmentVariable("RENOW_EDITOR_CLIP");
                            if (string.IsNullOrEmpty(clip) || !File.Exists(clip)) { Log.Write("편집 시험: RENOW_EDITOR_CLIP 없음"); continue; }
                            var ed = new ClipEditor(app.Settings, clip) { StartPosition = FormStartPosition.Manual, ShowInTaskbar = false };
                            if (Hidden) { ed.Location = new Point(-32000 + 100, -32000 + 100); }
                            ed.Show();
                            await Task.Delay(3000);
                            Capture(ed, Path.Combine(dir, $"{i}_editor_1open.png"));
                            await ed.DevScript(async name => { await Task.Delay(1200); Capture(ed, Path.Combine(dir, $"{i}_editor_{name}.png")); },
                                               Environment.GetEnvironmentVariable("RENOW_EDITOR_TARGET") ?? "discord");
                            ed.Close();
                            continue;
                        }
                        if (p == "duo")
                        {
                            // 두 시점: RENOW_DUO = 내 영상|친구 영상 (만든 것)
                            var two = Environment.GetEnvironmentVariable("RENOW_DUO").Split('|'); var dd = new DuoDialog(app.Settings, two[0], two[1]) { StartPosition = FormStartPosition.Manual, ShowInTaskbar = false, Location = new Point(-31900, -31900) };
                            if (!WinSize.IsEmpty) dd.Size = WinSize; dd.Show(); await Task.Delay(5000); Capture(dd, Path.Combine(dir, $"{i}_duo_1.png")); Log.Write("두 시점 시험: " + dd.DevText);
                            dd.DevNudge(0.1); await Task.Delay(1200); Log.Write("두 시점 시험: " + dd.DevText); dd.DevNudge(-0.1);
                            for (int k = 0; k < 3; k++) { await dd.DevMake(k, k); Log.Write("두 시점 시험: " + dd.DevText + " " + Path.GetFileName(dd.ResultPath ?? "")); } await Task.Delay(300); Capture(dd, Path.Combine(dir, $"{i}_duo_2.png")); dd.Close(); continue;
                        }
                        if (p == "story")
                        {
                            var all = ClipLibrary.Scan(app.Settings); var sd = new StoryDialog(app.Settings, all.Where(c => !c.Name.Contains("녹화")).Reverse(), all) { StartPosition = FormStartPosition.Manual, ShowInTaskbar = false, Location = new Point(-31900, -31900) };
                            if (!WinSize.IsEmpty) sd.Size = WinSize; sd.Show(); await Task.Delay(2500); sd.DevUp(2); await Task.Delay(200); Capture(sd, Path.Combine(dir, $"{i}_story_1.png"));
                            var mk = sd.DevMake(); await Task.Delay(2500); Capture(sd, Path.Combine(dir, $"{i}_story_2.png")); await mk; await Task.Delay(300); Capture(sd, Path.Combine(dir, $"{i}_story_3.png")); Log.Write("이야기 시험: " + sd.DevText); sd.Close(); continue;
                        }
                        if (p == "peek")
                        {
                            while (app.Engine.Buffer.BufferedSeconds < 12) await Task.Delay(300);
                            var cpu = System.Diagnostics.Process.GetCurrentProcess(); var c0 = cpu.TotalProcessorTime; app.Peek(); await Task.Delay(3500);
                            using (var b = ReplayPeek.Dev.DevShot()) b.Save(Path.Combine(dir, $"{i}_peek_1.png"), ImageFormat.Png);
                            cpu.Refresh(); Log.Write("다시 보기 시험: " + ReplayPeek.Dev.DevState + $" · CPU {(cpu.TotalProcessorTime - c0).TotalMilliseconds / 35:0.0}%"); app.Peek(); await Task.Delay(2500);
                            using (var b = ReplayPeek.Dev.DevShot()) b.Save(Path.Combine(dir, $"{i}_peek_2slow.png"), ImageFormat.Png);
                            Log.Write("다시 보기 시험: " + ReplayPeek.Dev.DevState); app.Peek(); Log.Write("다시 보기 시험: 세 번째 → 보임 " + ReplayPeek.Showing);
                            app.Settings.PeekSeconds = 3; app.Peek(); await Task.Delay(6000); Log.Write("다시 보기 시험: 끝나면 스스로 닫힘 " + !ReplayPeek.Showing + " " + ReplayPeek.Dev?.DevState);
                            continue;
                        }
                        if (p == "picker")
                        {
                            // 되감아 고르기: 지금 버퍼로 화면 밖에서 열고, 고르기 · 재생 · 저장(그대로 · 정확히)을 해 보며 캡처
                            while (app.Engine.Buffer.BufferedSeconds < 24) await Task.Delay(500);
                            var h = app.Engine.Hold(); app.Held.Add(h);
                            var pk = new ReelPicker(app, h) { StartPosition = FormStartPosition.Manual, ShowInTaskbar = false, Location = new Point(-31900, -31900) };
                            if (!WinSize.IsEmpty) pk.Size = WinSize;
                            pk.Show(); await Task.Delay(4000); Capture(pk, Path.Combine(dir, $"{i}_picker_1open.png"));
                            pk.DevNote("마지막 한 명까지 잡음", 3); pk.DevStrip.Select(8.6, 17.2); pk.DevStrip.Pos = 12; await Task.Delay(200); pk.DevPlay(); await Task.Delay(2500); double at = pk.DevStrip.Pos; Capture(pk, Path.Combine(dir, $"{i}_picker_2play.png")); pk.DevPlay();
                            await pk.DevSave(false, "마지막 한 명까지 잡음", 3); Log.Write("고르기 시험: 재생 자리 " + at.ToString("0.00") + " · " + pk.DevText.Replace("\n", " "));
                            await pk.DevSave(true, "", 0); Log.Write("고르기 시험: " + pk.DevText.Replace("\n", " ")); await Task.Delay(300); Capture(pk, Path.Combine(dir, $"{i}_picker_3saved.png"));
                            if (app.Settings.LabSoundCue) { await pk.DevLearn(); Log.Write("고르기 시험: 길면 " + pk.DevText); pk.DevStrip.Select(9.6, 10.9); await pk.DevLearn(); Log.Write("고르기 시험: 신호 " + pk.DevText + " · 듣는 중 " + (AudioPipeSource.Tap != null)); app.CueHeard(0.9); await Task.Delay(300); Capture(pk, Path.Combine(dir, $"{i}_picker_4cue.png")); }
                            app.Held.Add(app.Engine.Hold()); pk.Close(); Log.Write("고르기 시험: 저장하고 닫으면 남은 것 " + app.Held.Count);
                            using (var nd = NoteDialog.Dev("Replay_Starfall_2026-12-25_21-04-10.mp4", "마지막 한 명까지 잡음", 3)) { nd.StartPosition = FormStartPosition.Manual; nd.Location = new Point(-31900, -31900); nd.Show(); await Task.Delay(400); Capture(nd, Path.Combine(dir, $"{i}_note.png")); }
                            continue;
                        }
                        if (p == "layout")
                        {
                            // 레이아웃 편집: 화면 밖에서 열고 비율 · 배치 · 끌기 · 크기 조절을 흉내 내 캡처. 결과 레이아웃을 layout.txt 로 (녹화와 맞는지 비교용)
                            var ed = new LayoutEditor(app.Settings, app.Engine) { StartPosition = FormStartPosition.Manual, ShowInTaskbar = false, Location = new Point(-31900, -31900) };
                            ed.Show();
                            await Task.Delay(3500);
                            Capture(ed, Path.Combine(dir, $"{i}_layout_1open.png"));
                            var sb = new System.Text.StringBuilder();
                            async Task Snap(string n)
                            {
                                await Task.Delay(500);
                                Capture(ed, Path.Combine(dir, $"{i}_layout_{n}.png"));
                                sb.AppendLine(n + " canvas=" + ed.DevCanvas.DevSize + " " + string.Join(" / ", ed.DevLayout.Items.Select(x => FormattableString.Invariant($"{x.Src} mode={x.Mode} hidden={x.Hidden} x={x.X:0.####} y={x.Y:0.####} w={x.W:0.####} h={x.H:0.####} aspect={x.Aspect:0.###}"))));
                            }
                            Size C() => ed.DevCanvas.DevSize;
                            PointF At(string src, double fx, double fy) { var it = ed.DevLayout.Get(src); return new PointF((float)((it.X + it.W * fx) * C().Width), (float)((it.Y + it.H * fy) * C().Height)); }
                            // 가로: 카메라를 왼쪽 위 모서리 근처로 끌어 놓고(맞춤) 오른쪽 아래 손잡이로 키우기
                            ed.DevRatio(1); ed.DevPreset(0); await Snap("2wide_preset");
                            var a = At(LayoutItem.Cam, 0.5, 0.5); var tl = At(LayoutItem.Cam, 0, 0);
                            ed.DevCanvas.DevDrag(a, new PointF(a.X - tl.X + 4, a.Y - tl.Y + 4)); await Snap("3wide_moved");
                            a = At(LayoutItem.Cam, 1, 1); ed.DevCanvas.DevDrag(a, new PointF(a.X + C().Width * 0.12f, a.Y + C().Height * 0.12f)); await Snap("4wide_resized");
                            ed.DevUndo(); await Snap("5undo");
                            // 세로: 카메라 위 · 화면 아래, 화면의 위쪽 변을 끌어 내리기
                            ed.DevRatio(2); ed.DevPreset(1); await Snap("6tall_preset");
                            ed.DevSelect(LayoutItem.Main); a = At(LayoutItem.Main, 0.5, 0); ed.DevCanvas.DevDrag(a, new PointF(a.X, a.Y + C().Height * 0.13f)); await Snap("7tall_resized");
                            // 직접 입력 비율 · 이름 붙여 저장 → 초기화 → 불러오기 → 지우기
                            var keep = ed.DevLayout.Copy(); ed.DevCustom(2, 3); await Snap("8custom");
                            ed.DevSave("RN-A"); ed.DevReset(); await Snap("9reset"); ed.DevLoad(1); await Snap("10loaded");
                            sb.AppendLine("saved=" + ed.Result.SavedLayouts.Count); ed.DevDelete(); sb.AppendLine("after delete=" + ed.Result.SavedLayouts.Count);
                            while (ed.DevLayout.RatioW != keep.RatioW || ed.DevLayout.RatioH != keep.RatioH) ed.DevUndo();
                            await Snap("11undone");
                            File.WriteAllText(Path.Combine(dir, $"{i}_layout.txt"), sb.ToString());
                            ed.DevAccept();
                            app.Settings.Layout = ed.Result.Layout; app.Settings.LayoutOn = true; app.Settings.Save();   // 시험 프로필에만
                            continue;
                        }
                        if (p == "overlaypanel")
                        {
                            // ReNow 오버레이: 화면 밖에 (뒤 화면 없이 · 포커스 안 뺏고) 열어 캡처 + 알림 모양 3가지 + 블러 (합성 그림)
                            var lay = app.Settings.Clone();
                            lay.PanelBackdrop = 3;
                            lay.PanelItems = "status,save,clips,mixer,settings";
                            lay.PanelSettings = "replay,preset,mode,autoclip,notify,indicator,desktop,mic";
                            var op = new OverlayPanel(app, lay) { DevNoActivate = true };
                            var size = op.Size;
                            op.Location = new Point(-32000 + 100, -32000 + 100);
                            op.Show();
                            op.Size = size;
                            await Task.Delay(2500);
                            using (var bmp = new Bitmap(op.Width, op.Height, PixelFormat.Format24bppRgb)) { op.DrawToBitmap(bmp, new Rectangle(Point.Empty, op.Size)); bmp.Save(Path.Combine(dir, $"{i}_overlaypanel.png"), ImageFormat.Png); }
                            if (Dump) File.WriteAllText(Path.Combine(dir, $"{i}_overlaypanel.txt"), Tree(op, 0));
                            op.CloseOverlay(false);
                            for (int st = 0; st < 3; st++)
                                using (var tt = new OverlayToast())
                                using (var bmp = tt.DevRender("리플레이 저장됨 · 30초", "Replay_2026-12-09_12-00-00.mp4", T.Cur.Rec, st))
                                    bmp.Save(Path.Combine(dir, $"{i}_toast{st}.png"), ImageFormat.Png);
                            using (var src = new Bitmap(960, 540))
                            {
                                using (var g = Graphics.FromImage(src))
                                {
                                    g.Clear(Color.SkyBlue);
                                    for (int y = 0; y < 540; y += 60) for (int x = (y / 60 % 2) * 60; x < 960; x += 120) g.FillRectangle(Brushes.DarkGreen, x, y, 60, 60);
                                    using (var fnt = new Font("Segoe UI", 48, FontStyle.Bold)) g.DrawString("GAME 123", fnt, Brushes.White, 300, 220);
                                }
                                using (var b = OverlayPanel.DevBlur(src)) b.Save(Path.Combine(dir, $"{i}_blur.png"), ImageFormat.Png);
                            }
                            continue;
                        }
                        if (p == "themesync")
                        {
                            Log.Write("테마 맞추기 시험: 시작 테마=" + original);
                            File.WriteAllText(ThemeSync.FilePath, "{ \"on\": true, \"theme\": \"기본\", \"follow\": false, \"from\": \"TapDeck\" }");
                            await Task.Delay(1800);
                            Log.Write("테마 맞추기 시험: 받은 뒤 Settings.Theme=" + app.Settings.Theme + " · T.Cur=" + T.Cur.Name);
                            f = app.CurrentForm; if (f == null) continue;
                            f.ShowPage("theme"); await Task.Delay(700);
                            Capture(f, Path.Combine(dir, $"{i}_themesync.png"));
                            original = app.Settings.Theme;
                            continue;
                        }
                        f.ShowPage(p);
                        await Task.Delay(p == "clips" || p == "capture" ? 1500 : 700);
                        if (p == "clips" && f is MainForm mf) { mf.DevPickMarked(); await Task.Delay(300); Log.Write("사건 줄 시험: " + mf.DevLine()); }
                        Capture(f, Path.Combine(dir, $"{i}_{p}.png"));
                        if (Dump) File.WriteAllText(Path.Combine(dir, $"{i}_{p}.txt"), Tree(f, 0));
                        if (Dump)
                        {
                            var sc = FindScroll(f);
                            if (sc != null && sc.VerticalScroll.Visible)
                            {
                                sc.AutoScrollPosition = new Point(0, sc.DisplayRectangle.Height);
                                await Task.Delay(300);
                                Capture(f, Path.Combine(dir, $"{i}_{p}_end.png"));
                            }
                        }
                    }
                    if (only != null || Hidden) continue;
                    // 좁은 창: 줄바꿈·넘침 확인
                    f.Bounds = new Rectangle(60, 60, 760, 760);
                    foreach (var p in new[] { "record", "audio", "capture" })
                    {
                        f.ShowPage(p);
                        await Task.Delay(800);
                        Capture(f, Path.Combine(dir, $"{i}_narrow_{p}.png"));
                    }
                    if (max)
                    {
                        f.ShowPage("home");
                        f.WindowState = FormWindowState.Maximized;
                        await Task.Delay(900);
                        var scr = Screen.FromControl(f).WorkingArea;
                        Grab(new Rectangle(scr.X, scr.Y, scr.Width, 80), Path.Combine(dir, $"{i}_max_title.png"));
                        f.WindowState = FormWindowState.Normal;
                        await Task.Delay(400);
                    }
                }
            }
            catch (Exception ex) { Log.Write("스크린샷 투어 오류: " + ex); }
            finally
            {
                app.CurrentForm?.Close();
                app.SetTheme(original);
                File.WriteAllText(Path.Combine(dir, "done.txt"), DateTime.Now.ToString("s"));
                app.ExitThread();
            }
        }

        /// <summary>--shot-wizard: 초기 설정 단계마다 화면 밖에서 캡처 (설정은 바꾸지 않음)</summary>
        public static async void RunWizard(TrayApp app, string dir)
        {
            Directory.CreateDirectory(dir);
            string original = app.Settings.Theme;
            Hidden = true;
            try
            {
                if (Scale > 0) T.UiScale = T.ScaleOf(Scale);
                foreach (int i in Themes ?? new[] { 0 })
                {
                    app.SetTheme(Theme.All[i].Name);
                    for (int st = 0; st < SetupWizard.Steps.Length; st++)
                    {
                        var w = new SetupWizard(app, null, st) { NoActivate = true, StartPosition = FormStartPosition.Manual, ShowInTaskbar = false, Location = new Point(-31900, -31900) };
                        w.Show();
                        await Task.Delay(st == 2 ? 1200 : 700);
                        Capture(w, Path.Combine(dir, $"wiz_{i}_{st}.png"));
                        w.Close(); w.Dispose();
                    }
                }
            }
            catch (Exception ex) { Log.Write("초기 설정 스크린샷 오류: " + ex); }
            finally
            {
                app.SetTheme(original);
                File.WriteAllText(Path.Combine(dir, "done.txt"), DateTime.Now.ToString("s"));
                app.ExitThread();
            }
        }

        static void Capture(Form f, string path)
        {
            if (Hidden)
            {
                using (var bmp = new Bitmap(f.Width, f.Height, PixelFormat.Format24bppRgb))
                {
                    f.DrawToBitmap(bmp, new Rectangle(Point.Empty, f.Size));
                    bmp.Save(path, ImageFormat.Png);
                }
                return;
            }
            // 보이지 않는 크기 조절 테두리를 뺀 실제 창 영역
            Rectangle r = f.Bounds;
            if (DwmGetWindowAttribute(f.Handle, 9, out RECT rc, Marshal.SizeOf(typeof(RECT))) == 0)
                r = Rectangle.FromLTRB(rc.L, rc.T, rc.R, rc.B);
            r.Inflate(6, 6);
            Grab(r, path);
        }

        static void Grab(Rectangle r, string path)
        {
            using (var bmp = new Bitmap(r.Width, r.Height, PixelFormat.Format24bppRgb))
            {
                using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(r.Location, Point.Empty, r.Size);
                bmp.Save(path, ImageFormat.Png);
            }
        }
    }
}
