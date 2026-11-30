namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: <see cref="CodeActionBulbFeature"/> を組み立てる。</summary>
public partial class ShellWindow {
    private CodeActionBulbFeature? _codeActionBulbFeature;
    private CodeActionBulbFeature CodeActionBulb => _codeActionBulbFeature ??= new CodeActionBulbFeature(_lspManagement);
}
