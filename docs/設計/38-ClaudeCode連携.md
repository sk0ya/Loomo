# §38 Claude Code 連携（ターミナルの Claude Code を部屋の住人にする）

> 作成日: 2026-10-17 / 状態: **実装済み**（IDE 連携・フック・セッション再開・コンテキスト量・EDITOR の受け口）。
> 関連する正本: 袖の活動バッジ（タイトルの印・承認待ち）は §24.1.1、エディタ→Claude の @参照と「前面が埋まった
> 端末へは打ち込まない」は §24.3.1、常駐セッションは §34、ハーネスペイン（記録の場所探し）は §37。

## §38.1 目的と位置

人間は Loomo の**可視ターミナル**で Claude Code を動かして開発している。Loomo の内蔵エージェント（§2）とは別に、
部屋の中に居るもう一人の住人として扱う。ただし主役は変わらず人間で、Loomo が Claude を操るのではない。
「Claude が何をしているか・何を待っているか」が周辺視野に入り、人間の見ている場所・部屋の診断が言わなくても
Claude に伝わる。§24 の物差しで言えば次のとおり。

| 物差し | ここでの意味 |
|---|---|
| 周辺視野 | 袖のバッジ（作業中／承認待ち／質問あり／返事待ちかも／終わった、§24.1.1・§38.12）・タスクバーの点滅・見出しのコンテキスト量（§38.4） |
| 素材の流れ | 選択→Claude（selection_changed）、@参照（§24.3.1）、コンポーザ→Claude（§38.5）、提案→Diff（§38.3） |
| 復元 | セッションの再開（§38.4）——常駐セッションが切れても会話へ戻れる |

## §38.2 IDE 連携（VS Code 拡張と同じ口）

Claude Code は VS Code / JetBrains 拡張と、**IDE 側が待ち受ける WebSocket ＋ MCP（JSON-RPC）**で話す。公開仕様は
無いので、互換実装 claudecode.nvim の `PROTOCOL.md` を正本にし、**Claude Code 2.1.302 を実際に繋いで確かめた**
（initialize → tools/list → `closeAllDiffTabs` → `getDiagnostics`、`selection_changed` から選択を答えられる）。

- **発見**: IDE が `~/.claude/ide/<port>.lock`（`CLAUDE_CONFIG_DIR` を尊重）に `pid`・`workspaceFolders`・
  `ideName`・`transport:"ws"`・`authToken` を書く。ターミナルに `CLAUDE_CODE_SSE_PORT=<port>` と
  `ENABLE_IDE_INTEGRATION=true` があれば、そこで起動した claude は lock を読んで自分から繋ぐ。Loomo は
  **自分のターミナルにだけ**これを渡す（`ConfigureTerminalSession` が常駐でも自前でも同じ環境変数を足す）。
- **認証**: 握手の `x-claude-code-ide-authorization` がトークンと一致しなければ 401。待ち受けは 127.0.0.1 のみ。
- **ポートは前回と同じものを先に試す**（`%LOCALAPPDATA%\Loomo\claude-ide-port`）。端末のシェルは Loomo より
  長生きする（§34）ので、再起動後も古いシェルの環境変数が指すポートで待てるように。
- **WebSocket は自前の握手**＋`WebSocket.CreateFromStream`。HttpListener（http.sys）は URL 予約や管理者権限が
  絡むので使わない。
- **答えるツール**（`ClaudeIdeTools`）: `openFile`・`openDiff`・`getCurrentSelection`・`getLatestSelection`・
  `getOpenEditors`・`getWorkspaceFolders`・`getDiagnostics`・`checkDocumentDirty`・`saveDocument`・`close_tab`・
  `closeAllDiffTabs`。`executeCode`（Jupyter）は持たない。
  - `getDiagnostics` は**問題一覧の全件**（`ProblemsViewModel.AllProblems`、表示の絞り込みを通さない）——
    LSP・ビルド・コンパイラ・StyleCop・タスクの全発生源。人間の見え方の好みで Claude の知る範囲を狭めない。
  - 行・列は 0 始まり。URI は `file:///C:/…`（ドライブは大文字。`file:///c%3A/` も受ける）。
- **選択の通知**: アクティブなエディタの選択（無ければキャレットの空の選択）を、落ち着いてから（200ms）
  `selection_changed` で送る。**誰も繋いでいなければ何もしない**——打鍵の経路に仕事を足さない（§31.15）。
- 層: 通信とツールは `Loomo.Services/ClaudeCode/`（`ClaudeIdeServer`・`ClaudeIdeTools`）、エディタ・診断・差分への
  問い合わせは App が `IClaudeIdeHost` を実装（`ShellWindow.ClaudeIde.cs`）。サーバーのスレッドから来るので
  答えはすべて Dispatcher を通す。
- 設定: `LoomoSettings.ClaudeCodeIdeIntegration`（既定 ON、ターミナル設定のチェック）。再起動後に効く。

## §38.3 編集の提案（openDiff）

Claude が承認の要る編集をするとき、IDE が繋がっていれば `openDiff` で提案を送り、**人間が決めるまで返事を待つ**。

- 差分は Diff（ペインか別ウィンドウ、§24.5.2 の振り分け）に「いま ↔ Claude の提案」の比較として出す。
- 決めるのは**ターミナルペイン上端のバー**（`ClaudeProposalViewModel`）——「受け入れる／却下／差分を見る」。
  Claude はターミナルにも同じ提案の Yes/No を出している。そちらで答えれば Claude が `close_tab` を送ってくるので、
  バーからも消える（却下として閉じる＝claudecode.nvim と同じ）。どちらで答えても同じ結論。
- 受け入れの返事は `FILE_SAVED` ＋最終本文、却下は `DIFF_REJECTED` ＋タブ名。**ファイルを書くのは Claude**で、
  Loomo は書かない。受け入れの1秒後に開いているタブを読み直す。
- 提案は重なりうる（並行するエージェント）ので列に積み、先頭から1件ずつ。同じタブ名で重ねて来たら前のを畳む。

## §38.4 フック・セッション・コンテキスト量

`Notification` と `SessionStart` の2つのフックを Loomo へ届ける（`ClaudeHookBridge`）。

> **2026-11-16 から**：フックの本体は MCP の橋の exe（`sk0ya.Loomo.McpBridge.exe hook`）。環境変数ではなくプロセスの親子でタブを
> 見分け、Loomo の MCP サーバーの `/hook` へ渡して答えを受け取れる（§45.3.1）。下の PowerShell のスクリプトとパイプは、前の版の
> 設定のまま動いている claude と、MCP サーバーを切った Loomo のために残してある。

- **経路**: フックのスクリプト（`%LOCALAPPDATA%\Loomo\claude\loomo-claude-hook.ps1`）が、Loomo のターミナルが
  渡す `LOOMO_TERMINAL_TAB`（どのタブか）と `LOOMO_CLAUDE_HOOK_PIPE`（宛先、ユーザーごとに固定名）を読み、
  フックの入力 JSON をタブ ID と一緒に1行で名前付きパイプへ送る。**どちらも無ければ即終了**——設定はユーザー全体に
  入るので、Loomo の外の claude では無害であることが前提。標準入力は WinPS 5.1 の OEM コードページを避けて
  バイトのまま UTF-8 で読む。
- **設定は明示的に**: パレット「Claude Code のフックを設定」で `~/.claude/settings.json` に足す（他の設定・
  他のフックには触らず、Loomo のスクリプトを指す項目だけ。初回だけ `settings.json.loomo-backup` を残す）。
  「フックを外す」で Loomo の項目だけ外す（`ClaudeHookInstaller`）。
- **承認待ち**: `notification_type: "permission_prompt"`（古い版は文言の "permission"）で袖のバッジを
  「● Claude 承認待ち」にする（§24.1.1）。実測で、承認ダイアログの間もタイトルの印は ✳ ＝タイトルだけでは
  ターンの終わりと区別できない。
- **セッション**: `SessionStart` の `session_id`・`transcript_path` でタブとセッションを結ぶ。
  - ターミナル見出しに**コンテキスト量**（`⧉ 123k`。最後の応答の usage の入力＋キャッシュ読み書き）を出す
    ——Claude Code の statusline 相当を部屋の見出しに。ターンの終わりとタブの切り替えで、記録を裏で読み直す。
  - パレット「Claude Code のセッションを再開…」: ワークスペースのセッション（§37 の記録の場所探しを流用）を、
    Claude が付けた題名（`ai-title`）・最後の頼みごと・コンテキスト量つきで新しい順に並べ、選んだものを
    新しいタブで `claude --resume <id>`（シェルがプロンプトを出してから打つ。5 秒で諦めて打つ）。

## §38.5 コンポーザと EDITOR

- **コンポーザ→Claude**: 前に出ているタブで Claude が動いていれば、▶ は PowerShell の1行に組み直さず、本文を
  **bracketed paste** で包んで送り、300ms 後に Enter。複数行が1つの頼みごとのまま届く（行ごとの Enter で
  ばらばらに送信されない。実測で 3 行が1件として届いた）。
- **EDITOR の受け口**（`LoomoEditBridge`、`code --wait` 相当）: Loomo のターミナルの `EDITOR`／`VISUAL` は
  `loomo-edit.cmd`（→ `loomo-edit.ps1`）を指す。スクリプトはパスを名前付きパイプへ送り、Loomo はそのファイルを
  エディタのタブで開いて、**タブを閉じたら**返事をする。Claude Code の Ctrl+G（プロンプトを外部エディタで書く）
  も `git commit` のメッセージも部屋のエディタで書ける（Ctrl+G の往復は実物で確認）。Loomo に繋がらなければ
  メモ帳で開いて待つ。Loomo を起動した環境に `EDITOR`／`VISUAL` があれば上書きしない。

## §38.6 タイトルの読み方（Terminal 1.0.45）

§24.1.1 の印は、タブ見出し（`HeaderTitleChanged`）ではなく**生のタイトル**（`TerminalTabView.WindowTitleChanged`、
Terminal 1.0.45 で追加）から読む。見出しは `/` `\` を含む部分をパスとみなして捨てるので、「◐ Fix src/foo.cs」の
ような題が読めず状態を見失っていた。

## §38.8 動いている Claude Code の一覧（2026-10-18）

**動機**: VS Code の Agents ウィンドウは、並行して回しているエージェントのセッションを「入力待ち」「結果あり」の
印つきで並べる。Loomo の袖のバッジ（§24.1.1）はペイン単位の集約なので、ワークツリーごとに Claude を回して
いると「承認待ち」は分かっても**どのタブが**待っているかが分からず、タブを1つずつめくることになる。

- **パレット「動いている Claude Code の一覧」**（`claude.agents`）。このワークスペースのターミナルタブのうち
  Claude の印が出ているものを1行ずつ。選ぶとターミナルペインへ行き、そのタブを前に出す。
- **並びは人間の番が先**: 承認待ち → 質問あり → 返事待ちかも → 終わった（未読）→ 待機 → 作業中（§38.12）。
  同じ段の中は最後に印が動いた順（`PaneActivityTracker.AgentTabs`）。
- **行の中身**: 題は Claude が付けたタイトル（印を外したもの、`ClaudeCodeTitle.Subject`）、無ければ記録の
  `ai-title`、それも無ければタブ名。右端に状態とコンテキスト量（`⧉ 123k`）。詳細にタブ名・場所（cwd）・
  最後の頼みごと・セッション ID。コンテキスト量と頼みごとは記録から読むので裏で読み、読めなくても一覧は出す。
- **1つも居なければ**そう言い、「セッションを再開…」（§38.4）を隣に置く——終わったセッションへ戻る入口はそちら。
- **持たないもの**: VS Code の「PR がマージされたらセッションを完了に」は持たない。Claude のセッションは
  ターミナルのタブそのもので、閉じれば消える——別の「完了」状態を足すと、タブとの二重管理になる。
- 実装: `Services/Diagnostics/ClaudeCodeTitle.cs`（`ClaudeAgentTab`・`ClaudeAgentState`）、
  `PaneActivityTracker.AgentTabs`、`Views/Shell/Activity/ShellWindow.ClaudeAgents.cs`。
  テスト: `ClaudeCodeTerminalActivityTests`（並び順・終わったタブが消える・題の読み方）。

## §38.9 会話の画像をターミナルの中に出す（Terminal 1.0.74・2026-12-27）

Claude Code 2.1.353 から、全画面表示の会話に画像の縮小表示が出る（クリックで拡大）。ただし出すのは Ghostty と kitty だけで、
Loomo では出ていなかった。

- **タブの環境変数に `CLAUDE_CODE_FORCE_TERMINAL_IMAGES=1` を足す**（`ShellWindow.ClaudeIde.cs` の `TerminalEnvironmentFor`）。
  `TERM` や `TERM_PROGRAM` で kitty を名乗らないのは、キー入力や通知など画像以外の動きまで変わるため。
  この変数は変更履歴に載っておらず、本体の中で見つけたもの（2.1.358 で確認）。効かなくなったら、まず `claude --debug-file` の
  `Terminal capabilities:` の行で `kittyGraphics=` を見る。
- **方式は Kitty Graphics の Unicode placeholder**（`U=1`）：画像を送り、出したい場所に目印の文字（U+10EEEE）を並べる。
  Terminal 1.0.74 が、目印のマスを画像の一部として描く。
- 見たくないときは Claude Code 側の `CLAUDE_CODE_IMAGE_THUMBNAILS=0`。
- **限界**：環境変数なので新しく開いたタブから効く。画面モデルと出力の読み取りは常駐ホスト（§34）も持つので、ホストが 1.0.74 より古い間は、
  繋ぎ直す（乗り換えも含む）と画像が目印の位置ではなく届いたときのカーソル位置（入力欄のあたり）に重なって残り、拡大した画像の 1 マスが「��」に化けることがある。
  乗り換え（`handoff`）ではホストが替わらないので、Loomo をふつうに閉じて開き直すまで続く。`NO_COLOR` があると出ない（目印は文字色で画像を指す）。

## §38.7 既知の穴

- 常駐セッションの復元直後、待機中の claude は次にタイトルが変わるまで検出されない（OSC133 の C も replay では
  履歴扱い）。その間は §24.3.1 の「前面が埋まった端末へは打ち込まない」も効かない。
- 既存のタブ（設定を入れる前に開いたもの・常駐で繋ぎ直したもの）には環境変数が無い。IDE 連携・フック・
  EDITOR は**新しく開いたタブ**から効く。
  - IDE 連携だけは、そのタブの claude で **`/ide` → Loomo** を選べば繋がる（2026-11-17、Claude Code 2.1.326 で確認：
    環境変数を消した claude を擬似端末で動かし、一覧に Loomo が出る → 選ぶ → `Connected to Loomo.`）。claude は
    `~/.claude/ide/*.lock` の `workspaceFolders` で見つけるので、cwd がワークスペースの外だと一覧に出ない。
    選んだ直後の「自動で繋ぐか」に Yes と答えると（ユーザー全体の設定 `autoConnectIde`）、次からは `/ide` も要らない。
  - `-p`（非対話）の claude は、環境変数があっても `--ide` を付けても IDE に繋がない。
  - フックは §45.3.1 からプロセスの親子でタブを見分けるので、古いタブでも効く。EDITOR だけはタブを開き直すしかない。
- `getOpenEditors` などはモデルには出ていない（Claude Code が IDE ツールのうちモデルに見せるのは診断など一部）。

## §38.10 自分の番のターミナルを TABS で見分け、1 打で移る（2026-12-28）

**動機**: 軌跡（2026-11-28〜12-28）で一番多い操作はターミナルのタブの切り替えだった（1,111 件中 488 件）。承認待ちは動いているもの面（§24.54）に
出るが、TABS と同じ段で切り替える面なので同時には見えず、待っているタブへ直接行くキーも無かった。

- **TABS の行の 2 行目**の先頭に状態を出す：「● 承認待ち」「● 質問あり」（赤）・「? 返事待ちかも」（アクセント）・「✓ 終わった（未読）」（緑）・「待機」・「◐ 作業中」（分け方は §38.12）。語は §38.8 の一覧と同じ。
  続きは、いまの状態になってからの時間（§38.10.1）と場所（「▶ claude」は言い直しなので出さない。起動してからの時間はツールチップに残る）。見出しからは Claude のタイトルの印を外す。
- **`Ctrl+Shift+J`**（`claude.nextWaiting`・パレットにもある）：承認待ち → 質問あり → 返事待ちかも → 終わった（未読）の順に移る。答えずに押し続ければ次へ巡る。ターミナル以外（ブラウザ等）を見ているときは、選ばれているだけのタブも行き先に数える。ほかに無ければそう言う。
- **印をタブ単位にした**。以前はペイン単位で「見ている」を決めていたので、ターミナルペインを出している限り、裏のタブが承認を待ち始めても
  印が残らなかった（§38.8 の一覧・動いているもの面も同じ）。タブが分割のどれかに立っているときだけ「見ている」とする。
  袖・ドックの帯のバッジは今までどおりペイン単位（`AgentApproval`／`AgentUnseenTurn`）、一覧・TABS・動いているもの面はタブ単位
  （`TabApproval`／`TabUnseenTurn`）。
- 承認待ちは、OSC 7501 の申告（§24.61）があれば**見ても答えるまで残す**（答えずに離れたタブを見失わない）。フックだけのときは、断ったことが
  分からず残り続けるので、タブを見たら流す。
- 実装: `PaneActivityTracker`（`MarkTabSeen`）・`PaneActivityMonitor.MarkShownTabsSeen`・`PaneSplitView.Rebuilt`・`TabEntryViewModel.AgentLabel`／
  `RowSummary`／`RowTitle`・`ClaudeAgentsFeature.GoToNextWaiting`。テスト: `ClaudeWaitingTabsTests`。

### §38.10.1 いまの状態になってからの時間（2027-01-01）

**動機**: §38.10 で「▶ claude · 12分」を状態の言い直しとして外したとき、時間まで消えた。長引いている作業か、どれだけ待たせているかは状態の語だけでは分からない。

- 状態の語のすぐ後ろに出す：「◐ 作業中 3分12秒 · 場所」「● 承認待ち 5分 · 場所」。起動してからの時間ではなく、**いまの状態になってからの時間**。
- 作業中だけ秒まで出して 1 秒ごとに進める。待ちと待機は分まで、1 時間を超えたら「3時間」（1 分未満は出さない）——待ちの行が並ぶと、目の端で数字が動き続ける。
- 数え直すのは、作業中・承認待ち・質問あり・手が空いた、の間を移ったとき。「終わった（未読）」「返事待ちかも」「待機」は手が空いてからの 1 つの状態として数える（見ただけで 0 に戻さない）。
  承認に答えて作業に戻ったら、作業中は 0 から数え直す。
- 常駐のシェルに繋ぎ直した直後（§34）は、状態がいつ始まったかを見ていない。Claude Code が `~/.claude/sessions/<pid>.json` に書く `statusUpdatedAt` を使い、それも無ければ次に状態が変わるまで時間を出さない（0 から数えない）。
- 実装: `PaneActivityTracker`（`TerminalState.TrackPhase`）・`ClaudeAgentTab.SinceUtc`・`TabEntryViewModel.AgentElapsed`・`TerminalStatusBoard`（時計）。テスト: `ClaudeWaitingTabsTests`。

## §38.11 会話を中身で探す・枝分かれさせる（2026-12-28）

- **探す**：パレット「Claude Code の会話を中身で探す…」（`claude.searchConversations`）。言葉を聞き、このワークスペースの記録の頼みごとと返事から
  当たったターンを、新しい会話から順に並べる（60 件まで）。選ぶと「このターンを読む」（ターミナルサポートに記録を留める・§43.6 A4）・「再開」・「枝分かれさせて開く」。
  道具の呼び出しと出力は探さない（読んだファイルの中身で埋まる）。記録は 4 本ずつ並行で読む：973MB・122 本で 1.3〜2.6 秒。
- **枝分かれ**：「Claude Code のセッションを枝分かれさせて開く…」（`claude.forkSession`）。再開と同じ一覧から選び、新しいタブで
  `claude --resume <id> --fork-session` を打つ。Claude Code の `/branch` は同じ端末の中で移るので、並べて見比べる（§24.131）ときに使う。
- 実装: `ClaudeConversationSearch`・`ClaudeConversationSearchFeature`・`ClaudeHooksFeature.ForkSession`。テスト: `ClaudeConversationSearchTests`。

## §38.12 「答えが要る」と「終わっただけ」を分ける（2026-12-28）

**動機**: 「入力待ち」と「待機」の違いは、終わったターンのタブを**見たかどうか**だけだった。終わっただけでも「入力待ち」と出て、文章で聞かれているタブも
一度見ると「待機」に紛れ、`Ctrl+Shift+J` でも戻れなかった。選択肢での質問は「承認待ち」と出ていた（申告の `kind` を捨てていた）。「入力待ち」の語はやめた。

| 表示 | 条件 | 根拠 | 消えるとき |
|---|---|---|---|
| ● 承認待ち | 許可・認証を待って止まっている | OSC 7501 の `blocked`（`kind` が質問以外）／フックの `permission_prompt` | 答えたら（フックだけなら見たら） |
| ● 質問あり | 選択肢で質問して止まっている | OSC 7501 の `blocked`・`kind=question` | 答えたら |
| ? 返事待ちかも | ターンは終わり、最後の返事が人の答えを待っている | 返事を **Haiku に読ませた判定**（`ClaudeReplyJudge`） | 次の頼みごと・`/clear`・終了 |
| ✓ 終わった（未読） | ターンが終わり、質問は見当たらない | 作業中→待機の遷移 | タブを見たら「待機」へ |
| 待機 | 終わって見た・まだ何も頼んでいない | | |

- **返事は読ませて判じる**：Claude Code は文章で聞いて終わったターンも「終わった」としか外へ知らせない。自分では返事をモデルに読ませて分類しているが
  （`post_turn_summary`）、手元の記録・`~/.claude/sessions/*.json`・フックのどれにも出てこない（2.1.358 で確認）。同じことを Loomo の側でする。
  - 裏で `claude -p --model haiku --effort low` を 1 ターンに 1 回（道具なし・フックなし・会話を残さない）。返事の末尾 3,000 字を渡し、答えが要るかと、その問いを 1 文で受け取る。
  - 最初は語尾（「？」「〜ますか」）で見ていたが、やめた。「IP アドレスを教えてください」と「何かあれば教えてください」を分けられず、質問のあとに出典や案内が続くと外す。
    実際の返事 52 件で、語尾は 47 件・Haiku は 52 件正解（正解は手で付けた。うち 34 件は指示文の調整に使っていない）。指示文を変えたら測り直す。
  - 代償：1 回に入力 約 1,700・出力 約 150 トークン（Haiku）、中央値 2.5 秒（最大 3.7 秒）。その間は「終わった（未読）」か「待機」が出ている。30 秒で打ち切り、失敗したら「終わった」のまま。
  - モデルの判定なので「かも」を付け、本人の申告（●）と混ぜない。
- 返事は Stop フックで読む（§24.122）。フックの無い Claude では「返事待ちかも」は出ず「終わった（未読）」になる。
- フックだけ（申告の無い端末）では、質問のダイアログも「承認待ち」と出る。
- 袖のバッジも同じ順で集約する（「● Claude 質問あり」「? Claude 返事待ちかも」「✓ Claude 終わった」）。バッジは今までどおりペインを見たら消える。
- 動いているもの面の「返事待ちかも」の行には、返事の書き出しでなくその質問を出す。
- 質問のダイアログが開いている間は、承認待ちと同じく頼みごとを打ち込まず（§24.114）、安定版の乗り換えも止める（§46）。
- テスト：`ClaudeReplyReaderTests`・`ClaudeWaitingTabsTests`・`RunningEntriesTests`。

## §38.13 独立した作業を並行して進めさせる（2027-01-01）

**動機**: 並行作業を始める手間（名前を考え・ワークツリーを作り・タブを開き・Claude に事情を写す）を人に負わせない。頼みごとは今までどおりターミナルの
Claude Code に打つだけで、分けられる作業は Claude が自分で分ける。Loomo がするのは**判断の材料を渡す**ことと、**正しく始める**こと。

- **渡すもの**（フックの `additionalContext`。画面には出ない・ターミナルには打たない）：
  - 会話の始まり（SessionStart。`/clear`・圧縮のあとも）：分ける目安・分けない目安・相手への書き方（`ClaudeParallelWork.Guide`）。
  - 頼みごとのたび（UserPromptSubmit）：**同じリポジトリで動いているほかの Claude**（題・作業中か・同じ作業ツリーか）。まだ知らせていない相手か、題が変わった相手が
    居るときだけ（`ClaudePeerNotices`）。同じ作業ツリーに居れば「自分のファイルだけを名指しでステージする」を添える。
    材料は `~/.claude/sessions/*.json` なので、別の部屋・Loomo の外の Claude も入る。手が空いて 1 時間を超えたもの・プロセスの無いものは除く。git は起こさない（実測 13ms）。
- **始める**：MCP の道具 `start_parallel_work`（名前・頼みごと・場所）。新しいタブ（前に出さない）で
  `claude '<頼みごと>' --worktree <名前> --name <名前> --settings <…>` を 1 回打つ。済んだら通知欄に出す。進み具合は TABS・▶（§24.54）にふつうの Claude として並ぶ。
  - 起動の行を Claude に組ませない（`open_terminal` で済ませない）理由：`claude --worktree` は既定で **origin から**枝を切り、push していないコミットが抜ける
    （2.1.358 で確認）。`worktree.baseRef: head` を `--settings` で渡していまのコミットを土台にする。引用符の事故も 1 か所で防げる（`ParallelWorkCommand`）。
  - コミットしていない変更は渡らない。それを土台にする作業は分けない、と目安に書いてある。
  - 断るとき：リポジトリの外・同じ名前のワークツリーがある・同じリポジトリで 3 つ以上が作業中・ターミナルのペインが出ていない・**分けて始めた側から**（孫を作らない）。
    断られたら自分で順に進める。
- **分けて始めた側**には別の決まりを渡す（`SplitGuide`）：頼まれた範囲だけ・さらに分けない・自分のブランチへコミットして報告する。
  元のブランチへの取り込み・push・ワークツリーの片付けは人に頼まれるまでしない（片付けは §24.55）。
- **設定**：設定 → ターミナルの「独立した作業を Claude に並行して進めさせる」（既定は入）。切ると目安も知らせも道具も出ない。
- **前提**：フックと MCP の登録が済んでいること（どちらも人が 1 回だけ）。フックだけなら知らせは届くが、分けることはできない。
- **既知の限界**：分けて始めたタブかどうかは Loomo が動いている間だけ覚える（起動し直したあとに `/clear` すると、ふつうの目安が渡る）。
  目安どおりに分けるかは Claude の判断。
- 実装: `ClaudeParallelWork`・`ClaudePeerNotices`（`Loomo.Services/ClaudeCode`）、`GitWorkTreeHeads.Locate`、`LoomoMcpFeature`（フックの答えと道具）。テスト: `ClaudeParallelWorkTests`。
