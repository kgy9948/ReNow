using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ReplayLite
{
    /// <summary>
    /// 녹음 믹서: 녹화에 들어가는 소리(시스템/게임 · 선택한 앱 · 마이크)의 음량과 음소거를 바로 바꾼다.
    /// 녹화(버퍼)를 다시 시작하지 않고, 오디오 파이프로 보내기 직전에 곱해 준다 (AudioSpec.Gain).
    /// PC 창(홈의 '녹음 믹서')과 DeckNow(태블릿, /api/mixer)에서 같은 값을 쓴다.
    /// </summary>
    public static class RecMixer
    {
        static readonly object _lock = new object();
        static List<AudioPipeSource> _live = new List<AudioPipeSource>();
        /// <summary>지금 설정 (TrayApp 이 넣어 줌. 설정을 적용하면 객체가 바뀌므로 함수로)</summary>
        public static Func<AppSettings> Settings;
        /// <summary>믹서 값이 바뀜 (PC 창이 슬라이더를 맞춤)</summary>
        public static event Action Changed;

        public static void Attach(List<AudioPipeSource> list) { lock (_lock) _live = list.ToList(); Apply(); }
        /// <summary>지금 녹화에 들어가는 소리들</summary>
        public static List<AudioPipeSource> LiveSources() { lock (_lock) return _live.ToList(); }
        public static void Detach(List<AudioPipeSource> list) { lock (_lock) if (_live.Count > 0 && list.Contains(_live[0])) _live = new List<AudioPipeSource>(); }

        static string AppKey(string exe) => "app:" + Path.GetFileNameWithoutExtension(exe ?? "").ToLowerInvariant();
        /// <summary>소스 → 믹서 채널 (desktop · mic · app:이름)</summary>
        public static string KeyOf(AudioSpec sp) =>
            sp.IsMic ? "mic" : sp.Stem != StemKind.None ? "desktop" : sp.Kind == AudioKind.ProcessInclude && sp.PidProvider == null && !string.IsNullOrEmpty(sp.AppExe) ? AppKey(sp.AppExe) : "desktop";

        static int Clamp(int v) => Math.Max(0, Math.Min(200, v));

        /// <summary>"discord=80,0;spotify=100,1" (음량,음소거)</summary>
        static Dictionary<string, (int vol, bool mute)> ParseApps(string s)
        {
            var d = new Dictionary<string, (int, bool)>(StringComparer.OrdinalIgnoreCase);
            foreach (var part in (s ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var kv = part.Split('='); if (kv.Length != 2) continue;
                var v = kv[1].Split(',');
                int.TryParse(v[0], out int vol);
                d[kv[0].Trim()] = (Clamp(vol), v.Length > 1 && v[1] == "1");
            }
            return d;
        }
        static string WriteApps(Dictionary<string, (int vol, bool mute)> d) => string.Join(";", d.Select(kv => $"{kv.Key}={kv.Value.vol},{(kv.Value.mute ? 1 : 0)}"));

        public static float GainFor(AudioSpec sp, AppSettings s)
        {
            if (sp.IsMic) return s.MicMuted || MicPtt.Gated ? 0f : Clamp(s.MicVolume) / 100f;   // 푸시 투 토크: 키를 안 누르면 0
            if (s.DesktopMuted) return 0f;
            float g = Clamp(s.DesktopVolume) / 100f;
            string k = KeyOf(sp);
            if (k.StartsWith("app:") && ParseApps(s.AppVolumes).TryGetValue(k.Substring(4), out var a)) g = a.mute ? 0f : g * a.vol / 100f;
            return g;
        }

        /// <summary>지금 녹음 중인 소스에 음량 적용</summary>
        public static void Apply()
        {
            var s = Settings?.Invoke(); if (s == null) return;
            lock (_lock) foreach (var a in _live) a.Spec.Gain = GainFor(a.Spec, s);
        }

        /// <summary>채널 목록 (음량 0~200 %, 음소거, 지금 소리 크기 0~1)</summary>
        public static List<Dictionary<string, object>> Channels()
        {
            var s = Settings?.Invoke() ?? new AppSettings();
            List<AudioPipeSource> live; lock (_lock) live = _live.Where(a => a.Spec.Stem == StemKind.None).ToList();
            double Peak(Func<string, bool> match) { double p = 0; foreach (var a in live) if (match(KeyOf(a.Spec))) p = Math.Max(p, a.Peak); return Math.Round(Math.Min(1, p), 3); }
            var list = new List<Dictionary<string, object>>
            {
                MiniJson.O("id", "desktop", "label", "시스템 · 게임 소리", "volume", Clamp(s.DesktopVolume), "muted", s.DesktopMuted,
                           "enabled", s.DesktopAudio, "active", live.Any(a => !a.Spec.IsMic), "peak", Peak(k => k != "mic"))
            };
            if (s.DesktopAudio && s.DesktopMode == DesktopAudioMode.SelectedApps)
            {
                var apps = ParseApps(s.AppVolumes);
                foreach (var exe in (s.AudioApps ?? "").Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => x.Length > 0).Take(6))
                {
                    string key = AppKey(exe); string name = key.Substring(4);
                    var a = apps.TryGetValue(name, out var v) ? v : (100, false);
                    list.Add(MiniJson.O("id", key, "label", "  └ " + name, "volume", a.Item1, "muted", a.Item2, "enabled", true,
                                        "active", live.Any(x => KeyOf(x.Spec) == key), "peak", Peak(k => k == key)));
                }
            }
            list.Add(MiniJson.O("id", "mic", "label", "마이크", "volume", Clamp(s.MicVolume), "muted", s.MicMuted,
                                "enabled", s.Microphone, "active", live.Any(a => a.Spec.IsMic), "peak", Peak(k => k == "mic")));
            return list;
        }

        public static Dictionary<string, object> StatusObject() => MiniJson.O("channels", Channels(), "recording", _live.Count > 0);

        /// <summary>음량(0~200)·음소거 바꾸기 → 저장 · 바로 적용</summary>
        public static void Set(string id, int? volume, bool? mute)
        {
            var s = Settings?.Invoke(); if (s == null || string.IsNullOrEmpty(id)) return;
            if (id == "desktop") { if (volume.HasValue) s.DesktopVolume = Clamp(volume.Value); if (mute.HasValue) s.DesktopMuted = mute.Value; }
            else if (id == "mic") { if (volume.HasValue) s.MicVolume = Clamp(volume.Value); if (mute.HasValue) s.MicMuted = mute.Value; }
            else if (id.StartsWith("app:"))
            {
                var apps = ParseApps(s.AppVolumes); string name = id.Substring(4).ToLowerInvariant();
                var cur = apps.TryGetValue(name, out var v) ? v : (100, false);
                apps[name] = (volume.HasValue ? Clamp(volume.Value) : cur.Item1, mute ?? cur.Item2);
                s.AppVolumes = WriteApps(apps);
            }
            else throw new ArgumentException("알 수 없는 채널: " + id);
            try { s.Save(); } catch { }
            Apply();
            Changed?.Invoke();
        }
    }
}
