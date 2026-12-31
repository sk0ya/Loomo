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

    /// <summary>並びを <paramref name="wanted"/> にそろえる。残る行は同じものを使い、消えた・足した・動いた分だけ変える
    /// （差し替えると、選択と焦点と入力中の欄が失われる）。</summary>
    /// <param name="update">そろえたあとの 1 行ずつへ、新しい中身を写す。</param>
    public void MergeTo<TSource>(IReadOnlyList<TSource> wanted, Func<T, TSource, bool> same, Func<TSource, T> create,
        Action<T, TSource>? update = null)
    {
        for (var i = Count - 1; i >= 0; i--)
            if (!wanted.Any(source => same(this[i], source)))
                RemoveAt(i);
        for (var i = 0; i < wanted.Count; i++)
        {
            var at = i;
            while (at < Count && !same(this[at], wanted[i]))
                at++;
            if (at == Count)
                Insert(i, create(wanted[i]));
            else if (at != i)
                Move(at, i);
            update?.Invoke(this[i], wanted[i]);
        }
    }

    /// <inheritdoc cref="MergeTo{TSource}"/>
    public void MergeTo(IReadOnlyList<T> wanted) => MergeTo(wanted, EqualityComparer<T>.Default.Equals, row => row);
}
