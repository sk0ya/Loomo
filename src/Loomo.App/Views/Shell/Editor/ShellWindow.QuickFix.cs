namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: <see cref="QuickFixFeature"/> を組み立てる。</summary>
public partial class ShellWindow {
    private QuickFixFeature? _quickFixFeature;
    private QuickFixFeature QuickFix => _quickFixFeature ??= new QuickFixFeature(CSharpDiagnostics, CSharpCommands, _keybindings, _tabs, _lspWorkspace, _solutionModel, _lspManagement, this, this);
}
