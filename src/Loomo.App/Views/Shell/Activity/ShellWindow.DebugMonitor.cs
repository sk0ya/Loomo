namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: <see cref="DebugMonitorFeature"/> を組み立てる。</summary>
public partial class ShellWindow {
    private DebugMonitorFeature? _debugMonitorFeature;
    private DebugMonitorFeature DebugMonitor => _debugMonitorFeature ??= new DebugMonitorFeature(Running, _vm);
}
