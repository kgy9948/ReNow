using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.Win32;

namespace ReplayLite
{
    /// <summary>
    /// 실험실 › 시스템 튜닝 (기본 꺼짐).
    /// 레지스트리 값을 바꾸기 전에 원래 값(있었는지 · 형식 · 내용)을 labs.restore 에 적어 두고,
    /// 끄거나 '모두 되돌리기' · 앱 제거(--labs-restore) 때 정확히 원래대로 돌린다 (없던 값은 지움).
    /// HKLM 값은 관리자 권한이 필요할 때만 UAC 로 ReNow 를 한 번 더 실행해 (--lab-reg) 바꾼다.
    /// </summary>
    public static class LabTweaks
    {
        public sealed class RegVal
        {
            public bool Machine;            // true = HKLM (관리자 필요) · false = HKCU
            public string Key, Name;
            public RegistryValueKind Kind;
            public object Value;
            public string Path => (Machine ? "HKLM\\" : "HKCU\\") + Key + " › " + Name;
        }

        public sealed class Tweak
        {
            public string Id;               // 설정 키 lab.<Id>
            public bool Reboot;             // 다시 시작해야 적용
            public bool Typed;              // 켤 때 문구 입력 확인 (위험이 큰 것)
            public Func<AppSettings, List<RegVal>> Values;
            public Func<string> Unsupported;  // 이 PC 에서 못 쓰는 이유 (null = 가능)
        }

        sealed class Entry
        {
            public string Id, Key, Name, Data;
            public bool Machine, Existed;
            public RegistryValueKind Kind;
        }

        // ─────────────── 실험 기능 정의 ───────────────
        internal const string GpuKey = @"Software\Microsoft\DirectX\UserGpuPreferences";
        internal const string KernelKey = @"SYSTEM\CurrentControlSet\Control\Session Manager\kernel";
        internal const string MmKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile";

        /// <summary>FFmpeg(캡처 · 인코딩)를 고성능 GPU 로 — Windows 설정 › 그래픽의 앱별 GPU 기본 설정과 같은 값</summary>
        public static readonly Tweak GpuPref = new Tweak
        {
            Id = "gpupref",
            Values = s =>
            {
                string ff = ReplayEngine.FindFfmpeg(s);
                if (ff == null) return null;
                ff = System.IO.Path.GetFullPath(ff);
                // 같은 값에 다른 그래픽 설정(예: SwapEffectUpgradeEnable=1;)이 같이 있으면 그대로 두고 GpuPreference 만
                string old = ReadString(false, GpuKey, ff) ?? "";
                string rest = string.Concat(old.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries)
                    .Where(p => !p.Trim().StartsWith("GpuPreference=", StringComparison.OrdinalIgnoreCase)).Select(p => p + ";"));
                return new List<RegVal> { new RegVal { Machine = false, Key = GpuKey, Name = ff, Kind = RegistryValueKind.String, Value = "GpuPreference=2;" + rest } };
            }
        };

        /// <summary>창이 안 보이는(트레이) 프로세스의 1ms 타이머 요청도 받아 줌 — Windows 11 에서 바뀐 동작을 예전처럼</summary>
        public static readonly Tweak GlobalTimer = new Tweak
        {
            Id = "globaltimer", Reboot = true, Typed = true,
            Unsupported = () => WinBuild > 0 && WinBuild < 22000 ? "Windows 11 에서만 쓸 수 있습니다 (Windows 10 은 원래 이렇게 동작합니다)" : null,
            Values = s => new List<RegVal> { new RegVal { Machine = true, Key = KernelKey, Name = "GlobalTimerResolutionRequests", Kind = RegistryValueKind.DWord, Value = 1 } }
        };

        /// <summary>멀티미디어 스케줄러(MMCSS)가 녹음 · 게임 소리 스레드에 CPU 를 더 주게 (SystemResponsiveness 20 → 10)</summary>
        public static readonly Tweak Mmcss = new Tweak
        {
            Id = "mmcss", Reboot = true, Typed = true,
            Values = s => new List<RegVal> { new RegVal { Machine = true, Key = MmKey, Name = "SystemResponsiveness", Kind = RegistryValueKind.DWord, Value = 10 } }
        };

        public static readonly Tweak[] All = { GpuPref, GlobalTimer, Mmcss };

        /// <summary>관리자 도우미(--lab-reg)가 바꿀 수 있는 HKLM 값 (그 밖의 값은 거부)</summary>
        static readonly string[][] MachineAllowed =
        {
            new[] { KernelKey, "GlobalTimerResolutionRequests" },
            new[] { MmKey, "SystemResponsiveness" },
        };

        static int? _build;
        static int WinBuild
        {
            get
            {
                if (_build == null)
                {
                    try { _build = int.TryParse(ReadString(true, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "CurrentBuildNumber"), out int b) ? b : 0; }
                    catch { _build = 0; }
                }
                return _build.Value;
            }
        }

        // ─────────────── 백업 파일 ───────────────
        /// <summary>시험용으로 바꿀 수 있음 (null = 설정 폴더의 labs.restore)</summary>
        public static string BackupFileOverride;
        public static string BackupFile => BackupFileOverride ?? System.IO.Path.Combine(AppSettings.AppDataDir, "labs.restore");
        static readonly object Gate = new object();

        static List<Entry> Load()
        {
            var list = new List<Entry>();
            try
            {
                if (!File.Exists(BackupFile)) return list;
                foreach (var line in File.ReadAllLines(BackupFile, Encoding.UTF8))
                {
                    var a = line.Split('\t');
                    if (a.Length < 7 || line.StartsWith("#")) continue;
                    list.Add(new Entry { Id = a[0], Machine = a[1] == "M", Key = a[2], Name = a[3], Existed = a[4] == "1", Kind = (RegistryValueKind)int.Parse(a[5]), Data = a[6] });
                }
            }
            catch (Exception ex) { Log.Write("실험실: 백업 파일을 읽지 못함: " + ex.Message); }
            return list;
        }

        static void Save(List<Entry> list)
        {
            if (list.Count == 0) { try { File.Delete(BackupFile); } catch { } return; }
            var sb = new StringBuilder("# Rewynd 실험실: 바꾸기 전 레지스트리 값 (끄거나 '모두 되돌리기' 때 이대로 복원). 지우지 마세요.\n");
            foreach (var e in list)
                sb.Append(e.Id).Append('\t').Append(e.Machine ? "M" : "U").Append('\t').Append(e.Key).Append('\t').Append(e.Name).Append('\t')
                  .Append(e.Existed ? "1" : "0").Append('\t').Append((int)e.Kind).Append('\t').Append(e.Data ?? "").Append('\n');
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(BackupFile));
            string tmp = BackupFile + ".tmp";
            File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
            if (File.Exists(BackupFile)) File.Replace(tmp, BackupFile, null); else File.Move(tmp, BackupFile);
        }

        public static bool IsApplied(string id) { lock (Gate) return Load().Any(e => e.Id == id); }
        public static bool AnyApplied { get { lock (Gate) return Load().Count > 0; } }
        public static string[] AppliedIds { get { lock (Gate) return Load().Select(e => e.Id).Distinct().ToArray(); } }

        // ─────────────── 레지스트리 ───────────────
        static RegistryKey Base(bool machine) =>
            RegistryKey.OpenBaseKey(machine ? RegistryHive.LocalMachine : RegistryHive.CurrentUser, Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Default);

        static readonly RegistryValueKind[] Kinds = { RegistryValueKind.DWord, RegistryValueKind.QWord, RegistryValueKind.String, RegistryValueKind.ExpandString, RegistryValueKind.MultiString, RegistryValueKind.Binary };

        static string Enc(RegistryValueKind k, object v)
        {
            switch (k)
            {
                case RegistryValueKind.DWord: return unchecked((int)Convert.ToInt64(v)).ToString();
                case RegistryValueKind.QWord: return Convert.ToInt64(v).ToString();
                case RegistryValueKind.MultiString: return Convert.ToBase64String(Encoding.UTF8.GetBytes(string.Join("\0", (string[])v)));
                case RegistryValueKind.Binary: return Convert.ToBase64String((byte[])v);
                default: return Convert.ToBase64String(Encoding.UTF8.GetBytes(Convert.ToString(v)));
            }
        }

        static object Dec(RegistryValueKind k, string d)
        {
            switch (k)
            {
                case RegistryValueKind.DWord: return int.Parse(d);
                case RegistryValueKind.QWord: return long.Parse(d);
                case RegistryValueKind.MultiString: { var s = Encoding.UTF8.GetString(Convert.FromBase64String(d)); return s.Length == 0 ? new string[0] : s.Split('\0'); }
                case RegistryValueKind.Binary: return Convert.FromBase64String(d);
                default: return Encoding.UTF8.GetString(Convert.FromBase64String(d));
            }
        }

        /// <summary>지금 값: 없으면 existed=false</summary>
        static bool Read(bool machine, string key, string name, out RegistryValueKind kind, out string data)
        {
            kind = RegistryValueKind.Unknown; data = null;
            using (var b = Base(machine))
            using (var k = b.OpenSubKey(key))
            {
                if (k == null || !k.GetValueNames().Contains(name, StringComparer.OrdinalIgnoreCase)) return false;
                kind = k.GetValueKind(name);
                var v = k.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                data = Kinds.Contains(kind) && v != null ? Enc(kind, v) : null;
                return true;
            }
        }

        static string ReadString(bool machine, string key, string name)
        {
            try { return Read(machine, key, name, out var k, out var d) && (k == RegistryValueKind.String || k == RegistryValueKind.ExpandString) ? (string)Dec(k, d) : null; }
            catch { return null; }
        }

        /// <summary>화면에 보일 지금 값 (없음 · 값)</summary>
        public static string Show(RegVal v)
        {
            try { return Read(v.Machine, v.Key, v.Name, out var k, out var d) ? (d == null ? "?" : Convert.ToString(Dec(k, d) is string[] m ? string.Join(" | ", m) : Dec(k, d))) : I18n.T("(없음)"); }
            catch { return "?"; }
        }

        // 바꿀 일: set (Kind · Data) 또는 del
        sealed class Op { public bool Del, Machine; public string Key, Name, Data; public RegistryValueKind Kind; }

        static bool Done(Op o)
        {
            try
            {
                bool has = Read(o.Machine, o.Key, o.Name, out var k, out var d);
                return o.Del ? !has : has && k == o.Kind && d == o.Data;
            }
            catch { return false; }
        }

        static void Exec(Op o)
        {
            using (var b = Base(o.Machine))
            {
                if (o.Del)
                {
                    using (var k = b.OpenSubKey(o.Key, true)) k?.DeleteValue(o.Name, false);
                }
                else
                {
                    using (var k = b.CreateSubKey(o.Key)) k.SetValue(o.Name, Dec(o.Kind, o.Data), o.Kind);
                }
            }
        }

        static string Pack(IEnumerable<Op> ops) =>
            Convert.ToBase64String(Encoding.UTF8.GetBytes(string.Join("\n", ops.Select(o => string.Join("\t", o.Del ? "del" : "set", o.Key, o.Name, (int)o.Kind, o.Data ?? "")))));

        static List<Op> Unpack(string b64) =>
            Encoding.UTF8.GetString(Convert.FromBase64String(b64)).Split('\n').Where(l => l.Length > 0).Select(l => l.Split('\t'))
                .Select(a => new Op { Del = a[0] == "del", Machine = true, Key = a[1], Name = a[2], Kind = (RegistryValueKind)int.Parse(a[3]), Data = a[4] }).ToList();

        static bool IsAdmin => StartupManager.IsAdmin;

        /// <summary>바꿀 일을 실행 (이미 그 상태인 것은 건너뜀). HKLM 이 남았고 관리자가 아니면 UAC 한 번. 실패하면 이유</summary>
        static string Run(List<Op> ops)
        {
            ops = ops.Where(o => !Done(o)).ToList();
            if (ops.Count == 0) return null;
            var local = ops.Where(o => !o.Machine || IsAdmin).ToList();
            var elevated = ops.Where(o => o.Machine && !IsAdmin).ToList();
            try { foreach (var o in local) Exec(o); }
            catch (Exception ex) { return I18n.T("레지스트리를 바꾸지 못했습니다: ") + ex.Message; }
            if (elevated.Count > 0)
            {
                try
                {
                    string exe = Process.GetCurrentProcess().MainModule?.FileName ?? System.Windows.Forms.Application.ExecutablePath;
                    using (var p = Process.Start(new ProcessStartInfo(exe, "--lab-reg " + Pack(elevated)) { UseShellExecute = true, Verb = "runas" }))
                    {
                        if (p != null && !p.WaitForExit(60000)) return I18n.T("관리자 도우미가 응답하지 않습니다");
                    }
                }
                catch (System.ComponentModel.Win32Exception) { return I18n.T("UAC 확인을 취소해서 바꾸지 못했습니다"); }
                catch (Exception ex) { return ex.Message; }
            }
            return ops.All(Done) ? null : I18n.T("값을 바꾸지 못했습니다 (권한 · 회사/학교 PC 정책 등)");
        }

        /// <summary>관리자 권한으로 다시 실행된 도우미: --lab-reg base64(ops). 허용된 HKLM 값만</summary>
        public static int ElevatedMain(string b64)
        {
            try
            {
                var ops = Unpack(b64);
                foreach (var o in ops)
                    if (!MachineAllowed.Any(a => string.Equals(a[0], o.Key, StringComparison.OrdinalIgnoreCase) && string.Equals(a[1], o.Name, StringComparison.OrdinalIgnoreCase))
                        || (!o.Del && o.Kind != RegistryValueKind.DWord && o.Kind != RegistryValueKind.QWord && o.Kind != RegistryValueKind.String && o.Kind != RegistryValueKind.ExpandString))
                        return 3;
                foreach (var o in ops) Exec(o);
                return ops.All(Done) ? 0 : 1;
            }
            catch { return 2; }
        }

        // ─────────────── 켜기 · 끄기 ───────────────
        /// <summary>켠다: 원래 값을 먼저 적어 두고 바꿈. 실패하면 바꾼 것을 되돌리고 이유</summary>
        public static string Apply(Tweak t, AppSettings s)
        {
            lock (Gate)
            {
                string why = t.Unsupported?.Invoke();
                if (why != null) return I18n.T(why);
                var vals = t.Values(s);
                if (vals == null || vals.Count == 0) return I18n.T("FFmpeg 를 찾지 못했습니다. 먼저 일반에서 FFmpeg 를 받으세요.");
                var all = Load();
                if (all.Any(e => e.Id == t.Id)) return null;
                // 다른 실험이 이미 같은 값을 바꿨으면 (원래 값이 아니므로) 겹치지 않게 거부
                if (vals.Any(v => all.Any(e => e.Machine == v.Machine && string.Equals(e.Key, v.Key, StringComparison.OrdinalIgnoreCase) && string.Equals(e.Name, v.Name, StringComparison.OrdinalIgnoreCase))))
                    return I18n.T("다른 실험 기능이 같은 값을 바꿔 두었습니다. 그것을 먼저 끄세요.");
                var mine = new List<Entry>();
                foreach (var v in vals)
                {
                    bool had;
                    RegistryValueKind k; string d;
                    try { had = Read(v.Machine, v.Key, v.Name, out k, out d); }
                    catch (Exception ex) { return I18n.T("지금 값을 읽지 못해 켜지 않습니다: ") + ex.Message; }
                    if (had && (d == null || !Kinds.Contains(k))) return I18n.T("지금 값의 형식을 그대로 저장할 수 없어 켜지 않습니다: ") + v.Path;
                    mine.Add(new Entry { Id = t.Id, Machine = v.Machine, Key = v.Key, Name = v.Name, Existed = had, Kind = had ? k : v.Kind, Data = had ? d : "" });
                }
                // 1) 백업을 먼저 저장 (바꾼 뒤 앱이 죽어도 되돌릴 수 있게)
                try { all.AddRange(mine); Save(all); }
                catch (Exception ex) { return I18n.T("원래 값을 저장하지 못해 켜지 않습니다: ") + ex.Message; }
                // 2) 바꿈
                string err = Run(vals.Select(v => new Op { Machine = v.Machine, Key = v.Key, Name = v.Name, Kind = v.Kind, Data = Enc(v.Kind, v.Value) }).ToList());
                if (err != null)
                {
                    // 일부만 바뀌었으면 원래대로 (안 바뀐 것은 건너뛰므로 UAC 를 취소했으면 다시 묻지 않음)
                    if (Run(RestoreOps(mine)) == null) { all.RemoveAll(e => e.Id == t.Id); Save(all); }
                    return err;
                }
                Log.Write("실험실: " + t.Id + " 켬 — " + string.Join(", ", vals.Select(v => v.Path + " = " + Convert.ToString(v.Value))));
                return null;
            }
        }

        static List<Op> RestoreOps(IEnumerable<Entry> list) =>
            list.Select(e => new Op { Del = !e.Existed, Machine = e.Machine, Key = e.Key, Name = e.Name, Kind = e.Kind, Data = e.Data }).ToList();

        /// <summary>끈다: 적어 둔 원래 값으로 정확히 (없던 값은 지움). 실패하면 이유 (백업은 남겨 둠)</summary>
        public static string Revert(string id)
        {
            lock (Gate)
            {
                var all = Load();
                var mine = all.Where(e => e.Id == id).ToList();
                if (mine.Count == 0) return null;
                string err = Run(RestoreOps(mine));
                if (err != null) return err;
                all.RemoveAll(e => e.Id == id); Save(all);
                Log.Write("실험실: " + id + " 끔 — 원래 값으로 되돌림");
                return null;
            }
        }

        /// <summary>실험실 › 모두 되돌리기 · 앱 제거: 바꾼 시스템 값을 전부 원래대로 (UAC 는 한 번만). 되돌린 개수 · 실패 이유</summary>
        public static string RevertAll(out int count)
        {
            lock (Gate)
            {
                var all = Load();
                count = all.Select(e => e.Id).Distinct().Count();
                if (all.Count == 0) return null;
                string err = Run(RestoreOps(all));
                if (err != null) return err;
                Save(new List<Entry>());
                Log.Write("실험실: 모두 되돌리기 — " + count + "개");
                return null;
            }
        }

        /// <summary>--labs-restore (설치 프로그램이 앱을 지우기 전에 부름): 0 = 성공</summary>
        public static int RestoreAllCli()
        {
            try { return RevertAll(out _) == null ? 0 : 1; }
            catch { return 2; }
        }
    }
}
