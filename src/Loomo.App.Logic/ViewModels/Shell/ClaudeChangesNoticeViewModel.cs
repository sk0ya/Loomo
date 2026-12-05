using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using sk0ya.Loomo.Services.ClaudeCode;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>札の 1 行（§15.4.1）：会話で触った場所の 1 つ（リポジトリ・ワークツリー）か、git の外に書いたファイルのまとまり。</summary>
public sealed partial class ClaudeChangesPlace : ObservableObject
{
    public required string Name { get; init; }
    public required string Detail { get; init; }
    /// <summary>リポジトリなら範囲。git の外のまとまりなら null（<see cref="OutsideGitFiles"/> を見る）。</summary>
    public ClaudeWorkScope? Scope { get; init; }
    public IReadOnlyList<string> OutsideGitFiles { get; init; } = [];
    /// <summary>見せられる（フォルダーが在る）か。消したワークツリーなどは押せない行にする。</summary>
    public bool CanShow { get; init; } = true;
    public string ToolTip { get; init; } = "";

    /// <summary>この札から一度見た（続けてほかの行も見るので、どれを見たかを残す）。</summary>
    [ObservableProperty] private bool _viewed;
}

/// <summary>
/// ターミナルの札（§15.4）：そのタブの Claude の会話で変えたもの（会話全体）があれば、書いた時点とターンの終わりにターミナルの右上に出す。
/// 触った場所が 1 つなら「Claude が N ファイルを変更しました … 差分を見る」の 1 行、2 つ以上（別のリポジトリ・ワークツリー・
/// git の外）なら場所ごとの行を並べ、行ごとに差分を見られる（Diff は 1 つの場所ずつ・§15.4.1）。
/// 札はタブごとに 1 枚（読み直すたびに置き換わる）で、前に出ているタブの札だけを見せる。
/// 閉じるで消える（次の頼みごとでは消さない——中身は会話全体なので古くならない）。1 つだけの札は差分を見ても消える。フォーカスは取らない。UI スレッド専用。
/// </summary>
public sealed partial class ClaudeChangesNoticeViewModel : ObservableObject
{
    private sealed record Notice(string Message, string Detail, IReadOnlyList<ClaudeChangesPlace> Places);

    private readonly Dictionary<Guid, Notice> _byTab = new();
    private Guid? _activeTab;

    [ObservableProperty] private bool _isVisible;
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private string _detail = "";
    [ObservableProperty] private bool _isSingle;

    /// <summary>場所ごとの行（2 つ以上のとき）。</summary>
    public ObservableCollection<ClaudeChangesPlace> Places { get; } = new();

    /// <summary>「差分を見る」：この場所を Diff に出してほしい（2 つ目の引数は同じ会話のほかの場所）。</summary>
    public event Action<ClaudeChangesPlace, IReadOnlyList<ClaudeChangesPlace>>? ShowRequested;

    /// <summary>タブの札を置く（同じタブの前の札は置き換わる）。<paramref name="fileCounts"/> はリポジトリの根 → 変わったファイルの数。
    /// 見せるものが無ければ置かない。</summary>
    public void Post(Guid tab, ClaudeWorkPlaces places, IReadOnlyDictionary<string, int> fileCounts)
    {
        var rows = BuildPlaces(places, fileCounts);
        if (rows.Count == 0)
        {
            Dismiss(tab);
            return;
        }
        string message, detail;
        if (IsSinglePlace(rows) && rows[0].Scope is { } only)
        {
            var files = fileCounts.TryGetValue(only.RepositoryRoot, out var n) ? n : 0;
            message = files > 0 ? $"Claude が {files} ファイルを変更しました（{rows[0].Name}）" : $"Claude が変更しました（{rows[0].Name}）";
            detail = only.SessionCommits.Count > 0 ? $"この会話のコミット {only.SessionCommits.Count} 件と作業中の変更" : "作業中の変更（まだコミットしていません）";
        }
        else if (rows.Count == 1 && !rows[0].CanShow)
        {
            message = "Claude が変更しました";   // 場所の名前と理由は下の行に出る
            detail = "差分を見られる場所がありません";
        }
        else
        {
            message = $"Claude が {rows.Count} か所で変更しました";
            detail = "場所ごとに差分を見られます";
        }
        _byTab[tab] = new Notice(message, detail, rows);
        Refresh();
    }

    /// <summary>行を組む：変わったもの・コミットがあるリポジトリと、消えた場所（押せない行）、git の外のまとまり。</summary>
    internal static List<ClaudeChangesPlace> BuildPlaces(ClaudeWorkPlaces places, IReadOnlyDictionary<string, int> fileCounts)
    {
        var rows = new List<ClaudeChangesPlace>();
        foreach (var scope in places.Repositories)
        {
            if (scope.Unborn)
            {
                rows.Add(new ClaudeChangesPlace
                {
                    Name = PlaceName(scope), Detail = "コミットがまだありません", Scope = scope, CanShow = false,
                    ToolTip = $"{scope.RepositoryRoot}{Environment.NewLine}まだ 1 つもコミットが無いので、比べる元がありません。最初のコミットのあとで見られます",
                });
                continue;
            }
            if (scope.Missing)
            {
                rows.Add(new ClaudeChangesPlace
                {
                    Name = PlaceName(scope), Detail = "見つかりません", Scope = scope, CanShow = false,
                    ToolTip = $"{scope.RepositoryRoot} が無いか、git として読めません（消したワークツリーなど）。そこで作ったコミットはここからは見えません",
                });
                continue;
            }
            var files = fileCounts.TryGetValue(scope.RepositoryRoot, out var n) ? n : 0;
            if (files == 0 && scope.CommitCount == 0)
                continue;   // 書いて元に戻した・何も残っていない
            rows.Add(new ClaudeChangesPlace
            {
                Name = PlaceName(scope),
                Detail = scope.SessionCommits.Count > 0 ? $"{files} ファイル・コミット {scope.SessionCommits.Count}" : $"{files} ファイル",
                Scope = scope,
                ToolTip = $"{PlaceName(scope)}{Environment.NewLine}{scope.RepositoryRoot}",
            });
        }
        if (places.OutsideGitFiles.Count > 0)
        {
            rows.Add(new ClaudeChangesPlace
            {
                Name = "git 管理外", Detail = $"{places.OutsideGitFiles.Count} ファイル", OutsideGitFiles = places.OutsideGitFiles,
                ToolTip = string.Join("\n", places.OutsideGitFiles.Take(12)) + (places.OutsideGitFiles.Count > 12 ? "\n…" : ""),
            });
        }
        return rows;
    }

    /// <summary>場所の呼び名：ワークツリーなら「名前（ワークツリー）」、リポジトリなら「名前・ブランチ」。</summary>
    public static string PlaceName(ClaudeWorkScope scope)
        => scope.IsWorktree ? $"{scope.Label}（ワークツリー）"
            : scope.Branch is { } branch ? $"{scope.Label}・{branch}" : scope.Label;

    /// <summary>1 行の札（「差分を見る」1 つ）にするか：見せられるリポジトリが 1 つだけ。見せられない 1 か所・git 管理外は行の形で出す。</summary>
    private static bool IsSinglePlace(IReadOnlyList<ClaudeChangesPlace> rows)
        => rows is [{ Scope: not null, CanShow: true }];

    /// <summary>そのタブの札を消す（次の頼みごとを送った・タブを閉じた）。</summary>
    public void Dismiss(Guid tab)
    {
        if (_byTab.Remove(tab))
            Refresh();
    }

    /// <summary>前に出ているタブが替わった。</summary>
    public void ShowFor(Guid? tab)
    {
        _activeTab = tab;
        Refresh();
    }

    /// <summary>1 つだけの札の「差分を見る」。見せたら札は役目を終える。</summary>
    [RelayCommand]
    private void ShowChanges()
    {
        if (_activeTab is not { } tab || !_byTab.TryGetValue(tab, out var notice) || !IsSinglePlace(notice.Places))
            return;
        var place = notice.Places[0];
        _byTab.Remove(tab);
        Refresh();
        ShowRequested?.Invoke(place, notice.Places);
    }

    /// <summary>場所ごとの行の「差分を見る」。札は残し（続けてほかの場所も見る）、見た印を付ける。</summary>
    [RelayCommand]
    private void ShowPlace(ClaudeChangesPlace? place)
    {
        if (place is not { CanShow: true } || _activeTab is not { } tab || !_byTab.TryGetValue(tab, out var notice))
            return;
        place.Viewed = true;
        ShowRequested?.Invoke(place, notice.Places);
    }

    [RelayCommand]
    private void Close()
    {
        if (_activeTab is { } tab)
            Dismiss(tab);
    }

    private void Refresh()
    {
        var notice = _activeTab is { } tab && _byTab.TryGetValue(tab, out var found) ? found : null;
        Message = notice?.Message ?? "";
        Detail = notice?.Detail ?? "";
        IsSingle = notice is not null && IsSinglePlace(notice.Places);
        Places.Clear();
        if (notice is not null && !IsSingle)
            foreach (var place in notice.Places)
                Places.Add(place);
        IsVisible = notice is not null;
    }
}
