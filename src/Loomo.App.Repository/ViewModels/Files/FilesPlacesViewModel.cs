using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using sk0ya.Loomo.App.Services;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>箱のファイル一覧の左に常に出す「場所」（ワークスペース・ピン留め・クイックアクセス・PC）。</summary>
public sealed class FilesPlacesViewModel(IFilePlacesProvider outside, IEnumerable<string> collapsed, Action<List<string>> saveCollapsed)
{
    private readonly HashSet<string> _collapsed = new(collapsed, StringComparer.Ordinal);
    private (IReadOnlyList<FilesTab> Workspaces, FilesPlacesSource? Current) _shown = ([], null);
    private IReadOnlyList<FilesPlace> _quickAccess = [], _drives = [];

    public ObservableCollection<FilesPlaceGroup> Groups { get; } = [];

    /// <summary>並べ直す。中身の変わらない見出しは触らない（出したままなので、スクロールと焦点を壊さない）。</summary>
    internal void Show(IReadOnlyList<FilesTab> workspaces, FilesPlacesSource? current)
    {
        _shown = (workspaces, current);
        var next = FilesPlaces.Build(workspaces, current, _quickAccess, _drives);
        foreach (var gone in Groups.Where(g => next.All(n => n.Name != g.Name)).ToList())
        {
            gone.PropertyChanged -= OnGroupChanged;
            Groups.Remove(gone);
        }
        for (var i = 0; i < next.Count; i++)
        {
            if (Groups.ElementAtOrDefault(i) is { } same && same.Name == next[i].Name)
            {
                if (!same.Items.SequenceEqual(next[i].Items))
                    same.Items = next[i].Items;
                continue;
            }
            next[i].IsExpanded = !_collapsed.Contains(next[i].Name);
            next[i].PropertyChanged += OnGroupChanged;
            Groups.Insert(i, next[i]);
        }
    }

    /// <summary>クイックアクセスとドライブを読む。Explorer への照会は数秒かかることがあるので、専用のスレッドで。</summary>
    public async Task LoadOutsideAsync(bool fresh = false)
    {
        if (fresh)
            (outside as IQuickAccessCacheInvalidator)?.InvalidateQuickAccessCache();
        (_quickAccess, _drives) = await WindowsQuickAccessService.RunOnStaAsync(() => (outside.QuickAccess(), outside.Drives()));
        Show(_shown.Workspaces, _shown.Current);
    }

    private void OnGroupChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not FilesPlaceGroup group || e.PropertyName != nameof(FilesPlaceGroup.IsExpanded))
            return;
        if (group.IsExpanded ? _collapsed.Remove(group.Name) : _collapsed.Add(group.Name))
            saveCollapsed([.. _collapsed.Order(StringComparer.Ordinal)]);
    }
}
