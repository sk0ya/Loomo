# 他ツールの新機能からの取り込み候補（2026-11-28・焦点：全領域・期間：直近 6 か月）

前回（`feature-scout-2026-11-23.md`）までで、期間内の主要製品は読み終えている。今回は **11-21 以降に出た版** と、これまで読んでいなかった
**WinMerge 2.16.60（10-27）** を読んだ。物差しは前回と同じ：主役は人間の部屋（§23 / §24 / §26 / §27）。§19.9 の「やらない」と、
クラウドやアカウントが要る機能は外した。「いまの Loomo」はコードを grep して確かめた結果。前回までに推したもの・見送ったもの・
既にあったものは、もう一度挙げていない。

## 推す

### 1. 問題・失敗したテスト・変更したファイル・衝突を Claude Code へ渡す（元：Claude Code 2.1.331 の VS Code 拡張・2026-11-23）
- 出典：https://github.com/anthropics/claude-code/releases/tag/v2.1.331
  （「Added "Fix with Claude Code" as a quick fix for errors and warnings and to failed tests in the test peek and the Test Results view, which puts the problem into the chat box」
  「Added "Add to Chat" to the right-click menu of changed files in the Source Control view」
  「Added "Resolve Merge Conflicts" to the editor title of a file with merge conflicts and to the Merge Changes group in Source Control」）
- 元の機能：エラー・警告・失敗したテスト・変更したファイル・衝突しているファイルから、1 回の操作で Claude の入力欄へ渡す（送信はしない）。
- Loomo でやると：§24.3.1 の「Claude Code へ渡す（入力だけ・送信はしない）」の口を、まだ口が無い 4 か所に足す。
  - 問題ペインの行 → `@src/Foo.cs#L42 ` と問題の文面を 1 行（文面が長ければ `ClaudeHandoffFiles` の一時ファイル）。
  - 失敗したテストの行 → テスト名・期待値と実際・スタックを一時ファイルにして `@参照`（コマンドの出力を渡すのと同じ形）。
  - Git パネルの変更の行と、Diff の一覧の行 → ファイルの `@参照`（複数選んでいれば並べる）。
  - Diff の衝突の表示 → 衝突しているファイルの `@参照` に「衝突を解いてください」は**付けない**（頼みごとは人間が打つ。§24.3.1 の「場所を送る」）。
  素材の流れ（§24.3）で、見ている面からその場で Claude へ渡せる。Claude は自分で `getDiagnostics` を呼べるが、**人間が「この 1 件」と選んだこと**は渡せない。そこを埋める。
- いまの Loomo：**部分的にある**。渡せるのはエディタ（`ShellWindow.ClaudeSend.cs`）・ターミナルの選択・コマンドの出力・エクスプローラー・ブラウザの画面と PR／Issue だけ
  （`ClaudeCodeReference` を使うのは `src/Loomo.App/Views/Shell/Editor/ShellWindow.ClaudeSend.cs`・`ShellWindow.SelectionActions.cs`・`ShellWindow.FileDragDrop.cs`・`ShellWindow.PaneNavigation.cs` の 4 つ）。
  問題ペインの右クリックは抜粋タブを開く 2〜3 項目だけ（`src/Loomo.App/Views/Debugging/DebugProblemsView.xaml:221-269`）。テストの行は「期待値と実際を Diff で比べる」「コピー」だけ
  （`DebugTestsView.xaml:13-17`）。Git パネルの変更の行（`GitPanelView.xaml:251-305`）と Diff の一覧の行（`DiffSessionView.xaml:583-597`）にも Claude へ渡す項目は無い。
  衝突の表示（`DiffSessionView.xaml:38-59, 150-209`）にも無い。
- 作業の置き場：Loomo のみ（宛先は `PaneActivityTracker.AgentTabFor`、Claude が居ないときは項目を出さない、という今の決まりのまま）。
- 規模：M（口は 4 か所。組み立ては既存の `ClaudeCodeReference`／`ClaudeHandoffFiles` で足りる。テストの失敗の文面を一時ファイルに書く整形が少し要る。右クリックメニューを触るので ui-usability の手順が要る）
- 関連：§24.3.1・§38・§24.33（問題の数）

### 2. ファイル検索で `./`・`../` を打つと、いま見ているファイルのフォルダーから探す（元：Zed v1.31.0-pre・2026-11-25・プレリリース）
- 出典：https://github.com/zed-industries/zed/releases/tag/v1.31.0-pre
  （「Added support for starting `workspace: open files` from the active file's directory with `./` or its parent directory with `../`」）
- 元の機能：ファイルを開く欄で `./` と打てば、見ているファイルと同じフォルダーから、`../` ならその親から候補を出す。
- Loomo でやると：パレットのファイル検索（`palette.goToFile`）に、`./` と `../` で始まる入力を「見ているファイルのフォルダーを起点に、その下だけ」と読む規則を 1 つ足す。
  複数ルートのワークスペースで同じ名前のファイルが並ぶとき（`Program.cs`・`index.ts`）に、**いま見ている場所の隣**へ迷わず移れる。人間のナビゲーションの話。
  見ているファイルが無いときは今まで通りワークスペース全体。
- いまの Loomo：**未実装**。パレットが見ているファイルを使うのは行へ移動（`:42`）だけ（`src/Loomo.App/Services/Palette/PaletteNavigation.cs:161-172`）。
  `./` を外す処理はあるが、選んだ文字を検索欄に入れるときの下ごしらえだけ（`PaletteSelectionSeed.cs:37-38`）。
- 作業の置き場：Loomo のみ。
- 規模：S（入力の頭を見て起点フォルダーを決め、既存のファイル検索に範囲を渡すだけ。起点の外へ出る `../../` は親まで上ってよいが、ワークスペースの外へは出さない）
- 関連：§24.2

### 3. ベルの印をまとめて消す（元：kitty 0.51.1・2026-11-23）
- 出典：https://sw.kovidgoyal.net/kitty/changelog/ （0.51.1 の節「new `clear_bell_indicators` action to clear the bell indicators of all windows」）
- 元の機能：全部のウィンドウに付いたベルの印を、1 つの操作で消す。
- Loomo でやると：パレットに「ターミナルのベルの印をすべて消す」を足す。長いビルドやテストを何本も回して戻ってきたとき、袖と TABS に残った印を見て回らずに
  一度で片付け、次に鳴ったものだけが目に入るようにする（周辺視野のノイズを減らす）。§24.111 で「裏にいる間のベル」を見えているタブでも知らせるようにしたので、印が残る場面は増えている。
- いまの Loomo：~~未実装~~ → **既にあった（取り込むときに読み違いと分かった）**。ターミナルペインを見た時点で、全タブの印が一度に消える
  （`PaneActivityTracker.MarkSeen(PaneKind.Terminal)` が全タブの `UnseenBell` を下ろす。`src/Loomo.App/Services/Diagnostics/PaneActivityTracker.cs:308-318`）。
  Loomo にはタブごとのベルの印が無い（Terminal パッケージの `HasPendingBell` は使っていない）ので、まとめて消す口は要らない。
  初めの判定は、立てる側（`:264-272`）だけを読んで消す側を読み落としていた。
- 作業の置き場：Loomo のみ（`CommandCatalog` に 1 件、`PaneActivityTracker` に全タブの `UnseenBell` を下ろす口を 1 つ）。
- 規模：S
- 関連：§24.1・§24.35・§24.111

## ついでに見つけた不具合（機能ではないが、同じ種類の直しが出ていたので）

### ステージ・アンステージ・破棄で、ファイル名の `[` `*` `?` が glob として読まれる（きっかけ：GitHub Desktop 3.7.0・2026-11-25）
- 出典：https://github.com/desktop/desktop/releases/tag/release-3.7.0
  （「Keep operations on selected files scoped to their exact filenames when names contain wildcard or Git pathspec syntax - #23123」）
- いまの Loomo：差分・履歴の読み取りは `--literal-pathspecs` を付けている（`src/Loomo.Services/Git/GitCompareArgs.cs:32`、`EditorGitService.cs:67` ほか 17 か所）が、
  **書き換える側には付いていない**：`GitCommitService.cs:28`（`add -A -- path`）・`:33`（`restore --staged -- path`）・`:41`・`:46`・`:51`（破棄＝`restore -- path`）・`:63`、
  `GitPatchService.cs:123`・`:184`。`GitMutationExecutor` と `GitCommandRunner` も全体には付けていない（`GitCommandRunner.cs:222-227` は `core.quotepath` と `color.ui` だけ）。
- 起きること：git の pathspec は名前がそのまま一致したものに加えて glob でも突き合わせる。`a[1].txt` を破棄すると、**`a1.txt` の変更も一緒に捨てる**。`*` という名前のファイルを
  ステージすれば全部ステージされる。破棄は取り消せない（ローカル履歴に残っていれば戻せる）。
- 直し方：変更系の呼び出しにも `GitCompareArgs.LiteralPathspecs` を付ける（`StageAllAsync` の `add -A` のようにパスを渡さないものには関係ない）。
  `a[1].txt` と `a1.txt` を両方変更して片方だけ破棄するテストを足す。
- 規模：S

## 検討したが見送り

| 機能 | 製品・版 | 見送り理由 |
|---|---|---|
| 最近の比較の一覧を残す | WinMerge 2.16.60・2026-10-27 | §24.5 で「比較は永続化しない（その場の素材なので終了で消える）」と決めている |
| 左右別のファイル名・フォルダー・拡張子の列（フォルダー比較） | WinMerge 2.16.60・2026-10-27 | Loomo にフォルダー同士の比較は無い。部屋に効かない |
| コミットしたらそのままプッシュ | GitHub Desktop 3.7.0・2026-11-25 | Git の手順の省略で、部屋の性質（周辺視野・素材の流れ・復元・軌跡）には効かない。プッシュは今もコミットの続きの同じ段にある（`GitPanelView.xaml:433`） |
| 引用符つきでコピーしたパスを受け付ける | GitHub Desktop 3.7.0・2026-11-25 | リポジトリを足すダイアログの細部。部屋に効かない |
| 複数の GitHub アカウント | GitHub Desktop 3.7.0・2026-11-25 | アカウントが要る |
| 見ている行の字下げの深さで全体を畳む | Zed v1.30.2・2026-11-25 | エディタの中だけの操作で、部屋に効かない（Editor にあるのは `zM`/`zR` などで、深さ指定は無い：`C:\Projects\Editor\src\Editor.Core\Engine\Commands\FoldCommands.cs:24-78`） |
| タイトルバーを隠す | Zed v1.30.2・2026-11-25 | 見た目の設定。部屋に効かない |
| `zellij events`（ペインやフォーカスの変化を JSON で流す CLI） | zellij 0.46.1・2026-11-24 | Loomo は CLI を持たない。Claude から見る口は MCP の `what_human_sees`（§45.5）が受けている |
| ウィンドウを落とす先の全体を光らせる・入れ替える | kitty 0.51.1・2026-11-23 | ペインの並べ替えの見た目。部屋に効かない |
| 画面の右の「＋」から、新しいタブの種類を選ぶ | VS Code 1.148・2026-11-25（実験的） | Loomo はペインごとにタブを持つので、種類を選ぶ入口は部屋の動線とずれる |
| 内蔵ブラウザの User-Agent をワークスペースごとに | VS Code 1.148・2026-11-25 | 部屋に効かない |
| Agents 窓の受信箱・スリープ防止・リモートの Dev Container・サンドボックスの設定 | VS Code 1.148・2026-11-25 | AI が主役の機能／リモート開発（非目標） |
| 範囲内の文字を選んで変数にする | Bruno v4.4.0・2026-11-24 | .http は `# @name` の応答を後のリクエストから参照できる（`src/Loomo.App/Services/Editor/Support/HttpEditorSupport.cs:17, 97-98`）。値を手で写す場面はそれで足りる |
| 秘密を平文で持っていると警告・1Password | Bruno v4.4.0・2026-11-24 | 外部サービスが要る（1Password）。秘密の扱いは §24.66 がある |
| コレクション単位のヘッダー・スクリプト・認証、デバッガーのセッション | Insomnia core@13.5.0・2026-11-25 | API クライアントとしての作り込み。部屋に効かない |
| プレビューの大きさを Lua で変える・ブックマークの修正 | jjui v0.10.14・2026-11-26 | 部屋に効かない |
| 開いているタブのファイルを @ の候補の先頭に | Claude Code 2.1.331（VS Code 拡張）・2026-11-23 | Claude Code 側の入力欄の話で、Loomo のターミナルの中の Claude には Loomo から触れない |

## 既にあった（誤認防止）

| 機能 | 製品 | Loomo の該当（§・コード） |
|---|---|---|
| 提案された差分を、人間が直してから受け入れたら Claude に伝える | Claude Code 2.1.331 | `FILE_SAVED` に人間が直した中身を返している（`src/Loomo.Services/ClaudeCode/ClaudeIdeTools.cs:108-111` の `decision.FinalContents`）。§38 |
| ターミナルから来た差分は、キーボードのフォーカスを奪わずに出す | Claude Code 2.1.331 | 提案はターミナルペイン上端のバーに積むだけで、フォーカスは動かさない（`src/Loomo.App/ViewModels/Shell/ClaudeProposalViewModel.cs:7-13`）。§38 |
| 範囲や分岐の差分で `diff.external` を使わない | GitHub Desktop 3.7.1・2026-11-27 | 差分を取る呼び出しは `--no-ext-diff` 付き（`src/Loomo.Services/Git/EditorGitService.cs:67`・`GitService.cs:444, 578-583`・`GitPatchService.cs:127`） |
| 見ている要素の親を開いてサイドバーで見せる | Bruno v4.4.0 | エクスプローラーの選択を見ているファイルへ合わせる（コミット 7927a42a） |
| HTTP の Basic 認証でサインイン画面を出す | VS Code 1.148 | Loomo のブラウザは WebView2 で、`BasicAuthenticationRequested` を購読していない（grep で 0 件）。WebView2 は購読しなければ既定のサインイン画面を出す。**実機ではまだ確かめていない** |

## 調べた範囲

- 11-21 以降の版を GitHub API（`repos/*/releases`）で洗い、本文を読んだもの：
  - Zed v1.30.2（11-25）・v1.31.0-pre（11-25）
  - Claude Code 2.1.331（11-23）・2.1.332（11-25）。今回は本文を最後まで読んだ（前回は先頭 9000 字まで）
  - GitHub Desktop 3.7.0（11-25）・3.7.1（11-27）。3.7.1-beta1／beta2 は 3.7.1 に入った
  - GitLens v19.7.0（11-24。Added の節は無く、変更と修正だけ）・zellij v0.46.1（11-24）・Insomnia core@13.5.0（11-25）・Bruno v4.4.0（11-24）・jjui v0.10.14（11-26）
  - WinMerge 2.16.60.2（11-27）。同じ本文に入っていた、まだ読んでいなかった 2.16.60（10-27）も読んだ
  - kitty 0.51.1（11-23）。GitHub の本文はリンクだけなので `sw.kovidgoyal.net/kitty/changelog/` の 0.51.1 の節を読んだ。ページが長く、**節はそのままの文ではなく要約で読んだ**（項目名は要約の言い回し）
  - VS Code 1.148（11-25）。`code.visualstudio.com/updates/v1_148` の本文を読んだ（GitHub の本文はほぼ空）
- 読まなかったもの：Wox v2.5.1-beta.1（11-28、ベータ）、Trilium v0.108.0-rc.1（11-21、RC・前回読了）、Logseq と Neovim の nightly。
- 11-21 以降に新しい版が出ていなかったもの：Windows Terminal（最新 1.26.3133、11-11）・Ghostty・WezTerm・Warp・Helix・lazygit（v0.66.3、11-07）・Alacritty・Tabby・SourceGit・
  Git Extensions・GitButler・atuin・Zen・tmux・PowerToys・Files・Yaak・jj・yazi・gh-dash・Rio・Obsidian・Gitnuro・contour・RAD Debugger・magit・Bruno 以外の API クライアント。
- Visual Studio と JetBrains：18.12.1（11-17）・Rider 2026.3（11-10）より後の版は、検索では見つからなかった（Visual Studio 18.13 と 2026.3.1 の告知は確かめられなかった）。
- 見ていないもの：Chrome／Edge DevTools、Cursor／Windsurf（AI が主役）、Arc（開発停止）、Notion（クラウド前提）。理由は前回と同じ。

## 実装済み（2026-11-28）

| 推す | 状態 |
|---|---|
| 不具合：ステージ・破棄で `[ ]` が glob になる | 直してコミットした。変更系（add / restore / clean / reset / diff-tree / submodule）と、履歴・Claude の作業範囲の判定に `--literal-pathspecs` を付けた。軌跡が先頭の大域オプションでステージや破棄を取り落とさないようにもした。`GitLiteralPathspecTests` は、直す前の版だと 5 件中 4 件が落ちる |
| 1. Claude Code へ渡す | 問題・失敗したテスト・Git パネルの変更（作業ツリー・ステージ済み）・Diff の一覧に入れた。衝突は Diff の一覧の同じ項目で渡す。設計は §24.112 |
| 2. ファイル検索の `./`・`../` | 入れた。§24.112 |
| 3. ベルの印をまとめて消す | 作らなかった（既にあった。上の 3 を参照） |
