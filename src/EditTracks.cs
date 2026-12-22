using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace ReplayLite
{
    /// <summary>
    /// 편집용 소리: 마이크 · 게임 · 디스코드를 따로 담아 두었다가 편집 창의 믹서에서 음량을 바꾼다.
    /// 녹화 스트림(TS)에는 소리마다 언어 칸에 세 글자 이름표(mix · des · mic · gam · voi)를 붙여 넣고, 파일로 만들 때
    /// 보통 재생되는 트랙(전체 믹스)만 트랙으로 두고 나머지는 파일 끝의 숨은 칸에 넣는다.
    /// 여러 트랙을 그대로 두면 Windows Media Player 같은 재생기가 모두 한꺼번에 틀어 소리가 겹치기 때문이다.
    ///
    /// 숨은 칸 = [상자 머리][소리만 담은 mp4][이름표 32바이트][소리 mp4 길이 8바이트][표식 16바이트]
    ///   mp4 · mov: 'uuid' 상자 · mkv: EBML Void 요소 (둘 다 모르는 프로그램은 건너뛰게 정해진 칸)
    /// </summary>
    public static class EditTracks
    {
        public const string Mix = "mix", Desk = "des", Mic = "mic", Game = "gam", Voice = "voi";
        static readonly byte[] Magic = Encoding.ASCII.GetBytes("ReNowEditAudio01");
        const int NamesLen = 32, FootLen = NamesLen + 8 + 16;

        public static string Label(string code) =>
            code == Mic ? "내 마이크" : code == Voice ? "디스코드" : code == Game || code == Desk ? "게임 · 시스템" : "전체 소리";

        // ── 녹화 스트림(TS)의 이름표 ──

        /// <summary>PMT 패킷에서 오디오 이름표를 순서대로 (이름표가 없으면 "")</summary>
        public static List<string> Codes(byte[] b, int o)
        {
            var list = new List<string>();
            try
            {
                int afc = (b[o + 3] >> 4) & 3, p = o + 4 + ((afc & 2) != 0 ? 1 + b[o + 4] : 0), sec = p + 1 + b[p];
                if (b[sec] != 0x02) return list;
                int end = Math.Min(sec + 3 + (((b[sec + 1] & 0x0F) << 8) | b[sec + 2]) - 4, o + ReplayBuffer.PacketSize);
                for (int i = sec + 12 + (((b[sec + 10] & 0x0F) << 8) | b[sec + 11]); i + 5 <= end;)
                {
                    int type = b[i], len = ((b[i + 3] & 0x0F) << 8) | b[i + 4];
                    if (type == 0x0F || type == 0x11 || type == 0x03 || type == 0x04)
                    {
                        string code = "";
                        for (int d = i + 5; d + 2 <= i + 5 + len && d + 2 <= end; d += 2 + b[d + 1])
                            if (b[d] == 0x0A && b[d + 1] >= 3 && d + 5 <= end) code = Encoding.ASCII.GetString(b, d + 2, 3);
                        list.Add(code);
                    }
                    i += 5 + len;
                }
            }
            catch (IndexOutOfRangeException) { }
            return list;
        }

        /// <summary>조각 파일(.ts)의 이름표: 둘째 패킷 = PMT (ReplayBuffer 가 PAT · PMT 순서로 씀)</summary>
        public static List<string> CodesOf(string ts)
        {
            var b = new byte[ReplayBuffer.PacketSize * 2]; int n = 0, r;
            try { using (var f = new FileStream(ts, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) while (n < b.Length && (r = f.Read(b, n, b.Length - n)) > 0) n += r; } catch { }
            return n < b.Length ? new List<string>() : Codes(b, ReplayBuffer.PacketSize);
        }

        static List<int> Visible(List<string> codes)
        {
            var all = Enumerable.Range(0, codes.Count).ToList();
            if (codes.Contains(Desk)) return all.Where(i => codes[i] == Mix || codes[i] == Desk || codes[i] == Mic).ToList();   // 트랙 분리를 켠 파일
            return codes.Contains(Mix) ? all.Take(1).ToList() : all;
        }

        /// <summary>파일에 보통 트랙으로 넣을 것</summary>
        public static string MapVisible(List<string> codes) =>
            codes.Count == 0 ? "-map 0:v:0 -map 0:a? " : "-map 0:v:0 " + string.Concat(Visible(codes).Select(i => "-map 0:a:" + i + " ")) + (codes.Contains(Mix) ? "-metadata:s:a language=und " : "");

        static List<int> Hidden(List<string> codes) =>
            codes.Contains(Game) ? new[] { Game, Voice, Mic }.Select(c => codes.IndexOf(c)).Where(i => i >= 0).ToList() : new List<int>();

        /// <summary>같은 ffmpeg 실행에 붙이는 둘째 출력: 따로 담은 소리만 (없으면 "")</summary>
        public static string HiddenOutput(List<string> codes, string file)
        {
            var h = Hidden(codes);
            return h.Count < 2 ? "" : " " + string.Concat(h.Select(i => "-map 0:a:" + i + " ")) + "-c copy -f mp4 \"" + file + "\"";
        }

        static string HiddenNames(List<string> codes) => string.Join(",", Hidden(codes).Select(i => codes[i]));

        // ── 숨은 칸 쓰기 · 읽기 ──

        /// <summary>파일 끝에 숨은 칸을 붙인다. 실패해도 영상은 그대로 (편집할 때 따로 조절만 못 함)</summary>
        public static void Append(string path, string ext, string audioFile, List<string> codes) => Append(path, ext, audioFile, HiddenNames(codes));

        public static void Append(string path, string ext, string audioFile, string names)
        {
            long was = -1;
            try
            {
                if (!File.Exists(audioFile)) return;
                long len = new FileInfo(audioFile).Length;
                using (var f = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None, 1 << 20))
                using (var a = File.OpenRead(audioFile))
                {
                    was = f.Length;
                    f.Seek(0, SeekOrigin.End);
                    try
                    {
                        if (ext == "mkv") { f.WriteByte(0xEC); f.WriteByte(0x01); var n = Be(len + FootLen); f.Write(n, 1, 7); }
                        else { var h = Be(8 + 8 + 16 + len + FootLen); f.Write(new byte[] { 0, 0, 0, 1, (byte)'u', (byte)'u', (byte)'i', (byte)'d' }, 0, 8); f.Write(h, 0, 8); f.Write(Magic, 0, 16); }
                        a.CopyTo(f, 1 << 20);
                        var nm = new byte[NamesLen]; Encoding.ASCII.GetBytes(names, 0, Math.Min(names.Length, NamesLen), nm, 0);
                        f.Write(nm, 0, NamesLen); f.Write(Be(len), 0, 8); f.Write(Magic, 0, 16);
                    }
                    catch { f.SetLength(was); throw; }
                }
            }
            catch (Exception ex) { Log.Write("편집용 소리 넣기 실패: " + ex.Message); }
            finally { try { File.Delete(audioFile); } catch { } }
        }

        static byte[] Be(long v) { var b = BitConverter.GetBytes(v); Array.Reverse(b); return b; }

        /// <summary>숨은 칸을 꺼내 dst 로 저장. 이름표 목록을 돌려준다 (없으면 null)</summary>
        public static string[] Extract(string path, string dst)
        {
            try
            {
                using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 20))
                {
                    if (f.Length < FootLen + 64) return null;
                    var foot = new byte[FootLen];
                    f.Seek(-FootLen, SeekOrigin.End);
                    for (int n = 0, r; n < FootLen && (r = f.Read(foot, n, FootLen - n)) > 0; n += r) { }
                    for (int i = 0; i < 16; i++) if (foot[NamesLen + 8 + i] != Magic[i]) return null;
                    var lb = new byte[8]; Array.Copy(foot, NamesLen, lb, 0, 8); Array.Reverse(lb);
                    long len = BitConverter.ToInt64(lb, 0);
                    if (len <= 0 || len > f.Length - FootLen) return null;
                    f.Seek(-(FootLen + len), SeekOrigin.End);
                    using (var o = File.Create(dst))
                    {
                        var buf = new byte[1 << 20];
                        while (len > 0) { int r = f.Read(buf, 0, (int)Math.Min(buf.Length, len)); if (r <= 0) return null; o.Write(buf, 0, r); len -= r; }
                    }
                    return Encoding.ASCII.GetString(foot, 0, NamesLen).TrimEnd('\0').Split(',');
                }
            }
            catch (Exception ex) { Log.Write("편집용 소리 읽기 실패: " + ex.Message); return null; }
        }

        // ── 편집 창 ──

        /// <summary>편집 창에서 조절할 수 있는 소리들</summary>
        public sealed class Source : IDisposable
        {
            public string File;           // 소리를 읽을 파일 (클립 자신 또는 꺼내 둔 사본)
            public int[] Tracks;          // 그 파일의 오디오 트랙 번호
            public string[] Codes;
            public bool Temp;
            /// <summary>소리가 하나로 섞여 있어 전체 크기만 바꿀 수 있음</summary>
            public bool Single => Tracks.Length == 1;
            public void Dispose() { if (Temp) for (int i = 0; i < 10; i++) try { System.IO.File.Delete(File); return; } catch { System.Threading.Thread.Sleep(50); } }
        }

        static string TempDir => Path.Combine(Path.GetTempPath(), "ReNow-preview");

        /// <summary>클립에서 따로 담긴 소리를 찾는다: 숨은 칸 → 트랙 분리로 저장한 클립의 2 · 3번 트랙 → 하나로 섞인 소리. 소리가 없으면 null</summary>
        public static Source Open(AppSettings s, string path)
        {
            string ff = ReplayEngine.FindFfmpeg(s);
            if (ff == null) return null;
            Directory.CreateDirectory(TempDir);
            foreach (var old in Directory.GetFiles(TempDir)) try { if (System.IO.File.GetLastWriteTimeUtc(old) < DateTime.UtcNow.AddHours(-12)) System.IO.File.Delete(old); } catch { }
            string tmp = Path.Combine(TempDir, Guid.NewGuid().ToString("N") + ".m4a");
            var names = Extract(path, tmp);
            if (names != null && names.Length > 1)
            {
                // 디스코드를 담았어도 내내 조용했으면 그대로 보여 준다 (껐다 켠 것과 구분되지 않으므로)
                return new Source { File = tmp, Tracks = Enumerable.Range(0, names.Length).ToArray(), Codes = names, Temp = true };
            }
            try { System.IO.File.Delete(tmp); } catch { }

            string o = Encoders.RunCapture(ff, $"-hide_banner -i \"{path}\"", 10000, out _);
            var langs = Regex.Matches(o, @"Stream #0:\d+(?:\[\w+\])?(?:\((\w+)\))?: Audio").Cast<Match>().Select(m => m.Groups[1].Value).ToList();
            if (langs.Count == 0) return null;
            var hid = Hidden(langs);   // .ts 로 저장한 파일은 이름표가 그대로 남아 있다
            if (hid.Count > 1) return new Source { File = path, Tracks = hid.ToArray(), Codes = hid.Select(i => langs[i]).ToArray() };
            if (langs.Count == 3) return new Source { File = path, Tracks = new[] { 1, 2 }, Codes = new[] { Desk, Mic } };   // 1 = 전체 믹스 · 2 = 시스템/게임 · 3 = 마이크
            return new Source { File = path, Tracks = new[] { 0 }, Codes = new[] { Mix } };
        }

        /// <summary>잘라 낸 사본에도 따로 담긴 소리를 옮긴다. start = 사본의 0초가 원본의 몇 초인가</summary>
        public static void CarryTrim(AppSettings s, string src, string dst, double start, double seconds)
        {
            string ext = Path.GetExtension(dst).TrimStart('.').ToLowerInvariant(), ff = ReplayEngine.FindFfmpeg(s);
            if (ff == null || ext != "mp4" && ext != "mov" && ext != "mkv") return;
            Directory.CreateDirectory(TempDir);
            string a = Path.Combine(TempDir, Guid.NewGuid().ToString("N") + ".m4a"), b = a + ".cut.m4a";
            var names = Extract(src, a);
            try
            {
                if (names == null) return;
                var inv = System.Globalization.CultureInfo.InvariantCulture;
                Encoders.RunCapture(ff, $"-hide_banner -loglevel error -y -ss {start.ToString("0.###", inv)} -i \"{a}\" -t {seconds.ToString("0.###", inv)} -map 0:a -c copy -f mp4 \"{b}\"", 120000, out int code);
                if (code == 0) Append(dst, ext, b, string.Join(",", names));
            }
            finally { foreach (var f in new[] { a, b }) try { System.IO.File.Delete(f); } catch { } }
        }
    }
}
