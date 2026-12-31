using CommunityToolkit.Mvvm.ComponentModel;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>箱のタイトルバーに出し入れできる項目 1 つ。</summary>
public sealed class TitleBarItem(string id, string label, TitleBarViewModel owner) : ObservableObject
{
    public string Id => id;
    public string Label => label;

    /// <summary>タイトルバーに出すか（右クリックメニューと設定画面の ☑）。</summary>
    public bool IsShown
    {
        get => !owner.IsHidden(id);
        set => owner.SetShown(id, value);
    }

    internal void Refresh() => OnPropertyChanged(nameof(IsShown));
}

/// <summary>箱のタイトルバーの項目の出し入れと並び（§21.6.3）。ワークスペースのタブを挟んで左と右に分かれる。
/// メニュー・タブ・＋・窓のボタンは無いと操作できなくなるので、ここには含めない。</summary>
public sealed class TitleBarViewModel : ObservableObject
{
    public const string Running = "running", WorkItems = "workitems", Files = "files", Grabble = "grabble", Search = "search", Tile = "tile";

    private static readonly string[] DefaultLeft = [Running, WorkItems, Files, Grabble], DefaultRight = [Search, Tile];

    private readonly LoomoSettings _settings;
    private readonly SettingsStore? _store;

    public TitleBarViewModel(LoomoSettings settings, SettingsStore? store = null)
    {
        (_settings, _store) = (settings, store);
        Items =
        [
            new(Running, "動いているもの", this),
            new(WorkItems, "自分の Work Items", this),
            new(Files, "ファイル一覧", this),
            new(Grabble, "Grabble", this),
            new(Search, "検索", this),
            new(Tile, "左右に並べる", this),
        ];
        Arrange();
    }

    public IReadOnlyList<TitleBarItem> Items { get; }

    /// <summary>タブの左・右に並ぶ項目の ID（隠しているものも含む）。</summary>
    public IReadOnlyList<string> Left { get; private set; } = [];
    public IReadOnlyList<string> Right { get; private set; } = [];

    /// <summary>タブの左・右に出している項目（設定画面の、タイトルバーに見立てた列）。「左右に並べる」は、いま帯に出ていなくても含める。</summary>
    public IReadOnlyList<TitleBarItem> ShownLeft => Shown(Left);
    public IReadOnlyList<TitleBarItem> ShownRight => Shown(Right);

    private IReadOnlyList<TitleBarItem> Shown(IEnumerable<string> ids) => ids.Where(id => !IsHidden(id)).Select(id => Items.First(i => i.Id == id)).ToList();

    /// <summary>Grabble の窓の大きさ（部屋を並べる区画に対する割合）。</summary>
    public (double Width, double Height) GrabbleSize => (Share(_settings.TitleBar.GrabbleWidth, 0.5), Share(_settings.TitleBar.GrabbleHeight, 0.7));

    public void ResizeGrabble(double width, double height)
    {
        (_settings.TitleBar.GrabbleWidth, _settings.TitleBar.GrabbleHeight) = (Share(width, 0.5), Share(height, 0.7));
        _store?.Save(_settings);
    }

    private static double Share(double value, double fallback) => double.IsFinite(value) ? Math.Clamp(value, 0.2, 1) : fallback;

    /// <summary>並びか出し入れが変わった。</summary>
    public event Action? Changed;

    internal bool IsHidden(string id) => _settings.TitleBar.Hidden.Contains(id);

    internal void SetShown(string id, bool shown)
    {
        if (shown != IsHidden(id))
            return;
        if (shown)
            _settings.TitleBar.Hidden.Remove(id);
        else
            _settings.TitleBar.Hidden.Add(id);
        Save();
    }

    /// <summary>左（-1）か右（1）へ 1 つ動かす。タブを挟んだ反対側へも移る。見えていない項目は飛び越える。</summary>
    /// <param name="isVisible">いま帯に見えているか（「左右に並べる」のように、出す設定でも見えないことがある）。</param>
    public void Move(string id, int step, Func<string, bool> isVisible)
    {
        if (Target(id, step, isVisible) is not { } moved)
            return;
        (_settings.TitleBar.Left, _settings.TitleBar.Right) = (moved.Left, moved.Right);
        Save();
    }

    public bool CanMove(string id, int step, Func<string, bool> isVisible) => Target(id, step, isVisible) is not null;

    /// <summary>ドラッグで置く。隠していた項目なら、その場所に出す。</summary>
    /// <param name="before">この項目の手前に置く。null なら、その側の末尾。</param>
    public void Place(string id, bool right, string? before)
    {
        if (id == before)
            return;
        List<string> line = [.. Left, Tabs, .. Right];
        if (!line.Remove(id))
            return;
        var at = before is not null ? line.IndexOf(before) : right ? line.Count : line.IndexOf(Tabs);
        if (at < 0)
            return;
        line.Insert(at, id);
        var tabs = line.IndexOf(Tabs);
        (_settings.TitleBar.Left, _settings.TitleBar.Right) = (line[..tabs], line[(tabs + 1)..]);
        _settings.TitleBar.Hidden.Remove(id);
        Save();
    }

    private const string Tabs = "";

    private (List<string> Left, List<string> Right)? Target(string id, int step, Func<string, bool> isVisible)
    {
        List<string> line = [.. Left, Tabs, .. Right];
        var from = line.IndexOf(id);
        if (from < 0)
            return null;
        var to = from + step;
        while (to >= 0 && to < line.Count && line[to] != Tabs && !isVisible(line[to]))
            to += step;
        if (to < 0 || to >= line.Count)
            return null;
        line.RemoveAt(from);
        line.Insert(to, id);
        var tabs = line.IndexOf(Tabs);
        return (line[..tabs], line[(tabs + 1)..]);
    }

    /// <summary>設定が外（ほかの箱）で変わった。</summary>
    public void TakeIn()
    {
        Arrange();
        foreach (var item in Items)
            item.Refresh();
        OnPropertyChanged(nameof(ShownLeft));
        OnPropertyChanged(nameof(ShownRight));
        Changed?.Invoke();
    }

    /// <summary>保存された並びに、知らない ID を捨て、まだ載っていない項目を既定の側の末尾へ足す。</summary>
    private void Arrange()
    {
        var placed = new HashSet<string>();
        List<string> Known(IEnumerable<string> ids) => ids.Where(id => Items.Any(i => i.Id == id) && placed.Add(id)).ToList();
        var left = Known(_settings.TitleBar.Left);
        var right = Known(_settings.TitleBar.Right);
        left.AddRange(Known(DefaultLeft));
        right.AddRange(Known(DefaultRight));
        (Left, Right) = (left, right);
    }

    private void Save()
    {
        _store?.Save(_settings);
        TakeIn();
    }
}
