namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: <see cref="CSharpBulkCleanupFeature"/> を組み立てる。</summary>
public partial class ShellWindow {
    private CSharpBulkCleanupFeature? _cSharpBulkCleanupFeature;
    private CSharpBulkCleanupFeature BulkCleanup => _cSharpBulkCleanupFeature ??= new CSharpBulkCleanupFeature(_tabs, _solutionModel, this, this, this);
}
