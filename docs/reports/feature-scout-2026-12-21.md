# 他ツールの新機能からの取り込み候補（2026-12-21・焦点：全領域・期間：直近 6 か月）

前回（`feature-scout-2026-12-13.md`）で、期間内の主要製品は 12-12 に出た版まで読み終えている。今回は **2026-12-12 15:30 UTC より後に出た版**だけを読んだ
（lazygit v0.68.0 と atuin v18.28.0 は前回に読了）。
物差しは前回と同じ（§23 / §24 / §26 / §27、§19.9 の「やらない」、クラウド・アカウント必須は外す）。「いまの Loomo」は、コードを grep して確かめた結果。
前回までに推したもの・見送ったもの・既にあったものは繰り返していない。

## まず手を付けるなら

1. 見ていない間に終わった Claude のターンで、返事の書き出しを袖に出す（Claude Code 2.1.353）
2. 人がまだ保存していないファイルを Claude が読むとき、そのことを Claude に伝える（Claude Code 2.1.349 の VS Code 拡張）
3. 裏の fetch を、ターミナルで走っている git とぶつけない（GitButler 0.23.6）

## 推す

### 1. 見ていない間に終わった Claude のターンで、返事の書き出しを袖・動いているもの面に出す（元：Claude Code 2.1.353・2026-12-18）
- 出典：https://github.com/anthropics/claude-code/releases/tag/v2.1.353（「Changed desktop notifications on most claude.ai accounts to show the session's name and the start of Claude's reply」）
- 元の機能：デスクトップ通知に、セッションの名前と Claude の返事の書き出しを出す。
- Loomo でやると：見ていないペインで Claude のターンが終わると、いまは袖のバッジが「✳ Claude 入力待ち」になるだけ。終わったのか、質問しているのか、
  詰まったのかは、タブを開くまで分からない。そこで、そのターンの最後の返事の書き出し（1 行・60 字くらい）を、袖のバッジのツールチップ・動いているもの面（§24.54）の行・
  TABS の 2 行目（§24.53）に出す。複数の Claude を並べて回しているとき、どれに先に戻るかを周辺視野で決められる（§24.1）。
- いまの Loomo：部分的にある。ターンの終わりは見ていない印として残している（`src/Loomo.App.Logic/Services/Diagnostics/PaneActivityPresentation.cs:107-116`）が、
  文言は固定（同 `:139`）。返事の中身はどこにも出していない（`LastAssistant` などを grep して 0 件）。セッションの題とコンテキスト量は見出しのツールチップに出している
  （`ClaudeHooksFeature.cs:93-115`）ので、記録を裏で読む経路（`ClaudeSessionCatalog.Read`）は既にある。
- 作業の置き場：Loomo のみ
- 規模：S（Stop フックの受け口 `ClaudeHooksFeature.Receive` で記録の最後の assistant の文を裏で読み、タブの様子に持たせる。Stop の入力に本文が載るかは要確認。載らなくても記録から読める。
  秘密は `SecretRedactor` を通す）
- 関連：§24.1・§24.53・§24.54・§38

### 2. 人がまだ保存していないファイルを Claude が読むとき、そのことを Claude に伝える（元：Claude Code 2.1.349 の VS Code 拡張・2026-12-16／2.1.353・2026-12-18）
- 出典：https://github.com/anthropics/claude-code/releases/tag/v2.1.349（「[VSCode] Improved Autosave to also save a file before Claude reads it with simple shell commands such as `cat` or `head`」）、
  https://github.com/anthropics/claude-code/releases/tag/v2.1.353（「[VSCode] Fixed Claude not knowing that a file it reads has unsaved changes when they could not be saved or Autosave is off」）
- 元の機能：Claude がファイルを読む前に、エディタの未保存の変更を保存する。保存できないとき（自動保存が切れているときも）は、未保存の変更があることを Claude に伝える。
- Loomo でやると：人がエディタで書きかけのまま Claude に「このファイルを直して」と頼むと、Claude はディスクの古い中身を読んで、それを元に直す。そのあと §24.57 の
  「未保存ならバーで尋ねる」が出て、人はどちらを残すか選ぶことになる。Loomo には自動保存が無い。そこで、勝手に保存するのではなく、**Claude に知らせる**ほうを取る。
  PreToolUse フック（Read／Edit／Grep と、`cat`・`Get-Content` のようなシェルの読み取り）で、対象のファイルが Loomo で未保存なら、そのことを Claude に返す。
  「保存してから読む」かどうかは人が決められる設定にする。人の机の上にあるもの（書きかけ）と Claude が見ているものを揃える話で、§45.5 の `what_human_sees` と同じ向き。
- いまの Loomo：部分的にある。IDE の道具 `checkDocumentDirty`／`saveDocument` には答えている（`src/Loomo.Services/ClaudeCode/ClaudeIdeTools.cs:48-50, 72-73`）。
  `what_human_sees` も未保存の印を返す（§45.5）。ただし、どちらも Claude が聞いたときだけ。フックで入れているのは Notification・SessionStart・UserPromptSubmit・Stop だけで
  （`src/Loomo.Services/ClaudeCode/ClaudeHookBridge.cs:143`）、読む前に割り込む口が無い。
- 作業の置き場：Loomo のみ（フックの橋 `Loomo.McpBridge` に PreToolUse を足す。Loomo の外では何もしないという決まりはそのまま守る）
- 規模：M（橋の受け口・未保存のタブの照会・シェルのコマンドからパスを拾う（`ClaudeSessionWork.CommandPaths` が使える）・設定。PreToolUse が `additionalContext` を返せるかは
  Claude Code の文書で確かめる。返せなければ `permissionDecision: "ask"` と理由で人に出す）
- 関連：§38・§45.5・§24.57

### 3. 裏の fetch を、ターミナルで走っている git とぶつけない（元：GitButler 0.23.6・2026-12-18）
- 出典：https://github.com/gitbutlerapp/gitbutler/releases/tag/release/0.23.6（「Fetching now retries when another process, such as an agent, fetches the same repository at the same time, instead of failing with "cannot lock ref …"」）
- 元の機能：別のプロセス（エージェントなど）が同じリポジトリを同時に fetch したとき、`cannot lock ref` で失敗せずにやり直す。
- Loomo でやると：Loomo は裏で一定の間隔で `fetch --all --prune` する（§24.92）。そのとき人や Claude がターミナルで `git pull`／`git fetch` を回していると、**ターミナル側**が
  `cannot lock ref` で落ちることがある。人から見ると、部屋が自分の作業を邪魔したことになる。(1) どれかのターミナルの前面で git が走っている間（OSC 133 の C〜D・§24.53 の
  `RunningCommand`）は、裏の fetch をその回だけ見送る。(2) Loomo の fetch がロックの競合で失敗したときは失敗に数えず（間隔は延ばさず）、次の刻みでやり直す。
  人が押した fetch／pull がロックの競合で失敗したときは、少し待って 1 回だけやり直す。
- いまの Loomo：部分的にある。Git パネルが忙しい間は譲っている（`src/Loomo.App.Repository/Services/Git/GitAutoFetchScheduler.cs:137-139`）。ターミナルは見ていない。
  失敗はどれも `Failures` に数えて間隔を延ばす（同 `:164-168`）。
- 作業の置き場：Loomo のみ
- 規模：S（スケジューラにターミナルの様子の問い合わせを 1 つ渡し、git の stderr を読み分ける）
- 関連：§24.92・§24.53・§34

### 4. 未コミットの変更が乗っているコミットを、過去のコミットへ取り込むときの先に示す（元：GitButler 0.23.6・2026-12-18）
- 出典：https://github.com/gitbutlerapp/gitbutler/releases/tag/release/0.23.6（「Uncommitted files that depend on an existing commit now have a lock icon; point at it to highlight that commit」）
- 元の機能：未コミットの変更が、まだ積んでいるコミットの行に触れていれば、ファイルに鍵の印を付ける。印を指すと、そのコミットが光る。
- Loomo でやると：Git パネルには、過去のコミットへ取り込む（fixup ＋ autosquash）ための先の選択欄がある。そこで、ステージした変更の行を最後に書いたのが
  まだプッシュしていないコミットなら、そのコミットを候補の先頭に出し「この変更が直している行を書いたコミット」と添える。変更の一覧の行にも同じ印を出し、
  押すとコミット一覧のその行へ飛ぶ。Claude が書いたコミットを人が手で直したあと、直しをどこへ畳むかを探さずに済む。Git ペインを「読む」から「取り込む」へ寄せる流れ（§24.38）。
- いまの Loomo：部分的にある。過去のコミットへの取り込みはある（`src/Loomo.App.Repository/ViewModels/Git/GitPanelViewModel.cs:311, 1502`・
  `src/Loomo.Services/Git/GitRebaseService.cs:28`）。どれへ取り込むかは人が一覧から選ぶ。変更とコミットの結び付きは出していない（`absorb` などを grep して 0 件）。
- 作業の置き場：Loomo のみ
- 規模：M（変更の消えた行・書き換えた行の範囲で `git blame` を、上流より後のコミットに限って回す。行の多いファイルでは背景で回し、時間で打ち切る）
- 関連：§24.38・§24.62・§24.83

### 5. PR がマージされたブランチを、片付けの候補にする（元：GitLens 19.8.0・2026-12-15）
- 出典：https://github.com/gitkraken/vscode-gitlens/releases/tag/v19.8.0（「Adds cleanup after a pull request merges — GitLens now recognizes when a branch's work has landed, offers to delete what's left behind, and stops offering to push it」#6336）
- 元の機能：ブランチの PR がマージされたことに気づき、残ったブランチの削除を勧める。プッシュも勧めなくなる。
- Loomo でやると：スカッシュマージやリベースマージで取り込まれたブランチは、git から見ると「取り込み済み」にならない。リモートのブランチを消さない運用だと
  「上流が消えた」にもならず、§24.69 の片付けに出てこない。`gh pr list --state merged` で、そのブランチの PR がマージ済みかを引き、理由「PR #123 はマージ済み」として
  片付けの候補に入れる。Git パネルのプッシュの誘いも、そのブランチでは控える。
- いまの Loomo：部分的にある。理由は「取り込み済み（git の merged）・上流が消えた・動いていない」の 3 つ（`src/Loomo.Services/Git/GitBranchCleanup.cs:41-50`）。
  PR は「開いている PR があれば選ばない」にだけ使っている（同 `:81-82`）。PR の一覧は開いているものしか取っていない（`src/Loomo.Services/GitHub/GitHubCli.cs:34`）。
- 作業の置き場：Loomo のみ（gh の既存の連携に乗る。gh が無ければ今のまま）
- 規模：S（gh の呼び出し 1 本・理由の種類 1 つ・文言）
- 関連：§24.69・§24.39・§24.27

### 6. .http の応答を数件残し、前の応答と比べる（元：Yaak 2026.10.0-beta.4・2026-12-15・ベータ）
- 出典：https://github.com/mountain-loop/yaak/releases/tag/v2026.10.0-beta.4（「Request version history」#624）
- 元の機能：応答ごとに、そのとき送ったリクエストの中身も残し、過去の版をたどれる。
- Loomo でやると：.http のリクエストごとに、最後の 1 件だけでなく直近の数件（例：5 件）の応答を、送った中身（伏せた写し）と一緒に残す。パネルで「前の応答と比べる」を押すと
  Diff ペインに並べる。API を直したあとに同じリクエストを送り、何が変わったかを見る使い方で、コマンドの出力を前回と比べる（§24.21）のと同じ流れ。
- いまの Loomo：部分的にある。応答は再起動をまたいで残すが、リクエストごとに最後の 1 件だけ（`src/Loomo.Core/Http/HttpResponseArchive.cs:7, 32`、§24.30.2）。前と比べる口は無い。
- 作業の置き場：Loomo のみ
- 規模：M（保存形式を「鍵 → 新しい順の応答」へ広げ、古い形式も読めるようにする。パネルの切り替えと Diff への受け渡し）
- 関連：§24.30・§24.30.2・§24.21

### 7. コミットグラフから `refs/prefetch/*` を外す（元：GitLens 19.8.0・2026-12-15）
- 出典：https://github.com/gitkraken/vscode-gitlens/releases/tag/v19.8.0（「Adds hidden refs — … Git maintenance prefetch commits (`refs/prefetch/*`) no longer clutter the Commit Graph」#5929）
- 元の機能：`git maintenance` の prefetch が作る参照を、グラフと検索から隠す。
- Loomo でやると：`git maintenance start` を入れたリポジトリでは、裏で取ってきたリモートのコミットが `refs/prefetch/remotes/origin/main` として残る。Loomo のコミット一覧は
  `--all` で引くので、それが「prefetch/remotes/origin/main」という見慣れない札付きでグラフに混ざる。`origin/main` はまだ動いていないのに、上に知らないコミットが並ぶ。
  `--exclude=refs/prefetch/* --all` にして外す。
- いまの Loomo：未対応。一覧は `--all`（`src/Loomo.Services/Git/GitLogQuery.cs:88`）。枝でもタグでもない参照は「その他」として名前のまま出す（`src/Loomo.Services/Git/GitRefLabels.cs:87-90`）。
- 作業の置き場：Loomo のみ
- 規模：S（引数 1 つと、実 git でのテスト 1 本）
- 関連：§24.15

## 検討したが見送り

| 機能 | 製品・版 | 見送り理由 |
|---|---|---|
| コミットごとに、どの AI エージェントが書いたかを印で出す（`Co-authored-by` から） | GitLens 19.8.0・2026-12-15 | このリポジトリのコミットはほぼ全部が Claude との共著で、印が全行に付くと見分けにならない。誰が書いたかは行の単位の出自（§43）が担っている |
| 動いているシェルのターミナルに、ワークツリーの中のフォルダー名を付ける | GitButler 0.23.7・2026-12-21 | TABS の 2 行目に、場所とブランチが既に出ている（§24.53・`TerminalTabSummary.cs`）。見出しまで替える効き目は薄い |
| 前回の選択へ戻る・進む（Alt+←／→） | GitButler 0.23.6 | 直前のペインへ戻る（§24.58）と軌跡（§27）が担う |
| 動かしたプロジェクトのフォルダーを繋ぎ直す | GitButler 0.23.6 | ワークツリーは §24.75 で繋ぎ直せる。部屋のフォルダーそのものを動かすことはまれ |
| チェックが走っている PR のマージを自動マージにする | GitButler 0.23.6 | GitHub 上の操作。部屋の中で読むことには効かない |
| PR の一覧にコミット数の列・通知の完了を GitHub と同期 | gh-dash v4.28.0・2026-12-19 | 列は表示の細部。通知の同期はクラウドの状態の話 |
| ピン留めしたタブを指すと、切り替えずに中身（予定・未読・PR の状態）を見る | Zen 1.27b・2026-12-18 | Google Calendar・Gmail・Notion・Figma 向けの専用の連携で、クラウドのサービスが前提 |
| サイト名を打って Tab で、そのサイトの中を検索する | Zen 1.27b・2026-12-18 | アドレス欄の入力の細部。周辺視野・素材の流れ・復元・軌跡のどれにも効かない（いまは Google 検索へ渡す。`WorkspaceSessionCoordinator.cs:289-290`） |
| ブランチの右クリックに「上流を外す」 | SourceGit v2026.26・2026-12-21 | Loomo にある（`GitBranchService.cs:296` の `branch --unset-upstream`） |
| 最後の変更をステージしたら、先頭でなく前の変更を選ぶ・ワークスペースのメニューに番号のキー | SourceGit v2026.26 | 操作感の細部 |
| 合成済みの文字と分解した文字（NFC／NFD）を同じものとして探す | fzf v0.76.0・2026-12-14 | Windows では分解形のファイル名がまれ（macOS から持ち込んだものくらい）。起きたら直す |
| 選んだ一覧を全画面と行き来する `toggle-zoom` | fzf v0.76.0 | Loomo はペインを全画面にできる（`ShellWindow.PaneFullscreen.cs`） |
| 開いているリクエストのタブが、移したリクエストを追う・子をまとめて畳む | Insomnia core@13.6.0-beta.0・2026-12-18 | ファイルの名前を変える・移すと、開いているタブは追っている（`EditorTabNavigationPolicy.PathAfterRename`・`FolderTreeViewModel.FileOps.cs:78-274` の `EntryRenamed`） |
| パネル（の部分木）を、配置を壊さずに全体へ広げる | RAD Debugger v0.9.30-alpha・2026-12-18 | ペインの全画面で既にある。デバッガ本体は撤去済み（2026-12-12） |
| UI を出さずに動かし、IPC で操作する | RAD Debugger v0.9.30-alpha | デバッガの話（撤去済み） |
| ホームのウィジェット・プレビューの中で動くシェル・トークン付きのローカル API | Wox v2.5.3・2026-12-19 | ランチャーの機能。ターミナルは Loomo の本体にある |
| Markdown の余白の「+」で表・コード・Mermaid を差し込む・Mermaid の図を直接いじる | VS Code 1.151・2026-12-15 | Markdown の WYSIWYG 編集の話。Loomo の Markdown はテキストのエディタとプレビューの組 |
| Markdown・チャットのリンクを Alt+クリックで横に開く | VS Code 1.151 | 開き方の細部 |
| テストの失敗をチャットへ渡す・「テストの失敗を直す」 | VS Code 1.151 | 既にある（§24.112：失敗したテストから Claude Code へ） |
| GitHub 環境・クラウドのセッション・自動化・画像生成 | VS Code 1.151 | クラウド前提・Copilot の機能 |
| エディタ・ターミナルの Inline Assistant を外し、選択をエージェントのスレッドへ足す形に一本化 | Zed v1.34.0-pre・2026-12-16 | Loomo は既に、選択を Claude Code へ渡す形（§24.112・右クリック）だけ |
| `/diff` にセッションのリポジトリごとのタブ | Claude Code 2.1.352・2026-12-17 | Claude Code 自身の画面の機能。Loomo の Claude の変更の Diff は、複数のリポジトリを既にまとめている（§40・§15.4） |
| `UserPromptSubmit` フックに添付の画像のパス | Claude Code 2.1.348・2026-12-15 | 受け取って部屋に出すものが無い（画面を指差して渡すのは §24.110 で Loomo から送る向き） |
| Bash で Claude が変えたファイルも「セッションの変更」に入れる | Claude Code 2.1.348 の VS Code 拡張 | 既にある（下の表） |
| 履歴の検索で、ばらけたあいまい一致より完全一致を上に | atuin v18.29.0・2026-12-18 | 並べ方の細部。ほかは AI のスレッドの取り込みが中心 |
| リクエストのフォルダーをまとめて MCP から送る・環境の一覧を MCP で | Yaak 2026.10.0-beta.4 | Loomo の MCP は人の前に物を置く道具だけ（§43.6 D）。送る道具は足さない |

## 既にあった（誤認防止）

| 機能 | 製品 | Loomo の該当（§・コード） |
|---|---|---|
| Claude が Bash で変えたファイルも、変更の一覧に入れる | Claude Code 2.1.348 の VS Code 拡張 | シェルの実行を記録から拾い、その間に変わったファイルを数える（`src/Loomo.Services/ClaudeCode/ClaudeSessionWork.cs:180, 208-209`・`ClaudeWorkScope.cs:133` の `ShellEvidence`） |
| ブランチの上流を外す | SourceGit v2026.26 | `src/Loomo.Services/Git/GitBranchService.cs:296` |
| 名前を変えた・移したファイルのタブがついてくる | Insomnia core@13.6.0-beta.0 | `EditorTabNavigationPolicy.PathAfterRename`（`src/Loomo.App.Logic/Services/Navigation/EditorTabNavigationPolicy.cs:21`） |
| ペインを、配置を壊さずに全体へ広げる | RAD Debugger v0.9.30-alpha | ペインの全画面（`src/Loomo.App/Views/Shell/Layout/ShellWindow.PaneFullscreen.cs`） |
| ファイルの見張りが落ちたら読み直しを止めない | SourceGit v2026.26（修正） | 見張りの `Error` で読み直しを予約している（`DebouncedFolderWatcher.cs:64`・`SingleFileWatcher.cs:189`・`GitWorkspaceStatus.cs:214`） |
| ターミナルのリンクを開ける種類を絞る | Windows Terminal 1.25.3521・1.26.3522（修正） | Terminal パッケージは http／https だけを開く（`C:\Projects\Terminal\src\Terminal.Controls\Rendering\TerminalSurfaceControl.cs:3125`） |

## 調べた範囲

- 前回と同じ 50 のリポジトリを GitHub API（`repos/*/releases`）で洗い、2026-12-12 より後に出た版の本文を読んだ：
  - Claude Code 2.1.347（12-14）・2.1.348（12-15）・2.1.349（12-16）・2.1.352（12-17）・2.1.353（12-18）。2.1.350・2.1.351 は本文が 60 字（版の告知だけ）。
    追加・変更の項目と、`[VSCode]` の項目をすべて読んだ（修正は IDE・フックに関わるものだけ。クラウド・Bedrock・管理設定・Remote Control の細部は読み飛ばした）
  - Zed v1.33.0（12-16。v1.33.0-pre は前回に読了）・v1.34.0-pre（12-16）
  - GitLens v19.8.0（12-15）、GitButler 0.23.6（12-18）・0.23.7（12-21）、SourceGit v2026.26（12-21）、Gitnuro 2.3.0（12-17。修正だけ）、gh-dash v4.28.0（12-19）、
    GitHub Desktop 4.0.1（12-17）・4.0.2-beta1（12-17）
  - Zen 1.27b（12-18）・1.27.1b（12-19）、Windows Terminal 1.25.3521.0・1.26.3522.0（12-19。修正だけ）
  - atuin v18.29.0（12-18）、fzf v0.76.0（12-14）、nushell 0.118.0（12-19。GitHub の本文はリンクだけで、ブログは読んでいない）
  - Yaak 2026.10.0-beta.4（12-15）、Insomnia core@13.6.0-beta.0（12-18）、RAD Debugger v0.9.30-alpha（12-18）
  - PowerToys v0.103.3481・v0.103.3501（12-14・12-16。安定版へ向けたプレビューで、修正だけ）、Wox v2.5.2（12-14）・v2.5.3-beta.1・v2.5.3（12-19）
  - VS Code 1.151（12-15）。GitHub の本文は空なので `https://code.visualstudio.com/updates/v1_151` を読んだ（全節が取れた。Workbench・Terminal・Source Control の節はこの版には無い）。1.151.1 はセキュリティの修正だけ
- 読まなかったもの：Neovim・Logseq・Lapce の nightly。
- 12-12 より後に新しい版が無かったもの：jj・Ghostty・WezTerm・Warp・Helix・Alacritty・Tabby・Git Extensions・tmux・zellij・kitty・yazi・Rio・contour・Bruno・jjui・lazydocker・
  magit・WinMerge・Obsidian・PowerShell・edit・bat・ripgrep・Pulsar・Trilium・Neovim（正式版）・lazygit・Files。
- Visual Studio：18.13.0（12-08）と 18.13.1（12-14）が出たことは第三者のフォーラム（Eleven Forum）の告知でしか確かめられず、項目は「Markdown の編集と移動の改善」としか分からなかった。
  公式のリリースノートは読めていない。**未確認**。
- JetBrains Rider 2026.3.1：再販業者（ComponentSource）の一覧に 12-07 とあるだけで、JetBrains の一次情報は見つからなかった（設定を非モーダルの窓に、など）。日付を確かめられないので候補にしていない。
- 見ていないもの：Chrome／Edge DevTools（前回まで一覧が取れていない）、Cursor／Windsurf（AI が主役）、Arc（開発停止）、Notion（クラウド前提）。

### 出典
- https://github.com/anthropics/claude-code/releases （v2.1.347〜v2.1.353）
- https://github.com/gitkraken/vscode-gitlens/releases/tag/v19.8.0
- https://github.com/gitbutlerapp/gitbutler/releases/tag/release/0.23.6 ・ https://github.com/gitbutlerapp/gitbutler/releases/tag/release/0.23.7
- https://github.com/mountain-loop/yaak/releases/tag/v2026.10.0-beta.4
- https://code.visualstudio.com/updates/v1_151
- https://www.elevenforum.com/t/visual-studio-2026-version-18-13-0-released.51490/ ・ https://www.elevenforum.com/t/visual-studio-2026-version-18-13-1-released.51614/
- https://www.componentsource.com/product/rider/releases

## 実装済み（2026-12-22）

推す 1〜7 を全部入れた。

| 推す | 入れたもの | 設計 | コミット |
|---|---|---|---|
| 1 | 見ていない間に終わった Claude のターンの、返事の書き出し（動いているもの面の行・ツールチップ・パレットの Claude Code の一覧） | §24.122 | 431261bf |
| 2 | 人がまだ保存していないファイルを Claude が読む・書く前に知らせる（PreToolUse・差分つき・保存はしない）。**フックの入れ直しが要る** | §45.9.3 | 2eb5b019 |
| 3 | 裏の取得をターミナルの git に譲る・参照の取り合いを失敗に数えない・人の取得とプルは 1 回やり直す | §24.120 | 431261bf |
| 4 | 未コミットの変更が直している行を書いたコミットに ◆ と [それにする] | §24.123 | 60802b5b |
| 5 | PR がマージ済みのブランチを片付けの候補に（先頭が PR の最後のコミットなら -D で消す） | §24.121 | 431261bf |
| 6 | .http の応答を 3 件まで残し、[前と比べる] で Diff ペインへ | §24.30.3 | bb8cb0c2 |
| 7 | コミット一覧から `refs/prefetch/*` を外す | §24.119 | 431261bf |

本体での実操作（LoomoUi.psm1）はどれもしていない。各コミットのメッセージに「見てほしいこと」を書いた。
