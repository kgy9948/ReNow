# 자동 클립 시험 자료의 출처

`tests/*.cs` 의 메시지 표본이 어디서 왔는지 적어 둔 표입니다 (2026-12-23 확인). 코드는 모두 새로 썼고, 다른 프로그램의 코드는 가져오지 않았습니다. GPL · 라이선스 없는 저장소에서는 형식(사실)만 참고했습니다.

**표본 종류** — *실제*: 게임이 남긴 줄 · 파일을 누군가 공개한 것 · *문서*: 제작사나 도구의 문서에 적힌 예 · *모양*: 공개된 형식 설명대로 시험이 만든 것 (실제 게임에서 받은 것이 아님) · *이 PC*: 개발에 쓴 PC 에 그 게임이 남긴 파일의 이름과 시각을 본 것

| 게임 | 종류 | 출처 |
|---|---|---|
| 리그 오브 레전드 | 문서 | Riot `static.developer.riotgames.com/docs/lol/liveclientdata_events.json`. `HordeKill` · `GameEnd` 는 AlsoSylv/Irelia `events.json` (MIT) |
| CS2 | 모양 | 필드 이름: osztenkurden/csgogsi 시험 자료 (MIT) |
| Dota 2 | 실제(다듬음) | TomHumphries/dota-alerts `match-end.json` (필드만), 형식 MrBean355/dota2-gsi (Apache-2.0). 연속 킬 18초는 게임 규칙 |
| 로켓 리그 | 문서 | 공식 Stats API 문서의 사본 kevindjf/rl-stats-overlay, 이벤트 이름 s1gh/RLToolkit `statfeed.go` (MIT), 골 다시 보기 중복은 FourCourtJester/Single-Studio (MIT) |
| F1 | 문서 · 실제 | EA UDP 명세 사본 LarsLaskowski/F1-Telemetry (MIT). F1 23 패킷 앞부분: racehub-io/f1-telemetry-client |
| EZ2ON REBOOT : R | 이 PC | `Replay\곡43_N.ezr`: 45곡의 파일 시각에서 한 판에 `_0`(최고 기록) 과 `_1`(그 밖) 이 같이 바뀐 적이 없음. 이 규칙은 시각을 보고 짐작한 것 |
| 레인보우 식스 시즈 | 이 PC | `MatchReplay\Match-…\…-R01.rec` 이 라운드마다 하나씩 |
| 배틀그라운드 | 이 PC | `Demos\match.bro…`: 경기 길이 + 시작 시각 = 폴더가 생긴 시각. 모든 파일이 끝난 뒤 0.1~0.5초 안에 한꺼번에 생김 |
| 스팀 업적 | 이 PC · 모양 | `UserGameStats_*.bin` 의 구조. Holdi601/3DHeat-Watcher 문서 (MIT) |
| 워 썬더 | 실제 | IhaveSwordz/WTAutoLogger, Ktpls/wtutility, FURRO404/WT_KNOWLEDGE_DOCS 에 공개된 `hudmsg`. 언어별 말은 게임 언어 파일 (gszabi99/War-Thunder-Datamine). **한국어 화면의 원문은 못 구해** 언어 파일의 말로 만든 줄 |
| 마인크래프트 | 실제 · 문서 | 공개 이슈의 로그 줄 (RpgDifficulty#84 · Iris#3074 · Iris#3101 · baritone#2044 · baritone#1419), 문구는 게임의 en_us · ko_kr |
| 패스 오브 엑자일 | 모양 | klayver/poe-log-monitor (MIT), 26wv/poe2-core (Apache-2.0), 한국어 ktu0216/poe2-saegida · zmtq05/Exile-UI-Korean (MIT) |
| 하스스톤 | 실제 | HearthSim/hsreplay-test-data `puzzle_player.power.log` (CC0-1.0) |
| 매직 아레나 | 문서 | manasight/manasight-parser 단위 시험 (MIT/Apache-2.0) |
| 엘리트 데인저러스 | 실제 | rster2002/ed-journals 시험 파일 (MIT), `PVPKill` 은 공식 저널 문서 |
| 이브 온라인 · 발라트로 | 문서 | 3DHeat-Watcher `game-eve.md` (MIT) · 공개된 저장 형식 설명 |
| 워프레임 | 실제 · 문서 | 공개 표본의 줄 형식, 사망 줄은 WFCD/warframe-deathlog (Apache-2.0) 의 형식 |
| 폴 가이즈 | 문서 | ShootMe/FallGuysStats 가 찾는 문장 (MIT) |
| 리매치 · 데드락 | 실제 · 문서 | Hako 시험의 줄(형식만) · questpump (MIT) |
| 팀 포트리스 2 | 실제 | russellane/tf2mon · Oples/tf2-stats (MIT) |
| 타르코프 | 실제 | josephjang/TarkovHelper `eft-log-patterns.md` (MIT) |
| 에이지 오브 엠파이어 4 | 실제 | forums.ageofempires.com 에 올라온 `warnings.log` (2023~24) |
| 스타크래프트 II · 룬테라 | 문서 | Blizzard 의 2016년 글 · Riot 개발자 문서 |
| 이터널 리턴 | 실제 | qwwe132/ReturnPlay `scripts/test-gamelog.mjs` (앱 부분 MIT, `recorder/` 는 쓰지 않음). 로비 줄은 이 PC 의 `Player.log` 에서도 확인 |
| 월드 오브 워크래프트 | 실제 | warcraft.wiki.gg, aza547/wow-recorder 시험 로그의 줄 |
| 스타워즈: 구 공화국 | 실제 | dubada01/SWTORCombatParser 시험 로그 (MIT) |
| 엘더스크롤 온라인 | 모양 | esoui/esoui 의 형식 설명, brainsnorkel/eso-live-encounterlog-sets-abilities (MIT) |
| 스타 시티즌 | 실제 · 문서 | SC-Bridge/sc-companion `parser-patterns.csv` (MIT) |
| IL-2 | 실제 | vaal-/il2_stats 의 주석 표본 (MIT) |
| PEAK · R.E.P.O. · 발헤임 · 파스모포비아 · VRChat | 실제 | 공개 저장소의 표본 줄 (형식만), PhasmophobiaDiscordRPC (MIT), dd86k/vrcd (BSD) |
| 슬레이 더 스파이어 2 · 리스크 오브 레인 2 | 실제 | valarao/study-the-spire (MIT) · jomadavies/ROR2-Item-Prediction |
| 슬레이 더 스파이어 1 · 에테르나 · YARG · 클론 히어로 | 문서 | 공개 도구 · 소스에 적힌 파일 자리와 칸 이름 (표본 없음) |
| 아세토 코르사 계열 · iRacing · 르망 · AMS2 / 프로젝트 카스 · 레이스룸 · 팰컨 BMS | 모양 | 제작사가 공개한 공유 메모리 문서 · 헤더의 자리표 |
| 포르자 · 더트 · WRC · 렉페스트 2 · 라이브 포 스피드 · X-Plane | 모양 | 제작사의 데이터 출력 · 텔레메트리 · InSim · 웹 API 문서 (더트는 ErlerPhilipp/dr2_logger, MIT) |
| DJMAX RESPECT V | 문서 | orphera/overmax `docs/guides/ipc-protocol-guide.md` (MIT) |
| osu! · 비트 세이버 | 문서 | tosu `api/types/v2.ts` · opl-/beatsaber-http-status (MIT) · DataPuller 의 칸 이름 |
| 올드스쿨 룬스케이프 | 문서 | runelite/runelite `ScreenshotPlugin` 의 폴더 이름 (BSD-2-Clause) |
| 유로 트럭 2 · rFactor 2 | 모양 | 플러그인의 공개된 자리표 |
| 화면 인식 | 모양 | 시험이 그린 그림. **실제 게임 화면으로는 확인하지 않음** |

## 배틀그라운드 킬 책갈피 (MarkTests.cs)

- 이 PC 의 실제 경기 폴더(2018-42 ~ 44) 20개에서 파일 모양을 확인하고, 이름 · 번호는 지어내서 다시 만들었다. 실제 파일은 담지 않는다.
- `REAL_PUBG=1` 은 이 PC 의 폴더를 읽기만 하며 시각 · 무기만 찍는다. `REAL_FFMPEG=경로` 는 시계가 찍힌 영상을 녹화해 책갈피 위치를 견준다.
