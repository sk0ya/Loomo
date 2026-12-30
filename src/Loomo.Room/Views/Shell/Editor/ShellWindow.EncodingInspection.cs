namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: <see cref="EncodingInspectionFeature"/> を組み立てる。</summary>
public partial class ShellWindow {
    private EncodingInspectionFeature? _encodingInspection;
    private EncodingInspectionFeature EncodingInspection => _encodingInspection ??= new EncodingInspectionFeature(_tabs, Palette, this, this);
    private EditorCommandsFeature? _editorCommands;
    /// <summary>エディタの操作（並べ替え・インデント・表示の切り替え…、<see cref="EditorCommandCatalog"/>）。</summary>
    private EditorCommandsFeature EditorCommands => _editorCommands ??= new EditorCommandsFeature(_tabs, _vm.Settings, this, EncodingInspection);
}
