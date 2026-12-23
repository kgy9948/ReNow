using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace ReplayLite.Tests
{
    static partial class Runner
    {
        static void T_Overmax()
        {
            var b = B("djmax", new OvermaxFeed()); int q = 0; void E(string type, string payload) => b.F.Event("{\"protocol\":\"overmax-ipc/1\",\"type\":\"" + type + "\",\"seq\":" + ++q + ",\"ts_ms\":1770000000000,\"app_version\":\"0.5.0\",\"payload\":" + payload + "}"); string V(string rate, bool max, bool pb) => "{\"song_id\":1,\"mode\":\"4B\",\"diff\":\"SC\",\"rate\":" + rate + ",\"is_max_combo\":" + (max ? "true" : "false") + ",\"is_pb\":" + (pb ? "true" : "false") + "}";
            E("state_snapshot", "{\"scene\":\"Freestyle\",\"stable\":true,\"fullscreen\":true,\"context\":null}"); E("song_detected", "{\"song_id\":1,\"mode\":\"4B\",\"diff\":\"SC\",\"rate\":100.0,\"is_max_combo\":true}"); Eq("", b.Take(), "곡 고르기 화면의 기록"); E("scene_detected", "{\"scene\":\"Gameplay\"}"); var start = b.Now; b.Now = b.Now.AddSeconds(100); E("scene_detected", "{\"scene\":\"Paused\"}"); E("scene_detected", "{\"scene\":\"Gameplay\"}"); b.Now = b.Now.AddSeconds(30); E("scene_detected", "{\"scene\":\"ResultFreestyle\"}"); E("play_verified", V("99.71", true, true)); Eq("FullCombo", b.Take()); Eq(start.AddSeconds(-2), b.Spans[0].From.Value, "일시 정지해도 곡 시작부터"); Eq(true, b.Spans[0].Whole);
            b.Spans.Clear(); E("play_verified", V("100.0", true, false)); E("play_verified", V("98.1", false, true)); E("play_verified", V("99.5", false, false)); E("play_verified", V("90", false, false)); Eq("Perfect,NewRecord,HighRate,SongClear", b.Take()); Eq(150, (int)(b.Now - b.Spans[0].From.Value).TotalSeconds, "시작을 모르면 정한 길이"); int keep = q; q = keep - 1; E("play_verified", V("100", true, true)); Eq("", b.Take(), "같은 번호 반복"); q = keep;
            E("scene_detected", "{\"scene\":\"Gameplay\"}"); E("scene_detected", "{\"scene\":\"Freestyle\"}"); Eq("", b.Take(), "중간에 나감"); b.F.C.Set.Goal = 95; E("play_verified", V("96", false, false)); Eq("HighRate", b.Take()); b.F.Event("{\"type\":\"play_verified\"}"); Eq("SongClear", b.Take(), "빈 내용");
        }

        static void T_Osu()
        {
            var b = B("osu", new OsuFeed()); object S(int st, string who = "me", string miss = "0", double acc = 98.5, bool fail = false, int sb = 0) => J("{\"client\":\"lazer\",\"state\":{\"number\":" + st + ",\"name\":\"x\"},\"profile\":{\"name\":\"me\"},\"play\":{\"failed\":" + (fail ? "true" : "false") + ",\"playerName\":\"" + who + "\",\"hits\":{\"0\":" + miss + ",\"sliderBreaks\":" + sb + "}},\"resultsScreen\":{\"playerName\":\"" + who + "\",\"accuracy\":" + acc.ToString(System.Globalization.CultureInfo.InvariantCulture) + ",\"hits\":{\"0\":" + miss + "}}}");
            b.F.State(S(7)); Eq("", b.Take(), "결과창에서 붙음"); b.F.State(S(5)); b.F.State(S(2)); b.Now = b.Now.AddSeconds(90); b.F.State(S(7)); Eq("FullCombo", b.Take()); Eq(92, (int)(b.Now - b.Spans[0].From.Value).TotalSeconds); b.F.State(S(7)); b.F.State(S(5)); b.F.State(S(2)); b.F.State(S(7, miss: "3")); b.F.State(S(2)); b.F.State(S(7, acc: 100)); b.F.State(S(2, sb: 1)); b.F.State(S(7)); Eq("SongClear,Perfect,SongClear", b.Take(), "미스 · 100% · 슬라이더 놓침");
            b.F.State(S(2, "Other")); b.F.State(S(7, "Other")); Eq("", b.Take(), "남의 리플레이"); b.F.State(S(2)); b.F.State(S(2, fail: true)); b.F.State(S(2, fail: true)); b.F.State(S(7)); Eq("SongFail", b.Take()); b.F.State(J("{\"error\":\"not_ready\"}")); Eq("", b.Take());
        }

        static void T_BeatSaber()
        {
            var b = B("beatsaber", new BeatSaberFeed()); void H(string s) => b.F.HttpStatus(s); H("{\"event\":\"songStart\",\"time\":1,\"status\":{\"beatmap\":{\"songName\":\"x\",\"notesCount\":100}}}"); b.Now = b.Now.AddSeconds(120); string F(int miss, int max, string soft = "false") => "{\"event\":\"finished\",\"status\":{\"performance\":{\"score\":1,\"missedNotes\":" + miss + ",\"hitBombs\":0,\"maxCombo\":" + max + ",\"softFailed\":" + soft + "}}}"; H(F(0, 100)); H(F(0, 60)); H(F(1, 50)); H(F(0, 100, "true")); H("{\"event\":\"failed\"}"); H("{\"event\":\"noteCut\"}"); Eq("FullCombo,SongClear,SongClear,SongFail", b.Take()); Eq(122, (int)(b.Now - b.Spans[0].From.Value).TotalSeconds);
            b = B("beatsaber", new BeatSaberFeed()); string M(string i, string fin, string fail) => "{\"InLevel\":" + i + ",\"LevelFinished\":" + fin + ",\"LevelFailed\":" + fail + "}"; b.F.MapData(M("false", "true", "false")); Eq("", b.Take(), "지난 곡"); b.F.MapData(M("true", "false", "false")); b.F.Live("{\"FullCombo\":true}"); b.F.MapData(M("false", "true", "false")); b.F.MapData(M("true", "false", "false")); b.F.Live("{\"FullCombo\":false}"); b.F.MapData(M("true", "false", "true")); Eq("FullCombo,SongFail", b.Take());
        }

        // ── 화면 인식 틀: 그려 만든 그림으로 (실제 게임 화면이 아님) ──
        static Bitmap Draw(string kind, int kills = 0, int w = 1920, int h = 1080, int noise = 0)
        {
            var b = new Bitmap(w, h, PixelFormat.Format24bppRgb); using (var g = Graphics.FromImage(b))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias; using (var bg = new LinearGradientBrush(new Rectangle(0, 0, w, h), Color.FromArgb(20, 30, 60), Color.FromArgb(90, 40, 60), 45f)) g.FillRectangle(bg, 0, 0, w, h); float s = w / 1920f; void T(string t, float x, float y, float sz) { using (var f = new Font("Arial", sz * s, FontStyle.Bold, GraphicsUnit.Pixel)) g.DrawString(t, f, Brushes.White, x * s, y * s); }
                if (kind == "play") { T("LIFE", 100, 60, 60); T(kills.ToString(), 1700, 60, 80); } else if (kind != "none") { T("RESULT", 100, 60, 60); if (kind == "fc") T("MAX COMBO", 1200, 800, 70); if (kind == "pp") { T("MAX COMBO", 1200, 800, 70); T("PERFECT", 1200, 900, 70); } }
                var r = new Random(noise); for (int i = 0; i < noise * 200; i++) using (var br = new SolidBrush(Color.FromArgb(60, r.Next(256), r.Next(256), r.Next(256)))) g.FillRectangle(br, r.Next(w), r.Next(h), 4, 4);
            }
            return b;
        }
        static readonly RectangleF RHead = new RectangleF(0.05f, 0.05f, 0.15f, 0.07f), RFc = new RectangleF(0.62f, 0.74f, 0.24f, 0.07f), RPp = new RectangleF(0.62f, 0.83f, 0.2f, 0.07f), RK = new RectangleF(0.88f, 0.05f, 0.05f, 0.08f);
        static string MarkJson(RectangleF r, string kind, bool tpl = true, int kills = 0) { using (var b = Draw(kind, kills)) { var f = GrayFrame.FromBitmap(b, new RectangleF(0, 0, 1, 1)); string N(float v) => v.ToString("R", System.Globalization.CultureInfo.InvariantCulture); return "\"x\":" + N(r.X) + ",\"y\":" + N(r.Y) + ",\"w\":" + N(r.Width) + ",\"h\":" + N(r.Height) + ",\"tw\":32,\"th\":12,\"min\":0.85" + (tpl ? ",\"gray\":\"" + Convert.ToBase64String(f.Crop(r, 32, 12)) + "\"" : ""); } }
        static string DefJson() => "{\"games\":[{\"id\":\"djmax\",\"exe\":\"DJMAX RESPECT V.exe\",\"on\":true,\"length\":150,\"confirm\":2,\"screens\":[{\"id\":\"play\",\"role\":\"play\",\"marks\":[{" + MarkJson(RHead, "play") + "}]},{\"id\":\"result\",\"role\":\"result\",\"marks\":[{" + MarkJson(RHead, "fc") + "}],\"events\":[{\"event\":\"Perfect\",\"marks\":[{" + MarkJson(RPp, "pp") + "}]},{\"event\":\"FullCombo\",\"marks\":[{" + MarkJson(RFc, "fc") + "}]}]}],\"counters\":[{\"event\":\"Kill\",\"while\":\"play\"," + MarkJson(RK, "play", false) + "}]}]}";

        static void T_Screen()
        {
            var ship = ScreenDef.Parse(File.ReadAllText(Path.Combine(FindRepo(), @"src\Auto\screens.json"))); Eq(3, ship.Count, "들어 있는 정의"); Eq(0, ship.Count(d => d.Ready), "샘플이 없어 모두 꺼짐"); Eq(0, ScreenDef.All.Count(d => d.Ready)); var on = new AppSettings { AutoClip = true }; foreach (var d in ship) Eq(null, ScreenDef.For(on, d.Exe, 1920, 1080), d.Id);
            foreach (var bad in new[] { "{\"games\":[{\"id\":\"a\",\"exe\":\"b\",\"on\":true,\"screens\":[{\"id\":\"p\",\"marks\":[{\"x\":0.9,\"y\":0,\"w\":0.5,\"h\":0.1,\"gray\":\"\"}]}]}]}", "{\"games\":[{\"id\":\"a\",\"exe\":\"b\",\"screens\":[{\"id\":\"p\",\"marks\":[]}]}]}", "{\"games\":[5]}", "{}" }) Eq(0, ScreenDef.Parse(bad).Count, "잘못된 정의");
            Eq(true, ScreenDef.Is16x9(2560, 1440)); Eq(false, ScreenDef.Is16x9(2560, 1080)); Eq(false, ScreenDef.Is16x9(1920, 1200));
            var def = ScreenDef.Parse(DefJson()).Single(); Eq(true, def.Ready); var o = new List<string>(); var sp = new List<ClipSpan>(); var now = new DateTime(2026, 1, 1); var r = new ScreenReader(def, (t, s) => { o.Add(t); sp.Add(s); }, () => now); string Take() { var x = string.Join(",", o); o.Clear(); return x; }
            void F(string k, int kills = 0, int n = 1, int w = 1920, int noise = 0, int q = 80) { for (int i = 0; i < n; i++) { now = now.AddSeconds(0.33); var bd = def.Bounds(); using (var b = Draw(k, kills, w, w * 9 / 16, noise)) using (var c = b.Clone(new RectangleF(bd.X * b.Width, bd.Y * b.Height, bd.Width * b.Width, bd.Height * b.Height), PixelFormat.Format24bppRgb)) using (var sm = new Bitmap(c, 640, Math.Max(2, 640 * c.Height / c.Width))) using (var ms = new MemoryStream()) { var enc = ImageCodecInfo.GetImageEncoders().First(e => e.MimeType == "image/jpeg"); var ep = new EncoderParameters(1); ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, (long)q); sm.Save(ms, enc, ep); r.Jpeg(ms.ToArray()); } } }
            F("none", 0, 3); F("fc"); F("none", 0, 2); Eq("", Take(), "한 장만 보인 화면"); F("play", 0, 4); var st = now; F("play", 1); F("play", 0, 3); Eq("", Take(), "숫자가 한 장만 바뀜"); F("play", 1, 4); Eq("Kill", Take()); F("play", 1, 3, 1920, 3); Eq("", Take(), "잡티"); F("play", 2, 3, 2560); Eq("Kill", Take(), "1440p");
            now = now.AddSeconds(100); F("fc", 0, 5); Eq("FullCombo", Take(), "결과창에서 한 번"); Eq(true, sp.Last().Whole && (now - sp.Last().From.Value).TotalSeconds > 100, "곡 시작부터"); F("none", 0, 3); F("pp", 0, 4); Eq("Perfect", Take(), "앞에 적은 것 먼저"); Eq(true, Math.Abs((now - sp.Last().From.Value).TotalSeconds - 150) < 3, "시작을 모르면 정한 길이"); F("none", 0, 3); F("result", 0, 4); Eq("", Take(), "표시 없는 결과창");
            Console.WriteLine($"    프레임 하나 읽기 평균 {r.CostMs:0.0} ms"); Eq(true, r.CostMs < 100);
            string fil = def.Filter(true, "bgra"); Eq(true, fil.StartsWith("fps=3,hwdownload,format=bgra,crop=") && fil.Contains("scale=")); r.Jpeg(new byte[] { 1, 2, 3 });
        }
        internal static string FindRepo() { var d = AppDomain.CurrentDomain.BaseDirectory; while (d != null && !File.Exists(Path.Combine(d, "ReplayLite.csproj"))) d = Path.GetDirectoryName(d); return d; }

        // ── 실제 소켓으로: 포트를 게임이 켜져 있을 때만 여는지 · 충돌 안내 · 외부 API 는 이 PC 안에서만 ──
        static int FreePort() { var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); int p = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop(); return p; }
        static void T_LiveSockets()
        {
            int port = FreePort(); var b = B("wreckfest2", new Wreckfest2Feed(), null, true, g => g.Port = port); using (var u = new UdpClient()) { var th = new Thread(() => { for (int i = 0; i < 6; i++) b.F.Tick(); }); th.Start(); Thread.Sleep(300); foreach (int wr in new[] { 0, 1 }) { var p = new byte[1218]; Put(p, 0, 1869769584u); p[5] = 32; p[16] = 2; p[20] = 3; Put(p, 22, (ushort)wr); u.Send(p, p.Length, "127.0.0.1", port); } Thread.Sleep(300); Eq(true, b.F.Connected); th.Join(8000); Eq("Wreck", b.Take()); b.F.Dispose(); }
            using (var hold = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp)) { hold.ExclusiveAddressUse = true; hold.Bind(new IPEndPoint(IPAddress.Loopback, port)); var c = B("wreckfest2", new Wreckfest2Feed(), null, true, g => g.Port = port); var th = new Thread(c.F.Tick); th.Start(); Thread.Sleep(400); Eq(true, c.F.Note.Contains(port.ToString()), "포트 충돌 안내"); Eq(true, c.F.Check().StartsWith("✗")); c.F.Dispose(); th.Join(7000); }
            // 게임이 없으면 포트도 스레드도 없음
            var s = new AppSettings { AutoClip = true, F1Port = port, GsiPort = FreePort() }; using (var ev = new GameEvents(() => s, (a, x) => { })) { int before = System.Diagnostics.Process.GetCurrentProcess().Threads.Count; ev.Restart(); Thread.Sleep(500); using (var t = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp)) { t.ExclusiveAddressUse = true; bool ok = true; try { t.Bind(new IPEndPoint(IPAddress.Any, port)); } catch (SocketException) { ok = false; } Eq(true, ok, "게임이 없으면 F1 포트를 열지 않음"); } Eq(GameEvents.Link.Waiting, ev.LinkOf(GameDef.Get("f1")).link); }
            // Overmax 흉내: SSE 한 번
            int op = FreePort(); var srv = new HttpListener(); srv.Prefixes.Add("http://127.0.0.1:" + op + "/"); srv.Start(); var o = B("djmax", new OvermaxFeed(), null, true, g => { g.Port = op; g.Path = Path.Combine(Tmp, "om"); }); Directory.CreateDirectory(Path.Combine(Tmp, @"om\cache")); File.WriteAllText(Path.Combine(Tmp, @"om\cache\ipc_endpoint.json"), "{\"protocol\":\"overmax-ipc/1\",\"host\":\"127.0.0.1\",\"port\":" + op + "}"); var sv = new Thread(() => { try { var c = srv.GetContext(); var x = Encoding.UTF8.GetBytes(": ping\n\nevent: play_verified\ndata: {\"type\":\"play_verified\",\"seq\":1,\"payload\":{\"rate\":100.0,\"is_max_combo\":true,\"is_pb\":true}}\n\n"); c.Response.ContentType = "text/event-stream"; c.Response.OutputStream.Write(x, 0, x.Length); c.Response.Close(); } catch { } }); sv.Start(); if (System.Diagnostics.Process.GetProcessesByName("overmax").Length == 0) { o.F.Tick(); Eq("Perfect", o.Take()); } srv.Close();
        }
    }
}
