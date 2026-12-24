using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace ReplayLite
{
    /// <summary>
    /// 게임 자동 감지 (ShadowPlay / Medal 의 "게임 감지"와 같은 방식):
    ///  1) 알려진 게임 exe 목록 / 사용자가 추가한 exe
    ///  2) 게임 런처 설치 경로(steamapps 등)
    ///  3) 포그라운드 창이 모니터 전체를 덮는 전체 화면/테두리 없는 창
    /// 브라우저·메신저·영상 플레이어 같은 일반 앱은 전체 화면이어도 제외한다.
    /// </summary>
    public static class GameDetector
    {
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();

        static readonly HashSet<string> KnownGames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "League of Legends.exe", "VALORANT-Win64-Shipping.exe", "cs2.exe", "csgo.exe", "dota2.exe",
            "Overwatch.exe", "FortniteClient-Win64-Shipping.exe", "r5apex.exe", "r5apex_dx12.exe", "TslGame.exe",
            "GenshinImpact.exe", "StarRail.exe", "ZenlessZoneZero.exe", "eldenring.exe", "MonsterHunterWilds.exe",
            "helldivers2.exe", "javaw.exe", "Minecraft.Windows.exe", "RainbowSix.exe", "RainbowSix_Vulkan.exe",
            "EscapeFromTarkov.exe", "destiny2.exe", "Warframe.x64.exe", "MapleStory.exe", "lostark.exe",
            "BlackDesert64.exe", "Diablo IV.exe", "StarCraft II.exe", "SC2_x64.exe", "Hearthstone.exe",
            "RocketLeague.exe", "GTA5.exe", "GTA5_Enhanced.exe", "RDR2.exe", "Cyberpunk2077.exe", "bf2042.exe",
            "cod.exe", "nikke.exe", "BlueArchive.exe", "osu!.exe", "re7.exe", "FF6.exe", "PathOfExile.exe",
            "PathOfExile2.exe", "deadlock.exe", "Marvel-Win64-Shipping.exe", "TheFinals.exe", "Palworld-Win64-Shipping.exe",
            // 2.0 이후 추가: 국내 온라인 · 레이싱 · 스포츠 · 격투 · 액션 · 생존 · 협동
            "DNF.exe", "SuddenAttack.exe", "fczf.exe", "fifa4zf.exe", "FC25.exe", "FC26.exe", "eFootball.exe", "NBA2K25.exe", "NBA2K26.exe",
            "F1_22.exe", "F1_23.exe", "F1_24.exe", "F1_25.exe", "ForzaHorizon5.exe", "AC2-Win64-Shipping.exe", "iRacingSim64DX11.exe",
            "StreetFighter6.exe", "Polaris-Win64-Shipping.exe", "MK12.exe", "Brawlhalla.exe",
            "b1-Win64-Shipping.exe", "sekiro.exe", "DarkSoulsIII.exe", "nightreign.exe", "MonsterHunterWorld.exe", "MonsterHunterRise.exe",
            "LOP-Win64-Shipping.exe", "witcher3.exe", "bg3.exe", "bg3_dx11.exe", "HogwartsLegacy.exe", "Starfield.exe", "SkyrimSE.exe", "Fallout4.exe",
            "GoW.exe", "Hades2.exe", "Hollow Knight.exe", "Hollow Knight Silksong.exe", "Diablo III64.exe",
            "Wow.exe", "ffxiv_dx11.exe", "Gw2-64.exe", "TL.exe", "BH3.exe",
            "HuntGame.exe", "DeltaForceClient-Win64-Shipping.exe", "HaloInfinite.exe", "bf6.exe", "SoTGame.exe",
            "DeadByDaylight-Win64-Shipping.exe", "Lethal Company.exe", "Phasmophobia.exe", "REPO.exe", "PEAK.exe", "Among Us.exe",
            "FallGuys_client_game.exe", "Valheim.exe", "Terraria.exe", "RustClient.exe", "DayZ_x64.exe", "SonsOfTheForest.exe",
            "enshrouded.exe", "FactoryGameSteam-Win64-Shipping.exe", "factorio.exe", "Cities2.exe", "Overcooked2.exe",
            // 리듬 게임: 오락실 기판 데이터를 돌리는 홈케이드 로더 · PC 리듬 게임
            "spice.exe", "spice64.exe", "chusanApp.exe", "chuniApp.exe", "Sinmai.exe", "mu3.exe", "sv6c.exe", "bm2dx.exe",
            "DJMAX RESPECT V.exe", "Muse Dash.exe", "Beat Saber.exe", "Etterna.exe", "Quaver.exe", "Rhythm Doctor.exe"
        };

        /// <summary>자동 클립 표에 있는 게임 (이터널 리턴 · EZ2ON 등).</summary>
        static readonly HashSet<string> AutoClipGames = new HashSet<string>(GameDef.All.Where(d => !d.AnyGame).SelectMany(d => d.Exe), StringComparer.OrdinalIgnoreCase);

        static readonly HashSet<string> NotGames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "chrome.exe", "msedge.exe", "firefox.exe", "whale.exe", "opera.exe", "brave.exe", "vivaldi.exe",
            "discord.exe", "kakaotalk.exe", "slack.exe", "teams.exe", "ms-teams.exe", "zoom.exe", "obs64.exe",
            "vlc.exe", "mpc-hc64.exe", "potplayermini64.exe", "potplayer.exe", "spotify.exe", "code.exe",
            "devenv.exe", "explorer.exe", "notepad.exe", "powerpnt.exe", "winword.exe", "excel.exe",
            "replaylite.exe", "renow.exe", "rewynd.exe", "pclinkhost.exe", "decknow.exe", "tapdeck.exe", "steamwebhelper.exe", "steam.exe", "epicgameslauncher.exe",
            "riotclientux.exe", "riotclientservices.exe", "battle.net.exe", "leagueclientux.exe", "leagueclient.exe",
            "claude.exe", "vrchat.exe_"
        };

        public static bool IsKnownGame(string exe, AppSettings s)
        {
            if (string.IsNullOrEmpty(exe)) return false;
            if (KnownGames.Contains(exe) || AutoClipGames.Contains(exe)) return true;
            foreach (var x in (s?.ExtraGameExes ?? "").Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
                if (string.Equals(x.Trim(), exe, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        public static bool IsGame(WindowInfo w, AppSettings s)
        {
            if (w == null || string.IsNullOrEmpty(w.ExeName)) return false;
            if (IsKnownGame(w.ExeName, s)) return true;
            if (NotGames.Contains(w.ExeName)) return false;
            return w.LikelyGame;
        }

        /// <summary>지금 녹화할 게임 창. 포그라운드 게임 우선, 없으면 가장 큰 게임 창. 없으면 null.</summary>
        public static WindowInfo FindGame(AppSettings s)
        {
            var wins = WindowEnumerator.GetWindows();
            var fg = GetForegroundWindow();
            var games = wins.Where(w => !w.Minimized && IsGame(w, s)).ToList();
            if (games.Count == 0) return null;
            var front = games.FirstOrDefault(w => w.Hwnd == fg);
            if (front != null) return front;
            // 알려진 게임이 우선, 그다음 큰 창
            return games.OrderBy(w => IsKnownGame(w.ExeName, s) ? 0 : 1)
                        .ThenByDescending(w => (long)w.Width * w.Height).First();
        }
    }
}
