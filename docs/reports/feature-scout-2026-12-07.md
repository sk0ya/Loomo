# 他ツールの新機能からの取り込み候補（2026-12-07・焦点：全領域・期間：直近 6 か月）

前回（`feature-scout-2026-12-06.md`）で期間内の主要製品は 12-04 の版まで読み終えている。今回はそれより後に出た版だけを読んだ。
物差しは前回と同じ（§23 / §24 / §26 / §27、§19.9 の「やらない」、クラウド・アカウント必須は外す）。

## 推す

**今回は無し**。12-05 以降に出た版で、新しく部屋に効くものは見つからなかった（下の見送り・既にあった を参照）。

## 検討したが見送り

| 機能 | 製品・版 | 見送り理由 |
|---|---|---|
| 自然文での検索（「先月の 5MB 超の PDF」をフィルターに変える） | Files v4.4・2026-12-06 | Copilot+ PC の端末内モデルが前提。部屋の機能ではなく検索欄の入力の言い換え |
| 詳細表示の列を Windows のプロパティから自由に足す・並べ替え・任意の列でグループ化 | Files v4.4・2026-12-06 | ファイルマネージャーの一覧の細部。部屋に効かない |
| キーを押している間だけ QuickLook で覗く | Files v4.4・2026-12-06 | Loomo はツリーの選択で仮のタブに中身を出している（選んだ行だけ、§24 のツリー選択プレビュー）。押している間だけ、という操作の違いに留まる |
| Windows 11 の新しい右クリック項目（アプリごとにまとめる） | Files v4.4・2026-12-06 | 右クリックで Windows のメニュー自体は出せる（`src/Loomo.App.Repository/Services/FileSystem/ShellContextMenu.cs`）。新形式（IExplorerCommand）の項目の並べ方は部屋に効かない |
| サイドバーのピンをドラッグで並べ替え・ステータスバーでファイルとフォルダーの数を分ける | Files v4.4・2026-12-06 | 一覧の並べ方・表示の細部 |
| 全ウィンドウで設定を共有する常駐プロセス | Files v4.4・2026-12-06 | 内部の作り。Loomo は常駐ホスト（§34）と `LoomoDataPaths` で既に分担している |

## 既にあった（誤認防止）

| 機能 | 製品 | Loomo の該当（§・コード） |
|---|---|---|
| フォルダーに短い名前を付けて、どこからでも開く（`@alias`） | Files v4.4 | Files ペインの「場所」ポップアップに、ワークスペースのフォルダー・ピン留め・Windows のクイックアクセス・ドライブを出している（`src/Loomo.App.Repository/Services/FileSystem/FilePlacesProvider.cs:6-16`、`FolderTreeViewModel.QuickAccess.cs`）。パスはアドレス欄（Ctrl+L、`FilesColumnViewModel.cs:355`）に打てる。名前で呼ぶ入口は無いが、ピン留めが同じ役を担う |

## 調べた範囲

- 前回と同じ 50 余りのリポジトリを GitHub API（`repos/*/releases`）で洗い、2026-12-04 12:00 UTC より後に出た版を拾った：
  - 新しく読んだもの：Files v4.4（12-06。GitHub の本文は空なので `https://files.community/blog/posts/v4-4-0` を読んだ。**ページの要約で読んだ**）
  - 前回読了：Claude Code 2.1.337（12-04）・GitHub Desktop 3.7.2（12-04）・Zen 1.25.1b（12-05）・Logseq 2.0.4（12-04）
  - 読まなかったもの：Logseq nightly（12-05）・Neovim nightly（12-07）
  - 12-04 より後に新しい版が無かったもの：Zed・VS Code（最新は 1.149、12-02）・lazygit・SourceGit・Gitnuro・gh-dash・jj・atuin・PowerToys・Wox・Trilium・Neovim（正式版）・Windows Terminal・Ghostty・WezTerm・Warp・Helix・Alacritty・Tabby・Git Extensions・GitButler・tmux・zellij・kitty・Yaak・yazi・Rio・contour・RAD Debugger・Insomnia・Bruno・jjui・GitLens・lazydocker・magit・WinMerge・Obsidian・nushell・PowerShell・edit・bat・fzf・ripgrep・Lapce・Pulsar
- Visual Studio：公式のリリースノート（`learn.microsoft.com/en-us/visualstudio/releases/2026/release-notes`）を読んだ。最新は 18.12.1（11-17、修正だけ）で、期間内の新しい版は無い。
- JetBrains（Rider ほか）：.NET ブログのリリースの一覧が 403 で読めなかった。検索でも 2026.3.1 は見つからなかった（2026.3 は 11-10、前々回までに読了）。**未確認**。
- Chrome DevTools：`developer.chrome.com/blog` が中身を返さず、日付の付いた一覧も取れなかった。**未確認**。
- 見ていないもの：Cursor／Windsurf（AI が主役）、Arc（開発停止）、Notion（クラウド前提）。理由は前回と同じ。
