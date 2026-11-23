# 他ツールの新機能からの取り込み候補（2026-11-23・焦点：全領域・期間：直近 6 か月）

前回（`feature-scout-2026-11-18.md`）までで、期間内の主要製品は読み終えている。今回は **11-18 以降に出た版** と、前回「確かめられなかった」とした
**Rider 2026.3**（公式ブログで正式版の告知 11-10 を確かめた）を読んだ。

## 推す

### 1. `OSC 9;9`（ConEmu の作業フォルダー）を、通知ではなく作業フォルダーとして読む（元：kitty 0.51.0・2026-11-18）
- 出典：https://sw.kovidgoyal.net/kitty/changelog/ （0.51.0 の Escape codes：「ConEmu OSC 9;9 is now treated as a working directory report (like OSC 7) rather than a desktop notification」）
- 元の機能：`ESC ] 9 ; 9 ; "C:\path" ST` を、デスクトップ通知ではなく作業フォルダーの申告（OSC 7 と同じ）として扱う。
- Loomo でやると：Windows Terminal の公式の手順（「同じフォルダーで新しいタブ・ペインを開く」）と oh-my-posh の `pwd: osc99` は、pwsh のプロンプトから
  **毎回** `OSC 9;9` を出す。Windows Terminal から来た人のプロファイルはこれを出していることが多い。いまの Loomo は、それを
  **プロンプトのたびに通知として受け取る**。通知欄に「9;C:\…」が積もり、右下にトーストが出て、見ていないタブなら袖に 🔔 が付き、Loomo が裏ならタスクバーが点滅する（§24.49）。
  しかも作業フォルダーは分からないままで、分割で同じフォルダーに開くこと（`ShellWindow.ViewportSplit.cs:90` の `View.WorkingDirectory`）が効かない。
  9;9 を OSC 7 と同じ `CurrentDirectoryChanged` に流せば、周辺視野（通知欄・袖・タスクバー）の雑音が消え、作業フォルダーも分かるようになる。
- いまの Loomo：未実装。Terminal の `AnsiTerminalBuffer.cs:1922-1940` は `9;4`（進捗）だけを分け、ほかの OSC 9 はすべて
  `TerminalDesktopNotification` にする。OSC 7 は `AnsiTerminalBuffer.cs:1961-1965` で `CurrentDirectoryChanged` へ流している。
  Loomo も Terminal も、作業フォルダーを自分で申告するシェル統合は持っていない（`]7;` を出すスクリプトは無い）。そのため作業フォルダーが分かるのは、ユーザーのプロンプトが OSC 7 を出しているときだけ。
- 作業の置き場：Terminal（`9;9;` を `OscDecoder` で読み、引用符付きの Windows のパスを `CurrentDirectoryChanged` へ流す。`9;9` 以外の OSC 9 はいまのまま通知にする。
  テストは `OscDecoderTests` と `AnsiTerminalBufferTests`）。NuGet 公開と Loomo のピンの更新が要る。
- 規模：S（振り分けを 1 か所足し、パスを読み、テストを書く）
- 関連：§24.49、§24.35、§34

### 2. Loomo が裏にいる間に鳴ったベルは、ターミナルが見えていてもタスクバーで知らせる（元：kitty 0.51.0・2026-11-18）
- 出典：https://sw.kovidgoyal.net/kitty/changelog/ （0.51.0 の Tab bar：「The bell indicator now shows for the active window when the OS window is unfocused」）
- 元の機能：kitty の窓にフォーカスが無ければ、いま前に出ているウィンドウでベルが鳴ったときも、タブの帯に印を出す。
- Loomo でやると：いまの Loomo は、ペインが見えていればベルを「見ている」と扱う。そのため、**Loomo の窓の後ろで別のアプリを使っている間**に、
  見えているタブでビルドや `claude` がベルを鳴らしても何も起きない（袖の印もタスクバーの点滅も無い）。見えていないタブなら点滅するので、
  見えているタブのほうが知らせが届かないという逆転になっている。「見ている」を「ペインが見えていて、しかも Loomo が前にいる」に変える。
  Loomo が裏なら、見えているタブのベルでもタスクバーを点滅させ（`FlashTaskbarUntilForeground`）、前に戻ったら消す。
  人が部屋を離れている間に呼ばれたことが、戻る前に分かるようになる（周辺視野）。OSC 9／777 の通知（§24.49）も同じ判定を通る。
- いまの Loomo：部分的にある。ベルを残す判定は `IsPaneWatched` で、ペインが見えているかしか見ない（`src/Loomo.App/Views/Shell/Activity/ShellWindow.PaneActivity.cs:192-194`）。
  `PaneActivityTracker.TerminalBellRang`（`src/Loomo.App/Services/Diagnostics/PaneActivityTracker.cs:264`）は、見えていれば false を返す。点滅（`ShellWindow.PaneActivity.cs:79-80`）はその後ろにあるので、ここまで届かない。
- 作業の置き場：Loomo のみ。
- 規模：S。判定を 1 つ変え、前に戻ったときに消す処理を足す。別窓に切り離したターミナル（`Detach/`）では、その窓が前にいるかで判定するよう確かめる。
- 関連：§24.35、§24.49

### 3. 言いつけの裏のワークツリーにも、§24.48 の「引き継ぐもの」を持っていく（元：Rider 2026.3・2026-11-10／GitButler 0.23.5 `but worktree recycle`・2026-11-20）
- 出典：https://blog.jetbrains.com/dotnet/2026/11/10/rider-2026-3-release/ （「Rider copy your local project configuration into new Git worktrees for parallel workflows」）／
  https://github.com/gitbutlerapp/gitbutler/releases/tag/release/0.23.5 （CLI：「reuses a clean archived worktree for a new branch and keeps its build output and dependencies」）
- 元の機能：Rider は、新しいワークツリーへ手元のプロジェクトの設定を写す。GitButler は、片付けたワークツリーを使い回し、ビルドの出力と依存を残す。
- Loomo でやると：Git ペインでワークツリーを作るときは、§24.48 の「引き継ぐもの」（`loomo.worktreecarry`。`node_modules` はジャンクション、`.env` はコピー）が既に効く。
  ところが**言いつけ（§44.4）の裏のワークツリーには何も持っていかない**。そのため裏の `claude -p` はビルドもテストも動かせないことがあり、仕上がりに付ける「動き」（§44.3）も
  録れない。`recordMotion` はそのワークツリーでアプリを動かすので、依存が無いと動かない。リポジトリに覚えてある引き継ぐものを、`worktree add` の直後に
  `GitWorktreeCarryOver` で持っていく。片付けは `git worktree remove --force` を直に呼ばず、ジャンクションを先に外す `GitWorktreeService.RemoveAsync` の道を通す。
  そうしないと、リンクの先（人間の作業ツリーの `node_modules`）まで消しかねない。§24.48 に書いてある危険がそのまま当てはまる。
  人間が採る前に、裏で動作まで確かめた仕上がりが届くようになる（素材の流れ：言いつけ → 動き → 採る）。
- いまの Loomo：部分的にある。Git ペインからの作成では引き継いでいる（`src/Loomo.App/ViewModels/Git/GitSessionViewModel.Worktrees.cs:163-173`・`src/Loomo.Services/Git/GitWorktreeCarryOver.cs`）。
  言いつけは素の `worktree add` だけで（`src/Loomo.Services/Orders/OrderService.cs:137`）、片付けも `worktree remove --force` を直に呼ぶ（同 `:253-259`）。
- 作業の置き場：Loomo のみ（`Loomo.Services` の中で完結する）。
- 規模：S〜M。持っていくのは数行で済む。片付けの道をジャンクション対応に寄せる部分と、「ジャンクションを外してから消す」テストで M 寄りになる。GitButler のような使い回しは入れない。
  使い回すと、前の言いつけの残りが次の仕上がりに混ざるため。
- 関連：§44.4、§44.3、§24.48

### 4. リポジトリの帯で、同じ名前のリポジトリを見分けられるようにする（元：Zed v1.29.1・2026-11-18）
- 出典：https://github.com/zed-industries/zed/releases/tag/v1.29.1 （Git：「Improved the Git Panel's repository selector to distinguish repositories that share the same directory name」）
- 元の機能：Git パネルのリポジトリの選択で、フォルダー名が同じリポジトリを区別できるように見出しを付ける。
- Loomo でやると：ワークスペースのフォルダーを含むリポジトリの見出しは、フォルダー名そのもの（`enclosing.Name`）になる。そのため、同じ名前のフォルダーが 2 つあると
  帯の一覧で見分けられない（`C:\Projects\Loomo` と、別の場所に置いたワークツリー `…\wt\Loomo` など）。いまは選んだ後の ToolTip でしかパスが分からない。
  名前がぶつかったときだけ、ぶつからなくなるまで親フォルダーを前に足す（`wt/Loomo`・`Projects/Loomo`）。ぶつからないときの見出しは変えない。
  複数ルートの部屋で、どのリポジトリを見ているかが一覧の時点で分かる（§40）。
- いまの Loomo：部分的にある。入れ子のリポジトリはフォルダーからの相対パスで出すが、上のリポジトリは名前だけ（`src/Loomo.App/ViewModels/Git/GitRepositoryStripViewModel.cs:110`）。
  一覧の行は `Label` だけを出す（`src/Loomo.App/Views/Git/RepositoryStripView.xaml:17`）。パスは選んだ項目の ToolTip だけ（同 `:49`）。
- 作業の置き場：Loomo のみ（`Build` は純関数なので、テストを足しやすい）。
- 規模：S
- 関連：§40

## 検討したが見送り

| 機能 | 製品・版 | 見送り理由 |
|---|---|---|
| 今のインデントの深さで文書全体を畳む | Zed v1.30.0-pre（11-18・プレビュー） | 部屋に効かない（エディタ単体）。プレビュー版でもある |
| Git の日付の書式（相対／絶対・strftime）をビューごとに選ぶ | Zed v1.29.1 | 部屋に効かない（表示の好み） |
| コミットビューを開いたとき、本文とファイルを展開しておく設定 | Zed v1.29.1 | 部屋に効かない |
| ブランチ名の変更で空白をダッシュにし、結果を先に見せる | Zed v1.29.1 | 部屋に効かない（ダイアログの細部） |
| タイトルバーを隠す設定・which-key をダイアログでも出す | Zed v1.30.0-pre | 部屋に効かない |
| コミットメッセージを作るモデルを選ぶ | Zed v1.30.0-pre | AI を増やす話。コミットメッセージは Claude Code 側 |
| ドックした窓をどのタブにも出す（`os-window-dock`） | kitty 0.51.0 | 下の「既にあった」（ドック） |
| 新しい窓で動かすプログラムを包むスクリプト（`launch_wrapper.py`）・作業フォルダーの変化を拾うウォッチャー | kitty 0.51.0 | 部屋に効かない（kitty の拡張の口の話） |
| タブの帯の外の文字を選んで写す・縦のタブの帯の空き行で切り替え | kitty 0.51.0 | 部屋に効かない |
| 選んだ複数のタブの URL を Markdown でまとめて写す | Zen 1.24.3b（11-18） | 部屋への効き目が小さい。1 タブずつなら TABS の右クリックで写せる（§24.46・`TabsViewModel.cs:1286-1294`）。TABS で複数のタブを選ぶ仕組みは見当たらなかった（`ShellWindow.xaml` の選択モードはブックマーク用だけ）ので、選ぶところから作ることになる |
| ライト用とダーク用で別のテーマを選ぶ | GitButler 0.23.5 | 部屋に効かない（見た目の好み） |
| `/tasks` に予定のタスク・`/loop`・ゴールを並べる、easel の図 | Claude Code 2.1.329（11-19）・2.1.330（11-20） | Claude Code 側の機能。§38 に関わる変更（タイトルの印・IDE プロトコル・OSC 7501）は無い |
| 見出しへのリンク・PDF などの見出しの一覧・テキストノートの Vim モード | Trilium v0.108.0-rc.1（11-21） | 正式版ではない（RC）。見出しへのリンクは §24.109 で入れた |
| スレッドの取り込み・Teams の MCP・`atuin setup` | atuin v18.25.0・v18.25.1（11-20） | AI・クラウド（Atuin for Teams）の話か、設定の手順 |

## 既にあった（誤認防止）

| 機能 | 製品 | Loomo の該当（§・コード） |
|---|---|---|
| 基点のブランチからの変更を全部並べる（Compare Against Base） | Zed v1.29.1 | 比較の基準（作業ツリー／ブランチ／分岐点／ワークツリー／リビジョン）を Git パネルと Diff ペインで共有（`src/Loomo.App/ViewModels/Git/GitCompareBaseViewModel.cs`） |
| blame からコミットを開くと、そのファイルまで送る | Zed v1.29.1 | blame の右クリックのコミットの差分は、ファイルと元の行を渡して開く（`src/Loomo.App/Views/Shell/Editor/ShellWindow.SelectionActions.cs:258-266` の `DiffOpenTarget.CommitFile`） |
| ブックマークを一覧で探してプレビュー | Zed v1.29.1 | 軌跡のしおりと「しおり一覧」（§27）。前回（11-14）もプレビュー版で同じ判定 |
| 新しいワークツリーへ手元の設定を写す | Rider 2026.3 | §24.48（Git ペインからの作成）。言いつけの分は上の「推す」の 3 |
| 更新・終了・クラッシュのあと、前の場所で開き直す | GitButler 0.23.5 | ワークスペースの復元（§26・`WorkspaceSnapshot`） |
| リポジトリをホスティングのページで開く | GitButler 0.23.5 | Git ペインの「GitHub で開く」（`src/Loomo.App/Views/Git/GitSessionView.xaml:1160`）、PR・Issue のページ（`ShellWindow.GitHub.cs:113,249`） |
| よくある Git のエラーで、生の出力の代わりに直し方を出す | GitButler 0.23.5 | §24.99（`src/Loomo.Services/Git/GitRefusal.cs`） |
| どのタブにも出るドックした窓 | kitty 0.51.0 | ドック（`ShellWindow.PaneActivity.cs:193` の `_dockActive`・§26） |
| IDE の差分で受け入れたファイルの、末尾の改行と BOM が落ちる | Claude Code 2.1.329 | Loomo は受け入れたとき、Claude が送ってきた中身をそのまま返すだけで、自分ではファイルを書かない（`src/Loomo.App/ViewModels/Shell/ClaudeProposalViewModel.cs:48`）。直ったのは VS Code の拡張の保存の道で、Loomo には当たらない |

## 調べた範囲

- 11-17 以降の版を GitHub API（`repos/*/releases`）で洗い、本文を読んだもの：
  - Zed v1.29.1・v1.29.2・v1.29.3（11-18〜11-20。本文は v1.29.1 を読んだ。後の 2 つは修正だけ）、v1.30.0-pre（11-18。v1.30.1-pre・v1.30.2-pre は読んでいない）
  - kitty 0.51.0（11-18。GitHub の本文は changelog へのリンクだけなので、`sw.kovidgoyal.net/kitty/changelog/` の 0.51.0 の節を読んだ）
  - GitButler 0.23.5（11-20）・GitLens v19.6.1（11-20。修正だけ）・Zen 1.24.3b（11-18）・atuin v18.25.0／v18.25.1（11-20）・Trilium v0.108.0-rc.1（11-21・RC）
  - Claude Code 2.1.328（11-19）・2.1.329（11-19）・2.1.330（11-20）。どれも本文は先頭 9000 字までしか読んでいない（2.1.328・2.1.329 は途中で切れた）
- 前回確かめられなかったもの：Rider 2026.3。公式ブログ（11-10）で正式版の告知を確かめた。What's New のページ（`jetbrains.com/rider/whatsnew/2026-3/`）は JS で描くので
  本文が取れず、EAP にあった「データブレークポイントを右クリックから」が正式版に入ったかは、今回も確かめられなかった。
- 11-18 以降に新しい版が出ていなかったもの：Windows Terminal・Ghostty・WezTerm・Helix・lazygit・Warp（最新は 11-12）・Alacritty・Tabby・zellij・Files・Git Extensions・
  Yaak・jj・SourceGit・tmux・yazi・PowerToys・gh-dash・GitHub Desktop・Rio・Obsidian（最新は 1.15.1、11-12）・VS Code（1.147.0、11-18 は前回読了）・
  Visual Studio（最新は 18.12.1、11-17）。Logseq と Neovim は nightly だけ。
- 見ていないもの：Chrome／Edge DevTools、Cursor／Windsurf（AI が主役）、Arc（開発停止）、Notion（クラウド前提）。理由は前回と同じ。

## 実装済み（2026-11-23）

推した 4 件をすべて入れた。設計は §24.111。

| 推す | 状態 |
|---|---|
| 1. OSC 9;9 を作業フォルダーとして | Terminal 1.0.61 で公開し、Loomo のピンを上げた（実機はローカルの Terminal で確かめた） |
| 2. 裏にいる間のベル | コミット済み |
| 3. 言いつけへの引き継ぎ | コミット済み。**フォルダーは持っていかない**ことにした（ジャンクションだと、裏の `npm install` が人間の `node_modules` を書き換えるため。§44.4 の約束） |
| 4. 同じ名前のリポジトリ | コミット済み |
