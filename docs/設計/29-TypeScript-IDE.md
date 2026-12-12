# §29 TypeScript IDE（TS IDE ペイン・撤去済み）

> **2026-12-12 撤去済み**（§28 冒頭）。以下は当時の記録。

> 作成: 2026-07-23。ワークスペースに TypeScript / Node.js プロジェクトがあるときだけ現れる、
> dotnet 用 IDE ペイン（§28）と対をなす独立ペイン。デバッガは **vscode-js-debug**（DAP）。

## 29.1 目的と位置づけ

- §28 の IDE ペイン（netcoredbg / dotnet）はそのまま残し、**別ペイン `PaneKind.TsIde`** として追加する
  （`PaneKind` は数値永続のため**末尾追加**）。ゲートは `TsDebugTargetResolver.HasTypeScriptProject`
  （tsconfig.json / package.json を深さ 3・node_modules 等スキップで探す。§28 の `HasCSharpProject` と同じ流儀）。
- 両ペインは共存できる（C# と TS の混在リポジトリでは両トグルが出る）。エディタ連携（ガター・DataTip・実行行・
  右クリック実行系メニュー・問題ジャンプ）は**拡張子ルーティング**（`Views/Shell/Debugging/ShellWindow.Debug.cs` の `ManagerForPath`：
  `.ts/.mts/.cts/.tsx/.js/.jsx/.mjs/.cjs` → TS IDE、それ以外 → dotnet IDE）。同一ファイルが両方に属することはないので
  ブレークポイントストアは混線しない。「全エディタ」操作（実行行クリア・DataTip 有効化）は発生源マネージャの
  管轄拡張子のエディタに限定し、両デバッガ同時実行でも潰し合わない。

## 29.2 リファクタ（挙動不変・§28 との共通化）

| 抽出元 | 抽出先 | 内容 |
|---|---|---|
| `DapProtocolClient` | `DapConnection`（Services\Debug） | Content-Length フレーミング/seq 突合/イベント/reverse request を **Stream ベース**に。stdio（netcoredbg）は薄ラッパで従来 API 不変。`ReverseRequestHandler` 未設定なら従来どおり無条件 success 応答 |
| `DebugViewModel` | `DebugManagerViewModelBase` | セッション管理（Sessions/ActiveSession 切替配線）・出力フォールバック・エディタ連携イベント・Problems/Breakpoints・IDebugSession 実装。公開プロパティ名は不変（XAML 無改修） |
| `DebugProfilesViewModel` | （パラメータ化） | 起動 VM 結合を `ILaunchConfigurationOwner`（7 プロパティ）へ、プロジェクト探索を ctor デリゲートへ |
| `ProblemsViewModel` | （引数追加） | `SetFromBuildOutput(output, baseDir)`：tsc の cwd 相対パスを絶対化（dotnet 経路は null で不変） |

`NetcoredbgDebugService` は**無改修**（configurationDone 順序保証・dll ロック teardown が壊れやすいため）。
JSON パースは新 `DapModelParser`（純関数）に置き、JS 側だけが使う。

## 29.3 js-debug 連携（`Loomo.Services/Debug/Js/`）

vscode-js-debug は npm 未公開。GitHub Releases の `js-debug-dap-v*.tar.gz` を
`%APPDATA%/Loomo/debug-adapters/js-debug/` へ展開して使う（`JsDebugAdapterLocator`）。
導入判定は **PATH 上の node ＋ dapDebugServer.js の存在**の 2 段。インストールコマンド
（GitHub API で latest → Invoke-WebRequest → tar -xzf）は LSP と同じく**見えるターミナル**で実行する。
未導入バーは node 不在（手動導入案内）と js-debug 不在（ワンクリック）で文言を分ける。

### 接続モデル（netcoredbg との最大の違い）

1. `JsDebugServerProcess`：`node dapDebugServer.js 0 127.0.0.1` を起動（**ポート 0 で OS 割り当て**、
   stdout の listening 行から実ポートをパース。競合レースなし）。1 セッション 1 プロセス。
2. 親接続（TCP）：initialize → launch/attach（`type:"pwa-node"`）。launch は **await しない**
   （応答は configurationDone の後。§28 と同じ流儀）。
3. js-debug が reverse request **`startDebugging`**（`__pendingTargetId` 入り configuration）を送ってくる**たびに**
   **同一ポートへ追加の TCP 接続**（子セッション、`ChildSession` のリスト）→ initialize → configuration を
   そのまま launch/attach → その子の initialized で記憶済み BP＋例外フィルタ＋configurationDone。
   **子は複数**（npm 経由の起動は npm-cli 用＋実体 node 用で必ず 2 回来る。cluster / child_process でも増える。
   1 本しか実体化しないと実体プロセスがデバッガ待ちで永久に走らない——npm run が「失敗」して見えた実障害）。
4. **停止・スレッド・変数・BP の実体は子セッション側**。対象向けリクエストは「最後に stopped を上げた子」→
   最新の生きている子 → 親の順（`ActiveConn`）。setBreakpoints は親＋全子へ。出力は全接続から。
   終了確定は「親の terminated / 切断」または「**全子**の終了」（1 子の終了では終わらない。
   startDebugging 受理時に同期でリスト登録して終了判定とのレースを防ぐ）。
5. 終了：親へ disconnect（terminateDebuggee=launch のみ true）→ 全接続とサーバプロセスを破棄。
   **js-debug は terminated 後の disconnect に応答しない**ので 2 秒タイムアウトで破棄続行（実測）。

**出力の衛生（コンソールノイズ対策）**：
- `resolveSourceMapLocations:["<cwd>/**","!**/node_modules/**"]` を launch 引数に付ける（VS Code 既定と同値）。
  無いと js-debug がワークスペース外（グローバル npm の内部モジュール等）のソースマップまで解決を試み、
  `.map` 未同梱の "Could not read source map …" 警告がコンソールへ流れる。
- **ANSI エスケープ除去**：`output` イベントのテキストは表示前に CSI/OSC を除去（WPF は ANSI 非解釈で
  `[32m` 等のゴミが残るため）。vite 等の色付き出力を素のテキストにする。
- **スクリプト名なしの一時 node（"[pid]" 形式のみ）は attach しない**：`startDebugging` を `success:false` で断り、
  子セッション自体を作らない（`IsNamelessInlineChild`）。rollup が Windows で `process.report` を `node -p` の
  別プロセスで取る（`rollup/dist/native.js`）ため、その子に attach すると巨大な JSON レポート＋"undefined" が
  流れる。プロセス自体はデバッグしないだけで走り続ける。フロント分類ルーティング（29.3）でフロントは Chrome へ
  回るため、この経路自体が通常発火しなくなった＝主に安全網。

制限（v1）：js-debug は modules リクエスト非対応（モジュールタブ無し）、gotoTargets 非対応
（次のステートメント設定無し）。複数子が同時に停止した場合の表示は「最後に停止した子」に寄る近似。
実機検証は `JsDebugServiceIntegrationTests`（launch→BP 停止→検査→評価→続行→出力→終了の全シーケンス＋
npm スクリプト launch の出力・自然終了。node/js-debug 未導入環境では検証せずパス）。

### 起動構成

- **日常導線は「実行」タブ（npm スクリプト一覧＋出力）**：検出した package.json の scripts を
  左側の縦タブとして名前＋実体コマンド＋**種別バッジ**を一覧表示し、選択した対象を右側の出力で確認する。
  実行は**行の ▶**（選択行とホバー行にだけ出し、同じ位置の種別バッジと入れ替える＝常時の予約幅を作らない）
  ／Enter／ダブルクリック／出力側の実行ボタンから。出力の見出しは**直近に実行した対象**
  （`LastRunLabel`）で、選択中スクリプトではない——実行後に一覧で別の行を選んでも出力の名乗りが嘘にならない。
  scripts が空のときは理由（package.json が無い／scripts が無い）を一覧の中央に出す。
  出力の自動追従は**末尾を見ている間だけ**（遡って読んでいる最中に末尾へ引き戻さない）。
  フロント開発サーバー／Node／テストは
  デバッグへ、ビルド／整形／判定不能なスクリプトはデバッガを付けず実行タブの出力へ集める。
  実行手段は**スクリプトの実体コマンドの分類**（`TsScriptClassifier`）で振り分ける：
  **フロント開発サーバー**（`vite`/`next dev`/`ng serve` 等）は**ブラウザ（Chrome）複合起動**へ、
  それ以外（Node ランタイム・テスト・ビルド）は **npm（pwa-node）**へ（`RunScriptCommand`）。
  パッケージコンボは package.json が複数のときだけ表示（構成タブと選択共有）。dotnet 風の 3 モード編集・
  プロファイル管理は「構成」タブ（末尾）に残す上級者向け。
- **なぜ振り分けるか**：フロント開発サーバーのアプリコードは**ブラウザ**で動くので、vite の Node プロセスに
  pwa-node を当ててもデバッグにならず（バンドラを覗くだけ）、rollup の `node -p` 子プロセス等のノイズだけ増える。
  ブラウザ側を実際にデバッグできるのは pwa-chrome。逆に Node ランタイム／テストは pwa-node が正しい。
  「ターミナルで十分なこと」をデバッガ経由で劣化させないための分類。
- **実行対象が未設定なら種別で既定を振り分け**：既定スクリプト（`dev` → `start` → 先頭）を選び、
  フロント開発サーバーなら Chrome モード（URL はフレームワーク既定ポート）、それ以外は npm モード
  （`ApplyDefaultTargetIfEmpty` / `PickDefaultScriptEntry`。ワークスペース切替・プロファイル切替でも再評価）。
- **フロント複合起動**（`PrepareFrontendServerAsync`）：Chrome ターゲットの「▶ 開始」は
  ①フロント開発サーバースクリプトを**可視ターミナルで起動**（長時間プロセスはデバッガ配下に入れない）→
  ②**ポート固定注入**（P2：空きポートを選び vite は `--port N --strictPort`、next/ng 等は `--port N` を
  `npm run <s> -- …` で注入。可視ターミナル出力は購読できないのでポートを決定論化して vite の自動ずらし
  5173→5174→… を封じる。フラグ方言の無いフレームワークは注入せず URL のポートを信じる P1 フォールバック）→
  ③そのポートが listen するまで TCP で待つ（`DevServerPortUtil`、既定30秒）→
  ④**可視ブラウザペイン（WebView2）をその URL へ出す**（`IBrowserService.ShowAndNavigateAsync`。ペインを
  可視化・フォーカスして実体化まで待つ＝CDP アタッチ対象のページを作る）→ ⑤**そのペインへ pwa-chrome を attach**。
  直近に立てた同一スクリプトのサーバーが生きていれば再利用（二重起動を避ける）。
- **なぜ外部 Chrome でなくペインか**：Loomo は「AI/デバッガは<b>見えているペイン</b>を操作する」思想
  （web_search も可視ブラウザペインを駆動）。`pwa-chrome` の `launch` は外部 Chrome を別窓で開くだけでペインと
  無関係——それでは「ブラウザペインがあるのに何も動かない」。そこで **WebView2 を CDP でデバッグ**する：
  - WebView2 生成引数に `--remote-debugging-port=<N>`（`WebViewDebugPort`。共有 UserDataFolder の全 WebView2 は
    同一引数が必須なので `CreateWebViewCreationProperties` で一括付与＝共有ブラウザプロセス＝1 CDP エンドポイント、
    127.0.0.1 のみ）。**同一引数の縛りはプロセスもまたぐ**ので、2つ目の Loomo は空きポートを選び直さず
    先行インスタンスの番号を控え（`debug-port`）から引き継ぐ——選び直すと `ERROR_INVALID_STATE (0x8007139F)` で
    ブラウザペインと EditorSupport が丸ごと死ぬ（§21.5.3）。
  - launch 引数を `pwa-chrome / request:"attach" / port:N / urlFilter:<devUrl>*`（`DebugLaunchConfig.BrowserDebugPort`
    が渡されたとき。dev アプリのページだけに絞り、他タブ・エディタ支援 WebView を拾わない）。
  - ペインを出せない環境（ヘッドレス等）は `BrowserDebugPort=null` で**外部 Chrome launch へフォールバック**。
  - ⚠**実機検証前提**：WebView2 の CDP × js-debug アタッチは環境差が出うる。うまく当たらなくてもペインには
    アプリが表示される（視聴は成立）ので、最悪はデバッグアタッチのみ不成立という degrade。
- **3 モード**：プログラム（.ts/.js。TS 直接実行は Node 23.6+ の型ストリッピング依存）、**npm スクリプト**
  （`runtimeExecutable:"npm"`）、**ブラウザ**（`chrome:URL` → `type:"pwa-chrome"` launch、webRoot=パッケージ
  ディレクトリ）。プロファイル（`DebugLaunchProfile.TargetProgram`）には
  `TsLaunchTarget` の **`npm:スクリプト名` / `chrome:URL`** エンコードで格納（レコード形は dotnet と共用、
  保存先は別ファイル `%APPDATA%/Loomo/tsLaunchProfiles.json`）。
- `JustMyCode` → `skipFiles:["<node_internals>/**"]`。例外フィルタは js-debug の `all`/`uncaught`。
- アタッチは**ポート指定**（`node --inspect` 既定 9229。`DebugAttachConfig.Port` を追加）＋
  **node プロセス列挙**（`TsNodeProcessEnumerator`：WMI `Get-CimInstance Win32_Process` を非表示 pwsh で叩き、
  コマンドラインの `--inspect(-brk)?(=host:port)?` からポートを推定。一覧選択でポート欄へ反映）。
- `BuildFirst` は「開始前に tsc 型チェック」（エラーで起動中止。tsconfig 無しなら何もしない）。

## 29.4 VM / ビュー（`Loomo.App`）

- `TsDebugViewModel`（`DebugManagerViewModelBase` 派生）＝ファサード。`TsDebugLaunchViewModel`
  （2 モード・型チェック・ステップ系・`ILaunchConfigurationOwner`）、`TsDebugAttachViewModel`（ポート）、
  `DebugProfilesViewModel`（探索デリゲート＝`TsProjectDiscovery.Discover`）。`FindBuildTarget()` は
  tsconfig ディレクトリ。DI は `JsDebugSessionFactory` を**具象登録**（`IDebugSessionFactory` の既定は
  netcoredbg のまま）。`ShellViewModel.TsIde`。
- **問題タブ**：型チェック（ヘッダの「✔ 型チェック」/開始前チェック）が
  `Set-Location <tsconfigのdir>; npx tsc --noEmit --pretty false` を実行し `ReportBuildOutput(output, dir)` へ。
  §28 と同じ `ProblemsViewModel`/`DebugProblemsView` を第 2 インスタンスで使う（MSBuild 正規表現が tsc の
  `path(line,col): error TS1234: msg` にそのままマッチ）。
- `TsDebugView`：§28 `DebugView` のクローンで、トップレベルは「実行」（スクリプト一覧＋出力）・問題・デバッグ・テスト・構成に整理する。
  「デバッグ」はセッション中だけ表示し、その中へ変数・自動・コールスタック・スレッド・ブレークポイント・イミディエイトをまとめる。
  サブビュー
  （変数/問題/テスト/ブレークポイント/イミディエイト）は同型 VM のため**そのまま流用**。
  スクリプトタブ（インライン）：パッケージコンボ（複数時のみ）＋ `Launch.ScriptItems`（`TsScriptEntry`
  名前＋コマンド）の一覧、▶/ダブルクリックで `RunScriptCommand`。
  `TsDebugConfigView`：未導入バー・プロファイル管理・パッケージコンボ・3 モードラジオ・npm スクリプトコンボ・
  URL 欄・例外チェック・node プロセス一覧＋ポートアタッチ。
- **テストタブ（vitest / jest）**：`TsTestDiscovery` が `*.test.ts`/`*.spec.ts` 系から
  `describe`/`it`/`test` の第 1 引数を波かっこ深度近似で拾い（入れ子 describe は「a &gt; b &gt; タイトル」に連結、
  行番号付き＝ダブルクリックでジャンプ）、ランナーは §28.14 の `ITestRunner`（`VitestRunner` / `JestRunner`）が
  受け持つ：判定は `JsTestRunnerDetection`（依存 → `vitest.config.*`/`jest.config.*` → `"jest"` キー →
  scripts.test）、実行は `node_modules/.bin` の実体（無ければ `npx --no-install`）で
  `vitest run --reporter=json` / `jest --json`、**jest 互換 JSON を 1 本のパーサ**（`JestJsonResultParser`）で反映
  （実 vitest で形状検証済み）。グループ＝ファイル、全実行はパッケージごと、ファイル/1 件実行は
  `-t 葉タイトル`（正規表現エスケープ＋PowerShell シングルクォート。jest のファイルは `--runTestsByPath`）。VM は
  `ScriptTestsViewModel`＋`ScriptTestProfile.TypeScript`（dotnet 版と**同名メンバー**にして `DebugTestsView` を共有、
  コードビハインドの結合は `ITestExplorer` で吸収。pytest も同じ VM を別プロファイルで使う）。テストソース監視
  （`TestSourceWatcher` のパターン/無視ディレクトリをパラメータ化）で自動再収集。
- **自動変数（Autos）**：`AutosExtractor` に TS/JS キーワード集合を追加（`console` 等のノイズ除外・
  テンプレートリテラルの空白化）。停止フレームの拡張子で言語を自動選択。
- ペイン配管（新 PaneKind の接点）：`_paneElements`／`TsIdePane`（DebugPane クローン、ツールバーは
  ビルドの代わりに型チェック）／`PaneLabel`・`TrailLogic`「TS IDE」／`PaneIcon.TsIde`（六角形＋虫）＋
  `TsIdePaneToggle`／`StageOrder`／`FocusPane`／ステージ復元・`LoadEnabledSessions`・スナップショット復元の
  非適用時除去（`_tsIdePaneApplicable`、`StageModeCoordinator.TsIdePaneApplicable`）。

## 29.5 Phase 2 の実施状況（2026-07-23）

**実装済み**：vitest/jest テストタブ・ブラウザ（pwa-chrome）デバッグ・Node プロセス列挙アタッチ・
`AutosExtractor` の TS キーワード対応（いずれも 29.3〜29.4 に記載）。

**意図的に見送り**：
- **多重子セッション（cluster / child_process）**：2 個目以降の `startDebugging` は受理応答＋コンソール告知のみ。
  複数子接続のスレッド/停止イベントの統合は複雑さに見合わない（典型的な TS 開発では単一プロセス）。
  必要になったら「子ごとに別 `DebugSessionViewModel`」方向で設計し直す。
- **アタッチポートの永続化**：プロセス列挙（ポート自動検出）で手入力がほぼ不要になったため保留。

## 29.6 エディタのガターのテスト実行 ▶ ／結果（2026-08）

dotnet 側と**同じ動線**が `*.test.ts` / `*.spec.ts` にも出る（正本は §28.10）。TS 固有の点だけ：

- 位置は `TsTestDiscovery`（`TsDiscoveredTest.FilePath` / `Line1`）がそのまま宣言位置になる
  ——dotnet と違い探索の時点でファイルと行が判っているので、追加の走査は要らない。
- 単体実行は既存の `ScriptTestsViewModel.RunSingleTestCommand`（ファイル限定＋`-t 葉タイトル`）を
  そのまま使う。**「TS では 1 件だけ走らせられない」ということはない**ので、dotnet 先行にはしていない。
- 所要時間は jest 互換 JSON の `duration`（ミリ秒）。欠落・null・負値は「不明」として出さない。
- 管轄の振り分けはデバッグの `ManagerForPath` と同じ拡張子表（`.ts/.mts/.cts/.tsx/.js/.jsx/.mjs/.cjs`）。
