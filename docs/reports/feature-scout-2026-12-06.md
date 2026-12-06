# 他ツールの新機能からの取り込み候補（2026-12-06・焦点：全領域・期間：直近 6 か月）

前回（`feature-scout-2026-11-28.md`）までで、期間内の主要製品は読み終えている。今回は **11-27 以降に出た版** を読んだ。
物差しは前回と同じで、主役は人間の部屋（§23 / §24 / §26 / §27）。§19.9 の「やらない」と、クラウドやアカウントが要る機能は外した。
「いまの Loomo」の欄は、コードを grep して確かめた結果。前回までに推したもの・見送ったもの・既にあったものは繰り返していない。

## 推す

### 1. 止まっている `git am`・revert・スカッシュマージを見分けて、続ける／飛ばす／やめるを出す（元：lazygit v0.67.0・2026-12-02）
- 出典：https://github.com/jesseduffield/lazygit/releases/tag/v0.67.0（「When a "git am" in progress, let the user continue, skip or abort it」#6196・「Let the user continue or abort a squash merge」#6197）
- 元の機能：`git am` が衝突で止まったとき、またはスカッシュマージ（`merge --squash`）が衝突で止まったときに、それぞれ専用の「続ける／飛ばす／やめる」を出す。
- Loomo でやると：Git ペインの「進行中の操作」の帯（`GitSessionView.xaml:357-366`）と、リポジトリの帯の札（`RepositoryChips`）に、止まっている操作を正しい名前で出し、その操作のコマンドを結ぶ。ターミナルで人が打った `git am` や、Loomo 自身の「リバート」が衝突で止まったときも、Git ペインを見れば状態と出口が分かるようになる（周辺視野）。
- いまの Loomo：**部分的にある。ただし誤りを含む**。
  - `rebase-apply` を見つけると無条件に「リベース中」にしている（`src/Loomo.Services/Git/GitStatusService.cs:62-63`・`src/Loomo.App.Repository/Services/Git/GitRepositoryFileState.cs:348-350`）。`git am` の途中も `rebase-apply/applying` がある同じフォルダーなので、帯は「リベースが進行中です」になり、押せるのは `rebase --continue/--skip/--abort`（`GitSessionCommandHandler.cs:225-234`）。git は am の途中の rebase を断るので、押しても失敗する。
  - revert の途中（`REVERT_HEAD`）は帯に出ない。`OperationInProgress` が rebase・merge・cherry-pick しか見ていない（`src/Loomo.Services/Git/GitStatusModels.cs:40`・`GitSessionViewModel.cs:429-433`）。コミット一覧の右クリックに「リバート（打ち消しコミットを作成）」があるので、Loomo から始めた操作が衝突で止まると、出口が帯に出ない。リポジトリの帯の札は `Revert` を知っている（`GitRepositoryFileState.cs:20, 353`）ので、二つの見方が食い違っている。
  - スカッシュマージの途中は `MERGE_HEAD` が無く `SQUASH_MSG` だけなので、何も出ない。
- 作業の置き場：Loomo のみ
- 規模：S（状態の読み分けを `GitRepositoryFileState.DetectOperation` 一本に寄せ、am／revert のコマンドと帯の文言を足す。実 git のテストは既存の `GitCheckoutRefusalServiceTests` と同じ形で書ける）
- 関連：§24.99（git が止めた操作に次の一手）・§40.6（リポジトリの帯）

### 2. Diff ペインで、PDF・画像の変更を前と後で並べて見る（元：VS Code 1.149「Preview PDF files」・2026-12-02）
- 出典：https://code.visualstudio.com/updates/v1_149
- 元の機能：PDF を読み取り専用のプレビューで開けるようになり、変わった PDF はソース管理から左右に並べて比べられる。
- Loomo でやると：Diff ペインの一覧で、テキストとして並べられないファイル（PDF・画像）を選んだとき、いまは見出しだけで中身が出ない。前の版（HEAD やコミットの親）を一時ファイルに取り出し、EditorSupport の表示（PDF／画像）を左右に二つ並べる。Claude の変更の Diff（§15.4）や PR の差分で、生成された図や資料が変わったときに、部屋の中で確かめられる。
- いまの Loomo：未実装。Diff 側に画像・PDF の扱いが無い（`src/Loomo.App.Inspect/ViewModels/Diff/` と `Services/Diff/` を grep して 0 件）。バイナリは「行が 1 つも無い差分」として編集不可にしているだけ（`DiffSideEditorPresenter.cs:208`）。Git パネルの行の増減は `Bin` と出す（`GitSessionView.xaml:313`）。PDF・画像を見せる部品は EditorSupport に既にある。
- 作業の置き場：Loomo のみ
- 規模：M（版の取り出し・Diff 本体の差し替え・EditorSupport の表示を 2 つ並べる器。WebView2 は見えている間に読み込む決まりがある）
- 関連：§24.5・§24.11・§15.4

### 3. 秘密を伏せる形に、Cookie と API キーのヘッダーを足す（元：atuin v18.26.0・2026-12-03）
- 出典：https://github.com/atuinsh/atuin/releases/tag/v18.26.0（「Redact credentials carried in cookies, API key headers and URL parameters」#4697・「Add a bunch more secret patterns」#3872）
- 元の機能：履歴に残すコマンドから、Cookie・API キーのヘッダー・URL のパラメーターに入った資格情報を伏せる。
- Loomo でやると：`SecretRedactor` に `Cookie:` ／ `Set-Cookie:` の値と、`X-Api-Key:` ／ `Api-Key:` ／ `Ocp-Apim-Subscription-Key:` のようなヘッダーの値を足す。最近のコマンド（workspaces.json）・閉じたターミナルの書庫（§24.72）・画面の復元に、`curl -H "Cookie: …"` の値が残らなくなる。復元を「信頼できる場所」に保つ（§24.4）。
- いまの Loomo：部分的にある。`Authorization: Bearer|Basic|token` と `--api-key` のような引数、`FOO_TOKEN=` 形の値は伏せている（`src/Loomo.Core/Safety/SecretRedactor.cs:40-50`）。URL の `?access_token=…` もこの `…TOKEN…=` の形で拾う。**`Cookie:` と、ハイフン区切りのヘッダー名（`X-Api-Key:`）は拾わない**（`--api-key` の形は前にハイフンが要り、`X` が前にあると合わない）。
- 作業の置き場：Loomo のみ
- 規模：S（正規表現 2〜3 本と `SecretRedactorTests` の追加。誤検知を避ける方針はそのまま）
- 関連：§24.66・§24.72

### 4. ブランチ一覧の PR の印に「衝突あり」を出す（元：gh-dash v4.27.0・2026-11-30）
- 出典：https://github.com/dlvhdr/gh-dash/releases/tag/v4.27.0（「show issue types, linked counts, conflicts, and unresolved threads」#989）
- 元の機能：PR の一覧に、ベースとの衝突の有無・未解決のスレッド数・紐づく Issue の数の列を足した。
- Loomo でやると：§24.39 のブランチの行の `#123` に、ベースと衝突していれば印を付け、ツールチップに「ベースと衝突しています」と出す。どのブランチに手を戻す必要があるかが、ブランチ一覧を見ただけで分かる（周辺視野）。未解決のスレッド数は GraphQL が要り重いので、今回は衝突だけ。
- いまの Loomo：部分的にある。PR の詳細では「マージ」の行に衝突の有無を出している（`src/Loomo.Services/GitHub/GitHubMarkdown.cs:27, 114`）が、一覧の行の型 `GitHubPullRequest` には持っていない（`GitHubModels.cs:10-12`。`gh pr list` の `--json` の項目は `GitHubJson.cs:16`）。
- 作業の置き場：Loomo のみ
- 規模：S（`gh pr list` の `--json` に `mergeable` を足し、行の型と印・ツールチップへ。GitHub は一覧の時点で `UNKNOWN` を返すことがあるので、その間は何も出さない）
- 関連：§24.39・§24.27

## 検討したが見送り

| 機能 | 製品・版 | 見送り理由 |
|---|---|---|
| 1 ファイルの差分で「未コミット／未ステージ／ステージ済み」を切り替える | Zed v1.32.0-pre・2026-12-02（プレリリース） | §24.18 で「差分はファイルごとに 1 枚（HEAD↔作業ツリー）、ステージは行の印で見せる」と決めている。切り替えを足すとその決めに反する |
| テーマの選択中に Alt を押して今のテーマと比べる | Zed v1.32.0-pre・2026-12-02 | 見た目の設定。部屋に効かない |
| タイトルの作業中の印と端末の進捗バーを、切れる組み込みプラグインにした | Claude Code 2.1.333・2026-11-30 | 機能ではなく、Loomo が受ける合図の変化。Loomo の Claude の状態の正本は OSC 7501 の申告で、タイトルの印は申告が無いときの代わり（§24.61）。新しい ConPTY を同梱してからは申告が届いている（同節 2026-10-25）。ただし受信箱の ConPTY に戻した環境（`TERMINAL_CONPTY=inbox`）でこのプラグインを切ると状態が取れなくなる。**実機ではまだ確かめていない** |
| `Interrupt` フック（ターンが止められたら知らせる） | Claude Code 2.1.335・2026-12-03 | 状態の正本が OSC 7501 なので、フックを増やす理由が無い。Loomo が聞くフックは 4 つに絞っている（`ClaudeHookBridge.cs:133`） |
| 変更行数の表示と「Review Session Changes」・「Needs input」の印 | Claude Code 2.1.334（VS Code 拡張）・2026-12-01 | 下の「既にあった」を参照 |
| ブラウザのタブを複製する | VS Code 1.149・2026-12-02 | ブラウザの中の操作で、部屋に効かない |
| 変更一覧でテストのファイルを別の段にまとめる | VS Code 1.149（Agents 窓）・2026-12-02 | AI が主役の窓の機能。Git パネル／Diff の一覧の並べ方の話で、部屋に効かない |
| 小さい別窓（Little Zen）・Alt+クリックで左右に分けて開く | Zen 1.25b・2026-11-29 | Loomo のブラウザは部屋のペインで、ページを並べるのはペインの配置と切り離し（§24.36）が受ける |
| ブランチを一覧の先頭にピン留め | SourceGit v2026.25・2026-11-30 | 一覧の並べ方。部屋に効かない |
| コミットメッセージの全文をコピー | lazygit v0.67.0・2026-12-02 | 件名・ハッシュと件名のコピーは既にある（`GitSessionView.xaml` のコミットの右クリック「コピー」）。本文までは部屋に効かない |
| bisect の改善・スタックのブランチ越しのコミット移動・横ホイールで横に送る | lazygit v0.67.0・2026-12-02 | bisect は §24.100 がある。残りは操作の細部 |
| リポジトリごとのコミットの名前とメール | GitHub Desktop 3.7.2-beta1・2026-12-02 | アカウントが前提 |
| ワークツリーの選択肢にパスとブランチのツールチップ | GitHub Desktop 3.7.3-beta1・2026-12-04（ベータ） | 一覧の細部 |
| `git.confirm-before-push`・`jj interdiff` の複数版 | jj v0.48.0・2026-12-03 | Git の手順の確認・jj 固有。Loomo は jj を扱わない |
| AI の会話の記録（threads）とその共有 | atuin v18.26.0・2026-12-03 | クラウド（Atuin Hub）とアカウントが要る |
| 長いパスを真ん中で詰める・選んだファイルに保存したシェルコマンドを走らせる | Wox v2.5.1・2026-12-03 | ランチャーの細部。決まったコマンドはワークツリーの行から回せる（§24.104） |
| 手書きノート・見出しの折りたたみ・Vim モード・見出しへのリンク | Trilium v0.108.0・2026-11-29 | 手書きは部屋に効かない。残りはエディタ・Markdown に既にある（§24.43・§24.109） |
| 取り込みの下見・REST API のトークン | Logseq 2.0.3／2.0.4・2026-12-03／04 | ノートアプリのデータの話。部屋に効かない |

## 既にあった（誤認防止）

| 機能 | 製品 | Loomo の該当（§・コード） |
|---|---|---|
| Claude が書き換えたファイルを 1 つの差分で読む・変更の数 | Claude Code 2.1.334（VS Code 拡張） | Claude の変更の札から会話全体の差分を開く（§15.4・`vm.ClaudeChanges`、`ClaudeHooksFeature.cs:94`） |
| 離れたセッションが入力を待っていると印を付ける | Claude Code 2.1.334（VS Code 拡張） | 袖・TABS・見出しの ✳ と承認待ち（§24.1.1・§24.61、`ClaudeCodeTitle.cs:21`）。パレットの「動いている Claude Code の一覧（承認待ち・入力待ちを先に）」（`ShellWindow.CommandPalette.cs:160`） |
| 差分を保存したら受け入れる・人が直した中身を返す | Claude Code 2.1.337（VS Code 拡張） | `FILE_SAVED` に最終の中身を返す（`src/Loomo.Services/ClaudeCode/ClaudeIdeTools.cs:110`）。§38 |
| 開いているファイルを次の頼みごとに添える | Claude Code 2.1.334（VS Code 拡張） | エディタの選択（無ければキャレット）を `selection_changed` で送っている（`ClaudeIdeServer.cs:101`・`ClaudeIdeIntegration.cs:12`） |
| ファイル検索で `./`・`../` | Zed v1.31.0（正式版）・2026-12-02 | §24.112 で 11-28 に入れた（前回はプレリリースで推した） |
| ターミナルの通知を OS の通知に | Zed v1.32.0-pre | §24.49・§24.97 |

## 調べた範囲

- 11-27 以降の版を GitHub API（`repos/*/releases`）で洗い、本文を読んだもの：
  - Zed v1.31.0（12-02）・v1.32.0-pre（12-02）
  - Claude Code 2.1.333（11-30）・2.1.334（12-01）・2.1.335（12-03）・2.1.336（12-03）・2.1.337（12-04）。本文が長いので、IDE・端末・フック・状態の合図・VS Code 拡張の Added／Changed を中心に読んだ（Remote Control・クラウド・mod の API・Bedrock の項目は読み飛ばした）
  - GitHub Desktop 3.7.2-beta1（12-02）・3.7.2-beta2（12-03）・3.7.2（12-04）・3.7.3-beta1（12-04）
  - lazygit v0.67.0（12-02）・SourceGit v2026.25（11-30）・Gitnuro 2.2.0（12-02。修正だけ）・gh-dash v4.27.0（11-30）・jj v0.48.0（12-03）・atuin v18.26.0（12-03）
  - Zen 1.25b（11-29）・1.25.1b（12-05）・PowerToys v0.102.3290（12-01。修正版）・Wox v2.5.1（12-03）・Trilium v0.108.0（11-29。見出しの節だけ）・Logseq 2.0.3（12-03）・2.0.4（12-04）
  - VS Code 1.149（12-02）。GitHub の本文はほぼ空なので `code.visualstudio.com/updates/v1_149` を読んだ（**ページの要約で読んだ**。項目名は要約の言い回し）。Terminal・Source Control・Diff・Debug・Testing の節に新機能は無かった
- 読まなかったもの：Neovim v0.12.7（12-01。本文はリンクだけで、修正版）、Logseq と Neovim の nightly、magit v4.7.2（11-29。本文がほぼ空）、WinMerge 2.16.60.2（前回読了）。
- 11-27 以降に新しい版が出ていなかったもの：Windows Terminal・Ghostty・WezTerm・Warp・Helix・Alacritty・Tabby・Git Extensions・GitButler・tmux・zellij・kitty・Files・Yaak・yazi・Rio・Obsidian・contour・RAD Debugger・Insomnia・Bruno・jjui・GitLens・lazydocker。
- Visual Studio と JetBrains：今回は調べていない（前回、18.12.1・Rider 2026.3 より後の版は見つからなかった）。Fork は GitHub に releases が無い（404）。
- 見ていないもの：Chrome／Edge DevTools、Cursor／Windsurf（AI が主役）、Arc（開発停止）、Notion（クラウド前提）。理由は前回と同じ。

## 実装済み（2026-12-06）

| 推す | 状態 |
|---|---|
| 1. 止まっている am・リバート・スカッシュマージ | 入れた。読み分けを `GitStoppedOperations` 一本にし、Git ペインの帯とリポジトリの帯の札の両方がそこを通る。設計は §24.115 |
| 2. Diff で PDF・画像を並べる | 入れた。手順の台本で合意してから作り、開発版で PNG（変更・削除・追加）と本物の PDF 2 版を並べて、一覧のキーボード操作まで確かめた。設計は §24.116 |
| 3. Cookie と API キーのヘッダーを伏せる | 入れた。§24.115 |
| 4. ブランチの PR に「競合あり」 | 入れた。パレットの PR 一覧の右端にも出す。§24.115 |
