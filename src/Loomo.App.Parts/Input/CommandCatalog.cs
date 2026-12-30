using System;
using System.Collections.Generic;
using System.Linq;
using sk0ya.Loomo.Core.Settings;

namespace sk0ya.Loomo.App.Input;

/// <summary>
/// 1 つの操作コマンドのメタデータ。実際の振る舞い（<see cref="System.Action"/>）は持たず、
/// 「どんなコマンドが存在し、既定でどのキーに割り当たるか」だけを表す。アクションは
/// ShellWindow が <see cref="Id"/> をキーに結線する（同じ Id をコマンドパレット・設定画面・
/// キーディスパッチが共有する＝VS Code 流の command + keybinding 統合モデル）。
/// </summary>
/// <param name="Id">安定した識別子（例: <c>pane.focus.left</c>）。設定ファイルの上書きキーにもなる。</param>
/// <param name="Category">小分類（日本語）。どの大分類に属するかは <see cref="CommandCatalog.Areas"/> が決める。</param>
/// <param name="Title">表示名。</param>
/// <param name="DefaultBinding">既定ジェスチャ（<see cref="KeySequence"/> 表記）。null は既定未割当。</param>
/// <param name="EntersMode">実行時に入るモーダル状態名（現状 <see cref="CommandCatalog.ResizeMode"/> のみ）。</param>
public sealed record CommandDescriptor(
    string Id,
    string Category,
    string Title,
    string? DefaultBinding,
    string? EntersMode = null)
{
    /// <summary>大分類（エディタ・ターミナルなど）。キーボード設定の左ナビの単位。</summary>
    public CommandArea Area => CommandCatalog.AreaOf(Category);
}

/// <summary>コマンドの大分類。キーボード設定は「どこで使うキーか」で探すので、まずここで分け、
/// 中を <see cref="Categories"/>（小分類）で区切る。並び順がそのまま表示順になる。</summary>
/// <param name="Name">表示名。</param>
/// <param name="Icon">左ナビの頭に付ける記号。</param>
/// <param name="Categories">この大分類に属する小分類（表示順）。</param>
public sealed record CommandArea(string Name, string Icon, IReadOnlyList<string> Categories);

/// <summary>
/// アプリの全コマンドのメタデータ一覧（唯一の真実）。新しいショートカットは、ここに 1 行追加し、
/// ShellWindow の id→アクション対応へ実体を結ぶだけで、パレット・設定・キーバインドへ自動的に載る。
/// </summary>
public static class CommandCatalog
{
    /// <summary>リサイズモード（連打で伸縮を続け、Esc/Enter で抜ける）の状態名。</summary>
    public const string ResizeMode = "resize";

    // ===== 小分類 =====
    private const string CatPane = "ペイン操作";
    private const string CatMode = "表示モード";
    private const string CatTab = "タブ";
    private const string CatSidebar = "サイドバー";
    private const string CatRoom = "ワークスペースのタブ";
    private const string CatPalette = "パレット";
    private const string CatSearch = "検索";
    private const string CatEdit = "編集";
    private const string CatNavigate = "移動";
    private const string CatCodeNavigate = "定義・参照";
    private const string CatProblems = "問題";
    private const string CatFormat = "整形・コードスタイル";
    private const string CatRefactor = "リファクタリング";
    private const string CatEditorView = "エディタの表示・入力の補助";
    private const string CatHistory = "ローカル履歴";
    private const string CatTerminal = "ターミナル";
    private const string CatClaude = "Claude Code";
    private const string CatTask = "タスク";
    private const string CatTrail = "軌跡";
    private const string CatHosting = "PR・Issue（GitHub／Azure DevOps）";
    private const string CatBrowser = "ブラウザ";

    /// <summary>大分類と、それぞれに属する小分類（表示順）。どのコマンドの小分類も、ちょうど 1 つの
    /// 大分類に属する（テストで保証）。新しい小分類を足したら、ここにも載せる。</summary>
    public static IReadOnlyList<CommandArea> Areas { get; } = new CommandArea[]
    {
        new("画面・ペイン", "▦", new[] { CatPane, CatMode, CatTab, CatRoom, CatSidebar }),
        new("パレット・検索", "🔍", new[] { CatPalette, CatSearch }),
        new("エディタ", "📝", new[]
        {
            CatEdit, CatNavigate, CatCodeNavigate, CatProblems,
            CatFormat, CatRefactor, CatEditorView, CatHistory,
        }),
        new("ターミナル", "🖥", new[] { CatTerminal, CatClaude, CatTask }),
        new("ブラウザ", "🌐", new[] { CatBrowser }),
        new("Git", "⑂", new[] { CatHosting }),
        new("軌跡", "🧭", new[] { CatTrail }),
        new("Loomo", "🏠", new[] { "Loomo" }),
    };

    /// <summary>載っていない小分類の受け皿（カタログの書き漏れでも一覧から消えないように）。</summary>
    private static readonly CommandArea OtherArea = new("その他", "…", Array.Empty<string>());

    /// <summary>小分類が属する大分類。</summary>
    public static CommandArea AreaOf(string category)
        => Areas.FirstOrDefault(area => area.Categories.Contains(category)) ?? OtherArea;

    /// <summary>言語サーバー操作の分類を小分類へ写す。</summary>
    private static string CategoryOf(LspEditorCommandGroup group) => group switch
    {
        LspEditorCommandGroup.Navigation => CatCodeNavigate,
        LspEditorCommandGroup.Formatting => CatFormat,
        _ => CatRefactor,
    };

    /// <summary>エディタの操作の分類を小分類へ写す。</summary>
    private static string CategoryOf(EditorCommandGroup group) => group switch
    {
        EditorCommandGroup.Edit => CatEdit,
        EditorCommandGroup.Format => CatFormat,
        _ => CatEditorView,
    };

    public static IReadOnlyList<CommandDescriptor> All { get; } = new CommandDescriptor[]
    {
        // ===== ワークスペースのタブ（上の帯。1 つの窓に部屋をいくつも開く） =====
        new CommandDescriptor("room.new", CatRoom, "ワークスペースを新しいタブで開く", "Ctrl+W O"),
        new CommandDescriptor("room.next", CatRoom, "次のワークスペースのタブへ", "Ctrl+W Tab"),
        new CommandDescriptor("room.previous", CatRoom, "前のワークスペースのタブへ", "Ctrl+W Shift+Tab"),
        new CommandDescriptor("sidebar.running", CatRoom, "動いているものを開く", null),   // 名前はサイドバーにあった頃のまま（人の割り当てを残す）
        new CommandDescriptor("room.workItems", CatRoom, "自分の Work Items を開く", null),
        new CommandDescriptor("room.tile", CatRoom, "ワークスペースを左右に並べる／並べるのをやめる", null),
        new CommandDescriptor("room.moveLeft", CatRoom, "このワークスペースのタブを左へ動かす", null),
        new CommandDescriptor("room.moveRight", CatRoom, "このワークスペースのタブを右へ動かす", null),
        new CommandDescriptor("room.newWindow", CatRoom, "このワークスペースを新しいウィンドウへ移す", null),
        new CommandDescriptor("room.close", CatRoom, "このワークスペースのタブを閉じる", null),

        // ===== パレット =====
        // 開くキーは、パレットの中でもう一度押すと「検索対象を次へ」になる（pane.search と同じ流儀で、
        // 覚えるキーを1本に保つ）。対象を直に選ぶキー（palette.goTo*）とは別口。
        new CommandDescriptor("palette.open", CatPalette, "コマンドパレットを開く／検索対象を次へ切り替え", "Ctrl+Shift+P"),
        new CommandDescriptor("palette.openFromPrefix", CatPalette, "コマンドパレットを開く（プレフィックス）／検索対象を次へ切り替え", "Ctrl+W P"),
        // パレットの「探して飛ぶ」入口（§24.2）。開いた時点でモードのプレフィックスが入っているだけで、
        // 中身は同じ1つのパレット——だからここで開いてから Tab で探し方を変えられる。
        // ファイルだけ既定キーを与える（VS Code と同じ Ctrl+P。毎回使う動線なので）。他はパレットの
        // プレフィックス（# @ :）で届くため既定未割当にして、キーの取り合いを増やさない。
        new CommandDescriptor("palette.goToFile", CatPalette, "ファイルを検索して開く", "Ctrl+P"),
        new CommandDescriptor("palette.goToText", CatPalette, "テキストを検索して開く", null),
        new CommandDescriptor("palette.goToSymbol", CatPalette, "シンボルを検索して開く", null),
        new CommandDescriptor("palette.goToLine", CatPalette, "現在のファイルの行へ移動", null),
        // パレットを開いている間の「検索対象（探し方）の切替」。検索の画面の search.nextScope と同じ役割で、
        // 既定は Tab／Shift+Tab。パレットの外では実行可否（CanExecuteKeyboardCommand）が false になるので、
        // ふつうのフォーカス移動としての Tab は食われない。
        new CommandDescriptor("palette.nextScope", CatPalette, "検索対象を次へ切り替え（パレット）", "Tab"),
        new CommandDescriptor("palette.previousScope", CatPalette, "検索対象を前へ切り替え（パレット）", "Shift+Tab"),

        // ===== ペイン操作（vim 風 Ctrl+W プレフィックス） =====
        new CommandDescriptor("pane.focus.left", CatPane, "左のペインへフォーカス", "Ctrl+W H"),
        new CommandDescriptor("pane.focus.down", CatPane, "下のペインへフォーカス", "Ctrl+W J"),
        new CommandDescriptor("pane.focus.up", CatPane, "上のペインへフォーカス", "Ctrl+W K"),
        new CommandDescriptor("pane.focus.right", CatPane, "右のペインへフォーカス", "Ctrl+W L"),
        new CommandDescriptor("pane.focus.previous", CatPane, "直前のペインへフォーカス（もう一度で元へ）", "Ctrl+W W"),
        new CommandDescriptor("pane.resize.left", CatPane, "ペインを左へリサイズ", "Ctrl+W Shift+H", ResizeMode),
        new CommandDescriptor("pane.resize.down", CatPane, "ペインを下へリサイズ", "Ctrl+W Shift+J", ResizeMode),
        new CommandDescriptor("pane.resize.up", CatPane, "ペインを上へリサイズ", "Ctrl+W Shift+K", ResizeMode),
        new CommandDescriptor("pane.resize.right", CatPane, "ペインを右へリサイズ", "Ctrl+W Shift+L", ResizeMode),
        new CommandDescriptor("pane.zoom", CatPane, "ペインのズーム切替", "Ctrl+W Z"),
        new CommandDescriptor("pane.fullscreen", CatPane, "現在のペインを画面全体に表示／復元", "F11"),
        new CommandDescriptor("pane.close", CatPane, "ペイン／分割を閉じる", "Ctrl+W X"),
        new CommandDescriptor("pane.split.vertical", CatPane, "ペインを左右に分割", "Ctrl+W V"),
        new CommandDescriptor("pane.split.horizontal", CatPane, "ペインを上下に分割", "Ctrl+W S"),
        new CommandDescriptor("pane.split.closeView", CatPane, "分割ビューを畳む", "Ctrl+W Q"),
        // ペインの配置全体を回す・裏返す・縦横を入れ替える・中身を巡回させる（§24.84）。比率と各ペインの中身はそのまま。
        new CommandDescriptor("pane.layout.rotateClockwise", CatPane, "ペインの配置を時計回りに回す", "Ctrl+W R"),
        new CommandDescriptor("pane.layout.rotateAnticlockwise", CatPane, "ペインの配置を反時計回りに回す", "Ctrl+W Shift+R"),
        new CommandDescriptor("pane.layout.transpose", CatPane, "ペインの配置の縦横を入れ替える", "Ctrl+W T"),
        new CommandDescriptor("pane.layout.flipLeftRight", CatPane, "ペインの配置の左右を入れ替える", null),
        new CommandDescriptor("pane.layout.flipTopDown", CatPane, "ペインの配置の上下を入れ替える", null),
        new CommandDescriptor("pane.layout.cycle", CatPane, "ペインの中身を次の枠へ送る（枠はそのまま）", null),
        new CommandDescriptor("pane.layout.cycleBack", CatPane, "ペインの中身を前の枠へ送る（枠はそのまま）", null),
        // 検索だけは VS Code 流に既定キーを与える（全文検索の起点なので毎回使う）。
        new CommandDescriptor("pane.search", CatPane, "検索を開く", "Ctrl+Shift+F"),
        // ファイル一覧は既定キーを与えない（サイドバーのツリーと役割が違うだけで、
        // 毎回使う起点ではない。割り当てたい人は設定画面から付けられる）。
        new CommandDescriptor("pane.files", CatPane, "ファイル一覧を開く", null),
        // ハーネスも既定キーなし（毎回の起点ではない。§37）。
        new CommandDescriptor("pane.harness", CatPane, "ハーネスを開く", null),
        // ターミナルサポートも既定キーなし（ターミナルの脇に出しておく面で、呼びに行く起点ではない。§39）。
        new CommandDescriptor("pane.terminalSupport", CatPane, "ターミナルサポートを開く", null),
        // ブラウザサポートも既定キーなし（ブラウザの脇に出しておく面。§41）。
        new CommandDescriptor("pane.browserSupport", CatPane, "ブラウザサポートを開く", null),
        // Viewer（頼むと生える道具・§44.2）も既定キーなし。
        new CommandDescriptor("pane.viewer", CatPane, "Viewerを開く", null),
        // Grabble（思いつきを話題ごとに整理する道具）も既定キーなし（脇に出しておく面）。
        new CommandDescriptor("pane.grabble", CatPane, "Grabble を開く", null),

        // ===== 検索 =====
        // pane.search は検索の画面の外では開く、検索の画面内では次の対象へ切り替える。
        // そのため既定キーを二重に登録せず、同じ Ctrl+Shift+F を自然な動線として使える。
        new CommandDescriptor("search.nextScope", CatSearch, "次の検索対象へ切り替え", null),
        new CommandDescriptor("search.previousScope", CatSearch, "前の検索対象へ切り替え", null),
        new CommandDescriptor("search.scope.text", CatSearch, "検索対象をテキストにする", null),
        new CommandDescriptor("search.scope.fileName", CatSearch, "検索対象をファイル名にする", null),
        new CommandDescriptor("search.scope.terminal", CatSearch, "検索対象をターミナルにする", null),
        new CommandDescriptor("search.scope.class", CatSearch, "検索対象をクラスにする", null),
        new CommandDescriptor("search.scope.symbol", CatSearch, "検索対象をシンボルにする", null),

        // ===== ターミナル =====
        // 最近のコマンド（§24.20）。選ぶとプロンプトへ入力するだけで実行はしない（§24.3 の「送る」）。
        // 既定キーは与えない——パレットの一覧にも並ぶので、毎回の起点にしたい人だけが付ければよい。
        new CommandDescriptor("terminal.recentCommands", CatTerminal, "最近のコマンドを選び直す", null),
        // 既定のキーは割り当てない（Ctrl+Shift+T は mode.toggle が使っている）。設定から足せる（§24.41）。
        new CommandDescriptor("terminal.reopenClosed", CatTerminal, "閉じたターミナルを開き直す", null),
        // キーはターミナル自身が持つ（Ctrl+Shift+X）ので、ここでは割り当てない（§24.128）。
        new CommandDescriptor("terminal.copyMode", CatTerminal, "コピーモード：ターミナルの出力をキーボードで選んでコピー", null),
        // こちらもキーはターミナル自身が持つ（Ctrl+Shift+Space。§24.133）。
        new CommandDescriptor("terminal.quickSelect", CatTerminal, "ターミナルの画面のパス・URL を札の文字で選ぶ", null),
        new CommandDescriptor("git.toggleCaretLineBlame", CatEdit, "カーソル行の最終更新（blame）の表示を切り替える", null),
        // 消えたファイルを探して戻す（§24.94）。
        new CommandDescriptor("git.findDeletedFiles", CatEdit, "Git: 消えたファイルを探す", null),
        new CommandDescriptor("git.restoreWorktree", CatEdit, "Git: 消したワークツリーを戻す", null),
        new CommandDescriptor("workspace.restoreRemoved", CatEdit, "削除したワークスペースを戻す", null),
        new CommandDescriptor("terminal.compareOutput", CatTerminal, "コマンドの出力を前回と比較", null),
        new CommandDescriptor("terminal.openOutput", CatTerminal, "コマンドの出力をエディタで開く", null),
        // 閉じたターミナルの画面を書庫から読む（§24.72）。
        new CommandDescriptor("terminal.openArchive", CatTerminal, "閉じたターミナルの画面を読む", null),
        new CommandDescriptor("trail.bookmark", CatTrail, "いまの地点にしおりを付ける", null),
        new CommandDescriptor("trail.bookmarks", CatTrail, "しおり一覧", null),
        new CommandDescriptor("trail.daySummary", CatTrail, "この日のまとめ", null),
        new CommandDescriptor("trail.reshowAway", CatTrail, "留守中のまとめをもう一度表示", null),
        new CommandDescriptor("trail.toggleExpanded", CatTrail, "軌跡の展開ビューを開く／閉じる", null),

        // ===== タスク（tasks.json・§31.17） =====
        // 既定キーは与えない。VS Code の Ctrl+Shift+B は「型定義へ移動」とブラウザのブックマークバーが使っている。
        new CommandDescriptor("tasks.run", CatTask, "タスクを実行…", null),
        new CommandDescriptor("tasks.runDefaultBuild", CatTask, "既定のビルドタスクを実行", null),

        // ===== 問題 =====
        new CommandDescriptor("problems.next", CatProblems, "次の問題へ移動", "F8"),
        new CommandDescriptor("problems.previous", CatProblems, "前の問題へ移動", "Shift+F8"),
        // 表示中の問題の箇所を1枚の抜粋タブに並べる（§35.3）。既定キーは与えない——同じことが問題一覧の
        // 「▤ 抜粋タブ」と右クリックから届くので、毎回の起点にしたい人だけが付ければよい。
        // ===== ナビゲーション（Rider の Navigate Back/Forward・Last Edit Location・Recent Files・File Structure）=====
        // キーは Rider の既定に揃える。ただし Rider の Ctrl+E（最近のファイル）は Vim のスクロールと取り合うので
        // 採らず、Rider で「最近の場所」に当たる Ctrl+Shift+E を「最近のファイル」に充て、開いている最中に
        // もう一度押すと最近の場所へ切り替える（パレットを開くキーと同じ流儀で、覚えるキーを1本に保つ）。
        new CommandDescriptor("nav.back", CatNavigate, "前にいた場所へ戻る", "Ctrl+Alt+Left"),
        new CommandDescriptor("nav.forward", CatNavigate, "戻る前の場所へ進む", "Ctrl+Alt+Right"),
        new CommandDescriptor("nav.lastEditLocation", CatNavigate, "最後に編集した場所へ（続けて押すと遡る）", "Ctrl+Shift+Backspace"),
        new CommandDescriptor("nav.recentFiles", CatNavigate, "最近のファイル（もう一度押すと最近の場所）", "Ctrl+Shift+E"),
        new CommandDescriptor("nav.recentLocations", CatNavigate, "最近の場所", null),
        // Rider の Navigate to Test（Ctrl+Shift+T）は「表示モードの切替」が使っているので Ctrl+Alt+T に置く。
        new CommandDescriptor("nav.relatedTest", CatNavigate, "テスト⇔実装を行き来する", "Ctrl+Alt+T"),
        new CommandDescriptor("nav.fileStructure", CatNavigate, "ファイル構造（宣言の一覧）へ移動", "Ctrl+F12"),
        new CommandDescriptor("problems.openAsExcerpts", CatProblems, "表示中の問題を抜粋タブで開く", null),

        // ===== ローカル履歴（Rider の Local History・§36）=====
        // 既定キーは与えない（Rider も Local History に既定キーを持たない）。パレットから引く。
        new CommandDescriptor("localHistory.show", CatHistory, "ローカル履歴を表示（版 ↔ いまの差分）", null),
        new CommandDescriptor("localHistory.restore", CatHistory, "ローカル履歴から戻す…", null),
        new CommandDescriptor("localHistory.label", CatHistory, "この時点に名前を付けて残す…（ローカル履歴）", null),
        new CommandDescriptor("localHistory.recent", CatHistory, "最近の変更（ローカル履歴・全ファイル）", null),
        new CommandDescriptor("localHistory.restoreDeleted", CatHistory, "削除したファイルを復元（ローカル履歴）", null),

        // ===== 文字コード（§23.3.4）=====
        // 既定キーは与えない（調べたいときにだけ引く）。パレットから。
        new CommandDescriptor("editor.copyLocationLink", CatEdit, "この場所へのリンクをコピー（loomo://）", null),
        new CommandDescriptor("editor.inspectEncoding", CatEdit, "文字コードを調べる（BOM・改行・見えない文字・文字化け）", null),
        new CommandDescriptor("editor.pasteFromHistory", CatEdit, "クリップボードの履歴から貼り付ける…", "Ctrl+Shift+V"),

        // ===== Claude Code（§24.1.1・§38）=====
        new CommandDescriptor("claude.agents", CatClaude, "動いている Claude Code の一覧（あなたの番を先に）", null),
        new CommandDescriptor("claude.nextWaiting", CatClaude, "あなたの番の Claude Code へ移る（承認・質問 → 返事 → 終わった）", "Ctrl+Shift+J"),
        new CommandDescriptor("claude.resumeSession", CatClaude, "Claude Code のセッションを再開…", null),
        new CommandDescriptor("claude.forkSession", CatClaude, "Claude Code のセッションを枝分かれさせて開く…（元の会話は残る）", null),
        new CommandDescriptor("claude.searchConversations", CatClaude, "Claude Code の会話を中身で探す…", null),
        new CommandDescriptor("claude.showChanges", CatClaude, "Claude の変更を Diff で見る…（この会話で触った場所を選ぶ）", null),
        new CommandDescriptor("claude.sendLocation", CatClaude, "エディタの場所を Claude Code へ渡す（@参照・送信はしない）", "Alt+K"),
        new CommandDescriptor("claude.browserScreen", CatClaude, "ブラウザの画面に印を付けて Claude Code へ渡す（@参照・送信はしない）", null),
        new CommandDescriptor("definitions.export", "Loomo", "定義を書き出す（Viewer・見どころ・言いつけ。許しは含めない）", null),
        new CommandDescriptor("definitions.import", "Loomo", "定義を取り込む（書き出したフォルダーから・許しは PC ごと）", null),
        new CommandDescriptor("claude.status", CatClaude, "Claude 接続の状態（フック・窓口・登録・添える知らせ）", null),
        new CommandDescriptor("claude.reviewNote", CatClaude, "Claude への指摘を書く（カーソルの行に宛てて、次の頼みごとに添える）", null),
        new CommandDescriptor("claude.installHooks", CatClaude, "Claude Code のフックを設定（承認待ち・セッションを Loomo へ知らせる）", null),
        new CommandDescriptor("claude.uninstallHooks", CatClaude, "Claude Code のフックを外す", null),

        // ===== PR・Issue（GitHub §24.27・Azure DevOps §24.27.1）=====
        new CommandDescriptor("github.pullRequests", CatHosting, "GitHub: プルリクエスト（読む・差分・ワークツリー・レビュー）", null),
        new CommandDescriptor("github.issues", CatHosting, "GitHub: Issue（読む・コメント）", null),
        new CommandDescriptor("azure.pullRequests", CatHosting, "Azure DevOps: プルリクエスト（読む・差分・ワークツリー）", null),

        // ===== エディタ（意味的な選択・§24.9） =====
        // 既定キーは VS Code 準拠。Ctrl+W 系は<b>使わない</b>——Loomo ではペイン操作の vim 風
        // プレフィックスで、部屋そのものの動線（JetBrains の Ctrl+W に引きずられない）。
        new CommandDescriptor("editor.save", CatEdit, "現在のファイルを保存", "Ctrl+S"),
        new CommandDescriptor("editor.selection.expand", CatEdit, "選択を意味的に広げる", "Shift+Alt+Right"),
        new CommandDescriptor("editor.selection.shrink", CatEdit, "選択を1段戻す", "Shift+Alt+Left"),
        // ガターの ▶ はマウス専用なので、キーボードからの実行経路をコマンドとして持たせる（§28.10）。
        // 既定キーは与えない——テストを書く人だけが使う操作で、既定の1打鍵を占有する理由が無い。
        // .http（§24.30）。REST Client の Ctrl+Alt+R は既定に取らない——.http を書く人だけの操作で、
        // 既定の1打鍵を全員から占有する理由が無い（テストの実行と同じ扱い。割り当てはキーボード設定で）。
        new CommandDescriptor("http.sendAtCaret", CatEdit, "HTTP: カーソル位置のリクエストを送る", null),
        // Emmet（§36.7）。既定キーは VS Code に無いので与えない（Tab は snippet・Vim と取り合う）。
        new CommandDescriptor("editor.emmet.expand", CatEdit, "Emmet: 略記を展開", null),
        new CommandDescriptor("editor.emmet.wrap", CatEdit, "Emmet: 選択を略記で囲む…", null),

        // ===== 表示モード（分割／ドック） =====
        new CommandDescriptor("stage.cycle", CatMode, "次へ切り替え（分割＝保存レイアウト／ドック＝中央の面）", "Ctrl+T"),
        new CommandDescriptor("mode.toggle", CatMode, "表示モードを切り替え（分割⇔ドック）", "Ctrl+Shift+T"),

        // ===== サイドバー（既定未割当。設定画面でキーを与えられる） =====
        new CommandDescriptor("sidebar.explorer", CatSidebar, "エクスプローラを開く", null),
        new CommandDescriptor("sidebar.tabs", CatSidebar, "タブセクションを開閉", null),
        new CommandDescriptor("sidebar.git", CatSidebar, "Git を開く", null),
        new CommandDescriptor("sidebar.settings", CatSidebar, "設定を開く", null),
        new CommandDescriptor("sidebar.appearance", CatSidebar, "外観（テーマ）を開く", null),
        new CommandDescriptor("appearance.pickTheme", CatSidebar, "カラーテーマを選ぶ", null),
        new CommandDescriptor("explorer.revealActiveFile", CatSidebar, "エクスプローラで現在のファイルを選択（同期）", null),

        // ===== タブ（既定未割当） =====
        new CommandDescriptor("tab.newTerminal", CatTab, "新しいターミナルタブ", null),
        new CommandDescriptor("tab.newEditor", CatTab, "新しいエディタタブ", null),
        new CommandDescriptor("tab.newBrowser", CatTab, "新しいブラウザタブ", null),

        // ===== ブラウザ（§24.105）。キーにもマウスジェスチャーにも結べる。戻る・進む・再読み込みは
        // ブラウザペインの中の既定キー（Alt+← 等）とは別口なので、既定のキーは付けない。 =====
        new CommandDescriptor("browser.copyLink", CatBrowser, "ページのリンクをコピー（Markdown / HTML）", null),
        new CommandDescriptor("browser.copyUrl", CatBrowser, "ページの URL をコピー", null),
        new CommandDescriptor("browser.back", CatBrowser, "戻る", null),
        new CommandDescriptor("browser.forward", CatBrowser, "進む", null),
        new CommandDescriptor("browser.reload", CatBrowser, "再読み込み", null),
        new CommandDescriptor("browser.closeTab", CatBrowser, "ブラウザのタブを閉じる", null),
        // 選んだタブを並べて映す（§24.131）。
        new CommandDescriptor("tab.tile", CatTab, "TABS で選んだタブをタイル表示…", null),
        new CommandDescriptor("tab.untile", CatTab, "タイル表示をやめる（見ているタブだけにする）", null),
        // 部屋のタブを最近使った順に巡る（§24.65）。Ctrl を押したまま進み、離したらそのタブへ。
        new CommandDescriptor("tab.switchRecent", CatTab, "最近使ったタブへ（押したまま巡る）", "Ctrl+Tab"),
        new CommandDescriptor("tab.switchRecentBack", CatTab, "最近使ったタブへ（逆順に巡る）", "Ctrl+Shift+Tab"),
        // タブをキーボードで並べ替える（§24.77）。番号（§24.47）の並びを手で整える口。
        new CommandDescriptor("tab.moveLeft", CatTab, "タブを左（上）へ動かす", "Ctrl+Shift+PageUp"),
        new CommandDescriptor("tab.moveRight", CatTab, "タブを右（下）へ動かす", "Ctrl+Shift+PageDown"),
    }
    // 番号でタブを選ぶ（§24.47）。フォーカスのあるペイン（ターミナル／エディタ／ブラウザ）の N 番目へ。
    // ピン留めが先頭に並び、9 は最後のタブ（ブラウザと同じ）。
    .Concat(Enumerable.Range(1, 9).Select(n => new CommandDescriptor(
        $"tab.goto{n}", CatTab, n == 9 ? "最後のタブへ" : $"{n} 番目のタブへ", $"Ctrl+{n}")))
    .Concat(LspEditorCommandCatalog.All.Select(command =>
        new CommandDescriptor(command.Id, CategoryOf(command.Group), command.Title, command.DefaultBinding)))
    .Concat(EditorCommandCatalog.All.Select(command =>
        new CommandDescriptor(command.Id, CategoryOf(command.Group), command.Title, null)))
    .ToArray();

    private static readonly Dictionary<string, CommandDescriptor> ById =
        All.ToDictionary(c => c.Id);

    public static CommandDescriptor? Find(string id) =>
        ById.TryGetValue(id, out var d) ? d : null;

    /// <summary>設定から足したブラウザのスクリプトのコマンド（§24.106）を、カタログのコマンドと同じ形にする。
    /// 分類は「ブラウザ」——キーボード設定でも組み込みのブラウザのコマンドと並ぶ。</summary>
    public static CommandDescriptor ForBrowserScript(BrowserScriptCommand command)
        => new(command.Id, CatBrowser, BrowserScriptTitle(command), null);

    public static string BrowserScriptTitle(BrowserScriptCommand command)
        => $"スクリプト：{(string.IsNullOrWhiteSpace(command.Title) ? "（無題）" : command.Title.Trim())}";

    /// <summary>カタログ＋設定から足したコマンド。キーの割り当て・設定画面はこちらを見る。</summary>
    public static IEnumerable<CommandDescriptor> WithUserCommands(LoomoSettings settings)
        => All.Concat(settings.BrowserScripts.Select(ForBrowserScript));

    /// <summary><see cref="Find"/> の、設定から足したコマンドも引く版。</summary>
    public static CommandDescriptor? Find(string id, LoomoSettings settings)
    {
        if (Find(id) is { } builtIn)
            return builtIn;
        var script = settings.BrowserScripts.FirstOrDefault(c => c.Id == id);
        return script is null ? null : ForBrowserScript(script);
    }
}
