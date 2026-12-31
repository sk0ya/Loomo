namespace sk0ya.Loomo.App.Views;

/// <summary>箱の帯から開く Grabble の窓の面（§26.11）。見出しの下にページを置く。</summary>
public partial class GrabbleBoardView : UserControl
{
    private readonly GrabblePaneView _page;

    internal GrabbleBoardView(GrabbleFeature feature)
    {
        InitializeComponent();
        Host.Content = _page = new GrabblePaneView(feature);
        _page.CloseRequested += () => CloseRequested?.Invoke();
    }

    public event Action? CloseRequested;

    public void SetWorkspace(Guid? workspace) => _page.SetWorkspace(workspace);

    /// <summary>窓を出した直後は、まだ並べ終えていない。</summary>
    public void FocusPage() => Dispatcher.BeginInvoke(DispatcherPriority.Input, _page.FocusPage);

    private void OnClose(object sender, RoutedEventArgs e) => CloseRequested?.Invoke();
    private void OnReload(object sender, RoutedEventArgs e)
    {
        _page.Reload();
        _page.FocusPage();
    }
}
