namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: <see cref="CSharpSolutionActionsFeature"/> を組み立てる。</summary>
public partial class ShellWindow {
    private CSharpSolutionActionsFeature? _cSharpSolutionActionsFeature;
    private CSharpSolutionActionsFeature SolutionActions => _cSharpSolutionActionsFeature ??= new CSharpSolutionActionsFeature(BulkCleanup, FixAll, _vm, _terminal, _solutionModel, this);
}
