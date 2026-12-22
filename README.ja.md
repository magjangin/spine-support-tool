[한국어](README.md) · [English](README.en.md) · [日本語](README.ja.md) · [简体中文](README.zh-CN.md)

> この文書は韓国語 README の翻訳です。

# Spine Support Tool（Muse Dash & Spine 3.8 自動化ワークステーション）

> **Muse Dash の `gamescene` アセットバンドルの抽出から、Spine 3.8 の敵／ノーツの一括レンダリング、BMS カスタム譜面エディタのノーツスキン規格への同期までをワンクリックで処理する Avalonia UI デスクトップツール**

[![GitHub Release](https://img.shields.io/github/v/release/magjangin/spine-support-tool?color=purple)](https://github.com/magjangin/spine-support-tool/releases)
[![Platform](https://img.shields.io/badge/Platform-Windows_x64-blue.svg)](https://github.com/magjangin/spine-support-tool)
[![Target Framework](https://img.shields.io/badge/.NET-10.0-512bd4.svg)](https://dotnet.microsoft.com/)
[![UI Framework](https://img.shields.io/badge/UI-Avalonia_12.2.2-purple.svg)](https://avaloniaui.net/)
[![License](https://img.shields.io/badge/License-MIT-green.svg)](LICENSE)

---

## 📌 プロジェクト紹介

**Spine Support Tool** は、リズムゲーム *Muse Dash* の Spine 3.8 アセットを、BMS カスタム譜面エディタや二次創作の環境に手軽に取り込めるように設計された、統合ワークステーション GUI アプリケーションです。

これまで手間のかかっていた 4 段階の手作業の流れを、ひとつの直感的なタブベースのパイプラインに一本化しました：
```text
[Muse Dash StreamingAssets]
            │
            ▼ (1. バンドルの自動検出 & AssetStudioModCLI による高速抽出)
[gamescene バンドルのフラット化 (장면NN/원본 = シーンNN/オリジナル)]
            │
            ▼ (2. spine-hwa sv-cli.exe --scale 0.5 によるヘッドレス一括レンダリング)
[アルファ透過 PNG の敵／ノーツのフレーム (52 種以上)]
            │
            ▼ (3. BMS 譜面エディタの規格の解析 & 自動分類)
[BMS ノーツスキンフォルダ (장면NN\XXXX\XXXX_air.png / ボスオブジェクトの構成)]
```

---

## ✨ 主な機能

### 1. `spine-hwa` の統合管理
- **ワンクリック自動インストール**：GitHub の最新リリース（[magjangin/spine-hwa](https://github.com/magjangin/spine-hwa)）の ZIP アセットを非同期ストリーミングでダウンロードし、自動で展開してパスを関連付けます。
- **ローカルでの Rust リリースビルド**：ローカルのソース（`Cargo.toml`、`dist.ps1`）を検出すると、PowerShell プロセスを通じて Rust のリリースコンパイルをワンクリックで実行します。
- **ビューアの直接起動**：`SpineViewer.exe` を単独で起動したり、指定したスケルトンファイルをビューアで直接開いたりできます。

### 2. Muse Dash のアセットバンドル抽出（`BundleExtractorService`）
- Muse Dash のインストールフォルダ内の `StreamingAssets/aa/StandaloneWindows64/gamescene_*.bundle` を自動で探索します。
- シーン 01〜12 のクイック選択と、全選択／全解除に対応しています。
- `AssetStudioModCLI` をバックグラウンドで **並列** 実行し、`.skel`、`.atlas`、`.png` アセットを高速に抽出します（v1.0 比で約 3.4 倍）。
- **自動フラット化（Flatten）& 空フォルダの整理**：AssetStudio 特有の `TextAsset\`、`Texture2D\` に分かれたフォルダ構成を検出して同じディレクトリにすぐ一本化し、残った空フォルダを自動で削除してディスクを整理します。

### 3. 高度な一括レンダラー（`SpineHwaService`、v1.2 で強化）
- **モードの拡張**：単一フレーム（`frame`）、スプライトシート + メタデータ（`sheet`）、複数時点のサンプル（`frames`）、スケルトン情報の照会（`info`）のすべてを GUI でサポートします。
- **`sv-cli --batch` 常駐ワーカー + クラッシュの隔離**：ワーカーごとに OpenGL コンテキストを一度だけ初期化し、stdin ストリーミングで連続処理することで、v1.1 比で約 **5.25 倍** 高速化しました（シーン 01 の 52 種で 5.24 秒 → 1.00 秒。旧バージョンの `sv-cli` には自動でフォールバック）。
- **差分レンダリングのスキップ**：出力フォルダの `.spine-render-manifest.json` でオプション・ソース・アトラス・出力ファイルを検証し、変更のないスケルトンは 0.01 秒程度でスキップします。
- **標準 0.5 倍率 & 精密なオプション**：`--scale 0.5` がデフォルトで、`--animation`、`--time`（自動／`largest`／秒数を直接指定）、`--atlas`、`--keep-shadow`、`--no-crop`/`--no-sheet-crop`、`--no-pma` に対応しています。
- **🛑 非同期ジョブのキャンセル対応**：抽出、レンダリング、レシピ、ビルドの最中でもいつでも、子プロセスツリーまで含めて安全に強制終了できます。

### 4. レシピ（JSON）による精密な再レンダリング（`RecipeService`、v1.2 で新規）
- `spine_mcp.py` と互換性のあるレシピ JSON（`{"entries": [...]}` またはフォルダ一括）の読み込み／編集／保存と、並列での再レンダリングに対応しています。
- `_air` ↔ `_road` の `pair` 自動展開、項目ごとに `SpineViewer.exe` で直接開く機能に対応しています。

### 5. BMS エディタの規格への自動同期（`BmsSyncService`）
- レンダリングされた画像のファイル名（`0105_air.png`、`0105_road.png` など）を解析し、BMS エディタのノーツスキンツリー（`장면01\0105\`、シーン 01）に自動でコピー・分類します。
- 0101〜0103 番のボスオブジェクトは、`장면01\보스\0101\`（シーン 01\ボス\0101）という階層構造にインテリジェントに自動配置します。
- **差分同期**：サイズと更新日時が同じファイルはスキップするので、再同期が高速です。

### 5. スマートなパフォーマンス最適化 & UX の強化
- **スロットル付きログ／進捗レンダラー**：ログと進捗を 100ms のバッチタイマーでまとめて反映し、1,000 行上限のバッファを適用して、大量出力時の UI フリーズを解消しました。
- **同時ジョブ数の設定**：環境設定（환경 설정）タブで、抽出／レンダリングの並列プロセス数を指定できます（0 = CPU に応じて自動）。
- **バックグラウンドレンダリング**：sv-cli を画面に見えない別のデスクトップで実行するので、レンダリング中に小さな黒いウィンドウがちらついたりフォーカスを奪ったりしません（レンダリング中も他の作業ができます）。
- **安全な終了**：ウィンドウを閉じたりジョブをキャンセルしたりすると、実行中の外部プロセスツリーをすぐに片付けます。
- **環境設定でのワンクリック参照**：すべてのファイル／ディレクトリのパスで `찾기...`（「参照...」）ダイアログに対応しています。
- **重複クリックの防止**：ジョブ中は実行ボタンを一括で無効化し、同時実行による競合を防ぎます。

---

## 🚀 クイックスタート（バイナリのダウンロード）

1. [GitHub Releases](https://github.com/magjangin/spine-support-tool/releases) から最新の `SpineSupportTool-v*.zip` をダウンロードします。
2. 展開して `SpineSupportTool.exe` を実行します（.NET ランタイムを含む Self-Contained の単一実行ファイルなので、ランタイムを別途インストールする必要はありません）。
3. **⚙️ 환경 설정（環境設定）** タブで、Muse Dash のインストールパスと連携ツールのパスを確認／保存します。
4. **📦 번들 추출（バンドル抽出）** ➔ **🎨 몬스터 렌더（敵のレンダリング）** ➔ **🎵 BMS 동기화（BMS 同期）** の順にワンクリックパイプラインを実行します。

---

## 🛠️ ソースビルドガイド

### 必要環境
- Windows 10/11 x64
- [.NET 10.0 SDK](https://dotnet.microsoft.com/)

### ビルドと配布

```powershell
# リポジトリをクローン
git clone https://github.com/magjangin/spine-support-tool.git
cd spine-support-tool

# デバッグビルド
dotnet build SpineSupportTool/SpineSupportTool.csproj

# 単独実行可能な Self-Contained SingleFile のリリースを配布用に出力
dotnet publish SpineSupportTool/SpineSupportTool.csproj -c Release -o publish
```

ビルドが完了すると、単独で実行できる `publish/SpineSupportTool.exe` が生成されます。

---

## 🔗 連携プロジェクトとライブラリ

- **[spine-hwa](https://github.com/magjangin/spine-hwa)**：Spine 3.8.99 の C++ 公式ランタイムに直結した Rust 製の高速ビューア兼一括レンダラー CLI（`sv-cli`）
- **[AssetStudioModCLI](https://github.com/Sterbenz/AssetStudioModCLI)**：Unity アセットバンドルを高速にアンパックする CLI ツール
- **[Avalonia UI](https://github.com/AvaloniaUI/Avalonia)**：クロスプラットフォームのデスクトップ向け XAML UI フレームワーク

---

## 📄 ライセンス

本プロジェクトは [MIT License](LICENSE) に従って、自由に使用・改変・再配布できます。
Muse Dash のオリジナルアセットおよび Spine ランタイムの著作権は、それぞれの原著作権者に帰属します。
