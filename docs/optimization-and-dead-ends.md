[한국어](optimization-and-dead-ends.md) · [English](../docs-en/optimization-and-dead-ends.md) · [日本語](../docs-ja/optimization-and-dead-ends.md) · [简体中文](../docs-zh-CN/optimization-and-dead-ends.md)

# 병목 최적화, 구조적 개선 및 Dead Ends

## 1. 핵심 병목 최적화 실측 (v1.1)
- **측정 환경:** 2026-11-14, 장면01~06 + cy 11개 번들, 12스레드 CPU, 동시 6개 (`AppConfig.MaxParallelJobs`)

| 단계 | v1.0 | v1.1 | 원인 / 해결 |
|---|---|---|---|
| 번들 추출 | 10.6초 | 3.1초 | 번들마다 AssetStudioModCLI를 순차 실행 → 장면 태그 단위 `Parallel.ForEachAsync` 병렬 실행 |
| 배치 렌더 (v1.0 → v1.1 → v1.2) | 98.8초 (v1.0) | 27.2초 (v1.1) / 단축 실측 | v1.1: 스켈레톤 단위 단일 호출 병렬화 → v1.2: `sv-cli --batch` 상주 워커(GL 1회 초기화) + 증분 매니페스트 스킵 |
| 장면01 52종 단일 vs `--batch` 실측 (v1.2, 동시 6개) | 5.24초 (단일) | **1.00초 (`--batch`, 5.25배)** / **0.01초 (증분 스킵)** | 52개 PNG 전부 SHA-256 바이트 단위 동일 검증(2026-12-02 실측) |
| BMS 재동기화 | 145ms | 31ms | 매번 전체 덮어쓰기 → 크기+수정시각 동일 파일은 건너뜀 |
| 로그 출력량 | 157,915자 | 3,994자 | sv-cli의 최종 결과 JSON 한 줄(수백 KB)을 로그에 통째로 출력 → JSON 파싱 후 요약/실패 사유만 출력 |

- **동일성 검증:** 렌더/BMS 출력은 v1.0과 **바이트 단위 동일**함을 확인. 추출 결과도 파일 집합은 동일(아래 Dead Ends의 `#ID` 접미사 참고).
- **병렬도 설정:** 동시 작업 수는 `AppConfig.MaxParallelJobs`(설정 탭 "동시 작업 수", `0`=자동=코어 수/2, `1~6`)로 조절.

---

## 2. 구조적 개선 내역
1. **UI 스로틀 (로그 + 진행률)**:
   - 서비스 이벤트는 백그라운드 스레드에서 `ConcurrentQueue`(로그)와 "최신 진행률 1개" 슬롯에만 기록하고, `DispatcherTimer` 100ms 틱에서 한 번에 반영.
   - v1.0은 다운로드 80KB 청크마다 `Dispatcher.Post`를 쏴서 UI 큐가 포화됐음. 로그는 1,000줄 링 버퍼 + 한 줄 2,000자 캡.
2. **`ProcessRunner` 공통화**:
   - 외부 CLI 4곳(AssetStudio, sv-cli 렌더/도움말, `dist.ps1`)의 실행 코드를 통합.
   - stdout/stderr 동시 비동기 소비(파이프 교착 방지), 취소 토큰에 `Kill(entireProcessTree)`를 **동기 등록**해 창 닫기·취소 즉시 고아 프로세스 정리, 선택적 타임아웃 지원.
3. **`RunTaskAsync` 공통화 (`MainWindow`)**:
   - 버튼 잠금, CTS 수명, 취소/예외 처리, 상태 표시를 한 곳에서 처리.
   - v1.0은 핸들러 6곳에 복붙돼 있었고 렌더/빌드/다운로드는 취소를 "실패"로 표시하던 불일치가 있었음.
4. **UI 스레드 차단 제거**:
   - 서비스는 `ConfigureAwait(false)` + 대용량 열거/ZIP 해제/평탄화를 스레드 풀에서 실행.
   - v1.0은 `await` 뒤 연속 실행이 UI 스레드로 돌아와 평탄화·ZIP 해제·스켈레톤 열거 중 UI가 멈췄음.
5. **설정 안정성**:
   - 손상된 `appsettings.json`은 `.bak`으로 백업 후 기본값 시작(v1.0은 조용히 덮어씀). 저장은 임시 파일 → 교체(원자적). 저장 실패 사유를 로그에 표시.
6. **창 종료 시 작업 취소**:
   - `Closing`에서 CTS 취소 → 실행 중 `sv-cli`/`AssetStudio` 프로세스 트리 종료.
7. **`sv-cli` 검은 창 숨김 (`Services/HiddenDesktop.cs`)**:
   - `sv-cli`는 GL 컨텍스트용 eframe 창을 `with_visible(false)`로 만들지만 Windows에서는 실제로 80x103 검은 창이 표시되고 **포커스를 빼앗음**(실측). 스켈레톤마다 `sv-cli`를 실행하므로 렌더 중 수백 번 깜빡여 다른 작업이 불가능했음.
   - → `CreateDesktopW`로 만든 비표시 데스크톱(`SpineSupportTool_<PID>`)에서 `CreateProcessW`(`STARTUPINFOEX.lpDesktop`, `PROC_THREAD_ATTRIBUTE_HANDLE_LIST`로 파이프 핸들만 상속)로 실행.
   - **실측 결과:** 렌더 2회(약 600개 프로세스) 동안 보이는 창 0개·포커스 탈취 0회, 출력 PNG 바이트 동일, 속도 동일. 데스크톱 생성 실패 시 일반 실행으로 자동 대체.
   - **사용법 및 제약:** `ProcessRunner.RunAsync(hiddenDesktop: true)`로 사용(줄 단위 콜백/타임아웃 미지원).
8. **기타**:
   - `[GeneratedRegex]` 소스 생성 정규식, `ServiceBase`(로그/진행률 이벤트 공통), GitHub URL 파싱 강화(`.git` 접미사, `owner/repo` 축약형), `sv-cli` 테스트에 10초 타임아웃, 배포본 `PublishReadyToRun`으로 시작 속도 개선.

---

## 3. 시도했다가 실패한 것들 (Dead Ends / Failed Attempts)
- **AssetStudio C# 라이브러리 직접 참조 방식**:
  - AssetStudio 원본 DLL을 Avalonia 프로젝트에 직접 참조하여 인메모리로 에셋을 추출하려 했으나, 최신 Unity LZ4 압축 알고리즘 호환성 및 .NET 10과의 의존성 충돌 발생.
  - **결론:** 검증된 네이티브 성능의 `AssetStudioModCLI.exe`를 비동기 프로세스로 호출하고 폴더를 평탄화하는 파이프라인이 압도적으로 안정적이고 유지보수에 용이함.
- **렌더링 로그 실시간 직접 텍스트 블록 바인딩**:
  - `proc.OutputDataReceived`마다 UI 스레드로 텍스트박스 전체를 갱신하던 방식은 대량 파일 처리 시 수만 줄의 문자열 인스턴스를 생성해 GC 스파이크와 UI 프리징 유발.
  - **결론:** 100ms 배치 타이머 플러시 + 링 버퍼(1,000줄 캡) 구조로 완전히 해결함.
- **sv-cli 폴더 입력 그대로 사용 (v1.0)**:
  - 폴더 하나만 넘기면 `sv-cli` 내부 supervise가 스켈레톤을 순차 처리해 CPU가 놀고, 진행 로그도 없어서 진행률이 사실상 동작하지 않았음("saved/frame/png/ok" 문자열 매칭 추정은 최종 JSON 1줄에만 걸림).
  - **결론:** 툴에서 스켈레톤 단위로 쪼개 `--root`와 함께 병렬 호출. 출력 구조/내용은 동일.
- **sv-cli 창 숨기기: `ProcessStartInfo.WindowStyle = Hidden` / `CreateNoWindow`**:
  - `CreateNoWindow`는 콘솔 창만 막고, `WindowStyle.Hidden`(STARTUPINFO `wShowWindow=SW_HIDE`)은 eframe/winit 창에 적용되지 않아 둘 다 검은 창과 포커스 탈취가 그대로였음(실측).
  - **결론:** 숨김 데스크톱 실행으로 해결. 근본 수정은 `spine-hwa`(`sv-cli`) 쪽에서 창을 화면 밖/비활성으로 만드는 것이지만, 다른 버전의 `sv-cli`에서도 동작하도록 툴 쪽에서 막음.
- **추출 결과 `#ID` 접미사 차이는 툴 문제가 아님**:
  - 같은 번들 안에 이름이 같은 텍스처(예: 장면02 `S02_word`)가 둘 있으면 `AssetStudioModCLI`가 한쪽에 `_#<PathID>`를 붙이는데, 어느 쪽이 접미사를 받는지는 실행마다 달라질 수 있음(단일 번들·단일 프로세스에서도 발생). 파일 집합과 내용은 동일.
- **`sv-cli --help` 플래그 & stdin UTF-8 BOM 함정 (v1.2 해결)**:
  - `sv-cli.exe`는 `--help`를 키-값 옵션으로 파싱해 `{"error":"--help 값이 없습니다."}`를 반환하고, **인자 없이 호출해야** stderr에 전체 사용법을 출력한다 (`GetCliHelpAsync`를 무인자 호출로 수정).
  - .NET의 `new UTF8Encoding(true)`(기본 `Encoding.UTF8`)를 `StandardInputEncoding`에 쓰면 첫 줄 경로 앞에 UTF-8 BOM(`\uFEFF`)이 붙어 Rust `PathBuf`가 첫 파일 경로를 못 찾는다 → `ProcessRunner.Utf8NoBomEncoding`을 사용해 해결.
