using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace ReplayLite
{
    /// <summary>편집 결과로 만들 영상: 남길 구간들 · 화면 자르기 · 크기 · 용량</summary>
    public sealed class ExportSpec
    {
        public List<KeyValuePair<double, double>> Segments = new List<KeyValuePair<double, double>>();   // (시작, 끝) 초
        public Rectangle Crop;          // 원본 픽셀. Empty = 자르지 않음
        public int OutW, OutH;          // 고정 캔버스 (세로 9:16 등). 0 = 비율 유지
        public int MaxH;                // OutW == 0 일 때 높이 제한. 0 = 원본
        public int TargetMB;            // 용량 제한 (디스코드 등). 0 = 없음
        public int Kbps;                // 영상 비트레이트. 0 = 품질 기준
        public bool Gif;
        /// <summary>믹서로 바꾼 소리 (null = 원래 소리 그대로)</summary>
        public AudioMix Mix;
        public string Suffix = "_edit";
        /// <summary>용량을 넘겨 다시 만들 때 줄이는 정도</summary>
        public double Squeeze = 1;
        public double Duration => Segments.Sum(x => x.Value - x.Key);
    }

    /// <summary>편집 창 믹서: 따로 담긴 소리마다 음량 (1 = 그대로)</summary>
    public sealed class AudioMix
    {
        public EditTracks.Source Source;
        public float[] Gains;
        public bool Silent => Gains.All(g => g <= 0);
    }

    /// <summary>보낼 곳: 그곳 규격에 맞춰 만들고, 다 되면 할 일(클립보드 · 업로드 페이지 · 디스코드)</summary>
    public sealed class ShareTarget
    {
        public string Id, Name, Icon, Hint, Url;
        public int OutW, OutH, MaxH, TargetMB, Kbps, MaxSeconds;
        public bool Vertical => OutW > 0 && OutH > OutW;
        public bool Gif, Discord, Paste;
        public string Suffix = "_edit";
    }

    /// <summary>'전송 후 삭제': 만든 파일을 1분 뒤 휴지통으로 옮긴다 (다른 앱이 쓰는 중이면 15초 뒤 다시). 그 전에 ReNow 를 끄면 끌 때 옮긴다.</summary>
    public static class SentCleanup
    {
        public const int DelaySeconds = 60;
        // (경로, 만든 시각): 같은 이름으로 새로 만든 파일은 자기 차례(1분 뒤)에만 지운다
        static readonly List<KeyValuePair<string, DateTime>> _pending = new List<KeyValuePair<string, DateTime>>();

        public static void Schedule(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;
            var item = new KeyValuePair<string, DateTime>(path, File.GetLastWriteTimeUtc(path));
            lock (_pending) { if (_pending.Contains(item)) return; _pending.Add(item); }
            Task.Run(async () =>
            {
                await Task.Delay(DelaySeconds * 1000).ConfigureAwait(false);
                for (int i = 0; i < 20 && !TryRecycle(item); i++) await Task.Delay(15000).ConfigureAwait(false);
                lock (_pending) _pending.Remove(item);
            });
        }

        /// <summary>ReNow 를 끌 때: 아직 남은 파일을 바로 옮긴다</summary>
        public static void Flush()
        {
            KeyValuePair<string, DateTime>[] a; lock (_pending) a = _pending.ToArray();
            foreach (var p in a) TryRecycle(p);
        }

        /// <summary>없거나 다른 파일로 바뀌었으면 끝(true). 다른 앱이 열고 있으면 false (나중에 다시)</summary>
        static bool TryRecycle(KeyValuePair<string, DateTime> item)
        {
            string path = item.Key;
            try
            {
                if (!File.Exists(path) || File.GetLastWriteTimeUtc(path) != item.Value) return true;
                using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
                ClipLibrary.Recycle(path);
                Log.Write("전송 후 삭제: 휴지통으로 옮김 " + Path.GetFileName(path));
                return true;
            }
            catch (IOException) { return false; }
            catch (Exception ex) { Log.Write("전송 후 삭제 실패: " + ex.Message); return true; }
        }
    }

    /// <summary>빠른 공유: 컷 편집 결과를 보낼 곳 규격으로 만들고 보내기 쉽게 준비한다</summary>
    public static class QuickShare
    {
        public static ShareTarget[] Targets(AppSettings s) => new[]
        {
            new ShareTarget { Id = "file", Name = "파일로 저장", Icon = "", Hint = "원본 해상도 · 높은 화질 mp4 (H.264). 클립과 같은 폴더에 저장합니다.", Suffix = "_edit" },
            new ShareTarget { Id = "discord", Name = "디스코드", Icon = "", Discord = true, Paste = true, MaxH = 1080, TargetMB = Math.Max(1, s.ShareTargetMB), Url = "discord://-/channels/@me",
                              Hint = $"{Math.Max(1, s.ShareTargetMB)}MB 이하로 맞춤 (무료 업로드 한도, 연동 · 공유에서 바꿀 수 있음). 다 되면 클립보드에 넣어 두므로 채팅창에 붙여넣기(Ctrl+V)", Suffix = "_discord" },
            new ShareTarget { Id = "nitro", Name = "디스코드 (니트로)", Icon = "", Discord = true, Paste = true, TargetMB = 500, Url = "discord://-/channels/@me",
                              Hint = "500MB 이하로 맞춤 (니트로 업로드 한도) · 원본 해상도. 다 되면 클립보드에 넣어 두므로 채팅창에 붙여넣기(Ctrl+V)", Suffix = "_discord" },
            new ShareTarget { Id = "kakao", Name = "카카오톡", Icon = "", Paste = true, MaxH = 1080, Kbps = 8000,
                              Hint = "1080p · 가벼운 용량. 다 되면 클립보드에 넣어 두므로 채팅창에 붙여넣기(Ctrl+V)", Suffix = "_kakao" },
            new ShareTarget { Id = "youtube", Name = "유튜브", Icon = "", Url = "https://www.youtube.com/upload",
                              Hint = "원본 해상도 · 높은 화질. 업로드 페이지를 열고 파일을 탐색기에서 골라 둡니다 (끌어다 놓기)", Suffix = "_youtube" },
            new ShareTarget { Id = "shorts", Name = "유튜브 쇼츠", Icon = "", OutW = 1080, OutH = 1920, MaxSeconds = 180, Url = "https://www.youtube.com/upload",
                              Hint = "세로 9:16 · 1080×1920 · 3분 이하. 화면 자르기를 안 했으면 가운데를 세로로 자릅니다", Suffix = "_shorts" },
            new ShareTarget { Id = "reels", Name = "인스타그램 릴스", Icon = "", OutW = 1080, OutH = 1920, Url = "https://www.instagram.com/",
                              Hint = "세로 9:16 · 1080×1920. 인스타그램(웹)에서 '만들기'로 올리세요. 화면 자르기를 안 했으면 가운데를 세로로 자릅니다", Suffix = "_reels" },
            new ShareTarget { Id = "tiktok", Name = "틱톡", Icon = "", OutW = 1080, OutH = 1920, Url = "https://www.tiktok.com/upload",
                              Hint = "세로 9:16 · 1080×1920. 화면 자르기를 안 했으면 가운데를 세로로 자릅니다", Suffix = "_tiktok" },
            new ShareTarget { Id = "x", Name = "X (트위터)", Icon = "", MaxH = 1080, MaxSeconds = 140, Kbps = 8000, Url = "https://x.com/compose/post",
                              Hint = "1080p · 2분 20초 이하 (무료 계정 한도)", Suffix = "_x" },
            new ShareTarget { Id = "gif", Name = "GIF", Icon = "", Gif = true, MaxSeconds = 20, Paste = true,
                              Hint = "소리 없는 움짤 (폭 480 · 15fps · 20초 이하). 다 되면 클립보드에 넣어 둡니다", Suffix = "" },
        };

        /// <summary>원본 영상 크기 · 프레임 (ffmpeg -i 출력에서)</summary>
        public static Size ProbeSize(AppSettings s, string path, out double fps)
        {
            fps = 0;
            string ff = ReplayEngine.FindFfmpeg(s);
            if (ff == null) return Size.Empty;
            string o = Encoders.RunCapture(ff, $"-hide_banner -i \"{path}\"", 10000, out _);
            var m = Regex.Match(o, @"Stream #0:\d+.*?: Video: [^\n]*?, (\d{2,5})x(\d{2,5})");
            var f = Regex.Match(o, @"Stream #0:\d+.*?: Video: [^\n]*?, ([\d.]+) fps");
            if (f.Success) double.TryParse(f.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out fps);
            return m.Success ? new Size(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value)) : Size.Empty;
        }

        /// <summary>보낼 곳에 맞춘 내보내기 설정 (세로 대상인데 화면 자르기가 없으면 가운데 9:16)</summary>
        public static ExportSpec SpecFor(ShareTarget t, List<KeyValuePair<double, double>> segs, Rectangle crop, Size src)
        {
            var x = new ExportSpec { Segments = segs, Crop = crop, OutW = t.OutW, OutH = t.OutH, MaxH = t.MaxH, TargetMB = t.TargetMB, Kbps = t.Kbps, Gif = t.Gif, Suffix = t.Suffix };
            if (t.Vertical && crop.IsEmpty && src.Width > 0 && src.Height > 0 && src.Width * 16 > src.Height * 9)
            {
                int w = (src.Height * 9 / 16) & ~1;
                x.Crop = new Rectangle(((src.Width - w) / 2) & ~1, 0, w, src.Height);
            }
            return x;
        }

        /// <summary>결과 크기 (가로, 세로)</summary>
        public static Size OutSize(ExportSpec x, Size src)
        {
            if (x.Gif) { var b = x.Crop.IsEmpty ? src : x.Crop.Size; return b.Width > 0 ? new Size(480, (int)(480.0 * b.Height / b.Width) & ~1) : new Size(480, 270); }
            if (x.OutW > 0) return new Size(x.OutW, x.OutH);
            var c = x.Crop.IsEmpty ? src : x.Crop.Size;
            if (c.Width <= 0) return Size.Empty;
            int h = c.Height, mh = EffMaxH(x);
            if (mh > 0 && h > mh) h = mh;
            int w = (int)Math.Round(c.Width * (double)h / c.Height / 2.0) * 2;
            return new Size(w, h & ~1);
        }

        /// <summary>용량 제한이 있을 때 비트레이트(kbps): (영상, 오디오)</summary>
        static void SizeBudget(ExportSpec x, out int video, out int audio)
        {
            try { ClipLibrary.Budget(x.TargetMB, x.Duration, x.Squeeze, out video, out audio, out _); }
            catch (IOException) { video = 90; audio = 40; }   // 만들 때 알린다 (Export)
        }

        /// <summary>용량 제한 때문에 비트레이트가 낮으면 해상도도 낮춘다</summary>
        static int EffMaxH(ExportSpec x)
        {
            int mh = x.MaxH;
            if (x.TargetMB > 0 && x.OutW == 0)
            {
                SizeBudget(x, out int v, out _);
                int lim = v < 250 ? 240 : v < 600 ? 360 : v < 1200 ? 480 : v < 3000 ? 720 : v < 7000 ? 1080 : 0;
                if (lim > 0 && (mh == 0 || lim < mh)) mh = lim;
            }
            return mh;
        }

        /// <summary>예상 용량(MB)</summary>
        public static double EstimateMB(ExportSpec x, Size src, double fps)
        {
            double dur = x.Duration;
            if (x.TargetMB > 0) return Math.Min(x.TargetMB * 0.95, EstimateMB(new ExportSpec { Segments = x.Segments, Crop = x.Crop, OutW = x.OutW, OutH = x.OutH, MaxH = EffMaxH(x) }, src, fps));
            var o = OutSize(x, src);
            if (x.Gif) return o.Width * o.Height * 15 * dur * 0.08 / 8 / 1048576;
            int kbps = x.Kbps > 0 ? x.Kbps : Encoders.PresetBitrate(BitratePreset.High, o.Width, o.Height, (int)Math.Max(30, Math.Min(60, fps > 0 ? fps : 60)), "h264");
            return (kbps + 160) * dur / 8 / 1024;
        }

        static string Inv(double d) => d.ToString("0.###", CultureInfo.InvariantCulture);

        /// <summary>구간 하나의 소리: 트랙마다 음량 → 섞기 → 100% 를 넘겨 키웠으면 넘치지 않게 누름 → 구간 길이에 맞춤</summary>
        static string MixChain(AudioMix m, int input, int i, double seconds)
        {
            var sb = new StringBuilder(); int k = 0;
            for (int t = 0; t < m.Gains.Length; t++)
                if (m.Gains[t] > 0) sb.Append($"[{input}:a:{m.Source.Tracks[t]}]aresample=48000:async=1:first_pts=0,volume={Inv(m.Gains[t])}[m{i}_{k++}];");
            for (int t = 0; t < k; t++) sb.Append($"[m{i}_{t}]");
            sb.Append(k > 1 ? $"amix=inputs={k}:duration=longest:dropout_transition=0:normalize=0," : "anull,");
            if (m.Gains.Any(g => g > 1)) sb.Append("alimiter=limit=0.95:level=0:latency=1,");
            return sb.Append($"apad,atrim=0:{Inv(seconds)}[a{i}];").ToString();
        }

        /// <summary>만들기: 구간들을 이어 붙이고 · 자르고 · 크기를 맞춰 mp4(또는 gif)로</summary>
        public static async Task<string> Export(AppSettings s, string src, ExportSpec x, IProgress<double> progress, CancellationToken ct)
        {
            if (x.Segments.Count == 0 || x.Duration < 0.2) throw new InvalidOperationException("남길 구간이 없습니다");
            if (x.TargetMB > 0 && !x.Gif) ClipLibrary.Budget(x.TargetMB, x.Duration, x.Squeeze, out _, out _, out _);   // 담을 수 없으면 여기서 알림
            string orig = src, dir = Path.GetDirectoryName(src);
            string baseName = Path.GetFileNameWithoutExtension(src) + x.Suffix;
            string dst = FileNamer.MakeUnique(dir, baseName, x.Gif ? "gif" : "mp4");
            src = await Task.Run(() => ClipLibrary.Seekable(s, src));
            bool audio = !x.Gif && (x.Mix != null ? !x.Mix.Silent : ClipLibrary.AudioTrackCount(s, src) > 0);
            var srcSize = ProbeSize(s, src, out _);
            var a = new StringBuilder("-y ");
            // 구간마다 입력을 따로 열어 그 자리로 바로 이동 (처음부터 디코딩하지 않음 · 재인코딩이라 프레임 단위로 정확)
            foreach (var seg in x.Segments)
                a.Append($"-ss {Inv(seg.Key)} -to {Inv(seg.Value)} -i \"{src}\" ");
            // 믹서를 만졌으면: 따로 담긴 소리를 구간마다 열어 음량을 곱해 섞는다 (영상 입력 뒤에 이어지는 입력들)
            var mix = audio ? x.Mix : null;
            if (mix != null)
                foreach (var seg in x.Segments)
                    a.Append($"-ss {Inv(seg.Key)} -to {Inv(seg.Value)} -i \"{mix.Source.File}\" ");
            var fc = new StringBuilder();
            int n = x.Segments.Count;
            for (int i = 0; i < n; i++)
            {
                fc.Append($"[{i}:v:0]setpts=PTS-STARTPTS[v{i}];");
                if (mix != null) fc.Append(MixChain(mix, n + i, i, x.Segments[i].Value - x.Segments[i].Key));
                else if (audio) fc.Append($"[{i}:a:0]asetpts=PTS-STARTPTS[a{i}];");
            }
            if (n > 1)
            {
                for (int i = 0; i < n; i++) fc.Append($"[v{i}]").Append(audio ? $"[a{i}]" : "");
                fc.Append($"concat=n={n}:v=1:a={(audio ? 1 : 0)}[vc]" + (audio ? "[ac]" : "") + ";");
            }
            else
            {
                fc.Append("[v0]null[vc];");
                if (audio) fc.Append("[a0]anull[ac];");
            }
            var chain = new List<string>();
            if (!x.Crop.IsEmpty) chain.Add($"crop={x.Crop.Width & ~1}:{x.Crop.Height & ~1}:{x.Crop.X}:{x.Crop.Y}");
            if (x.Gif)
            {
                chain.Add("fps=15");
                chain.Add("scale=480:-1:flags=lanczos");
                fc.Append("[vc]").Append(string.Join(",", chain)).Append(",split[g1][g2];[g1]palettegen=stats_mode=diff[p];[g2][p]paletteuse=dither=bayer:bayer_scale=4[vo]");
                a.Append($"-filter_complex \"{fc}\" -map \"[vo]\" -loop 0 \"{dst}\"");
            }
            else
            {
                int vk = x.Kbps, ak = 160;
                if (x.TargetMB > 0) SizeBudget(x, out vk, out ak);
                if (x.OutW > 0)
                {
                    chain.Add($"scale={x.OutW}:{x.OutH}:force_original_aspect_ratio=decrease:flags=lanczos");
                    chain.Add($"pad={x.OutW}:{x.OutH}:(ow-iw)/2:(oh-ih)/2:black");
                }
                else
                {
                    int mh = EffMaxH(x);
                    if (mh > 0) chain.Add($"scale=-2:'min({mh},ih)':flags=lanczos");
                }
                chain.Add("setsar=1");
                if (x.TargetMB > 0 && vk < 2500) chain.Add("fps=30");   // 용량이 빠듯하면 30fps 로 (같은 용량에 더 선명)
                fc.Append("[vc]").Append(string.Join(",", chain)).Append("[vo]");
                a.Append($"-filter_complex \"{fc}\" -map \"[vo]\" ");
                if (audio) a.Append("-map \"[ac]\" ");
                a.Append(ClipLibrary.H264Args(s, vk));
                if (audio) a.Append($"-c:a aac -b:a {ak}k -ac 2 ");
                a.Append($"-movflags +faststart \"{dst}\"");
            }
            bool ok = await ClipLibrary.RunTo(s, a.ToString(), dst, x.Duration, progress, ct);
            if (!ok)
            {
                try { File.Delete(dst); } catch { }
                if (ct.IsCancellationRequested) throw new OperationCanceledException();
                throw new IOException("만들기 실패 (로그 확인)");
            }
            // 용량 제한을 넘었으면 (요란한 화면에서 인코더가 비트레이트를 못 지킴) 넘은 만큼 줄여 다시
            if (x.TargetMB > 0 && new FileInfo(dst).Length > x.TargetMB * 1048576L)
            {
                double over = new FileInfo(dst).Length / (x.TargetMB * 1048576.0);
                Log.Write($"빠른 공유: {over * x.TargetMB:0.0}MB > {x.TargetMB}MB → 더 작게 다시"); File.Delete(dst);
                if (x.Squeeze < 0.3) throw ClipLibrary.TooLong(x.TargetMB);
                x.Squeeze *= 0.93 / over; return await Export(s, orig, x, progress, ct);
            }
            Log.Write($"빠른 공유: {Path.GetFileName(dst)} ({new FileInfo(dst).Length / 1048576.0:0.0}MB, {x.Duration:0.0}초, {n}구간{(x.Crop.IsEmpty ? "" : ", 자르기 " + x.Crop)})");
            return dst;
        }

        /// <summary>탐색기에서 파일을 골라 둔 채 열기 (업로드 페이지로 끌어다 놓기 쉽게)</summary>
        public static void RevealInExplorer(string path)
        {
            try { Process.Start("explorer.exe", "/select,\"" + path + "\""); } catch { }
        }

        public static void OpenUrl(string url)
        {
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch (Exception ex) { Log.Write("열기 실패: " + url + " · " + ex.Message); }
        }
    }
}
