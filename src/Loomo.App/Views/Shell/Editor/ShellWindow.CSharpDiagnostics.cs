namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: <see cref="CSharpDiagnosticsFeature"/> を組み立てる。</summary>
public partial class ShellWindow {
    private CSharpDiagnosticsFeature? _cSharpDiagnosticsFeature;
    private CSharpDiagnosticsFeature CSharpDiagnostics => _cSharpDiagnosticsFeature ??= new CSharpDiagnosticsFeature(_styleCopDiagnostics, _compilerDiagnostics, _styleCopCodeFix, _tabs, _vm, _solutionModel, this);
}
