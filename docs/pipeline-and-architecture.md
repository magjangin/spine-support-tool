# 파이프라인 아키텍처 및 모듈 구성

## 1. 프로젝트 개요 및 타깃 환경
- **프로젝트명:** Spine Support Tool (`v1.1.0`, `.NET 10.0` WinExe + `Avalonia 12.1.3`)
- **목적:** 뮤즈대쉬(Muse Dash)의 `gamescene_*.bundle` 에셋 번들 추출, `spine-hwa` (`SpineViewer.exe` / `sv-cli.exe`)를 통한 Spine 3.8 몬스터/노트 배치 렌더링, BMS 커스텀 차트 에디터 노트 스킨 규격 동기화를 원클릭으로 지원하는 Avalonia UI 데스크톱 도구.
- **대상 게임:** Muse Dash (Unity / Il2Cpp)
  - 게임 경로: `H:\muse dash hwa` (또는 사용자 환경 커스텀 지정)
  - 에셋 번들 경로: `MuseDash_Data\StreamingAssets\aa\StandaloneWindows64\gamescene_*.bundle`
  - Steam Build ID / 버전 관리: Steam 다운그레이드 및 `.acf` 자동 업데이트 차단 환경 준수.
- **핵심 연동 도구:**
  - `spine-hwa` (`H:\source\repos\spine hwa`): Spine 3.8.99 C++ 공식 런타임 직결 Rust 고속 뷰어 및 헤드리스 배치 렌더러 CLI (`sv-cli.exe`)
  - `AssetStudioModCLI` (`H:\AssetStudioMod.v0.19.0\cli\AssetStudioModCLI_net9_win64\AssetStudioModCLI.exe`): Unity 번들에서 TextAsset(`.skel`, `.atlas`)과 Texture2D(`PNG`) 고속 추출

---

## 2. 설계 의도 & 파이프라인 Rationale
1. **분절된 작업 흐름의 단일 GUI 통합**:
   - 기존에는 ① AssetStudio 수동 번들 언팩 -> ② `gamescene_추출`로 복사 -> ③ 콘솔 명령어로 `sv-cli` 옵션 타이핑 -> ④ 렌더된 몬스터 이미지를 BMS 에디터 각 폴더(`장면01/0105/0105_air.png`)로 수동 분류하는 번거로운 수작업이 반복됨.
   - `Spine Support Tool`은 이 전체 흐름을 탭 단위 워크플로우로 자동화하여 마우스 클릭 몇 번으로 최종 BMS 노트 스킨까지 생성되도록 함.
2. **Spine 3.8 스케일 0.5 표준화 Rationale**:
   - 뮤즈대쉬 원본 Spine 스켈레톤은 인게임 표시 및 Spine Pro 에디터 기준(0.5 배율)의 2배 크기로 되어 있음.
   - 따라서 몬스터 렌더 시 `--scale 0.5`가 적용되어야 인게임 및 BMS 에디터의 표준 크기와 정확히 픽셀 단위로 일치함.
3. **에셋 번들 평탄화(Flatten) 메커니즘**:
   - AssetStudio 추출 시 `TextAsset\`과 `Texture2D\`로 폴더가 분리되는 문제가 있음.
   - `BundleExtractorService`가 추출 직후 동일 폴더(`장면NN\원본`)로 파일들을 자동 이동시켜 `sv-cli`가 스켈레톤과 아틀라스를 즉시 1:1 매칭할 수 있도록 구성.
   - 파일 이동 후 빈 디렉터리는 자동으로 안전하게 정리(삭제)하여 디스크 오염 방지.
4. **BMS 에디터 규격 자동 구조화**:
   - 렌더된 `0105_air.png`, `0105_road.png` 등을 파일명의 장면 번호(01)와 몬스터 코드(0105)로 파싱하여 `장면01\0105\` 폴더로 자동 분류.
   - `0101~0103`번 보스 기물은 `장면01\보스\0101\` 구조로 자동 배치.

---

## 3. 핵심 모듈 구성
- **`Services/ServiceBase.cs`**: `LogReceived` / `ProgressChanged` 이벤트 공통 베이스. 이벤트는 백그라운드 스레드에서 발생할 수 있음.
- **`Services/ProcessRunner.cs`**: 외부 프로세스 실행 공통 헬퍼(출력 수집, 취소 시 트리 종료, 타임아웃, 출력 인코딩). `sv-cli`는 UTF-8, `AssetStudio`/PowerShell은 시스템 기본 인코딩 사용.
- **`Services/HiddenDesktop.cs`**: `sv-cli` 실행 시 Windows eframe 검은 창 표시 및 포커스 탈취를 막기 위해 비표시 데스크톱(`CreateDesktopW`)에서 프로세스를 실행.
- **`Services/SpineHwaService.cs`**:
  - `SpineViewer.exe` / `sv-cli.exe` 상태 감지 및 실행, `--help` 테스트(10초 타임아웃)
  - GitHub (`magjangin/spine-hwa`) 최신 릴리즈 ZIP 다운로드(1% 단위 진행률) 및 설치
  - 로컬 `dist.ps1` 파워셸 스크립트를 통한 Rust 소스 릴리즈 컴파일
  - 배치 렌더: 스켈레톤(`.skel`/`.json`)마다 `sv-cli frame <파일> --root <입력루트> --skin all --scale 0.5 --out <out>` 병렬 실행, 마지막 줄 JSON(`{ok,count,results,skipped}`)을 `ParseCliSummary`로 요약
- **`Services/BundleExtractorService.cs`**:
  - `StreamingAssets` 내 `gamescene_*.bundle` 자동 탐색
  - `AssetStudioModCLI`로 장면 태그 단위 병렬 추출, 폴더 평탄화 및 빈 폴더 자동 정리
- **`Services/BmsSyncService.cs`**:
  - 렌더 PNG를 BMS 노트 스킨 트리(`장면NN\NNMM\`, `01~03`번은 `장면NN\보스\NNMM\`)로 증분 동기화. 소스/대상 폴더가 포함 관계면 거부.
- **`Services/ConfigService.cs`**: `appsettings.json`(실행 파일 옆) 로드/원자적 저장, 손상 시 `.bak` 백업.

---

## 4. `sv-cli` 연동 규약 (`spine-hwa` `crates/spine-viewer-core/src/headless.rs` 기준)
- 폴더 입력 시 하위 `.skel`/`.json`을 재귀 수집하고, 2개 이상이면 자기 자신을 스켈레톤마다 자식 프로세스로 **순차** 실행(크래시 격리).
- 진행 로그 없이 **마지막 줄에 JSON 한 덩어리**만 stdout으로 출력. 성공 시 종료 코드 `0`, `ok:false`면 `1`.
- 출력 경로는 `--root` 기준 상대 폴더 구조를 `--out` 아래에 그대로 따라감. 파일명: 스킨 있으면 `{stem}__{skin}.png`, 없으면 `{stem}.png`.
- 사용법(USAGE)은 stderr로 출력.
