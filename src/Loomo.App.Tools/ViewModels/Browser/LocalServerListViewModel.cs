using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using sk0ya.Loomo.App.Services;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>新しいタブに並べる、動いているローカルのサーバー（§41.15）。</summary>
public sealed partial class LocalServerListViewModel : ObservableObject
{
    public ObservableCollection<LocalServerRowViewModel> Rows { get; } = new();

    /// <summary>一覧を出しているか（新しいタブを見ていて、動いているものがある）。</summary>
    [ObservableProperty] private bool _isShown;

    /// <summary>行を選んだ（開く URL）。</summary>
    public event Action<string>? OpenRequested;

    /// <summary>↓↑ で選んだ行（見える所まで送る合図）。</summary>
    public event Action<LocalServerRowViewModel>? SelectionMoved;

    public LocalServerRowViewModel? Selected => Rows.FirstOrDefault(r => r.IsSelected);

    /// <summary>調べ直した結果に揃える。残っている行は同じものを使い、選択を保つ。</summary>
    public void Apply(IReadOnlyList<LocalServer> servers)
    {
        for (var i = Rows.Count - 1; i >= 0; i--)
            if (servers.All(s => s.Url != Rows[i].Url))
                Rows.RemoveAt(i);
        for (var i = 0; i < servers.Count; i++)
        {
            var at = -1;
            for (var j = i; j < Rows.Count && at < 0; j++)
                if (Rows[j].Url == servers[i].Url)
                    at = j;
            if (at < 0)
                Rows.Insert(i, new LocalServerRowViewModel(servers[i].Url, servers[i].Address));
            else if (at != i)
                Rows.Move(at, i);
            Rows[i].Detail = servers[i].Detail;
        }
    }

    /// <summary>アドレス欄の ↓↑。端で止まり、先頭から ↑ で選択を外す（欄へ戻る）。</summary>
    public void Move(int delta)
    {
        if (Rows.Count == 0)
            return;
        var current = Selected is { } selected ? Rows.IndexOf(selected) : -1;
        var next = Math.Clamp(current + delta, -1, Rows.Count - 1);
        for (var i = 0; i < Rows.Count; i++)
            Rows[i].IsSelected = i == next;
        if (Selected is { } moved)
            SelectionMoved?.Invoke(moved);
    }

    public void ClearSelection()
    {
        foreach (var row in Rows)
            row.IsSelected = false;
    }

    [RelayCommand]
    private void Open(LocalServerRowViewModel? row)
    {
        if (row is not null)
            OpenRequested?.Invoke(row.Url);
    }
}

public sealed partial class LocalServerRowViewModel(string url, string address) : ObservableObject
{
    public string Url { get; } = url;
    public string Address { get; } = address;
    [ObservableProperty] private string _detail = "";
    [ObservableProperty] private bool _isSelected;
}
