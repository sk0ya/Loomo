namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: <see cref="CSharpFixAllFeature"/> を組み立てる。</summary>
public partial class ShellWindow {
    private CSharpFixAllFeature? _cSharpFixAllFeature;
    private CSharpFixAllFeature FixAll => _cSharpFixAllFeature ??= new CSharpFixAllFeature(BulkCleanup, _tabs, _lspWorkspace, _solutionModel, this, this);
}
