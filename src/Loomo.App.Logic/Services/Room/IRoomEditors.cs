namespace sk0ya.Loomo.App.Services;

/// <summary>
/// 部屋のエディタのタブ（窓口）。タブを持ち、開き、前に出すのは部屋（実体は ShellWindow）で、
/// 機能（Claude Code 連携など）はここを通してだけタブに触れる。UI スレッドから呼ぶ。
/// </summary>
internal interface IRoomEditors
{
    /// <summary>いまのワークスペースのタブ（並び順）。</summary>
    IReadOnlyList<EditorTab> Tabs { get; }

    /// <summary>前に出ているタブ。</summary>
    EditorTab? ActiveTab { get; }

    /// <summary>キーボードの焦点があるエディタ（分割ではフォーカス中の窓のタブ・切り離した窓のエディタも）。エディタに焦点が無ければ null。</summary>
    VimEditorControl? FocusedControl { get; }

    /// <summary><paramref name="path"/> を開いているタブ（実体化はしない）。</summary>
    EditorTab? FindTab(string path);

    /// <summary>プレビュータブで開く（いま選んでいるものを覗く。切替の途中に届いたものは捨てる）。</summary>
    Task PreviewAsync(string path);

    /// <summary>新しいタブで開く（開いていればそのタブを前に出す）。</summary>
    Task OpenFileAsync(string path);

    /// <summary>エディタで開いて、<paramref name="line"/>・<paramref name="column"/>（0 始まり）へ動く。</summary>
    /// <param name="alignTop">その行を画面の上端に置く（無ければ中央）。</param>
    Task OpenAtAsync(string path, int line, int column, bool alignTop = false);

    /// <summary>そのタブを前に出す（ペインや焦点は動かさない）。</summary>
    void Activate(EditorTab tab);

    /// <summary>名前の無い新しいタブで <paramref name="text"/> を開く（言語は本文から決まる・§24.28）。エディタのペインを出す。</summary>
    void OpenUntitled(string text);

    /// <summary>読むための写しをエディタで開く（エディタのペインを出す）。保存しても元（GitHub・過去の版など）へは戻さない。</summary>
    Task OpenCopyAsync(string fileName, string content);

    /// <summary>開いているタブを読み直す（外で書き換わったとき）。読み直したタブがあれば true。</summary>
    Task<bool> ReloadFromDiskAsync(IReadOnlyList<string> paths);

    /// <summary>そのタブを前に出してエディタへ焦点を移す（TABS で選んだのと同じ）。</summary>
    void Show(EditorTab tab);

    /// <summary>そのタブを閉じる（部屋の状態も保存する）。</summary>
    void Close(EditorTab tab);

    /// <summary>エディタから頼まれた新しいタブ（<c>:enew</c>・<c>:tabe</c>）。パスが無ければ名前の無いタブ。</summary>
    Task OpenNewAsync(string? path);

    /// <summary>そのエディタの中身を保存する（名前が無ければ保存先を訊く）。書けたら true。</summary>
    Task<bool> SaveControlAsync(VimEditorControl control);

    /// <summary>エディタのペインの分割（窓）。まだ作っていなければ null。</summary>
    PaneSplitView? Views { get; }

    /// <summary>焦点のある窓（分割）を閉じる。</summary>
    void CloseView();

    /// <summary>まだ読み込んでいないタブ（開いたときに読む）を並びの最後に足す。前には出さない。</summary>
    EditorTab AddPending(EditorTabSnapshot snapshot);

    /// <summary>ファイルを開くときと同じく、エディタのペインを出す（そのファイルを出すペインの決まりに従う）。</summary>
    void EnsurePaneFor(string? path);

    /// <summary>一覧の各行（ファイル＋行）を前後の抜粋にまとめ、抜粋タブ（§35.3）で開く。<paramref name="note"/> は開いたときの案内に添える一言。</summary>
    void OpenExcerpts(string title, IReadOnlyList<ExcerptRequest> requests, string? note = null);

    /// <summary>タブの見出し（名前・未保存・削除済み）を中身に合わせて描き直す。</summary>
    void Refresh(EditorTab tab);

    /// <summary>WorkspaceEdit（ファイルごとの書き換え・ファイルの作成／移動／削除）を当てる。開いているタブには本文として、閉じたファイルには
    /// ディスクへ。1 つの取り消せる操作として履歴に積む（§30・§32）。</summary>
    WorkspaceEditOutcome ApplyWorkspaceEdit(
        IReadOnlyDictionary<string, IReadOnlyList<Editor.Core.Lsp.LspTextEdit>> changes,
        IReadOnlyDictionary<string, int?>? documentVersions,
        IReadOnlyList<Editor.Core.Lsp.LspFileOperation>? fileOperations,
        WorkspaceEditCurrentDocument? currentDocument = null,
        IReadOnlyDictionary<string, string>? expectedTexts = null);

    /// <summary>タブの中身を保存する。</summary>
    Task SaveAsync(EditorTab tab);
}
