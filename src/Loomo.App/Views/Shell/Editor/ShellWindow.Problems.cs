namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: <see cref="ProblemsFeature"/> を組み立てる。</summary>
public partial class ShellWindow {
    private ProblemsFeature? _problemsFeature;
    private ProblemsFeature Problems => _problemsFeature ??= new ProblemsFeature(Tasks, _tabs, _vm, _workspace, _lspWorkspace, CSharpDiagnostics, this, this, this);

    private void InitializeProblemsWiring() {
        Problems.InitializeProblemsWiring();
        GitHub.AttachToGitPane();
    }
}
