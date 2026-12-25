using System.Linq;
using System.Text.RegularExpressions;

namespace ReplayLite
{
    /// <summary>
    /// 편집 창 믹서가 조절하는 소리. 2채널 녹화로 저장한 영상에는 트랙이 셋 있다: 1 = 전체 믹스 · 2 = 게임 · 시스템 · 3 = 내 마이크.
    /// 믹서는 2 · 3 번을 따로 다룬다 (둘을 더하면 1번과 같다). 소리가 하나뿐인 영상은 나눌 수 없으므로 믹서를 쓰지 않는다.
    /// </summary>
    public static class EditTracks
    {
        public const string Mix = "mix", Desk = "des", Mic = "mic";

        public static string Label(string code) => code == Mic ? "내 마이크" : code == Desk ? "게임 · 시스템" : "전체 소리";

        public sealed class Source
        {
            public string File;
            public int[] Tracks;          // 그 파일의 오디오 트랙 번호
            public string[] Codes;
            /// <summary>마이크와 게임 소리를 따로 조절할 수 있음 (2채널 녹화)</summary>
            public bool Split => Tracks.Length > 1;
            /// <summary>오디오 트랙이 하나뿐인 영상: Media Player 가 그대로 재생하면 됨</summary>
            public bool Plain;
        }

        /// <summary>소리가 없으면 null</summary>
        public static Source Open(AppSettings s, string path)
        {
            string ff = ReplayEngine.FindFfmpeg(s);
            if (ff == null) return null;
            path = ClipLibrary.Seekable(s, path);
            string o = Encoders.RunCapture(ff, $"-hide_banner -i \"{path}\"", 10000, out _);
            int n = Regex.Matches(o, @"Stream #0:\d+(?:\[\w+\])?(?:\(\w+\))?: Audio").Cast<Match>().Count();
            if (n == 0) return null;
            if (n == 3) return new Source { File = path, Tracks = new[] { 1, 2 }, Codes = new[] { Desk, Mic } };
            return new Source { File = path, Tracks = new[] { 0 }, Codes = new[] { Mix }, Plain = n == 1 };
        }
    }
}
