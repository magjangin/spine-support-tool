# Spine Support Tool (`AGENTS.md`)

Muse Dash(Unity/Il2Cpp)의 `gamescene_*.bundle` 추출, `spine-hwa`(`sv-cli.exe` / `SpineViewer.exe`) Spine 3.8 배치 렌더, BMS 커스텀 차트 에디터 노트 스킨 동기화를 원클릭 자동화하는 `.NET 10.0` + `Avalonia 12.1.3` 데스크톱 도구(`v1.1.0`).

- **대상 게임/환경:** `H:\muse dash hwa` (`MuseDash_Data\StreamingAssets\aa\StandaloneWindows64\gamescene_*.bundle`, Steam 다운그레이드 및 `.acf` 자동 업데이트 차단 환경 준수)
- **연동 도구:** `spine-hwa` (`H:\source\repos\spine hwa`, Spine 3.8.99 C++ 런타임 직결 Rust 뷰어/CLI `sv-cli.exe`), `AssetStudioModCLI` v0.19.0 (`H:\AssetStudioMod.v0.19.0\cli\AssetStudioModCLI_net9_win64\AssetStudioModCLI.exe`)

---

## 상시 불변식 (Always-On Invariants)
1. **Spine `--scale 0.5` & BMS 분류 규칙:** 원본 스켈레톤은 인게임/Spine Pro 기준(0.5 배율)의 2배이므로 렌더 시 `--scale 0.5` 필수. `BmsSyncService`는 `장면NN\NNMM\`(`01~03` 보스는 `장면NN\보스\NNMM\`)로 증분 동기화(크기+수정시각 동일 시 스킵)하며 소스/대상 폴더 포함 관계면 거부.
2. **스켈레톤 병렬 호출 & 숨김 데스크톱:** `sv-cli frame <폴더>`는 내부 순차 supervise이므로 툴이 스켈레톤 단위로 `sv-cli frame <파일> --root <입력루트>`를 직접 병렬 실행(`AppConfig.MaxParallelJobs`, `0`=코어/2, `1~6`). Windows eframe 검은 창·포커스 탈취 차단을 위해 `HiddenDesktop`(`CreateDesktopW`)에서 실행(줄 단위 콜백·타임아웃 미지원, 실패 시 일반 실행 폴백).
3. **번들 평탄화 & 프로세스 트리 정리:** `AssetStudioModCLI` 추출 직후 `TextAsset\`·`Texture2D\`를 `장면NN\원본`으로 평탄화하고 빈 폴더 삭제. 모든 외부 CLI는 `ProcessRunner`로 실행(`sv-cli` UTF-8, AssetStudio/PowerShell 시스템 기본 인코딩)하며 취소·창 종료 시 `Kill(entireProcessTree)` 동기 등록으로 즉시 정리.
4. **UI 스레드 비차단 & 설정 원자적 저장:** 서비스는 `ConfigureAwait(false)` + 스레드 풀에서 실행하고 로그·진행률은 `ConcurrentQueue` + `DispatcherTimer` 100ms 틱(1,000줄 링 버퍼, 줄당 2,000자 캡)으로 스로틀. `appsettings.json`은 임시 파일 교체로 원자적 저장하고 손상 시 `.bak` 백업.
5. **단일 EXE 릴리즈 & 버전 동기화:** `SpineSupportTool-v<버전>-win-x64.zip`에는 `publish\SpineSupportTool.exe`만 포함(`.pdb` 및 빈 `appsettings.json` 제외). 버전 변경 시 `SpineSupportTool.csproj` `<Version>`과 `MainWindow.axaml` 헤더 동시 갱신.

---

## 빌드 · 실행 · 검증 명령
```powershell
# 디버그 빌드
dotnet build SpineSupportTool\SpineSupportTool.csproj

# 단독 실행 Self-Contained SingleFile 릴리즈 배포 (publish\SpineSupportTool.exe)
dotnet publish SpineSupportTool\SpineSupportTool.csproj -c Release -o publish
```
- **회귀 검증:** `Models/`, `Services/`는 Avalonia 비의존이므로 콘솔 하네스에 `<Compile Include="...\Services\*.cs" />`로 링크해 `H:\muse dash hwa` 실번들로 추출→렌더→BMS 동기화 후 `diff -rq` 비교.
- **릴리즈 배포:** `gh release create v<버전> SpineSupportTool-v<버전>-win-x64.zip --target main --notes-file <노트>` (업로드 전 임시 폴더 압축 해제 후 실행·창 표시 확인).

---

## 상세 문서 라우팅 (`docs/`)
| 작업 영역 | 문서 | 포함 내용 |
|---|---|---|
| 파이프라인·모듈·sv-cli 규약 | [docs/pipeline-and-architecture.md](docs/pipeline-and-architecture.md) | 타깃 환경, `--scale 0.5`·평탄화·BMS 구조화 Rationale, `Services/*` 모듈, `sv-cli` JSON/종료코드 규약 |
| 성능 최적화·구조 개선·실패 사례 | [docs/optimization-and-dead-ends.md](docs/optimization-and-dead-ends.md) | v1.1 병목 실측표, UI 스로틀/`ProcessRunner`/`RunTaskAsync`/`HiddenDesktop` 상세, Dead Ends 5건 |
| 빌드·회귀 테스트·릴리즈 | [docs/build-test-release.md](docs/build-test-release.md) | `dotnet build`/`publish` 산출물 경로, 콘솔 하네스 `diff -rq` 검증 환경, 단일 EXE ZIP 패키징 규칙 |
