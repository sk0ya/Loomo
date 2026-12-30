using sk0ya.Loomo.App.Input;
using sk0ya.Loomo.Services.Lsp;
using sk0ya.Loomo.Services.Refactoring;

namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: エディタの右クリック「リファクタリング」（設計書 §32）。
///
/// <para>候補は言語サーバーの <c>textDocument/codeAction</c>（<c>only: ["refactor"]</c>）から取る。
/// **選択があれば範囲で、無ければキャレット位置で**問い合わせる——「メソッドの抽出」のように
/// 範囲そのものが対象のリファクタリングは、1点の要求では候補に出ない。</para>
///
/// <para>メニューは同期的に組み立てる必要がある一方、候補の取得は即答できないので、
/// **サブメニューを開いた時点で中身を作る**
/// （<see cref="MenuItem.SubmenuOpened"/>）。開くまで LSP を叩かないので、右クリックしただけで
/// 言語サーバーへ問い合わせが飛ぶこともない。**使えない項目は出さない**——押しても
/// 「できません」としか返らない項目を並べない。</para>
///
/// <para>適用は3経路ある。(1) edit を持つアクションはそのまま適用、(2) <c>data</c> だけの未解決
/// アクションは <c>codeAction/resolve</c> してから適用（Roslyn はこちら）、(3) command 型は
/// <c>workspace/executeCommand</c> で実行し、編集はサーバー起点の <c>workspace/applyEdit</c> で
/// 返ってくる（tsserver 系がこちら）。</para></summary>
public partial class ShellWindow
{
    private RefactoringMenuPresenter? _refactoringMenuPresenter;
    private RefactoringMenuPresenter RefactoringActionsMenu
        => _refactoringMenuPresenter ??= new RefactoringMenuPresenter(
            _lspManagement, () => _lspWorkspace.ServerStatuses, GestureFor,
            control => control.ExecuteCommand("Rename"), ApplyRefactoringAsync);
    private LspApplyEditPresenter? _lspApplyEditPresenter;
    private LspApplyEditPresenter LspApplyEdit
        => _lspApplyEditPresenter ??= new LspApplyEditPresenter(
            Dispatcher,
            edit => ApplyLspWorkspaceEdit(
                edit.Changes, edit.DocumentVersions, edit.FileOperations, expectedTexts: edit.ExpectedTexts),
            ShowRefactorStatus);

    private LspFileMoveParticipant? _fileMoves;

    private void InitializeRefactoringWiring()
        => _lspWorkspace.ApplyEditRequested += OnLspServerApplyEditRequested;

    /// <summary>エクスプローラでの移動・改名に合わせた参照の更新（willRenameFiles）を、リファクタリングと
    /// 同じ適用経路（<see cref="ApplyLspWorkspaceEdit"/>）へ結ぶ。移動はツリー／ファイル一覧から
    /// UI スレッドで同期的に来るので、ここでもそのまま同期で当てる。移動が失敗したら、当てた編集を
    /// その1手だけ取り消す（Ctrl+Z の WorkspaceEdit 履歴からも降ろす）。</summary>
    internal void AttachFileMoveParticipant(sk0ya.Loomo.App.Services.LspFileMoveParticipant participant) {
        _fileMoves = participant;
        object? applied = null;
        participant.Attach(
            edit => {
                var outcome = ApplyLspWorkspaceEdit(edit.Changes, edit.DocumentVersions, edit.FileOperations);
                applied = outcome.HistoryEntry;
                return outcome.Error;
            },
            revert: () => {
                if (applied is not { } entry)
                    return null;   // 記録するものが無かった＝戻すものも無い
                applied = null;
                return _workspaceEditTransactions.Revert(entry, _editorTabs, EditorPathMatches);
            });
    }

    private void AddRefactorMenuItems(ContextMenu menu, VimEditorControl? control)
    {
        if (RefactoringActionsMenu.BuildMenuItem(control) is { } item)
            menu.Items.Add(item);
    }

    /// <summary>選ばれたリファクタリングを適用する。未解決なら解決し、コマンド型なら実行する。</summary>
    private Task ApplyRefactoringAsync(VimEditorControl control, RefactoringItem item)
        => RefactoringActionCoordinator.ApplyAsync(
            control.LspDocument,
            item,
            edit => ApplyLspWorkspaceEdit(edit.Changes, edit.DocumentVersions, edit.FileOperations,
                expectedTexts: edit.ExpectedTexts),
            ShowRefactorStatus);

    /// <summary>サーバー起点の <c>workspace/applyEdit</c>。<b>LSP の読み取りスレッドで発火し、
    /// ここが戻るまでサーバーは応答を待って止まっている</b>ので、UI スレッドへは同期的に入る
    /// （呼び出し元の UI は LSP 呼び出しを await 中＝ブロックしていないので、これで詰まらない）。</summary>
    private void OnLspServerApplyEditRequested(object? sender, LspApplyEditEventArgs e)
        => LspApplyEdit.Handle(sender, e);

    private void ShowRefactorStatus(string message)
        => EditorSharedStatusBar?.UpdateStatus(message);

    /// <summary>コマンドの実効キー表記（利用者の割当を優先し、無ければカタログの既定、
    /// どちらも無ければ空文字＝キー表記の欄を出さない）。</summary>
    private string GestureFor(string commandId)
        => _keybindings.Describe(commandId) is { Length: > 0 } effective
            ? effective
            : CommandCatalog.Find(commandId)?.DefaultBinding ?? "";
}
