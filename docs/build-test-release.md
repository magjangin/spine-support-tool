[한국어](build-test-release.md) · [English](../docs-en/build-test-release.md) · [日本語](../docs-ja/build-test-release.md) · [简体中文](../docs-zh-CN/build-test-release.md)

# 빌드, 회귀 검증 및 릴리즈 패키징

## 1. 빌드 및 산출물 위치
```powershell
# 디버그 빌드
dotnet build SpineSupportTool\SpineSupportTool.csproj

# 단독 실행 Self-Contained SingleFile 릴리즈 배포
dotnet publish SpineSupportTool\SpineSupportTool.csproj -c Release -o publish
```
- **단일 독립 실행 파일 위치:** `h:\source\repos\spine support tool\publish\SpineSupportTool.exe` (Self-Contained, `PublishSingleFile`, `PublishReadyToRun`)

---

## 2. 성능/회귀 검증 방법
- 서비스(`Models/`, `Services/`)는 Avalonia 의존성이 없으므로, 콘솔 하네스 프로젝트에서 `<Compile Include="...\Services\*.cs" />`로 링크해 실제 번들로 추출→렌더→BMS 동기화를 돌리고 이전 버전 출력과 `diff -rq`로 비교한다.
- **실측 환경:**
  - 게임 경로: `H:\muse dash hwa`
  - 번들 추출기: `AssetStudioModCLI` v0.19.0 (`H:\AssetStudioMod.v0.19.0\cli\AssetStudioModCLI_net9_win64\AssetStudioModCLI.exe`)
  - 렌더러: `H:\source\repos\spine hwa\bin\sv-cli.exe`

---

## 3. 릴리즈 패키징 및 배포 절차 (v1.1.0~)
- **ZIP 패키징 규격:** ZIP에는 `publish\SpineSupportTool.exe` **하나만** 넣는다: `SpineSupportTool-v<버전>-win-x64.zip` (약 56MB).
  - *참고 (v1.0.0 교훈):* v1.0.0은 네이티브 `.pdb`(약 100MB)와 경로가 모두 빈 `appsettings.json`까지 포함했었음. 설정 파일이 없으면 첫 실행 시 문서 폴더 기준 기본 경로로 생성되므로 ZIP에 넣지 않는다.
- **버전 동기화:** 버전은 `SpineSupportTool.csproj`의 `<Version>`과 `MainWindow.axaml` 헤더 문구를 함께 올린다.
- **GitHub 릴리즈 배포:**
  ```powershell
  gh release create v<버전> <zip> --target main --notes-file <노트>
  ```
  - 배포 전 ZIP을 임시 폴더에 풀어 실행 및 창 표시를 확인한다.
