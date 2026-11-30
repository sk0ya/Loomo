namespace sk0ya.Loomo.App.Services;

/// <summary>EditorSupport のアウトライン表示を作り、行・ファイル・LSP操作を結び付ける。
/// 表示面そのもの（Views.CodeOutlineView）は <paramref name="createView"/> が作る——このアセンブリはビューを知らない。</summary>
internal sealed class EditorSupportOutlinePresenter(
    EditorSupportController controller,
    Func<ICodeOutlineView> createView,
    Action<int?, int, bool> focusSource,
    Func<string, int, int, bool, Task> openPath,
    Action installLsp,
    Action openLspSettings,
    Action<string> openDocs)
{
    public ICodeOutlineView EnsureView()
    {
        if (controller.OutlineView is { } existing)
            return existing;

        var view = createView();
        view.SourceLocationActivated += (_, e) =>
            focusSource(e.Line1 > 0 ? e.Line1 : null, e.Column0, true);
        view.FileLocationActivated += (_, e) =>
            _ = openPath(e.Path, e.Line1, e.Column0 + 1, true);
        view.InstallRequested += (_, _) => installLsp();
        view.OpenLspSettingsRequested += (_, _) => openLspSettings();
        view.OpenDocsRequested += (_, url) => openDocs(url);
        controller.OutlineView = view;
        return view;
    }
}
