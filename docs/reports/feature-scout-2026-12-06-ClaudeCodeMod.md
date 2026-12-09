# Claude Code の mod から Loomo に取り込める候補（2026-12-06・焦点：Claude Code の中に組み込む拡張＝mod・期間：mod の登場 2.1.287〜2.1.337）

mod は Claude Code の**中で動く** JS/TS のフック（プラグインの `hooks/hooks.json` の `"modules"`）。設定のフック（Loomo がいま使う
`Notification`／`SessionStart`／`UserPromptSubmit`／`Stop`）と違い、Claude Code の画面（記録の行・入力欄の上の帯・ペイン・
トースト・スラッシュコマンド）に描けて、道具の呼び出しを書き換えられる。端末の `claude` では 2.1.287 から既定で有効で、この PC は
2.1.337。

## 前提（どの候補にも共通）

- **Loomo との通り道**：mod 自体は Node の API を持たないので、`$.http.fetch`（http/https、30 秒・4 MiB）か `$.process.open`
  （橋の exe を stdio で常駐させる、2.1.336）を使う。窓口は `$.fs.read` で `%LOCALAPPDATA%\Loomo\mcp-endpoint.json` を**毎回**
  読み直す（橋と同じ決まり。環境変数で渡さない）。Loomo からの知らせは `$.clock.every` で取りに行くか、30 秒の long-poll。
- **Loomo の外では何もしない**：mod はユーザー全体に入る。フックと同じく、窓口が無い・タブが Loomo のものでなければすぐ `next(e)`。
  タブの見分けは `SessionStart` で結んだ session_id か、橋と同じプロセスの親子。
- **入れるのは人**：Loomo は Claude の設定を書かない決まり。手元のマーケットプレイス（フォルダー）に mod を置き、パレットから
  `/plugin install` の手順を示すか、`--plugin-dir` を案内する。
- **組織の縛り**：ユーザーの mod はファイル・プロセス・ネットワークを本人として使える。組織の管理設定に `allowManagedModsOnly` が
  あると全部止まる（個人の Max ログインなら既定のガードは入らない）。
- 出典：https://code.claude.com/docs/en/mods 、…/plugins/mods/{api,events,interface,reference,create,admin}.md
  （型定義 `claude-code.d.ts` は読めていない。下で「要確認」としたものはそこで確かめる）

## 推す

### 1. 記録の編集の行に「差分」「開く」を付ける（元：mod の `ui.render`（`ToolUse`）と `ui.press`・2.1.287〜）
- 元の機能：Claude Code 自身の記録の行（`ToolUse`・`ToolResult` 等）を mod が描き直し、ボタンを足せる。
- Loomo でやると：Edit／Write の行に「差分」ボタン。押すとその編集を Loomo の Diff に出す（`show_diff` と同じ道、焦点は奪わない）。
  いまはパスの文字をクリックしてファイルを開くか、会話の変更の札から探すしかない。素材の流れ（記録→Diff）が 1 手になる。
- いまの Loomo：未実装（ターミナルのパスのリンクはあるが、編集単位の差分への入口は無い）
- 作業の置き場：Loomo のみ
- 規模：M
- 要確認：`ToolUse` の props にファイルパス・道具呼び出しの ID が入るか（文書に無い。型定義で確かめる）
- 関連：§15.4、§24.113

### 2. 人が未保存で編集中のファイルを、Claude が書く前に止める（元：mod の `tool.call`（Edit／Write の実行前に deny）・2.1.287〜）
- 元の機能：mod は道具の呼び出しを実行前に止め、理由を Claude に返せる（設定のフック `PreToolUse` でも同じことができる）。
- Loomo でやると：Claude の Edit／Write の宛先が、Loomo のエディタで未保存の編集を抱えているファイルなら、書かせずに
  「人が編集中（未保存）」と返す。Claude は待つか人に聞く。人の書きかけと Claude の書き込みがぶつかるのを、起きる前に防ぐ。
- いまの Loomo：事後だけ——外で書き換わったら競合のバーを出す（`ExternalFileChangesFeature.cs:63`）。書く前に止める仕組みは無い
  （届けているフックは `Notification`／`SessionStart`／`UserPromptSubmit`／`Stop` だけ：`ClaudeHookBridge.cs:133`）。
- 作業の置き場：Loomo のみ（橋の `hook` に `PreToolUse` を足すのが一番軽い。mod は要らない）
- 規模：S〜M
- 関連：§38.4、§45.3.1

### 3. Claude が裏で動かしているコマンドを「動いているもの」に出す（元：VS Code 拡張の agent map のバックグラウンドシェル・2.1.277・2026-09-18）
- 元の機能：Claude が `run_in_background` で起こしたシェル（開発サーバー・watch 等）を、状態と最新の出力つきで並べる。
- Loomo でやると：動いているもの面（§24.54）に「Claude（タブ名）が裏で動かしている：npm run dev」の行を出す。出力に
  localhost の URL があればブラウザペインで開ける。人の部屋から見えないプロセスが減る。
- いまの Loomo：未実装——Claude の行はタブ単位の状態だけ（`RunningEntries.cs:25`）
- 作業の置き場：Loomo のみ（記録の Bash の `run_in_background` か、mod の `tool.call`、claude の子プロセスから拾う）
- 規模：M
- 関連：§24.54、§38.8

## 検討したが見送り

| 機能 | mod の口 | 見送り理由 |
|---|---|---|
| 計画を Loomo のエディタに出す | `tool.call`（ExitPlanMode） | plan モードでも計画ファイルのパスが出て、ターミナルのリンクから開ける |
| 入力欄の上の帯に添える知らせを出す | `AbovePrompt` 帯 | 知らせの一覧・取り消しはパレットに既にある（`ClaudeStatusFeature.cs:46`）。置き場所を変えるだけ |
| `/loomo …` コマンドで部屋を動かす | `$.command.register` | パレット・MCP で既にできることの別の入口 |
| 変更の札・出自を道具の呼び出しから取る | `tool.call` | 記録の見張りで既に動いている（`ClaudeChangesFeature.cs:70`）。作り直しにすぎない |
| 書きかけを画面から読まずに扱う（§24.114 の置き換え） | `prompt.edit`・`$.prompt.suggest` | 入力欄の中身を読む口・送らずに入れる口が文書に無い（`prompt.edit` は制限表に名前だけ、`$.prompt.submit` は送ってしまう）。型定義で見つかれば一番効く候補になる |
| Loomo の道具を MCP の登録なしで出す | `$.tool.register` | 橋（§45.3）で動いている。窓口を 2 本にする値打ちが無い |
| 提案の差分を直してから受け入れる | `tool.call` で `next({...e, new_string})` | IDE の `openDiff` が最終本文を返す口をもう持っている（前の報告書の 2 番で足りる） |
| 部屋の色を Claude に合わせる | `$.theme.set` | 端末は対象外（Desktop・モバイルだけ） |
| 知らせ・トースト | `$.ui.notify`・`$.ui.toast` | `Notification` のフック＋袖のバッジで足りる（§24.1.1） |
| 状態（作業中・待ち） | `turn.start`／`turn.complete` | OSC 7501 で取れている（§24.61） |
| セッション間のメッセージ・モデル呼び出し | `$.session.send`・`$.model.complete` | 部屋に効かない |

## 既にあった（誤認防止）

| 機能 | Loomo の該当 |
|---|---|
| 頼みごとに部屋の情報を添える | `UserPromptSubmit` の `additionalContext`（`LoomoMcpFeature.cs:123`、§45.4） |
| ターンの始まり・終わり | `UserPromptSubmit`／`Stop` のフック（`ClaudeHookBridge.cs:133`）＋ OSC 7501 |
| 承認待ちの知らせ | `Notification` のフック（§38.4） |

## 調べた範囲

- mod の文書：overview・api・events・interface・reference・create・admin（interface の末尾約 9k 文字と llms.txt の後半は要約）。
- 型定義 `claude-code.d.ts`（GitHub）は取得を許されず読めていない。`prompt.edit` の中身と `ToolUse` の props はそこで確かめる。
- mod の文書は版番号だけで日付が無い。changelog の版と日付の対応は前の報告書（`feature-scout-2026-12-06-ClaudeCode拡張.md`）を参照。
