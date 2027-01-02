# Comprehension Analyzer — C# の理解コスト検出器

コードを変更するときに必要になりそうな知識と、組み合わせて追う処理を探す独立した CLI。
結果の pt は未検証の重みで、作業時間や品質を表さない。まず増えた知識・関係と根拠行を確認する。

## 使い方

### Loomo と一緒にビルドする

通常のビルド、publish、安定版の作成で検出器も同梱する。

```powershell
dotnet build sk0ya.Loomo.sln
dotnet publish src/Loomo.App/Loomo.App.csproj -c Release -o artifacts/LoomoWithAnalyzer
pwsh tools/dev/Publish-LoomoStable.ps1
```

出力ルートからの相対位置はどれも `tools\Understandability\Understandability.exe`。安定版は切り替え後の
`%LOCALAPPDATA%\Loomo\stable\app` がルートになる。検出器を省くときは空の出力先を使い、
build・publish では `-p:IncludeComprehensionAnalyzer=false`、安定版作成では `-IncludeComprehensionAnalyzer:$false` を指定する。
過去の出力に追加する場合は、下の単体 publish の出力フォルダーを丸ごと配置する。
解析するのはソースと Git 履歴で、exe や DLL だけからは解析できない。

### Terminal ペインの Claude Code

同梱版の Loomo で Claude Code 連携を有効にし、コマンドパレットの「Claude Code のフックを設定」を一度実行する。
Terminal ペインで新しく `claude` を起動すると、SessionStart の文脈にその部屋の CLI の絶対パス、
Bash と PowerShell 用の実行例、JSON の読み方が入る。並行作業設定とは独立している。
案内は Claude が受け取る。利用者の画面には表示されず、解析も自動実行されない。
例えば「同梱の理解コスト検出器で今の差分を調べ、増えた知識と類似コードを根拠行付きで教えて」と依頼する。
案内が届かない場合はパレットの「Claude 接続の状態」でフックと窓口を確認する。

```powershell
.\src\Loomo.App\bin\Debug\tools\Understandability\Understandability.exe diff --limit 10
.\artifacts\LoomoWithAnalyzer\tools\Understandability\Understandability.exe analyze src/Loomo.Core/Loomo.Core.csproj --limit 5
```

### 検出器だけを配置する

AI からは実行ファイルを直接起動する。Windows と .NET 10 が必要。プロジェクト解析には SDK と復元済みの依存関係、Git 差分には Git が必要。リポジトリ直下で次のように配置できる。

```powershell
dotnet publish tools/Understandability -c Release -o artifacts/ComprehensionAnalyzer
$cli = '.\artifacts\ComprehensionAnalyzer\Understandability.exe'
& $cli diff --limit 10
& $cli diff 'fa02575f^' fa02575f > review.json
& $cli analyze src/Loomo.Core/Loomo.Core.csproj > core.json
& $cli analyze sk0ya.Loomo.sln --entry TryGetHeaderSilentAsync --limit 10
& $cli rules
& $cli compare before.json after.json --limit 10
& $cli evaluate core.json observed.json
```

実行ファイルを移動する場合は公開先のフォルダーごとコピーする。PowerShell はコマンド例のシェルで、各機能は exe だけで呼び出せる。

### AI からの呼び出し

- 標準出力は既定で UTF-8 の JSON １件。終了コード 0 は成功、2 は入力・解析失敗。2 の場合は Errors を読み、部分的な結果を基準にしない。使い方は `--help --json`。従来の `--json` と analyze を省いた入力も利用できる。analyze と diff では `--text` も指定できる。
- 最初は `diff --limit 10` で Summary、Methods、Similarity を調べる。PointsDelta は推定点の符号付き差分で、追加・削除では null。正の差分を先に表示する。レビュー時は Changes と Relations の根拠を確認する。Summary.Moved は増減との重複を含む。
- `--limit N` は項目ごとの表示上限で、解析範囲は変わらない。analyze では推定点の大きいメソッドを優先し、--entry 指定時は入口から到達したものに絞る。diff と compare では変更の要約を返す。compare と evaluate に渡すファイルは --limit なしの analyze で保存する。
- `compare` は同じ定義・同じ範囲で取得した２つの解析 JSON を比べる。定義の不一致はエラー。Comparison はルールごとの件数、Summary と Methods はメソッド単位の変化。比較中に作業ツリーは読み込まない。
- `rules` は知識と関係の定義を返す。analyze、diff、rules に `--rules 定義.json` を指定すると別の重みや業務定義を使える。

- `diff` は HEAD と作業ツリーを比較する。ステージ済み、未ステージ、無視されていない未追跡を含む。引数１個なら指定した基準と作業ツリー、２個なら両端のコミットを比較する。
- `.sln`、`.slnx`、`.csproj` は MSBuildWorkspace でプロジェクト参照・暗黙の using・ビルド構成を読み込む。csproj では指定したプロジェクトだけを報告する。通常メソッドが対象で、コンストラクター・アクセサー・ローカル関数・ラムダ内部・トップレベル文は独立集計しない。
- `.cs` またはフォルダーも指定できる。ファイル・フォルダー・Git 差分の解析は実行環境の標準ライブラリと対象ソースだけを使う。Git では変更ファイル外の型やプロジェクト設定に依存する判定が抜け得る。構文エラーは終了コード 2、候補がある場合を含め正常終了は 0。意味解析で解決できなかった呼び出しは UnresolvedCalls に数える。コンパイルの成否は別途ビルドで確認する。
- `--entry` はメソッド名か JSON の Key を指定する。一意に解決できたソース内の呼び出しを再帰的にたどる。Feature.Members は入口を含む。動的ディスパッチ、イベント経由、実行時に選ばれる実装は推定しない。別プロジェクトの同名型が重なる場合は一意性に注意する。
- `--json` は標準出力を機械処理用にする。行と列は１始まり。クラスと機能の点数は対象内の知識 ID と関係 ID をそれぞれ一度だけ加算する。メソッドの点数を足した値とは異なる。

## 結果を読む

`Methods[].Diagnosis` に Points、CategoryPoints、RelationPoints と根拠を出す。
Knowledge には検出した ID、最初の行、構文・シンボルまたは前提の出所を出す。
Catalog の Requires が前提関係、Calls が呼び出し先と行、Relations が実際の組み合わせの証拠になる。
同じ関係が複数箇所にある場合は根拠を残し、関係の重みは一度だけ加える。

| 関係 | 必要な根拠 |
|---|---|
| async-permit | try 直前で SemaphoreSlim.WaitAsync を await し、同じ変数を finally の直下で Release する。タイムアウトで bool を返す待機と、try 内で変数を再代入する場合は除外する |
| linq-lambda | Enumerable / Queryable の演算子に、ラムダか匿名メソッドを引数として直接渡す |
| async-dispose | リソースのスコープと非同期解放が await using で結び付いている |

セマフォの許可数や全経路の正しさは保証しない。別名参照、ヘルパー経由の解放、他スレッドからの書き換えは追わない。
規模・分岐・引数の曖昧さは Findings の UC001（30 文以上）、UC002（if、case、switch 式の腕、三項演算子の計 8 以上）、UC003（無名の真偽値リテラル）で別途確認する。これらは pt に加えない。

## ルールを調整する

[knowledge.json](knowledge.json) をコピーし、`--rules 自分の定義.json` で渡す。ID、表示名、分類、非負整数の重み、前提 ID、Roslyn の SyntaxKind 名、または完全修飾シンボル名を指定する。例えば業務定義を確認してから次を knowledge 配列に加える。

```json
{"id":"domain.active","label":"有効状態の定義","category":"業務","weight":2,"symbols":["Example.Item.IsActive"]}
```

定義は前提の循環・未定義 ID を検査する。API の検出は型名または型名とメンバー名を使い、オーバーロードをまとめる。組み合わせの判定自体は Knowledge.cs に実装し、JSON では構成 ID・重み・説明を調整する。業務規則や設計意図の自動推測はしない。

## 差分と類似コード

Git の Methods は Before / After と Changes を持ち、Increased が既存メソッドの推定点増加数。追加・削除を別に表示する。同じ宣言を照合した後で、本文のトークン列が両側で一意に一致するものを移動・改名候補とする。編集と移動が重なった場合や署名変更は追加・削除に分かれ得る。

Similarity は追加・本文変更があったメソッドを起点に、基準コミットの C# を検索する。変更・削除された旧メソッドは除外する。基準側の位置はそのコミットの行番号。
引数・ローカル変数の名前を出現順に揃え、連続５トークンの有無を特徴量とする。共通数を和集合の大きさで割った Jaccard 係数が 0.62 以上の候補を各３件まで返す。本文 16 トークン未満は除外する。100% でも動作の同一性を保証しない。演算子、境界値、利用先の違いを確認する。検索は実行ごとに行い、外部モデルや埋め込み API は使わない。

## 実測と照合する

同程度の変更課題について、正しい計画が立つまでの秒数、正誤を記録する。課題ごとに JSON の File と Key をそのまま使い、習熟度・人と AI・時間制限の異なる群は別ファイルに分ける。

```json
[{"File":"Abstractions\\ITerminalService.cs","Key":"sk0ya.Loomo.Core.Abstractions.ITerminalService.SetWorkingDirectory(string)","Seconds":42,"Correct":true}]
```

`Understandability.exe evaluate core.json observed.json` で正答率、点数別の件数、正答した課題の所要時間と点数のスピアマン順位相関を出す。正答３件未満または順位の分散がゼロなら相関は null。失敗を除いた相関だけでは評価できないので正答率も見る。重みの調整に使わなかった別の課題でも再現するかを確かめる。

## 再現用の検証

dotnet build tools/Understandability で Debug ビルド後にリポジトリ直下で実行する。GitReview のみ実コミット fa02575f の履歴が必要。

```powershell
pwsh tools/Understandability/Test-Detector.ps1
pwsh tools/Understandability/Test-Metrics.ps1
pwsh tools/Understandability/Test-Comprehension.ps1
pwsh tools/Understandability/Test-GitReview.ps1
```

Test-Comprehension は一時リポジトリでコピー、変数名変更、比較演算子の変更、別処理、過去の版との照合を検証し、知識間の関係・再帰・重み変更・合成データによる集計も確認する。
