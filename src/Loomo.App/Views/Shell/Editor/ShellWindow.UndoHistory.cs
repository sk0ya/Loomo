namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: <see cref="UndoHistoryFeature"/> を組み立てる。</summary>
public partial class ShellWindow {
    private UndoHistoryFeature? _undoHistoryFeature;
    private UndoHistoryFeature UndoHistory => _undoHistoryFeature ??= new UndoHistoryFeature(_tabs, _settings);
}
