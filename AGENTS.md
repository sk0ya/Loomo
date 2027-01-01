# Loomo 開発ガイド

返答・進捗報告・コメント・コミットメッセージ・UI 文言は日本語で書く。

Loomo は人が作業する「部屋」を作る Windows 専用 C# / WPF アプリ。AI はターミナル内の Claude Code で動く。軌跡は人の移動を記録する。設計判断は §24・26・27 に従う。§番号は [設計目次](docs/設計/README.md) で引き、長いファイルは見出しやシンボルを検索して必要な範囲だけ読む。

## 作業別の必須ルール

着手前に該当する項目のリンク先だけを読む。複数にまたがる場合はそれぞれの規約を適用する。

- [ビルド・テスト・不具合調査・配布](docs/agents/development.md) — 通常は `pwsh tools/dev/Test-Loomo.ps1`、コミット前は `-All`。節目には条件を確認して `publish-stable` を実行する。常用版は停止しない。
- [画面変更・実機検証](docs/agents/ui.md) — `ui-usability` を使う。画面追加・入口移動・機能の削除／非表示／統合は実装前に操作手順の合意を得る。不具合修正の実機確認も Windows Sandbox を優先する。
- [構成・依存関係・DI](docs/agents/architecture.md) — 型の配置、ペイン、ウィンドウ、部屋間通信、共有状態を扱うとき。依存方向は App → Room → App.Logic → 各ドメイン → App.Parts → Services → Core。
- [ワークスペース・パス・Git](docs/agents/workspace.md) — 複数ルートを前提に `IWorkspaceService` と `RepositoryFor(path)` を使う。
- [スレッド・保存・エディタ性能](docs/agents/persistence.md) — キー入力ごとのディスク書き込み・全文コピーは禁止。共有ファイルの更新は `ExclusiveFile.Update` を通す。
- [Terminal・Editor のライブラリと常駐セッション](docs/agents/terminal.md) — 表示中の端末は人専用。
- [LSP・整形・リファクタリング](docs/agents/lsp.md)
- [Claude Code・フック・MCP・並列作業](docs/agents/claude.md)
- [Viewer・WebView・外部ウィンドウ](docs/agents/viewers.md)
