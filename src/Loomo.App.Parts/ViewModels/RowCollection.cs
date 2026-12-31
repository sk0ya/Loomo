using System.Collections.ObjectModel;
using System.Collections.Specialized;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>
/// 中身を丸ごと差し替えるときに、変更の知らせを 1 回（Reset）だけ出す。
/// 1 行ずつ Add すると数千行のファイルで知らせが数千回飛び、そのたびに UI スレッドで受け手が走る。
/// </summary>
public sealed class RowCollection<T> : ObservableCollection<T>
{
    /// <summary>中身を <paramref name="rows"/> に置き換え、知らせは Reset を 1 回だけ出す。</summary>
    public void ReplaceAll(IEnumerable<T> rows)
    {
        CheckReentrancy();
        Items.Clear();
        foreach (var row in rows)
            Items.Add(row);
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }

    /// <summary>中身が同じなら触らない（更新で選択・開閉・スクロールを壊さない）。</summary>
    public void ReplaceIfChanged(IReadOnlyList<T> rows)
    {
        if (Count != rows.Count || !this.SequenceEqual(rows))
            ReplaceAll(rows);
    }
}
