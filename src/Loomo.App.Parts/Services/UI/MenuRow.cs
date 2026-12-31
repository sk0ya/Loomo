using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// メニューの 1 項目：名前・使える条件・押したときの処理を 1 か所に書く。メニューは開くたびにこの並びから作るので、
/// 出す・出さないは並びを作るときの <c>if</c> で済む（<c>null</c> の項目は出さない）。
/// </summary>
internal sealed record MenuRow(string Header, Func<Task>? Run, params MenuRow?[] Items)
{
    public MenuRow(string header, Action run) : this(header, () => { run(); return Task.CompletedTask; }) { }

    /// <summary>下位メニューを持つ項目。</summary>
    public static MenuRow Group(string header, params MenuRow?[] items) => new(header, (Func<Task>?)null, items);

    /// <summary>区切り線。先頭・末尾・続けて並んだものは、作るときに落とす。</summary>
    public static readonly MenuRow Separator = new("", (Func<Task>?)null);

    public bool Enabled { get; init; } = true;
    public bool Bold { get; init; }
    public bool Checked { get; init; }
    public string? Gesture { get; init; }
    public string? ToolTip { get; init; }

    /// <summary>調べ終わるまで分からない項目。先にメニューを出し、分かった時点でまだ開いていれば、この位置へ足す。</summary>
    public static MenuRow Later(Func<Task<MenuRow?[]>> rows) => new("", (Func<Task>?)null) { _later = rows };

    private Func<Task<MenuRow?[]>>? _later;

    /// <summary>右クリック（と Shift+F10）で、そのときの <paramref name="rows"/> から作ったメニューを出す。並びが空なら出さない。
    /// <paramref name="onClick"/> を渡したボタンは、押しても同じメニューをその位置に開く。</summary>
    public static void Attach(FrameworkElement element, Func<IEnumerable<MenuRow?>> rows, PlacementMode? onClick = null)
    {
        var menu = Attach(element, _ => rows());
        if (onClick is { } placement && element is ButtonBase button)
            button.Click += (_, _) =>
            {
                menu.PlacementTarget = button;
                menu.Placement = placement;
                menu.IsOpen = Fill(menu, rows());
            };
    }

    /// <summary>開いた場所（<see cref="ContextMenuEventArgs"/>）で並びが変わるもの。</summary>
    public static ContextMenu Attach(FrameworkElement element, Func<ContextMenuEventArgs, IEnumerable<MenuRow?>> rows)
    {
        var menu = element.ContextMenu = new ContextMenu();
        element.ContextMenuOpening += (_, e) =>
        {
            if (!OpensInnerMenu(e.OriginalSource as DependencyObject, element))
                e.Handled |= !Fill(menu, rows(e));
        };
        return menu;
    }

    /// <summary>中の部品が自分のメニューを持つ（一覧の列の見出しなど）。こちらの並びが空でも、それを止めない。</summary>
    private static bool OpensInnerMenu(DependencyObject? source, FrameworkElement element)
    {
        for (; source is not null && source != element;
             source = source is Visual ? VisualTreeHelper.GetParent(source) : LogicalTreeHelper.GetParent(source))
            if (source is FrameworkElement { ContextMenu: not null })
                return true;
        return false;
    }

    /// <summary>メニューの中身を並びどおりに作り直す。1 つも無ければ false。</summary>
    public static bool Fill(ItemsControl menu, IEnumerable<MenuRow?> rows)
    {
        menu.Items.Clear();
        var separate = false;
        foreach (var row in rows)
        {
            if (row is null)
                continue;
            if (ReferenceEquals(row, Separator))
            {
                separate = menu.Items.Count > 0;
                continue;
            }
            // 中身の無い下位メニューは出さない。
            if (row is { Run: null, _later: null } && row.Items.All(item => item is null || ReferenceEquals(item, Separator)))
                continue;
            if (separate)
                menu.Items.Add(new Separator());
            separate = false;
            menu.Items.Add(row.Create());
        }
        return menu.Items.Count > 0;
    }

    private MenuItem Create()
    {
        var item = new MenuItem
        {
            Header = Header, IsEnabled = Enabled, IsChecked = Checked, InputGestureText = Gesture ?? "", ToolTip = ToolTip,
        };
        if (_later is not null)
        {
            item.Visibility = Visibility.Collapsed;
            AddLater(item, _later);
            return item;
        }
        if (Bold)
            item.FontWeight = FontWeights.SemiBold;
        if (Run is { } run)
            item.Click += async (_, _) => await run();
        Fill(item, Items);
        // 中身がまだ分からない項目だけなら、足すものが見つかるまで親も出さない。
        if (Items.Length > 0 && !item.Items.OfType<MenuItem>().Any(child => child.Visibility == Visibility.Visible))
            item.Visibility = Visibility.Collapsed;
        return item;
    }

    private static async void AddLater(MenuItem place, Func<Task<MenuRow?[]>> rows)
    {
        var found = await rows();
        if (place.Parent is not ItemsControl parent)
            return; // もう閉じて作り直された
        var at = parent.Items.IndexOf(place);
        foreach (var row in found)
            if (row is not null)
                parent.Items.Insert(++at, row.Create());
        if (parent is MenuItem && parent.Items.Count > 1)
            parent.Visibility = Visibility.Visible;
    }
}
