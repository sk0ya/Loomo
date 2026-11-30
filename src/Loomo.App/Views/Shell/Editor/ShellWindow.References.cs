namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: <see cref="ReferencesFeature"/> を組み立てる。</summary>
public partial class ShellWindow {
    private ReferencesFeature? _referencesFeature;
    private ReferencesFeature References => _referencesFeature ??= new ReferencesFeature(PaneHost, ReferencesPopup, ReferencesPopupTitle, ReferencesPopupPeek, ReferencesPopupList, _tabs, _workspace, _solutionModel, this, this, this);
}
