using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

namespace ReplayLite
{
    /// <summary>자동 클립 이벤트 이름표: 태그(파일 이름 뒤에 붙음) → 화면 이름 · 우선순위 (묶인 이벤트 중 어느 이름을 쓸지)</summary>
    public static class ClipTags
    {
        static readonly Dictionary<string, (string name, int prio)> Table = new Dictionary<string, (string, int)>(StringComparer.OrdinalIgnoreCase)
        {
            // 킬 · 승패
            { "Kill", ("킬", 20) }, { "Death", ("데스", 10) }, { "Assist", ("어시스트", 15) }, { "Headshot", ("헤드샷", 25) }, { "CritKill", ("치명타 킬", 25) },
            { "DoubleKill", ("더블킬", 50) }, { "TripleKill", ("트리플킬", 60) }, { "QuadraKill", ("쿼드라킬", 80) }, { "PentaKill", ("펜타킬", 90) },
            { "Multi3", ("3킬", 55) }, { "Multi4", ("4킬", 65) }, { "Multi5", ("5킬", 75) },
            { "UltraKill", ("울트라킬", 80) }, { "Rampage", ("램페이지", 90) }, { "Ace", ("에이스", 90) }, { "MVP", ("MVP", 60) }, { "FirstBlood", ("퍼스트 블러드", 40) },
            { "Win", ("승리", 60) }, { "Lose", ("패배", 12) }, { "RoundWin", ("라운드 승리", 20) }, { "RoundEnd", ("라운드 끝", 12) }, { "MatchEnd", ("경기 끝", 12) },
            // LoL · Dota 2
            { "BaronKill", ("바론", 70) }, { "DragonKill", ("드래곤", 40) }, { "HeraldKill", ("전령", 40) }, { "HordeKill", ("공허 유충", 35) }, { "Steal", ("오브젝트 스틸", 78) },
            { "TurretKill", ("포탑 파괴", 30) }, { "InhibKill", ("억제기 파괴", 30) }, { "Aegis", ("이지스 획득", 58) },
            // 로켓 리그
            { "Goal", ("골", 70) }, { "Save", ("세이브", 40) }, { "EpicSave", ("에픽 세이브", 60) }, { "Demolish", ("데몰리션", 40) }, { "HatTrick", ("해트트릭", 80) },
            { "AerialGoal", ("공중 골", 72) }, { "LongGoal", ("장거리 골", 74) }, { "BicycleGoal", ("바이시클 골", 75) }, { "BackwardsGoal", ("백워드 골", 74) }, { "TurtleGoal", ("터틀 골", 75) },
            { "HoopsGoal", ("후프 골", 75) }, { "PoolShot", ("풀샷 골", 75) }, { "OvertimeGoal", ("연장 골", 77) }, { "OwnGoal", ("자책골", 45) }, { "Shot", ("슈팅", 10) },
            { "HighFive", ("하이파이브", 11) }, { "LowFive", ("로우파이브", 11) }, { "Savior", ("세이비어", 50) }, { "Playmaker", ("플레이메이커", 50) },
            // 레이싱 · 비행
            { "Overtake", ("추월", 40) }, { "PosUp", ("순위 상승", 38) }, { "FastestLap", ("최고 랩", 50) }, { "BestLap", ("개인 최고 랩", 48) }, { "RaceWin", ("우승", 90) }, { "RaceEnd", ("완주", 45) },
            { "Collision", ("충돌", 10) }, { "Wreck", ("상대 대파", 50) }, { "Crash", ("추락 · 대파", 30) }, { "Landing", ("착륙", 20) }, { "Hit", ("피격", 9) }, { "Eject", ("비상 탈출", 40) },
            // RPG · 협동 · 카드
            { "BossKill", ("보스 처치", 80) }, { "BossStart", ("보스 등장", 30) }, { "LevelUp", ("레벨 업", 30) }, { "Achievement", ("업적 달성", 70) }, { "Advancement", ("발전 과제", 35) }, { "Challenge", ("도전 완료", 55) },
            { "MissionDone", ("임무 완료", 42) }, { "MissionFail", ("임무 실패", 11) }, { "Checkpoint", ("구간 통과", 30) }, { "Bounty", ("현상금", 18) }, { "Drop", ("값비싼 획득", 45) }, { "Pet", ("펫 획득", 88) },
            { "Quest", ("퀘스트 완료", 30) }, { "BestHand", ("최고 점수 패", 40) }, { "Qualified", ("라운드 통과", 30) }, { "Eliminated", ("탈락", 13) }, { "Screenshot", ("게임 스크린샷", 10) },
            // 리듬 게임
            { "SongClear", ("클리어", 45) }, { "SongEnd", ("곡 끝", 40) }, { "SongFail", ("곡 실패", 10) }, { "FullCombo", ("풀 콤보", 80) }, { "Perfect", ("퍼펙트", 90) }, { "NewRecord", ("신기록", 70) }, { "HighRate", ("목표 정확도", 60) },
            { "Loud", ("큰 소리", 10) }, { "Cue", ("소리 신호", 10) },
        };

        /// <summary>외부 이벤트가 붙인 이름 (태그 → 보낸 이름). 프로그램이 켜져 있는 동안만</summary>
        static readonly ConcurrentDictionary<string, string> Custom = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public static bool Known(string tag) => tag != null && Table.ContainsKey(tag);
        public static string Canon(string tag) => tag == null ? null : Table.Keys.FirstOrDefault(k => string.Equals(k, tag, StringComparison.OrdinalIgnoreCase));
        public static int Priority(string tag) => tag != null && Table.TryGetValue(tag, out var v) ? v.prio : 20;
        public static IEnumerable<string> All => Table.Keys;

        public static string Name(string tag)
        {
            if (tag == null) return null;
            if (Table.TryGetValue(tag, out var v)) return v.name;
            if (Custom.TryGetValue(tag, out var c)) return c;
            return tag.StartsWith("Multi", StringComparison.Ordinal) && tag.Length > 5 ? tag.Substring(5) + "킬" : tag;
        }

        public static void Label(string tag, string name)
        {
            if (Custom.Count > 200) Custom.Clear();
            if (!string.IsNullOrEmpty(name) && !Known(tag)) Custom[tag] = name;
        }

        /// <summary>보관함에서 파일 이름 끝의 태그를 알아보는 정규식 (모르는 이름은 태그로 보지 않음)</summary>
        public static readonly string FilePattern = "_(" + string.Join("|", Table.Keys.OrderByDescending(k => k.Length)) + @"|Multi\d|Highlight|Manual)( \(\d+\))?$";
    }

    /// <summary>한 이벤트가 저장할 구간. 비워 두면 자동 클립의 앞 · 뒤 시간을 쓴다</summary>
    public sealed class ClipSpan
    {
        /// <summary>이벤트가 실제로 일어난 때 (로그가 늦게 써지는 게임) · 없으면 지금</summary>
        public DateTime? At;
        /// <summary>여기서부터 저장 (곡 시작 등) · 없으면 At 에서 Before 초 앞</summary>
        public DateTime? From;
        public int Before, After;
        /// <summary>길게 저장하는 이벤트 (곡 전체): 바로 앞 저장의 최소 간격에 걸려 버려지지 않게</summary>
        public bool Whole;
    }

    /// <summary>연속 이벤트 묶기 · 최소 간격 (시계를 밖에서 받아 시험할 수 있게 따로 뺌)</summary>
    public sealed class ClipGroup
    {
        public const int MaxChain = 12;   // 연속 이벤트로 저장을 미루는 최대 시간(초)
        string _tag; int _prio, _lastPrio; DateTime _first, _from, _due, _last = DateTime.MinValue;
        public bool Pending => _tag != null;
        public DateTime Due => _due;

        /// <returns>받아들였으면 true (최소 간격 때문에 버렸으면 false)</returns>
        public bool Add(DateTime now, string tag, ClipSpan sp, int before, int after, int cooldown)
        {
            if (sp != null && sp.Before > 0) before = sp.Before;
            if (sp != null && sp.After > 0) after = sp.After;
            before = Math.Max(3, before); after = Math.Max(1, after);
            DateTime at = sp?.At ?? now; if (at > now) at = now;
            DateTime from = sp?.From ?? at.AddSeconds(-before);
            DateTime due = at.AddSeconds(after); if (due < now) due = now;
            int prio = ClipTags.Priority(tag);
            if (_tag == null)
            {
                // 최소 간격 안이라도 방금 저장한 것보다 큰 장면(킬 뒤의 에이스 · 펜타킬)은 버리지 않는다
                if ((now - _last).TotalSeconds < cooldown && !(sp?.Whole ?? false) && prio <= _lastPrio) return false;
                _first = now; _from = from; _due = due; _tag = tag; _prio = prio;
                return true;
            }
            if (prio >= _prio) { _tag = tag; _prio = prio; }
            if (from < _from) _from = from;
            if ((now - _first).TotalSeconds < MaxChain && due > _due) _due = due;
            return true;
        }

        public (int seconds, string tag) Take(DateTime now)
        {
            var r = ((int)Math.Ceiling((now - _from).TotalSeconds), _tag);
            _tag = null; _last = now; _lastPrio = _prio;
            return r;
        }

        public void Clear() { _tag = null; }
    }
}
