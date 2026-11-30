namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: <see cref="SaveFormattingFeature"/> を組み立てる。</summary>
public partial class ShellWindow {
    private SaveFormattingFeature? _saveFormattingFeature;
    private SaveFormattingFeature SaveFormatting => _saveFormattingFeature ??= new SaveFormattingFeature(_settings, _csharpEditorConfig, () => CSharpRefactoring);
}
