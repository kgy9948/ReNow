using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace ReplayLite
{
    /// <summary>녹화 프리셋 하나: 해상도(높이) · 프레임 · 비트레이트 (· 코덱)</summary>
    public sealed class QualityPreset
    {
        public string Name;
        public string Hint = "";
        public int Height;               // 0 = 원본
        public int Fps;
        public bool Ntsc;
        public BitratePreset Bit;
        public int Kbps;                 // Bit == Custom 일 때
        public string Codec;             // null = 그대로 (기본 프리셋)
        public bool User;

        public string Summary
        {
            get
            {
                string res = Height == 0 ? "원본" : Height + "p";
                string fps = Ntsc ? (Fps * 1000 / 1001.0).ToString("0.##", CultureInfo.InvariantCulture) : Fps.ToString(CultureInfo.InvariantCulture);
                string bit = Bit == BitratePreset.Custom ? (Kbps / 1000.0).ToString("0.#", CultureInfo.InvariantCulture) + " Mbps" : Encoders.PresetNames[(int)Bit];
                return $"{res} · {fps}fps · {bit}" + (Codec != null ? " · " + Encoders.CodecName(Codec) : "");
            }
        }
    }

    /// <summary>
    /// 녹화 프리셋: 고르면 해상도 · 프레임 · 비트레이트를 한 번에 바꾼다.
    /// 기본 프리셋 + 사용자가 지금 설정을 이름 붙여 저장한 프리셋 (AppSettings.UserPresets 에 한 줄 문자열로).
    /// </summary>
    public static class QualityPresets
    {
        public static readonly QualityPreset[] BuiltIn =
        {
            new QualityPreset { Name = "일반", Height = 0, Fps = 60, Bit = BitratePreset.Recommended, Hint = "원본 해상도 · 60fps · 권장 화질. 대부분의 게임에 알맞은 기본값" },
            new QualityPreset { Name = "빠른 녹화", Height = 1080, Fps = 60, Bit = BitratePreset.Essential, Hint = "게임 성능에 영향을 가장 적게. 1080p · 60fps · 작은 용량" },
            new QualityPreset { Name = "빠른 공유", Height = 720, Fps = 30, Bit = BitratePreset.Essential, Hint = "디스코드(10MB) · 카톡 · 메신저로 바로 보내기 좋은 크기. 720p · 30fps (30초 ≈ 8MB)" },
            new QualityPreset { Name = "고화질", Height = 0, Fps = 60, Bit = BitratePreset.High, Hint = "편집 · 유튜브 업로드용. 원본 해상도 · 60fps · 높은 비트레이트" },
            new QualityPreset { Name = "부드럽게", Height = 1080, Fps = 120, Bit = BitratePreset.Recommended, Hint = "빠른 FPS · 레이싱 게임, 슬로 모션 편집. 1080p · 120fps" },
            new QualityPreset { Name = "4K", Height = 2160, Fps = 60, Bit = BitratePreset.High, Hint = "4K 모니터의 최고 화질 (용량 · 메모리 많이 씀). 2160p · 60fps" },
            new QualityPreset { Name = "리듬 게임", Height = 0, Fps = 120, Bit = BitratePreset.High, Hint = "오락실 · 홈케이드 리듬 게임 (사운드 볼텍스 · 츄니즘 같은 120Hz 기체). 빠르게 흐르는 노트가 뭉개지지 않게 높은 비트레이트 · 120fps, 세로 화면도 원본 그대로" },
            new QualityPreset { Name = "리듬 게임 (업로드)", Height = 0, Fps = 60, Bit = BitratePreset.High, Hint = "리듬 게임 플레이 영상을 유튜브 · 커뮤니티에 올리기 좋게. 원본 해상도(세로 화면 그대로) · 60fps · 높은 비트레이트" },
        };

        /// <summary>사용자 프리셋 (설정 문자열 → 목록). 형식: 이름|높이|fps|ntsc|비트|kbps|코덱 ; 줄은 \n</summary>
        public static List<QualityPreset> UserList(AppSettings s)
        {
            var list = new List<QualityPreset>();
            foreach (var line in (s.UserPresets ?? "").Split('\n'))
            {
                var p = line.Split('|');
                if (p.Length < 7 || p[0].Trim().Length == 0) continue;
                try
                {
                    list.Add(new QualityPreset
                    {
                        Name = p[0].Trim(), Height = int.Parse(p[1]), Fps = int.Parse(p[2]), Ntsc = p[3] == "1",
                        Bit = (BitratePreset)Math.Max(0, Math.Min(3, int.Parse(p[4]))), Kbps = int.Parse(p[5]),
                        Codec = Encoders.Codecs.Contains(p[6]) ? p[6] : null, User = true
                    });
                }
                catch { }
            }
            return list;
        }

        static void SaveList(AppSettings s, List<QualityPreset> list)
        {
            s.UserPresets = string.Join("\n", list.Select(p =>
                string.Join("|", Clean(p.Name), p.Height, p.Fps, p.Ntsc ? "1" : "0", (int)p.Bit, p.Kbps, p.Codec ?? "")));
        }

        static string Clean(string n) => (n ?? "").Replace("|", " ").Replace("\n", " ").Replace("\r", " ").Trim();

        public static IEnumerable<QualityPreset> All(AppSettings s) => BuiltIn.Concat(UserList(s));

        /// <summary>지금 설정으로 새 프리셋 저장 (같은 이름이면 덮어씀)</summary>
        public static QualityPreset SaveCurrent(AppSettings s, string name)
        {
            name = Clean(name);
            if (name.Length == 0) return null;
            var list = UserList(s);
            list.RemoveAll(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
            var np = new QualityPreset { Name = name, Height = s.OutputHeight, Fps = s.Fps, Ntsc = s.FpsNtsc, Bit = s.BitPreset, Kbps = s.BitrateKbps, Codec = s.Codec, User = true };
            list.Add(np);
            SaveList(s, list);
            return np;
        }

        public static void Delete(AppSettings s, string name)
        {
            var list = UserList(s);
            list.RemoveAll(p => p.Name == name);
            SaveList(s, list);
        }

        public static void Apply(AppSettings s, QualityPreset p)
        {
            s.OutputHeight = p.Height;
            s.Fps = p.Fps;
            s.FpsNtsc = p.Ntsc;
            s.BitPreset = p.Bit;
            if (p.Bit == BitratePreset.Custom) s.BitrateKbps = Math.Max(500, p.Kbps);
            if (p.Codec != null && p.Codec != s.Codec) { s.Codec = p.Codec; s.Encoder = "auto"; }
            // 프리셋은 비트레이트로 정하므로, 고정 품질(CQ) 방식이면 CBR 로
            if (s.Rate == RateMode.Quality) s.Rate = RateMode.Cbr;
        }

        public static bool Matches(AppSettings s, QualityPreset p)
            => s.OutputHeight == p.Height && s.Fps == p.Fps && s.FpsNtsc == p.Ntsc && s.BitPreset == p.Bit
               && (p.Bit != BitratePreset.Custom || s.BitrateKbps == p.Kbps)
               && (p.Codec == null || p.Codec == s.Codec) && s.Rate != RateMode.Quality;

        /// <summary>지금 설정과 같은 프리셋 (사용자 프리셋 우선), 없으면 null</summary>
        public static QualityPreset Current(AppSettings s)
            => UserList(s).FirstOrDefault(p => Matches(s, p)) ?? BuiltIn.FirstOrDefault(p => Matches(s, p));
    }
}
