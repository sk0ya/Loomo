namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: <see cref="KeyChordHintFeature"/> を組み立てる。</summary>
public partial class ShellWindow {
    private KeyChordHintFeature? _keyChordHintFeature;
    private KeyChordHintFeature KeyChordHints => _keyChordHintFeature ??= new KeyChordHintFeature(() => _keyboard, KeyChordHint, KeyChordHintHeader, KeyChordHintRows, this);
}
