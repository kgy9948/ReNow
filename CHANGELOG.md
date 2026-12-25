# Rewynd 변경 내역 (옛 이름 ReNow · ReplayLite)

## 1.12.2 (2026-12-26) — 저장한 장면을 잃지 않게 · No saved moment lost
- **같은 순간에 두 번 저장하면 클립이 깨지던 문제**를 고쳤습니다. 단축키를 빨리 두 번 누르거나 자동 클립과 겹칠 때 생겼습니다.
- **녹화 화면이나 설정이 바뀐 직후에 저장해도 그 앞 장면이 함께 남습니다.** 화면 크기가 달라졌으면 파일을 나눠 저장하고 알려 줍니다. 단축키나 테마처럼 녹화와 상관없는 설정은 적용해도 녹화를 끊지 않습니다.
- **게임 해상도를 바꾸면** 화면이 잘리거나 작게 녹화될 수 있던 것을, 새 크기로 스스로 다시 시작하게 했습니다.
- **저장 폴더에 쓸 수 없으면**(드라이브 빠짐 · 가득 참) 다른 폴더에 저장하고 알립니다. 그것도 안 되면 장면을 잡아 두어 되감아 고르기에서 다시 저장할 수 있습니다. 디스크가 가득 찼을 때 녹화가 통째로 지워지던 문제도 고쳤습니다.
- 저장하자마자 Rewynd 를 끄거나 Windows 를 꺼도 클립을 마저 저장합니다. 갑자기 꺼져 남은 녹화를 다음에 살리면 알려 줍니다.
- 비트레이트가 높을 때 클립의 마지막 화면이 깨지던 문제, 게임이 꺼진 뒤 마지막 장면을 저장할 수 없던 문제를 고쳤습니다.
- 녹화를 멈췄다 이은 곳 뒤로 소리가 화면보다 조금(0.1초 안쪽) 앞설 수 있던 것, CPU 로 녹화하는 PC 가 아주 바쁘면 버퍼가 비어 있던 것을 고쳤습니다.
- **AV1 을 고르면 아무것도 저장되지 않던 문제**: AV1 은 목록에서 빼고, 골라 두었다면 HEVC 로 녹화합니다.
- 다른 프로그램이 클립보드를 쓰는 중에 클립을 복사하면 Rewynd 가 꺼지던 문제를 고쳤습니다.
- **편집**: 하던 편집을 클립마다 기억해 창을 닫아도 이어서 합니다. .ts 클립을 자르면 앞부분이 빠지고 소리가 어긋나던 문제, 용량을 맞춘 영상이 정한 크기를 넘던 문제를 고쳤습니다. 담을 수 없는 길이면 얼마나 줄여야 하는지 알려 줍니다.
- 휴지통이 없는 드라이브에서 지운 클립이 말없이 완전히 사라지던 것을, 먼저 묻게 했습니다. 저장 공간 관리도 그런 파일은 건드리지 않습니다.
- 설정: 적용하지 않고 창을 닫으면 묻습니다. 태블릿 · 오버레이에서 바꾼 값을 옛 값으로 되돌리지 않고, 설정 파일이 깨지면 바로 앞의 것으로 되살립니다.
- 자동 클립: 최소 간격 안이라도 앞 장면보다 큰 이벤트(킬 뒤의 에이스)는 저장합니다.
- '저장 후 새로 시작' 방식에서 저장할 때마다 최대 2초가 빠지던 문제를 고쳤습니다. 그 대신 앞 2초쯤은 겹칠 수 있습니다.
- 녹화를 시작했거나 저장에 실패했을 때도 '클립 완료!' 가 뜨던 것, 영어 화면에 남아 있던 한글을 고쳤습니다.

---
- **Two saves at the same moment no longer break each other.** This happened when the hotkey was pressed twice quickly or an auto clip came at the same time.
- **Saving right after the recorded screen or a setting changed keeps the scenes before it.** If the screen size changed you get separate files and a notice. Settings that have nothing to do with recording, such as hotkeys or the theme, no longer interrupt it.
- **When a game changes its resolution**, recording restarts at the new size by itself. The picture could be cut off or small before.
- **If the save folder can't be written** (drive unplugged or full), the clip goes to another folder and you are told. If that fails too, the scene is held so you can save it again under Rewind and pick. A full disk no longer deletes a whole recording.
- Clips are finished even if you close Rewynd or shut Windows down right after saving. Recordings rescued after a crash are now announced.
- Fixed the broken last picture of clips at high bitrates, and saving the last scene after a game has closed.
- After a pause or restart in a recording the sound could run up to 0.1 seconds ahead of the picture; this is fixed. On a very busy PC that records with the CPU, the buffer no longer stays empty.
- **Choosing AV1 meant nothing could be saved.** AV1 is gone from the list; if you had picked it, Rewynd records in HEVC.
- Copying a clip while another program uses the clipboard no longer closes Rewynd.
- **Editing**: your edit of a clip is remembered when you close the window. Cutting .ts clips no longer loses the beginning or shifts the sound, and videos made for a size limit stay within it. If a video is too long to fit, Rewynd says how short it has to be.
- On drives without a recycle bin, deleting a clip now asks first instead of removing it for good without a word. Storage clean-up leaves such files alone.
- Settings: closing the window with changes you did not apply asks first. Values changed from the tablet or the overlay are no longer put back, and a broken settings file is replaced by the one before it.
- Auto clips: a bigger event, such as an ace after a kill, is saved even within the minimum gap.
- "Start fresh after saving" no longer loses up to 2 seconds after every save. The first 2 seconds or so may overlap instead.
- "Clip done!" no longer appears when a recording starts or a save fails, and leftover Korean words in the English version are translated.

## 1.12.1 (2026-12-25) — 창 크기 고침 · Window size fix
- Rewynd 창과 클립 편집 창이 최대화 · 최소화에서 돌아올 때마다 길어져 아래 버튼이 화면 밖으로 나가던 문제를 고쳤습니다.

---
- The Rewynd window and the clip editor no longer get taller each time they come back from maximised or minimised, which pushed the lower buttons off the screen.

## 1.12.0 (2026-12-25) — 되감아 고르기 · 사건 줄 · Rewind and pick, event line
- **되감아 고르기**: 저장하기 전에 버퍼를 한 줄로 펼쳐 보고 남길 곳만 고릅니다. 장면 그림과 소리 크기가 함께 보이고, 고른 곳을 바로 재생해 볼 수 있습니다. 화질 그대로 바로 저장하거나, 고른 화면부터 정확히 저장합니다.
- **버퍼 잡아 두기** (`Ctrl + Alt + F5`): 게임을 나가지 않고 지금 버퍼를 붙들어 둔 뒤, 나중에 홈에서 골라 저장합니다. 세 개까지 잡아 두고, Rewynd 를 끄면 사라집니다.
- **방금 것 다시** (`Ctrl + Alt + F6`): 마지막 몇 초를 게임 위에 작게 다시 보여 줍니다. 한 번 더 누르면 느리게, 또 누르면 닫힙니다. 소리 없이 나오고, 클릭은 게임으로 지나가며, 녹화에 찍히지 않습니다.
- **클립 메모와 색 표시**: 홈에서 미리 적어 두면 저장하는 클립마다 붙고, 클립 보관함에서 메모 · 색 · 이벤트로 찾습니다. 영상 파일은 바뀌지 않습니다.
- **사건 줄**: 클립 보관함에서 한 판의 저장 · 게임 이벤트 · 갑자기 큰 소리가 난 때를 한 줄로 봅니다. 누르면 그 장면이 든 클립이나 전체 녹화가 열리고, 아직 버퍼에 있으면 바로 골라 저장합니다. 시각과 이름만 이 PC 에 14일 동안 적으며, 저장 · 단축키에서 끌 수 있습니다.
- **이야기로 묶기**: 한 판의 클립을 순서대로 한 영상으로 만듭니다. 클립마다 짧은 제목을 띄우고 소리 크기를 비슷하게 맞춥니다.
- **두 시점**: 같은 판을 담은 친구의 영상을 소리로 맞춰 나란히, 위아래로, 또는 구석에 작게 놓습니다. 못 찾으면 직접 맞출 수 있습니다.
- **실험실**: **소리 신호**(기억해 둔 소리가 나면 사건 줄에 표시, 원하면 저장)와 **조용한 곳 빼기**(편집 창에서 조용한 구간을 찾아 빼 둠)를 넣었습니다. 둘 다 기본은 꺼짐입니다.
- 새 단축키 두 개는 저장 · 단축키에서 바꾸거나 끌 수 있습니다. 설정과 저장한 클립은 그대로입니다.

---
- **Rewind and pick**: lay the buffer out as a strip before saving and keep only the part you want. You see the scenes and the loudness, and can play the selection first. Save right away at full quality, or start exactly at the picked frame.
- **Hold the buffer** (`Ctrl + Alt + F5`): hold the current buffer without leaving the game and pick what to save later on the Home page. Up to three can be held, and they are gone when Rewynd closes.
- **Instant replay** (`Ctrl + Alt + F6`): shows the last few seconds again in a small window over your game. Press again for slow motion and once more to close. It is silent, clicks go through to the game, and it never shows up in recordings.
- **Notes and color labels**: write a note on the Home page and it is added to each clip you save. Search the clip library by note, color or event. Video files are not changed.
- **Event line**: see a session's saves, game events and sudden loud moments as one line in the clip library. Click to open the clip or full recording with that scene, or pick it from the buffer if it is still there. Only times and names are kept on this PC for 14 days. You can turn it off under Save · hotkeys.
- **Make a story**: turn a session's clips into one video in order, with short titles and evened-out loudness.
- **Two views**: line up a friend's video of the same match by its sound and place the two side by side, top and bottom, or small in the corner. If no match is found, you can line them up yourself.
- **Labs**: **Sound cue** marks the event line when a remembered sound plays, and can save a clip. **Cut quiet parts** finds quiet stretches in the editor and leaves them out. Both are off by default.
- The two new hotkeys can be changed or turned off under Save · hotkeys. Your settings and saved clips stay as they are.

## 1.11.0 (2026-12-25) — 새 이름 Rewynd · New name: Rewynd
- **이름이 Rewynd 로 바뀌었습니다** (옛 이름 ReNow). 설정과 기록은 그대로 이어집니다. 저장한 클립 · 저장 폴더 · 단축키 · 자동 시작도 그대로입니다.
- **새 아이콘 · 시작 화면 · 색**: 필름 되감기 모양의 새 아이콘과 시작 애니메이션을 만들고, 버튼과 강조 색을 아이콘에 맞췄습니다. 테마를 골라 쓰고 있었다면 그 테마는 그대로입니다.
- **업데이트한 뒤 다시 켜기**: 업데이트가 끝나면 Rewynd 를 다시 열지 설정에서 고를 수 있습니다.
- **명령줄**: `Rewynd.exe status`, `buffer on|off`, `record start|stop`, `clip save` 로 켜져 있는 Rewynd 를 조작합니다. `--json` 을 붙이면 다른 프로그램이 읽기 좋은 한 줄로 답합니다.
- '관리자 권한 · 서비스처럼' 시작을 쓰고 있었다면 Windows 의 시작 작업도 새 이름으로 스스로 옮깁니다.

---
- **ReNow is now called Rewynd.** Settings and history carry over, and so do your clips, save folder, hotkeys and start-up choice.
- **New icon, start animation and colour**: buttons and highlights now match the new film-rewind icon. If you picked another theme, it stays.
- **Reopen after updating**: choose in settings whether Rewynd opens again when an update is finished.
- **Command line**: `Rewynd.exe status`, `buffer on|off`, `record start|stop` and `clip save` control the running Rewynd. Add `--json` for a one-line answer that other programs can read.
- If you start it 'as administrator, like a service', the Windows start task moves to the new name by itself.

## 1.10.1 (2026-12-23) — 편집 창에서 내 목소리가 두 번 들리던 문제 · Fixed doubled voice in the editor
- **내 목소리가 두 번 들리던 문제를 고쳤습니다**: 편집 창에서 재생하면 내 마이크 소리가 0.07초쯤 늦게 한 번 더 겹쳐 들렸고, 마이크를 음소거해도 들렸습니다. 이제 소리마다 한 번만 나옵니다.
- **소리 믹서를 단순하게**: **2채널 녹화**로 저장한 영상에서만 **내 마이크 / 게임 · 시스템(디스코드 포함)** 둘로 나눠 조절합니다. 소리가 하나로 섞인 1채널 영상에서는 믹서가 꺼집니다.
- 디스코드 소리를 자동으로 떼어 내던 기능은 실제 통화에서 소리가 어색해져 없앴습니다. 저장한 영상에 편집용 소리를 숨겨 넣지도 않습니다.
- 오디오 설정의 '트랙 분리' 이름을 **2채널 녹화**로 바꿨습니다. 저장되는 파일의 트랙은 그대로입니다.

---
- **Fixed your voice playing twice**: in the editor your microphone was heard a second time about 0.07 seconds late, even when muted. Every sound now plays exactly once.
- **Simpler sound mixer**: videos saved with **2-channel recording** let you adjust **your microphone / game · system (Discord included)**. For 1-channel videos, where everything is already mixed, the mixer is off.
- Removed the automatic Discord separation, which made real calls sound odd. Saved videos no longer carry hidden audio for editing.
- 'Separate tracks' in Audio settings is now called **2-channel recording**. The tracks in saved files are the same.

## 1.10.0 (2026-12-23) — 배틀그라운드 킬 책갈피 · PUBG kill bookmarks
- **전체 녹화에 킬 책갈피**: 배틀그라운드를 녹화(`Ctrl + Alt + F11`)하면 내 킬 자리에 책갈피가 달립니다. 게임이 남기는 리플레이 기록의 시각만 읽으므로, 게임 설정에서 리플레이 저장이 켜져 있어야 합니다.
- 이 게임은 경기에서 나온 뒤에 기록을 쓰기 때문에 책갈피도 그때 달립니다. 녹화를 먼저 끝냈어도 경기가 끝나면 달리고 알려 줍니다. 일시정지한 시간은 빼고 맞춥니다.
- **편집 창에서 바로 이동**: 타임라인의 마름모를 누르거나 이전 킬 `,` · 다음 킬 `.` 로 킬 조금 앞으로 갑니다. 무기와 헤드샷도 보입니다. **[킬 장면만 남기기]** 를 누르면 킬 앞뒤만 이어 붙인 영상을 만들 수 있습니다.
- **클립 보관함**에 킬 책갈피 수가 보이고, [킬 책갈피] 목록에서 고르면 그 장면에서 편집 창이 열립니다.
- 기절시킨 장면까지 표시하거나 끄려면 저장 · 단축키 › 킬 책갈피 에서 바꿉니다. 영상 파일은 고치지 않고, 이름을 바꾸거나 옮겨도 책갈피가 따라갑니다. 다른 사람의 이름은 저장하지 않습니다.
- 책갈피는 이 버전부터 녹화한 영상에 달립니다. 실제 경기 기록의 킬 시각을 읽는 것과 녹화 위치에 맞추는 것은 확인했고, 경기를 하면서 녹화해 보는 것은 아직 못 했습니다.
- 1시간이 넘는 영상의 길이와 위치가 분 · 초만 보이던 문제를 고쳤습니다.

---
- **Kill bookmarks in full recordings**: record PUBG (`Ctrl + Alt + F11`) and your kills are bookmarked. ReNow only reads the times in the replay files the game leaves behind, so replay saving must be on in the game settings.
- The game writes those files after you leave the match, so that is when the bookmarks appear. If you stopped recording earlier, they are added when the match ends and ReNow tells you. Paused time is left out.
- **Jump to them in the editor**: click a diamond on the timeline, or press `,` for the previous kill and `.` for the next one, to go to just before the kill. The weapon and headshots are shown. **[Keep only the kills]** makes one video from the scenes around your kills.
- The **clip library** shows how many kills are bookmarked, and picking one from the [Kill bookmarks] list opens the editor at that scene.
- To mark knockdowns too, or to turn bookmarks off, use Save · hotkeys › Kill bookmarks. The video file is not changed, and bookmarks stay with it when you rename or move it. Other players' names are not stored.
- Bookmarks work for videos recorded with this version or later. Reading kill times from real match files and matching them to a recording were checked; recording during a live match has not been tried yet.
- Fixed the length and position of videos over an hour showing only minutes and seconds.

## 1.9.0 (2026-12-23) — 자동 클립 확장 · More auto clips
- **더 많은 게임에서 자동 클립**: 레이싱 · 리듬 · 슈팅 · RPG · 카드 게임 등 50개 넘는 게임을 새로 넣었습니다. 모두 **시험 단계**이고 기본으로 꺼져 있습니다. 공개된 문서와 표본으로 만들었고, 실제 게임에서 저장되는지는 아직 확인하지 못했습니다. 켜서 써 보고 안 되면 알려 주세요.
- **게임 목록**: 자동 클립 페이지에서 게임을 찾아 하나씩 켜고 끌 수 있습니다. [설정]을 누르면 저장할 이벤트와 할 일이 나오고, [연결 확인]으로 바로 확인합니다.
- **국내 리듬 게임**: EZ2ON REBOOT : R 은 신기록 · 곡 끝을, DJMAX RESPECT V 는 Overmax 를 함께 켜면 퍼펙트 · 맥스 콤보 · 신기록 · 목표 정확도를 압니다. 곡 처음부터 결과창까지 저장하고, 리플레이 길이가 짧으면 얼마나 늘려야 하는지 알려 줍니다.
- **이미 되던 게임도 더 많이**: 리그 오브 레전드 어시스트 · 오브젝트 스틸 · 공허 유충 · 승리, CS2 헤드샷 · 더블킬 · 어시스트 · 라운드 승리, Dota 2 데스 · 어시스트 · 이지스 획득 · 승리, 로켓 리그 장거리 · 바이시클 · 백워드 · 터틀 · 후프 · 풀샷 · 연장 골 등
- CS2 와 Dota 2 도 저장할 이벤트를 고를 수 있습니다. 전에는 CS2 의 데스 저장이 리그 오브 레전드 설정을 따라갔습니다. 쓰던 선택은 그대로 옮겨집니다.
- Dota 2 의 더블킬 ~ 램페이지는 이제 짧은 시간 안에 이어진 킬만 셉니다. 이지스 획득을 쓰려면 [게임에 설정 파일 설치]를 다시 누르세요.
- 로켓 리그에서 골 장면 다시 보기 때문에 같은 골이 한 번 더 저장될 수 있던 문제를 고쳤습니다. F1 22 이하에서는 추월을 순위 변화로 알아냅니다.
- **모드 · 스크립트에서 클립 요청**: 이 PC 안의 프로그램이 이벤트를 보내면 클립으로 저장합니다. 쓰는 법은 README 에 있습니다.
- 게임이 꺼져 있을 때는 프로그램 목록만 가끔 보고, 게임을 켜야 연결합니다.
- 자동 클립의 이벤트 이름표가 클립 보관함에서도 모두 보입니다.

---
- **Auto clips in many more games**: over 50 racing, rhythm, shooter, RPG, card and other games were added. All of them are **experimental** and off by default. They were built from public documents and samples, and saving a clip in the real games has not been confirmed yet. Turn one on, try it, and tell us if it does not work.
- **A list of games**: find a game on the Auto clips page and turn it on or off. [Settings] shows which events to save and what to do, and [Check connection] checks it right away.
- **Korean rhythm games**: EZ2ON REBOOT : R knows new records and finished songs. DJMAX RESPECT V, together with Overmax, knows perfect play, max combo, new records and a target accuracy. Clips run from the start of the song to the result screen, and ReNow tells you how much longer the replay length needs to be.
- **More from the games that already worked**: assists, objective steals, void grubs and wins in League of Legends; headshots, double kills, assists and round wins in CS2; deaths, assists, the Aegis and wins in Dota 2; long, bicycle, backwards, turtle, hoops, pool shot and overtime goals in Rocket League, and more
- You can now pick the events for CS2 and Dota 2. Saving deaths in CS2 used to follow the League of Legends setting. Your current choice is carried over.
- Double kill to Rampage in Dota 2 now only count kills made shortly after each other. To use the Aegis event, press [Install config file into the game] again.
- Fixed the same Rocket League goal possibly being saved again during its replay. In F1 22 and earlier, overtakes are found from position changes.
- **Clips from mods and scripts**: a program on this PC can send an event and ReNow saves a clip. See the README for how to use it.
- With no game running, ReNow only looks at the list of programs now and then, and connects when a game starts.
- All auto clip event labels now show in the clip library too.

## 1.8.0 (2026-12-22) — 편집 창 소리 믹서 · Sound mixer in the editor
- **편집 창에 소리 믹서**: 저장한 영상을 '빠른 공유 · 편집' 으로 열면 오른쪽에서 **내 마이크 · 게임 · 디스코드** 소리를 따로 0~200% 로 조절하거나 끌 수 있습니다. 재생하면서 움직이면 바로 들리고, 원본은 그대로 두고 만드는 영상에만 적용됩니다.
- **소리를 따로 담아 둡니다**: 앞으로 저장하는 영상에는 편집용 소리가 파일 안에 숨겨져 들어갑니다. 일반 재생기에서는 지금처럼 하나로 들립니다. 디스코드 소리는 게임 소리에서 자동으로 떼어 냅니다. 오디오 › 오디오 트랙 · 품질 에서 끄거나 따로 담을 앱을 바꿀 수 있습니다.
- **전에 저장한 영상**: '트랙 분리' 를 켜고 저장한 영상은 마이크와 게임 소리를 따로 조절할 수 있습니다. 소리가 하나로 섞인 영상은 전체 크기만 바꿀 수 있습니다.
- 클립을 잘라 낸 사본에도 편집용 소리가 따라갑니다.

---
- **Sound mixer in the editor**: open a saved video in Quick share · Edit and set **your microphone, the game and Discord** separately from 0 to 200%, or mute them. Move a slider while playing to hear it right away. Only the video you create changes, never the original.
- **Sounds are kept apart for you**: new videos carry separate audio for editing, tucked inside the file. Normal players still play one mix as before. Discord is separated from the game sound automatically. Turn this off or pick another app in Audio › Audio tracks · quality.
- **Videos you saved before**: if 'separate tracks' was on, you can adjust the microphone and the game separately. Videos with a single mixed sound only have an overall volume.
- Trimmed copies of a clip keep the separate audio too.

## 1.7.0 (2026-12-22) — 부팅 애니메이션 · Startup animation
- **앱을 켤 때 짧은 부팅 애니메이션**: 다시 재생 화살표가 그려지고 녹화 점이 켜지며 되감깁니다. 이어서 로고 자리에서 원이 열리며 바로 앱 화면이 나옵니다 (약 1.5초)
- **끄기**: 테마 › 시작 화면 의 부팅 애니메이션 항목. 클릭하거나 키를 누르면 그때만 건너뜁니다. Windows 의 애니메이션 효과를 꺼 두었으면 나오지 않습니다

---
- **A short startup animation**: the replay arrow is drawn, the record dot lights up and it rewinds, then a circle opens from the logo onto the app (about 1.5 s)
- **Turn it off** with the startup animation switch in Theme › Startup. Click or press a key to skip it once. It does not play when animation effects are off in Windows

## 1.6.0 — 2026-12-22
- **홈에 녹화 단추 세 개**: **녹화 시작 · 일시정지 · 녹화 종료** 가 나란히 있습니다. 일시정지를 누르면 **이어서 녹화** 로 바뀝니다. 트레이 메뉴도 같은 세 가지입니다. 단축키 · 로컬 API · DeckNow 단추는 그대로 쓸 수 있습니다.
- **녹화 시간이 실제 파일 길이와 같습니다**: 전에는 이어서 녹화를 누른 뒤 첫 화면을 기다리는 시간(최대 2초)도 녹화된 것처럼 세었습니다. 이제 기다리는 동안에는 '곧 이어서 녹화합니다' 라고 보이고, 멈춘 시간은 세지 않습니다.
- **녹화 중에 앱이 꺼져도 파일을 살립니다**: 강제 종료 단추를 눌러도 녹화하던 것을 파일로 만들고 끕니다. 정전 등으로 갑자기 꺼지면 다음에 켤 때 영상 하나로 이어서 저장 폴더에 둡니다 (마지막 2초쯤은 빠질 수 있음).
- **앱 안에서 끝나는 업데이트**: 업데이트 창에서 **받아서 설치** 를 누르면 받기 · 설치 · 다시 열기까지 알아서 합니다. 브라우저를 열지 않고, 창에는 ReNow 의 변경 내역만 나옵니다. 포터블 판도 같은 폴더에서 바로 바뀌고 설정은 그대로입니다.
- 녹화 중에는 업데이트를 설치하지 않습니다. 설치하지 못하면 이유를 알려 주고 쓰던 버전을 다시 엽니다.
- 버퍼를 끈 채 시작한 녹화 중에 '버퍼 일시정지' 를 누르면 버퍼가 다시 켜지던 문제를 고쳤습니다.

---

- **Three recording buttons on Home**: **Start recording · Pause · Stop recording**, side by side. Pause turns into **Resume recording**. The tray menu has the same three. Hotkeys, the local API and DeckNow buttons work as before.
- **The recording time now matches the file length**: it used to count the wait for the first frame after resuming (up to 2 seconds) as recorded. While waiting it now says "Resuming in a moment", and paused time is never counted.
- **Recordings survive the app closing**: Force quit now finishes the recording into a file first. After a sudden shutdown, the next start joins what was recorded into one video in your save folder (the last 2 seconds or so may be missing).
- **Updates finish inside the app**: press **Download and install** in the update window and ReNow downloads, installs and reopens by itself. No browser, and the window shows only ReNow's own changes. The portable version is updated in place and keeps its settings.
- Updates are never installed while recording. If an install fails, ReNow tells you why and reopens the version you had.
- Fixed 'Pause buffer' turning the buffer back on during a recording that was started with the buffer off.

## 1.5.3 — 2026-12-22
- **포터블 판이 설정 · 기록을 자기 폴더에 저장합니다**: `portable.txt` 가 있으면 `ReNow.exe` 옆 `data` 폴더를 씁니다. 전에는 안내와 달리 `%APPDATA%\ReNow` 에 저장했습니다. 쓰던 설정은 처음 켤 때 한 번 복사해 옵니다. 폴더에 쓸 수 없으면 예전 자리를 씁니다.
- 포터블 판의 업데이트 창은 설치 프로그램 대신 Portable zip 을 받아 덮어쓰도록 안내합니다.
- 자동으로 받은 FFmpeg 와 DeckNow 연결 파일(`api.json`)은 DeckNow 와 같이 쓰므로 지금처럼 사용자 폴더에 둡니다.

---

- **The portable version now keeps its settings and logs in its own folder**: with `portable.txt` present, ReNow uses the `data` folder next to `ReNow.exe`. Before, it saved to `%APPDATA%\ReNow` despite what the file said. Your existing settings are copied over once on first start. If the folder is not writable, the old location is used.
- In the portable version, the update window now points you to the Portable zip to extract over the folder, instead of the installer.
- The automatically downloaded FFmpeg and the DeckNow connection file (`api.json`) stay in your user folder, because DeckNow uses them too.

## 1.5.2 — 2026-12-22
- **녹화 색이 조금 다르게 보이던 문제를 고쳤습니다**: AMD H.264 로 녹화하거나 리플레이를 저장하면 파일에 색 공간 표시(BT.709 · 제한 범위)가 빠질 때가 있어, 플레이어에 따라 빨강 · 초록이 다르게 나왔습니다. 이제 항상 들어갑니다. 다시 인코딩하지 않으며 CPU 사용량은 그대로입니다. 이미 저장된 파일은 바뀌지 않습니다.

---

- **Fixed slightly wrong colors in recordings**: files recorded or saved with AMD H.264 sometimes lacked the color space tag (BT.709, limited range), so reds and greens looked different in some players. The tag is now always written, with no re-encoding and no extra CPU use. Files you already saved are not changed.

## 1.5.1 — 2026-12-22
- **창 깜빡임을 없앴습니다**: 페이지를 바꿀 때 덜 그린 모습이 보이지 않습니다. 테마 · 배율이 바뀌어 창을 다시 만들 때도 새 창을 다 그린 뒤 바꿔 끼워 창이 사라졌다 나타나지 않습니다.
- 쓰고 있지 않던 ReNow 창은 다시 만들어져도 앞으로 나오거나 포커스를 가져가지 않습니다 (게임 중 방해 금지). 최소화해 둔 창은 다시 펼 때 바뀝니다.
- 화면 모드가 바뀌며 모니터 배율이 잠깐 왔다 갔다 할 때 창을 여러 번 다시 만들지 않습니다.
- 관리자 권한으로 켠 ReNow 의 트레이 아이콘이 탐색기가 다시 시작된 뒤 사라지던 문제를 고쳤습니다. 끝낼 때 유령 아이콘도 남기지 않습니다.

---

- **No more window flicker**: half-drawn pages no longer show when you switch pages, and when a theme or scale change rebuilds the window, the new one is fully drawn before it replaces the old one, so the window never disappears.
- A ReNow window you are not using no longer comes to the front or takes focus when it is rebuilt (no interruptions while gaming). A minimized window is updated when you restore it.
- The window is no longer rebuilt several times when the monitor scale briefly changes back and forth during a display mode change.
- Fixed the tray icon disappearing after Explorer restarts when ReNow runs as administrator, and no ghost icon is left behind on exit.

## 1.5.0 — 2026-12-22
- **녹화 레이아웃 편집** (새로, 기본 꺼짐): 게임 · 모니터 화면과 카메라 · 캡처보드를 한 영상 안에 원하는 대로 배치해 녹화합니다. **창 › 캡처 대상 › 녹화 레이아웃** 또는 홈의 **레이아웃 편집**.
  - 결과와 같은 비율의 캔버스에 실제 화면과 카메라가 실시간으로 보입니다. 끌어서 옮기기 · 손잡이 8개로 크기 조절 · 숫자로 입력 · 방향키로 조금씩.
  - 결과 비율: 녹화하는 화면과 같게 · 16:9 · 9:16 (쇼츠) · 1:1 · 4:5 · 3:4 · 4:3 · 21:9 · 직접 입력, 가로 ↔ 세로 바꾸기, 크기 자동 ~ 4K.
  - 소스마다 원본 비율 유지 · 자유 조절 (넘치는 곳 자르기 / 늘려서 채우기). Shift 를 누르면 비율 고정.
  - 가장자리 · 가운데 맞춤선 (Alt 로 잠깐 끄기), 맨 앞으로 / 맨 뒤로, 화면에 맞추기 / 채우기, 되돌리기 · 다시 하기 · 초기화.
  - 바로 쓰는 배치 5가지, 내 배치는 이름을 붙여 저장 · 불러오기.
  - 카메라 소리도 골라 섞을 수 있고, 카메라가 빠져도 녹화는 이어집니다 (다시 꽂으면 자동으로 나타남).
- 리플레이 저장 · 녹화 · 스크린샷 모두 편집한 배치 그대로 나옵니다. 레이아웃을 끄면 녹화 방식은 1.4.0 과 똑같습니다. 켜면 화면을 합치느라 CPU 를 조금 더 씁니다.

---

- **Recording layout editor** (new, off by default): place your game or monitor and a camera or capture card together in one video, the way you want. **Window › Capture target › Recording layout**, or **Edit layout** on Home.
  - The canvas has the same shape as the result and shows the live screen and camera. Drag to move, resize with 8 handles, type exact numbers, or nudge with the arrow keys.
  - Output ratio: same as the screen · 16:9 · 9:16 (Shorts) · 1:1 · 4:5 · 3:4 · 4:3 · 21:9 · custom, swap width and height, size from auto to 4K.
  - Each source can keep its ratio or be sized freely (crop to fill / stretch). Hold Shift to lock the ratio.
  - Snap lines at edges and center (hold Alt to turn off), bring to front / send to back, fit / fill, undo · redo · reset.
  - Five quick layouts, and you can save and load your own by name.
  - The camera's sound can be mixed in too, and recording continues if the camera is unplugged (it comes back when reconnected).
- Replays, recordings and screenshots all come out exactly as laid out. With the layout off, recording works exactly as in 1.4.0. With it on, combining the pictures uses a little more CPU.

## 1.4.0 — 2026-12-18
- **처음 설정 (첫 실행 마법사) 새로 구성**: 8단계 — ① 모양 (언어 · 테마 다크 / 라이트 / 자동 · 창 크기) ② 시작 방식 (Windows 시작 시 · 시작할 때 · 버퍼 자동 시작 · 업데이트 확인) ③ 저장 폴더 · 저장 공간 관리 · FFmpeg ④ 캡처 대상 · 화질 · 시스템 소리 · 마이크 · 푸시 투 토크 ⑤ 저장 · 스크린샷 단축키 · 리플레이 길이 · 녹화 방식 ⑥ 저장 알림 · ReNow 오버레이 · DeckNow 연동 ⑦ 실험실 (🧪 기능 켜기, 시스템 튜닝은 원래의 경고 창을 그대로 거침) ⑧ 요약 · 시작하기.
- 단계마다 **건너뛰기** (그 단계는 지금 값 그대로) · **모두 건너뛰기**. 아무것도 고르지 않으면 동작은 지금 기본값 그대로입니다 (사용자 지정 화질도 고를 때만 바뀜).
- 처음 켤 때만 뜨고 업데이트 뒤에는 뜨지 않습니다. 중간에 X 로 닫아도 '본 것' 으로 쳐서 다시 묻지 않고 기본값으로 버퍼를 켭니다.
- **창 › 일반 › 처음 설정 다시** · 트레이 › 처음 설정… 으로 언제든 다시 열 수 있습니다.
- 키보드로 조작: Enter = 다음 · Alt + ← / → = 이전 / 다음 · Tab 으로 단추 · 스위치 · 선택 칸 이동, Space 로 켜고 끄기, ← → 로 고르기.
- 단축키 검사: 저장 · 스크린샷 단축키가 서로 같거나 다른 ReNow 단축키와 겹치면 알려 줍니다.

---

- **First-run setup (wizard) rebuilt**: 8 steps — ① Look (language · theme Dark / Light / Auto · window size) ② Startup (start with Windows · on start · auto-start buffer · update check) ③ Save folder · storage management · FFmpeg ④ Capture target · quality · system sound · mic · push to talk ⑤ Save · screenshot hotkeys · replay length · replay mode ⑥ Save notice · ReNow overlay · DeckNow link ⑦ Labs (turn on 🧪 features; system tuning still goes through its original warning) ⑧ Summary · Get started.
- Every step can be **skipped** (that step keeps its current values), or **Skip all**. Choosing nothing leaves ReNow behaving exactly as with its defaults (a custom quality only changes if you pick one).
- It appears only on the very first start, not after updates. Closing it midway with X counts as seen: it won't ask again and the buffer starts with the defaults.
- Reopen anytime from **window › General › Run first-run setup again** or tray › First-run setup….
- Keyboard: Enter = Next · Alt + ← / → = Previous / Next · Tab moves between buttons, switches and choices, Space toggles, ← → picks.
- Hotkey check: warns when the save and screenshot hotkeys are the same or clash with another ReNow hotkey.

## 1.3.1 — 2026-12-18
- 업데이트 확인이 사이트의 releases.json 을 먼저 읽어 GitHub 요청 한도(403)에 덜 걸립니다.

---

- Update checks read the site's releases.json first, so they hit GitHub's rate limit (403) less often.

## 1.3.0 — 2026-12-18
- **실험실 › 시스템 튜닝** (새로, 모두 기본 꺼짐): Windows 값을 바꿔 녹화에 이득을 주는 실험 기능 3가지. 켤 때 무엇을 바꾸는지(키 · 값 이름 · 지금 값 → 새 값) · 생길 수 있는 문제 · 되돌리는 법을 보여 주는 경고 창에서 '이해했고 켭니다' 를 눌러야 켜지고, 관리자 권한이 필요한 것은 문구 '시스템 변경' 을 직접 입력해야 합니다. 바꾸기 전 원래 값(있었는지 · 형식 · 내용)을 `labs.restore` 에 먼저 저장하고, 끄면 정확히 그 값으로 되돌립니다 (없던 값은 지움).
  - 🧪 **FFmpeg 를 고성능 GPU 로**: `HKCU\Software\Microsoft\DirectX\UserGpuPreferences` 에 FFmpeg 경로 = `GpuPreference=2;` (Windows 설정 › 그래픽과 같은 값, 다른 그래픽 설정은 그대로). GPU 가 둘인 노트북에서 캡처 · 인코딩을 고성능 GPU 에서. 관리자 권한 필요 없음.
  - 🧪 **백그라운드에서도 1ms 타이머 (Windows 11)**: `HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\kernel` › `GlobalTimerResolutionRequests` = 1. 창이 안 보이는 ReNow · FFmpeg 의 1ms 타이머 요청도 받아 줌. 관리자 · 다시 시작 필요.
  - 🧪 **녹음 · 게임 소리 스레드 우선 (MMCSS)**: `HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile` › `SystemResponsiveness` 20 → 10. 관리자 · 다시 시작 필요.
- **실험실 › 모두 되돌리기**: 시스템 튜닝이 바꾼 값을 한 번에 원래대로 (UAC 는 한 번). 설치 프로그램으로 ReNow 를 지울 때도 자동으로 되돌립니다 (`ReNow.exe --labs-restore`).
- 관리자 권한은 HKLM 값을 바꿀 때만 그때 한 번 묻고, 관리자 도우미는 위 두 값 말고는 바꾸지 않습니다.

---

- **Labs › System tuning** (new, all off by default): three experiments that change Windows values to help recording. Turning one on shows a warning with exactly what changes (key, value name, current → new), possible problems and how to undo it, and needs 'I understand, turn it on'; the admin-level ones also need the phrase typed in. The original value (whether it existed, its type and data) is saved to `labs.restore` first and restored exactly when turned off (values that did not exist are deleted).
  - 🧪 **Run FFmpeg on the high-performance GPU**: `HKCU\Software\Microsoft\DirectX\UserGpuPreferences`, FFmpeg path = `GpuPreference=2;` (same as Windows Settings › Graphics; other graphics options in the value are kept). Capture and encoding run on the dGPU on dual-GPU laptops. No admin needed.
  - 🧪 **1 ms timer in the background too (Windows 11)**: `HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\kernel` › `GlobalTimerResolutionRequests` = 1, so the 1 ms timer requests of windowless ReNow / FFmpeg are honored. Admin + restart.
  - 🧪 **Prioritize recording and game audio threads (MMCSS)**: `HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile` › `SystemResponsiveness` 20 → 10. Admin + restart.
- **Labs › Undo all**: puts every value changed by system tuning back at once (one UAC prompt). Uninstalling ReNow with the installer also restores them (`ReNow.exe --labs-restore`).
- Admin rights are requested only when an HKLM value is changed, and the admin helper refuses anything except those two values.

## 1.2.0 — 2026-12-18
- **스크린샷** (기본 단축키 `Ctrl + Alt + F7`, 트레이 메뉴, 로컬 API `POST /api/screenshot`): 지금 녹화되는 화면(리플레이 버퍼의 마지막 장면)을 저장 폴더에 PNG 또는 JPG 로 저장합니다. 버퍼가 꺼져 있으면 앞에 있는 창의 모니터를 찍습니다. 저장 · 단축키에서 키와 형식을 바꿉니다.
- **저장 지연**: 단축키로 저장할 때 누른 뒤 N초(0~30)를 더 담고 저장합니다. 리플레이 길이는 그대로 앞쪽을 지키고, 뒤에 N초가 더 붙습니다 (기본 0 = 바로 저장).
- **저장 공간 관리** (기본 꺼짐): 최대 용량(GB) · 보관 기간(일)을 넘으면 오래된 클립부터 휴지통으로 옮깁니다. ReNow 가 저장한 파일만 대상이고, 녹화 파일은 남겨 둘 수 있습니다. 처음 켤 때 옮겨질 개수를 보여 주고 한 번 더 확인합니다. 저장한 드라이브의 여유 공간이 5GB 보다 적으면 알려 줍니다.
- **마이크 푸시 투 토크 / 푸시 투 뮤트**: 오디오 › 마이크에서 키를 누르는 동안만 녹음하거나 음소거합니다. 키를 뗀 뒤 잠깐(기본 0.25초) 더 녹음해 말끝이 잘리지 않습니다. 버퍼를 다시 시작하지 않습니다.
- **실험실** (새 페이지, 모두 기본 꺼짐): 🧪 큰 소리 자동 클립 · 🧪 자리 비움 시 버퍼 멈춤 · 🧪 슬로 모션 사본(0.5배속 `…_슬로.mp4`) · 🧪 저장하면 클립보드에 넣기. 실험 기능은 불안정하거나 바뀌거나 빠질 수 있습니다.

---

- **Screenshot** (default hotkey `Ctrl + Alt + F7`, tray menu, local API `POST /api/screenshot`): saves what is being recorded right now (the last frame of the replay buffer) as PNG or JPG in the save folder. If the buffer is off, it captures the monitor of the window in front.
- **Save delay**: when saving with a hotkey, keeps recording N more seconds (0–30) before saving, so the clip also covers what happens right after the key press (default 0 = save at once).
- **Storage management** (off by default): when the max size (GB) or keep-for days is exceeded, the oldest clips are moved to the Recycle Bin. Only files saved by ReNow are touched, and recordings can be kept. Turning it on shows how many files would move and asks once more. Warns when the save drive has less than 5 GB free.
- **Mic push to talk / push to mute**: in Audio › Microphone, record the mic only while a key is held (or mute while held), with a short release delay so words are not cut off. The buffer is not restarted.
- **Labs** (new page, everything off by default): 🧪 loud-moment auto clips · 🧪 pause buffer when away · 🧪 slow-motion copies (0.5× `…_슬로.mp4`) · 🧪 copy to clipboard on save. Experimental features may be unstable, change or be removed.

## 1.1.9 — 2026-12-17
- 고침: 오버레이를 열 때 흰 화면이 잠깐 보였다가 내용이 나타나던 문제 (오버레이와 뒤 화면을 다 그린 뒤 한 번에 보여 줌)

## 1.1.8 — 2026-12-16
- **녹화 (시작 · 일시정지 · 정지)**: 리플레이와 별개로 처음부터 끝까지 녹화합니다. 기본 단축키 `Ctrl + Alt + F11` 시작/정지, `Ctrl + Alt + F12` 일시정지/다시 시작 (저장 · 단축키에서 변경). 홈 화면 버튼과 트레이 메뉴에도 있습니다.
  - 리플레이 버퍼가 받는 영상(이미 인코딩된 것)을 그대로 파일로 써서 인코더를 하나 더 돌리지 않습니다. 버퍼가 꺼져 있으면 녹화하는 동안만 켭니다.
  - 일시정지한 동안은 쓰지 않고, 정지하면 조각을 이어 저장 폴더에 `…_녹화.mp4` 로 만듭니다 (빈 구간 없이 이어짐). 다시 시작하면 다음 키프레임부터 이어서, 멈춘 동안의 화면은 들어가지 않습니다.
  - 녹화 중에 ReNow 를 끄면 그때까지를 파일로 만들고, 비정상 종료로 남은 조각은 다음 실행 때 저장 폴더에 `ReNow_녹화_복구_…` 로 살려 둡니다.
  - 로컬 API `POST /api/record?action=start|stop|toggle|pause|resume|pausetoggle` (DeckNow 버튼용).
- 고침: 창을 열거나 페이지를 바꿀 때 잠깐 검은 화면 · 반쯤 그린 회색 칸으로 깨져 보이던 문제 (다 그린 뒤 한 번에 보이도록)

## 1.1.7 — 2026-12-15
- 고침: 숫자 칸에 직접 입력한 값이 Enter 없이 바로 다른 버튼을 누르면 적용되지 않던 문제 (입력하는 대로 바로 반영)

## 1.1.6 (2026-12-14)

- **빠른 편집 · 보내기에 '디스코드 (니트로)'**: 니트로 업로드 한도(500MB)에 맞추고 원본 해상도를 그대로 둡니다. 기존 '디스코드'는 무료 한도(기본 10MB)용입니다.
- **'전송 후 삭제' 체크**: 보낼 곳 아래에서 켜면, 만든 파일을 1분 뒤 휴지통으로 옮깁니다 (원본 클립은 그대로). 디스코드 등이 아직 파일을 쓰고 있으면 끝날 때까지 기다렸다가 옮기고, 그 전에 ReNow 를 끄면 끌 때 옮깁니다. 선택은 기억합니다.

## 1.1.5 (2026-12-11)

- **빠른 편집 · 보내기 미리 보기에서 소리가 울리던(겹쳐 들리던) 문제**: 미리 보기에 쓰는 Windows Media Player 가 영상 안의 오디오 트랙을 전부 한꺼번에 재생해서, 멀티 트랙 클립(전체 믹스 · 시스템 소리 · 마이크)이면 게임 소리와 목소리가 두세 번 겹쳐 들렸습니다. 트랙이 여러 개면 미리 보기는 전체 믹스 트랙만 남긴 임시 사본(다시 압축하지 않음, 창을 닫으면 지움)을 재생합니다. 만든 파일(내보내기)은 원래도 전체 믹스 트랙만 써서 영향이 없었습니다.

## 1.1.4 (2026-12-11)

- **마이크가 가끔 녹음되지 않던 문제**: 마이크를 'Windows 기본'으로 두면 기본 녹음 장치를 그대로 썼는데, VB-CABLE(DeckNow 가상 마이크)을 설치하면 Windows 가 그것을 기본 녹음 장치로 잡는 경우가 많습니다. DeckNow 의 마이크 모드가 꺼져 있으면 이 장치는 소리가 없어 영상에 마이크만 빠졌습니다. 이제 DeckNow 마이크 모드가 꺼져 있으면 실제 마이크(통신용 기본 → 첫 번째 마이크)를 씁니다. DeckNow 마이크 모드를 켜 두면 지금처럼 DeckNow 마이크(사운드보드 · 음성 변조 포함)를 녹음합니다.
- **홈 화면의 큰 빈 칸**: 최근 클립 카드가 클립 6개를 한 줄에 하나씩 놓은 높이로 잡혀 아래가 비던 것 — 카드 폭에 맞춰 줄 수를 계산합니다.

## 1.1.3 (2026-12-11)

- '최소화로 실행'을 골라도 Windows 시작 때 창이 뜨던 문제를 고쳤습니다. 다른 프로그램(LauncherNow 의 '로그인하면 자동 실행' 등)이 `--tray` 없이 등록한 시작 항목을 ReNow 가 켜질 때 바로잡습니다 (다음 Windows 시작부터 적용).
- 설정의 'Windows 시작 시' 표시가 실제 등록과 다르면 (예: '서비스처럼'인데 작업 스케줄러 작업이 없음) 실제 등록을 보여 줍니다.
- 창 제목 줄 · 작업 표시줄 아이콘을 통합 아이콘으로 바꿨습니다 (예전 동그라미 그림 제거).
- 일반 › 정보에 버그 리포트(개인정보를 가린 로그 ZIP + 요약이 채워진 메일) · 이메일 · X · 후원 버튼을 넣었습니다.

## 1.1.2 (2026-12-09)

- 시스템 트레이에 현재 ReNow 앱 아이콘을 표시합니다. 녹화·대기·오류 상태는 트레이의 마우스 오버 설명에서 확인할 수 있습니다.

## 1.1.1 (2026-12-09)

### 바뀐 점
- 캡처보드 · 웹캠 장치 목록: 한 번 찾은 목록과 고른 장치를 설정을 열자마자 보여 주고, 찾는 동안 '새로 고침'을 막아 두 번 돌지 않게 함.

## 1.1.0 (2026-12-09)

### 새 기능
- **캡처보드 · 웹캠 리플레이**: 캡처 대상에 '캡처보드 · 웹캠' 추가. 장치 · 해상도 · 프레임을 고르고, 캡처보드 소리(녹음 장치)를 게임 소리 트랙에 섞음.
- **녹화 화면 미리 보기** (기본 꺼짐): 지금 녹화되는 화면을 홈에서 작게(초당 5장) 보여 줌. 같은 캡처를 나눠 써서 부담이 거의 없음.
- **소리 싱크 보정**: 오디오 설정에서 소리를 앞당기거나 늦추기 (−200 ~ +300 ms).

### 고친 점
- 저장한 영상이 끊겨 보이던 문제: 소리를 켜면 프레임이 절반 가까이 빠지던 것을 고침 (같은 PC 에서 약 23fps → 45fps, 매 프레임 고르게).
- 소리가 영상보다 밀려 들리던 문제: 소리를 영상 시각에 맞춰 놓는 방식을 고쳐 차이가 늘 일정하게 유지됨.
- 녹화하던 창을 닫았다 다시 열면 검은 화면으로 계속 녹화하던 문제: 창이 닫히면 다시 찾아 연결.

## 1.0.2 (2026-12-09)

### 새 기능
- **리듬 게임 프리셋 2개**: '리듬 게임' (원본 해상도 · 120fps · 높은 비트레이트 — 사운드 볼텍스 · 츄니즘 같은 120Hz 오락실 · 홈케이드 기체, 세로 화면 그대로), '리듬 게임 (업로드)' (원본 · 60fps · 높은 비트레이트).
- 게임 자동 감지에 리듬 게임 추가: 홈케이드 로더(spice2x · segatools 계열) 와 DJMAX RESPECT V · Muse Dash · Beat Saber · Etterna · Quaver · Rhythm Doctor.

### 바뀐 점
- 기본 프리셋 버튼이 많아지면 다음 줄로 넘어감 (잘리지 않게).

## 1.0.1 (2026-12-09)

### 새 기능
- **ReNow 오버레이** (기본 꺼짐): 단축키(기본 Ctrl+Alt+O)로 게임 위에 여는 작은 패널. 녹화 상태 · 저장 버튼(리플레이 · 짧게 · 버퍼 켜기/끄기) · 최근 클립 3개(열기 · 폴더) · 녹음 믹서(음량 · 음소거, 바로 적용) · 빠른 설정, 맨 아래 **ReNow 종료 · ReNow 다시 시작 · 프로그램 열기** (종료 · 다시 시작은 한 번 더 눌러야 실행).
  - 오버레이 · 알림 › ReNow 오버레이 에서 켜고, 단축키 · 보일 칸 · 오버레이에서 바꿀 수 있는 설정(리플레이 길이 · 녹화 프리셋 · 녹화 방식 · 자동 클립 · 저장 알림 모양 · 녹화 표시 · 시스템 소리/마이크 녹음)을 고릅니다. '지금 열어 보기' 로 적용 전에 확인.
  - 열려 있는 동안 뒤 화면: **블러 · 어둡게 · 완전 까맣게 · 그대로**. 뒤 화면을 누르거나 Esc · 단축키 한 번 더 · 다른 창으로 옮기면 닫히고 게임으로 포커스가 돌아갑니다.
- **저장 알림 위치 9곳**: 왼쪽 위 · 위 가운데 · 오른쪽 위 · 왼쪽/오른쪽 가운데 · 화면 가운데 · 아래 왼쪽/가운데/오른쪽 (화면 그림에서 고르기). 게임이 떠 있는 모니터에 표시.
- **저장 알림 모양**: 지금 같은 알림 카드 · '클립 완료!' 한 줄 · 아이콘만 · 표시 안 함.

### 바뀐 점
- 저장 알림 · REPLAY 표시 · 오버레이가 **녹화에 찍히지 않습니다** (Windows 10 2004 이상). 연달아 저장할 때 앞 알림이 다음 클립에 남지 않습니다.
- 저장 알림이 화면 배율(125 · 150%)에 맞춰 커집니다.

## 1.0.0 (2026-12-09) — 첫 공개 릴리스

> 예전에 1.0.0 ~ 1.0.2 으로 나왔던 내용을 모두 합쳐 **1.0.0 으로 다시 시작**합니다. 예전 번호를 쓰고 있었다면 앱 안의 업데이트 확인이 1.0.0 을 새 버전으로 보지 않으니, 이 릴리스의 설치 파일로 한 번 덮어 설치하세요. 설정 · 페어링은 그대로 남습니다.

### 녹화
- **녹화 모드 간단 / 세부 / 전문가**: 모드에 맞는 옵션만 표시.
  - 간단: 비트레이트 프리셋 + 프레임 + 출력 해상도
  - 세부: + 코덱(H.264/HEVC/AV1) · 인코더 · 비트레이트 방식(CBR/VBR/CQP) · 속도/품질 · 사용자 지정 비트레이트
  - 전문가: + 키프레임 간격 · B-프레임 · 프로파일 · 10비트/HDR · 전체 범위 색 · 제로 카피 · 최대 메모리 · 프로세스 우선순위 · 추가 FFmpeg 인자
- **비트레이트 프리셋 필수 / 권장 / 상향**: 해상도·프레임·코덱에 맞춰 자동 계산 (예: 1080p60 H.264 = 8 / 13.5 / 22.5 Mbps).
- **오디오 소스 선택**: PC 전체(기본 장치) · 특정 출력 장치 · 캡처 대상 앱만 · 선택한 앱만(여러 개) · 특정 앱 제외(예: 디스코드 빼기).
  앱별 캡처는 Windows 10 2004+ 프로세스 루프백 사용. 시스템/마이크 볼륨, 마이크 장치 선택.
- **멀티 트랙**: 트랙1 전체 믹스 · 트랙2 시스템/게임 · 트랙3 마이크 (OBS·ShadowPlay 방식).
- **캡처 대상**: 모니터 / 특정 창·게임 / 게임 자동 감지(실행 중인 게임을 찾아 자동 전환, Medal·Outplayed 방식).
- **단축키 3개**: 리플레이 저장 / 최근 N초만 저장 / 버퍼 켜기·끄기.
- **게임 위 오버레이**: 저장 알림 토스트 + 녹화 표시등.
- **성능 프리셋 7단계** (녹화 화질 › 성능 프리셋): 고효율 · 효율 · 균형(권장) · 성능 · 고성능 · 최고 · 사용자 지정. 예전 리소스 제한(자동 · 극한 · 직접 설정 · 제한 없음)은 균형 · 고효율 · 사용자 지정 · 성능 으로 옮겨집니다.
  - 녹화 상한: fps · 해상도 · 비트레이트 · 메모리 · 인코더 속도 · CBR
  - 시스템 제어: 녹화 CPU 우선순위 · 녹화 GPU 스케줄링 우선순위 · ReNow 우선순위 · P/E 코어 선택 · Windows 효율 모드 · 메모리 우선순위 · 1ms 타이머 · 오디오 스레드 MMCSS
  - 전원 관리(녹화 중만): 고성능 · 최고의 성능(Ultimate, 없으면 만들어 씀) 등. 버퍼를 끄거나 ReNow 를 끄면 원래대로, 강제 종료 · 정전 뒤에는 다음 실행 때 되돌림
  - Windows 게임 바 백그라운드 녹화 켜기/끄기 (ReNow 와 두 번 녹화하지 않게)

### 녹화 프리셋 · 실시간 마이크
- **녹화 프리셋**: 녹화 화질 › 녹화 프리셋 (홈 빠른 설정에도) — **일반 · 빠른 녹화 · 빠른 공유 · 고화질 · 부드럽게 · 4K** 를 고르면 해상도 · 프레임 · 비트레이트를 한 번에 맞춥니다. **지금 설정을 내 프리셋으로 저장** 으로 이름을 붙여 추가하고 지울 수 있습니다. 예전 '화질 프리셋' 카드(필수 · 권장 · 상향)는 **비트레이트** 로 이름을 바꿨습니다.
- **실시간 마이크**: 홈 녹음 믹서와 오디오 › 마이크 에 마이크 음량 막대와 **지금 듣는 장치** 이름이 보입니다 (녹음을 안 할 때도 미리 듣기). DeckNow 마이크(가상 케이블)가 잡혀 있으면 'DeckNow 가 꺼져 있으면 조용함' 을 알려 줍니다.

### 클립 · 빠른 공유
- **클립 보관함**: 썸네일 격자, 게임별 필터, 검색, 재생, 다듬기(빠른/정확), GIF, 세로 영상(쇼츠), 용량 맞춰 압축, 오디오 트랙 내보내기/음소거, 클립보드 복사, 디스코드 웹훅 업로드, 이름 바꾸기, 휴지통.
- **빠른 공유 · 편집**: 클립 보관함의 **빠른 공유 · 편집** 버튼으로 여는 컷 편집 창입니다.
  - 소리와 함께 미리 보기 · 타임라인 썸네일 · 여러 구간 자르기(S) / 빼기 · 다시 넣기(Del) / 여기부터 · 여기까지(I · O) / 되돌리기(Ctrl+Z). 빠진 구간은 미리 보기에서도 건너뜁니다.
  - **화면 자르기**: 화면 일부만 남기기 (자유 · 16:9 · 9:16 · 1:1 · 4:5 비율, 끌어서 옮기기 · 크기 바꾸기).
  - **보낼 곳**: 파일로 저장 · 디스코드(설정한 MB 이하로 맞춤) · 카카오톡 · 유튜브 · 유튜브 쇼츠 · 인스타그램 릴스 · 틱톡 · X · GIF. 세로 대상(쇼츠 · 릴스 · 틱톡)은 1080×1920 으로 만들고, 화면 자르기를 안 했으면 가운데를 세로로 자릅니다. 길이 한도가 있는 곳은 미리 알려 줍니다.
  - 다 만들면 디스코드 · 카톡 · GIF 는 클립보드에 넣어 두어 채팅창에 바로 붙여넣기(Ctrl+V), 유튜브 · 인스타 · 틱톡 · X 는 업로드 페이지를 열고 탐색기에서 파일을 골라 둡니다 (끌어다 놓기). 웹훅이 있으면 디스코드로 바로 보내기도 됩니다.

### 자동 클립 · 게임 감지
- **자동 클립**: 리그 오브 레전드(Live Client API), CS2 · Dota 2(Game State Integration). 연속 킬은 한 클립으로 묶음. 파일 이름에 태그(`_Multi3` 등).
- **자동 클립 게임 추가**: 로켓 리그(공식 Stats API: 골 · 어시스트 · 세이브 · 에픽 세이브 · 데몰리션 · 해트트릭 · 공중 골 · 승리 · 슈팅, 설정 파일을 버튼 하나로 만듦) · F1 22~25(UDP 텔레메트리: 추월 · 최고 랩 · 우승 · 충돌).
- **게임 자동 감지 목록 약 60개 추가**: 던파 · 서든어택 · FC 온라인 · EA FC 25/26 · eFootball · NBA 2K · F1 22~25 · 포르자 호라이즌 5 · 철권 8 · 스트리트 파이터 6 · 검은 신화: 오공 · 엘든 링 나이트레인 · 몬스터 헌터 · 발더스 게이트 3 · 와우 · 파판14 · 헌트 · 델타포스 · 배틀필드 6 · 데바데 · 리썰 컴퍼니 · 발헤임 · 테라리아 · 러스트 등.

### 창 · 테마 · 설치 · 업데이트
- **UI 전면 재작성 + 테마 12종**: 기본(Win11) · 라이트(Win10) · 올드(Win7 Aero) · 클래식(XP Luna) · 심플 다크 · 심플 라이트 · 리퀴드(macOS) · 오픈소스(Ubuntu Yaru). 다크 짝(기본 · 라이트 · 리퀴드 · 오픈소스 다크)까지 12종.
  창 테두리·제목 표시줄·캡션 버튼·사이드바·카드·버튼·스위치·콤보·슬라이더까지 테마별로 직접 그림.
- **심플 테마가 기본 · 맨 앞**: '모던 다크 · 모던 라이트' 를 **심플 다크 · 심플 라이트** 로 이름을 바꾸고 테마 목록 맨 앞에 둡니다. 새로 설치하면 심플 다크 + Windows 밝은/어두운 모드 따라가기가 기본이고 초기 설정에서도 심플이 먼저 골라져 있습니다. 예전에 고른 '모던 …' 은 자동으로 '심플 …' 로 바뀝니다 (DeckNow 와 같음).
- **글꼴 크기**: 테마 › 글꼴 › 글꼴 크기 에서 ReNow 창 · 트레이 메뉴 글자를 80~150% 로 바꿉니다. 버튼 · 입력 칸 · 고르기 단추 · 카드 제목 · 메뉴 높이도 같이 늘어나 글자가 잘리지 않습니다. 고르면 바로 바뀌고 저장됩니다.
- **글꼴 고르기**: 테마 › 글꼴 에서 Windows 에 설치된 글꼴 중 하나를 고르면 ReNow 창 · 트레이 메뉴 · 화면 알림(저장 알림 · REC 표시)에 바로 적용됩니다. 목록은 이름마다 그 글꼴로 보여 주고 검색 · 미리보기가 있습니다. '기본으로' 를 누르면 테마 기본 글꼴로 돌아갑니다. DeckNow 와 따로 고릅니다.
- **화면 배율 (PPI)**: 일반 › 화면 배율 에서 80% ~ 250%. Windows 배율 위에 곱해집니다.
- **한 번에 하나만 실행**: ReNow 가 이미 실행 중이면(옛 이름 · 다른 폴더 · 관리자 권한으로 실행된 것 포함) '이미 실행 중' 창에서 **열기 · 강제 종료 후 새로 시작 · 닫기** 를 고릅니다. 관리자 권한으로 실행 중인 것은 UAC 로 끕니다. 로그온 자동 시작이 겹치면 창 없이 조용히 끝납니다.
- **초기 설정**: 처음 실행하면 단계별로 언어 · 창 크기 → 저장 폴더 → FFmpeg 받기 → 단축키 · 리플레이 길이 · 녹화 방식 → 캡처 대상 · 화질 · 마이크 · 자동 시작 을 정합니다. 마치기 전에는 버퍼를 켜지 않습니다. 홈 '처음이신가요?' · 일반 › 초기 설정 다시 하기 · 트레이 › 초기 설정… 으로 다시 열 수 있습니다.
- **홈 머리글**: 로고 · 버전, 업데이트 로그, GitHub 저장소(등록된 경우), 처음이신가요?, 다시 시작, 강제 종료.
- **홈 재배치**: 상태 · 저장 → 최근 클립 → 빠른 설정(캡처 대상 · 화질 · 길이 · 녹화 방식 · 자동 클립) → 녹음 믹서. 저장 카드에 지금 단축키 표시 · 클립 보관함 바로 가기.
- **Windows 시작 시 창**: 창 열기 · 최소화로 실행(백그라운드 알림 ON) · 최소화로 실행(백그라운드 알림 OFF). 일반 › 백그라운드 실행 · 초기 설정에서 고릅니다.
- **업데이트 확인 (GitHub)**: 늘 GitHub 저장소(kgy9948/ReNow)의 최신 릴리스와 비교합니다. 홈 위쪽 **업데이트 확인** 버튼과 일반 › 업데이트 › **지금 확인** — 새 버전이면 변경 내역과 **받아서 설치** · GitHub 에서 보기. 시작할 때 하루 한 번 자동으로 확인해 새 버전이 있으면 트레이 알림으로 알려 줍니다 (일반 › 업데이트 › 자동 확인 에서 끔).
- 표시 버전이 GitHub 릴리스 · 설치 프로그램 번호와 같습니다 (실행 파일 버전을 그대로 씀).
- **DeckNow 와 테마 맞추기**: 테마 › DeckNow 와 테마 맞추기 를 켜면 DeckNow 도 지금 테마(와 따라가기 설정)로 바뀌고, 그다음엔 어느 쪽에서 바꿔도 다른 쪽이 바로 따라 바뀝니다. 꺼져 있던 앱은 다음에 켤 때 맞춥니다.
- **설치 프로그램 / 포터블 두 가지 배포**: ReNow-<버전>-Setup.exe (나만 · 모든 사용자, 설치 폴더, 시작 메뉴 · 바탕 화면 바로 가기, Windows 설정 › 앱 목록 등록. 예전에 DeckNow 가 복사해 둔 ReNow 는 그 자리에서 업데이트) · ReNow-<버전>-Portable.zip (설치 없이 바로 실행).
- **제거 프로그램**: 사용자 데이터 유지하고 제거 · 사용자 데이터 전부 삭제(설정 · 로그 · 받은 FFmpeg, 클립 · 녹화 영상은 지우지 않음) · 다시 설치 · 취소. Windows 시작 시 실행 등록도 같이 지웁니다.
- **로컬 API** (`http://localhost:48200`, 키는 `%APPDATA%\ReNow\api.json`): 상태, 저장, 버퍼 켜기/끄기, 빠른 설정, 클립 목록·썸네일·파일(Range 지원)·다듬기·압축·삭제. PC Link 호스트와 태블릿 앱이 사용.
- `--profile 이름`: 설정 폴더와 단일 실행 잠금을 분리해 따로 실행 (테스트·여러 설정용).

### 고친 버그 (공개 전 시험에서)
- **소리가 영상보다 늦게 들림 (0.2~0.5초)**: 버그 — 클립에서 소리가 화면보다 조금 늦었습니다. 조건 — 가끔, 녹화를 시작할 때 화면 캡처가 늦게 시작되면. 고침 — 영상 첫 프레임의 시각을 FFmpeg 에서 받아 소리를 그 시각에 맞춰 놓고(앞은 버리고 빈 곳은 무음으로), 소리 묶음마다 Windows 가 붙여 주는 시각으로 계속 맞춥니다. 시험에서 어긋남이 +0.22~0.26초 → 0.01~0.04초로 줄었습니다.
- **마이크를 못 잡음**: 버그 — 마이크 소리가 녹음되지 않았습니다. 조건 — 고른 마이크가 빠져 있을 때(USB 등) 또는 Windows 기본 녹음 장치가 DeckNow 마이크(가상 케이블)인데 DeckNow 가 꺼져 있을 때. 고침 — 빠진 장치는 기본 마이크로 바꿔 녹음하고, 다시 꽂히면 돌아갑니다. 지금 듣는 장치와 DeckNow 마이크 안내를 화면에 보여 줍니다.
- **배율이 다른 모니터에서 창이 너무 작게 보임**: 주 모니터(예: 100%)와 배율이 다른 모니터(예: 150%)에서는 창 전체가 100% 크기로 작게 보였습니다. 이제 그 모니터로 옮기면 (끌기를 놓을 때) 그 배율로 창을 다시 만듭니다 (보던 페이지 · 편집 중인 값 유지). 그 모니터에서 처음 열려도 같습니다. 일반 › 창 크기(사용자 배율)는 그 위에 곱해집니다.
- **제거 › 사용자 데이터 전부 삭제 후 설정 폴더가 남던 문제 대비**: 지울 설정 폴더를 제거를 시작한 사용자 기준으로 정해 관리자 권한 쪽에 넘깁니다 (UAC 에서 다른 관리자 계정으로 올라가면 그 계정의 폴더를 보고 정작 사용자의 설정이 남을 수 있었음). 지울 때 읽기 전용을 풀고, 잠깐 잡혀 있으면 다시 시도하고, 지운 뒤 잠시 뒤 다시 확인합니다. 그래도 남으면 '남은 항목' 으로 알리고, 단계마다 %TEMP%\<앱>-uninstall.log 에 기록합니다.
- **제거해도 'Windows 시작 시 실행 — 관리자 · UAC 없음' 작업 스케줄러 작업이 남음** — 조건: 시작 방식을 작업 스케줄러로 둔 뒤 제거 — 수정: 제거 프로그램이 작업을 Task Scheduler COM 으로 확인해 지움 (나만 설치면 UAC 한 번).
- **테마 탭 아래에 빈 공간이 크게 남음** — 조건: 넓은 창 · 큰 배율 — 원인: 미리보기 격자 높이를 좁은 폭 기준으로 잡고, 페이지 스크롤 범위도 처음 높이로 남음 — 수정: 카드 폭에 맞춰 열 수 · 높이를 직접 계산, 카드 배치 뒤 스크롤 범위 다시 계산.
- **선택 버튼 글자가 잘림** ('저장 후 새로 시작 (NVIDIA·Re…', '게임 자동 감…') — 원인: 칸 폭을 글자 길이 합으로 나눠 똑같이 배분 — 수정: 가장 긴 글자 기준으로 칸 폭을 잡음.
- **홈의 리플레이 길이 버튼 줄이 슬라이더보다 넓음** — 수정: 슬라이더 폭을 버튼 줄에 맞춤.
- **F1 22 의 우승(RCWN) 이벤트를 놓침** — 조건: F1 22(24바이트 머리글) · 데이터가 짧은 이벤트 — 수정: 패킷 길이 검사를 머리글+코드+1바이트로.
- **로켓 리그 연결 실패 이유가 기록에 안 남음** — 수정: 같은 이유는 한 번만 기록.
- **녹화 GPU 우선순위가 적용되지 않음** — 조건: FFmpeg 를 띄우자마자 설정 — 원인: GPU 장치를 만들기 전이라 Windows 가 거부(STATUS_INVALID_PARAMETER) — 수정: 0.5초 간격으로 10초까지 다시 시도.
- **저장한 클립에 소리가 없음** — 조건: FFmpeg 8.x + 오디오 파이프 입력 — 원인: `-use_wallclock_as_timestamps 1` 이 절대 시각(약 17억 초)을 그대로 넣어 먹서가 오디오 패킷을 하나도 쓰지 않음 → mp4 변환 실패(`sample rate not set`) 후 .ts로 저장됨 — 수정: 옵션 제거, 파이프 쪽 무음 채우기로 실시간 연속성 유지.
- **AMD AMF 인코딩 실패(SubmitInput error 18)** — 조건: RX 6000 계열 + D3D11 BGRA 프레임 직접 입력 — 수정: AMF는 `hwdownload,format=bgra,format=nv12` 경로 사용.
- **창 오른쪽 X 버튼이 잘림 / 최대화하면 제목 표시줄이 화면 밖으로 나감** — 원인: 캡션 버튼 위치를 창 외곽 폭(보이지 않는 크기 조절 테두리 포함)으로 계산, 최대화 시 위쪽 여백을 시스템 메트릭으로 추정 — 수정: 클라이언트 폭 사용, 최대화 여백은 실제 테두리 두께로 계산.
- **세그먼트·콤보 모서리가 흰색으로 튀어나옴** — 원인: 투명 패널 안에 있으면 부모 배경색이 `Transparent`(흰색)로 칠해짐 — 수정: 실제로 칠해진 조상 배경색을 찾아 사용.
- **긴 설명 글이 카드 밖으로 넘침** — 수정: 카드·페이지 폭에 맞춰 자동 줄바꿈.
- **모니터 모드에서 비활성 창 목록이 흰 배경·회색 글씨로 보임** — 수정: 대상별 카드로 분리하고 해당 모드일 때만 표시, 목록도 테마 적용.
- **settings.json 에 BOM 이 있으면 설정이 초기화됨** — 수정: BOM 제거 후 읽기, 읽기 실패 시 `settings.bad.json` 으로 원본 보관.
- 리그 오브 레전드 첫 연결 때 지난 이벤트가 한꺼번에 클립으로 저장되던 문제.

### 알려진 제한
- RX 6800 은 AV1 하드웨어 인코딩 미지원(소프트웨어 SVT-AV1 은 무거움).
- HDR(10비트) 녹화는 HDR 모니터에서 검증하지 못함.
- 첫 실행 직후 인코더 감지가 끝나기 전 한 번은 소프트웨어 인코더로 시작했다가 곧바로 하드웨어 인코더로 바뀜.
