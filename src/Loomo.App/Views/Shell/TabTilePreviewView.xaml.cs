namespace sk0ya.Loomo.App.Views;

/// <summary>タイル表示の見本（§24.131）。手順は <see cref="TabTileFeature"/>、ここは候補の選択と描き直しだけ。</summary>
public partial class TabTilePreviewView : UserControl, ITabTilePreviewView
{
    private TabTilePreview? _preview;
    private IReadOnlyList<TileChoiceItem> _items = [];

    public event Action<TabTileChoice>? Confirmed;
    public event Action<bool>? Canceled;
    public bool IsOpen => Visibility == Visibility.Visible;

    public TabTilePreviewView()
    {
        InitializeComponent();
        SizeChanged += (_, _) => ShowRegions();
        PreviewKeyDown += OnPreviewKey;
        IsKeyboardFocusWithinChanged += OnFocusWithinChanged;
    }

    public void Open(TabTilePreview preview)
    {
        _preview = preview;
        _items = preview.Choices.Select((choice, at) => new TileChoiceItem(choice) { IsSelected = at == 0 }).ToList();
        Choices.ItemsSource = _items;
        Visibility = Visibility.Visible;
        ShowRegions();
        Focus();
        // メニューから開くと、メニューが閉じるときに焦点が元の行へ戻る。その後でもう一度受け取る。
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => { if (IsOpen) Focus(); });
    }

    public void Close()
    {
        Visibility = Visibility.Collapsed;
        _preview = null;
        Choices.ItemsSource = null;
        Regions.ItemsSource = null;
    }

    private TabTileChoice? Selected => _items.FirstOrDefault(item => item.IsSelected)?.Choice;

    private void ShowRegions()
    {
        if (_preview is not { } preview || Selected is not { } choice)
            return;
        var rects = preview.RectsOf(choice);
        Regions.ItemsSource = preview.Tabs.Zip(rects, (tab, rect) => (tab, rect))
            .Select((entry, at) => new TilePreviewRegion(at + 1, entry.tab.Title, entry.rect)).ToList();
        PlaceBar(rects.Aggregate(Rect.Union));
    }

    /// <summary>帯は、並べる場所の下側の中央に置く（下や右の小さいペインでも、見ている所の近くに。はみ出すなら部屋の中へ寄せる）。</summary>
    private void PlaceBar(Rect tiles)
    {
        const double edge = 8, lift = 20;
        Bar.MaxWidth = Math.Max(0, ActualWidth - edge * 2);
        Bar.Margin = default;
        Bar.Measure(new Size(Bar.MaxWidth, double.PositiveInfinity));
        var size = Bar.DesiredSize;
        Bar.Margin = new Thickness(
            Math.Clamp(tiles.X + (tiles.Width - size.Width) / 2, edge, Math.Max(edge, ActualWidth - size.Width - edge)),
            Math.Clamp(tiles.Bottom - size.Height - lift, edge, Math.Max(edge, ActualHeight - size.Height - edge)), 0, 0);
    }

    private void OnChoiceChecked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TileChoiceItem picked })
            foreach (var item in _items)
                item.IsSelected = ReferenceEquals(item, picked);
        ShowRegions();
    }

    private void OnConfirmClick(object sender, RoutedEventArgs e) => Confirm();
    private void OnCancelClick(object sender, RoutedEventArgs e) => Canceled?.Invoke(true);

    private void Confirm()
    {
        if (Selected is { } choice)
            Confirmed?.Invoke(choice);
    }

    private void OnPreviewKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Left or Key.Up: Step(-1); break;
            case Key.Right or Key.Down: Step(+1); break;
            case Key.Enter when !CancelButton.IsKeyboardFocused: Confirm(); break;
            case Key.Escape: Canceled?.Invoke(true); break;
            default: return;
        }
        e.Handled = true;
    }

    private void Step(int direction)
    {
        if (_items.Count == 0)
            return;
        var at = _items.ToList().FindIndex(item => item.IsSelected);
        _items[(at + direction + _items.Count) % _items.Count].IsSelected = true;   // Checked がほかを外して描き直す
    }

    /// <summary>ほかの場所を押して離れたら、やめたものとして扱う（別の窓へ移っただけなら残す）。</summary>
    private void OnFocusWithinChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is true || !IsOpen)
            return;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () => {
            if (IsOpen && !IsKeyboardFocusWithin && Window.GetWindow(this) is { IsActive: true })
                Canceled?.Invoke(false);
        });
    }
}
