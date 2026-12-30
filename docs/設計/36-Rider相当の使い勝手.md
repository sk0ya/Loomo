# §36 Rider相当の使い勝手（2026-10-11）

> 状態: 実装済み（Editor 側は sk0ya.Editor.Controls 1.0.100 として公開し、Loomo のピンも更新済み）
> 関連: §31（体感品質）、§33（C#編集）、§19.9（VS Codeとの機能差の台帳）
>
> **2026-12-12：** C# の IDE の撤去（§33 冒頭）で、Live／Postfix Template・NuGet の管理画面・C# のコード整理（§36.5）は外した。
> 言語共通のキー（定義・参照・名前の変更など）・Roslyn 設定（外の Roslyn Language Server へ返す値）・逆コンパイルタブ・ローカル履歴・Emmet は残る。

## §36.1 目的と範囲

§33 で C# の機能数は Rider にかなり近づいた。残る差は**機能の有無ではなく入口**——Rider の手癖のまま
触ったときに「キーが効かない」「Ctrl+クリックで飛ばない」「パッケージを足す画面が無い」「壊したファイルを
時点で戻せない」で止まる箇所である。2026-10-11 にコードと実サーバーで棚卸しした結果を、ここで一度に埋める。
マイナーな機能（データベース、HTTP クライアント、設定同期など）は対象外。

## §36.2 棚卸しの結果（実測）

| # | 差 | 実測・根拠 |
|---|---|---|
| 1 | Vim を切ると、エディタが Ctrl+Z/Y/C/X/V しか効かない素のテキストボックスになる | `VimEngineRuntime` の plain モードは「Any other Ctrl combo is inert」。Ctrl+A／Ctrl+←→／Ctrl+Home/End／Ctrl+Backspace／Ctrl+D／Ctrl+/／Alt+Shift+↑↓ が無反応 |
| 2 | 定義・参照・名前変更の Rider キー（F12／Ctrl+B／Alt+F7／Shift+F6…）が **C# だけ** | `CSharpEditorCommandCatalog` に Rider 既定キーがあるが、`CanExecuteKeyboardCommand` が `.cs` 以外を素通しする。TS／Python 等では `gd`／`gr` と右クリックしか無い |
| 3 | Ctrl+クリックがシンボルの定義へ飛ばない | `EditorCanvas.OnMouseLeftButtonDown` の Ctrl 分岐は URL・パス・documentLink だけ |
| 4 | Roslyn の設定を一切渡していない | `LspProcess.CreateServerRequestResult` が `workspace/configuration` に全項目 null。実サーバーは 158 項目を問い合わせてくる（`csharp\|inlay_hints.…`、`csharp\|completion.dotnet_show_completion_items_from_unimported_namespaces`、`navigation.dotnet_navigate_to_decompiled_sources` 等）。値を返すと、型のインレイヒント・未 using 型の補完（2 回目の要求で `StringBuilder (System.Text)` が出る）が効くことを実サーバーで確認 |
| 5 | BCL／NuGet の定義へ飛んだ先が、編集できる素のタブになる | Roslyn は `%TEMP%\MetadataAsSource\…\Console.cs` の file URI を返す（実測）。開けるが、逆コンパイル結果を書き換え・保存できてしまい、出所も分からない |
| 6 | NuGet パッケージの管理画面が無い | 検索・追加・更新・削除・統合の UI が皆無（コード上ゼロ件） |
| 7 | ローカル履歴が無い | 軌跡（§27）は「どこへ行ったか」で、ファイルの中身の時系列ではない |
| 8 | Live Template／Postfix Template が無い | §33.17 の計画のみ。Editor のスニペットは拡張子別の素朴な展開だけ |

## §36.3 実施計画

### Phase 1 — Editor（`C:\Projects\Editor`）

1. **plain モードの IDE 標準キー**：Ctrl+A、Ctrl+←→（Shift で選択）、Ctrl+Home/End、Ctrl+Backspace/Delete
   （単語削除）、Ctrl+D（行／選択の複製）、Ctrl+/（行コメント切替）、Alt+Shift+↑↓（行の移動）、
   Ctrl+Shift+Z（やり直し）、選択なし Ctrl+X（行の切り取り）、Shift+Enter／Ctrl+Alt+Enter（下／上へ新しい行）、
   Home（行頭の非空白とのトグル）、PageUp/PageDown。Vim 有効時の挙動は一切変えない。
2. **Ctrl+クリックで定義へ**：リンクが無い位置ならキャレットを移して定義へ移動する。
3. **`workspace/configuration` をホストが答えられるようにする**：`LspClient.ConfigurationProvider`
   （section→値）と、設定変更を知らせる `NotifyConfigurationChanged()`（`workspace/didChangeConfiguration`）。
   capability `workspace.configuration` を宣言する。
4. **補完へのホスト追加候補**：`HostSupplementalCompletionProvider`。LSP の結果があっても**常に**合流する
   （既存の `HostCompletionProvider` は「LSP が 0 件のとき」の代替で、意味が違う）。あわせて、補完要求後に
   打ち足した文字を TextEdit の置換範囲へ含める（VS Code と同じ。範囲がキャレット手前で止まっていると、
   打ち足した分が残って二重になる）。

### Phase 2 — Loomo

5. **Roslyn 設定**（`RoslynClientConfiguration`）：インレイヒント（引数名・var の型・ラムダ引数型）を
   `EditorSettings.ShowInlayHints` に連動、未 using 型の補完、逆コンパイル／SourceLink での定義移動を ON。
   設定変更時は `didChangeConfiguration` で即時反映する。
6. **言語共通のナビゲーションキー**：定義／Peek／実装／型定義／宣言／参照／名前変更／整形／Quick Fix を、
   C# 以外でも LSP が付いたエディタにフォーカスがあれば実行する。ただし Ctrl+B（宣言）は Vim 有効時の
   非 C# ファイルでは Vim のページ送りへ素通しする（C# は従来どおり）。
7. **メタデータ（逆コンパイル）タブ**：`MetadataAsSource` 配下のファイルは読み取り専用で開き、状態行で出所を示す。
8. **Live Template／Postfix**（`Loomo.CSharp/Editor/CSharpTemplateCompletion`）：
   - Live：`prop` `propg` `ctor` `cw` `foreach` `for` `forr` `if` `else` `while` `do` `try` `tryf` `using`
     `lock` `switch` `class` `interface` `record` `enum` `svm` `sim` `test`。`ctor` はキャレットを囲む型名を使う。
   - Postfix：`.if` `.not` `.null` `.notnull` `.foreach` `.for` `.forr` `.var` `.return` `.await` `.throw`
     `.par` `.while` `.using` `.cw` `.nameof`。式の範囲は Roslyn 構文木で決める（`.xxx` を外した本文を
     パースし、ドットの直前で終わる最大の式）。
   - どちらも「文を書ける位置」だけで出す（式の途中・文字列・コメント内では出さない）。
9. **ローカル履歴**（`LocalHistoryStore`）：`%APPDATA%/Loomo/history/` にファイルごと gzip で保存。
   記録点は「エディタで開いた時点」「保存」「履歴から戻す直前」。同一内容は積まない。14 日・1 ファイル
   200 版で刈る。書き込みは `DeferredWriteQueue`（UI スレッドで行わない、§31.15）。
   入口はコマンド「ローカル履歴を表示」（差分ペインで版↔現在）と「ローカル履歴から戻す」（1 回の Undo で
   戻る編集として適用）、「最近の変更（ローカル履歴）」（ファイル横断・削除済みファイルの復元）。
10. **NuGet パッケージ管理**（`NuGetPackageService` ＋ `NuGetPackagesWindow`）：導入済み一覧は
    `dotnet list package --format json`（中央管理 CPM も SDK が解決する）、検索とバージョン一覧は
    構成済みの v3 フィード（`dotnet nuget list source`）。追加／更新／削除は `dotnet add|remove package`、
    プロジェクト間でバージョンが違うものは「統合」で揃える。入口はソリューションパネルの右クリックと
    コマンドパレット。`packages.config` の旧形式は対象外と明示する。

### Phase 3 — 検証

- 各ロジック（plain キー、Roslyn 設定値、テンプレート、ローカル履歴の刈り込み・重複排除、NuGet の JSON 解析）
  は単体テスト。Roslyn 設定は実サーバーへの問い合わせ（`workspace/configuration` の section 名）で確認済み。
- Editor の変更は `UseLocalEditor=true` で Loomo から通しで確認する。公開パッケージ化は別途の明示指示で行う。

## §36.4 実装記録（2026-10-11）

### Editor（`C:\Projects\Editor`）

- **plain モードの IDE キー**は `VimEngineRuntime.PlainIdeKeys.cs`（`TryProcessPlainIdeKey`）。Vim 有効時の経路からは
  呼ばれない。本文を変える操作はどれも単独の Undo（`BeginPlainCommand`）——連続入力の塊へ混ぜると、Ctrl+D を
  戻したつもりが直前の入力まで消える。単語の切れ目（`PlainWordNavigation`）は「語・記号・空白」の 3 種。
  コントロール側は Vim 無効時だけ Enter／Backspace／Delete に修飾キーを渡し（`PlainModifiers`）、Ctrl+/ は
  配列に依らず「その配列で '/' を打つキー」で判定する。Alt+Enter（Quick Fix）は Ctrl を伴うときは取らない
  （Ctrl+Alt+Enter＝上に行を作る）。
- **Ctrl+クリック**：`EditorCanvas.SymbolCtrlClicked`。リンク（URL・パス・documentLink）が優先、識別子の上だけ定義へ。
- **`workspace/configuration`**：`ILspClient.ConfigurationProvider`（既定実装は null＝従来どおり）と
  `NotifyConfigurationChanged`。`LspClient.AnswerConfiguration` は item と同数・同順の配列を返し、provider の例外は null。
  capability `workspace.configuration` を宣言（宣言しないと Roslyn は引きに来ない）。
- **補完への追加候補**：`VimEditorControlOptions.HostSupplementalCompletionProvider`。LSP と並行に作り
  （`CompletionMerge.Start`）、ラベル＋種類が同じものだけ重複とみなす（キーワード `foreach` と雛形 `foreach` は両方出す）。
  受け入れ時、置換範囲の終わりがキャレット手前ならキャレットまで伸ばす（`CompletionMerge.ExtendToCaret`）。
  既存の Ctrl+A の回帰テスト（「plain の Ctrl+A は何もしない」）は、「Visual に入らない」という本来の意図を残して
  「全選択になる」へ更新した。
- テスト：`PlainIdeKeyTests`（21）、`CompletionMergeTests`（6）。Editor.Core 1621・Editor.Controls 324 全件合格。

### Loomo

- **Roslyn 設定**：`Loomo.CSharp/LanguageServer/RoslynClientConfiguration`。section の言語接頭辞とグループを外した
  オプション名で引く。インレイヒントは常に有効で返し、表示の ON/OFF は従来どおり設定の「インレイヒント」が決める
  （Editor は LSP が 0 件のときだけホストの引数名ヒントへ落ちるので、二重にはならない）。列挙型のオプションへ
  `"true"` を返すと Roslyn が解析警告を出すので、知らない名前は null。`LspClientPool` の既定接続で全サーバーに付ける
  （Roslyn 以外が問う section はここに無いので従来どおり null）。
- **言語共通キー**：`CSharpEditorCommandDispatchPolicy.IsLanguageNeutral`。Id は互換のため `editor.csharp.*` のまま。
  非 C# ではエディタにフォーカスがあるときだけ実行し、Vim 有効時の Ctrl+B（宣言）は Vim へ譲る。パレットにも出す。
- **逆コンパイルタブ**：`MetadataSourceFiles`。`AfterEditorFileLoaded` で読み取り専用にし、同じエディタへ普通の
  ファイルを読み直したら戻す（他の理由で読み取り専用にしている相手には触らない）。
- **Live／Postfix**：`Loomo.CSharp/Editor/CSharpTemplateCompletion`。Postfix の式は、`.xxx` を外した本文の構文木で
  ドットの直前に終わるノードを上へ辿った最も外側の式。`)` の親は引数リストなので式でないノードも通り抜け、
  代入とラムダは越えない（`n = xs.Length.par` は右辺だけ）。
- **ローカル履歴**：`Services/History/LocalHistoryStore`（＋`LocalHistoryPresentation`）、`ShellWindow.LocalHistory`。
  コマンド `localHistory.show` / `.restore` / `.recent` / `.restoreDeleted`（既定キーなし・パレットから）。
  戻すときは戻す前の本文を `BeforeRestore` として残してから、文書全体を 1 つの編集で置き換える（Undo 1 回で戻る・保存はしない）。
- **NuGet**：`Loomo.CSharp/Packages/NuGetPackageService`、`NuGetPackagesViewModel`、`NuGetPackagesWindow`。
  入口はソリューションパネルの右クリック「NuGet パッケージを管理…」とコマンド `nuget.manage`。`dotnet` は
  `MSBUILDDISABLENODEREUSE=1` で起動し、出力は `ChildProcessIo` の専用スレッドで読む（常駐ノードがパイプを握って
  固まる・プール枯渇の既知の罠）。複数プロジェクトへの操作は Directory.Packages.props／obj を共有するので直列。
- テスト：`RiderUsabilityTests`（36）。

## §36.5 追補：コード整理の対象とプロファイル・テストのデバッグをキーから（2026-10-11）

§36 の後に残った差のうち、毎日の編集ループで先に引っかかる 2 つを埋めた（§33.17 の実施順序 2 を兼ねる）。

- **コード整理のプロファイル**（`CSharpCleanupProfile`）：`Full`（using 整理＋整形＋レイアウト）と `Reformat`（整形と
  行末空白・改行・末尾改行だけ、using には触らない）。コマンドは「コードスタイルを一括適用」（Full）、
  「整形とレイアウトだけ適用」（`editor.csharp.cleanupReformat`）、「変更行だけコードスタイルを適用（Git）」
  （`editor.csharp.cleanupChangedLines`）。右クリックの「まとめて整える」とパレットに出る。
- **対象の絞り込み**（`CSharpCleanupScope`）：選択があれば選択した行だけ、「変更行だけ」は HEAD との差分で追加・変更された
  行だけ。整理そのものは**常にファイル全体**で行い（Roslyn の整形も using 整理もファイル単位でしか正しく判定できない）、
  元の本文との行差分のうち元の行が対象に入るかたまりだけを採る。削除と追加が同数のかたまりは行ごとに判定する
  （まとめると選択外の行まで書き換わる）。触らなかった行の改行コードは元のまま。
  HEAD の本文は `GitHeadText`（`git -C <ファイルのフォルダー> show HEAD:./<名前>`）で**ファイルを含むリポジトリへ直接**訊く
  ——`GitService` の対象リポジトリに依らないので、マルチルートの追加フォルダーでも正しい相手と比べる。
  未追跡・Git 管理外はファイル全体（Rider と同じ）。
- **保存時**：設定に「整形とレイアウトだけ」（`CleanCSharpOnSaveReformatOnly`）と「変更した行だけ（Git）」
  （`CleanCSharpOnSaveChangedLinesOnly`）を足した（どちらも既定 OFF＝従来どおりファイル全体のフル整理）。
- **プロジェクト／ソリューション一括**（`CSharpBulkCleanup`）：Solution Explorer の右クリックと、エディタの「C#」サブメニューの
  Fix All の隣。対象は Fix All と同じ `CSharpFixAllPlanner`（選択中 TFM の Compile 項目）、開いているタブは未保存の本文が正本。
  全ファイルを 1 つの WorkspaceEdit にまとめて既存のトランザクションへ渡す（全件検証→適用・失敗で巻き戻し・Undo 1 回）。
  プレビュー画面は無いので、書き換えるファイル数・行数を確認ダイアログで先に見せる。**意味解析は使わない**——ファイルごとに
  Compilation を作るとソリューション全体では時間に収まらないので、未使用 using の一括削除は Fix All（IDE0005）に任せる。
- **テストのデバッグをキーから**：`editor.test.debugAtCaret`「カーソル行のテストをデバッグ」（既定キーなし・パレット）。
  `ITestExplorer.DebugTestAsync` がテストペインの 🐞 と同じコマンドを通す（dotnet＝testhost を待たせて attach、
  vitest / jest＝js-debug で起動）。テストのデバッグ自体は既にあり、無かったのはキーボードの入口だけ。
- テスト：`CSharpCleanupScopeTests`（12。`GitHeadText` は一時リポジトリで実 git を叩く）。UI からの実機操作は未実施。

## §36.6 非目標

- Rider の全キーマップの再現（Ctrl+E 等、Vim・部屋の操作と衝突するものは採らない。§31.18 の判断を踏襲）。
- 認証付き NuGet フィードの資格情報管理、`packages.config` 形式の管理。
- ローカル履歴のディレクトリ単位の差分表示、ラベル付け（「Put Label」）。

## §36.7 追補：Emmet（2026-10-18）

VS Code・Zed が内蔵している HTML の略記展開（`ul>li.item$*3` → 入れ子のタグ）と、Zed の「選択を略記で囲む」。

- **コマンドとして出す。補完の一覧には載せない**。エディタは一覧が出ている間の打鍵を「絞り込み直し」にし、
  記号（`*` `>` `.`）では引き直さない。一覧に略記の展開を載せると、`ul>li` の時点の候補が `ul>li.item` まで
  打った後も残り、確定すると打ちかけの形に化ける。展開は人が「ここで」と決める操作にする。
- **入口**: パレット「Emmet: 略記を展開」「Emmet: 選択を略記で囲む…」（`editor.emmet.expand` / `editor.emmet.wrap`）と、
  右クリックの1項目（選択があれば「囲む」、無ければキャレットの手前に略記があるときだけ「『ul>li』を展開」）。
  既定キーは与えない——VS Code にも無く、Tab は snippet・Vim と取り合う。キーは設定で割り当てられる。
- **対象**: HTML 系（`.html` `.htm` `.xhtml` `.vue` `.svelte` `.cshtml` `.razor` `.php` `.astro`）と `.jsx`／`.tsx`
  （`class`→`className`・`for`→`htmlFor`・空要素は `<br />`）。それ以外のファイルでは理由を出して何もしない。
- **持っている文法**: `>` `+` `^`・`*N`・`$`（`$$` 桁埋め・`@-` 逆順・`@N` 開始番号）・`#id` `.class` `[属性]` `{本文}`・
  `( )`・親で決まる暗黙のタグ（`ul>.x` は `li`、`table>.r>.c` は `tr`/`td`、インラインの親の中は `span`）・
  よく使う既定属性（`a`→`href`、`img`→`src`/`alt`、`input:checkbox` 等）・`!` の HTML5 雛形。CSS の略記は持たない。
- **素の語は展開しない**（`hello` は文章と区別がつかない）。演算子・記号を含むか、既知のタグ名・コロン付きの名前だけ。
- **囲む**: 選択は一番内側の最後の要素の中身になる。その要素が数の無い `*`（`ul>li*`）なら選択の行ごとに繰り返す。
  行選択の末尾の改行は残す。
- 置き換えは `TryApplyLspTextEdits` の1回（取り消し1回で戻る）。キャレットは最初の空の属性値か空の中身へ。
  字下げは行の字下げ＋文書で最初に見つかった字下げ1段（無ければ 2 桁）。
- 実装: `Loomo.Services/Editor/Emmet.cs`（切り出し・構文解析・出力。純粋）、`Views/Shell/Editor/ShellWindow.Emmet.cs`。
  テスト: `EmmetTests`。

## §36.8 追補：ローカル履歴に名前を付けた版（2026-10-31）

**動機**: Trilium v0.103.0（2026-05-13）の「手で作った版に説明を付ける」と、Rider／IntelliJ の Local History の Put Label。
`docs/reports/feature-scout-2026-10-31.md` の推す 5。ローカル履歴は開いた時点・保存・戻す前の自動の版だけで、14 日・1 ファイル 200 版で一律に消えた——
「大きく書き換える前」の起点を、人が自分で印して残す手が無かった。

- パレット「この時点に名前を付けて残す…」（`localHistory.label`、既定キーなし）。名前を聞き、**いまのエディタの本文**（未保存でも）を
  `LocalHistoryKind.Labeled` の版として残す。直前の版と同じ中身でも積む（名前を付けることが目的）。
- 名前は 1 行・80 文字まで（改行は空白に）。版のファイル（`…_Labeled.gz`）と同じ名前の `.label` に書く——版のファイル名は時刻と種類で読む形のままにする。
- 名前付きの版は**期限でも版数でも刈らず、版数にも数えない**。一覧（「ローカル履歴を表示」「戻す」「最近の変更」）では種類の代わりに「「名前」」で出る。
- 実装: `LocalHistoryStore.RecordLabeled`・`NormalizeLabel`・`LocalHistoryEntry.Label`、`ShellWindow.LabelLocalHistoryVersion`。
  テスト: `RiderUsabilityTests.LocalHistory_LabeledVersionsSurvivePruning_AndKeepTheirName`。

## §36.9 追補：エディタとして読み書きしやすく——見出し行・パンくず・ヤンクの光り・引数のテキストオブジェクト・Alt+J（2026-12-26）

**動機**: 「エディタとして使いやすければいい（Rider レベル）」。IDE の機能数ではなく、毎回の読み書きで手が止まる所を
Rider＋IdeaVim と突き合わせて埋めた。Vim の中核（テキストオブジェクト・surround・`gc`・折りたたみ・マクロ）と LSP の操作は揃っていたので、
差は「読んでいる場所が分かるか」「何をコピーしたか見えるか」「引数を 1 つ書き換えられるか」だった。

- **見出し行（sticky lines）**：スクロールしても、画面の一番上の行を含む宣言（クラス・メソッド・ローカル関数）の宣言行を上に残す（最大 3 行、
  Rider の Sticky Lines・VS Code の Sticky Scroll と同じ）。行番号と色付きの本文ごと重ね、文字の色をごく薄く敷いて本文と分ける。押すとその宣言へ。
  - どの行を出すかは Editor の `StickyScopeBuilder`（純ロジック）。シンボルはパンくずと同じ（言語サーバーの documentSymbol、無ければ字面からの推定）。
    見出しを 1 行足すごとに「その直下の行」を含むかで次を決める——閉じ括弧の行で見出しが残らない。上限を超えたら内側を残す（いま居るメソッド名がいちばん要る）。
    名前空間・パッケージ・モジュール・ファイルは出さない（ほぼファイル全体を覆い、いつも 1 行を使う）。
  - 決まりは**画面の一番上の行**の宣言であって、キャレットの居る宣言ではない（Rider・VS Code と同じ）。キャレットの行は隠さない（見出しを減らす）。画面の半分は超えない。
  - 差分の左右並びでは出さない（`set nostickylines`。パンくずと同じく、設定の再適用でも戻さない）。
- **パンくず**：Editor にあり既定で出ていたが、Loomo から切る手段が無かった。設定に入切を置いた（既定は従来どおり入）。文字をエディタの書体・大きさに合わせ
  （ステータスバーと同じ「エディタの文字 14px を 12px」とする比）、行の高さもそれに合わせて先に取る。ツールチップは外した（種類の内部名 `Method` を出していた）。
- **ヤンクの光り**：`yy`・`yiw`・Visual の `y` などでヤンクした範囲を、選択の色で 0.2 秒だけ光らせる（Neovim の highlight_on_yank）。エンジンが
  `YankedEvent`（範囲・行単位か）を出し、キャンバスが本文の下に敷く。打鍵は止めない。編集が入ったら消す。
- **引数のテキストオブジェクト** `ia`／`aa`（IdeaVim の argtextobj）：囲む最も内側の `(…)`・`[…]` を、入れ子の括弧と文字列の中を除いたカンマで区切る。
  `aa` はカンマと次の引数までの空白も（最後の引数なら前のカンマから）。複数行の引数リストも。
- **次の一致にカーソルを足す**を Normal の Ctrl+D から **Alt+J**（Rider／IntelliJ の「次の一致を選択に足す」と同じ）へ。Ctrl+D は Vim の
  半画面下スクロールに戻した（Ctrl+U の半画面上は効いていたので上下がそろっていなかった）。
  - 先に IdeaVim の Alt+N にしたが、この PC では別のアプリがグローバルなホットキーとして取っていて（`RegisterHotKey` が 1409）Loomo に届かなかった。
  - Alt+J も、この PC ではキーの付け替えの道具が Alt+H/J/K/L を ←↓↑→ に変えていて、エディタには Alt+↓ が届く（PreviewKeyDown の記録で確認）。
    ユーザーの判断で Alt+J のまま（付け替えの道具の側で外す前提）。この PC でそのまま届くのは Alt+D・Alt+M・Ctrl+Alt+J・Alt+Shift+J だった。
- **設定**：「エディタ」の表示の並び（インデントガイドの下）に 3 つ（見出し行・パンくず・ヤンクの光り、どれも既定で入）。パレットにも入切
  （`editor.view.stickyLines` / `editor.view.breadcrumb` / `editor.view.yankHighlight`）。Vim のオプションは `stickylines`・`breadcrumb`・`yankhighlight`（`yh`）。
- 選択を構文単位で広げる（Alt+Shift+→／←）は既にあった（`editor.selection.expand`）。
- **ついでに直した（実機の確認で見つかった）**：
  - 起動直後、何も無い所に焦点の印（赤い枠）と板の縁（灰色の枠）が浮いていた。焦点の Diff ペインが袖に縮小で出ていて、本体は見えない置き場
    （`StageSourceArea`、不透明度 0）に居たが、印も縁も窓の AdornerLayer に載るので置き場の不透明度が効かなかった。祖先に不透明度 0 の要素が
    あれば出さない（`RoomBoard.IsInInvisibleHost`）。焦点の印は、外すとき載せた層から外す（ペインが付け替わったあとに引き直すと元の層に残る）。
  - エディタのガターと本文の境目の線が `#444444` の直書きで、整数の座標に 1px で引いて 2 画素ににじんでいた。テーマのインデントガイドの色で、画素の中心に引く。

実装: Editor `StickyScopeBuilder`・`EditorCanvas.StickyLines.cs`・`EditorCanvas.YankFlash.cs`・`TextObjectEngine.GetArgumentRange`・`YankedEvent`、
Loomo `ShellAppearanceCoordinator`（オプションの受け渡し）・`EditorCommandCatalog`。
テスト: Editor `StickyScopeBuilderTests`・`StickyLinesAndYankFlashTests`・`YankHighlightEventTests`・`ArgumentTextObjectTests`、
Loomo `SettingsStoreTests.Sticky_lines_breadcrumb_and_yank_highlight_round_trip_and_default_to_on`。描画ハーネスのシーン `editor-reading-aids`。

## §36.10 追補：括弧の色分けと画面内ジャンプ（2026-12-26）

§36.9 の棚卸しの残り 2 つ。

- **括弧の色分け**（Editor `BracketColorScanner`・`rainbowbrackets`、既定で入）：`( ) [ ] { }` を入れ子の深さで 3 色（VS Code の Bracket Pair
  Colorization・Rider の Rainbow Brackets）。種類を問わず 1 本の積み重ねで数え、閉じ括弧は対応する開き括弧と同じ色。文字列とコメントの中は
  数えない（括弧のガイド線と同じ判定）。対応の取れない閉じ括弧は塗らない。構文の色付けが無いファイル（素のテキスト）では塗らない。
  - 色は Loomo のテーマごとに、そのテーマの黄・キーワード・関数の色（関数の色を持たないテーマはアクセント）。`EditorThemePresets.Build`。
    最初、関数の色が無いテーマで null を色に読んで起動時に落ちた（開発版で気付いた）。
  - 本文の絵は行ごとに作り置きしている。上の行に `(` を足すと、文字の変わらない下の行の色が変わるので、その行の「桁:深さ」を作り置きの鍵に
    値で持たせる（参照で比べると打鍵ごとに見えている全行を描き直す）。全体の走査は本文の行配列が変わったときだけ（40 万文字を超えたら塗らない）。
  - 設定の「エディタ」に「括弧を入れ子の深さで色分けする」、パレットに入切（`editor.view.rainbowBrackets`）。
- **画面内ジャンプ**（Editor `JumpLabels`・`VimEditorControl.JumpLabels.cs`）：PeasyMotion（Visual Studio）・AceJump（Rider）・EasyMotion と同じ。
  - **入口は .vimrc のまま**：ユーザーの `~/.vimrc` は VsVim と共用で、`s`／`f`／`<Space>f` が `:vsc ツール.InvokePeasyMotion`／`…TextSelect`／
    `…LineJumpToWordBegining` になっている。Loomo は `:vsc` を知らなかったので、Loomo の中では `s` と `f` がエラーになるだけだった。
    .vimrc を書き換えると Visual Studio 側が壊れるので、Editor がこの 3 つの名前（`Tools.` でも）を自分のコマンドとして受ける。
    ほかの `:vsc`（ReSharper の抽出・定義へ移動など）は従来どおり知らないコマンド。Loomo 自身の名前は `:JumpWord`・`:JumpSelect`・`:JumpLine`。
  - 札：見えている語の頭（英数字・かな漢字の並びの頭）。記号の並びまで数えると、`/// <summary>` のような行が札で埋まって読めなかった（実機で確認）
    ので外し、記号だけの行は最初の文字。キャレットに近い先から `asdghklqwertyuiopzxcvbnmfj` の順、26 を超えたら全部 2 文字（1 文字目で絞る）。
    同じ行で前の札と重なる先は落とす。見出し行の下に隠れた行・横にはみ出した桁には付けない。札はキャレットと同じ色で文字の上に重ねる。
  - 打鍵：札の間は PreviewKeyDown で使い切る（Vim にも IME にも渡さない）。押し下げで文字の分からない打鍵（Unicode で注入された文字など）は
    文字入力の側で選ぶ——実機の検証の道具がそれで、最初は札を取り消して `a` が Vim の追記に流れた。Esc・札に無い文字・スクロール・焦点が外れたら取り消す。
  - 飛ぶときはジャンプの記録と `'` の印に残す（`VimEngine.JumpTo`、`''`・Ctrl+O で戻れる）。`f`（TextSelect）は元の位置から選んだ先まで Visual で選択。

テスト: Editor `JumpLabelsTests`・`JumpLabelsControlTests`・`BracketColorScannerTests`・`RainbowBracketsRenderTests`、Loomo `SettingsStoreTests`（入切の保存）。
確かめたこと：開発版で C# のファイルを開き、`s`→札→`a`（`a` で始まる札だけ残る）→`d` で飛ぶ、`f`→`aq` で選択、`s`→Esc で取り消し、括弧の色。
描画ハーネス `editor-reading-aids` の手順 `jump-labels` で 3 テーマ × 2 つの文字サイズ。

## §36.11 追補：クリップボードの履歴と滑らかなスクロール（2026-12-26）

§36.9 の棚卸しの最後の 2 つ。

- **クリップボードの履歴から貼り付ける**（`editor.pasteFromHistory`、Ctrl+Shift+V。Rider の Paste from History）：
  - 溜めるのは Windows のクリップボードに入った文字すべて（`ClipboardHistoryFeature` が WM_CLIPBOARDUPDATE を聞く）。エディタのヤンク
    （.vimrc の `clipboard=unnamed`）も、ターミナル・ブラウザ・ほかのアプリでのコピーも入る。同じ中身は 1 つにまとめて先頭へ、最大 50 件、
    100 万文字を超えるものは溜めない（`ClipboardHistory`）。**メモリの中だけ**——パスワードなどをディスクへ書き残さないよう保存しない。
    ほかのアプリがクリップボードを開いている最中は読めないので、裏のスレッドで約 3 秒まで試す（`ClipboardTextCapture`。WPF の `Clipboard` は呼んだスレッドで約 1 秒待つので使わない・2026-12-30）。
  - 一覧は新しい窓を作らずコマンドパレット（§31.18 と同じ）。1 行目の要約と行数、右の欄に全文（40 行まで）、1 件目に「いまのクリップボード」。
  - Enter で前のエディタへ Vim の `p` と同じに貼る（Editor `VimEditorControl.PutText`：改行で終わる中身は行単位で下の行に・Insert ではキャレットの位置に・
    取り消し 1 回）。貼ったあとは焦点をエディタへ戻す——実機で、貼ったあとの `u` がエディタに届かなかった（パレットが閉じたあと焦点が戻らない）。
  - キーはエディタに焦点があるときだけ（`KeyboardCommandGate`）。ターミナルの Ctrl+Shift+V（貼り付け）はそのまま通す。Vim の Ctrl+V（矩形選択）も残る。
- **滑らかなスクロール**（Editor `EditorCanvas.SmoothScroll.cs`・`scrollanimation`、Loomo の設定は既定で入）：3 行以上動くスクロール（ホイール・
  Ctrl+D／U・Ctrl+F／B・`zz`・定義へ移動など、`ScrollTo` とキャレットを見える位置へ寄せる処理から来るもの）を 0.12 秒で描く。
  - スクロールの位置は行き先としてすぐ変え、ヒットテスト・キャレットの判定・見出し行・画面内ジャンプの札はそれで決める。**描くときだけ**
    動かした位置に差し替える（本文の行は作り直さず、置き場所が動くだけ）。打鍵の道（j／k の 1〜2 行・入力）は何も増えない。
  - 途中で次のスクロールが来たら今の位置から向かい直す。スクロールバーのつまみのドラッグなど、ほかの道で位置が変わったら打ち切る。
  - 名前は `scrollanimation`：Vim の `smoothscroll`（折り返し行を画面の行単位で送る）とは別物。
  - 設定の「エディタ」に「スクロールを滑らかにする」、パレットに入切（`editor.view.smoothScrolling`）。

テスト: Editor `SmoothScrollTests`・`PutTextTests`、Loomo `ClipboardHistoryTests`・`KeyboardCommandGateTests`・`SettingsStoreTests`。
確かめたこと：開発版で、ほかのアプリでコピーした 2 件が Ctrl+Shift+V の一覧に新しい順で出る（右の欄に全文）、2 件目を選ぶとキャレットの後ろに、
改行で終わる 1 件目は下の行に入る、貼ったあとクリックせずに `u` 1 回で戻る。Ctrl+D で途中の位置が描かれ、行き先に着く。
