namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: <see cref="EncodingInspectionFeature"/> を組み立てる。</summary>
public partial class ShellWindow {
    private EncodingInspectionFeature? _encodingInspection;
    private EncodingInspectionFeature EncodingInspection => _encodingInspection ??= new EncodingInspectionFeature(_tabs, Palette, this, this);
}
