namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: <see cref="HoverInfoFeature"/> を組み立てる。</summary>
public partial class ShellWindow {
    private HoverInfoFeature? _hoverInfo;
    private HoverInfoFeature HoverInfo => _hoverInfo ??= new HoverInfoFeature(_solutionModel, _tabs, this);
}
