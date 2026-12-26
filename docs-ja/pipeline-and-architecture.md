[한국어](../docs/pipeline-and-architecture.md) · [English](../docs-en/pipeline-and-architecture.md) · [日本語](pipeline-and-architecture.md) · [简体中文](../docs-zh-CN/pipeline-and-architecture.md)

> このドキュメントは韓国語版の翻訳です。

# パイプラインアーキテクチャおよびモジュール構成

## 1. プロジェクト概要とターゲット環境
- **プロジェクト名:** Spine Support Tool（`v1.2.1`、`.NET 10.0` WinExe + `Avalonia 12.2.2`）
- **目的:** Muse Dash の `gamescene_*.bundle` アセットバンドル抽出、`spine-hwa`（`SpineViewer.exe` / `sv-cli.exe`）による Spine 3.8 モンスター／ノーツ一括レンダリング（`frame`/`sheet`/`frames`/`info`）、レシピ（JSON）精密再レンダリング、BMS カスタム譜面エディタのノーツスキン規格への同期をワンクリックで支援する Avalonia UI デスクトップツール。
- **対象ゲーム:** Muse Dash（Unity / Il2Cpp）
  - ゲームパス: `H:\muse dash hwa`（またはユーザー環境のカスタム指定）
  - アセットバンドルパス: `MuseDash_Data\StreamingAssets\aa\StandaloneWindows64\gamescene_*.bundle`
  - Steam Build ID / バージョン管理: Steam ダウングレードおよび `.acf` 自動アップデート遮断環境に準拠。
- **主要連携ツール:**
  - `spine-hwa`（`H:\source\repos\spine hwa`）：Spine 3.8.99 C++ 公式ランタイム直結の Rust 高速ビューアおよびヘッドレスバッチレンダラー CLI（`sv-cli.exe`）
  - `AssetStudioModCLI`（`H:\AssetStudioMod.v0.19.0\cli\AssetStudioModCLI_net9_win64\AssetStudioModCLI.exe`）：Unity バンドルから TextAsset（`.skel`、`.atlas`）と Texture2D（`PNG`）を高速抽出

---

## 2. 設計意図 & パイプライン Rationale
1. **分断された作業フローの単一 GUI 統合**:
   - 従来は ① AssetStudio 手動バンドルアンパック -> ② `gamescene_추출` へコピー -> ③ コンソールコマンドで `sv-cli` オプションを手入力 -> ④ レンダリング済みモンスター画像を BMS エディタの各フォルダ（`장면01/0105/0105_air.png`）へ手動分類、という煩雑な手作業を繰り返していました。
   - `Spine Support Tool` はこの一連の流れをタブ単位のワークフローとして自動化し、数回のマウスクリックで最終的な BMS ノーツスキンを生成できるようにします。
2. **Spine 3.8 スケール 0.5 標準化の Rationale**:
   - Muse Dash のオリジナル Spine スケルトンは、ゲーム内表示および Spine Pro エディタ基準（0.5 倍率）の 2 倍サイズで作成されています。
   - そのため、モンスターのレンダリング時に `--scale 0.5` を適用することで、ゲーム内および BMS エディタの標準サイズとピクセル単位で正確に一致します。
3. **アセットバンドルフラット化（Flatten）機構**:
   - AssetStudio の抽出では `TextAsset\` と `Texture2D\` にフォルダが分離される問題があります。
   - `BundleExtractorService` が抽出直後に同一フォルダ（`장면NN\원본`）へファイルを自動移動し、`sv-cli` がスケルトンとアトラスを即座に 1:1 マッチングできるよう構成しています。
   - ファイル移動後の空ディレクトリは自動かつ安全に整理（削除）し、ディスクの散乱を防ぎます。
4. **BMS エディタ規格への自動構造化**:
   - レンダリングされた `0105_air.png`、`0105_road.png` などをファイル名のシーン番号（`01`）とモンスターコード（`0105`）でパースし、`장면01\0105\` フォルダへ自動分類します。
   - `0101〜0103` 番のボスギミックは `장면01\보스\0101\` 構造へ自動配置されます。

---

## 3. コアモジュール構成
- **`Models/RenderOptions.cs` & `Models/RecipeModels.cs`**: `frame`/`sheet`/`frames` CLI 引数の生成（`--no-crop` vs `--no-sheet-crop`）、オプションフィンガープリント計算、`time` の数値／文字列混在 JSON コンバータ。
- **`Services/ServiceBase.cs`**: `LogReceived` / `ProgressChanged` イベントの共通ベース。イベントはバックグラウンドスレッドから発生する場合があります。
- **`Services/ProcessRunner.cs`**: 外部プロセス実行の共通ヘルパー（出力収集、BOM なし UTF-8 stdin パイプ送信、キャンセル時のツリー終了、タイムアウト、出力エンコーディング）。`sv-cli` は UTF-8 No BOM、`AssetStudio`/PowerShell はシステム既定のエンコーディングを使用します。
- **`Services/HiddenDesktop.cs`**: 旧バージョンの `sv-cli` などで eframe ウィンドウが開く際の Windows 黒いウィンドウ表示とフォーカス奪取を防ぐため、非表示デスクトップ（`CreateDesktopW`）上でプロセスを実行します（単発フォールバックおよびレシピ実行で使用）。
- **`Services/RenderManifestService.cs`**: 出力フォルダの `.spine-render-manifest.json` をアトミックに保存・読み込みし、オプションフィンガープリント、スケルトン／アトラスのサイズ・mtime、出力ファイルの存在を確認して増分スキップ処理を行います。
- **`Services/SpineHwaService.cs`**:
  - `SpineViewer.exe` / `sv-cli.exe` の状態検出と起動、無引数ヘルプテスト（10 秒タイムアウト）、`sv-cli info` によるスケルトン／スキン／アニメーション照会
  - GitHub（`magjangin/spine-hwa`）最新リリース ZIP ダウンロード（1% 単位進捗）とインストール
  - ローカル `dist.ps1` PowerShell スクリプトを通じた Rust ソースリリースコンパイル
  - `RenderAsync`: 増分スキップフィルタリング → `--batch` 常駐ワーカー並列実行（クラッシュ隔離・旧バージョン自動フォールバック）→ `frame`/`sheet`/`frames` JSON 要約およびマニフェスト更新
- **`Services/RecipeService.cs`**: `spine_mcp.py` 互換レシピ JSON（`{"entries": [...]}` / 配列）およびフォルダ一括読み込み、`_air`↔`_road` `pair` 自動展開、並列再レンダリングと保存。
- **`Services/BundleExtractorService.cs`**:
  - `StreamingAssets` 内の `gamescene_*.bundle` 自動探索
  - `AssetStudioModCLI` によるシーンタグ単位の並列抽出、フォルダフラット化および空フォルダ自動整理
- **`Services/BmsSyncService.cs`**:
  - レンダリング済み PNG を BMS ノーツスキンツリー（`장면NN\NNMM\`、`01〜03` 番は `장면NN\보스\NNMM\`）へ増分同期。ソース／出力先フォルダが包含関係にある場合は拒否します。
- **`Services/ConfigService.cs`**: `appsettings.json`（実行ファイル横）の読み込み／アトミック保存、破損時は `.bak` バックアップ。

---

## 4. `sv-cli` 連携規約（`spine-hwa` `crates/spine-viewer-core/src/headless.rs` 基準）
- `sv-cli` を引数なしで呼び出すと stderr に全使用法を出力します（`--help` はキー値オプションと誤認されエラー JSON を返します）。
- `--batch` モード: `<cmd> <root> --root <root> --out <out> ... --batch` で起動し、stdin にスケルトン絶対パスを改行区切り（UTF-8 No BOM）で渡すと、ワーカーが GL コンテキストを 1 回だけ初期化した後、項目ごとに `{"batchIndex":k,"value":{ok,count,results,skipped}}` を stdout へ即座にフラッシュし、終了時に `{"ok":true,"batchDone":true}` を出力します。
- 出力パスは `--root` 基準の相対フォルダ構造を `--out` 配下にそのまま踏襲します。ファイル名：スキン指定時は `{stem}__{skin}.png`、なければ `{stem}.png`。`sheet` は `{stem}[__{skin}]_{anim}_sheet.png`/`.json`、`frames` は `{stem}[__{skin}]/{anim}__{i}.png`。
