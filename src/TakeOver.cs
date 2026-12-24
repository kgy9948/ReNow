// 앱 이름이 바뀐 뒤 처음 켤 때: 옛 이름의 설정 폴더 · 자동 실행 · 바로 가기 · 파일 연결을 새 이름으로 이어받는다.
//   Kit 을 쓰는 앱: AppMeta.OldNames = new[] { "옛이름" } 만 적으면 Kit.DataDir · AutoStart · Updater 가 알아서 부른다.
//   Kit 이 없는 앱: 이 파일만 넣고 설정을 읽기 전에 Folder(옛, 새), 창이 뜨고 조금 뒤에 Done(옛, 새) 를 부른다. (.NET Framework 기본 기능만 씀)
//   설치본의 폴더 · 프로그램 목록 · 시작 메뉴는 설치 프로그램이 한다 (setup.ini 의 replaces=).
//   안드로이드는 해당 없음: applicationId 와 서명을 그대로 두고 이름표와 아이콘만 바꾸므로 설정이 그대로 남는다.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace NowKit
{
    public static class TakeOver
    {
        const string Mark = ".takeover", Part = ".moving";
        /// <summary>이보다 크면 (또는 디스크가 모자라면) 복사하지 않고 폴더 이름만 바꿈</summary>
        internal static long CopyLimit = 256L << 20;
        /// <summary>한 일 · 못한 까닭 (설정 폴더가 정해지기 전이라 기록 파일에 바로 못 씀)</summary>
        public static readonly List<string> Notes = new List<string>();
        static void Note(string s) { lock (Notes) Notes.Add(s); }

        // ═══════════ 설정 폴더 ═══════════
        /// <summary>쓸 설정 폴더. 새 폴더가 아직 없고 옛 폴더가 있으면 복사 → 확인 → 자리 바꾸기. 하지 못하면 이번에는 옛 폴더를 그대로 쓴다 (설정이 사라져 보이지 않게)</summary>
        public static string Folder(string oldDir, string newDir)
        {
            try
            {
                if (Filled(newDir) || !Filled(oldDir)) return newDir;
                bool got = false;
                using (var m = new Mutex(false, @"Local\NAMU.LABS.takeover." + Hash(Encoding.UTF8.GetBytes(newDir.ToLowerInvariant())).Substring(0, 16)))
                    try
                    {
                        try { got = m.WaitOne(120000); } catch (AbandonedMutexException) { got = true; }
                        if (Filled(newDir) || !Filled(oldDir)) return newDir;
                        if (!got) return oldDir;
                        if (Directory.Exists(newDir)) Directory.Delete(newDir);   // 비어 있음
                        return Move(oldDir, newDir) ? newDir : oldDir;
                    }
                    finally { if (got) m.ReleaseMutex(); }
            }
            catch (Exception ex) { Note("옛 설정을 옮기지 못해 옛 폴더를 그대로 씀: " + ex.Message); return Filled(newDir) ? newDir : oldDir; }
        }
        static bool Filled(string d) => Directory.Exists(d) && Directory.EnumerateFileSystemEntries(d).Any();

        static bool Move(string oldDir, string newDir)
        {
            string tmp = newDir + Part;
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);   // 지난번에 하다 만 것
            Directory.CreateDirectory(Path.GetDirectoryName(newDir));
            long size = 0; bool links = Link(oldDir);
            if (!links) foreach (var f in new DirectoryInfo(oldDir).EnumerateFileSystemInfos("*", SearchOption.AllDirectories)) { if ((f.Attributes & FileAttributes.ReparsePoint) != 0) { links = true; break; } if (f is FileInfo i) size += i.Length; }
            if (links || size > CopyLimit || Free(newDir) < size + (64L << 20))
            {
                Directory.Move(oldDir, newDir);   // 같은 디스크: 이름만 바뀜 (다른 폴더로 이어 둔 링크도 그대로)
                FixPaths(newDir, oldDir, newDir); Note("옛 설정 폴더의 이름을 바꿈: " + Path.GetFileName(oldDir) + " → " + Path.GetFileName(newDir));
                return true;
            }
            for (int t = 0; ; t++)
                try
                {
                    string before = Stamp(oldDir); int n = 0;
                    foreach (var d in Directory.GetDirectories(oldDir, "*", SearchOption.AllDirectories)) Directory.CreateDirectory(tmp + d.Substring(oldDir.TrimEnd('\\').Length));
                    Directory.CreateDirectory(tmp);
                    foreach (var f in Directory.GetFiles(oldDir, "*", SearchOption.AllDirectories)) { Copy(f, tmp + f.Substring(oldDir.TrimEnd('\\').Length)); n++; }
                    if (Stamp(oldDir) != before) throw new IOException("복사하는 동안 바뀜");
                    if (Stamp(tmp) != before) throw new IOException("복사한 것이 다름");
                    FixPaths(tmp, oldDir, newDir);
                    File.WriteAllText(Path.Combine(tmp, Mark), before, Encoding.ASCII);
                    Directory.Move(tmp, newDir);
                    Note("옛 설정을 이어받음: " + Path.GetFileName(oldDir) + " → " + Path.GetFileName(newDir) + " (" + n + ")");
                    return true;
                }
                catch (IOException) when (t < 3) { try { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); } catch { } Thread.Sleep(400); }
        }
        static bool Link(string d) => (File.GetAttributes(d) & FileAttributes.ReparsePoint) != 0;
        static long Free(string d) { try { return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(d))).AvailableFreeSpace; } catch { return long.MaxValue; } }
        static void Copy(string from, string to)
        {
            string a, b;
            using (var s = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) using (var h = SHA256.Create())
            {
                using (var o = new FileStream(to, FileMode.Create, FileAccess.Write)) { var buf = new byte[1 << 16]; int n; while ((n = s.Read(buf, 0, buf.Length)) > 0) { o.Write(buf, 0, n); h.TransformBlock(buf, 0, n, null, 0); } h.TransformFinalBlock(buf, 0, 0); o.Flush(true); }
                a = Hex(h.Hash);
            }
            using (var s = File.OpenRead(to)) using (var h = SHA256.Create()) b = Hex(h.ComputeHash(s));
            if (a != b) throw new IOException("복사한 파일이 다름: " + Path.GetFileName(from));
            File.SetLastWriteTimeUtc(to, File.GetLastWriteTimeUtc(from));
        }
        static string Hex(byte[] b) => BitConverter.ToString(b).Replace("-", "").ToLowerInvariant();
        static string Hash(byte[] b) { using (var h = SHA256.Create()) return Hex(h.ComputeHash(b)); }
        /// <summary>폴더 안 파일의 이름 · 크기 · 시각 (그 뒤에 누가 바꿨는지 보려고)</summary>
        static string Stamp(string dir)
        {
            int cut = dir.TrimEnd('\\').Length;
            return Hash(Encoding.UTF8.GetBytes(string.Join("\n", new DirectoryInfo(dir).GetFiles("*", SearchOption.AllDirectories).Where(f => f.Name != Mark).Select(f => f.FullName.Substring(cut).ToLowerInvariant() + "|" + f.Length + "|" + f.LastWriteTimeUtc.Ticks).OrderBy(x => x, StringComparer.Ordinal))));
        }
        /// <summary>맨 위 폴더의 설정 파일(.json) 안에 적힌 옛 폴더 경로를 새 폴더로</summary>
        static void FixPaths(string where, string oldDir, string newDir)
        {
            foreach (var f in Directory.GetFiles(where, "*.json"))
                try
                {
                    if (new FileInfo(f).Length > 4 << 20) continue;
                    var raw = File.ReadAllBytes(f); bool bom = raw.Length > 2 && raw[0] == 0xEF && raw[1] == 0xBB; string s = new UTF8Encoding(false, true).GetString(raw, bom ? 3 : 0, raw.Length - (bom ? 3 : 0)), t = s;
                    foreach (var p in new[] { new[] { oldDir.Replace("\\", "\\\\"), newDir.Replace("\\", "\\\\"), "\\" }, new[] { oldDir.Replace('\\', '/'), newDir.Replace('\\', '/'), "/" } })
                        foreach (var end in new[] { p[2], "\"" }) t = Swap(t, p[0] + end, p[1] + end);
                    if (t != s) { var time = File.GetLastWriteTimeUtc(f); File.WriteAllText(f, t, new UTF8Encoding(bom)); File.SetLastWriteTimeUtc(f, time); }
                }
                catch (Exception ex) { Note("경로 고치기 " + Path.GetFileName(f) + ": " + ex.Message); }
        }
        internal static string Swap(string s, string a, string b)
        {
            for (int i = 0; (i = s.IndexOf(a, i, StringComparison.OrdinalIgnoreCase)) >= 0; i += b.Length) s = s.Substring(0, i) + b + s.Substring(i + a.Length);
            return s;
        }

        /// <summary>새 이름으로 잘 켜진 뒤 (창이 뜨고 30초쯤): 복사하고 남은 옛 폴더를 지움. 그사이 누가 옛 폴더에 썼으면 지우지 않고 남겨 둠. busy = 옛 이름의 앱이 아직 돌고 있음 → 다음에</summary>
        public static void Done(string oldDir, string newDir, bool busy = false)
        {
            try
            {
                string mark = Path.Combine(newDir, Mark); if (busy || !File.Exists(mark)) return;
                if (Directory.Exists(oldDir) && !Link(oldDir))
                {
                    if (Stamp(oldDir) == File.ReadAllText(mark, Encoding.ASCII).Trim())
                    {
                        foreach (var f in Directory.GetFiles(oldDir, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
                        Directory.Delete(oldDir, true); Note("옛 설정 폴더 지움: " + Path.GetFileName(oldDir));
                    }
                    else Note("옛 설정 폴더가 그 뒤에 바뀌어 남겨 둠: " + oldDir);
                }
                File.Delete(mark);
            }
            catch (Exception ex) { Note("옛 설정 폴더 정리: " + ex.Message); }
        }

        // ═══════════ 포터블 · 파일 연결 ═══════════
        /// <summary>포터블 폴더에서 옛 exe 를 새 exe 로: 자동 실행 값 · 바로 가기 · 파일 연결을 돌리고 옛 exe 를 지움</summary>
        public static void Exe(string dir, string oldName, string newName)
        {
            string a = Path.Combine(dir, oldName + ".exe"), b = Path.Combine(dir, newName + ".exe");
            if (!File.Exists(b)) return;
            RunValue(oldName, newName, a, b); Classes(oldName, a, b); Links(a, b);
            foreach (var f in new[] { a, Path.ChangeExtension(a, ".com"), a + ".config" }) for (int t = 0; t < 20 && File.Exists(f); t++) try { File.Delete(f); } catch (Exception ex) { if (t == 19) Note(Path.GetFileName(f) + ": " + ex.Message); Thread.Sleep(300); }
        }

        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
        static bool Same(string a, string b) { try { return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase); } catch { return false; } }
        /// <summary>로그인 자동 실행 값: 옛 exe 를 가리킬 때만 새 이름 · 새 exe 로 (실행 옵션 · 꺼 둔 상태 그대로)</summary>
        public static void RunValue(string oldName, string newName, string oldExe, string newExe)
        {
            try
            {
                using (var run = Registry.CurrentUser.OpenSubKey(RunKey, true)) using (var ok = Registry.CurrentUser.OpenSubKey(Approved, true))
                {
                    if (!(run?.GetValue(oldName) is string cmd)) return;
                    string exe = cmd.StartsWith("\"") ? cmd.Substring(1, Math.Max(0, cmd.IndexOf('"', 1) - 1)) : cmd.Split(' ')[0];
                    if (!Same(exe, oldExe)) return;
                    if (run.GetValue(newName) == null) { run.SetValue(newName, Swap(cmd, exe, newExe)); if (ok?.GetValue(oldName) is byte[] b) ok.SetValue(newName, b, RegistryValueKind.Binary); }
                    run.DeleteValue(oldName, false); ok?.DeleteValue(oldName, false);
                }
            }
            catch (Exception ex) { Note("자동 실행 값: " + ex.Message); }
        }

        static readonly string[] Shells = { "*", "Directory", @"Directory\Background", "Drive", "Folder", "AllFilesystemObjects", "DesktopBackground" };
        static bool Mine(string key, string name) => key.StartsWith(name, StringComparison.OrdinalIgnoreCase) && (key.Length == name.Length || !char.IsLetterOrDigit(key[name.Length]));
        static List<string> Verbs(RegistryKey cls)
        {
            var l = Shells.ToList(); var r = new List<string>();
            using (var s = cls.OpenSubKey("SystemFileAssociations")) if (s != null) l.AddRange(s.GetSubKeyNames().Select(x => @"SystemFileAssociations\" + x));
            foreach (var k in l) using (var s = cls.OpenSubKey(k + @"\shell")) if (s != null) r.AddRange(s.GetSubKeyNames().Select(v => k + @"\shell\" + v));
            return r;
        }
        /// <summary>내 계정의 파일 연결 · 탐색기 메뉴에 적힌 옛 exe 경로를 새 exe 로. ProgID 이름은 그대로 둠 (사용자가 고른 기본 앱이 풀리지 않게)</summary>
        public static void Classes(string oldName, string oldExe, string newExe)
        {
            try
            {
                using (var cls = Registry.CurrentUser.OpenSubKey(@"Software\Classes", true))
                    if (cls != null) foreach (var k in cls.GetSubKeyNames().Where(x => Mine(x, oldName)).Concat(new[] { @"Applications\" + oldName + ".exe" }).Concat(Verbs(cls)).ToList()) Walk(cls, k, s => Swap(s, oldExe, newExe), 0);
            }
            catch (Exception ex) { Note("파일 연결: " + ex.Message); }
        }
        static void Walk(RegistryKey root, string path, Func<string, string> map, int depth)
        {
            using (var k = depth > 8 ? null : root.OpenSubKey(path, true))
            {
                if (k == null) return;
                foreach (var n in k.GetValueNames()) if (k.GetValue(n, null, RegistryValueOptions.DoNotExpandEnvironmentNames) is string s) { var t = map(s); if (t != s) k.SetValue(n, t, k.GetValueKind(n)); }
                foreach (var c in k.GetSubKeyNames()) Walk(k, c, map, depth + 1);
            }
        }
        /// <summary>옛 이름으로 만든 탐색기 메뉴가 있나 → 있으면 앱이 새 이름으로 메뉴를 다시 만든 뒤 DropVerbs 로 옛것을 지움 (메뉴가 두 개로 보이지 않게)</summary>
        public static bool HasVerbs(string oldName) { try { using (var cls = Registry.CurrentUser.OpenSubKey(@"Software\Classes")) return cls != null && Verbs(cls).Any(v => Mine(Path.GetFileName(v), oldName)); } catch { return false; } }
        public static void DropVerbs(string oldName) { try { using (var cls = Registry.CurrentUser.OpenSubKey(@"Software\Classes", true)) if (cls != null) foreach (var v in Verbs(cls)) if (Mine(Path.GetFileName(v), oldName)) cls.DeleteSubKeyTree(v, false); } catch (Exception ex) { Note("옛 메뉴: " + ex.Message); } }

        internal static Func<IEnumerable<string>> LinkFolders = () => new[] { Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Environment.GetFolderPath(Environment.SpecialFolder.Programs), Environment.GetFolderPath(Environment.SpecialFolder.SendTo),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar") };
        static void Links(string oldExe, string newExe)
        {
            try
            {
                var sh = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                object Do(object o, string m, System.Reflection.BindingFlags how, params object[] p) => o.GetType().InvokeMember(m, how, null, o, p);
                const System.Reflection.BindingFlags Get = System.Reflection.BindingFlags.GetProperty, Set = System.Reflection.BindingFlags.SetProperty, Call = System.Reflection.BindingFlags.InvokeMethod;
                foreach (var d in LinkFolders().Where(Directory.Exists)) foreach (var f in Directory.GetFiles(d, "*.lnk"))
                        try
                        {
                            var l = Do(sh, "CreateShortcut", Call, f); if (!Same(Do(l, "TargetPath", Get) as string, oldExe)) continue;
                            string ico = Do(l, "IconLocation", Get) as string ?? ""; Do(l, "TargetPath", Set, newExe); if (ico.IndexOf(oldExe, StringComparison.OrdinalIgnoreCase) >= 0) Do(l, "IconLocation", Set, Swap(ico, oldExe, newExe)); Do(l, "Save", Call);
                        }
                        catch (Exception ex) { Note(Path.GetFileName(f) + ": " + ex.Message); }
            }
            catch (Exception ex) { Note("바로 가기: " + ex.Message); }
        }

        /// <summary>옛 이름의 포트 알림 파일 (그 프로세스가 끝났을 때만 지움)</summary>
        public static void Port(string folder, string oldId)
        {
            try
            {
                string f = Path.Combine(folder, oldId.ToLowerInvariant() + ".json"); if (!File.Exists(f)) return;
                var m = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(f), "\"pid\"\\s*:\\s*(\\d+)");
                if (m.Success) try { using (var p = Process.GetProcessById(int.Parse(m.Groups[1].Value))) if (!p.HasExited && p.ProcessName.Equals(oldId, StringComparison.OrdinalIgnoreCase)) return; } catch (ArgumentException) { }
                File.Delete(f);
            }
            catch { }
        }
    }
}
