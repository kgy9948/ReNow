// ReNow 부팅 애니메이션 장면 (NowKit/Boot/gen_boot.py 가 만든 파일. 고치려면 거기서)
internal static class BootScene
{
    public static readonly int Light = 0xFF5A4E, Dark = 0xD61F2C, Ms = 980;
    public static readonly string[] Parts =
    {
        "S|M54,36A18,18 0 1,1 38.41,45|tr 90 500 0 1 io;p 54 54;r 540 880 0 360 io",
        "S|M60,30L53.5,36L60,42|a 60 160 0 1;p 54 54;r 540 880 0 360 io",
        "F|M47,54a7,7 0 1,0 14,0a7,7 0 1,0 -14,0z|s 380 560 0 1 b;s 640 760 1 1.25;s 760 900 1 0.8 io",
        "W|640",
    };
}
