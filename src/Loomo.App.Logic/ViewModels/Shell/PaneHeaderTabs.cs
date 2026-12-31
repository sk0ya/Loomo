using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>ペイン（Terminal / Editor / Browser）のヘッダーに出す、最近使った数枚のタブ（§21.4）。
/// 全件は「▾」と TABS で見る。ここは見ているタブと、行き来している相手だけ。並びは TABS と同じなので、
/// 出ているタブを押しても場所は動かない。幅が足りないときに減らすのは <see cref="Views.PaneHeaderTabPanel"/>。</summary>
public sealed partial class PaneHeaderTabs : ObservableObject
{
    /// <summary>ヘッダーに出す上限。これより多いと、帯を見るより一覧を開くほうが早い。</summary>
    public const int MaxShown = 3;

    /// <summary>使った順を覚えておく数。ワークスペースを切り替えると行は作り直されるので、消えた ID もしばらく残す。</summary>
    private const int MemoryCapacity = 128;

    private readonly ICommand _activate;
    private readonly ICommand _close;
    private readonly List<Guid> _recent = [];

    public PaneHeaderTabs(ICommand activate, ICommand close)
    {
        _activate = activate;
        _close = close;
    }

    public ObservableCollection<PaneHeaderTabViewModel> Items { get; } = [];

    /// <summary>このペインのタブの総数。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OverflowLabel))]
    private int _total;

    /// <summary>実際に帯へ収まった枚数（パネルが書き込む。まだ測っていなければ 0）。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OverflowLabel))]
    private int _shownCount;

    /// <summary>「タブ一覧」のボタンの文字。帯に出ていないタブがあれば、その数を添える。</summary>
    public string OverflowLabel => ShownCount > 0 && Total > ShownCount ? $"+{Total - ShownCount} ▾" : "▾";

    /// <summary>タブの増減・切り替え・見出しの変化を帯へ写す。変わっていない項目は作り直さない。</summary>
    internal void Refresh(IReadOnlyList<TabEntryViewModel> tabs)
    {
        if (tabs.FirstOrDefault(t => t.IsActive) is { } active)
            Touch(active.Id);

        var chosen = Choose(tabs);
        for (var i = Items.Count - 1; i >= 0; i--)
            if (!chosen.Any(c => ReferenceEquals(c.Tab, Items[i].Tab)))
                Items.RemoveAt(i);
        for (var i = 0; i < chosen.Count; i++)
        {
            var (tab, rank) = chosen[i];
            var at = IndexOf(tab);
            if (at < 0)
                Items.Insert(i, new PaneHeaderTabViewModel(
                    tab, new RelayCommand(() => _activate.Execute(tab)), new RelayCommand(() => _close.Execute(tab))));
            else if (at != i)
                Items.Move(at, i);
            Items[i].Rank = rank;
            Items[i].Label = LabelOf(tab, chosen);
        }
        Total = tabs.Count;
    }

    private int IndexOf(TabEntryViewModel tab)
    {
        for (var i = 0; i < Items.Count; i++)
            if (ReferenceEquals(Items[i].Tab, tab))
                return i;
        return -1;
    }

    private void Touch(Guid id)
    {
        if (_recent.Count > 0 && _recent[0] == id)
            return;
        _recent.Remove(id);
        _recent.Insert(0, id);
        if (_recent.Count > MemoryCapacity)
            _recent.RemoveAt(_recent.Count - 1);
    }

    /// <summary>最近使った順に <see cref="MaxShown"/> 枚選び、元の並びで返す（Rank は使った順。0＝見ているタブ）。
    /// まだ使っていないタブは、その後ろに並び順で続ける。</summary>
    private List<(TabEntryViewModel Tab, int Rank)> Choose(IReadOnlyList<TabEntryViewModel> tabs)
        => tabs
            .Select((tab, index) => (Tab: tab, Index: index, Recent: _recent.IndexOf(tab.Id)))
            .OrderBy(t => t.Recent < 0 ? int.MaxValue : t.Recent)
            .Take(MaxShown)
            .Select((t, rank) => (t.Tab, t.Index, Rank: rank))
            .OrderBy(t => t.Index)
            .Select(t => (t.Tab, t.Rank))
            .ToList();

    /// <summary>同じ名前のファイルが並ぶときだけ、フォルダー名を前に添える。</summary>
    private static string LabelOf(TabEntryViewModel tab, List<(TabEntryViewModel Tab, int Rank)> shown)
    {
        if (tab.Title.Length == 0)
            return tab.BrowserDomain ?? "新しいタブ";
        if (tab.FilePath is not { Length: > 0 } path
            || !shown.Any(o => !ReferenceEquals(o.Tab, tab) && o.Tab.FilePath is { } other
                && string.Equals(Path.GetFileName(other), Path.GetFileName(path), StringComparison.OrdinalIgnoreCase)))
            return tab.Title;
        var folder = Path.GetFileName(Path.GetDirectoryName(path));
        return string.IsNullOrEmpty(folder) ? tab.Title : $"{folder}/{tab.Title}";
    }
}

/// <summary>ヘッダーの帯のタブ 1 枚。</summary>
public sealed partial class PaneHeaderTabViewModel : ObservableObject
{
    internal PaneHeaderTabViewModel(TabEntryViewModel tab, ICommand activate, ICommand close)
    {
        Tab = tab;
        ActivateCommand = activate;
        CloseCommand = close;
    }

    public TabEntryViewModel Tab { get; }
    public ICommand ActivateCommand { get; }
    public ICommand CloseCommand { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ToolTip))]
    private string _label = "";

    /// <summary>使った順（0＝見ているタブ）。幅が足りないときは大きいものから出さない。</summary>
    [ObservableProperty] private int _rank;

    /// <summary>省略される前の見出し。ファイルはフルパス。</summary>
    public string ToolTip => Tab.FilePath ?? Label;
}
