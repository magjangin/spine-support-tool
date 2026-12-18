[한국어](../docs/build-test-release.md) · [English](../docs-en/build-test-release.md) · [日本語](build-test-release.md) · [简体中文](../docs-zh-CN/build-test-release.md)

> このドキュメントは韓国語版の翻訳です。

# ビルド、回帰検証、およびリリースパッケージング

## 1. ビルドと成果物の配置場所
```powershell
# デバッグビルド
dotnet build SpineSupportTool\SpineSupportTool.csproj

# スタンドアロン Self-Contained SingleFile リリース発行
dotnet publish SpineSupportTool\SpineSupportTool.csproj -c Release -o publish
```
- **単一スタンドアロン実行ファイルの場所:** `h:\source\repos\spine support tool\publish\SpineSupportTool.exe`（Self-Contained、`PublishSingleFile`、`PublishReadyToRun`）

---

## 2. 性能・回帰検証の方法
- サービス（`Models/`、`Services/`）は Avalonia への依存がないため、コンソールハーネスプロジェクトから `<Compile Include="...\Services\*.cs" />` でリンクし、実際のバンドルに対して抽出 → レンダリング → BMS 同期を実行して、前バージョンの出力と `diff -rq` で比較します。
- **実測環境:**
  - ゲームパス: `H:\muse dash hwa`
  - バンドル抽出ツール: `AssetStudioModCLI` v0.19.0（`H:\AssetStudioMod.v0.19.0\cli\AssetStudioModCLI_net9_win64\AssetStudioModCLI.exe`）
  - レンダラー: `H:\source\repos\spine hwa\bin\sv-cli.exe`

---

## 3. リリースパッケージングおよび配布手順 (v1.1.0〜)
- **ZIP パッケージ規格:** ZIP には `publish\SpineSupportTool.exe` **1 つのみ**を含めます：`SpineSupportTool-v<version>-win-x64.zip`（約 56MB）。
  - *参考（v1.0.0 の教訓）:* v1.0.0 ではネイティブ `.pdb`（約 100MB）やパスがすべて空の `appsettings.json` まで同梱してしまいました。設定ファイルが存在しない場合、初回起動時にドキュメントフォルダ基準のデフォルトパスで自動生成されるため、ZIP には含めません。
- **バージョン同期:** `SpineSupportTool.csproj` の `<Version>` と `MainWindow.axaml` のヘッダ表記を合わせて更新します。
- **GitHub リリース配布:**
  ```powershell
  gh release create v<version> <zip> --target main --notes-file <notes>
  ```
  - 配布前に ZIP を一時フォルダへ展開し、起動およびウィンドウ表示を確認します。
