using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.Serialization;

namespace ReplayLite
{
    /// <summary>레이아웃 안의 소스 하나 (화면 · 카메라). 위치 · 크기는 결과 화면에 대한 비율(0~1, 밖으로 나가도 됨)</summary>
    [DataContract]
    public sealed class LayoutItem
    {
        public const string Main = "main", Cam = "cam";
        /// <summary>0 원본 비율 유지 · 1 자유 (넘치는 곳은 잘라서 채움) · 2 자유 (늘려서 채움)</summary>
        public const int Keep = 0, Fill = 1, Stretch = 2;

        [DataMember] public string Src;
        [DataMember] public double X, Y, W, H;
        [DataMember] public int Mode;
        /// <summary>마지막으로 본 원본 비율 (가로 ÷ 세로, 0 = 아직 모름)</summary>
        [DataMember] public double Aspect;
        [DataMember] public bool Hidden;

        public LayoutItem Copy() => (LayoutItem)MemberwiseClone();
    }

    /// <summary>녹화 레이아웃: 결과 화면 비율 · 크기와 소스 배치 (Items 는 뒤 → 앞 순서)</summary>
    [DataContract]
    public sealed class RecLayout
    {
        [DataMember] public string Name;
        /// <summary>결과 화면 비율 (0 = 녹화하는 화면과 같게)</summary>
        [DataMember] public int RatioW, RatioH;
        /// <summary>결과 화면의 짧은 변 (0 = 자동: 녹화하는 화면에 맞춤)</summary>
        [DataMember] public int ShortSide;
        [DataMember] public List<LayoutItem> Items;

        public RecLayout Copy() => new RecLayout { Name = Name, RatioW = RatioW, RatioH = RatioH, ShortSide = ShortSide, Items = Items.Select(i => i.Copy()).ToList() };
        public LayoutItem Get(string src) => Items.FirstOrDefault(i => i.Src == src);

        /// <summary>처음 모양: 화면은 그대로 꽉 차게, 카메라는 오른쪽 아래 작게</summary>
        public static RecLayout Default() => new RecLayout
        {
            Items = new List<LayoutItem>
            {
                new LayoutItem { Src = LayoutItem.Main, W = 1, H = 1 },
                new LayoutItem { Src = LayoutItem.Cam, X = 0.70, Y = 0.70, W = 0.28, H = 0.28 },
            }
        };

        /// <summary>녹화 결과에 영향을 주는 값만 이은 글자 (바뀌었는지 비교용)</summary>
        public static string Key(AppSettings s)
        {
            if (!s.LayoutActive) return "";
            var c = System.Globalization.CultureInfo.InvariantCulture;
            return string.Join("|", new[] { s.Layout.RatioW + ":" + s.Layout.RatioH, s.Layout.ShortSide.ToString(), s.LayoutCam, s.LayoutCamSize, s.LayoutCamFps.ToString(), s.LayoutCamAudioId }
                .Concat((s.Layout.Items ?? new List<LayoutItem>()).Select(i => i.Src + string.Format(c, ",{0:0.#####},{1:0.#####},{2:0.#####},{3:0.#####},{4},{5}", i.X, i.Y, i.W, i.H, i.Mode, i.Hidden))));
        }

        /// <summary>손으로 고친 설정 파일 등에서 이상한 값이 와도 녹화가 되도록</summary>
        public RecLayout Normalize()
        {
            if (RatioW <= 0 || RatioH <= 0 || RatioW > 10000 || RatioH > 10000) RatioW = RatioH = 0;
            if (ShortSide != 0) ShortSide = Math.Max(240, Math.Min(2160, ShortSide));
            if (Items == null) Items = new List<LayoutItem>();
            Items.RemoveAll(i => i == null || (i.Src != LayoutItem.Main && i.Src != LayoutItem.Cam));
            var def = Default();
            foreach (var d in def.Items) if (Get(d.Src) == null) { if (d.Src == LayoutItem.Main) Items.Insert(0, d); else Items.Add(d); }
            Items = Items.GroupBy(i => i.Src).Select(g => g.First()).ToList();
            foreach (var i in Items)
            {
                if (Bad(i.X) || Bad(i.Y) || Bad(i.W) || Bad(i.H) || i.W < 0.01 || i.H < 0.01)
                { var d = def.Get(i.Src); i.X = d.X; i.Y = d.Y; i.W = d.W; i.H = d.H; }
                i.W = Math.Min(LayoutMath.MaxScale, i.W); i.H = Math.Min(LayoutMath.MaxScale, i.H);
                if (i.Mode < 0 || i.Mode > 2) i.Mode = 0;
                if (Bad(i.Aspect) || i.Aspect < 0.05 || i.Aspect > 20) i.Aspect = 0;
            }
            return this;
        }
        static bool Bad(double v) => double.IsNaN(v) || double.IsInfinity(v) || Math.Abs(v) > 100;
    }

    /// <summary>소스 하나가 실제로 그려질 곳: 결과 화면 픽셀(짝수) + 원본에서 쓸 부분</summary>
    public struct Placement
    {
        public Rectangle Dest;
        /// <summary>'그려질 네모' 가운데 화면 안에 보이는 부분 (0~1)</summary>
        public double U0, V0, U1, V1;
        /// <summary>'그려질 네모' 전체의 가로 ÷ 세로</summary>
        public double DrawAspect;
    }

    /// <summary>편집 화면과 녹화가 똑같이 쓰는 계산 (그래서 보이는 대로 녹화된다)</summary>
    public static class LayoutMath
    {
        public const double MaxScale = 6;
        /// <summary>H.264 하드웨어 인코더가 받는 가장 긴 변</summary>
        public const int MaxSide = 4096;

        static int Even(double v) => (int)Math.Round(v / 2.0) * 2;

        /// <summary>결과 화면 크기. cap = 출력 해상도 설정 · 성능 프리셋의 세로 상한 (세로 영상이면 짧은 변에 적용, 0 = 없음)</summary>
        public static Size Canvas(RecLayout l, int srcW, int srcH, int cap)
        {
            if (srcW <= 0 || srcH <= 0) { srcW = 1920; srcH = 1080; }
            double r = l.RatioW > 0 && l.RatioH > 0 ? l.RatioW / (double)l.RatioH : srcW / (double)srcH;
            r = Math.Max(0.1, Math.Min(10, r));
            int side = l.ShortSide > 0 ? l.ShortSide : Math.Min(srcW, srcH);
            if (cap > 0) side = Math.Min(side, cap);
            double w = r >= 1 ? side * r : side, h = r >= 1 ? side : side / r;
            double k = Math.Min(1, MaxSide / Math.Max(w, h));
            return new Size(Math.Max(128, Even(w * k)), Math.Max(128, Even(h * k)));
        }

        /// <summary>소스가 그려질 네모 (결과 화면 픽셀). 원본 비율 유지면 자리 안에 비율대로 가운데</summary>
        public static RectangleF Draw(LayoutItem i, Size canvas, double aspect)
        {
            double x = i.X * canvas.Width, y = i.Y * canvas.Height, w = i.W * canvas.Width, h = i.H * canvas.Height;
            if (i.Mode == LayoutItem.Keep && aspect > 0)
            {
                double nw = w, nh = w / aspect;
                if (nh > h) { nh = h; nw = h * aspect; }
                x += (w - nw) / 2; y += (h - nh) / 2; w = nw; h = nh;
            }
            return new RectangleF((float)x, (float)y, (float)w, (float)h);
        }

        /// <summary>화면 안에 보이는 부분만 짝수 픽셀로 (NV12 는 짝수여야 함). 거의 안 보이면 false</summary>
        public static bool Place(LayoutItem i, Size canvas, double aspect, out Placement p)
        {
            p = new Placement();
            var d = Draw(i, canvas, aspect);
            int l = Math.Max(0, Even(d.Left)), t = Math.Max(0, Even(d.Top)), r = Math.Min(canvas.Width, Even(d.Right)), b = Math.Min(canvas.Height, Even(d.Bottom));
            if (r - l < 16 || b - t < 16) return false;
            p.Dest = Rectangle.FromLTRB(l, t, r, b);
            p.U0 = Clamp((l - d.Left) / d.Width); p.U1 = Clamp((r - d.Left) / d.Width);
            p.V0 = Clamp((t - d.Top) / d.Height); p.V1 = Clamp((b - d.Top) / d.Height);
            p.DrawAspect = d.Width / d.Height;
            return p.U1 - p.U0 > 0.001 && p.V1 - p.V0 > 0.001;
        }
        static double Clamp(double v) => Math.Max(0, Math.Min(1, v));

        /// <summary>원본(srcW×srcH)에서 쓸 네모: 채우기면 가운데를 자르고, 그중 화면 안에 보이는 부분만</summary>
        public static RectangleF SourceRect(LayoutItem i, Placement p, double srcW, double srcH)
        {
            double x = 0, y = 0, w = srcW, h = srcH;
            if (i.Mode == LayoutItem.Fill)
            {
                if (w / h > p.DrawAspect) { double n = h * p.DrawAspect; x = (w - n) / 2; w = n; }
                else { double n = w / p.DrawAspect; y = (h - n) / 2; h = n; }
            }
            return new RectangleF((float)(x + w * p.U0), (float)(y + h * p.V0), (float)(w * (p.U1 - p.U0)), (float)(h * (p.V1 - p.V0)));
        }

        /// <summary>출력 해상도 설정과 성능 프리셋을 합친 세로 상한 (0 = 없음) — 녹화할 때 ResourceLimits.Apply 가 만드는 값과 같음</summary>
        public static int Cap(AppSettings s, bool hardwareEncoder)
        {
            int c = ResourceLimits.Compute(s, hardwareEncoder).Height;
            return c > 0 && (s.OutputHeight == 0 || s.OutputHeight > c) ? c : s.OutputHeight;
        }

        // ── 바로 쓰는 배치 ──
        public static readonly string[] PresetNames = { "화면 크게 · 카메라 구석", "카메라 위 · 화면 아래", "화면 위 · 카메라 아래", "나란히", "화면만" };

        public static void ApplyPreset(RecLayout l, int n, Size canvas, double mainAspect, double camAspect)
        {
            var m = l.Get(LayoutItem.Main); var c = l.Get(LayoutItem.Cam);
            if (mainAspect <= 0) mainAspect = 16 / 9.0;
            if (camAspect <= 0) camAspect = 16 / 9.0;
            m.Hidden = false; c.Hidden = n == 4;
            l.Items.Remove(c); l.Items.Add(c);   // 카메라가 앞
            void Set(LayoutItem i, double x, double y, double w, double h, int mode) { i.X = x; i.Y = y; i.W = w; i.H = h; i.Mode = mode; }
            bool tall = canvas.Width < canvas.Height;
            double ca = canvas.Width / (double)canvas.Height;
            switch (n)
            {
                case 1: Set(c, 0, 0, 1, 0.4, LayoutItem.Fill); Set(m, 0, 0.4, 1, 0.6, LayoutItem.Fill); break;
                case 2: Set(m, 0, 0, 1, 0.6, LayoutItem.Fill); Set(c, 0, 0.6, 1, 0.4, LayoutItem.Fill); break;
                case 3: Set(m, 0, 0, 0.7, 1, tall ? LayoutItem.Fill : LayoutItem.Keep); Set(c, 0.7, 0, 0.3, 1, LayoutItem.Fill); break;
                default:
                    // 비율이 비슷하면 그대로 꽉 차게, 많이 다르면(가로 화면 → 세로 영상) 잘라서 채움
                    Set(m, 0, 0, 1, 1, Math.Abs(Math.Log(mainAspect / ca)) < 0.02 ? LayoutItem.Keep : LayoutItem.Fill);
                    if (n == 0)
                    {
                        double w = tall ? 0.42 : 0.26, h = w * ca / camAspect;
                        double mx = 0.025 * Math.Min(1, 1 / ca), my = 0.025 * Math.Min(1, ca);
                        Set(c, 1 - w - mx, 1 - h - my, w, h, LayoutItem.Keep);
                    }
                    break;
            }
        }
    }
}
