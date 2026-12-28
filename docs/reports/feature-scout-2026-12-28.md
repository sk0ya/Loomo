# 他ツールの新機能からの取り込み候補（2026-12-28・焦点：全領域・期間：直近 6 か月）

前回（`feature-scout-2026-12-26.md`）から 2 日で、いつもの製品に新しい版はほとんど無い。そこで今回は、これまで一度も読んでいなかった
**「ターミナル＋ワークツリー＋ Claude Code を 1 つの窓に並べる」製品**（cmux・Superset〔10 月に Paradev へ改名〕・worktrunk・delta の TUI・git-town）の
半年分と、前回まで読み残していた Visual Studio 2026 18.13・Chrome DevTools の 11 月号・Vivaldi 8.3 を読んだ。推すものは 10 件。

## まず手を付けるなら

1. ワークツリーを消す前に中身を退避し、中に別のワークツリーがあれば止める（S〜M）——**いまの Loomo で、確認に出ないまま未コミットのファイルが消える道がある**
2. 一覧から外した部屋を戻せるようにする（S）
3. スカッシュで取り込まれたブランチを、PR を引かずに見分ける（S）——Azure DevOps のリポジトリで効く
4. 差分を、Claude が説明する順番で読む（M）

## 推す

### 1. ワークツリーを消す前に中身を退避し、中に別のワークツリーがあれば止める（元：worktrunk v0.82.0・2026-11-14／v0.83.0・2026-11-21、Superset・2026-12-14）
- 出典：https://github.com/max-sixty/worktrunk/releases/tag/v0.82.0 （「Backups before forced removal」）・
  https://github.com/max-sixty/worktrunk/releases/tag/v0.83.0 （「Worktrees checked out inside a removed worktree」）・https://superset.sh/changelog （2026-12-14「Archive and Restore Local Workspaces」）
- 元の機能：変更ごと消すとき、未追跡のファイルも含めて `refs/wt-backup/<ブランチ>` に写しを残し、戻すコマンドを出す。退避に失敗したら消さない。
  消す対象の中に別のワークツリーがあれば断る。Superset はワークツリーを 7 日間「アーカイブ」に置き、未コミットの変更ごと戻せる。
- Loomo でやると：削除（§24.17）と片付け（§24.55）の前に、一時の index で `add -A` → `write-tree` → `commit-tree` し、`refs/loomo/worktree-backup/…` に置く。
  Git ペインのワークツリーの一覧に「消したワークツリーを戻す」を足し、選ぶと元の場所に作り直して未コミットの状態へ戻す。「復元できません」という確認の文が要らなくなる。
  入れ子は、`git worktree list` の中に消す場所の下のものがあれば、名前を挙げて止める。
- いまの Loomo：未実装。確認の文は「それらは失われます（復元できません）」（`src/Loomo.App/Views/Git/GitSessionView.Worktrees.cs:227`）で、そのまま `worktree remove --force`
  （`src/Loomo.Services/Git/GitWorktreeArgs.cs:53`）。
  **入れ子は使い捨てのリポジトリで再現した**：`.claude/` を無視するリポジトリで、ワークツリー `w1` の中の `.claude/worktrees/n` に未追跡のファイルを置き、
  `git worktree remove w1` を `--force` **なし**で打つと、終了コード 0 で中の `n` ごと消えた。Loomo は `w1` に変更が無ければ軽い確認しか出さず、中にワークツリーがあることは言わない。
- 作業の置き場：Loomo のみ
- 規模：S（入れ子の検査）＋ M（退避・戻す入口・古い退避の掃除）。退避の手順そのものは手元の git 2.35.1 で通った。
  退避のコミットは `git log --all` に出る（確かめた）ので、§24.119 の prefetch と同じ形でコミット一覧から外す。無視されているファイルは退避に入らない。
- 関連：§24.17・§24.55・§24.75・§24.119・§44.4（言いつけの後始末も `--force` で消す）

### 2. 一覧から外した部屋を戻す（元：cmux 0.64.21・2026-08-02／Superset・2026-10-04）
- 出典：https://github.com/manaflow-ai/cmux/blob/main/CHANGELOG.md （0.64.21「Reopen closed workspaces with sticky repo identity」）・https://superset.sh/changelog （2026-10-04「Restore deleted projects」）
- 元の機能：閉じたワークスペースを開き直せる。Superset は Undo か、30 日間「最近削除したもの」から戻せる。
- Loomo でやると：外した部屋の保存フォルダーをすぐには消さず、一定の期間だけ別の場所へ移しておく。外した直後のトーストに「元に戻す」、パレットに「外したワークスペースを戻す」。
  配置・タブ・キャレット・ブラウザのタブまで元どおりになる。「離れて戻れば同じ場所が戻る」（§24.4）の、いま唯一戻れない出口を塞ぐ。
- いまの Loomo：未実装。`WorkspaceListViewModel.Drop`（`src/Loomo.App.Logic/ViewModels/Shell/WorkspaceListViewModel.cs:385`）が
  `WorkspaceStateStore.DeleteWorkspace`（`src/Loomo.App.Parts/Services/Workspace/WorkspaceStateStore.cs:212`）でフォルダーごと消す。中には**保存していない編集（`drafts`）も入っている**が、
  確認の文が言うのは「タブ・レイアウトの保存状態は失われます」だけ（`ShellWindow.WorkspaceSwitcher.cs:36`）。
- 作業の置き場：Loomo のみ
- 規模：S
- 関連：§24.4・§24.41（閉じたターミナル）・1 と組めば、消したワークツリーを部屋ごと戻せる

### 3. スカッシュで取り込まれたブランチを、PR を引かずに見分ける（元：git-town v24.2.0・2026-11-17／worktrunk v0.84.0・2026-12-08）
- 出典：https://github.com/git-town/git-town/releases/tag/v24.2.0 （「detects shipped changes more intelligently」）・https://github.com/max-sixty/worktrunk/releases/tag/v0.84.0
- 元の機能：コミットが違っても、中身が全部親に入っているブランチを「取り込み済み」と見なす。ホスティングには聞かない。
- Loomo でやると：ブランチの片付け（§24.69）に理由「中身は main に入っている」を足す。§24.121 は `gh` でマージ済みの PR を引くので、**Azure DevOps・`gh` の無い環境・PR を作らない運用では効かない**。
  git だけで判定すれば、どのリポジトリでも効く。ワークツリーの片付け（§24.55）の「マージ済み」にも同じ判定を使える。
- いまの Loomo：部分的にある。判定は `git branch --merged` と gh の PR（`src/Loomo.Services/Git/GitBranchCleanup.cs:12`・`:80`、§24.121）。中身で比べる判定は無い。
- 作業の置き場：Loomo のみ
- 規模：S。やり方は手元で確かめた：分岐点を親に、ブランチの tree を持つ仮のコミットを `commit-tree` で作り、`git cherry main <仮のコミット>` が `-` なら取り込み済み。
  スカッシュ済みのブランチは `-`、取り込んでいないブランチは `+` になった。`merge-tree --write-tree` でもできるが、**この PC の git は 2.35.1 でまだ使えない**。
  取り込みのときに中身を直していると当たらない（そのときは今までどおり候補にしない側へ倒れる）。
- 関連：§24.55・§24.69・§24.121

### 4. 差分を、Claude が説明する順番で読む（元：delta 0.24.0・2026-12-17）
- 出典：https://github.com/dandavison/delta/releases/tag/0.24.0 （「Walkthroughs」）
- 元の機能：エージェントが、ブランチの差分を「説明になる順番」に並べ替え、章に分けて書く。`R w` でふつうの差分と行き来する。delta の TUI は実験的な扱い。
- Loomo でやると：`show_diff` に、章（見出し・ひとこと・ファイルと行の範囲の並び）を任意で渡せるようにする。Diff ペインはファイル一覧の代わりに章を出し、上から読み進める。
  いつでもふつうの一覧へ戻れる。どの章にも入っていない変更は、最後に「説明の無い変更」として必ず出す（Claude が触れなかった所を隠さない）。
  AI を増やすのではなく、人が大きな変更を読むときの道順を作る。
- いまの Loomo：未実装。`show_diff` の引数は folder・commit・from・to・merge_base だけ（`src/Loomo.Services/ClaudeCode/LoomoMcpServer.cs:91`・`:535`）。並びはファイル一覧の順。
- 作業の置き場：Loomo のみ
- 規模：M（章の形・ファイル一覧の置き換え・範囲が今の差分とずれたときの扱い）。画面が増えるので、先に台本で合意を取る
- 関連：§15.4・§24.50（通しで読む）・§24.107（見た印）・§43.6 D

### 5. ブラウザのページと部屋の操作を、札の文字で押す（元：cmux 0.65.1・2026-10-12・ベータ）
- 出典：https://github.com/manaflow-ai/cmux/blob/main/CHANGELOG.md （0.65.1「Click by Hint (beta)」）
- 元の機能：Cmd+J で、サイドバーの行・タイトルバーのボタン・ブラウザのページの要素に札が付き、その文字を打つと押せる。
- Loomo でやると：エディタの画面内ジャンプ（§36.10）とターミナルの札（§24.133）に続けて、**ブラウザのページのリンク・ボタン・入力欄**に同じ札を出す。
  次の段で TABS の行・ペインの見出しのボタンにも広げる。3 つの面が同じ手つきになり、ブラウザを挟むたびにマウスへ持ち替えずに済む。
- いまの Loomo：部分的にある。ターミナル（`CommandCatalog.cs:190` の `terminal.quickSelect`）とエディタにはあり、ブラウザには無い（`Services/Browser` で hint を引いて 0 件）。
- 作業の置き場：Loomo のみ（ページは差し込むスクリプト、部屋の側は WPF の重ね描き）
- 規模：M（ブラウザだけ）。部屋の側まで広げると L 寄り。入力欄に居るときのキー・別オリジンの iframe の扱いを決める
- 関連：§21.5.1・§24.106・§24.133・§36.10

### 6. 過去の Claude Code の会話を、話した中身で探す（元：cmux 0.65.1・2026-10-12／0.64.23・2026-09-14）
- 出典：https://github.com/manaflow-ai/cmux/blob/main/CHANGELOG.md （0.65.1「global search finds open Claude Code and Codex sessions by what was said in them」、0.64.23「Vault … session search」）
- 元の機能：開いている会話を、そこで話した言葉で探せる。過去の会話は日ごとに並び、リポジトリや日付の条件で絞れる。
- Loomo でやると：パレットに「Claude Code の会話を探す」。言葉を打つと、このワークスペースの記録から頼みごとと返事の一致を新しい順に出し、選ぶと**ターミナルサポートに記録を留めてそのターンを開く**
  （§43.6 A4 の口がそのまま使える）。そこから再開もできる。「前に Claude とこの話をした」へ戻る道になる。
- いまの Loomo：部分的にある。「セッションを再開…」（`src/Loomo.App.Logic/Services/ClaudeCode/ClaudeHooksFeature.cs:178`）に並ぶのは題名・最後の頼みごと・ID だけで、途中のやり取りからは引けない。
  ターミナルの横断検索（§24.67）は画面の文字が相手。
- 作業の置き場：Loomo のみ
- 規模：M（記録は大きいので、裏で読んで途中から出す。道具の出力は既定で外す）
- 関連：§24.67・§38.4・§39・§43.6 A4

### 7. 窓の位置と大きさを、モニターの組み合わせごとに覚える（元：cmux 0.64.18・2026-07-14）
- 出典：https://github.com/manaflow-ai/cmux/blob/main/CHANGELOG.md （0.64.18「Remember and restore window position and size per monitor configuration」・#7477）
- 元の機能：つないでいるモニターの組み合わせごとに、窓の位置と大きさを覚えて戻す。
- Loomo でやると：`window.json` を、モニターの並びと解像度を鍵にした数件に広げる。外のモニターにつないだとき・外したときに、その組み合わせで最後に使った置き方へ戻る。切り離した窓（`detached-window.json`）も同じ保存を使っているので一緒に効く。
- いまの Loomo：部分的にある。保存は 1 件だけで、画面の外に出るときに捨てる判定があるだけ（`src/Loomo.App.Logic/Layout/ShellWindowPlacement.cs:27`・`:47`、`DetachedWindowManager.cs:96`）。
  ノート PC だけで一度開いて閉じると、外のモニターでの置き方は上書きされて失われる。
- 作業の置き場：Loomo のみ
- 規模：S（起動時に選ぶだけ）。動いている間のつなぎ替えにも応えるなら S〜M
- 関連：§24.4

### 8. 会話を枝分かれさせて、隣に並べる（元：cmux 0.64.18・2026-07-14／Superset・2026-08-30）
- 出典：https://github.com/manaflow-ai/cmux/blob/main/CHANGELOG.md （0.64.18「Fork Conversation …」）・https://superset.sh/changelog （2026-08-30「Continue a Session with Another Agent, or Fork It」）
- 元の機能：ターミナルのメニューから、いまの会話を写した新しい会話を隣の区画や別のタブに開く。元の会話はそのまま続く。
- Loomo でやると：Claude Code が動いているタブの右クリックと「セッションを再開…」の行に「枝分かれさせて開く」を置き、新しいタブで `claude --resume <id> --fork-session` を打つ。
  今日入ったタイル表示（§24.131）で元のタブと並べれば、同じ前提から 2 つの案を見比べられる。
- いまの Loomo：未実装（`fork-session` を引いて 0 件）。`ResumeSession`（`ClaudeHooksFeature.cs:200`）は `--resume` だけ。
- 作業の置き場：Loomo のみ
- 規模：S（引数 1 つと入口 2 つ）。Claude Code の `/branch` は同じ端末の中で枝へ移るので、「並べる」ところが Loomo の分。
  2 つの会話が同じファイルを直すとぶつかるので、ワークツリーで開く選択肢（§24.17）も添える
- 関連：§24.17・§24.131・§38.4

### 9. 改行コードだけが変わった行を、そうだと言う（元：delta 0.25.0・2026-12-18）
- 出典：https://github.com/dandavison/delta/releases/tag/0.25.0 （「A change of line ending between LF and CRLF is shown」・#2425）
- 元の機能：改行コードが変わった行に印を付け、塊ごと変わったときは「改行コードが変わった」と 1 行で言う。
- Loomo でやると：差分の見出しに「改行コードが LF → CRLF に変わった（N 行）」と出し、そこから「改行コードの違いを無視」へ切り替えられるようにする。全行が赤と緑になって何が違うのか分からない、という行き止まりが無くなる。
- いまの Loomo：部分的にある。無視する設定（`src/Loomo.App.Inspect/ViewModels/Diff/DiffSessionViewModel.cs:128`）はあるが、それが原因だと教える表示は無い。差分の読み取りは `\r\n` を `\n` に
  揃える（`src/Loomo.Core/Diff/DiffUtil.cs:115`・`SideBySideDiff.cs:86`）ので、消えた行と足された行が同じ文字に見えるはず。**コードから読んだだけで、画面では確かめていない**。
- 作業の置き場：Loomo のみ
- 規模：S
- 関連：§24.25・`editor.inspectEncoding`（文字コードを調べる）

### 10. 複数の URL を、まとめてブラウザで開く（元：Vivaldi 8.3・2026-11-05）
- 出典：https://vivaldi.com/blog/vivaldi-on-desktop-8-3/ （「Paste and Go, for a whole list of links」）
- 元の機能：URL の並んだ文章を URL 欄に貼ると、それぞれをタブで開く。
- Loomo でやると：ターミナル・エディタの選択の右クリックに、URL が 2 つ以上あるときだけ「N 個の URL をブラウザで開く」を出す。URL 欄への貼り付けでも同じにする。Claude の返事やログに並んだ URL を 1 つずつ押さずに済む。
- いまの Loomo：未実装（選択から複数の URL を取り出して開く口は見つからなかった）。
- 作業の置き場：Loomo のみ
- 規模：S（開く前に数を見せる。上限を置く）。効き目は 10 件の中でいちばん小さい
- 関連：§24.7・§24.46・§24.131

## 検討したが見送り

| 機能 | 製品・版 | 見送り理由 |
|---|---|---|
| TUI が画面の幅で折った行を、コピーのときにつなぐ | cmux 0.65.0・2026-10-05 | 幅ちょうどの行を当て推量でつなぐので、既定は切ってある。Claude Code の返事は、ターミナルサポート（§39）の文書から折り返しなしで写せる |
| 最後に頼みごとを送ったペインへ戻るキー | cmux 0.65.1・2026-10-12 | 待っている Claude へ移る Ctrl+Shift+J（§38.10）、直前のペイン（§24.58）、最近使った順（§24.65）で足りる |
| パスワード入力中の錠の印 | cmux 0.65.0 | 端末のエコーが切れたことで判定する。ConPTY 越しにその状態を受け取る道が無い |
| 直近のスクリーンショットをターミナルへ貼る | cmux 0.65.0 | Windows の画面切り取りはクリップボードに入るので、そのまま貼れる |
| 別のエージェントに会話を引き継ぐ | Superset・2026-08-30 | 住人は Claude Code（§38）。エージェントを増やすことは評価軸ではない |
| エラーで止まったエージェントに自動で「続けて」と送る | cmux 0.65.0 | 人の見えない所で既存のタブに打ち込むことになる（AGENTS.md の線） |
| 通知の規則エンジン（条件で通知・コマンド・webhook） | cmux 0.64.23・2026-09-14 | 総数競争。Claude Code のフックで書ける |
| ワークツリーの sparse checkout | Superset・2026-08-09 | 巨大なモノレポ向け。手元のリポジトリの規模では効かない |
| プロジェクトのアーカイブ・自動化・モバイル・共有ページ・複数人での操作 | Superset／cmux Cloud／Cursor（2026-12-07 ほか） | クラウド・アカウント必須、共同編集は非目標 |
| PR のイベントを待ち受ける（`gh event listen`） | GitHub CLI v2.105.0・2026-11-18（プレビュー） | リポジトリ側で有効にする必要があるプレビュー。安定したら §24.39・§24.93 の更新に使えるか見直す |
| `.http` で GraphQL を送る・信頼されていない証明書を受け入れる | Visual Studio 2026 18.13・2026-12-08 | どちらも `HttpRequestRunner` には無いが、部屋の性質には効かない。証明書を黙って受け入れるのは危ない。使う場面が出たら別に |
| ファイルのリンクを、その場で覗く（Peek Definition） | Visual Studio 18.13 | 押せばそのファイルと見出しへ着地する（§24.109）。覗き窓を足すほどの差が無い |
| 狭いときにミニマップを縮める・スクロールバーの右クリックで表示を切り替える | Visual Studio 18.13 | エディタの細部 |
| ペインの拡大と戻し | RAD Debugger v0.9.30-alpha・2026-12-18 | ペインの全画面とステージモード（§26）がある |
| プレビュー欄を 2 つ出す（`--preview2`） | fzf v0.77.0・2026-12-26 | パレットの右の欄は 1 つで足りている |
| 縦のタブを乗せたときだけ広げる・ピン留めを格子に並べる | Vivaldi 8.3・2026-11-05 | 乗せると動く帯は、周辺視野として常に読める TABS と逆向き |
| 追跡用の引数を外して URL を写す | Vivaldi 8.3 | 開発の URL ではまず出番が無い |
| 裏のスクロールバックを圧縮する | Rio v0.6.0・2026-12-26 | 性能の話。困っている実測が無い |
| 作業フォルダーが消えたら、いちばん近い親へ移る | Nushell 0.118.0・2026-12-19 | シェルの仕事 |

## 既にあった（誤認防止）

| 機能 | 製品 | Loomo の該当（§・コード） |
|---|---|---|
| 閉じたターミナルを、動いているプロセスごと戻す | Superset・2026-12-14（10 秒以内） | 3 分まで預かる（§24.41）。過ぎても画面は書庫で読める（§24.72） |
| 途切れた会話を自分で再開する | Superset・2026-08-23／cmux 0.65.0 | 画面だけ戻したタブで `claude --resume`（`WorkspaceSessionCoordinator.cs:80`） |
| OSC 7501（プログラムが自分で言う状態） | cmux 0.65.1 | §24.61 |
| 全部のターミナルを横断して探す | cmux 0.65.0 | §24.67 |
| スクロールバーのコマンドの印 | cmux 0.65.0（頼みごとの印） | Terminal の `TerminalTabView.ScrollMarkers.cs`。Claude の頼みごとの目次はターミナルサポート（§39） |
| 複数行の貼り付けの確認 | Rio v0.6.0・cmux 0.65.0 | `TerminalClipboardCoordinator.cs:28`（`multilinePasteApproved`） |
| 直前のコマンドの出力だけを写す | Rio v0.6.0 | §24.21 |
| 画像・PDF の差分を左右に並べる | Superset・2026-09-06 | §24.116 |
| ページの要素を指して Claude へ渡す（デザインモード） | cmux 0.64.20・Superset・2026-08-23 | §24.110 |
| 配置に名前を付けて保存する | cmux 0.64.18 | `SavedLayoutSet`（`ShellWindow.Layouts.cs:5`） |
| 差分のファイルに「見た」印 | delta 0.24.0・cmux 0.65.0 | §24.107 |
| Git に載らないファイルをワークツリーへ引き継ぐ | worktrunk（`copy-ignored`） | §24.48 |
| `.http` の gzip／deflate の応答・`.env` の参照 | Visual Studio 18.13 | `HttpRequestRunner.cs:77`（`DecompressionMethods.All`）・`HttpVariableResolver.cs:17` |
| ほかの Markdown の見出しへのリンクで、その見出しへ | Visual Studio 18.13 | §24.109 |

## 調べた範囲

- GitHub API で 70 あまりのリポジトリの版を洗い、12-25 以降に出たものを見た。本文を読んだのは fzf v0.77.0（12-26）・Rio v0.6.0（12-26。CHANGELOG の先頭 5,000 字）。
  Claude Code は 2.1.358（12-24）が最新で新しい項目なし。lazygit・Trilium・PowerToys・Wox・Zen・Windows Terminal・Zed は前回から新しい版なし（PowerToys の 12-25 の版と lazygit・Trilium は前回読了）
- 今回初めて読んだもの：
  - cmux：CHANGELOG の 0.64.17 より後〜0.65.2（2026-07-14〜10-14）。「Added」は iOS・Cloud を除いて読み、「Changed」は大半、「Fixed」は読んでいない。
    「Unreleased」にあるもの（Claude のワークツリーにサイドバーが付いていく、など）は出た日が無いので候補にしていない
  - Superset（Paradev）：公式サイトの changelog の 2026-08-09〜12-27。モバイル・クラウド・プラグイン・課金は飛ばした。8 月 9 日より前は途中で切れて読んでいない
  - worktrunk：v0.68.0〜v0.85.1（2026-07-15〜12-13）の「Improved」と、v0.83.0 以降の「Fixed」。v0.82.0 は途中まで
  - delta 0.20.0〜0.25.0（10-04〜12-18）・git-town v24.0.0〜v24.3.0（07-23〜12-13）・fish 4.10.0（12-21）・RAD Debugger v0.9.30（12-18）
  - GitHub CLI v2.101.0〜v2.108.0（09-15〜12-16）の見出し。それより前の期間内の版は読んでいない
- 前回までの読み残し：
  - Visual Studio 2026 18.13.0（12-08）は IDE・生産性・`.http`・Razor の節を読んだ。Copilot は流し読み、デバッグは読んでいない
  - Chrome DevTools の 11 月号（10-20・Chrome 155/156）を読んだ。WebView2 の DevTools がそのまま開くので、足すものは無し
  - Vivaldi 8.3（11-05）の告知を読んだ。詳しい変更の一覧は読んでいない
  - Nushell 0.118.0 は残りの見出しをほぼ全部見たが、本文は一部だけ
- VS Code 1.152 はまだ Insiders で、ページの最終更新も前回と同じ 12-17。Raycast は Windows の v2.15〜v2.18（12-03〜12-18）、Cursor は 10-16〜12-07 を見て、候補なし
- 読めなかったもの：Rider 2026.3.1（12-07）は ComponentSource が自動の取得を断り、検索の要約だけ（設定の画面が操作を塞がなくなった、など）。候補にはしていない
- 読まなかったもの：Codex・opencode・brave・Neovim・Logseq・Lapce・SiYuan のプレリリース
- 実際に試したのは、使い捨てのリポジトリでの入れ子のワークツリーの削除・スカッシュの見分け・退避の手順（git 2.35.1）。それ以外の「いまの Loomo」はコードを読んだ結果で、アプリは動かしていない
