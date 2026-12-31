using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>リポジトリ一覧の1行（§40.8.2）。表示は印（<see cref="Chip"/>）に結び、並べ替えは読み込み済みの状態の数で。</summary>
/// <param name="DisplayPath">ワークスペースの中の位置（フォルダーが2つ以上ならフォルダー名を前置）。</param>
public sealed record RepositoryOverviewRow(GitRepositoryInfo Info, RepositoryChipViewModel Chip, string DisplayPath,
    GitRepositoryFileState? State, DateTime? LastFetchUtc)
{
    public string Name => Info.Name;
    public string Root => Info.Root;

    public string KindText => Info.Kind switch
    {
        GitRepositoryKind.LinkedWorktree => "ワークツリー",
        GitRepositoryKind.Submodule => "サブモジュール",
        _ => "",
    };

    public string LastFetchText => LastFetchUtc is { } at ? at.ToLocalTime().ToString("M/d HH:mm") : "—";
}

/// <summary>
/// ファイル一覧の「リポジトリ一覧」（§40.8.2）：全リポジトリを表で並べ、並べ替え・複数選択して fetch／pull をまとめて。
/// ファイル一覧は「集合を処理する」面（§26.10）なので、リポジトリの集合を扱う表はここに置く（Git セッションには置かない）。
/// 並べ替えの約束は §26.10 と同じ：同値は名前昇順（読み直すたびに並びが揺れない）、数は選んだ直後だけ降順から。
/// </summary>
public sealed partial class RepositoryOverviewViewModel(GitWorkspaceStatus status, GitRepositoryChips chips, IWorkspaceService workspace)
    : ObservableObject
{
    private readonly LatestRun _refresh = new();

    public RowCollection<RepositoryOverviewRow> Rows { get; } = new();

    /// <summary>並べ替えの列（Name／Branch／Ahead／Behind／Changes／Operation／LastFetch／Path）。</summary>
    [ObservableProperty] private string _sortKey = "Name";
    [ObservableProperty] private bool _sortDescending;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _message = "";

    /// <summary>行の Enter／ダブルクリック：そのリポジトリの根へ移る（カラムが受ける）。</summary>
    public event EventHandler<string>? OpenRequested;

    /// <summary>一覧を作り直す（一覧の作成・状態の読み込みは裏で）。</summary>
    public async Task RefreshAsync()
    {
        var run = _refresh.Next();
        var built = await Task.Run(() => status.Catalog.Repositories.Select(repository =>
        {
            GitRepositoryFileState? state;
            try { state = status.Load(repository.Root, fresh: false, CancellationToken.None); }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or ObjectDisposedException) { state = null; }
            return new RepositoryOverviewRow(repository, chips.For(repository.Root),
                workspace.ToDisplayPath(repository.Root), state, GitWorkspaceStatus.LastFetchUtc(repository.Root));
        }).ToList());
        if (run.IsCancellationRequested) return;
        Rows.ReplaceIfChanged(Sort(built, SortKey, SortDescending));
        Message = built.Count == 0 ? "ワークスペースに Git リポジトリがありません。" : "";
    }

    /// <summary>列の見出しを押した：同じ列なら向きを反転、別の列なら数・日時は降順から、文字は昇順から。</summary>
    public void SortBy(string key)
    {
        if (string.Equals(key, SortKey, StringComparison.Ordinal))
            SortDescending = !SortDescending;
        else
        {
            SortKey = key;
            SortDescending = key is "Ahead" or "Behind" or "Changes" or "LastFetch";
        }
        Rows.ReplaceIfChanged(Sort(Rows, SortKey, SortDescending));
    }

    public void Open(RepositoryOverviewRow? row)
    {
        if (row is not null)
            OpenRequested?.Invoke(this, row.Root);
    }

    /// <summary>選んだリポジトリで fetch（または pull）を順に。1 つずつ——同時に走らせると認証の問いや帯域が重なる。</summary>
    public async Task RunOnAsync(IReadOnlyList<RepositoryOverviewRow> rows, bool pull)
    {
        if (rows.Count == 0 || IsBusy) return;
        IsBusy = true;
        var failed = 0;
        try
        {
            for (var i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                Message = $"{row.Name} を{(pull ? "取り込み" : "取得")}中…（{i + 1}/{rows.Count}）";
                if (pull) await row.Chip.PullCommand.ExecuteAsync(null);
                else await row.Chip.FetchCommand.ExecuteAsync(null);
                if (row.Chip.LastError.Length > 0) failed++;
            }
            Message = failed == 0 ? $"{rows.Count} 件を{(pull ? "取り込み" : "取得")}ました。" : $"{failed} 件が失敗しました（✕ にエラー）。";
        }
        finally
        {
            IsBusy = false;
        }
        await RefreshAsync();
    }

    /// <summary>並べ替え（純関数・テスト用に internal）。同値は名前昇順。</summary>
    internal static IReadOnlyList<RepositoryOverviewRow> Sort(IReadOnlyList<RepositoryOverviewRow> rows, string key, bool descending)
    {
        object KeyOf(RepositoryOverviewRow row) => key switch
        {
            "Branch" => row.State?.Branch ?? "",
            "Ahead" => row.State?.Ahead ?? 0,
            "Behind" => row.State?.Behind ?? 0,
            "Changes" => row.State?.ChangedCount ?? 0,
            "Operation" => (int)(row.State?.Operation ?? GitRepositoryOperation.None),
            "LastFetch" => row.LastFetchUtc ?? DateTime.MinValue,
            "Path" => row.DisplayPath,
            _ => row.Name,
        };
        var keys = Comparer<object>.Create(StringComparer.OrdinalIgnoreCase.Compare);
        var ordered = descending ? rows.OrderByDescending(KeyOf, keys) : rows.OrderBy(KeyOf, keys);
        return ordered.ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.Root, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}
