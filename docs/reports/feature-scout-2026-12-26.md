# 他ツールの新機能からの取り込み候補（2026-12-26・焦点：全領域・期間：直近 6 か月）

前回（`feature-scout-2026-12-21.md`）から 5 日しか経っていない。前回と同じ 50 のリポジトリで **2026-12-19 より後**に出た版と、
前回まで読めていなかった Chrome DevTools（7 月以降の 3 号）を読んだ。年末で各製品とも出た版が少なく、推すものは 4 件。

## まず手を付けるなら

1. 消した側と直した側の競合で、直した側が元から何を変えたかを差分で見せる（S・Loomo のみ）
2. 競合のブロックごとに、その側の行を書いたコミットへ飛ぶ（M・Loomo のみ）
3. ターミナルで横のホイールをアプリへ送る——Claude Code の全画面表示で、幅の広い表を横に送れる（S〜M・Terminal）

## 推す

### 1. 消した側と直した側の競合で、直した側が元から何を変えたかを差分で見せる（元：Git Extensions 7.3.0・2026-12-22）
- 出典：https://github.com/gitextensions/gitextensions/releases/tag/v7.3.0 （#13345「offer a diff when the local or remote version is missing」）・
  https://github.com/gitextensions/gitextensions/pull/13345
- 元の機能：片方が消し、もう片方が直したファイルの競合（modify/delete）で、解決の画面から「元（base）と、残っている側」の差分を開ける。
  差分は見るためのもので、解決はその後に人が選ぶ（消す／直した方を残す）。
- Loomo でやると：Diff ペインの競合の表示でマーカーの無い競合は「ファイル全体の競合」（`IsWholeFileConflict`）になり、ours・theirs の中身を並べて
  どちらかを採る。消した・直したの競合では片側が空になるので、**直した側が何を変えたのか**はそこから読めない。消してよいかを決める材料は
  まさにその差分。帯に「元からの変更を見る」を置き、base → 残っている側の差分をその場（または Diff ペインのアドホック比較 §24.5）で出す。
  ペインを出ずに判断できる＝部屋の中の素材の流れ。
- いまの Loomo：部分的にある。三つの面は既に読んでいるが base を捨てている：`src/Loomo.App.Inspect/ViewModels/Diff/DiffConflictViewModel.cs:214`
  （`var (_, ours, theirs) = await _git.ForItem(item).GetConflictSidesAsync(...)`。`GitDiffService.cs:87` は base・ours・theirs の三つを返す）。
- 作業の置き場：Loomo のみ
- 規模：S（材料は取れている。差分を出す口を足し、片側が空のときだけ見せる）
- 関連：§24.5・§24.88（衝突の予告）・§24.115

### 2. 競合のブロックごとに、その側の行を書いたコミットへ飛ぶ（元：lazygit v0.69.0・2026-12-25）
- 出典：https://github.com/jesseduffield/lazygit/releases/tag/v0.69.0 （Blaming improvements：「You can now blame the "ours" or "theirs" hunks of a merge conflict」・#6375）
- 元の機能：マージの競合の ours／theirs の塊に「行の出どころ」を掛け、ぶつかっている行がどのコミットから来たかを辿れる。
- Loomo でやると：Diff ペインの競合の表示で、各ブロックの「自分側」「相手側」に「この行を書いたコミット」を足す。自分側は `HEAD`、相手側は
  `MERGE_HEAD`／`REBASE_HEAD`／`CHERRY_PICK_HEAD` のそのファイルを blame し、ブロックの行を中身で突き合わせてコミットを出す。押すと Git ペインで
  そのコミットを開く（§24.103 のとおり軌跡の点にもなる）。なぜぶつかったか（誰が・どの意図で書いた行か）を、競合の画面から Git ペインへ運んで読める。
- いまの Loomo：未実装。競合の表示（`DiffConflictViewModel`・`DiffConflictDisplayMapper`）に blame・履歴への口は無い（`blame`／`LineOrigin` を引いて 0 件）。
  blame の解析は `GitLineOrigins`（§24.123）に既にあり、`git blame --porcelain` の読み方はそのまま使える。
- 作業の置き場：Loomo のみ
- 規模：M（相手側の頭の決め方がマージ・リベース・チェリーピックで違う。リベース中は ours／theirs の意味が入れ替わるので見出しも合わせる）
- 関連：§24.38（選んだ行の履歴）・§24.42（blame）・§24.103・§24.123

### 3. ターミナルで横のホイールをアプリへ送る（元：Claude Code 2.1.354・2026-12-21）
- 出典：https://github.com/anthropics/claude-code/releases/tag/v2.1.354 （「Added horizontal scrolling with the mouse for wide tables and code blocks in fullscreen」）
- 元の機能：Claude Code の全画面表示（fullscreen）で、幅の広い表やコードブロックをマウスで横に送れる。折り返しに戻すのは `CLAUDE_CODE_HORIZONTAL_SCROLL=0`。
- Loomo でやると：Claude Code は Loomo のターミナルに住んでいる（§38）。全画面表示はマウスを報告させて動くので、Terminal が横のホイール
  （チルトホイール・タッチパッドの横の動き）を xterm のボタン 66／67 として送れば、Claude の返事の広い表を横に送って読める。いまは横の動きが
  捨てられるので、Loomo の中では Claude Code のこの機能が効かない。
- いまの Loomo：未実装（Terminal 側）。`C:\Projects\Terminal\src\Terminal.Controls\Tabs\TerminalMouseCoordinator.cs:80` の `ResolveWheel` は縦の 64／65 だけを送る。
  WPF には横ホイールのイベントが無く、`WM_MOUSEHWHEEL` を受けるフックも無い（`TerminalTabView.xaml.cs:3062` の `TrySendMouseWheelEvent` は `MouseWheelEventArgs` だけ）。
- 作業の置き場：Terminal（`TerminalTabView` に `WM_MOUSEHWHEEL` のフック、`ResolveWheel` に横の 66／67 を足す。マウスを報告させていないときは何もしない）。NuGet 公開が要る。
  Claude Code が 66／67 で受けるかは、作る前に実際の Claude Code へ流して確かめる（受けなければこの候補は落とす）。
- 規模：S〜M（フックと符号は小さい。確かめは実際の Claude Code の全画面表示で行う）
- 関連：§38・§34

### 4. パレットの行から、その操作のキーを決める・よく使うのにキーの無いものに勧める（元：Obsidian 1.16.2・2026-12-22／Wox v2.5.4・2026-12-23）
- 出典：https://obsidian.md/changelog/2026-12-22-desktop-v1.16.2/ （Command palette：「a menu to pin/unpin commands or go to their hotkeys」）・
  https://github.com/Wox-launcher/Wox/releases/tag/v2.5.4 （Hotkeys：「Wox suggests up to three available shortcuts for queries you type often」）
- 元の機能：Obsidian はパレットの行のメニューから、そのコマンドのキーの設定へ直接行ける。Wox はよく打つ問い合わせに、空いているキーを 3 つまで勧め、
  受ける・変える・勧めを止める、を選べる。
- Loomo でやると：パレット（§24.2）の `>` の行に「キーを割り当てる」を置き、キーボードショートカットの設定をその行に絞って開く。さらに、
  パレットの履歴（§24.37 `palette-history.json`・50 件）で何度も実行しているのにキーの無い操作に、行の右へ「キーを付ける？」を出し、空いているキーを
  勧める。人の動線（いつもパレットから引いている操作）を、その人のキーへ縮める。
- いまの Loomo：部分的にある。キーの付け替え（`KeybindingSettings.Overrides`・`KeybindingsViewModel`）と、パレットからキーボード設定を開く行
  （`src/Loomo.App/Views/Shell/Navigation/ShellWindow.CommandPalette.cs:251`）はあるが、**特定の行からその操作のキーへ**行く口と、勧めは無い。
- 作業の置き場：Loomo のみ
- 規模：S（行からキー設定へ）＋ S〜M（勧め：履歴の数え方・空いているキーの選び方・勧めを止める設定）
- 関連：§24.2・§24.37

## 検討したが見送り

| 機能 | 製品・版 | 見送り理由 |
|---|---|---|
| エージェントのセッションの参照（`refs/agents/**`・`refs/sessions/**`・`refs/*/checkpoints/**`・`refs/copilot/**`・`refs/jj/keep/**`）をコミット一覧から外す・片付けの候補にする | Git Extensions 7.3.0・2026-12-22（#13402・#13420） | §24.119 と同じ形で S だが、手元の 5 リポジトリで見つかったのは Editor の `refs/codex/turn-diffs/checkpoints/…` 1 本だけで、**tree を指すので `git log --all` に出ない**（確かめた）。Claude Code は参照を作らない。Copilot アプリを使い始めたら効くので、そのとき §24.119 の除外に足せばよい |
| コミット一覧に出すブランチを手で選ぶ（全部と 1 本の間）・ブランチ札に乗ったら祖先でない枝を薄くする | lazygit v0.69.0・2026-12-25／Git Extensions 7.3.0（#13063） | Loomo は「すべて」か「1 本に絞る」（`GitSessionView.xaml:924`）。並行のワークツリーを並べて読むのは §24.17 の比較の足場が受けている。一覧の見せ方の細部 |
| ステージ済みと未ステージを別の区分に分け、両方にあるファイルは両方に出す | lazygit v0.69.0・2026-12-25 | Loomo は差分の中で行ごとにステージの印を変える作り（§24.18）。区分を割ると、印で読む今の形と二重になる |
| 「ステージ済みの変更だけ捨てる」 | lazygit v0.69.0・2026-12-25（#6378） | 操作の細部。部屋の性質に効かない |
| 移動したコードの元の行を、似た行から当て推量で探して blame を続ける | lazygit v0.69.0・2026-12-25（#6373） | 候補を順に回す当て推量で、行の履歴（§24.38・`git log -L`）の確かさと合わない |
| 組み込みの差分の見た目（delta 風） | lazygit v0.69.0 | Loomo の差分は既にエディタ 2 つ・構文色・行内の違い（§24.6・§24.16・§24.25） |
| rerere が当たったらリベースを自動で続ける | Git Extensions 7.3.0（#13243） | Loomo は rerere を扱っていない。人が見ないまま続けるのは §24.99 の「次の一手を添える」と逆向き |
| ブラウザの Boosts に JavaScript（開いたら走るサイトごとのスクリプト） | Zen 1.28b・2026-12-23 | 2026-10-25 の回と同じ判断（ページの見た目の改造で §21.5.1 の外）。手で呼ぶスクリプトは §24.106 にある |
| ブラウザのページの明暗を、アプリのテーマに合わせる | VS Code 1.152 Insiders・2026-12-16 | Loomo は WebView2 の `PreferredColorScheme` を設定しておらず、ページは OS の明暗に従う（`PreferredColorScheme` を引いて 0 件）。S で済むが、周辺視野・素材の流れ・復元・動線のどれにも効かない。見た目の揃えとして別に頼まれれば入れる |
| Markdown のエディタに PR のレビューのスレッドを出す | VS Code 1.152 Insiders・2026-12-16 | §42（エディタの行に PR のコメント）が実際の PR でまだ確かめられていない。広げるのはその後 |
| 「エディタを新しいウィンドウへ」の窓を最大化で開く・ツールバーに入るだけ出す | VS Code 1.152 Insiders・2026-12-15 | 操作の細部 |
| デバッグのコンソールの絞り込みに一致数・プリセット | VS Code 1.152 Insiders・2026-12-16 | デバッガーは 2026-12-12 に撤去済み |
| 同じ会話を別の端末でも開いているときの注意 | Claude Code 2.1.354・2026-12-21 | Claude Code が自分で出す。Loomo が重ねて出す理由が無い |
| 全画面表示の画像のサムネイル（iTerm2 3.7.9 以降だけ） | Claude Code 2.1.354・2026-12-21 | Terminal は `OSC 1337;File=` を既に描ける（`TerminalTabView.InlineImages.cs`）が、Claude Code は端末の名乗りで iTerm2 と判定している。名乗りを偽ると、ほかの iTerm2 向けの振る舞いまで変わる。Claude Code が判定を広げたら何もしなくても効く |
| Year in Review（よく開いたもの・忙しい時間帯の 1 年分） | Wox v2.5.4・2026-12-23 | 期間限定の振り返りの催し。1 日の振り返りは §24.23 にある |
| ノートに期日の通知（リマインダー）・タスクの一覧 | Trilium v0.109.0・2026-12-25 | 時刻で知らせるのは予定表の役目で、部屋の道具ではない。§24.71 の「あとで」は「時間が経つだけでは戻さない」と決めてある |
| `file:-1` で末尾の行を開く・負の行番号 | Microsoft Edit 2.1.0・2026-12-24 | 操作の細部。ツールがこの形でリンクを出すことはまず無い |
| 行編集で括弧と引用符を自動で閉じる・新しい描画 | Nushell 0.118.0・2026-12-19 | シェル側の機能。Loomo の端末はシェルの行編集に手を出さない |
| Workspaces のコマンドライン（保存した配置を名前で開く） | PowerToys v0.103.3551・2026-12-22 | 部屋の場所を外から開く口は `loomo://`（§24.59）がある |
| Command Palette のファイル検索・トレイのメニュー・Performance Monitor | PowerToys v0.103.3551 | OS のランチャーの話。Loomo のパレットは部屋の中の操作 |
| Network の Resend・Edit and resend as fetch・`console.table` を Markdown／CSV でコピー・バイナリのペイロード表示 | Chrome DevTools 152（2026-08-25）・Chrome 153/154 号（2026-09-22） | ブラウザペインは WebView2 で、DevTools は Edge のものがそのまま開く。Loomo が足すものではない |
| DevTools MCP（ログポイント・ヒープスナップショットの解析・WebAuthn の仮想認証器ほか） | Chrome 157/158 号（2026-11-13） | AI が別のブラウザを動かす道具。ブラウザペインの不具合を Claude に渡す口は `browser_errors`（§45.5）がある |

## 既にあった（誤認防止）

| 機能 | 製品 | Loomo の該当（§・コード） |
|---|---|---|
| Claude が人を待っているとき、別の窓にいても知らせる | Claude Code 2.1.354 の VS Code 拡張（`claudeCode.systemNotifications`） | 承認待ちはフックで受け、袖のバッジに出し、Loomo が裏ならタスクバーを点滅させる（`ClaudeHooksFeature.cs:10`・`ShellWindow.PaneActivity.cs:77`） |
| パレットのコマンドを英語の名前でも引ける | Obsidian 1.16.2 | コマンドの ID から英語の語を作って引く（`PaletteCommand.Keywords`・`PaletteKeywords.FromId`、e1986fb7） |
| 過去のコミットを fixup コミット＋autosquash で直す | Git Extensions 7.3.0（#13375） | `GitRebaseService.cs:28`（一時の fixup を作って autosquash）・§24.123 |
| bisect を一覧で扱う | Git Extensions 7.3.0 | §24.100 |
| プレフェッチの参照を一覧から外す | （前回 GitLens 19.8.0） | §24.119・`GitLogQuery.ExcludePrefetchRefs` |
| 端末のインライン画像（iTerm2 の `OSC 1337`・Sixel・Kitty） | — | Terminal の `TerminalTabView.InlineImages.cs`・`SixelDecoder.cs` |

## 調べた範囲

- 前回と同じ 50 のリポジトリを GitHub API（`repos/*/releases`）で洗い、2026-12-19 より後に出た版の本文を読んだ：
  - Claude Code 2.1.354（12-21）は全項目を読んだ（Bedrock・Vertex・Foundry・自前のランナー・Remote Control の細部は読み飛ばした）。2.1.355〜2.1.357 は本文が版の告知だけ、2.1.358 は auto mode の修正だけ
  - lazygit v0.69.0（12-25）、Git Extensions v7.3.0（12-22。主な PR の本文も読んだ：#13402・#13245・#13358・#13420・#13243・#13375・#13345・#13063）、
    gh-dash v4.28.1（12-24。修正だけ）。GitButler 0.23.7・SourceGit v2026.26・gh-dash v4.28.0 は前回に読了
  - Zen 1.28b（12-23）、Windows Terminal v1.26.3552.0・v1.25.3551.0（12-22。修正だけ）、zellij v0.46.2（12-23。修正だけ）
  - Nushell 0.118.0（12-19）：ブログ `https://www.nushell.sh/blog/2026-12-19-nushell_v0_118_0.html` の Highlights だけ読んだ。その後の Additions 以下（約 24 万字）は**読んでいない**
  - PowerToys v0.103.3551（12-22・安定版）・v0.104.3561／3571／3581（12-23〜12-25・開発プレビュー）、Wox v2.5.4（12-23）
  - Obsidian 1.16.2（12-22・一般公開）と、その中身の 1.16.0（12-02）・1.16.1（12-09）の changelog ページ
  - Microsoft Edit v2.1.0（12-24）、Trilium v0.109.0（12-25。主要な節を読み、細かい不具合の一覧は読み飛ばした）
  - VS Code：安定版は 1.151.1（12-19・セキュリティの修正だけ）。1.152 は Insiders のページ `https://code.visualstudio.com/updates/v1_152`（最終更新 12-17）を読んだ。**正式版はまだ出ていない**
- Chrome DevTools：前回まで読めていなかったので、期間内の 3 号を読んだ——Chrome 152（2026-08-25）、「October 2026」号（2026-09-22・Chrome 153/154）、
  「December 2026」号（2026-11-13・Chrome 157/158）。**Chrome 155／156 の号は見つけられず、読んでいない**
- 12-19 より後に新しい版が無かったもの：Zed・GitLens・GitButler・SourceGit・Gitnuro・GitHub Desktop・atuin・fzf・Yaak・Insomnia・RAD Debugger・jj・Ghostty・WezTerm・Warp・Helix・
  Alacritty・Tabby・tmux・kitty・yazi・Rio・contour・Bruno・jjui・lazydocker・magit・WinMerge・PowerShell・bat・ripgrep・Pulsar・Files・Neovim（正式版）
- 読まなかったもの：Neovim・Logseq・Lapce の nightly。
- JetBrains 2026.3（11 月）は以前の回で扱い済み。Visual Studio は今回も一次情報を当たっていない。

### 出典
- https://github.com/anthropics/claude-code/releases/tag/v2.1.354
- https://github.com/jesseduffield/lazygit/releases/tag/v0.69.0
- https://github.com/gitextensions/gitextensions/releases/tag/v7.3.0 ・ https://github.com/gitextensions/gitextensions/pull/13345 ・ https://github.com/gitextensions/gitextensions/pull/13402
- https://obsidian.md/changelog/2026-12-22-desktop-v1.16.2/
- https://github.com/Wox-launcher/Wox/releases/tag/v2.5.4
- https://github.com/zen-browser/desktop/releases/tag/1.28b
- https://code.visualstudio.com/updates/v1_152
- https://developer.chrome.com/blog/new-in-devtools-152 ・ https://developer.chrome.com/blog/new-in-devtools-october-2026 ・ https://developer.chrome.com/blog/new-in-devtools-december-2026
- https://www.nushell.sh/blog/2026-12-19-nushell_v0_118_0.html
- https://github.com/TriliumNext/Trilium/releases/tag/v0.109.0 ・ https://github.com/microsoft/edit/releases/tag/v2.1.0 ・ https://github.com/microsoft/PowerToys/releases/tag/v0.103.3551

## 実装済み（2026-12-26）

推す 1〜4 を全部入れた。

| 推す | 入れたもの | 設計 |
|---|---|---|
| 1 | マーカーの無い競合で、どちらが消して直したかと、元の版 → 残っている側の差分 | §24.124 |
| 2 | 競合の現在地の帯に [Ours を書いたコミット] [Theirs を書いたコミット]（Git ペインで選ぶ） | §24.125 |
| 3 | 端末で横のホイールを xterm のボタン 66／67 として送る（Terminal 1.0.72・公開済み） | §24.127 |
| 4 | パレットの行で Ctrl+Enter／右クリック → 空いているキーから割り当てる・設定で決める、よく使う操作への勧め | §24.126 |
