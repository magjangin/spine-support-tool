# Spine Support Tool (`AGENTS.md`)

Muse Dash(Unity/Il2Cpp)의 `gamescene_*.bundle` 추출, `spine-hwa`(`sv-cli.exe` / `SpineViewer.exe`) Spine 3.8 배치 렌더(`frame`/`sheet`/`frames`/`info` 및 레시피 재렌더), BMS 커스텀 차트 에디터 노트 스킨 동기화를 원클릭 자동화하는 `.NET 10.0` + `Avalonia 12.2.2` 데스크톱 도구(`v1.2.3`).

- **대상 게임/환경:** `H:\muse dash hwa` (`MuseDash_Data\StreamingAssets\aa\StandaloneWindows64\gamescene_*.bundle`, Steam 다운그레이드 및 `.acf` 자동 업데이트 차단 환경 준수)
- **연동 도구:** `spine-hwa` (`H:\source\repos\spine hwa`, Spine 3.8.99 C++ 런타임 직결 Rust 뷰어/CLI `sv-cli.exe`), `AssetStudioModCLI` v0.19.0 (`H:\AssetStudioMod.v0.19.0\cli\AssetStudioModCLI_net9_win64\AssetStudioModCLI.exe`)
- **외부 API:** `SpineHwaService.Install.cs`에서 **GitHub Releases API**(`https://api.github.com/repos/{owner}/{repo}/releases/latest`)로 최신 릴리즈를 조회·다운로드한다.

---

## 상시 불변식 (Always-On Invariants)
1. **Spine `--scale 0.5` & BMS 분류 규칙:** 원본 스켈레톤은 인게임/Spine Pro 기준(0.5 배율)의 2배이므로 렌더 시 `--scale 0.5` 필수. `BmsSyncService`는 `장면NN\NNMM\`(`01~03` 보스는 `장면NN\보스\NNMM\`)로 증분 동기화(크기+수정시각 동일 시 스킵)하며 소스/대상 폴더 포함 관계면 거부.
2. **`sv-cli --batch` 상주 워커 & 증분 매니페스트:** `SpineHwaService.RenderAsync`는 `UseBatchWorker=true`일 때 스켈레톤 목록을 병렬 버킷(`AppConfig.MaxParallelJobs`, `0`=코어/2, `1~6`)으로 나눠 `sv-cli <cmd> <root> --root <root> --out <out> ... --batch`에 **UTF-8 No BOM** stdin으로 전달한다(크래시 시 해당 입력만 스킵 기록 후 새 워커 재개, 구버전 `sv-cli`는 단일 실행 + `HiddenDesktop` 폴백). `SkipUpToDate=true`일 때는 `<out>\.spine-render-manifest.json`으로 옵션 지문·원본/아틀라스 mtime·출력 파일을 검증해 변경 없는 스켈레톤을 건너뛴다.
3. **고급 렌더(`frame`/`sheet`/`frames`/`info`) & 레시피(`RecipeService`):** `RenderOptions`는 `sheet` 모드에서 `--no-sheet-crop`/`--no-json`, `frame`/`frames` 모드에서 `--no-crop`을 구분한다. `sv-cli` 도움말은 무인자 호출(`Array.Empty<string>()`)로 조회한다. `RecipeService`는 `entries` / 배열 JSON(`time` 숫자·문자열 혼용)과 `pair=true`(`_air`↔`_road`) 확장을 지원한다.
4. **번들 평탄화 & 프로세스 트리 정리:** `AssetStudioModCLI` 추출 직후 `TextAsset\`·`Texture2D\`를 `장면NN\원본`으로 평탄화하고 빈 폴더 삭제. 모든 외부 CLI는 `ProcessRunner`로 실행(`sv-cli` UTF-8 No BOM, AssetStudio/PowerShell 시스템 기본 인코딩)하며 취소·창 종료 시 `Kill(entireProcessTree)` 동기 등록으로 즉시 정리.
5. **UI 스레드 비차단 & 설정 원자적 저장:** 서비스는 `ConfigureAwait(false)` + 스레드 풀에서 실행하고 로그·진행률은 `ConcurrentQueue` + `DispatcherTimer` 100ms 틱(1,000줄 링 버퍼, 줄당 2,000자 캡)으로 스로틀. `appsettings.json`은 임시 파일 교체로 원자적 저장하고 손상 시 `.bak` 백업.
6. **단일 EXE 릴리즈 & 버전 동기화:** `SpineSupportTool-v<버전>-win-x64.zip`에는 `publish\SpineSupportTool.exe`만 포함(`.pdb` 및 빈 `appsettings.json` 제외). 버전 변경 시 `SpineSupportTool.csproj` `<Version>`과 `MainWindow.axaml` 헤더 동시 갱신.

---

## 빌드 · 실행 · 검증 명령
```powershell
# 단위 테스트 실행
dotnet test SpineSupportTool.slnx

# 디버그 빌드
dotnet build SpineSupportTool\SpineSupportTool.csproj

# 단독 실행 Self-Contained SingleFile 릴리즈 배포 (publish\SpineSupportTool.exe)
dotnet publish SpineSupportTool\SpineSupportTool.csproj -c Release -o publish
```
- **회귀 검증:** `SpineSupportTool.Tests`(xUnit) 단위 테스트 + `H:\muse dash hwa` / `장면01` 실에셋 기반 배치(`--batch` vs 단일 실행 PNG SHA-256 동일성), 증분 스킵, `sheet`/`frames`/`info`, 레시피(`ln01.json`, `ln03.json`) 및 BMS `diff -rq` 비교.
- **릴리즈 배포:** `gh release create v<버전> SpineSupportTool-v<버전>-win-x64.zip --target main --notes-file <노트>` (업로드 전 임시 폴더 압축 해제 후 실행·창 표시 확인).

---

## 상세 문서 라우팅 (`docs/`)
| 작업 영역 | 문서 | 포함 내용 |
|---|---|---|
| 파이프라인·모듈·sv-cli 규약 | [docs/pipeline-and-architecture.md](docs/pipeline-and-architecture.md) | 타깃 환경, `--scale 0.5`·평탄화·BMS 구조화 Rationale, `Services/*` 모듈, `sv-cli` JSON/종료코드 규약 |
| 성능 최적화·구조 개선·실패 사례 | [docs/optimization-and-dead-ends.md](docs/optimization-and-dead-ends.md) | v1.1 병목 실측표, UI 스로틀/`ProcessRunner`/`RunTaskAsync`/`HiddenDesktop` 상세, Dead Ends 5건 |
| 빌드·회귀 테스트·릴리즈 | [docs/build-test-release.md](docs/build-test-release.md) | `dotnet build`/`publish` 산출물 경로, 콘솔 하네스 `diff -rq` 검증 환경, 단일 EXE ZIP 패키징 규칙 |

## 화면 모양 (2026-12-23)

- `Styles/Hwa.axaml`은 도구 31곳이 함께 쓰는 공통 모양이다(버튼·탭 크기, 카드, 순서 번호, 빈 목록 안내). **이 저장소에서만 고치지 말 것.** 이 도구에만 필요한 모양은 `App.axaml`이나 화면 파일에 둔다. 강조색과 바탕색은 `App.axaml`의 `FluentTheme.Palettes`에 있다.
- 빈 목록에는 다음에 할 일을 적는다(`StackPanel Classes="empty"`). 목록 항목 수 바인딩은 `IsVisible="{Binding !#목록이름.ItemCount}"`.
- 화면 확인은 Avalonia.Headless로 실제 앱을 창 없이 띄워 그림으로 뽑아서 했다(어두운 테마). 마우스로 직접 눌러 보는 실기는 하지 않았다.

## 성능 (2026-12-31)

- `_bundles`·`_recipeEntries`를 `AvaloniaList<T>`로 전환해 번들 새로고침·레시피 로드/복원/선택 삭제 시 단건 `Add`/`Remove` 이벤트 폭주를 벌크(`AddRange`) 갱신으로 줄였다.
- `RefreshBundlesAsync()`가 `BundleExtractorService.ScanBundles()`를 스레드 풀에서 실행하도록 바꿔 HDD 폴더 스캔 중 UI 스레드 차단을 제거하고 재진입(`_isScanningBundles`)·종료(`_isClosing`) 가드를 추가했다.
