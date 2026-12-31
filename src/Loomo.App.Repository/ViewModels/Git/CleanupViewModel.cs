using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>片付けの 1 行（ブランチ・ワークツリー）。</summary>
public abstract partial class CleanupRowViewModel : ObservableObject
{
    [ObservableProperty] private bool _isChecked;
    [ObservableProperty] private bool _isCandidate;
    [ObservableProperty] private string _reasonText = "";

    public abstract bool CanClean { get; }
}

/// <summary>片付けの面：並べて、選んで、まとめて消す。消すのは呼び出し側（Git ペイン）。</summary>
public abstract partial class CleanupViewModel<TRow> : ObservableObject where TRow : CleanupRowViewModel
{
    protected CleanupViewModel(IEnumerable<TRow> rows)
    {
        Rows.ReplaceAll(rows);
        View = CollectionViewSource.GetDefaultView(Rows);
        // 候補だけのときも、印を付けた行は隠さない（選んだものが見えないまま消えるのを避ける）。
        View.Filter = o => !CandidatesOnly || o is TRow { IsCandidate: true } or TRow { IsChecked: true };
        foreach (var row in Rows)
            row.PropertyChanged += (_, e) =>
            {
                Refresh();
                if (e.PropertyName is nameof(CleanupRowViewModel.IsCandidate))
                    View.Refresh();
            };
        Refresh();
    }

    public RowCollection<TRow> Rows { get; } = [];

    /// <summary>並べる行（候補だけ／全部）。</summary>
    public ICollectionView View { get; }

    /// <summary>候補だけを出すか。</summary>
    [ObservableProperty] private bool _candidatesOnly = true;
    [ObservableProperty] private string _summary = "";
    [ObservableProperty] private bool _canRemove;

    partial void OnCandidatesOnlyChanged(bool value) => View.Refresh();

    public IEnumerable<TRow> Selected => Rows.Where(r => r.IsChecked && r.CanClean);

    /// <summary>実際に消すもの。</summary>
    public IReadOnlyList<TRow> ToRemove => Selected.Where(WillRemove).ToList();

    /// <summary>調べ終わった候補に印を付ける（最初に一度だけ）。</summary>
    public void PreselectCandidates()
    {
        foreach (var row in Rows)
            row.IsChecked = Preselects(row);
    }

    protected void Refresh()
    {
        var remove = ToRemove;
        Summary = Describe(remove, Selected.Count() - remove.Count);
        CanRemove = remove.Count > 0;
    }

    protected abstract bool WillRemove(TRow row);
    protected abstract bool Preselects(TRow row);
    protected abstract string Describe(IReadOnlyList<TRow> remove, int skipped);
}
