namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: <see cref="UntitledLanguageFeature"/> を組み立てる。</summary>
public partial class ShellWindow {
    private UntitledLanguageFeature? _untitledLanguageFeature;
    private UntitledLanguageFeature UntitledLanguage => _untitledLanguageFeature ??= new UntitledLanguageFeature(this);
}
