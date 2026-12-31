using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>ペイン（Terminal / Editor / Browser）のヘッダーに出すタブ（§21.4）。並びは TABS と同じ。
/// 何枚まで見せるか・どこから見せるかは、空いている幅で <see cref="Views.PaneHeaderTabPanel"/> が決める。</summary>
public sealed partial class PaneHeaderTabs : ObservableObject
{
    private readonly ICommand _activate;
    private readonly ICommand _close;

    /// <param name="move">並べ替えの頼み先（動かすタブ, 行き先に居るタブ）。</param>
    public PaneHeaderTabs(ICommand activate, ICommand close, Action<TabEntryViewModel, TabEntryViewModel> move)
    {
        _activate = activate;
        _close = close;
        MoveCommand = new RelayCommand<PaneHeaderTabMove>(m =>
        {
            if (m is not null && m.From != m.To && m.From >= 0 && m.To >= 0 && m.From < Items.Count && m.To < Items.Count)
                move(Items[m.From].Tab, Items[m.To].Tab);
        });
    }

    public ObservableCollection<PaneHeaderTabViewModel> Items { get; } = [];

    /// <summary>帯の中でのドラッグの並べ替え（パネルが落とした位置で呼ぶ）。</summary>
    public ICommand MoveCommand { get; }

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

    /// <summary>タブの増減・並び・見出しの変化を帯へ写す。変わっていない項目は作り直さない。</summary>
    internal void Refresh(IReadOnlyList<TabEntryViewModel> tabs)
    {
        for (var i = Items.Count - 1; i >= 0; i--)
            if (!tabs.Contains(Items[i].Tab))
                Items.RemoveAt(i);
        var sameNames = tabs
            .Where(t => t.FilePath is { Length: > 0 })
            .GroupBy(t => Path.GetFileName(t.FilePath!), StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1)
            .SelectMany(g => g)
            .ToHashSet();
        for (var i = 0; i < tabs.Count; i++)
        {
            var tab = tabs[i];
            var at = IndexOf(tab);
            if (at < 0)
                Items.Insert(i, new PaneHeaderTabViewModel(
                    tab, new RelayCommand(() => _activate.Execute(tab)), new RelayCommand(() => _close.Execute(tab))));
            else if (at != i)
                Items.Move(at, i);
            Items[i].Label = LabelOf(tab, sameNames.Contains(tab));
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

    /// <summary>同じ名前のファイルが開いているときだけ、フォルダー名を前に添える。</summary>
    private static string LabelOf(TabEntryViewModel tab, bool hasSameName)
    {
        if (tab.Title.Length == 0)
            return tab.BrowserDomain ?? "新しいタブ";
        if (!hasSameName)
            return tab.Title;
        var folder = Path.GetFileName(Path.GetDirectoryName(tab.FilePath));
        return string.IsNullOrEmpty(folder) ? tab.Title : $"{folder}/{tab.Title}";
    }
}

/// <summary>帯の並べ替え：<paramref name="From"/> 番目のタブを <paramref name="To"/> 番目へ。</summary>
public sealed record PaneHeaderTabMove(int From, int To);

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

    /// <summary>掴んで運んでいる（地を塗って、下を通る隣の文字と重ならないようにする）。</summary>
    [ObservableProperty] private bool _isDragged;

    /// <summary>省略される前の見出し。ファイルはフルパス。</summary>
    public string ToolTip => Tab.FilePath ?? Label;
}
