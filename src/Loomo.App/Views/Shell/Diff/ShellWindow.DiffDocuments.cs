namespace sk0ya.Loomo.App.Views;

/// <summary>
/// ShellWindow: Diff の右側で編集する作業ツリーのファイルの持ち主を Editor ペインにする（§24.16）。
/// 右側は Editor のタブの本文を映して一緒に編集するだけで、ファイルは持たない——同じファイルを
/// 別々のバッファで持つと、片方の保存がもう片方に届かず、Diff を閉じるたびに「保存しますか」と聞く羽目になる。
/// </summary>
public partial class ShellWindow : IDiffWorkingDocuments {
    /// <summary>Editor のタブの文書に起きたことのうち、BufferChanged では届かないもの（読み込み・保存・閉じる）。</summary>
    private readonly EditorDocumentEvents _editorDocumentEvents = new();
    /// <summary>Diff の右側・抜粋タブが本文を借りる先（エディタのタブ）。実装は下の明示的な実装。</summary>
    private IDiffWorkingDocuments DiffWorkingDocuments => this;

    /// <summary>
    /// Diff の左右並びで本文を出すエディタ。構文の登録（C# の色分け）・右クリックの見出し・Vim の有無は
    /// エディタペインと揃えるが、<b>LSP は渡さない</b>——CodeLens やインレイヒントは表示行を足し引きするので、
    /// 左右の行の揃いが崩れる。
    /// </summary>
    private VimEditorControl CreateDiffEditorControl() =>
        new(new VimEditorControlOptions {
            EngineServices = _editorEngineServices,
            ContextMenuLabels = Services.EditorMenuLabels.Japanese,
        }) { VimEnabled = _settings.Vim.Enabled };

    private void ApplyDiffEditorAppearance(VimEditorControl control) {
        control.VimEnabled = _settings.Vim.Enabled;   // 共有ステータスバーを出すかどうかもこれで決まる
        _appearance.ApplyEditorOptions(control);
        // 差分は左右で行をそろえて読む：パンくずと見出し行は出さない（設定の再適用でも戻さない）。
        control.ExecuteCommand("set nobreadcrumb");
        control.ExecuteCommand("set nostickylines");
        _appearance.ApplyEditorAppearance(control);
    }

    // ── IDiffWorkingDocuments：本文の持ち主はエディタのタブ ──

    EditorDocumentEvents IDiffWorkingDocuments.Events => _editorDocumentEvents;

    VimEditorControl? IDiffWorkingDocuments.Find(string path) {
        // 復元待ち（未実体化）のタブも対象：未保存の本文を抱えていることがあるので、実体化して映す。
        var tab = _editorTabs.FirstOrDefault(t => FilePathRelations.AreEqual(t.PeekFilePath, path));
        return tab?.Control is { IsVirtualDocument: false } control ? control : null;
    }

    VimEditorControl? IDiffWorkingDocuments.Open(string path) {
        // 切替の途中はタブ集合がまだ前のワークスペースを指している（WorkspaceTransitionGate）。
        if (_workspaceTransition.IsSwitching || !File.Exists(path))
            return null;
        path = Path.GetFullPath(path);
        var tab = CreateEditorTab();
        _editorTabs.Add(tab);
        _vm.Tabs.AddEditorTab(tab.Id, path, false, false);
        LoadEditorFile(tab.Control, path);
        // 前面には出さない。ただ Editor ペインにタブが1つも無かったなら、これを選んでおく
        // （アクティブの無いペインにタブだけ増えると、帯に出ても中身が空になる）。
        if (_activeEditorTab is null)
            ActivateEditorTab(tab.Id, focusView: false);
        UpdateEditorTab(tab);
        SaveActiveWorkspaceSnapshot();
        return tab.Control;
    }

    async Task IDiffWorkingDocuments.SaveAsync(VimEditorControl document) {
        await _editor.SaveFileAsync(document);
        if (_editorTabs.FirstOrDefault(t => t.IsRealized && ReferenceEquals(t.Control, document)) is { } tab)
            UpdateEditorTab(tab);
    }

    bool IDiffWorkingDocuments.IsOpen(VimEditorControl document)
        => _editorTabs.Any(t => t.IsRealized && ReferenceEquals(t.Control, document));
}
