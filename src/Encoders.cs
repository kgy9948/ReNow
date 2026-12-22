using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace ReplayLite
{
    public enum EncoderFamily { Nvenc, Amf, Qsv, Software }

    public sealed class EncoderDef
    {
        public string Id;          // FFmpeg 인코더 이름
        public string Display;
        public string Short;       // 파일명 {encoder} 토큰용
        public EncoderFamily Family;
        public string Codec;       // h264 / hevc / av1
        public bool Hevc => Codec == "hevc";
        public bool Hardware => Family != EncoderFamily.Software;
        public bool Supports10Bit => Codec != "h264";
        public override string ToString() => Display;
    }

    public static class Encoders
    {
        public static readonly EncoderDef[] All =
        {
            new EncoderDef { Id = "h264_nvenc", Display = "NVIDIA NVENC · H.264",            Short = "NVENC",      Family = EncoderFamily.Nvenc, Codec = "h264" },
            new EncoderDef { Id = "hevc_nvenc", Display = "NVIDIA NVENC · HEVC(H.265)",      Short = "NVENC-HEVC", Family = EncoderFamily.Nvenc, Codec = "hevc" },
            new EncoderDef { Id = "av1_nvenc",  Display = "NVIDIA NVENC · AV1 (RTX 40+)",    Short = "NVENC-AV1",  Family = EncoderFamily.Nvenc, Codec = "av1" },
            new EncoderDef { Id = "h264_amf",   Display = "AMD AMF · H.264",                 Short = "AMF",        Family = EncoderFamily.Amf,   Codec = "h264" },
            new EncoderDef { Id = "hevc_amf",   Display = "AMD AMF · HEVC(H.265)",           Short = "AMF-HEVC",   Family = EncoderFamily.Amf,   Codec = "hevc" },
            new EncoderDef { Id = "av1_amf",    Display = "AMD AMF · AV1 (RX 7000+)",        Short = "AMF-AV1",    Family = EncoderFamily.Amf,   Codec = "av1" },
            new EncoderDef { Id = "h264_qsv",   Display = "Intel Quick Sync · H.264",        Short = "QSV",        Family = EncoderFamily.Qsv,   Codec = "h264" },
            new EncoderDef { Id = "hevc_qsv",   Display = "Intel Quick Sync · HEVC(H.265)",  Short = "QSV-HEVC",   Family = EncoderFamily.Qsv,   Codec = "hevc" },
            new EncoderDef { Id = "av1_qsv",    Display = "Intel Quick Sync · AV1 (Arc)",    Short = "QSV-AV1",    Family = EncoderFamily.Qsv,   Codec = "av1" },
            new EncoderDef { Id = "libx264",    Display = "소프트웨어 x264 · H.264 (CPU)",   Short = "x264",       Family = EncoderFamily.Software, Codec = "h264" },
            new EncoderDef { Id = "libx265",    Display = "소프트웨어 x265 · HEVC (CPU, 무거움)", Short = "x265",  Family = EncoderFamily.Software, Codec = "hevc" },
            new EncoderDef { Id = "libsvtav1",  Display = "소프트웨어 SVT-AV1 (CPU, 무거움)", Short = "SVT-AV1",   Family = EncoderFamily.Software, Codec = "av1" },
        };

        public static readonly string[] Codecs = { "h264", "hevc", "av1" };
        public static string CodecName(string c) => c == "hevc" ? "HEVC (H.265)" : c == "av1" ? "AV1" : "H.264";

        public static EncoderDef Get(string id) => All.FirstOrDefault(e => e.Id == id);

        /// <summary>"자동": 선택한 코덱에서 NVENC > AMF > QSV > 소프트웨어. 그 코덱의 하드웨어가 없으면 H.264 하드웨어로 대체.</summary>
        public static EncoderDef Resolve(string setting, ICollection<string> available, string codec = "h264")
        {
            if (setting != "auto")
            {
                var e = Get(setting);
                if (e != null) return e;
            }
            codec = string.IsNullOrEmpty(codec) ? "h264" : codec;
            foreach (var fam in new[] { EncoderFamily.Nvenc, EncoderFamily.Amf, EncoderFamily.Qsv })
            {
                var e = All.FirstOrDefault(x => x.Family == fam && x.Codec == codec);
                if (e != null && available != null && available.Contains(e.Id)) return e;
            }
            if (codec != "h264")
            {
                // 하드웨어 HEVC/AV1 이 없으면 CPU 로 무겁게 돌리기보다 하드웨어 H.264 를 쓴다
                var hw = Resolve("auto", available, "h264");
                if (hw.Hardware) return hw;
                var sw = All.FirstOrDefault(x => x.Family == EncoderFamily.Software && x.Codec == codec);
                if (sw != null && available != null && available.Contains(sw.Id)) return sw;
            }
            return Get("libx264");
        }

        // ─────────────────────────────────────────────────────────────
        //  비트레이트 프리셋 (필수 / 권장 / 상향)
        // ─────────────────────────────────────────────────────────────
        static readonly double[] PresetBpp = { 0.065, 0.11, 0.18 };
        public static readonly string[] PresetNames = { "필수", "권장", "상향", "사용자 지정" };
        public static readonly string[] PresetHints =
        {
            "메모리·용량 최소. 빠른 움직임에서 뭉개짐이 보일 수 있음",
            "대부분의 게임에서 깨끗한 화질 (기본)",
            "빠른 FPS·레이싱 게임, 편집·업로드용 고화질",
            "직접 비트레이트를 정합니다"
        };

        /// <summary>해상도·FPS·코덱에 맞춘 비트레이트(kbps). H.264 1080p60 기준 필수 ≈8 · 권장 ≈15 · 상향 ≈25 Mbps</summary>
        public static int PresetBitrate(BitratePreset p, int width, int height, int fps, string codec)
        {
            if (p == BitratePreset.Custom) p = BitratePreset.Recommended;
            if (width <= 0 || height <= 0) { width = 1920; height = 1080; }
            fps = Math.Max(10, fps);
            double pixels = (double)width * height;
            double bpp = PresetBpp[(int)p] * Math.Pow(1920.0 * 1080 / pixels, 0.25);  // 저해상도일수록 픽셀당 비트를 더
            double effFps = fps <= 60 ? fps : 60 + (fps - 60) * 0.6;                     // 고주사율은 프레임 간 유사도가 높음
            double kbps = pixels * effFps * bpp / 1000.0;
            if (codec == "hevc") kbps *= 0.7;
            else if (codec == "av1") kbps *= 0.6;
            int r = (int)(Math.Round(kbps / 500.0) * 500);
            return Math.Max(1500, Math.Min(150000, r));
        }

        public static void OutputSize(AppSettings s, int srcW, int srcH, out int w, out int h)
        {
            w = srcW; h = srcH;
            if (s.OutputHeight > 0 && srcH > s.OutputHeight && srcW > 0)
            {
                h = s.OutputHeight;
                w = (int)Math.Round(srcW * (double)h / srcH / 2.0) * 2;
            }
        }

        public static int EffectiveBitrate(AppSettings s, int outW, int outH, string codec)
            => s.BitPreset == BitratePreset.Custom ? Math.Max(500, s.BitrateKbps) : PresetBitrate(s.BitPreset, outW, outH, s.Fps, codec);

        // ─────────────────────────────────────────────────────────────
        //  FFmpeg 명령줄 생성
        // ─────────────────────────────────────────────────────────────

        /// <summary>시도할 파이프라인 수 (0 = GPU 직결, 그다음은 호환 모드)</summary>
        public static int VariantCount(EncoderDef e, bool zeroCopy) => zeroCopy && e.Family != EncoderFamily.Amf ? 2 : 1;

        public static bool Wants10Bit(AppSettings s, EncoderDef e) => (s.TenBit || s.Hdr) && e.Codec != "h264";

        public static string VideoChain(EncoderDef e, int variant, bool zeroCopy, string gfx, bool tenBit)
        {
            bool direct = zeroCopy && variant == 0;
            if (tenBit)
            {
                // 10비트: gfxcapture output_fmt=10bit(X2BGR10) → P010 / yuv420p10
                string swFmt = e.Family == EncoderFamily.Software ? "yuv420p10le" : "p010le";
                return gfx + ",hwdownload,format=x2bgr10le,format=" + swFmt;
            }
            switch (e.Family)
            {
                case EncoderFamily.Nvenc:
                    // D3D11 텍스처를 그대로 인코더에 전달 (CPU 복사 0회)
                    return direct ? gfx : gfx + ",hwdownload,format=bgra";
                case EncoderFamily.Amf:
                    // AMF 는 gfxcapture 의 BGRA D3D11 텍스처를 직접 받지 못한다 (SubmitInput error 18, FFmpeg 8.1).
                    // NV12 로 내려받아 넘기는 방식이 가장 안정적이다.
                    return gfx + ",hwdownload,format=bgra,format=nv12";
                case EncoderFamily.Qsv:
                    return direct ? gfx + ",scale_d3d11=format=nv12,hwmap=derive_device=qsv,format=qsv"
                                  : gfx + ",hwdownload,format=bgra,format=nv12";
                default:
                    return direct ? gfx + ",scale_d3d11=format=nv12,hwdownload,format=nv12"
                                  : gfx + ",hwdownload,format=bgra,format=yuv420p";
            }
        }

        public static string EncoderArgs(EncoderDef e, AppSettings s, int bitrateKbps)
        {
            var a = new StringBuilder();
            int br = Math.Max(500, bitrateKbps);
            int q = Math.Max(1, Math.Min(51, s.Quality));
            int keySec = Math.Max(1, Math.Min(10, s.KeyframeSec));
            int gop = Math.Max(1, (int)Math.Round(s.ExactFps)) * keySec;
            bool ten = Wants10Bit(s, e);
            string B(int k) => k.ToString(CultureInfo.InvariantCulture) + "k";

            a.Append("-c:v ").Append(e.Id).Append(' ');
            switch (e.Family)
            {
                case EncoderFamily.Nvenc:
                    a.Append("-preset ").Append(s.Preset == SpeedPreset.Performance ? "p1" : s.Preset == SpeedPreset.Balanced ? "p4" : "p6").Append(' ');
                    a.Append("-tune ").Append(s.Preset == SpeedPreset.Performance ? "ll" : "hq").Append(' ');
                    if (s.Rate == RateMode.Cbr) a.Append($"-rc cbr -b:v {B(br)} -maxrate {B(br)} -bufsize {B(br * 2)} ");
                    else if (s.Rate == RateMode.Vbr) a.Append($"-rc vbr -b:v {B(br)} -maxrate {B(br * 3 / 2)} -bufsize {B(br * 2)} ");
                    else a.Append($"-rc vbr -cq {q} -b:v 0 ");
                    a.Append("-forced-idr 1 ");
                    break;

                case EncoderFamily.Amf:
                    a.Append("-quality ").Append(s.Preset == SpeedPreset.Performance ? "speed" : s.Preset == SpeedPreset.Balanced ? "balanced" : "quality").Append(' ');
                    if (s.Rate == RateMode.Cbr) a.Append($"-rc cbr -b:v {B(br)} -maxrate {B(br)} -bufsize {B(br * 2)} ");
                    else if (s.Rate == RateMode.Vbr) a.Append($"-rc vbr_peak -b:v {B(br)} -maxrate {B(br * 3 / 2)} -bufsize {B(br * 2)} ");
                    else a.Append($"-rc cqp -qp_i {q} -qp_p {q} ").Append(e.Codec == "h264" ? $"-qp_b {q} " : "");
                    break;

                case EncoderFamily.Qsv:
                    a.Append("-preset ").Append(s.Preset == SpeedPreset.Performance ? "veryfast" : s.Preset == SpeedPreset.Balanced ? "medium" : "slower").Append(' ');
                    if (s.Rate == RateMode.Cbr) a.Append($"-b:v {B(br)} -maxrate {B(br)} -bufsize {B(br * 2)} ");
                    else if (s.Rate == RateMode.Vbr) a.Append($"-b:v {B(br)} -maxrate {B(br * 3 / 2)} -bufsize {B(br * 2)} ");
                    else a.Append($"-global_quality {q} ");
                    break;

                default:
                    if (e.Id == "libsvtav1")
                    {
                        a.Append("-preset ").Append(s.Preset == SpeedPreset.Performance ? "12" : s.Preset == SpeedPreset.Balanced ? "10" : "8").Append(' ');
                        if (s.Rate == RateMode.Quality) a.Append($"-crf {q} ");
                        else a.Append($"-b:v {B(br)} ");
                    }
                    else
                    {
                        a.Append("-preset ").Append(s.Preset == SpeedPreset.Performance ? "superfast" : s.Preset == SpeedPreset.Balanced ? "veryfast" : "faster").Append(' ');
                        if (s.Rate == RateMode.Cbr) a.Append($"-b:v {B(br)} -maxrate {B(br)} -bufsize {B(br * 2)} ");
                        else if (s.Rate == RateMode.Vbr) a.Append($"-b:v {B(br)} -maxrate {B(br * 3 / 2)} -bufsize {B(br * 2)} ");
                        else a.Append($"-crf {q} ");
                        a.Append("-threads 0 ");
                    }
                    break;
            }

            // 프로필
            string profile = (s.Profile ?? "auto").Trim();
            if (ten && e.Codec == "hevc") profile = "main10";
            if (profile != "auto" && profile.Length > 0 && e.Codec != "av1") a.Append("-profile:v ").Append(profile).Append(' ');

            if (s.BFrames >= 0 && e.Family != EncoderFamily.Qsv) a.Append("-bf ").Append(s.BFrames.ToString(CultureInfo.InvariantCulture)).Append(' ');

            // 색 정보
            if (s.Hdr && ten)
                a.Append("-color_primaries bt2020 -color_trc smpte2084 -colorspace bt2020nc ");
            else
                a.Append("-color_primaries bt709 -color_trc bt709 -colorspace bt709 ");
            a.Append("-color_range ").Append(s.FullRange ? "pc " : "tv ");
            // h264_amf 는 첫 키프레임의 SPS 에만 색 정보를 넣고 그 뒤 키프레임의 SPS 에서는 뺀다 (FFmpeg 8.1 · RX 6800 실측).
            // 리플레이 · 녹화는 대개 중간 키프레임에서 시작하므로 파일에 색 표시가 없었다 → 모든 SPS 에 직접 써 넣는다 (재인코딩 없음).
            // hevc_amf 는 모든 SPS 에 들어 있어 필요 없다.
            if (e.Family == EncoderFamily.Amf && e.Codec == "h264")
                a.Append("-bsf:v h264_metadata=colour_primaries=1:transfer_characteristics=1:matrix_coefficients=1:video_full_range_flag=")
                 .Append(s.FullRange ? "1 " : "0 ");

            // 키프레임 간격 → 리플레이 시작 지점 오차 최대 keySec 초
            a.Append($"-g {gop} -force_key_frames \"expr:gte(t,n_forced*{keySec})\" ");

            if (s.Level == UiLevel.Expert && !string.IsNullOrWhiteSpace(s.ExtraEncoderArgs))
                a.Append(s.ExtraEncoderArgs.Trim()).Append(' ');
            return a.ToString();
        }

        // ─────────────────────────────────────────────────────────────
        //  하드웨어 인코더 감지
        // ─────────────────────────────────────────────────────────────

        public sealed class ProbeResult
        {
            public HashSet<string> Available = new HashSet<string>();
            public bool HasGfxCapture;
            public bool HasDupFrames;
            public string Version = "";
        }

        public static ProbeResult Parse(string cached)
        {
            var r = new ProbeResult();
            if (string.IsNullOrEmpty(cached)) return r;
            var parts = cached.Split('|');
            foreach (var id in parts[0].Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)) r.Available.Add(id);
            r.HasGfxCapture = parts.Length > 1 && parts[1].Contains("gfx");
            r.HasDupFrames = parts.Length > 1 && parts[1].Contains("dup");
            r.Version = parts.Length > 2 ? parts[2] : "";
            return r;
        }

        public static string Serialize(ProbeResult r) =>
            string.Join(",", r.Available) + "|" + (r.HasGfxCapture ? "gfx," : "") + (r.HasDupFrames ? "dup" : "") + "|" + r.Version;

        /// <summary>감지 캐시 키 (2.0 에서 AV1 등이 추가되어 버전 접두사로 다시 감지)</summary>
        public static string ProbeKeyFor(string ffmpeg)
        {
            try { var fi = new FileInfo(ffmpeg); return "v2|" + fi.FullName + "|" + fi.Length + "|" + fi.LastWriteTimeUtc.Ticks; }
            catch { return "v2|" + ffmpeg; }
        }

        /// <summary>각 인코더로 실제 몇 프레임을 인코딩해 보고 사용 가능 여부를 판단 (수 초 소요)</summary>
        public static ProbeResult Probe(string ffmpeg)
        {
            var r = new ProbeResult();
            string ver = RunCapture(ffmpeg, "-hide_banner -version", 5000, out _);
            r.Version = (ver.Split('\n').FirstOrDefault() ?? "").Replace("ffmpeg version", "").Trim();
            int sp = r.Version.IndexOf(' ');
            if (sp > 0) r.Version = r.Version.Substring(0, sp);

            string help = RunCapture(ffmpeg, "-hide_banner -h filter=gfxcapture", 5000, out _);
            r.HasGfxCapture = help.Contains("window_title") || help.Contains("monitor_idx");
            r.HasDupFrames = help.Contains("dup_frames");

            string encList = RunCapture(ffmpeg, "-hide_banner -encoders", 5000, out _);
            foreach (var e in All)
            {
                if (!encList.Contains(" " + e.Id + " ")) continue;
                if (e.Family == EncoderFamily.Software) { r.Available.Add(e.Id); continue; }
                string args = "-hide_banner -loglevel error -f lavfi -i color=c=black:s=1280x720:r=30 -frames:v 5 -vf format=nv12 -c:v " + e.Id + " -f null -";
                RunCapture(ffmpeg, args, 15000, out int code);
                if (code == 0) r.Available.Add(e.Id);
            }
            Log.Write("인코더 감지: " + Serialize(r));
            return r;
        }

        public static string RunCapture(string exe, string args, int timeoutMs, out int exitCode)
        {
            exitCode = -1;
            try
            {
                var psi = new ProcessStartInfo(exe, args)
                {
                    UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardOutput = true, RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
                };
                using (var p = Process.Start(psi))
                {
                    var o = p.StandardOutput.ReadToEndAsync();
                    var e = p.StandardError.ReadToEndAsync();
                    if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } return ""; }
                    p.WaitForExit();
                    exitCode = p.ExitCode;
                    return o.Result + e.Result;
                }
            }
            catch (Exception ex) { return ex.Message; }
        }
    }
}
