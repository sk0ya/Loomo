namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: <see cref="QuickFixFeature"/> を組み立てる。</summary>
public partial class ShellWindow {
    private QuickFixFeature? _quickFixFeature;
    private QuickFixFeature QuickFix => _quickFixFeature ??= new QuickFixFeature(_keybindings, _tabs, _lspWorkspace, _lspManagement, this, this);
}
