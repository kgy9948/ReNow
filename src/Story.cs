using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace ReplayLite
{
    public sealed class StoryClip { public string Path, Title = ""; public double Seconds; }

    public sealed class StorySpec
    {
        public List<StoryClip> Clips = new List<StoryClip>();
        /// <summary>클립마다 마지막 몇 초만 (0 = 전부)</summary>
        public double Tail;
        public bool Titles = true, Even = true;
        /// <summary>결과 높이 (0 = 첫 클립과 같게)</summary>
        public int Height;
        public double LenOf(StoryClip c) => Tail > 0 && c.Seconds > Tail + 0.5 ? Tail : c.Seconds;
        public double Total => Clips.Sum(LenOf);
    }

    /// <summary>
    /// 이야기로 묶기: 여러 클립을 순서대로 한 영상으로. 앞머리에 짧은 제목을 띄우고 소리 크기를 비슷하게 맞춘다.
    /// 클립을 하나씩 같은 모양으로 만들어 둔 뒤 이어 붙인다 (한꺼번에 열지 않아 클립이 많아도 메모리가 늘지 않음). 원본은 건드리지 않는다.
    /// </summary>
    public static class Story
    {
        public const int Max = 40; public const double TitleSec = 2.8, Target = -16;
        static string Inv(double d) => d.ToString("0.####", CultureInfo.InvariantCulture);

        /// <summary>들리는 크기(LUFS). 소리가 없거나 잴 수 없으면 null</summary>
        public static double? Loudness(string ff, string path, double from, double len)
        {
            string o = Encoders.RunCapture(ff, $"-hide_banner -nostats -ss {Inv(from)} -t {Inv(len)} -i \"{path}\" -map 0:a:0 -vn -af ebur128=framelog=quiet -f null -", 120000, out int code);
            var m = Regex.Matches(o, @"\bI:\s+(-?[\d.]+|-inf|nan) LUFS"); if (code != 0 || m.Count == 0) return null;
            return double.TryParse(m[m.Count - 1].Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && v > -60 ? v : (double?)null;
        }

        /// <summary>몇 dB 올리고 내릴지 (12dB 까지만: 조용한 클립의 잡음이 튀어나오지 않게)</summary>
        public static double GainFor(double? lufs) => lufs == null ? 0 : Math.Max(-12, Math.Min(12, Target - lufs.Value));

        public static Size SizeFor(Size first, int height)
        {
            if (first.Width <= 0 || first.Height <= 0) first = new Size(1920, 1080);
            int s = Math.Min(first.Width, first.Height); double k = height > 0 && s > height ? height / (double)s : 1;      // 세로 영상이면 짧은 쪽 기준
            return new Size(Math.Max(2, (int)Math.Round(first.Width * k / 2) * 2), Math.Max(2, (int)Math.Round(first.Height * k / 2) * 2));
        }

        /// <summary>제목 그림 (투명 바탕): 왼쪽 아래에 색 막대와 글</summary>
        public static Bitmap TitleImage(string text, Size size, Color accent)
        {
            var b = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppArgb); int s = Math.Min(size.Width, size.Height); float px = Math.Max(14, s * 0.052f), m = s * 0.07f;
            using (var g = Graphics.FromImage(b)) using (var f = new Font("Malgun Gothic", px, FontStyle.Bold, GraphicsUnit.Pixel)) using (var sf = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.LineLimit })
            {
                g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
                float pad = px * 0.55f, maxW = size.Width - 2 * m - pad * 2 - px * 0.3f; var z = g.MeasureString(text, f, new SizeF(maxW, px * 3.1f), sf);
                var r = new RectangleF(m, size.Height - m - z.Height - pad, z.Width + pad * 2 + px * 0.2f, z.Height + pad);
                using (var bg = new SolidBrush(Color.FromArgb(190, 14, 14, 18))) g.FillRectangle(bg, r); using (var bar = new SolidBrush(accent)) g.FillRectangle(bar, r.X, r.Y, px * 0.18f, r.Height);
                g.DrawString(text, f, Brushes.White, new RectangleF(r.X + px * 0.2f + pad, r.Y + pad / 2, z.Width + 2, z.Height + 2), sf);
            }
            return b;
        }

        /// <summary>만들기. 결과 파일 경로</summary>
        public static async Task<string> Make(AppSettings s, StorySpec x, Color accent, Action<string, double> report, CancellationToken ct)
        {
            string ff = ReplayEngine.FindFfmpeg(s); if (ff == null) throw new InvalidOperationException(I18n.T("FFmpeg 가 없습니다 (일반 › FFmpeg 에서 받으세요)"));
            if (x.Clips.Count == 0) throw new InvalidOperationException(I18n.T("묶을 클립이 없습니다"));
            foreach (var c in x.Clips) { if (!File.Exists(c.Path)) throw new IOException(I18n.T("클립을 찾을 수 없습니다: ") + Path.GetFileName(c.Path)); if (c.Seconds <= 0) c.Seconds = ClipLibrary.ProbeDuration(s, c.Path); if (c.Seconds <= 0) throw new IOException(I18n.T("클립을 읽을 수 없습니다: ") + Path.GetFileName(c.Path)); }
            var size = SizeFor(QuickShare.ProbeSize(s, x.Clips[0].Path, out double fps0), x.Height); int fps = fps0 > 45 ? 60 : fps0 > 27 || fps0 <= 0 ? 30 : 25;
            string tmp = Path.Combine(Path.GetTempPath(), "Rewynd-story", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(tmp); string dst = null;
            try
            {
                double done = 0, total = x.Total; var list = new StringBuilder();
                for (int i = 0; i < x.Clips.Count; i++)
                {
                    ct.ThrowIfCancellationRequested(); var c = x.Clips[i]; double len = x.LenOf(c), from = c.Seconds - len; int frames = Math.Max(1, (int)Math.Floor(len * fps)); double exact = frames / (double)fps, at = done; string what = I18n.T($"클립 {i + 1}/{x.Clips.Count} 다듬는 중…");
                    report(what, at / total * 0.95); string file = await Task.Run(() => ClipLibrary.Seekable(s, c.Path)); bool audio = await Task.Run(() => ClipLibrary.AudioTrackCount(s, file) > 0); double gain = audio && x.Even ? await Task.Run(() => GainFor(Loudness(ff, file, from, len))) : 0;
                    var a = new StringBuilder($"-y -ss {Inv(from)} -t {Inv(len + 0.2)} -i \"{file}\" "); int n = 1; string title = null;
                    if (x.Titles && !string.IsNullOrWhiteSpace(c.Title)) { title = Path.Combine(tmp, i + ".png"); using (var b = TitleImage(c.Title.Trim(), size, accent)) b.Save(title, ImageFormat.Png); a.Append($"-loop 1 -framerate {fps} -t {Inv(Math.Min(TitleSec, exact))} -i \"{title}\" "); n++; }
                    if (!audio) a.Append($"-f lavfi -t {Inv(exact)} -i anullsrc=r=48000:cl=stereo ");
                    double off = Math.Min(TitleSec, exact) - 0.4;
                    a.Append($"-filter_complex \"[0:v:0]setpts=PTS-STARTPTS,fps={fps},scale={size.Width}:{size.Height}:force_original_aspect_ratio=decrease:flags=lanczos,pad={size.Width}:{size.Height}:(ow-iw)/2:(oh-ih)/2:black,setsar=1[p];");
                    if (title != null) a.Append($"[1:v]format=rgba,fade=t=in:st=0:d=0.3:alpha=1,fade=t=out:st={Inv(Math.Max(0, off))}:d=0.4:alpha=1[t];[p][t]overlay=0:0:eof_action=pass[q];"); else a.Append("[p]null[q];");
                    a.Append($"[q]tpad=stop_mode=clone:stop_duration=1,trim=end_frame={frames},format=yuv420p[v];");
                    a.Append(audio ? $"[0:a:0]asetpts=PTS-STARTPTS,aresample=48000:async=1:first_pts=0,aformat=sample_fmts=fltp:channel_layouts=stereo,volume={Inv(gain)}dB,alimiter=limit=0.9:level=0:latency=1," : $"[{n}:a]").Append($"apad,atrim=0:{Inv(exact)},afade=t=in:d=0.01,afade=t=out:st={Inv(Math.Max(0, exact - 0.01))}:d=0.01[a]\" ");
                    string part = Path.Combine(tmp, $"{i:000}.mov"); a.Append($"-map \"[v]\" -map \"[a]\" {ClipLibrary.H264Args(s, 0)}-r {fps} -video_track_timescale 60000 -c:a pcm_s16le -f mov \"{part}\"");
                    if (!await ClipLibrary.RunFfmpeg(s, a.ToString(), exact, new Direct(v => report(what, (at + len * v) / total * 0.95)), ct)) { ct.ThrowIfCancellationRequested(); throw new IOException(I18n.T("이 클립을 다듬지 못했습니다: ") + Path.GetFileName(c.Path)); }
                    list.Append("file '").Append(Path.GetFileName(part)).Append("'\n"); done += len;
                }
                string txt = Path.Combine(tmp, "list.txt"); File.WriteAllText(txt, list.ToString(), new UTF8Encoding(false)); report(I18n.T("하나로 잇는 중…"), 0.96);
                string root = ReplayEngine.ClipRoot(s); Directory.CreateDirectory(root); dst = FileNamer.MakeUnique(root, I18n.T("이야기") + "_" + DateTime.Now.ToString("yyyy-MM-dd_HH-mm"), "mp4");
                if (!await ClipLibrary.RunFfmpeg(s, $"-y -f concat -safe 0 -i \"{txt}\" -map 0:v:0 -map 0:a:0 -c:v copy -c:a aac -b:a 192k -movflags +faststart -f mp4 \"{dst}{SafeSave.Part}\"", total, null, ct)) { ct.ThrowIfCancellationRequested(); throw new IOException(I18n.T("클립을 잇지 못했습니다")); }
                File.Move(dst + SafeSave.Part, dst); report(I18n.T("다 됐습니다"), 1); Log.Write($"이야기: 클립 {x.Clips.Count}개 → {size.Width}×{size.Height}@{fps} {total:0}초"); return dst;
            }
            finally { FileNamer.Release(dst); try { if (dst != null) File.Delete(dst + SafeSave.Part); } catch { } try { Directory.Delete(tmp, true); } catch { } }
        }

        /// <summary>부른 스레드에서 바로 알리는 진행률</summary>
        sealed class Direct : IProgress<double> { readonly Action<double> _a; public Direct(Action<double> a) { _a = a; } public void Report(double v) => _a(v); }
    }
}
