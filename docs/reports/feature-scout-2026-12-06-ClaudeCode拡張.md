# 他ツールの新機能からの取り込み候補（2026-12-06・焦点：Claude Code の拡張機能（VS Code / JetBrains）・期間：2026-06〜2026-12-04）

Loomo は VS Code 拡張と同じ IDE 連携の口（§38.2）で Claude Code と話しているので、拡張が画面側でやっていることのうち、
**ターミナルの Claude Code が自分では出せず、部屋が出すと効くもの**を拾った。CLI がもう出しているもの（`/rewind`・`/tasks`・
`/hooks` 等）は、支援ペインの決まりに沿って見送りにした（見せ方を変えるだけの価値しか無いため）。

## まず手を付けるなら

1. 提案の差分を出しても焦点を動かさない（S）
2. 提案の差分を変更ごとに受け入れ／却下・右側を直してから受け入れ（M）
3. フォルダーツリーの右クリック「Claude Code へ渡す」（S）
4. 開いているセッションを「再開」したら、そのタブへ行く（S）

## 推す

### 1. 提案の差分を出しても、人の手元の焦点を動かさない（元：VS Code 拡張 2.1.331・2026-11-23）
- 出典：https://code.claude.com/docs/en/changelog （2.1.331「diffs from a terminal session open without moving keyboard focus」）
- 元の機能：ターミナルの Claude が出した編集の提案の差分は、開いてもキーボードの焦点を奪わない。
- Loomo でやると：`openDiff` の差分を Diff に出すときに `takeFocus: false` を渡す。人はターミナルで Claude に打っている
  最中のことが多く、そのまま 1／2 で答えるか、上端のバーで決められる。LoomoMcpFeature の「焦点を奪わない」と同じ線。
- いまの Loomo：未実装（`src/Loomo.App.Logic/Services/ClaudeCode/ClaudeIdeIntegration.cs:154` が `IRoomDiff.Show` を
  既定の `takeFocus = true` で呼んでいる）
- 作業の置き場：Loomo のみ
- 規模：S（引数 1 つ。差分を見たいときはバーの「差分を見る」で前に出す）
- 関連：§38.3、§24.5.2

### 2. 提案を変更ごとに受け入れ／却下・右側を直してから受け入れる（元：VS Code 拡張 2.1.275・2026-09-17、2.1.331・2026-11-23、2.1.337・2026-12-04）
- 出典：https://code.claude.com/docs/en/vs-code （「Accept this change」「Reject this change」「Accept/Reject Change at Cursor」、
  提案を直すと Claude に直したことが伝わる）、changelog 2.1.275／2.1.331／2.1.337
- 元の機能：提案の差分で変更のまとまりごとに受け入れ・却下できる。右（提案）側を書き換えて保存すると、その本文で受け入れになる。
- Loomo でやると：Diff の「いま ↔ Claude の提案」の比較で、まとまりごとの「採る／捨てる」と右側の編集を許し、バーの
  「受け入れる」は**組み上がった本文**を `FILE_SAVED` で返す（プロトコルは最終本文を返す形なので口はある）。ターミナルの
  Yes/No では「全部か無しか」しか選べないので、部屋が出す価値がはっきりある。
- いまの Loomo：部分的にある——バーで全体の受け入れ／却下のみ。受け入れは届いた本文をそのまま返す
  （`src/Loomo.App.Logic/ViewModels/Shell/ClaudeProposalViewModel.cs:48` の `head.Contents`）。比較の右側は読むだけ。
- 作業の置き場：Loomo（Diff の比較を片側編集可にする・まとまりの操作）。Editor 側は差分のまとまり単位の操作口が
  無ければ足す（NuGet 公開が要る）。
- 規模：M（比較の片側を編集可にし、まとまりの採否から本文を組み立てる）
- 関連：§38.3、§24.113（左右並びの差分）

### 3. フォルダーツリーの右クリック「Claude Code へ渡す」（元：VS Code 拡張 2.1.327・2026-11-17、Source Control 版 2.1.331）
- 出典：changelog 2.1.327「Claude Code: Add to Chat in the Explorer menu」／2.1.331「Add to Chat in the Source Control right-click menu」
- 元の機能：エクスプローラーのファイル・フォルダーを右クリックで @参照として入力欄へ。
- Loomo でやると：フォルダーツリーの右クリックに「Claude Code へ渡す」を足し、§24.112 の `ClaudeHandoff` に乗せる
  （ファイルもフォルダーも @参照、送信はしない）。Git・Diff・問題・テストにはもうあり、ツリーだけ抜けている。
- いまの Loomo：部分的にある——ツリーからはドラッグ＆ドロップでだけ渡せる（`ShellWindow.PaneNavigation.cs:108`）。
  右クリックの組み立て（`src/Loomo.App/Views/Files/FolderTreeView.ContextMenu.cs:338` → `FileContextMenuPresenter`）に
  Claude の項目は無い。Git 側の実装は `GitPanelViewModel.cs:947`。
- 作業の置き場：Loomo のみ
- 規模：S
- 関連：§24.112、§24.3.1

### 4. 開いているセッションを「再開」したら、そのタブへ行く（元：VS Code 拡張「This session is still open somewhere else」・2.1.307 で残ったプロセスにも拡大・2026-10-21）
- 出典：https://code.claude.com/docs/en/vs-code 、changelog 2.1.307
- 元の機能：別の場所で開いている会話を開こうとすると、二重に開かず知らせ、「ここで開く」を選ばせる。
- Loomo でやると：「Claude Code のセッションを再開…」で選んだ ID が、いま開いているターミナルのタブ（§38.4 の
  `SessionStart` でタブとセッションを結んでいる）で動いていれば、新しいタブを開かずそのタブを前に出す。一覧の行にも
  「開いている」の印。同じ会話を 2 つの claude が書く事故（記録の取り合い）を防ぎ、戻る道が 1 本になる。
- いまの Loomo：未実装（`src/Loomo.App.Logic/Services/ClaudeCode/ClaudeHooksFeature.cs:174` が必ず `NewTab()`）
- 作業の置き場：Loomo のみ
- 規模：S
- 関連：§38.4、§38.8

### 5. 競合で止まっているとき「Claude Code に頼む」（元：VS Code 拡張「Resolve Merge Conflicts」2.1.331・2026-11-23）
- 出典：https://code.claude.com/docs/en/vs-code 、changelog 2.1.331
- 元の機能：マージの競合から、競合の解消の頼みごとを入力欄へ入れる。
- Loomo でやると：§24.115 の「止まっている操作」の帯（続行／スキップ／中止）に、競合しているファイルを @参照で並べ
  「競合を解いて」を書き足せる形で入れる項目を足す（§24.114 と同じく送信はしない）。
- いまの Loomo：部分的にある——変更の一覧からファイルごとに「Claude Code へ渡す」はできる（`GitPanelViewModel.cs:947`）が、
  止まっている操作から競合をまとめて渡す入口は無い。
- 作業の置き場：Loomo のみ
- 規模：S
- 関連：§24.115、§24.112、§24.114

### 6. 計画（plan）を文書で開き、行に書き込んで返す（元：VS Code 拡張の Plan モード・`/plan open` 2.1.280・2026-09-22、計画のタブを開き直す 2.1.336・2026-12-03）
- 出典：https://code.claude.com/docs/en/vs-code （Plan：計画を Markdown の文書で開き、始める前に行ごとにコメントを付けられる）、changelog 2.1.280／2.1.335／2.1.336
- 元の機能：Claude が計画を出して承認を待つと、計画が文書として開き、人は行にコメントを付けてから承認・差し戻しする。
- Loomo でやると：計画の承認待ち（OSC 7501 の blocked・`Notification`）のとき、計画ファイルをエディタ（Markdown の
  プレビュー）で出し、選んだ行に書いた注文を §24.114 の「Claude Code に頼む」と同じ形でその会話の入力欄へ戻す。
  ターミナルでは長い計画を読み返しにくいので、素材の流れが良くなる。
- いまの Loomo：未実装（計画・plan モードを扱うコードは無い）
- 作業の置き場：Loomo のみ
- 規模：M（計画ファイルの見つけ方・承認待ちとの結び付け・行の注文を返す形）
- 注意：このPCには `~/.claude/plans` が無く、plan モードを使っていないかもしれない。使うかどうかを先に確かめる。
- 関連：§38.4、§24.114、§24.61

## 検討したが見送り

| 機能 | 製品・版 | 見送り理由 |
|---|---|---|
| 頼みごとまで巻き戻す（Rewind code to here／Fork） | VS Code 拡張・`/rewind` 2.1.191 ほか | CLI の `/rewind` がもう出している。部屋で出しても見せ方が変わるだけ |
| サブエージェントの木（agent map・`/tasks`） | VS Code 拡張 2.1.269／2.1.277 | CLI の `/tasks`・agent view が出す。袖は 1 タブ 1 状態で足りる（§38.8） |
| セッションのグループ・保管・状態の絞り込み・未読にする | VS Code 拡張 2.1.229／2.1.259／2.1.265 | Loomo ではセッション＝ターミナルのタブ。別の「完了」状態を足すとタブと二重管理になる（§38.8 で決めた） |
| プロンプトキャッシュの残り時間（時計） | VS Code 拡張（docs のみ） | リリース日を確かめられなかった。記録の `cache_creation.ephemeral_1h／5m` と最後の応答の時刻から手元で出せるので、日付が分かれば推せる（見出しの `⧉` の隣・離れて戻ったときに効く） |
| 除外したファイル（gitignore・files.exclude）は選択の本文を送らずパスだけ | VS Code 拡張（docs のみ・Attach Open File は 2.1.271） | リリース日を確かめられなかった。Loomo は選択をそのまま送る（`ClaudeIdeIntegration.cs:135`）ので、`.env` 等の扱いは別に検討の値打ちあり |
| ブックマーク・返答の引用・横の質問（`/btw`）・送る前の列の編集 | VS Code 拡張 2.1.286／2.1.334 | 会話欄の中の機能。ターミナルの CLI が自分で持つ |
| フック・権限・メモリ・プラグインの管理画面 | VS Code 拡張 2.1.269 ほか | CLI の `/hooks` `/permissions` `/memory` `/plugins` が出す。ハーネスペインの手入れ機能は撤去済み（§37） |
| Remote Control・クラウドのセッション・`SendUserFile` の行 | VS Code 拡張 2.1.203／2.1.295 | クラウド必須 |
| 音声入力・LaTeX／Mermaid の描画・ノートブックのセル | VS Code 拡張 2.1.301／2.1.331 ほか | 部屋に効かない／ノートブックは非目標 |
| 未信頼フォルダーの確認・モデル／Effort の切替 | VS Code 拡張 2.1.323／2.1.284 | CLI 側が持つ |

## 既にあった（誤認防止）

| 機能 | 製品 | Loomo の該当（§・コード） |
|---|---|---|
| Alt+K で見ている場所を @参照 | VS Code 拡張 | §24.3.1・`ClaudeInputSender.cs:34` |
| Fix with Claude Code（エラー・失敗したテスト） | VS Code 拡張 | §24.112・`DebugProblemsView.xaml:271`・`DebugTestsView.xaml:27` |
| `@terminal:name`（ターミナルの出力を渡す） | VS Code 拡張 | `TerminalSupportViewModel.cs:171`・`ClaudeInputSender.cs:66` |
| 変更・Diff のファイルを渡す | VS Code 拡張（Source Control） | §24.112・`GitPanelView.xaml:288`・`DiffSessionView.xaml:629` |
| 画像の貼り付け | VS Code 拡張 | 画面に印を付けて渡す（`ScreenMarkupWindow`） |
| 承認待ち・見ていない間に終わった印 | VS Code 拡張（タブの青／橙の点） | §24.1.1 袖のバッジ・§38.8 |
| 作業中／待ち／終わりの状態（OSC 7501） | Claude Code 2.1.295 | §24.61・`ProgramStatusPresentation.cs`（Terminal の `AnsiTerminalBuffer.cs:1957`） |
| 会話の変更の件数・Review Session Changes | VS Code 拡張 2.1.334 | §15.4 Claude の変更の札・§15.4.2 会話ごと |
| 使用量の画面 | VS Code 拡張 `/usage` | 見出しの Claude Code 使用量（`ClaudeUsageButton`） |
| コンテキスト量の表示 | VS Code 拡張 | §38.4 見出しの `⧉ 123k` |
| 閉じたセッションを開き直す（Ctrl+Shift+T） | VS Code 拡張 | §24.41 `terminal.reopenClosed`（常駐ホストが shell ごと残す） |
| 再読み込みのあと会話が続く | VS Code 拡張 2.1.274 | §34 常駐セッション |
| 診断をいつでも読む | VS Code 拡張 2.1.285・JetBrains | §38.2 `getDiagnostics`（問題一覧の全件） |
| 提案の差分を閉じても編集が宙に浮かない | VS Code 拡張 2.1.332 | §38.3 決めるのは上端のバー。差分を閉じても提案は残る |
| 選択を自動で渡す | VS Code・JetBrains | §38.2 `selection_changed` |
| 動いているセッションの一覧・再開 | VS Code 拡張の履歴 | §38.8・§38.4 |

## 調べた範囲

- Claude Code changelog（https://code.claude.com/docs/en/changelog）：2.1.160（2026-06-02）〜 2.1.337（2026-12-04）。
  2.1.252 以降は要約を読んだので、書きぶりは原文で確かめていない（版と日付は確かめた）。
- VS Code 拡張のドキュメント（https://code.claude.com/docs/en/vs-code）：本文の約 7 割は原文、残り（他社の提供元・サインイン・
  トラブルシューティング）は要約。
- JetBrains プラグインのドキュメント（https://code.claude.com/docs/en/jetbrains）：全文。期間内の JetBrains 固有の新機能は
  changelog に無かった（2.1.160 の導入案内の削除、2.1.200 の既定モード名、2.1.281 の確認だけ）。
- JetBrains Marketplace のプラグイン更新履歴は見ていない。
