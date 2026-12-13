# 他ツールの新機能からの取り込み候補（2026-12-13・焦点：全領域・期間：直近 6 か月）

前回（`feature-scout-2026-12-07.md`）で期間内の主要製品は 12-06 の版まで読み終えている。今回は **2026-12-06 18:00 UTC より後に出た版**だけを読んだ。
物差しは前回と同じ（§23 / §24 / §26 / §27、§19.9 の「やらない」、クラウド・アカウント必須は外す）。「いまの Loomo」はコードを grep して確かめた結果。
前回までに推したもの・見送ったもの・既にあったものは繰り返していない。

## まず手を付けるなら

1. ローカルのページが出したエラーを、人にも見せる（Zen 1.26b）— 集めている仕組みは既にあり、Claude にしか見せていない
2. 差分の消えた行から、その行を入れたコミットへさかのぼる（lazygit v0.68.0）
3. `terminal_output`：人が回したコマンドとその出力を Claude が読む（Claude Code 2.1.345 の VS Code 拡張）— §45.5 で設計済み・未実装

## 推す

### 1. ローカルのページが出したエラーを、ブラウザのタブにも出す（元：Zen 1.26b「Developer Mode」・2026-12-10）
- 出典：https://github.com/zen-browser/desktop/releases/tag/1.26b
- 元の機能：localhost から出たページには専用の帯が付き、完全な URL と、Inspector・Web Console・Network Monitor へのボタンが並ぶ。サイトごとに切れる。
- Loomo でやると：localhost／ワークスペースのファイルのページで、未処理の例外・`console.error` の**件数**をブラウザのタブ（またはペインヘッダー）に印で出し、押すと
  DevTools のコンソールを開く（または BrowserSupport に「このページのエラー」の節を足して行を並べる）。開発サーバーのページが裏で壊れていることが
  **周辺視野**で分かり、そのまま「Claude Code に頼む」（§24.114）へ渡せる。いまは Claude が `browser_errors` を呼んだときだけ見える。
- いまの Loomo：部分的にある。エラーは DevTools の購読で既に溜めている（`src/Loomo.App.Parts/Services/Browser/BrowserConsoleWatch.cs:10-41`、
  `src/Loomo.Services/Browser/BrowserConsoleLog.cs:12`）が、読むのは MCP の `browser_errors` だけ（`src/Loomo.App.Logic/Services/ClaudeCode/LoomoMcpFeature.cs:237`）。
  人に見せる口は無い。localhost の BrowserSupport はポートを開いているターミナルを出しているので（`BrowserSupportFeature.cs:304-`）、節を足す場所はある。
- 作業の置き場：Loomo のみ
- 規模：S〜M（件数の印と DevTools を開く口で S。BrowserSupport に行を並べ、行から Claude へ渡すまでで M）
- 関連：§21.5.1、§45.5、§24.114。UI なので ui-usability の台本から

### 2. 差分の消えた行から、その行を入れたコミットへさかのぼる（元：lazygit v0.68.0「Show origin of line」・2026-12-12）
- 出典：https://github.com/jesseduffield/lazygit/releases/tag/v0.68.0（#6322・#6323）
- 元の機能：コミットの差分で `-` 行（か前後の行）を選んで Enter を押すと、その行を前に変えたコミットへ飛び、そのコミットの差分の同じ行を選ぶ。
  目当てでなければ、また `-` 行で Enter を押してさらにさかのぼる。Alt+←／→ で飛んだ先を行き来する。「名前を変えただけのコミット」の向こうへ行くための道具。
- Loomo でやると：Diff ペインで 1 コミットを見ているとき、消えた行の右クリックに「この行を入れたコミットへ」を出す。`git blame <hash>^ -L n,n` で引いて、
  既にある `ShowCommitFileAsync`（エディタの blame クリックの入口）でそのコミットの同じ行へ着地させる。行き来は軌跡のコミットの点（§24.103）にそのまま乗る。
  エディタの blame（§24.42）→ コミットの差分 → さらに前、と**ナビゲーション**が途切れなくなる。
- いまの Loomo：部分的にある。足した行を入れたコミットは帯に輪で示している（`src/Loomo.App.Inspect/ViewModels/Diff/DiffSessionViewModel.ChangeOrigin.cs:7-40`）が、
  コメントのとおり消えた行は引いていない（「消したコミットを blame では引けない」——親の版で blame すれば引ける）。1 コミットの差分の行へ着地する口は
  `DiffSessionViewModel.cs:708-`、行の blame は `GitHistoryService.GetLineOriginAsync`（`src/Loomo.Services/Git/GitHistoryService.cs:111-113`）。
- 作業の置き場：Loomo のみ
- 規模：M（親の版と古い側の行番号の受け渡し、リネームの追跡、初めのコミットで止める扱い）
- 関連：§24.38、§24.42、§24.103、§15.4

### 3. 人が回したコマンドとその出力を、Claude が読む（`terminal_output`）（元：Claude Code 2.1.345 の VS Code 拡張・2026-12-10）
- 出典：https://github.com/anthropics/claude-code/releases/tag/v2.1.345（「[VSCode] Added tools that let Claude see your recent terminal commands with their output, and list your open tabs; permission rules can make each ask, or turn it off」）
- 元の機能：VS Code 拡張が、統合ターミナルの最近のコマンドと出力、開いているタブの一覧を Claude に渡す道具を持った。権限の規則で「毎回聞く」「切る」にできる。
- Loomo でやると：§45.5 の表にある `terminal_output` をそのまま作る。OSC133 で区切ったコマンドと出力は既に覚えているので、それを返す。
  「さっきのビルドのエラー」を人が貼らずに済み、**ペイン間の素材の流れ**が Claude まで届く。Claude 自身のタブは返さない・既定オフ・呼ばれたら袖に「Claude が見た」を出す、は §45.5 の線どおり。
  開いているタブの一覧は `what_human_sees` が既に返している。
- いまの Loomo：未実装（設計のみ）。MCP の道具は `src/Loomo.Services/ClaudeCode/LoomoMcpServer.cs:535-575` に `terminal_output` が無い。
  出力の記録は `src/Loomo.App.Logic/Services/Terminal/TerminalOutputsFeature.cs:5`（前回・今回の 2 回分）。秘密を伏せる仕組みは §24.66。
- 作業の置き場：Loomo のみ（AGENTS.md の §38 の道具の一覧に足す）
- 規模：M（道具・オン／オフの設定・袖の通知・秘密を伏せる・量の上限）
- 関連：§45.5、§24.20、§24.21、§24.66、§38

### 4. ターミナルの選択を、新しいエディタのタブで開く（元：Zed v1.33.0-pre「Open Selection in Editor」・2026-12-09）
- 出典：https://github.com/zed-industries/zed/releases/tag/v1.33.0-pre（#67744）
- 元の機能：ターミナルの右クリックに「Open Output in Editor」「Open Selection in Editor」を足し、出力や選んだ文字を新しいエディタのタブで開く。
- Loomo でやると：ターミナルの右クリックの「ペインへ送る」に「エディタ（新しいタブ）」を足し、選択を無題のタブで開く（言語は §24.28 が本文から決める）。
  出力の方はパレットと TerminalSupport に既にあるので、右クリックにも「このコマンドの出力をエディタで開く」を並べる。ターミナル → エディタの素材の流れの入口を揃える。
- いまの Loomo：部分的にある。コマンドの出力はパレットの「コマンドの出力をエディタで開く」で開ける（`ShellWindow.CommandPalette.cs:143`、
  `TerminalOutputsFeature.cs:97-120`）。選択の右クリックにあるのは「エディタへ送る」（選択中のパスの場所へ飛ぶ、§24.7）・Diff・ブラウザ・Claude だけで
  （`src/Loomo.App.Logic/Services/Editor/SelectionActions.cs:282-296`）、選択そのものをタブにする口は無い。
- 作業の置き場：Loomo のみ（`ContextMenuBuilding` フックは既にある）
- 規模：S
- 関連：§24.3、§24.7、§24.26、§24.28

### 5. このリポジトリで誰としてコミットするかを、コミット欄に出す（元：GitHub Desktop 4.0.0・2026-12-11）
- 出典：https://github.com/desktop/desktop/releases/tag/release-4.0.0（#23229・#23250）
- 元の機能：リポジトリごとに、コミットに使う名前とメールを別にできる（ほかの Git アプリには影響しない）。アカウントを使うリポジトリを設定で選べる。
- Loomo でやると：アカウントに結び付けるのは GitHub 前提なので取らず、ローカルで分かることだけ取る：コミット欄の近くに、そのリポジトリで
  `git config user.name / user.email` が解決する値（どこの設定から来たか：リポジトリ／`includeIf`／グローバル）を小さく出す。マルチルートで仕事用と
  個人用のリポジトリを並べたとき、違うメールでコミットするのを**コミットの前に周辺視野で**気づける（§24.34 と同じ「コミットの前に確かめる」）。
- いまの Loomo：未実装。`user.email` を読むのは言いつけの worktree のコミットだけ（`src/Loomo.Services/Orders/OrderService.cs:154`）。
- 作業の置き場：Loomo のみ
- 規模：S（`git config --show-origin --get` を `git.ForPath` で引いて表示。書き換えの口は付けない）
- 関連：§40、§24.34、§24.32

## ついでに見つけた疑い（機能ではない・要実機確認）

### タブを切り替えただけでは、Claude Code が「人がいま開いているファイル」を知らない（きっかけ：Claude Code 2.1.341「[VSCode] Fixed Claude in the terminal not knowing which file is open until you click in it」・2026-12-09）
- 出典：https://github.com/anthropics/claude-code/releases/tag/v2.1.341
- コードの根拠：`selection_changed` を送るのはエディタの `SelectionChanged` と `CaretMoved` だけ（`src/Loomo.App.Logic/Services/ClaudeCode/ClaudeIdeIntegration.cs:98-102`）。
  誰も繋いでいないときは覚えもしない（同 `:107-108`）。そのため (1) タブを切り替えてキャレットが動かないとき、(2) claude を起動して繋がった直後は、
  Claude の文脈が前のファイルのまま／空のままになるはず。`getCurrentSelection` を聞かれたときは前面のタブから引いて答えている（同 `:173`）ので、聞かれれば正しい。
- 確かめ方：ファイル A でキャレットを動かす → タブ B へ切り替える（クリックしない）→ claude で「いま開いているファイルは？」。B と答えなければ、
  前面のエディタのタブが変わったとき・接続が来たときにも一度送る。
- 規模：S

## 検討したが見送り

| 機能 | 製品・版 | 見送り理由 |
|---|---|---|
| 1 ファイルの差分の帯で「未コミット／未ステージ／ステージ済み」を切り替える | Zed v1.32.0・2026-12-09 | Loomo は 1 つの差分にステージの印を重ねて出す設計（§24.18：ステージしても行は消えず印が変わる）。切り替える必要がそもそも無い |
| 選んでいるテーマと今のテーマを Alt を押している間だけ見比べる | Zed v1.32.0・2026-12-09 | 見た目の設定の細部。Loomo は選べばすぐ塗り替わり、戻せる |
| ターミナルの知らせを OS の通知にする | Zed v1.32.0・2026-12-09 | Loomo は部屋の通知欄と袖に出している（§24.49・§24.97）。出し先の違いだけ |
| エージェントのターミナル道具が返す出力の量の上限 | Zed v1.33.0-pre・2026-12-09 | 内蔵 AI の設定。AI 作業は Claude Code（§38） |
| プロジェクトのファイルを Quick Look で覗く | Zed v1.33.0-pre（macOS）・2026-12-09 | macOS だけ。Loomo はツリーの選択で仮のタブに出している |
| 選んだ変更を Copilot がコミットに分け、それぞれにメッセージを書く | GitHub Desktop 4.0.0・2026-12-11 | クラウドの AI が前提。Loomo では Claude Code に頼む（§24.114） |
| バイナリの差分のファイルを Explorer で見せる・ワークツリーの一覧に名前とパスのツールチップ | GitHub Desktop 4.0.0・2026-12-11 | 表示の細部 |
| 長いコミットグラフの線を矢印で切る・全コミットを裏で読む | lazygit v0.68.0・2026-12-12 | 性能・グラフの描き方。Loomo はグラフの幅を上限で止めている（`GitSessionView.GraphWidth.cs`） |
| 差分の上にコミットメッセージを浮かべる・選んだ範囲の項目を写す | lazygit v0.68.0・2026-12-12 | 操作感の細部。Loomo の Diff は帯にコミットの点と題を出している |
| `--listen`／`--server` で動いている lazygit に blame や絞り込みを送る | lazygit v0.68.0・2026-12-12 | エディタ連携用の口。Loomo は 1 つのプロセスの中で既につながっている（エディタの blame → Diff） |
| ペインごとの帯（アドレス・配置のメニュー）を持つ分割表示 | Zen 1.26b・2026-12-10 | Loomo のペインは既にヘッダーと配置の操作を持つ（§24.84） |
| スペースを Windows Hello で鍵をかける | Zen 1.26b・2026-12-10 | 部屋の作業に効かない |
| マルチ差分を 1 ファイルずつの枠で囲む | VS Code 1.150・2026-12-09 | 見た目の変更。Loomo の「通し」（§24.50）はファイルの見出しで区切っている |
| 無題のファイルで「言語を選ぶ」などの操作の一覧を出す | VS Code 1.150・2026-12-09 | Loomo は本文から言語を決める（§24.28）。コード生成の誘いは内蔵 AI の話 |
| 1 つのエージェントのセッションが複数のフォルダー・リポジトリにまたがる | VS Code 1.150・2026-12-09 | Copilot のエージェントの話。Loomo の部屋は既にマルチルート（§40） |
| フックに `model` と `context_window_size` が渡る | Claude Code 2.1.345・2026-12-10 | 袖に出す材料にはなるが、Claude Code が自分の画面で既に出している（〜Support は相手の道具が出しているものを並べない） |
| 提案された次の作業・セッションの名前変更・前後のプロンプトへ移る | Claude Code 2.1.339 の VS Code 拡張・2026-12-07 | VS Code の Claude パネルの UI。Loomo では Claude Code はターミナルの中で動く |
| 全画面で Shift+クリックで範囲を選ぶ | Claude Code 2.1.345・2026-12-10 | Claude Code 側の機能。Loomo の Terminal は Shift+クリックをローカルの選択に使う |
| 保存した作業場の一覧と名前での起動を CLI で | PowerToys v0.103（開発プレビュー）・2026-12-11 | Loomo は `--workspace <フォルダー>` で開ける（`DefaultAppRegistration.cs:155`）。名前で呼ぶ必要が薄い |
| Command Palette の Adaptive Card のグラフ・性能モニター・トレイのクイック操作 | PowerToys v0.103（開発プレビュー）・2026-12-11 | ランチャーの見た目。部屋に効かない |
| プラグインの砂箱・ホームに結果を置く・別プラグインの操作を結果に使う | Wox v2.5.2-beta.1・2026-12-09 | 拡張機能エコシステム（§19.9 やらない）。ホームは最近使ったコマンド（§24.37）が担う |
| `:restart` で配置とバッファを残して再起動・`:bcd`・`'winpinned'` | Neovim v0.13.0・2026-12-09 | 再起動と復元は乗り換え（§34・`StableInstall`）で既にある。ほかはエディタ内部の作り |

## 既にあった（誤認防止）

| 機能 | 製品 | Loomo の該当（§・コード） |
|---|---|---|
| マルチカーソル | Neovim v0.13.0 | Editor パッケージに `MultiCursorManager`（`C:\Projects\Editor\src\Editor.Controls\MultiCursorManager.cs`） |
| ターミナルの出力をエディタのタブで開く | Zed v1.33.0-pre | パレットの「コマンドの出力をエディタで開く」（§24.21、`TerminalOutputsFeature.cs:97-120`）。足りないのは選択の方だけ（推す 4） |
| 開いているタブの一覧を Claude に渡す | Claude Code 2.1.345 の VS Code 拡張 | MCP の `what_human_sees` が「ほかに開いているファイル」を返す（`LoomoMcpServer.cs:543`、§45.5） |
| 外でファイルが変わったら読み直す（`'autoread'` がファイルの見張りを使う） | Neovim v0.13.0 | 開いているタブの外部変更に追従（§24.57） |

## 調べた範囲

- 前回と同じ 50 のリポジトリを GitHub API（`repos/*/releases`）で洗い、2026-12-06 18:00 UTC より後に出た版の本文を読んだ：
  - Zed v1.32.0（12-09）・v1.33.0-pre（12-09）
  - Claude Code 2.1.339（12-07）・2.1.340（12-08）・2.1.341（12-09）・2.1.345（12-10）・2.1.346（12-11）。IDE・VS Code 拡張・端末・フックの項目を中心に読んだ（Self-hosted runner・クラウド・管理設定・OpenTelemetry は読み飛ばした）
  - GitHub Desktop 3.7.3-beta2（12-07）・4.0.0（12-11）、lazygit v0.68.0（12-12）、atuin v18.27.0（12-09）・v18.28.0（12-12。AI のセッション取り込みと同期の修正が中心で、部屋に効くものは無かった）
  - Zen 1.26b（12-10）、PowerToys v0.103.3431（12-11。開発プレビューで、安定版 0.102 との差分。Command Palette・Workspaces・File Explorer・Peek の節を読んだ）、Wox v2.5.2-beta.1・beta.2（12-09）、Trilium v0.108.1（12-11。修正だけ）
  - Neovim v0.13.0（12-09）。本文はリンクだけなので `runtime/doc/news.txt`（v0.13.0 のタグ）の NEW FEATURES を読んだ
  - tmux 3.8a（12-09。修正版）、PowerShell 7.7.1・7.6.11（12-08。ビルドと SDK の更新だけ）
  - VS Code 1.150（12-09）・1.149.1（12-08）。GitHub の本文は空なので `code.visualstudio.com/updates/v1_150` を読んだ（**ページの要約で読んだ**。Terminal・Workbench の節はページに無かった）
- 読まなかったもの：Logseq と Neovim の nightly、Files v4.4（前回読了）。
- 12-06 より後に新しい版が無かったもの：SourceGit・Gitnuro・gh-dash・jj・Windows Terminal・Ghostty・WezTerm・Warp・Helix・Alacritty・Tabby・Git Extensions・GitButler・zellij・kitty・Yaak・yazi・Rio・contour・RAD Debugger・Insomnia・Bruno・jjui・GitLens・lazydocker・magit・WinMerge・Obsidian・nushell・edit・bat・fzf・ripgrep・Lapce・Pulsar。
- 今回調べていないもの：Visual Studio・JetBrains（前々回、18.12.1・Rider 2026.3 より後の版は見つからなかった）、Chrome／Edge DevTools（前回、一覧が取れなかった）、Cursor／Windsurf（AI が主役）、Arc（開発停止）、Notion（クラウド前提）。
