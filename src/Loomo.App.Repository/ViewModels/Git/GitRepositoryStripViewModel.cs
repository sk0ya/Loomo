using CommunityToolkit.Mvvm.ComponentModel;
using sk0ya.Loomo.Core.Files;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>リポジトリの帯の1項目（§40.8.3）。Git 管理外のワークスペースフォルダーも項目にする（init／clone の入口）。</summary>
/// <param name="Root">作業ツリーの根（管理外ならワークスペースフォルダー）。Git の対象にする場所。</param>
/// <param name="Label">見出し（入れ子のリポジトリはワークスペースフォルダーからの相対）。</param>
/// <param name="Chip">リポジトリの印（管理外なら null）。</param>
/// <param name="Indent">字下げの段（入れ子のリポジトリは 1）。</param>
public sealed record GitRepositoryStripItem(string Root, string Label, RepositoryChipViewModel? Chip, bool IsRepository, int Indent)
{
    public System.Windows.Thickness IndentMargin => new(Indent * 12, 0, 0, 0);
}

/// <summary>
/// Git パネル・Git ペイン・ブランチ切替が見ている<b>リポジトリの帯</b>（§40.8.3・§40.8.4）。以前の「対象フォルダーの
/// ComboBox」（旧 GitRootSwitchViewModel）の置き換えで、ワークスペースの全リポジトリ（入れ子を含む）を印付きで並べ、
/// 今どれを見ているかを常に見せる。選べば Git の対象（<see cref="GitService.SetActiveRoot"/>）をそのリポジトリへ。
///
/// <para>ファイル起点の操作（履歴・コミットの中のファイル）は、そのファイルのリポジトリを対象にしないと正しく動かない
/// ので対象を切り替える——ただし<b>見える形で</b>：帯の選択が動き、<see cref="SwitchNotice"/> が数秒出る。以前は
/// ComboBox の中身が黙って替わるだけで、Git パネルの変更一覧が理由なく入れ替わったように見えていた。</para>
/// </summary>
public sealed partial class GitRepositoryStripViewModel : ObservableObject
{
    private static readonly TimeSpan NoticeDuration = TimeSpan.FromSeconds(4);

    private readonly GitService _git;
    private readonly IWorkspaceService _workspace;
    private readonly GitRepositoryChips? _chips;
    private bool _suppressSelection;
    private bool _selecting;
    private readonly LatestRun _rebuild = new();
    private DispatcherTimer? _noticeTimer;
    private Task? _rebuilding;

    [ObservableProperty] private IReadOnlyList<GitRepositoryStripItem> _items = Array.Empty<GitRepositoryStripItem>();
    [ObservableProperty] private GitRepositoryStripItem? _selectedItem;
    /// <summary>ファイル起点の操作で対象が替わったときの一言（数秒で消える）。</summary>
    [ObservableProperty] private string _switchNotice = "";

    public GitRepositoryStripViewModel(GitService git, IWorkspaceService workspace, GitRepositoryChips? chips = null)
    {
        _git = git;
        _workspace = workspace;
        _chips = chips;
        _git.ActiveRootChanged += (_, _) => UiDispatch.Post(OnActiveRootChanged);
        _git.Repositories.Changed += (_, _) => Rebuild();
        _workspace.FoldersChanged += (_, _) => Rebuild();
        Rebuild();
    }

    /// <summary>項目が2つ以上あるか。1つ（ふつうの1リポジトリの部屋）なら帯は出さない。</summary>
    public bool IsMulti => Items.Count > 1;

    /// <summary>項目を作り直す（一覧の作成は背景で）。</summary>
    public void Rebuild()
    {
        var generation = _rebuild.Next();
        var folders = _workspace.Folders.ToArray();
        // 完了の印は Apply が終わったあとに置く（テストの待ちが、投稿された Apply より前に抜けないように）。
        var applied = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _rebuilding = applied.Task;
        Task.Run(() => GitRepositoryStripItems.Build(folders, _git.Repositories.Repositories, root => _chips?.For(root)))
            .ContinueWith(task =>
            {
                if (task.IsFaulted || generation.IsCancellationRequested)
                {
                    applied.TrySetResult();
                    return;
                }
                UiDispatch.Post(() =>
                {
                    try { Apply(task.Result); }
                    finally { applied.TrySetResult(); }
                });
            }, TaskScheduler.Default);
    }

    /// <summary>直前の <see cref="Rebuild"/> が終わるまでの待ち（テスト用）。UI スレッドの外では <see cref="Apply"/> が
    /// 選択と項目を書き換えるので、選ぶ前に終わらせておく必要がある。</summary>
    internal Task RebuildCompleted => _rebuilding ?? Task.CompletedTask;

    internal void Apply(IReadOnlyList<GitRepositoryStripItem> items)
    {
        SelectQuietly(Find(items), items);
        OnPropertyChanged(nameof(IsMulti));
    }

    /// <summary>選び直しても Git の対象は切り替えない。</summary>
    private void SelectQuietly(GitRepositoryStripItem? item, IReadOnlyList<GitRepositoryStripItem>? items = null)
    {
        _suppressSelection = true;
        try
        {
            if (items is not null) Items = items;
            SelectedItem = item;
        }
        finally { _suppressSelection = false; }
    }

    partial void OnSelectedItemChanged(GitRepositoryStripItem? value)
    {
        if (_suppressSelection || value is null)
            return;
        _selecting = true;
        try { _git.SetActiveRoot(value.Root); }
        finally { _selecting = false; }
    }

    private void OnActiveRootChanged()
    {
        var next = Find(Items);
        if (ReferenceEquals(next, SelectedItem))
            return;
        var initiatedHere = _selecting;
        SelectQuietly(next);
        // 帯で選んだのではない切替（ファイル起点の操作・印のクリック）は一言添える。
        if (!initiatedHere && next is not null && IsMulti)
            ShowNotice($"{next.Label} に切り替えました");
    }

    private GitRepositoryStripItem? Find(IReadOnlyList<GitRepositoryStripItem> items)
    {
        if (_git.RootPath is not { } current) return null;
        var normalized = WorkspacePaths.Normalize(current);
        return items.FirstOrDefault(i => string.Equals(i.Root, normalized, StringComparison.OrdinalIgnoreCase))
               ?? items.Where(i => WorkspacePaths.IsWithin(i.Root, normalized))
                   .OrderByDescending(i => i.Root.Length).FirstOrDefault();
    }

    private void ShowNotice(string text)
    {
        SwitchNotice = text;
        if (System.Windows.Application.Current?.Dispatcher is not { } dispatcher) return;
        _noticeTimer ??= new DispatcherTimer(NoticeDuration, DispatcherPriority.Background,
            (_, _) => { SwitchNotice = ""; _noticeTimer!.Stop(); }, dispatcher);
        _noticeTimer.Stop();
        _noticeTimer.Start();
    }
}
