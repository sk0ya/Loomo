using System.Collections.Generic;
using System.Linq;
using sk0ya.Loomo.Core.Models;

namespace sk0ya.Loomo.Core.Settings;

/// <summary>Loomo 全体のユーザー設定。settings.json から読み書きする。</summary>
public sealed class LoomoSettings
{
    /// <summary>UIのカラーテーマ（配色）。既定はダーク。</summary>
    public AppTheme Theme { get; set; } = AppTheme.Dark;

    /// <summary>自分のテーマ（<c>%APPDATA%/Loomo/themes/&lt;id&gt;.json</c> の id）。null なら <see cref="Theme"/> を使う。
    /// ファイルが消えた・読めないときも <see cref="Theme"/> で開く（<see cref="Theme"/> は直前の同梱テーマのまま残す）。</summary>
    public string? UserTheme { get; set; }

    /// <summary>アクセントカラーの上書き（"#RRGGBB" 等）。null/空ならテーマ既定のアクセントを使う。</summary>
    public string? AccentColor { get; set; }

    /// <summary>「機能をペインに前面表示する」ときの配置の振る舞い（「ブラウザへ送る」
    /// 「差分を開く」等の共通経路）。既定は <see cref="PaneOpenBehavior.Main"/>（左上と入れ替え＝従来動作）。</summary>
    public PaneOpenBehavior PaneOpenBehavior { get; set; } = PaneOpenBehavior.Main;

    /// <summary>サブペインをメインのどちら側に置くか（横に並べる＝右／縦に並べる＝下）。
    /// <see cref="PaneOpenBehavior.Sub"/>・<see cref="PaneOpenBehavior.Loop"/> の配置先に効く。
    /// 既定は <see cref="PaneSubDirection.Horizontal"/>（右＝従来動作）。</summary>
    public PaneSubDirection PaneSubDirection { get; set; } = PaneSubDirection.Horizontal;

    /// <summary>ウィンドウ最下部の軌跡（操作ログ）バーを表示するか。既定は表示。OFF にすると記録が
    /// あってもバーごと隠す（記録自体は続くので、再表示すればそれまでの軌跡も見える）。バーの
    /// コンテキストメニュー「軌跡を非表示にする」や設定の「外観」トグルからここへ書き戻される。</summary>
    public bool TrailVisible { get; set; } = true;

    /// <summary>軌跡バーの上に展開ビュー（時刻の軸に移動・コマンド・しおりを並べる帯、§27.14）を開いているか。
    /// 既定は閉じる。バーの右クリック・パレット「軌跡の展開ビューを開く／閉じる」からここへ書き戻される。</summary>
    public bool TrailExpanded { get; set; }

    /// <summary>ブラウザペインのブックマークバー（アドレス欄の下の帯）を表示するか。既定は表示。
    /// バーの右クリック・ブックマーク一覧の切替ボタン・Ctrl+Shift+B からここへ書き戻され、次回起動でも保たれる。</summary>
    public bool BrowserBookmarkBarVisible { get; set; } = true;

    /// <summary>ブラウザペインの見ていないタブを、裏に回ってから何分で休ませるか（ページを閉じてメモリを空け、
    /// 次に開いたときに読み直す）。0 は休ませない。既定は 30 分。設定の「ブラウザ」から書き戻される。</summary>
    public int BrowserTabSleepMinutes { get; set; } = 30;

    /// <summary>ターミナルのシェルを常駐ホストに持たせ、Loomo を閉じても・落ちても生かしておくか（tmux 相当、§34）。
    /// 既定は ON。次に開いたときは同じ画面（スクロールバック・実行中のコマンド・vim など）へ繋ぎ直す。
    /// OFF にすると従来どおり Loomo の中で ConPTY を持ち、閉じればシェルも終わる（切替は新しいタブから効く）。</summary>
    public bool PersistentTerminalSessions { get; set; } = true;

    /// <summary>ターミナルで 10 秒以上かかったコマンドが、見ていない間（別のタブ・ペイン・アプリ）に終わったら
    /// 通知欄へ知らせ、Loomo が裏ならタスクバーを点滅させるか（§24.97）。既定は ON。</summary>
    public bool NotifyLongTerminalCommands { get; set; } = true;

    /// <summary>Claude Code の IDE 連携（§38）。Loomo が VS Code 拡張と同じ口を開き、Loomo のターミナルで起動した
    /// claude が自動で繋ぐ——エディタの選択・問題一覧の診断が Claude に届き、編集の提案を差分で受け入れられる。
    /// 既定は ON。切り替えは Loomo の再起動後に効く（開いているターミナルの環境変数は変えられないため）。</summary>
    public bool ClaudeCodeIdeIntegration { get; set; } = true;

    /// <summary>動きが悪い方へ変わったら、Claude に直させる（§45.6 P3）。ターンの終わりに動きを録り、悪くなっていれば
    /// Claude のターンを続けさせる（1 つの頼みごとで最大 2 回）。既定は切（止まる判断を Claude に渡すのは人間が決める）。</summary>
    public bool ClaudeContinueOnBrokenMotion { get; set; } = false;

    /// <summary>人がターミナルで回したコマンドと出力を、Claude が MCP の <c>terminal_output</c> で読めるようにする（§45.5 P2）。
    /// 既定は切（出力には秘密が流れやすい。伏せはするが、読ませるかは人間が決める）。</summary>
    public bool ClaudeReadsTerminalOutput { get; set; } = false;

    /// <summary>Git ペインの下段「コミット詳細」（選択コミットの <c>git show --stat</c>）を表示するか。
    /// 既定は表示。Git ペインのタイトル領域のトグルからここへ書き戻され、次回起動でも保たれる。</summary>
    public bool GitCommitDetailVisible { get; set; } = true;

    /// <summary>Diff ペインの変更ファイル一覧をフォルダーの階層で分けるか。既定は分ける。
    /// 一覧の「フォルダー別」トグルからここへ書き戻され、次回起動でも保たれる。</summary>
    public bool DiffGroupFilesByFolder { get; set; } = true;

    /// <summary>Git ペインの左列「ブランチ一覧」（タグ／リモート／サブモジュールを含む縦列）を表示するか。
    /// 既定は表示。コミット一覧の見出し「コミット」の左の開閉ボタンからここへ書き戻され、次回起動でも保たれる。</summary>
    public bool GitBranchColumnVisible { get; set; } = true;

    /// <summary>Git ペインの本体に出している面（"History"＝コミット履歴 / "Reflog"＝操作ログ）。
    /// ペインヘッダーの切替から書き戻され、次回起動でも同じ面で開く。文字列で持つのは、
    /// 列挙が増減しても古い settings.json が読めなくならないようにするため（読めない値は既定＝履歴に落とす）。</summary>
    public string GitSessionMode { get; set; } = "History";

    /// <summary>裏で <c>git fetch</c> するか（§24.92）。部屋を開いた・切り替えたときと、<see cref="GitAutoFetchIntervalMinutes"/> ごと。
    /// 上流とのずれ（§24.64）・分岐元との衝突の予告（§24.40）・上流が消えたブランチ（§24.69）を、最後に手で取得した時点のまま
    /// 止めないため。資格情報の窓は出さない（出せなければ黙って次の機会まで待つ）。既定は ON。</summary>
    public bool GitAutoFetch { get; set; } = true;

    /// <summary>普段使いの安定版のとき、版の元のリポジトリが <c>git pull</c>・<c>git merge</c> されたら裏で作り直し、
    /// 5 分操作が無いときに新しい版へ入れ替えるか（§46）。開発版（<c>bin\Debug</c>）では効かない。既定は ON。</summary>
    public bool SelfUpdateFromSource { get; set; } = true;

    /// <summary>裏での取得の間隔（分）。1 未満は 1 として扱う。設定画面には出さず settings.json で変える。</summary>
    public int GitAutoFetchIntervalMinutes { get; set; } = 10;

    /// <summary>Git ペインのコミット一覧の列の並びと表示／非表示。列見出しの右クリック・見出しのドラッグから書き戻される。</summary>
    public GitLogColumnSettings GitLogColumns { get; set; } = new();

    /// <summary>Git ペインの幅（左列・詳細列・グラフ・一覧の列）。境界をドラッグし終えたときに書き戻される。</summary>
    public GitPaneLayoutSettings GitLayout { get; set; } = new();

    /// <summary>ActivityBar（左端の縦帯）の項目配置。上段バーと中段バーのどちらに何を置くかを持つ。</summary>
    public ActivityBarSettings ActivityBar { get; set; } = new();

    /// <summary>サイドバーの TABS（タブ一覧）に出す種別。見出しクリックで開く設定ビューから書き戻される。</summary>
    public TabsPanelSettings TabsPanel { get; set; } = new();

    /// <summary>TODO 一覧の分類・タグ表示・除外条件。</summary>
    public TodoTreeSettings TodoTree { get; set; } = new();

    /// <summary>エクスプローラー（フォルダーツリー）の表示設定。関連ファイルのまとめ表示など。</summary>
    public ExplorerSettings Explorer { get; set; } = new();

    /// <summary>Azure DevOps 連携（ActivityBar の Work Items）。</summary>
    public AzureDevOpsSettings AzureDevOps { get; set; } = new();

    /// <summary>埋め込み Vim エディタの設定。</summary>
    public VimSettings Vim { get; set; } = new();

    /// <summary>埋め込みエディタの表示設定。</summary>
    public EditorSettings Editor { get; set; } = new();

    /// <summary>キーボードショートカットのユーザー上書き（既定と異なるものだけ保持）。</summary>
    public KeybindingSettings Keybindings { get; set; } = new();

    /// <summary>ブラウザペインのマウスジェスチャー（右ボタンを押したまま描く→コマンド、§24.105）。</summary>
    public MouseGestureSettings MouseGestures { get; set; } = new();

    /// <summary>設定から足したブラウザのスクリプトのコマンド（§24.106）。コマンドとしてジェスチャー・キー・パレットから呼べる。</summary>
    public List<BrowserScriptCommand> BrowserScripts { get; set; } = new();

    /// <summary>エディタ／Markdownプレビュー／ターミナルの配色・フォント設定。
    /// アプリUIの配色（<see cref="Theme"/>/<see cref="AccentColor"/>）とは独立に各コンポーネントへ適用する。</summary>
    public AppearanceSettings Appearance { get; set; } = new();

    /// <summary>言語サーバー（LSP）まわりの Loomo 側設定。拡張子→サーバーの対応そのものは
    /// <c>LspServerTable</c>（%APPDATA%/Loomo/lsp-servers.json）が持ち、ここには「促しバーを今後出さない
    /// 拡張子」など Loomo の UI 状態だけを置く。</summary>
    public LspSettings Lsp { get; set; } = new();
}

/// <summary>言語サーバー（LSP）に関する Loomo 側の UI 設定。拡張子→サーバーの対応・カスタムサーバーは
/// <c>LspServerTable</c> が別ファイルへ永続化するため、ここは持たない。ファイルを開いたときの
/// 「インストールを促すバー」を今後出さない拡張子の一覧だけを保持する。</summary>
public sealed class LspSettings
{
    /// <summary>促しバーで「今後表示しない」を選んだ拡張子（先頭ドット付き・小文字）。</summary>
    public List<string> DismissedPromptExtensions { get; set; } = new();

    /// <summary>エクスプローラでファイル／フォルダーを移動・改名したとき、言語サーバーが返す
    /// 参照の更新（import の書き換え等。<c>workspace/willRenameFiles</c>）をどう扱うか。
    /// VS Code の <c>updateImportsOnFileMove.enabled</c> 相当。既定は確認する。</summary>
    public FileMoveReferenceUpdate UpdateReferencesOnFileMove { get; set; } = FileMoveReferenceUpdate.Prompt;
}

/// <summary>ファイル移動時の参照更新の扱い（<see cref="LspSettings.UpdateReferencesOnFileMove"/>）。</summary>
public enum FileMoveReferenceUpdate
{
    /// <summary>更新が出るたびに「n ファイルの参照を更新します」と確認する。</summary>
    Prompt,
    /// <summary>確認せずに常に更新する。</summary>
    Always,
    /// <summary>更新しない（言語サーバーへ問い合わせもしない）。</summary>
    Never,
}

/// <summary>ActivityBar（左端の縦帯）の項目配置。Loomo の ActivityBar は上段（画面の上から）と
/// 中段（画面の中ほどから）の2本に分かれ、それぞれが自分のサイドバー区画を持つ。ここには
/// 項目 Id（"explorer" 等）の並びに加え、選択・開閉状態と区画の寸法を保存する。
/// 空なら既定配置（上段＝エクスプローラ他／中段＝タブ一覧）を使う。未知の Id は読み捨て、
/// どちらにも現れなかった項目は既定の配置先の末尾へ落とす（アプリ更新で項目が増えても消えない）。</summary>
public sealed class ActivityBarSettings
{
    /// <summary>各区画で最後に選んだ項目 Id と開閉状態。</summary>
    public string PrimarySelection { get; set; } = "explorer";
    public string SecondarySelection { get; set; } = "tabs";
    public bool PrimaryVisible { get; set; } = true;
    public bool SecondaryVisible { get; set; } = true;

    /// <summary>サイドバーの横幅と、上下表示時の下側区画の高さ（px）。</summary>
    public double SidebarWidth { get; set; } = 220;
    public double SecondaryHeight { get; set; } = 200;

    /// <summary>上段バーの項目 Id（上から順）。</summary>
    public List<string> Primary { get; set; } = new();

    /// <summary>中段バーの項目 Id（上から順）。</summary>
    public List<string> Secondary { get; set; } = new();
}

/// <summary>Azure DevOps 連携の設定。PAT は環境変数か資格情報マネージャー（ADO_PAT）が持つので、ここには秘密を持たない。</summary>
/// <para>項目は TaskAzure の設定と同じ（組織 URL・プロジェクト・PR 対象）。</para>
public sealed class AzureDevOpsSettings
{
    /// <summary>組織 URL（例 https://dev.azure.com/{組織}、https://{サーバー}/tfs/{コレクション}）。</summary>
    public string OrganizationUrl { get; set; } = "";

    /// <summary>Work Item を照会するプロジェクト。</summary>
    public string Project { get; set; } = "";

    /// <summary>自分の PR を照会するリポジトリ（プロジェクトとリポジトリの組）。</summary>
    public List<AzureDevOpsPrTargetSettings> PrTargets { get; set; } = new();
}

/// <summary>PR を照会する先（TaskAzure の PrTarget と同じ）。</summary>
public sealed class AzureDevOpsPrTargetSettings
{
    public string Project { get; set; } = "";
    public string Repository { get; set; } = "";
}

/// <summary>サイドバーの TABS（タブ一覧）に出す種別。タブそのものは種別ごとに混ぜずに並べてあるので、
/// 「いまはエディタのタブだけ見たい」を種別単位で選べる。隠しても閉じるわけではなく、一覧に出さないだけ
/// （ペインのタブ列にはそのまま残る）。既定は3種とも表示。</summary>
public sealed class TabsPanelSettings
{
    /// <summary>エディタのタブを一覧に出すか。</summary>
    public bool ShowEditor { get; set; } = true;

    /// <summary>ブラウザのタブを一覧に出すか。</summary>
    public bool ShowBrowser { get; set; } = true;

    /// <summary>ブラウザのタブをURLのホスト名ごとにまとめるか。既定は従来どおりまとめない。</summary>
    public bool GroupBrowserByDomain { get; set; }

    /// <summary>ターミナルのタブを一覧に出すか。</summary>
    public bool ShowTerminal { get; set; } = true;

    /// <summary>Viewer のタブを一覧に出すか（§44.2）。</summary>
    public bool ShowViewer { get; set; } = true;

    /// <summary>エディタ／ブラウザのタブが上限を超えたら、いちばん長く見ていないものを棚へ自動で下げるか（§24.29）。
    /// 閉じるのではなく棚に残すので、7 日のうちは元の場所（キャレット・スクロール・URL）へ戻せる。</summary>
    public bool AutoShelve { get; set; } = true;

    /// <summary>種類ごと（エディタ／ブラウザ）のタブの上限。ピン留めしたタブは数えない。</summary>
    public int AutoShelveLimit { get; set; } = 10;
}

/// <summary>Git ペインのコミット一覧の列。列は ID 文字列（"Commit" / "Date" / "Author" / "Id"）で持つ——
/// 列が増減しても古い settings.json が読めなくならないように、読めない ID は読む側で捨て、知らない列は既定位置へ足す。</summary>
public sealed class GitLogColumnSettings
{
    /// <summary>左からの並び（隠している列も含む＝表示に戻したとき元の位置へ戻る）。空なら既定の並び。</summary>
    public List<string> Order { get; set; } = new();

    /// <summary>隠している列。</summary>
    public List<string> Hidden { get; set; } = new();
}

/// <summary>Git ペインで人が決めた幅（px）。null／未登録は「既定（中身に合わせる）」。</summary>
public sealed class GitPaneLayoutSettings
{
    /// <summary>左列（ブランチ一覧）の幅。</summary>
    public double? BranchColumnWidth { get; set; }

    /// <summary>右列（選択コミットの詳細）が「グラフ＋詳細」の幅に占める割合（0〜1）。px ではなく割合で持つので、
    /// ペインを広げると一覧と詳細が同じ比率で広がる。</summary>
    public double? CommitDetailRatio { get; set; }

    /// <summary>操作ログ（reflog）の面の右列（選んだ記録の詳細）の幅。</summary>
    public double? ReflogDetailWidth { get; set; }

    /// <summary>コミットグラフの幅の上限。null は「全レーンが収まる幅」。</summary>
    public double? GraphWidth { get; set; }

    /// <summary>コミット一覧の列幅（列 ID → px）。手で広げ縮めした列だけ持つ。余りを吸う「コミット」列は持たない。</summary>
    public Dictionary<string, double> LogColumnWidths { get; set; } = new();
}

/// <summary>エクスプローラー（フォルダーツリー）の表示設定。</summary>
public sealed class ExplorerSettings
{
    /// <summary>関連ファイルを親ファイルの子として畳んで表示するか（VS Code の Explorer File Nesting 相当）。
    /// 既定 ON。<c>Foo.xaml.cs</c> を <c>Foo.xaml</c> の下へ、<c>package-lock.json</c> を <c>package.json</c> の下へ、など。</summary>
    public bool FileNestingEnabled { get; set; } = true;

    /// <summary>まとめ方のルール（親のパターン → 子のパターンのカンマ区切り）。並び順が優先順位。
    /// 書き方は <see cref="Files.FileNesting"/> を参照。既定は <see cref="Files.FileNesting.DefaultPatterns"/>。</summary>
    public List<KeyValuePair<string, string>> FileNestingPatterns { get; set; }
        = Files.FileNesting.DefaultPatterns.ToList();
}

public sealed class VimSettings
{
    /// <summary>
    /// 埋め込みエディタで Vim キーバインドを有効にする。
    /// </summary>
    public bool Enabled { get; set; } = false;
}

/// <summary>埋め込みエディタの表示に関する設定（Vim キーバインドの有無とは独立）。
/// ここに並ぶ真偽値は <c>Editor.Core.Config.VimOptions</c> の項目を Loomo 設定画面から
/// 触れるようにしたもので、適用は <c>VimEditorControl.ExecuteCommand("set ...")</c>（Vim の
/// <c>:set</c> 相当）を経由する（設定画面のチェックボックスを ON/OFF する体験になる）。既定値は
/// ライブラリ既定と一致させてあり、未設定ユーザーの見た目は変わらない。</summary>
public sealed class EditorSettings
{
    /// <summary>全角スペース・行末スペースのハイライト表示（sk0ya.Editor.Controls 1.0.43）。
    /// エディタ既定と同じく既定は有効。</summary>
    public bool HighlightWhitespace { get; set; } = true;

    /// <summary>行番号ガターの表示（Vim <c>number</c>）。既定 ON。</summary>
    public bool ShowLineNumbers { get; set; } = true;

    /// <summary>相対行番号表示（Vim <c>relativenumber</c>）。Vim キーバインド利用時に
    /// ジャンプ数の目安になる。既定 OFF。</summary>
    public bool RelativeLineNumbers { get; set; }

    /// <summary>カーソル行の背景ハイライト（Vim <c>cursorline</c>）。既定 ON。</summary>
    public bool HighlightCurrentLine { get; set; } = true;

    /// <summary>長い行の折り返し表示（Vim <c>wrap</c>）。OFF（既定）では横スクロール。</summary>
    public bool WordWrap { get; set; }

    /// <summary>コード全体を縮小表示するミニマップ（Vim <c>minimap</c>）。既定 OFF。</summary>
    public bool ShowMinimap { get; set; }

    /// <summary>インデントの深さを示す縦線（Vim <c>indentguides</c>）。既定 OFF。</summary>
    public bool ShowIndentGuides { get; set; }

    /// <summary>C# ファイルを開いたとき、先頭の <c>using</c> 節を閉じて表示する。
    /// 既定 OFF。クラスやメソッドなど、ほかの折りたたみ範囲には干渉しない。</summary>
    public bool CollapseUsingsOnOpen { get; set; }

    /// <summary>保存時に <c>:Format</c> と同じ経路（設定済み CLI 整形 → 言語サーバーの整形 →
    /// PATH 上の既知整形ツール）で全言語を整形する（VS Code の <c>editor.formatOnSave</c> 相当）。既定 OFF。
    /// 整形に失敗・タイムアウトしても保存そのものは必ず行う。</summary>
    public bool FormatOnSave { get; set; }

    /// <summary><see cref="FormatOnSave"/> の対象から外す拡張子（<c>.md</c> 形式。大文字小文字は区別しない）。</summary>
    public List<string> FormatOnSaveExcludedExtensions { get; set; } = new();

    /// <summary>保存時に .editorconfig の <c>trim_trailing_whitespace</c> / <c>insert_final_newline</c> /
    /// <c>end_of_line</c> を適用する。<b>明示されている規則だけ</b>を適用し、書かれていなければ何もしない
    /// （Markdown の行末2スペース改行を黙って壊さないため。VS Code と同じ）。既定 ON。</summary>
    public bool ApplyEditorConfigOnSave { get; set; } = true;

    /// <summary>括弧・引用符を入力したとき対応する閉じ記号を自動挿入する（Vim <c>pairs</c>）。既定 OFF。</summary>
    public bool AutoClosePairs { get; set; }

    /// <summary>連動編集: HTML / XML / XAML / JSX・TSX で開きタグ名を書き換えると閉じタグ名も追従する
    /// （VS Code の Linked Editing。Vim <c>set linkedediting</c>）。既定は有効。</summary>
    public bool LinkedEditing { get; set; } = true;

    /// <summary>入力の先読み（キャレットの先に薄く出る提案）を使うか。既定は有効。
    /// これを切ると、同じバッファの既出行からの予測もローカル LLM の先読みもまとめて止まる。</summary>
    public bool InlineSuggest { get; set; } = true;

    /// <summary>スクロールしても、画面の一番上の行を含む宣言（クラス・メソッド……）の見出し行を上に残す
    /// （Rider の Sticky Lines。Vim <c>stickylines</c>）。既定は有効。</summary>
    public bool StickyLines { get; set; } = true;

    /// <summary>エディタの上のパンくず（<c>クラス › メソッド</c>。Vim <c>breadcrumb</c>）。既定は有効（従来どおり）。</summary>
    public bool ShowBreadcrumb { get; set; } = true;

    /// <summary>ヤンクした範囲を一瞬光らせる（Vim <c>yankhighlight</c>）。既定は有効。</summary>
    public bool YankHighlight { get; set; } = true;

    /// <summary>括弧を入れ子の深さで色分けする（Vim <c>rainbowbrackets</c>）。既定は有効。</summary>
    public bool RainbowBrackets { get; set; } = true;

    /// <summary>3 行以上動くスクロールを滑らかにする（Vim <c>scrollanimation</c>）。既定は有効。</summary>
    public bool SmoothScrolling { get; set; } = true;

    /// <summary>LSPが返すparameter name等のinlay hintをエディタ内へ表示する。既定 OFF。</summary>
    public bool ShowInlayHints { get; set; }

    /// <summary>カーソル行の末尾に、その行を最後に変えたコミット（作者・日付・件名）を薄く出す（§24.42・Editor 1.0.103）。既定 OFF。</summary>
    public bool ShowCaretLineBlame { get; set; }

    /// <summary>取り消しの履歴を、タブを閉じても・Loomo を閉じても残す（Vim の 'undofile'・§24.96）。開き直したとき本文が
    /// 同じなら <c>u</c> で閉じる前へ戻れる。履歴は %APPDATA%/Loomo/undo/ に書く（本文の写しを含む）。既定 ON。</summary>
    public bool PersistUndoHistory { get; set; } = true;


    /// <summary>インデント幅（Vim <c>tabstop</c>/<c>shiftwidth</c>）。既定 2（ライブラリ既定と同じ）。</summary>
    public int TabWidth { get; set; } = 2;

    /// <summary>Tab入力・自動インデントでスペースを使うか（false = タブ文字、Vim <c>expandtab</c>）。既定 ON。</summary>
    public bool UseSpacesForTab { get; set; } = true;

    /// <summary>Markdownへ画像を貼り付けたときの保存先ディレクトリ（Markdownファイル自身のディレクトリからの
    /// 相対パス）。{filename}/{date}/{time}/{datetime} プレースホルダ対応。既定は <c>images</c>
    /// （<c>Editor.Core.Editing.ImagePasteOptions</c> のライブラリ既定と同じ、sk0ya.Editor.Controls 1.0.45）。</summary>
    public string ImagePasteDirectory { get; set; } = "images";

    /// <summary>Markdownへ画像を貼り付けたときの保存ファイル名（拡張子込み）。
    /// {filename}/{date}/{time}/{datetime}/{seq} プレースホルダ対応。既定は <c>{filename}-{datetime}.png</c>。</summary>
    public string ImagePasteFileName { get; set; } = "{filename}-{datetime}.png";

    /// <summary>貼り付け画像の Markdown リンクに入れる代替テキスト（<c>![alt](path)</c> の alt）。
    /// 空なら保存ファイル名（拡張子なし）を使う。</summary>
    public string ImagePasteAltText { get; set; } = "";
}

/// <summary>キーボードショートカットのユーザー上書き。
/// キーはコマンド Id（例 <c>pane.focus.left</c>）、値はジェスチャ表記（例 <c>Ctrl+W H</c>）。
/// 既定（カタログ）と同じものは保持せず、変更したものだけを持つ。値を空文字にすると「未割当」を表す
/// （既定でキーが付くコマンドのバインドを意図的に外した状態）。ジェスチャ表記の解釈は UI 層（App）が担う
/// ため、ここでは文字列のまま保持し WPF へ依存しない。</summary>
public sealed class KeybindingSettings
{
    public Dictionary<string, string> Overrides { get; set; } = new();
}

/// <summary>ブラウザペインのマウスジェスチャー（§24.105）。右ボタンを押したまま描いた向きの並び（<c>U</c>/<c>D</c>/<c>L</c>/<c>R</c>、
/// 例 <c>DR</c>＝↓→）を、コマンドカタログの Id へ結ぶ——キーと同じ「コマンド」をマウスからも呼ぶ口。
/// 表は丸ごと持つ（既定から外したいジェスチャーは表から消せばよい）。</summary>
public sealed class MouseGestureSettings
{
    public bool Enabled { get; set; } = true;

    /// <summary>向きの並び → コマンド Id。</summary>
    public Dictionary<string, string> Bindings { get; set; } = Defaults();

    /// <summary>既定。Vivaldi の既定に揃え、↓（Vivaldi では新しいタブ）だけ「リンクをコピー」にしてある。</summary>
    public static Dictionary<string, string> Defaults() => new(StringComparer.Ordinal)
    {
        ["D"] = "browser.copyLink",
        ["L"] = "browser.back",
        ["R"] = "browser.forward",
        ["UD"] = "browser.reload",
        ["DR"] = "browser.closeTab",
    };
}

/// <summary>ブラウザのスクリプトのコマンド 1 つ（§24.106）：表示中のページで走らせる JavaScript。
/// ブックマークレット（<c>javascript:…</c>）をそのまま貼れる。</summary>
public sealed class BrowserScriptCommand
{
    /// <summary>コマンド Id（<c>browser.script.</c> ＋ 生成時の乱数）。題を変えてもジェスチャー・キーの割り当てが外れないように、題とは別に持つ。</summary>
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Script { get; set; } = "";

    public const string IdPrefix = "browser.script.";

    public static string NewId() => IdPrefix + Guid.NewGuid().ToString("N")[..8];
}

/// <summary>エディタ／Markdownプレビュー／ターミナルの配色・フォント設定。
/// テーマ名はコンポーネントごとに使えるプリセット名（UI 適用時に解決する）。</summary>
public sealed class AppearanceSettings
{
    /// <summary>エディタの配色テーマ。<c>Dracula / Dark / Nord / TokyoNight / OneDark</c>。</summary>
    public string EditorTheme { get; set; } = "Dracula";

    /// <summary>エディタのフォントファミリ。null/空ならコントロール既定。</summary>
    public string? EditorFontFamily { get; set; }

    /// <summary>エディタのフォントサイズ。0 以下ならコントロール既定。</summary>
    public double EditorFontSize { get; set; }

    /// <summary>Markdownプレビューの配色テーマ。<c>Dracula / Dark / Light / GitHub</c>。</summary>
    public string MarkdownPreviewTheme { get; set; } = "Dracula";

    /// <summary>
    /// marp プレビューを発表モード（スライドを1枚ずつ表示・ページ送り）にするか。OFF（既定）は全スライドを
    /// 縦並びでスクロール表示する。効くのはフロントマターに <c>marp: true</c> がある文書のみで、非 marp の
    /// 通常 Markdown はこの設定に関わらず常にドキュメント表示になる。
    /// </summary>
    public bool MarkdownSlideMode { get; set; }

    /// <summary>
    /// Markdown プレビューに<b>アウトライン（見出し一覧）</b>を出すか。既定 OFF。ページ右端に固定表示し、
    /// 項目クリックでその見出しへ飛ぶ。見出しが無い文書では ON でも出さない（幅を空けない）。
    /// marp スライド表示（<see cref="MarkdownSlideMode"/> の対象文書）には効かない。
    /// </summary>
    public bool MarkdownOutlineVisible { get; set; }

    /// <summary>
    /// Editor ペインの右端に<b>アウトライン</b>（見出し／宣言の一覧）を出すか。既定 OFF。
    /// Markdown は見出しから、それ以外は言語サーバーの documentSymbol から組む。
    /// </summary>
    public bool EditorOutlineVisible { get; set; }

    /// <summary>ターミナルの配色テーマ（背景/文字色のプリセット）。<c>Dark / Light / Dracula / Nord / SolarizedDark</c>。</summary>
    public string TerminalTheme { get; set; } = "Dark";

    /// <summary>ターミナルのフォントファミリ。null/空ならコントロール既定。</summary>
    public string? TerminalFontFamily { get; set; }

    /// <summary>ターミナルのフォントサイズ。0 以下ならコントロール既定。</summary>
    public double TerminalFontSize { get; set; }

    /// <summary>ターミナルで OpenType のプログラミングフォント合字（<c>=&gt;</c> / <c>!=</c> / <c>-&gt;</c> 等）を
    /// 有効にするか。既定 OFF。フォントが合字を持つ場合のみ描画に反映される。</summary>
    public bool TerminalFontLigatures { get; set; }

    /// <summary>ターミナルの行にマウスを載せると、その行が出た時刻を吹き出しで出す（§24.51）。既定 ON。</summary>
    public bool TerminalLineTimeOnHover { get; set; } = true;

    /// <summary>袖（右端のミニチュア一覧）を何列で並べるか。1（既定）または 2。2列にすると同じ袖幅で
    /// 倍の枚数が視界に入る代わりにカード1枚は小さくなる。範囲外の値は UI 側で 1〜2 に丸める。</summary>
    public int WingColumns { get; set; } = 1;

    /// <summary>アプリ UI 全体の基準フォントサイズ（本文の px）。0 以下なら未設定（既定サイズを使う）。
    /// サイドバー・設定・ツリー・タブ・AIバーなど WPF で組んだ UI に一律に効き、見出し／補足などの大小関係は
    /// 比率を保って連動する。エディタ／ターミナルのフォントサイズ（<see cref="EditorFontSize"/> /
    /// <see cref="TerminalFontSize"/>）とは独立で連動しない。</summary>
    public double UiFontSize { get; set; }
}

/// <summary>TODO Tree の表示設定。入力中の検索語や選択位置は保存しない。</summary>
public sealed class TodoTreeSettings
{
    public const string DefaultCodeExtensions = ".cs .js .jsx .ts .tsx .py .c .cpp .h .hpp .rs .go .css .scss .less .html .htm .xml .xaml .ps1 .psm1 .sh .bash .sql .yaml .yml .toml .lua .rb";
    public bool GroupByTag { get; set; }
    public string ExcludeGlob { get; set; } = "";
    public string CodeExtensions { get; set; } = DefaultCodeExtensions;
    public const string DefaultDocumentExtensions = ".md";
    public string DocumentExtensions { get; set; } = DefaultDocumentExtensions;
    public List<string> HiddenTags { get; set; } = new();
}
