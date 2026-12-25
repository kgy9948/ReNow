<div align="center">

# ⏺️ Rewynd

(옛 이름: ReNow · formerly ReNow)

**OBS 리플레이 버퍼만 떼어 낸 초경량 "방금 그 장면" 녹화기**
*A tiny instant-replay recorder for Windows: keep the last N seconds in RAM, save them with one hotkey*

![Windows](https://img.shields.io/badge/Windows-10%201903%2B%20%7C%2011-0078D4?logo=windows&logoColor=white)
![.NET](https://img.shields.io/badge/.NET%20Framework-4.8-512BD4?logo=dotnet&logoColor=white)
![FFmpeg](https://img.shields.io/badge/FFmpeg-8.1%2B%20gfxcapture-007808?logo=ffmpeg&logoColor=white)
![Size](https://img.shields.io/badge/exe-~640KB-informational)
![License](https://img.shields.io/badge/license-MIT-green)
![Made with Claude](https://img.shields.io/badge/made%20with-Claude%20Code-D97757)
![Encoders](https://img.shields.io/badge/HW-NVENC%20%7C%20AMF%20%7C%20QSV-76B900)
![Version](https://img.shields.io/badge/version-1.12.0-orange)

<img src="docs/images/home.png" width="85%" alt="Rewynd 홈">

**[🌐 웹사이트](https://kgy9948.github.io/Rewynd/)** · **[⬇ 다운로드](https://github.com/kgy9948/Rewynd/releases/latest)**

[기능](#-기능) · [스크린샷](#-스크린샷) · [설치](#-설치) · [사용법](#%EF%B8%8F-사용법) · [직접 빌드](#%EF%B8%8F-직접-빌드) · [변경 사항](CHANGELOG.md) · [English](#-english)

</div>

> [!NOTE]
> **AI로 만든 프로젝트입니다.** 이 앱의 코드 · 문서 · 웹사이트는 Anthropic의 AI 모델 **Claude(Claude Code)**를 사용해 만들었고, 작성자가 방향을 정하고 직접 써 보며 다듬었습니다.
> *Built with AI: the code, docs and website were created with Claude (Claude Code) by Anthropic, directed and tested by the author.*

트레이에 상주하면서 화면을 메모리에 계속 담아 두고, 단축키를 누르면 **방금 지나간 N초**를 파일로 저장합니다.
캡처 · 인코딩은 FFmpeg가 GPU에서 맡고, 본체는 버퍼 관리와 UI만 합니다. 디스크에는 저장할 때만 씁니다.

---

## ✨ 기능

| | |
|---|---|
| ⏪ **리플레이 버퍼** | 15초–5분, 단축키 한 번(기본 `Ctrl + Alt + F10`)으로 저장. 재인코딩 없이 보통 1초 이내 |
| 🎞️ **되감아 고르기** | 저장하기 전에 버퍼를 한 줄로 펼쳐 보고 남길 곳만 저장. 게임 중에는 `Ctrl + Alt + F5` 로 잡아 뒀다가 나중에 고르기 |
| 🔁 **방금 것 다시** | `Ctrl + Alt + F6` 으로 마지막 몇 초를 게임 위에 작게 다시 보기 · 한 번 더 누르면 느리게. 포커스를 가져오지 않고 녹화에 찍히지 않음 |
| 📝 **메모 · 색 표시** | 클립에 한 줄 메모와 색을 붙이고 클립 보관함에서 찾기 |
| 📍 **사건 줄** | 한 판의 저장 · 게임 이벤트 · 큰 소리를 한 줄로 보고, 눌러서 그 장면으로. 시각과 이름만 이 PC 에 14일 (끌 수 있음) |
| 📚 **이야기로 묶기** | 한 판의 클립을 제목과 고른 소리로 한 영상에 |
| 👥 **두 시점** | 친구가 찍은 같은 판을 소리로 맞춰 나란히 · 위아래 · 구석에 작게 |
| ✂️ **짧게 저장** | 별도 단축키로 최근 15초만 (`Ctrl + Alt + F9`) |
| ⏺️ **녹화** | 홈의 **녹화 시작 · 일시정지(이어서 녹화) · 녹화 종료** 단추로 처음부터 끝까지 녹화 (`Ctrl + Alt + F11` 시작/종료, `Ctrl + Alt + F12` 일시정지). 버퍼와 같은 인코딩을 그대로 파일로 써서 인코더를 하나 더 돌리지 않음. 홈 · 트레이 · TapDeck 에서도 |
| 🔖 **킬 책갈피** | 배틀그라운드를 처음부터 끝까지 녹화하면 내 킬 자리에 책갈피가 달립니다 (경기에서 나온 뒤 · 게임 설정의 리플레이 저장 필요). 편집 창에서 이전 킬 `,` · 다음 킬 `.` 로 이동하고, **킬 장면만 남기기** 로 한 영상을 만듭니다 |
| 📸 **스크린샷** | 지금 녹화되는 화면(버퍼의 마지막 장면)을 PNG · JPG 로 (`Ctrl + Alt + F7`). 버퍼가 꺼져 있으면 앞 창의 모니터 |
| ⏳ **저장 지연** | 단축키를 누른 뒤 N초를 더 담고 저장 (방금 장면의 결말까지) |
| 🎙️ **푸시 투 토크** | 키를 누르는 동안만 마이크 녹음 · 또는 누르는 동안 음소거 |
| 🧹 **저장 공간 관리** | 최대 용량 · 보관 기간을 넘으면 Rewynd 가 저장한 오래된 클립부터 휴지통으로, 여유 공간 부족 알림 |
| 🧪 **실험실** | 큰 소리 자동 클립 · 소리 신호 · 조용한 곳 빼기 · 자리 비움 시 버퍼 멈춤 · 슬로 모션 사본 · 저장하면 클립보드에 · **시스템 튜닝**(FFmpeg 고성능 GPU · 백그라운드 1ms 타이머 · MMCSS 녹음 우선 — 켤 때 경고, 원래 값 백업 · 정확히 복원, '모두 되돌리기') (모두 기본 꺼짐) |
| 🖥️ **캡처 대상** | 모니터 전체 · 특정 창/게임 · **게임 자동 감지** (exe 기준 재연결) · **캡처보드 · 웹캠** (콘솔 · 카메라 리플레이) |
| 🧩 **녹화 레이아웃** | 게임 · 모니터 화면과 카메라 · 캡처보드를 끌어서 옮기고 손잡이로 크기를 바꿔 한 영상으로. 결과 비율 16:9 · 9:16 · 1:1 · 4:5 · 직접 입력, 맞춤선 · 앞뒤 순서 · 되돌리기 · 배치 저장 (기본 꺼짐) |
| 👁️ **미리 보기** | 지금 녹화되는 화면을 홈에서 작게 (기본 꺼짐, 같은 캡처를 나눠 써서 부담 거의 없음) |
| 🚀 **GPU 직결** | Windows.Graphics.Capture → NVENC / AMF / QSV, CPU 복사 0회. 실패하면 호환 모드로 자동 전환 |
| 🔊 **오디오** | WASAPI 루프백(시스템 소리) + 마이크, 녹음 믹서, **실시간 마이크 막대 · 지금 듣는 장치 표시**. 소리를 영상 첫 프레임 시각에 맞춰 놓아 밀리지 않음 |
| 🎚️ **녹화 프리셋** | 일반 · 빠른 녹화 · 빠른 공유 · 고화질 · 부드럽게 · 4K 를 누르면 해상도 · 프레임 · 비트레이트를 한 번에. 지금 설정을 **내 프리셋**으로 저장 |
| ⚡ **자동 클립** | 리그 오브 레전드 · CS2 · Dota 2 · 로켓 리그 · F1 의 이벤트(킬 · 멀티킬 · 골 · 추월 …)에서 자동 저장. 그 밖의 게임은 **시험 단계**로 넣어 두었습니다 (기본 꺼짐, [목록](#-자동-클립)) |
| 🗂️ **클립 보관함** | 재생 · 다듬기 · 디스코드 웹훅으로 보내기(용량 초과 시 자동 압축) |
| 📤 **빠른 공유 · 편집** | 여러 구간 자르기 · 빼기, 화면 일부만 자르기(16:9 · 9:16 · 1:1 · 4:5), **소리 믹서**(2채널 녹화로 저장한 영상의 내 마이크 / 게임 소리를 따로 0~200%), 소리 있는 미리 보기 → 파일 · 디스코드(무료 · 니트로) · 카카오톡 · 유튜브 · 쇼츠 · 릴스 · 틱톡 · X · GIF 에 맞춰 만들고, 클립보드에 넣거나 업로드 페이지를 엶. '전송 후 삭제'를 켜면 만든 파일을 1분 뒤 휴지통으로 |
| 🕹️ **Rewynd 오버레이** | 단축키(기본 `Ctrl + Alt + O`)로 게임 위에 여는 패널: 상태 · 저장 · 최근 클립 · 녹음 믹서 · 빠른 설정 · 종료/다시 시작. 보일 칸과 바꿀 설정을 고르고, 뒤 화면은 블러 · 어둡게 · 까맣게 · 그대로 (기본 꺼짐) |
| 🔔 **저장 알림** | 화면 9곳 중 원하는 위치에, 알림 카드 · '클립 완료!' · 아이콘만 · 표시 안 함. 알림 · 오버레이는 녹화에 찍히지 않음 |
| 📱 **TapDeck 연동** | 로컬 API로 태블릿 컴패니언 앱에서 저장 · 재생 · 믹서 조절 |
| 🎨 **테마 12종** | Windows 11 Fluent · Windows 10 · Aero · Luna · macOS 풍 등 |
| 🪶 **가벼움** | 실행 파일 약 640KB, 외부 라이브러리 없음. 설정 창은 열 때만 만들고 닫으면 메모리 반환 |
| 🐞 **버그 리포트 · 문의 · 후원** | 일반 › 정보에서 개인정보를 가린 로그 ZIP 과 요약 메일을 만들고, 이메일 · X · 후원으로 바로 갑니다 |

---

## ⚡ 자동 클립

게임이 **스스로 내보내는 자료**(로컬 API · 로그 · 기록 파일)만 읽습니다. 게임 메모리를 읽거나 게임에 끼어들지 않습니다.
설정 › **자동 클립**에서 게임을 찾아 켜고, **설정**을 누르면 저장할 이벤트와 할 일, **연결 확인** 단추가 나옵니다.

| 구분 | 게임 |
|---|---|
| **지원** (예전 버전부터) | 리그 오브 레전드 · 카운터 스트라이크 2 · Dota 2 · 로켓 리그 · F1 22 ~ F1 25 |
| **시험** — 게임이 실제로 남긴 파일로 확인 | EZ2ON REBOOT : R (신기록 · 곡 끝) · 레인보우 식스 시즈 (라운드 끝) · 배틀그라운드 (경기 끝 · 전체 녹화에는 킬 책갈피) |
| **시험** — 공개 문서와 표본으로만 확인 | 워 썬더 · 팀 포트리스 2 · 리매치 · 데드락 · 타르코프 · 폴 가이즈 · 에이지 오브 엠파이어 4 · 스타크래프트 II · 룬테라 · 이터널 리턴 (경기 끝) · F1 2019 ~ 2021 · 포르자 · 아세토 코르사 / 컴페티치오네 / EVO · iRacing · 르망 얼티밋 · 오토모빌리스타 2 / 프로젝트 카스 · 레이스룸 · 렉페스트 2 · 더트 랠리 / 더트 4 · EA SPORTS WRC · 라이브 포 스피드 · IL-2 · X-Plane 12 · 팰컨 BMS · 마인크래프트(자바) · 패스 오브 엑자일 1 · 2 · 월드 오브 워크래프트 · 스타워즈: 구 공화국 · 엘더스크롤 온라인 · 엘리트 데인저러스 · 이브 온라인 · 워프레임 · 스타 시티즌 · PEAK · R.E.P.O. · 파스모포비아 · 발헤임 · 하스스톤 · 매직 아레나 · 슬레이 더 스파이어 1 · 2 · 리스크 오브 레인 2 · 발라트로 · VRChat · 에테르나 · YARG · 클론 히어로 · 스팀 업적(모든 스팀 게임) |
| **다른 프로그램이 필요** (시험) | DJMAX RESPECT V ([Overmax](https://github.com/orphera/overmax)) · osu! ([tosu](https://github.com/tosuapp/tosu)) · 비트 세이버 (HTTP Status · DataPuller 모드) · 올드스쿨 룬스케이프 (RuneLite) · rFactor 2 · 유로 트럭 2 (플러그인) |

> [!IMPORTANT]
> **시험**은 아직 실제 게임에서 클립이 저장되는 것까지 확인하지 못했다는 뜻이고, 그래서 기본으로 꺼져 있습니다. 게임마다 알 수 있는 이벤트가 다릅니다 (경기가 끝난 때만 아는 게임도 있음).
> 발로란트 · 오버워치 · 에이펙스 · 포트나이트처럼 경기 중의 일을 밖에 알려 주지 않는 게임은 안 됩니다. 저장 단축키를 쓰세요.

### 외부 이벤트 (모드 · 스크립트)

모드나 스크립트가 이 PC 안에서 클립을 요청할 수 있습니다. 포트와 키는 설정 › 연동 · 공유, 또는 `%APPDATA%\Rewynd\api.json` 에 있습니다.

```powershell
$a = Get-Content "$env:APPDATA\Rewynd\api.json" -Raw | ConvertFrom-Json
$b = [Text.Encoding]::UTF8.GetBytes('{ "game": "R.E.P.O.", "event": "Extracted", "name": "탈출 성공" }')
Invoke-RestMethod "http://127.0.0.1:$($a.port)/api/event" -Method Post -Headers @{ 'X-Api-Key' = $a.key } -ContentType 'application/json' -Body $b
```

- `event` 는 꼭 필요하고 24자까지(글자 · 숫자 · 띄어쓰기 · `-` `_`), 파일 이름 뒤에 붙습니다. `Kill` · `Win` · `BossKill` 처럼 Rewynd 가 아는 이름이면 그 이름으로 보입니다. `game` 은 60자, `name` 은 40자까지.
- 10초에 10번까지 받습니다. 자동 클립이 꺼져 있으면 `409`, 너무 잦으면 `429` 를 돌려줍니다.
- FiveM 은 서버 쪽 리소스가 있어야 합니다.

---

## 📸 스크린샷

<img src="docs/images/rewind.png" width="880" alt="되감아 고르기">

*되감아 고르기 (화면은 만든 예시)*

| 홈 | 캡처 대상 |
|:-:|:-:|
| <img src="docs/images/home.png" width="440"> | <img src="docs/images/capture.png" width="440"> |
| **녹화 화질** | **오디오** |
| <img src="docs/images/record.png" width="440"> | <img src="docs/images/audio.png" width="440"> |
| **저장 · 단축키** | **자동 클립** |
| <img src="docs/images/save.png" width="440"> | <img src="docs/images/auto.png" width="440"> |
| **클립 보관함** | **오버레이 · 알림** |
| <img src="docs/images/clips.png" width="440"> | <img src="docs/images/overlay.png" width="440"> |
| **테마 12종** | **클래식(XP) 테마** |
| <img src="docs/images/theme.png" width="440"> | <img src="docs/images/home_classic.png" width="440"> |

---

## 📥 설치

1. [Releases](https://github.com/kgy9948/Rewynd/releases/latest)에서 둘 중 하나를 받습니다.
   - **`Rewynd-<버전>-Setup.exe`** (권장): '나만'(관리자 권한 없이) 또는 '모든 사용자'로 설치, 시작 메뉴 · Windows 설정 › 앱 목록에 등록. 지울 때는 Windows 설정 › 앱 › Rewynd › 제거.
   - **`Rewynd-<버전>-Portable.zip`**: 원하는 폴더에 풀고 바로 실행. 설정 · 기록은 그 폴더의 `data` 에 저장 (`portable.txt` 가 있을 때).
   - 다음부터는 홈의 **업데이트 확인** 에서 받기 · 설치 · 다시 열기까지 앱 안에서 끝납니다 (설치판 · 포터블판 모두, 녹화 중에는 설치하지 않음).
2. `Rewynd.exe`를 실행합니다. 처음 켜면 초기 설정이 언어 → 저장 폴더 → FFmpeg → 단축키 → 캡처 대상을 차례로 안내합니다. FFmpeg가 없으면 설정 › 일반 › **자동 다운로드**를 누르세요 (`%LOCALAPPDATA%\Rewynd\ffmpeg`에 설치).
3. 게임을 하다가 `Ctrl + Alt + F10` → `동영상\Rewynd`에 저장됩니다.

> [!NOTE]
> Windows SmartScreen이 "알 수 없는 게시자"로 막으면 **추가 정보 → 실행**을 누르세요 (코드 서명 인증서가 없는 개인 프로젝트입니다).

## ⚙️ 구조 (자원을 적게 쓰는 이유)

```
[게임/창/모니터]
   │  Windows.Graphics.Capture (FFmpeg gfxcapture) ─ GPU 텍스처 그대로
   ▼
[하드웨어 인코더 NVENC / AMF / QSV]  ← GPU 직결: CPU 복사 0회
   │  (또는 x264 소프트웨어 인코딩)
   ▼  MPEG-TS (stdout 파이프)
[Rewynd 메모리 링 버퍼] ─ 키프레임(2초) 단위로 보관, 오래된 것부터 버림. 디스크 쓰기 없음
   │  단축키
   ▼
[ffmpeg -c copy] → mp4 / mkv / mov  (재인코딩 없음, 보통 1초 이내)
```

| 항목 | 방식 |
|---|---|
| 캡처 | Windows.Graphics.Capture (OBS의 "Windows 10 캡처"와 같은 API) |
| 색 변환/크기 조절 | GPU (gfxcapture 내장 스케일러, `scale_d3d11`) |
| 인코딩 | NVENC / AMF / QSV 우선, 없으면 x264 |
| 버퍼 | 인코딩된 영상만 RAM에 보관 (30초 · 15Mbps ≈ 55MB) |
| 오디오 | WASAPI 루프백(시스템 소리) + 마이크, 직접 구현 |
| UI | 트레이 아이콘만 상주. 설정 창은 열 때만 만들고 닫으면 메모리를 반환 |

## 📋 요구 사항

- Windows 10 (1903 이상) / Windows 11
- **FFmpeg 8.1 이상** (`gfxcapture` 필터 포함 빌드)
  - 설정 › 일반 › **자동 다운로드**를 누르면 BtbN 빌드를 받아 `%LOCALAPPDATA%\Rewynd\ffmpeg`에 설치합니다.
  - 직접 넣으려면 `ffmpeg.exe`를 `Rewynd.exe`와 같은 폴더에 두세요.

## 🕹️ 사용법

1. `Rewynd.exe` 실행 → 설정 창이 열립니다.
2. **캡처** 탭에서 *모니터 전체* 또는 *특정 창 / 게임*을 고릅니다.
   - 실행 중인 창 목록과 **실시간 미리보기**가 표시됩니다. ★ 표시는 게임으로 추정되는 창입니다.
   - *프로그램(exe) 기준*으로 연결하면 게임을 껐다 켜도 자동으로 다시 연결됩니다.
3. **저장 및 적용** → 창을 닫아도 트레이에서 계속 동작합니다.
4. 기본 단축키 **Ctrl + Alt + F10** → 최근 30초가 `동영상\Rewynd`에 저장됩니다.
5. 처음부터 끝까지 남기려면 **Ctrl + Alt + F11** 로 녹화 시작, **Ctrl + Alt + F12** 로 일시정지/이어서 녹화, 다시 **Ctrl + Alt + F11** 로 종료하면 같은 폴더에 `…_녹화.mp4` 로 저장됩니다.

트레이 아이콘 색: 🔴 버퍼링 중 · 🟠 대상 대기/시작 중 · ⚪ 일시정지 · 진한 빨강+! 오류

### 관리자 권한 안내
관리자 권한으로 실행된 게임/프로그램은 일반 권한 프로그램에서 캡처할 수 없습니다 (Windows 보안 정책).
목록에 **"관리자 필요"**로 표시되거나 녹화 화면이 검게 나오면, 캡처 탭의 **[관리자 권한으로 재시작]**을 누르세요.
관리자 권한으로 실행 중일 때 "Windows 시작 시 자동 실행"을 켜면 UAC 창 없이 관리자 권한으로 자동 시작되도록 작업 스케줄러에 등록됩니다.

## 🎛️ 설정 항목

| 탭 | 항목 |
|---|---|
| 캡처 | 대상(모니터/창), 연결 방식(exe/창 제목), 마우스 커서, 시스템 소리, 마이크 |
| 인코딩 | 인코더(자동/NVENC/AMF/QSV H.264·HEVC/x264), GPU 직결, 속도·품질 프리셋, CBR/VBR/고정 품질, 비트레이트, 품질 값, FPS, 출력 해상도, 오디오 비트레이트 |
| 저장 | 리플레이 길이, 최대 메모리, 단축키, 저장 경로, 앞/뒤 수식어, 파일명 형식, 확장자(mp4/mkv/mov/ts), 대상별 하위 폴더 |
| 일반 | Windows 시작 시 자동 실행, 시작 시 버퍼 자동 시작, 알림/효과음, FFmpeg 경로·자동 다운로드, 녹화 우선순위 |

### 파일명 형식 토큰
`{prefix}` `{suffix}` 앞/뒤 수식어 · `{target}` 게임/창 이름 · `{date}` 2026-12-06 · `{time}` 21-30-15 ·
`{datetime}` 20261206_213015 · `{yyyy}` `{MM}` `{dd}` `{HH}` `{mm}` `{ss}` `{ms}` · `{count}` 저장 번호 · `{length}` 길이 · `{encoder}` 인코더

- 예: `{prefix}_{target}_{date}_{time}{suffix}` → `Replay_VALORANT_2026-12-06_21-30-15.mp4`
- `/`를 넣으면 하위 폴더: `{date}/{prefix}_{time}` → `2026-12-06\Replay_21-30-15.mp4`
- 형식에 `{prefix}`/`{suffix}`가 없어도 수식어를 입력하면 앞/뒤에 자동으로 붙습니다.

## 🛠️ 직접 빌드

**필요한 것**: .NET SDK 6 이상 (대상은 .NET Framework 4.8, 참조 어셈블리는 NuGet으로 자동으로 받음)

```powershell
git clone https://github.com/kgy9948/Rewynd.git
```
```powershell
cd Rewynd
```
```powershell
dotnet build -c Release
```

- 결과물: `bin\Release\net48\Rewynd.exe` (+ `.exe.config`). Windows에서는 `build.bat`도 됩니다.
- 실행하려면 같은 폴더에 `ffmpeg.exe`(8.1 이상, `gfxcapture` 포함)를 두거나 설정 › 일반 › **자동 다운로드**를 누르세요.
- 설정 파일: `%APPDATA%\Rewynd\settings.json` · 로그: `%LOCALAPPDATA%\Rewynd\renow.log` (exe 옆에 `portable.txt`를 두면 둘 다 exe 옆 `data` 폴더)
- 프로젝트 파일 이름(`ReplayLite.csproj`)은 옛 이름 그대로지만 결과물 이름은 `Rewynd.exe`입니다.

### 자동 클립 시험

게임 없이 돌릴 수 있습니다. 게임별 메시지 표본과 출처는 [tests/samples.md](tests/samples.md) 에 있습니다.

```
dotnet build tests -c Release
tests\bin\Release\net48\ReNowTests.exe
```

영상을 만들고 자르는 시험은 환경 변수 `REAL_FFMPEG` 에 ffmpeg.exe 경로를 넣으면 함께 돌아갑니다 (만든 영상과 소리만 씁니다).

## ❓ 문제 해결

- **검은 화면 / 캡처 시작 실패** → 관리자 권한으로 재시작. 일부 안티치트 게임은 캡처 자체를 막습니다.
- **GPU 직결 실패** → 자동으로 호환 모드(GPU→RAM 내려받기)로 다시 시도합니다. 노트북에서 게임이 외장 GPU, 화면이 내장 GPU에 연결된 경우 흔히 일어납니다.
- **녹화가 끊김** → 일반 탭의 녹화 우선순위를 '높음'으로, 또는 인코딩 프리셋을 '성능 우선'으로.
- **단축키가 안 먹힘** → 다른 프로그램(예: GeForce Experience의 Alt+F10)이 이미 쓰는 조합일 수 있습니다. 다른 조합을 지정하세요.
- 자세한 원인은 로그 파일의 FFmpeg 메시지를 확인하세요.

## 📝 참고

- 창이 최소화되어 있으면 Windows가 새 화면을 주지 않으므로 그동안은 영상이 멈춘 채로 기록됩니다.
- 리플레이 시작 지점은 키프레임(2초 간격)에 맞춰지므로 설정보다 최대 2초 길게 저장될 수 있습니다.
- FFmpeg 최신 master 빌드(자동 다운로드 버전 포함)는 화면 변화가 없을 때도 프레임을 반복해 일정한 프레임레이트를 유지합니다(`dup_frames`). 지원 여부는 자동으로 감지합니다.

---

## 🌐 English

**Rewynd** is an instant-replay recorder for Windows 10/11, the OBS *replay buffer* on its own.
It sits in the tray, keeps the last N seconds of encoded video in a RAM ring buffer (no disk writes), and saves them with a hotkey
using `ffmpeg -c copy` (no re-encode). It can also record from start to finish with pause and resume (`Ctrl+Alt+F11` / `Ctrl+Alt+F12`), reusing the same encoded stream. Capture uses Windows.Graphics.Capture through FFmpeg's `gfxcapture`, encoding goes straight
to NVENC / AMF / QSV (x264 fallback), audio is WASAPI loopback + mic. Extras: game auto-detect, auto clips for League of Legends, CS2, Dota 2, Rocket League and F1 (many more games are included as experimental and are off by default; mods can request clips through `POST /api/event`),
a clip library with trimming and Discord webhook upload, a quick-share editor (multi-part cuts, screen crop, ready-made exports for Discord, KakaoTalk, YouTube/Shorts, Instagram Reels, TikTok, X and GIF), recording presets (built-in and your own), a live mic meter, a hotkey overlay panel over your game (status, save, recent clips, mixer, quick settings, quit/restart; blur/dim/black backdrop; off by default), save notifications in 9 positions and 4 styles that never show up in recordings, a local API for the TapDeck tablet companion, 12 window themes.
Since 1.2.0: a screenshot hotkey (last frame of the buffer), save delay, mic push-to-talk / push-to-mute, storage management (old clips to the Recycle Bin) and a Labs page with experimental features (all off by default). Since 1.3.0 Labs also has opt-in system tuning (FFmpeg on the high-performance GPU, 1 ms timer for background apps on Windows 11, MMCSS priority for recording audio) with a warning dialog, an exact backup/restore of the original registry values and an 'Undo all' button.
Since 1.12.0: rewind and pick (lay the buffer out as a strip and save only the part you want, or hold it with `Ctrl+Alt+F5` and pick later), an instant replay window over the game (`Ctrl+Alt+F6`, never takes focus, never recorded), clip notes and color labels, an event line per session, stories made from a session's clips, two views matched by sound, and two more Labs features (sound cue, cut quiet parts).
The UI is Korean with an English translation table (`src/i18n_en.tsv`).

Build: `dotnet build -c Release` (.NET SDK 6+) → `bin\Release\net48\Rewynd.exe`; put `ffmpeg.exe` 8.1+ next to it or use the built-in downloader.

---

## 📄 라이선스 · License

[MIT](LICENSE) · OBS, League of Legends, Discord는 각 소유자의 상표입니다. 이 프로젝트는 그들과 관련이 없습니다.
