[한국어](README.md) · [English](README.en.md) · [日本語](README.ja.md) · [简体中文](README.zh-CN.md)

# Spine Support Tool (뮤즈대쉬 & Spine 3.8 자동화 워크스테이션)

> **뮤즈대쉬 `gamescene` 에셋 번들 추출부터 Spine 3.8 몬스터/노트 배치 렌더링, BMS 커스텀 차트 에디터 노트 스킨 규격 동기화까지 원클릭으로 처리하는 Avalonia UI 데스크톱 도구**

[![GitHub Release](https://img.shields.io/github/v/release/magjangin/spine-support-tool?color=purple)](https://github.com/magjangin/spine-support-tool/releases)
[![Platform](https://img.shields.io/badge/Platform-Windows_x64-blue.svg)](https://github.com/magjangin/spine-support-tool)
[![Target Framework](https://img.shields.io/badge/.NET-10.0-512bd4.svg)](https://dotnet.microsoft.com/)
[![UI Framework](https://img.shields.io/badge/UI-Avalonia_12.2.1-purple.svg)](https://avaloniaui.net/)
[![License](https://img.shields.io/badge/License-MIT-green.svg)](LICENSE)

---

## 📌 프로젝트 소개

**Spine Support Tool**은 리듬 게임 *뮤즈대쉬(Muse Dash)*의 Spine 3.8 에셋을 BMS 커스텀 차트 에디터 및 2차 창작 환경에 간편하게 도입할 수 있도록 설계된 통합 워크스테이션 GUI 애플리케이션입니다.

기존의 번거로웠던 4단계 수작업 흐름을 하나의 직관적인 탭 기반 파이프라인으로 일원화했습니다:
```text
[Muse Dash StreamingAssets]
            │
            ▼ (1. 번들 자동 감지 & AssetStudioModCLI 고속 추출)
[gamescene 번들 평탄화 (장면NN/원본)]
            │
            ▼ (2. spine-hwa sv-cli.exe --scale 0.5 헤드리스 배치 렌더)
[알파 투명 PNG 몬스터/노트 프레임 (52종+)]
            │
            ▼ (3. BMS 차트 에디터 규격 파싱 & 자동 분류)
[BMS 노트 스킨 폴더 (장면NN\XXXX\XXXX_air.png / 보스 기물 구조)]
```

---

## ✨ 핵심 기능

### 1. `spine-hwa` 통합 관리
- **원클릭 자동 설치**: GitHub 최신 릴리즈([magjangin/spine-hwa](https://github.com/magjangin/spine-hwa)) ZIP 에셋을 비동기 스트리밍 다운로드하여 자동 압축 해제 및 경로 연결.
- **로컬 Rust 릴리즈 빌드**: 로컬 소스(`Cargo.toml`, `dist.ps1`) 감지 시 PowerShell 프로세스를 통해 Rust 릴리즈 컴파일을 원클릭으로 수행.
- **뷰어 직결 실행**: `SpineViewer.exe`를 단독 실행하거나 지정된 스켈레톤 파일을 뷰어에 바로 오픈.

### 2. 뮤즈대쉬 에셋 번들 추출 (`BundleExtractorService`)
- 뮤즈대쉬 설치 폴더 내 `StreamingAssets/aa/StandaloneWindows64/gamescene_*.bundle` 자동 탐색.
- 장면 01~12 빠른 선택 및 전체 선택/해제 지원.
- `AssetStudioModCLI`를 백그라운드로 **병렬** 구동하여 `.skel`, `.atlas`, `.png` 에셋을 고속 추출 (v1.0 대비 약 3.4배).
- **자동 평탄화(Flatten) & 빈 폴더 정리**: AssetStudio 특유의 `TextAsset\`, `Texture2D\` 분리 폴더 구조를 감지하여 동일 디렉터리로 즉시 일원화하고 잔류 빈 폴더를 자동 삭제하여 디스크 정리.

### 3. 고급 배치 렌더러 (`SpineHwaService`, v1.2 강화)
- **모드 확장**: 단일 프레임(`frame`), 스프라이트 시트+메타데이터(`sheet`), 다중 시점 샘플(`frames`), 스켈레톤 정보 조회(`info`)를 GUI에서 모두 지원.
- **`sv-cli --batch` 상주 워커 + 크래시 격리**: 워커당 OpenGL 컨텍스트를 한 번만 초기화하고 stdin 스트리밍으로 연속 처리하여 v1.1 대비 약 **5.25배** 고속화(장면01 52종 기준 5.24초 → 1.00초, 구버전 `sv-cli`는 자동 폴백).
- **증분 렌더 스킵**: 출력 폴더의 `.spine-render-manifest.json`으로 옵션·원본·아틀라스·출력 파일을 검증해 변경 없는 스켈레톤은 0.01초 수준으로 건너뜀.
- **표준 0.5 배율 & 정밀 옵션**: `--scale 0.5` 기본값, `--animation`, `--time`(자동/`largest`/초 직접 지정), `--atlas`, `--keep-shadow`, `--no-crop`/`--no-sheet-crop`, `--no-pma` 지원.
- **🛑 비동기 작업 취소 지원**: 추출, 렌더링, 레시피, 빌드 중 언제든지 하위 프로세스 트리까지 안전하게 강제 종료 가능.

### 4. 레시피(JSON) 정밀 재렌더 (`RecipeService`, v1.2 신규)
- `spine_mcp.py`와 호환되는 레시피 JSON(`{"entries": [...]}` 또는 폴더 일괄) 불러오기/편집/저장 및 병렬 재렌더.
- `_air` ↔ `_road` `pair` 자동 확장, 항목별 `SpineViewer.exe` 바로 열기 지원.

### 5. BMS 에디터 규격 자동 동기화 (`BmsSyncService`)
- 렌더된 이미지 파일명(`0105_air.png`, `0105_road.png` 등)을 파싱하여 BMS 에디터 노트 스킨 트리(`장면01\0105\`)로 자동 복사 및 분류.
- 0101~0103번 보스 기물은 `장면01\보스\0101\` 계층 구조로 지능적 자동 배치.
- **증분 동기화**: 크기·수정 시각이 같은 파일은 건너뛰어 재동기화가 빠름.

### 5. 스마트 성능 최적화 & UX 강화
- **스로틀 로그/진행률 렌더러**: 로그와 진행률을 100ms 배치 타이머로 묶어 반영하고 1,000줄 캡 버퍼를 적용하여 대량 출력 시의 UI 프리징 해소.
- **동시 작업 수 설정**: 환경 설정 탭에서 추출/렌더 병렬 프로세스 수 지정 (0 = CPU 기준 자동).
- **백그라운드 렌더링**: sv-cli를 화면에 보이지 않는 별도 데스크톱에서 실행해, 렌더링 중 작은 검은 창이 깜빡이거나 포커스를 빼앗지 않음 (렌더 중에도 다른 작업 가능).
- **안전한 종료**: 창을 닫거나 작업을 취소하면 실행 중인 외부 프로세스 트리를 즉시 정리.
- **환경 설정 원클릭 탐색**: 모든 파일/디렉터리 경로에 `찾기...` 다이얼로그 지원.
- **중복 클릭 방지**: 작업 중 실행 버튼 일괄 비활성화로 동시성 충돌 방지.

---

## 🚀 빠른 시작 (바이너리 다운로드)

1. [GitHub Releases](https://github.com/magjangin/spine-support-tool/releases)에서 최신 `SpineSupportTool-v*.zip`을 다운로드합니다.
2. 압축을 해제하고 `SpineSupportTool.exe`를 실행합니다 (.NET 런타임이 포함된 Self-Contained 단일 실행 파일이므로 별도 런타임 설치 불필요).
3. **⚙️ 환경 설정** 탭에서 Muse Dash 설치 경로 및 연동 툴 경로를 확인/저장합니다.
4. **📦 번들 추출** ➔ **🎨 몬스터 렌더** ➔ **🎵 BMS 동기화** 순으로 원클릭 파이프라인을 실행합니다.

---

## 🛠️ 소스 빌드 가이드

### 사전 요구사항
- Windows 10/11 x64
- [.NET 10.0 SDK](https://dotnet.microsoft.com/)

### 빌드 및 배포

```powershell
# 저장소 클론
git clone https://github.com/magjangin/spine-support-tool.git
cd spine-support-tool

# 디버그 빌드
dotnet build SpineSupportTool/SpineSupportTool.csproj

# 단독 실행 Self-Contained SingleFile 릴리즈 배포
dotnet publish SpineSupportTool/SpineSupportTool.csproj -c Release -o publish
```

빌드가 완료되면 `publish/SpineSupportTool.exe` 단독 실행 파일이 생성됩니다.

---

## 🔗 연동 프로젝트 및 라이브러리

- **[spine-hwa](https://github.com/magjangin/spine-hwa)**: Spine 3.8.99 C++ 공식 런타임 직결 Rust 고속 뷰어 및 배치 렌더러 CLI (`sv-cli`)
- **[AssetStudioModCLI](https://github.com/Sterbenz/AssetStudioModCLI)**: Unity 에셋 번들 고속 CLI 언팩 도구
- **[Avalonia UI](https://github.com/AvaloniaUI/Avalonia)**: 크로스 플랫폼 데스크톱 XAML UI 프레임워크

---

## 📄 라이선스

본 프로젝트는 [MIT License](LICENSE)에 따라 자유롭게 사용, 수정 및 재배포할 수 있습니다.
뮤즈대쉬(Muse Dash)의 오리지널 에셋 및 Spine 런타임 저작권은 각 원저작권자에게 있습니다.
