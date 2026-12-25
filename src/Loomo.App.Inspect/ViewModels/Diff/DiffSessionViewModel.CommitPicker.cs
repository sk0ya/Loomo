using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using sk0ya.Loomo.Services;
using sk0ya.Loomo.Services.ClaudeCode;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>
/// コミット一覧の 1 行（§15.4）。作業中の変更の行・範囲に入るコミット・範囲より前のコミット（‹ で足したもの）の 3 種。
/// 選択は <see cref="IsSelected"/> が正本（ListBox の複数選択と双方向に結ぶ）。
/// </summary>
public sealed partial class DiffCommitRow : ObservableObject
{
    public required DiffCommitRowKind Kind { get; init; }
    public string? Hash { get; init; }
    public string ShortHash { get; init; } = "";
    public string Subject { get; init; } = "";
    public string Detail { get; init; } = "";
    /// <summary>最初の親（範囲の起点に使う）。根のコミットなら null。</summary>
    public string? FirstParent { get; init; }
    /// <summary>親の数。2 つ以上ならマージコミット（帯では点をひし形にする）。</summary>
    public int ParentCount { get; init; }
    /// <summary>マージコミット（親が 2 つ以上）。帯の点をひし形にして、ほかのコミットと見分けられるようにする。</summary>
    public bool IsMerge => ParentCount > 1;
    public bool IsWorking => Kind == DiffCommitRowKind.Working;
    /// <summary>範囲に入るコミット（帯で塗りの点にする）。</summary>
    public bool IsCommitKind => Kind == DiffCommitRowKind.Commit;
    /// <summary>読み上げの名前（点は文字を持たないので、件名を名乗らせる）。</summary>
    public string AccessibleName => IsMerge ? $"{ShortHash} マージ {Subject}" : ToString();
    /// <summary>いまの範囲の外（‹ で足した行・範囲より先のコミット）。薄く出す。</summary>
    public bool IsOutsideScope => Kind is DiffCommitRowKind.Earlier or DiffCommitRowKind.Later;
    public string ToolTipText => IsWorking ? "まだコミットしていない変更（ステージ済みも含む）"
        : $"{Hash}\n{Subject}\n{Detail}{(IsMerge ? $"\nマージコミット（親 {ParentCount} つ）" : "")}{(IsSessionCommit ? "\nこの会話で Claude が作ったコミット" : "")}{(IsOriginOfCurrentChange ? "\n本文で選んでいる変更はこのコミットで入った" : "")}";

    /// <summary>この会話で Claude が作ったコミット（札・<c>show_diff</c> から開いたときだけ分かる）。印を付ける。</summary>
    public bool IsSessionCommit { get; init; }

    [ObservableProperty] private bool _isSelected;

    /// <summary>本文でいま選んでいる変更（∧∨ で飛んだ先）を入れたコミット。帯の点に輪を付けて、本文と帯をつなぐ。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ToolTipText))]
    private bool _isOriginOfCurrentChange;

    /// <summary>読み上げ（UIA の名前）にも使われる。型名を読ませない。</summary>
    public override string ToString() => IsWorking ? Subject : $"{ShortHash} {Subject}";
}

public enum DiffCommitRowKind
{
    Working,
    Commit,
    Earlier,
    /// <summary>範囲より先（HEAD 側）のコミット。途中のコミットを開いたときに、その先へも選び広げられるよう並べる。</summary>
    Later,
}

/// <summary>コミット一覧の範囲：<see cref="Root"/> の <see cref="Start"/>（含まない）から <see cref="Tip"/> まで、
/// <see cref="IncludesWorking"/> なら作業中の状態まで。<see cref="Caption"/> は起点の説明（オーバーレイの見出しの下）。</summary>
internal sealed record DiffCommitScope(string Root, string Start, string Tip, bool IncludesWorking, string Label, string Caption)
{
    /// <summary>この会話で Claude が作ったコミット（印を付ける）。</summary>
    public IReadOnlySet<string> SessionCommits { get; init; } = new HashSet<string>();

    /// <summary>この会話のファイル（正規化した絶対パス・§15.4）。null なら「この会話のファイル／すべて」の切り替えを出さない。</summary>
    public IReadOnlySet<string>? SessionFiles { get; init; }

    /// <summary>起点も HEAD に付いていく（「作業中の変更だけ」の範囲）。コミットしたら起点ごと新しい HEAD へ移り、作業中の変更だけのまま。</summary>
    public bool StartFollowsTip { get; init; }
}

/// <summary>コミット一覧の見出しに並べる「同じ会話で触った場所」の 1 つ（§15.4.1）。</summary>
public sealed record DiffScopeChoice(string Name, string ToolTip, bool IsCurrent, DiffOpenTarget.CommitScope Target);

public sealed partial class DiffSessionViewModel
{
    /// <summary>
    /// いま見ている範囲（コミット一覧の中身の出どころ）。札・<c>show_diff</c> から開いたときは決めて渡され、ほかの開き方では
    /// 一覧を開いたときにいまの表示から決める。一覧の中で選び直す間は保ち、外から別の差分が来たら捨てる。
    /// </summary>
    private DiffCommitScope? _scope;

    /// <summary>2点比較で開いたときの要求（右がワークツリーなら、その作業中の状態までを範囲にする）。</summary>
    private DiffOpenTarget.PointsRange? _scopeSeed;

    /// <summary>一覧の中から作業ツリーの表示へ戻している最中（比較基準の変化で範囲を捨てない）。</summary>
    private bool _applyingScope;

    public ObservableCollection<DiffCommitRow> CommitRows { get; } = new();

    /// <summary>同じ会話で触った場所（2 つ以上のときだけ見出しに出す）。</summary>
    public ObservableCollection<DiffScopeChoice> ScopeChoices { get; } = new();

    public bool HasScopeChoices => ScopeChoices.Count > 1;

    /// <summary>ほかの場所へ移る：その場所の範囲を開き直し、一覧は開いたままにする（続けて選べるように）。</summary>
    [RelayCommand]
    private async Task SwitchScopeAsync(DiffScopeChoice? choice)
    {
        if (choice is null) return;
        if (choice.IsCurrent)
        {
            // 押した ToggleButton は自分で外れて（OneWay の結びが切れて）「いま」の印が消えるので、行を作り直して印を戻す。
            var index = ScopeChoices.IndexOf(choice);
            if (index >= 0)
                ScopeChoices[index] = choice with { };
            return;
        }
        // 見えている段（場所・点・一覧・本文）は空にせず、移った先が揃ったところで差し替える。一度空にすると、
        // 照会を待つ間に場所の段が畳まれて下が丸ごと跳ね、点も一覧も消えて出直す——切り替えるたびにチカチカした。
        _switchingPlace = true;
        try { await ShowCoreAsync(choice.Target, keepShownScope: true); }
        finally { _switchingPlace = false; }
    }

    /// <summary>帯の中で場所を移っている最中（「この会話のファイル／すべて」の選択を開き直しで戻さない）。</summary>
    private bool _switchingPlace;

    [ObservableProperty] private bool _isCommitPickerOpen;

    /// <summary>一覧の見出しの下：起点から何までか。</summary>
    [ObservableProperty] private string _commitPickerCaption = "";

    /// <summary>一覧が読めなかった・空のときの一言。</summary>
    [ObservableProperty] private string _commitPickerMessage = "";

    /// <summary>「全体」を見ているか（一覧で何も選んでいない）。</summary>
    [ObservableProperty] private bool _isWholeScopeShown = true;

    /// <summary>範囲に入るコミットの数（読んだあとだけ。開くトグルに添える）。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CommitPickerToggleLabel))]
    private int? _scopeCommitCount;

    public string CommitPickerToggleLabel => ScopeCommitCount is { } count ? $"コミット {count}" : "コミット";

    /// <summary>範囲より前を何件足したか（‹）。</summary>
    private int _earlierLoaded;
    private const int EarlierPage = 20;
    private const int ScopeLimit = 300;
    private const int LaterLimit = 20;

    /// <summary>行の選択の変化をまとめて 1 回で表示へ写す（Shift+↓ を押し続けると 1 打ごとに比較を作り直してしまう）。</summary>
    private DispatcherTimer? _commitPickTimer;
    private bool _syncingCommitSelection;

    /// <summary>一覧を引き直している世代（開き直し・範囲の差し替えで古い読み込みを捨てる）。</summary>
    private int _commitRowsGeneration;

    /// <summary>人が帯を畳んだ（コミットが届いても勝手に出し直さない）。外から別の差分が来ても保つ。</summary>
    private bool _stripCollapsedByUser;
    /// <summary>コミットが届いたので帯を出している最中（人が出した・畳んだとは数えない）。</summary>
    private bool _autoShowingStrip;
    /// <summary>いまの表示から範囲を決めようとした（決められなかったときに、読み直しのたびに git を呼ばない）。</summary>
    private bool _scopeDeriveTried;

    partial void OnIsCommitPickerOpenChanged(bool value)
    {
        if (!_autoShowingStrip)
            _stripCollapsedByUser = !value;
        if (value && CommitRows.Count == 0)
            _ = LoadCommitRowsAsync();
    }

    [RelayCommand]
    private void CloseCommitPicker() => IsCommitPickerOpen = false;

    /// <summary>
    /// コミット帯（§15.4）は差分の上に出しっぱなしにする：一覧が組み上がるたびに呼ばれ、範囲がまだ無ければいまの表示から決めて
    /// コミットを読む（一度試したら、外から別の差分が来るまで試し直さない）。
    /// </summary>
    private void EnsureCommitRowsLoaded()
    {
        if (Source != DiffSource.Git || _scope is not null || _scopeDeriveTried) return;
        _scopeDeriveTried = true;
        _ = LoadCommitRowsAsync();
    }

    private readonly Dictionary<string, IReadOnlySet<string>> _commitFilesCache = new(StringComparer.OrdinalIgnoreCase);
    private DiffCommitRow? _hoveredCommit;

    /// <summary>点の段の真下に重ねて出すコミットの一覧（件名・作者・日時の行）。コミットが多いとき、点より読み比べやすい。
    /// 選択は点と同じ <see cref="DiffCommitRow.IsSelected"/> を共有する。</summary>
    [ObservableProperty] private bool _isCommitListOpen;

    /// <summary>
    /// 点の段の右に件名を出すコミット：カーソルを載せている点、無ければ 1 つだけ選んでいる点。どちらも無ければ null（何も出さない）。
    /// 点は文字を持たないので、どの点が何のコミットかをツールチップを待たずに読めるようにする。
    /// </summary>
    public DiffCommitRow? ShownCommit
        => _hoveredCommit is { } hovered && CommitRows.Contains(hovered) ? hovered
            : CommitRows.Count(r => r.IsSelected) == 1 ? CommitRows.First(r => r.IsSelected) : null;

    /// <summary>
    /// 帯の点にカーソルが載った：そのコミットが触ったファイルの行に色を付ける（絞り込みはしない）。null で消す。
    /// 作業中の行なら作業ツリーの項目。触ったファイルは 1 コミットにつき 1 回だけ引いて覚える。
    /// </summary>
    internal async Task PreviewCommitFilesAsync(DiffCommitRow? row)
    {
        _hoveredCommit = row;
        OnPropertyChanged(nameof(ShownCommit));
        IReadOnlySet<string>? touched = null;
        if (row is { IsWorking: true })
            touched = Files.Where(f => f.Entry is not null).Select(f => f.FullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        else if (row is { Hash: { } hash } && _scope is { } scope && ReferenceEquals(_rowsScope, scope))
        {
            if (!_commitFilesCache.TryGetValue(hash, out touched))
            {
                var changes = await _git.ForRepository(scope.Root).GetCommitFilesAsync(hash);
                touched = changes.Files
                    .Select(f => System.IO.Path.GetFullPath(System.IO.Path.Combine(scope.Root, f.Path)))
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                _commitFilesCache[hash] = touched;
            }
            if (!ReferenceEquals(_hoveredCommit, row)) return;   // 待つ間に別の点へ移った
        }
        foreach (var leaf in DiffFileTreeNode.Leaves(FileTree))
            leaf.IsTouchedByHoveredCommit = touched is not null && touched.Contains(System.IO.Path.GetFullPath(leaf.File!.FullPath));
    }

    /// <summary>外から別の差分が来た：範囲を捨てる（一覧は次に開いたとき、いまの表示から作り直す）。</summary>
    /// <param name="keepShown">見えている点・場所の段・見出しは消さずに残す（場所を移るとき：移った先が揃ったところで
    /// 差し替わる）。残った点は前の範囲のものなので、差し替わるまで選んでも何もしない（<see cref="_rowsScope"/>）。</param>
    private void ResetCommitScope(bool keepShown = false)
    {
        _scope = null;
        NotifySessionFileFilter();
        _scopeSeed = null;
        _commitRowsGeneration++;
        _commitPickTimer?.Stop();
        if (!keepShown)
            ClearShownScope();
        IsWholeScopeShown = true;
        _laterPool = [];
        _laterShown = 0;
        HasMoreLater = false;
        HasMoreEarlier = false;
        _scopeDeriveTried = false;
        _commitFilesCache.Clear();
        _hoveredCommit = null;
        OnPropertyChanged(nameof(ShownCommit));
    }

    /// <summary>札・<c>show_diff</c> から：範囲を決めて全体を出す。起点が解決できなければ理由を出したまま止める。</summary>
    private async Task ShowCommitScopeAsync(DiffOpenTarget.CommitScope target)
    {
        _loaded = true;
        ForgetReturnableGitTarget();
        var git = _git.ForRepository(target.RepositoryRoot);
        var start = await git.ResolveCommitAsync(target.FromRef);
        var tip = await git.ResolveCommitAsync(target.ToRef ?? "HEAD");
        if (start is null || tip is null)
        {
            ShowScopeFailure(start is null
                ? $"比べ始めるコミット「{target.FromRef}」が {target.RepositoryRoot} に見つかりません。"
                : $"「{target.ToRef ?? "HEAD"}」が {target.RepositoryRoot} に見つかりません。");
            return;
        }
        var caption = target.Caption ?? (target.ToRef is null
            ? $"{DiffOpenTarget.Short(start)} のあとから作業中の変更まで"
            : $"{DiffOpenTarget.Short(start)} のあとから {DiffOpenTarget.Short(tip)} まで");
        _scope = new DiffCommitScope(target.RepositoryRoot, start, tip, target.ToRef is null, target.Label, caption)
        {
            SessionCommits = target.SessionCommits.ToHashSet(StringComparer.OrdinalIgnoreCase),
            SessionFiles = target.SessionFiles?.Select(NormalizeSessionPath).ToHashSet(StringComparer.OrdinalIgnoreCase),
        };
        // 札から開いたら、まずこの会話のファイルだけ（場所を移るときは選んでいたほうのまま）。
        if (!_switchingPlace)
            SetOnlySessionFilesQuietly(true);
        NotifySessionFileFilter();
        CommitPickerCaption = caption;
        ReplaceScopeChoices(target.Places.Select(place => new DiffScopeChoice(
            place.PlaceName.Length > 0 ? place.PlaceName : place.Label, place.RepositoryRoot,
            string.Equals(place.RepositoryRoot, target.RepositoryRoot, StringComparison.OrdinalIgnoreCase),
            place with { Places = target.Places, ClaudeTabId = target.ClaudeTabId })).ToList());   // 場所を移っても宛先の Claude は同じ会話
        ApplyWholeScope();
        _ = LoadCommitRowsAsync();   // 数をトグルに出すため、閉じたままでも読んでおく
    }

    /// <summary>場所の段を差し替える。同じ場所の並びなら、変わった行（「いま」の印が移った 2 つ）だけ置き換える
    /// （全部を作り直すと段のボタンが一斉に出直す）。</summary>
    private void ReplaceScopeChoices(IReadOnlyList<DiffScopeChoice> choices)
    {
        var samePlaces = choices.Count == ScopeChoices.Count
            && choices.Zip(ScopeChoices).All(pair => pair.First.Name == pair.Second.Name
                && string.Equals(pair.First.ToolTip, pair.Second.ToolTip, StringComparison.OrdinalIgnoreCase));
        if (samePlaces)
        {
            for (var i = 0; i < choices.Count; i++)
                if (!Equals(choices[i], ScopeChoices[i]))
                    ScopeChoices[i] = choices[i];
        }
        else
        {
            ScopeChoices.Clear();
            foreach (var choice in choices)
                ScopeChoices.Add(choice);
        }
        OnPropertyChanged(nameof(HasScopeChoices));
    }

    private void ShowScopeFailure(string message)
    {
        ClearShownScope();   // 場所を移って失敗したとき、前の場所の点や場所の段を残さない
        SetCommitRange(null);
        _rangeFailure = message;
        GitTargetLabel = "比べられませんでした";
        OnPropertyChanged(nameof(CanOpenCommitInGit));
        UpdateCanDiscard();
        if (!IsGitMode)
            IsGitMode = true;
        else
            _ = RefreshAsync();
    }

    /// <summary>範囲の全体を出す（一覧の選択を外したとき・開いたとき）。</summary>
    [RelayCommand]
    private void ShowWholeScope()
    {
        if (_scope is null) return;
        _syncingCommitSelection = true;
        try { foreach (var row in CommitRows) row.IsSelected = false; }
        finally { _syncingCommitSelection = false; }
        ApplyWholeScope();
    }

    private void ApplyWholeScope(bool quiet = false)
    {
        if (_scope is not { } scope) return;
        IsWholeScopeShown = true;
        ApplyScopeRange(scope.Start, scope.IncludesWorking ? null : scope.Tip, scope.Label, single: false, quiet);
    }

    /// <summary>
    /// リポジトリが変わった：コミットが作り変えられた（amend・rebase・reset）・足された・HEAD が動いたなら、範囲を今の履歴へ
    /// 付け直し、点を読み直して本文も出し直す（範囲は開いたときのハッシュで固めているので、放っておくと古いコミットを並べ続ける）。
    /// 先：作業中まで見る範囲は今の HEAD、コミットまでの範囲で先が履歴から外れたら、同じ件名のコミットへ。
    /// 起点：先から辿れなくなったら、古い起点と先の分岐点から（作り変えたコミットも範囲に入る）。
    /// 選んでいた点が新しい並びに残っていれば選び直し、消えていれば全体へ戻す。付け直したら true（本文はこちらで出し直す）。
    /// </summary>
    private async Task<bool> FollowRewrittenScopeAsync()
    {
        if (Source != DiffSource.Git || _scope is not { } scope) return false;
        var git = _git.ForRepository(scope.Root);
        var tip = scope.IncludesWorking
            ? await git.ResolveCommitAsync("HEAD")
            : await FollowCommitAsync(git, scope.Tip);
        if (tip is null || !ReferenceEquals(_scope, scope)) return false;
        var start = scope.Start;
        var startRewritten = false;
        var sessionStartMoved = false;
        // Claude が作ったコミットが作り直された（リベース・amend）：作り直したあとのコミットへ印を付け替え、起点がそのコミットの親だった
        // （＝札が「会話で最初に作ったコミットの親」を起点にした）なら、起点も作り直したコミットの親へ移す。起点をそのままにすると、
        // リベースで取り込んだほかの人のコミットまで範囲に入る（古い起点は取り込んだ先の祖先のまま）。
        IReadOnlyList<string>? followedSession = null;
        if (scope.SessionCommits.Count > 0 && tip != scope.Tip && !scope.StartFollowsTip)
        {
            var lost = new List<string>();
            foreach (var commit in scope.SessionCommits)
                if (!await git.IsAncestorAsync(commit, tip)) lost.Add(commit);
            if (lost.Count > 0)
            {
                followedSession = await ClaudeWorkScopeResolver.FollowRewrittenAsync(git, scope.SessionCommits.ToList(), tip);
                foreach (var old in lost)
                {
                    if (await git.ResolveCommitAsync(old + "^") != start
                        || await ClaudeWorkScopeResolver.FollowRewrittenAsync(git, [old], tip) is not [var rewritten]
                        || await git.ResolveCommitAsync(rewritten + "^") is not { } parent)
                        continue;
                    startRewritten = sessionStartMoved = parent != start;
                    start = parent;
                    break;
                }
            }
            if (!ReferenceEquals(_scope, scope)) return false;
        }
        if (scope.StartFollowsTip)
            start = tip;
        else if (!startRewritten && start != tip && !await git.IsAncestorAsync(start, tip))
        {
            if (await git.GetMergeBaseAsync(start, tip) is not { } mergeBase) return false;
            start = mergeBase;
            startRewritten = true;
        }
        if (!ReferenceEquals(_scope, scope) || (tip == scope.Tip && start == scope.Start)) return false;

        var caption = scope.Caption;
        if (!scope.IncludesWorking)
            caption = $"{DiffOpenTarget.Short(start)} のあとから {DiffOpenTarget.Short(tip)} まで";
        if (sessionStartMoved)
            caption += $"（Claude のコミットが作り直されたので、{DiffOpenTarget.Short(start)} のあとから）";
        else if (startRewritten)
            caption += $"（起点のコミットが作り変えられたので、{DiffOpenTarget.Short(start)} のあとから）";
        var selected = IsWholeScopeShown ? [] : CommitRows.Where(r => r.IsSelected).ToList();
        // Claude が作ったコミットの印：作り変えられたら、同じ件名の新しいコミットへ引き継ぐ（印は札を開いたときのハッシュで持っている）。
        var sessionSubjects = CommitRows.Where(r => r.IsSessionCommit).Select(r => r.Subject).ToHashSet();
        var followed = scope with { Start = start, Tip = tip, Caption = caption };
        if (followedSession is { Count: > 0 })
            followed = followed with { SessionCommits = followedSession.ToHashSet(StringComparer.OrdinalIgnoreCase) };
        else if (sessionSubjects.Count > 0)
        {
            var log = await git.GetLogAsync(new GitLogQuery { BranchRef = $"{start}..{tip}", Limit = ScopeLimit });
            if (!ReferenceEquals(_scope, scope)) return false;
            var session = scope.SessionCommits.ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var group in log.Where(c => c.IsCommit && c.Hash is not null && sessionSubjects.Contains(c.Subject ?? "")).GroupBy(c => c.Subject))
                if (group.Count() == 1)
                    session.Add(group.Single().Hash!);
            followed = followed with { SessionCommits = session };
        }
        _scope = followed;
        _commitFilesCache.Clear();
        _commitPickTimer?.Stop();
        CommitPickerCaption = caption;
        await LoadCommitRowsAsync();
        if (!ReferenceEquals(_scope, followed)) return true;

        // 選んでいた点：同じコミットが残っていればそれ、作り変えられて消えていたら同じ件名の点（1 つだけのとき）。
        var rows = selected.Select(old => CommitRows.FirstOrDefault(r => old.IsWorking ? r.IsWorking : r.Hash == old.Hash)
                ?? (old.IsWorking ? null : CommitRows.Where(r => !r.IsWorking && r.Subject == old.Subject).ToList() is [var only] ? only : null))
            .ToList();
        if (selected.Count > 0 && rows.All(r => r is not null))
        {
            _syncingCommitSelection = true;
            try { foreach (var row in rows) row!.IsSelected = true; }
            finally { _syncingCommitSelection = false; }
            ApplyCommitSelection(quiet: true);
        }
        else
            ApplyWholeScope(quiet: true);
        return true;
    }

    /// <summary><paramref name="commit"/> が今も HEAD から辿れればそのまま。外れていたら（作り変えられた）、分岐点から HEAD までで
    /// 同じ件名のコミットが 1 つだけあればそれ、無ければ元のまま（古いコミットも git にはまだ残っている）。</summary>
    private static async Task<string> FollowCommitAsync(GitService git, string commit)
    {
        if (await git.ResolveCommitAsync("HEAD") is not { } head || await git.IsAncestorAsync(commit, head)) return commit;
        if (await git.GetMergeBaseAsync(commit, head) is not { } mergeBase) return commit;
        var subject = (await git.GetLogAsync(new GitLogQuery { BranchRef = commit, Limit = 1 })).FirstOrDefault(c => c.IsCommit)?.Subject;
        if (string.IsNullOrEmpty(subject)) return commit;
        var log = await git.GetLogAsync(new GitLogQuery { BranchRef = $"{mergeBase}..{head}", Limit = ScopeLimit });
        var matches = log.Where(c => c.IsCommit && c.Subject == subject && c.Hash is not null).ToList();
        return matches.Count == 1 ? matches[0].Hash! : commit;
    }

    /// <summary>点の左の ‹ ：範囲より前にまだコミットがあるか（根まで足したら押せない）。</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ShowEarlierCommitsCommand))]
    private bool _hasMoreEarlier;

    /// <summary>点の右の › ：範囲より先（HEAD 側）にまだ並べていないコミットがあるか。</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ShowLaterCommitsCommand))]
    private bool _hasMoreLater;

    /// <summary>範囲より先のコミット（古い順＝範囲に近い順）。並べたのは先頭から <see cref="_laterShown"/> 件。</summary>
    private IReadOnlyList<GitLogRow> _laterPool = [];
    private int _laterShown;

    /// <summary>範囲より前のコミットを足す（範囲より前から比べたいとき）。点の左端に並ぶ。</summary>
    [RelayCommand(CanExecute = nameof(HasMoreEarlier))]
    private async Task ShowEarlierCommitsAsync()
    {
        if (_scope is not { } scope) return;
        var generation = _commitRowsGeneration;
        var rows = await _git.ForRepository(scope.Root).GetLogAsync(new GitLogQuery
        {
            BranchRef = scope.Start, Limit = EarlierPage + 1, Skip = _earlierLoaded, FirstParent = true,
        });
        if (generation != _commitRowsGeneration) return;
        var commits = rows.Where(r => r.IsCommit).ToList();
        foreach (var row in commits.Take(EarlierPage))
            AddCommitRow(ToRow(row, DiffCommitRowKind.Earlier, scope.SessionCommits));
        _earlierLoaded += EarlierPage;
        HasMoreEarlier = commits.Count > EarlierPage;   // 1 件多く引いて、まだ前があるかを知る
        CommitPickerMessage = "";   // 「この範囲にコミットはありません」は前を足したら役目を終える
    }

    /// <summary>範囲より先（HEAD 側）のコミットを、範囲に近いほうから足す。点の右端に並ぶ。</summary>
    [RelayCommand(CanExecute = nameof(HasMoreLater))]
    private void ShowLaterCommits()
    {
        if (_scope is not { } scope) return;
        var next = _laterPool.Skip(_laterShown).Take(LaterLimit).ToList();
        foreach (var row in next)
            InsertCommitRow(0, ToRow(row, DiffCommitRowKind.Later, scope.SessionCommits));
        _laterShown += next.Count;
        HasMoreLater = _laterShown < _laterPool.Count;
    }

    /// <summary>一覧を開いた・範囲が決まった：範囲のコミットを引き直す。範囲がまだなければいまの表示から決める。</summary>
    private async Task LoadCommitRowsAsync()
    {
        var generation = ++_commitRowsGeneration;
        _scope ??= await DeriveScopeAsync();
        if (generation != _commitRowsGeneration) return;
        if (_scope is not { } scope)
        {
            ReplaceCommitRows([]);
            CommitPickerCaption = "";
            CommitPickerMessage = Source == DiffSource.Git
                ? "コミットの範囲を決められませんでした（リポジトリではないか、まだコミットがありません）。"
                : "比較（Git ではない差分）にはコミットがありません。";
            return;
        }
        CommitPickerCaption = scope.Caption;
        var git = _git.ForRepository(scope.Root);
        var commits = scope.Start == scope.Tip
            ? []
            : await git.GetLogAsync(new GitLogQuery { BranchRef = $"{scope.Start}..{scope.Tip}", Limit = ScopeLimit });
        if (generation != _commitRowsGeneration) return;
        // 途中のコミット（作業中まで届かない範囲）を開いたときは、その先（HEAD まで）のコミットも薄く並べる——
        // 前だけでなく先へも選び広げられるように。近いほうから LaterLimit 件まで。
        IReadOnlyList<GitLogRow> laterPool = [];
        if (!scope.IncludesWorking && await git.ResolveCommitAsync("HEAD") is { } head && head != scope.Tip)
        {
            var log = await git.GetLogAsync(new GitLogQuery { BranchRef = $"{scope.Tip}..{head}", FirstParent = true, Limit = ScopeLimit });
            laterPool = log.Where(c => c.IsCommit).Reverse().ToList();   // 範囲に近い順
        }
        var hasEarlier = await git.ResolveCommitAsync(scope.Start + "^") is not null;
        if (generation != _commitRowsGeneration) return;
        _laterPool = laterPool;
        _laterShown = Math.Min(LaterLimit, laterPool.Count);
        HasMoreLater = _laterShown < laterPool.Count;
        HasMoreEarlier = hasEarlier;
        var rows = new List<DiffCommitRow>();
        rows.AddRange(laterPool.Take(_laterShown).Reverse().Select(c => ToRow(c, DiffCommitRowKind.Later, scope.SessionCommits)));
        if (scope.IncludesWorking)
            rows.Add(new DiffCommitRow { Kind = DiffCommitRowKind.Working, Subject = "作業中の変更（コミット前）" });
        rows.AddRange(commits.Where(c => c.IsCommit).Select(c => ToRow(c, DiffCommitRowKind.Commit, scope.SessionCommits)));
        _earlierLoaded = 0;
        _rowsScope = scope;
        ReplaceCommitRows(rows);
        ScopeCommitCount = rows.Count(r => r.Kind == DiffCommitRowKind.Commit);
        CommitPickerMessage = ScopeCommitCount == 0
            ? "この範囲にコミットはありません。点の左の ‹ で前のコミットを足せます。"
            : "";
        // コミットがあれば帯を出す（人が畳んでいたら出さない）。作業中の変更だけなら、場所を取らないよう出さない。
        if (ScopeCommitCount > 0 && !_stripCollapsedByUser && !IsCommitPickerOpen)
        {
            _autoShowingStrip = true;
            try { IsCommitPickerOpen = true; }
            finally { _autoShowingStrip = false; }
        }
    }

    /// <summary>いまの表示から範囲を決める（一覧を開いたときに、札・<c>show_diff</c> 以外の開き方で）。</summary>
    private async Task<DiffCommitScope?> DeriveScopeAsync()
    {
        if (Source != DiffSource.Git) return null;
        // 2点比較で右がワークツリー：起点（解決済みの左）からそのワークツリーの作業中まで。
        if (_scopeSeed is { To.Kind: GitCompareEndpointKind.Worktree } seed && _commitRange is { From: { } seedFrom })
        {
            var worktree = _git.ForRepository(seed.To.Value);
            if (await worktree.ResolveCommitAsync("HEAD") is { } worktreeHead && await worktree.ResolveCommitAsync(seedFrom) is { } fromCommit)
                return new DiffCommitScope(seed.To.Value, fromCommit, worktreeHead, true, seed.Label,
                    $"{DiffOpenTarget.Short(fromCommit)} のあとから {seed.To.Label}まで");
        }
        var root = (_commitRange is not null ? _rangeRepository : null) ?? DiffRepositoryRouting.SelectedRepository(_git);
        if (root is null) return null;
        var git = _git.ForRepository(root);
        if (_commitRange is { } range)
        {
            if (await git.ResolveCommitAsync(range.To) is not { } to) return null;
            var from = range.From is { } f ? await git.ResolveCommitAsync(f) : await git.ResolveCommitAsync(to + "^");
            if (from is null) return null;
            return new DiffCommitScope(root, from, to, false, GitTargetLabel,
                $"{DiffOpenTarget.Short(from)} のあとから {DiffOpenTarget.Short(to)} まで");
        }
        if (await git.ResolveCommitAsync("HEAD") is not { } head) return null;
        var start = head;
        var caption = "作業中の変更だけ（点の左の ‹ で前のコミットを足せます）";
        if (!CompareBase.IsWorkingTree && (await CompareBase.ResolveAsync()).BaseRef is { } baseRef
            && await git.ResolveCommitAsync(baseRef) is { } baseCommit)
        {
            start = baseCommit;
            caption = $"{baseRef} から作業中の変更まで";
        }
        return new DiffCommitScope(root, start, head, true, "", caption) { StartFollowsTip = start == head };
    }

    private static DiffCommitRow ToRow(GitLogRow row, DiffCommitRowKind kind, IReadOnlySet<string> sessionCommits) => new()
    {
        IsSessionCommit = row.Hash is { } hash && sessionCommits.Contains(hash),
        Kind = kind,
        Hash = row.Hash,
        ShortHash = row.ShortHash ?? DiffOpenTarget.Short(row.Hash),
        Subject = row.Subject ?? "",
        Detail = string.Join("・", new[] { row.Author, row.Date }.Where(s => !string.IsNullOrEmpty(s))),
        FirstParent = row.Parents.FirstOrDefault(),
        ParentCount = row.Parents.Count,
    };

    /// <summary>点・場所の段・見出しを空にする。</summary>
    private void ClearShownScope()
    {
        _rowsScope = null;
        ReplaceCommitRows([]);
        ScopeChoices.Clear();
        OnPropertyChanged(nameof(HasScopeChoices));
        ScopeCommitCount = null;
        CommitPickerCaption = "";
        CommitPickerMessage = "";
    }

    /// <summary>いま並んでいる点がどの範囲のものか。場所を移る間は前の範囲の点が残るので、<see cref="_scope"/> と違えば選んでも写さない。</summary>
    private DiffCommitScope? _rowsScope;

    private void ReplaceCommitRows(IReadOnlyList<DiffCommitRow> rows)
    {
        foreach (var old in CommitRows) old.PropertyChanged -= OnCommitRowChanged;
        CommitRows.Clear();
        foreach (var row in rows) AddCommitRow(row);
        OnPropertyChanged(nameof(ShownCommit));
        // 点が並ぶより先に最初の変更へ飛んでいることがある（開いた直後の自動ジャンプ）。並んだら輪を付け直す。
        RefreshChangeOrigin();
    }

    private void AddCommitRow(DiffCommitRow row)
    {
        row.PropertyChanged += OnCommitRowChanged;
        CommitRows.Add(row);
    }

    private void InsertCommitRow(int index, DiffCommitRow row)
    {
        row.PropertyChanged += OnCommitRowChanged;
        CommitRows.Insert(index, row);
        RefreshChangeOrigin();
    }

    private void OnCommitRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(DiffCommitRow.IsSelected)) return;
        OnPropertyChanged(nameof(ShownCommit));
        if (_syncingCommitSelection) return;
        if (_commitPickTimer is null)
        {
            _commitPickTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
            _commitPickTimer.Tick += (_, _) =>
            {
                _commitPickTimer.Stop();
                ApplyCommitSelection();
            };
        }
        _commitPickTimer.Stop();
        _commitPickTimer.Start();
    }

    /// <summary>
    /// 一覧で選んだ行を表示へ写す。選んだ行の<b>いちばん新しいものからいちばん古いものまで</b>を 1 つの範囲として出す
    /// （Ctrl で飛び飛びに選んでも、間は埋まる——差分は連続した 2 点の間でしか取れない）。何も選んでいなければ全体。
    /// </summary>
    internal void ApplyCommitSelection(bool quiet = false)
    {
        if (_scope is not { } scope || !ReferenceEquals(_rowsScope, scope)) return;
        var selected = CommitRows.Select((row, index) => (row, index)).Where(x => x.row.IsSelected).ToList();
        if (selected.Count == 0)
        {
            ApplyWholeScope(quiet);
            return;
        }
        IsWholeScopeShown = false;
        var newer = selected[0].row;
        var older = selected[^1].row;
        // 間を埋めた行も選んで見せる（見えている選択と、出している範囲を食い違わせない）。
        _syncingCommitSelection = true;
        try
        {
            for (var i = selected[0].index; i <= selected[^1].index; i++)
                CommitRows[i].IsSelected = true;
        }
        finally { _syncingCommitSelection = false; }

        var from = older.IsWorking ? scope.Tip : older.FirstParent ?? GitHistoryService.EmptyTreeHash;
        var to = newer.IsWorking ? null : newer.Hash;
        var count = selected[^1].index - selected[0].index + 1 - (newer.IsWorking ? 1 : 0);
        // 札は短く（ヘッダーの幅で切れる）：1 つなら「ハッシュ 件名」、範囲なら「古い 〜 新しい（N 件）」。
        var label = newer.IsWorking && older.IsWorking ? "作業中の変更"
            : ReferenceEquals(newer, older) ? $"{newer.ShortHash} {Trim(newer.Subject)}"
            : $"{older.ShortHash} 〜 {(newer.IsWorking ? "作業中" : newer.ShortHash)}（{count} 件）";
        ApplyScopeRange(from, to, label, single: ReferenceEquals(newer, older) && !newer.IsWorking, quiet);
    }

    private static string Trim(string text) => text.Length <= 24 ? text : text[..23] + "…";

    /// <summary>
    /// 範囲の中の 2 点を出す（範囲は保つ）。<paramref name="to"/> が null なら作業中まで：選んでいるリポジトリの作業中の変更
    /// だけならいつもの作業ツリーの表示（編集・ステージができる）、それ以外はワークツリーの状態を固めた 2 点比較。
    /// </summary>
    private void ApplyScopeRange(string from, string? to, string label, bool single, bool quiet = false)
    {
        if (_scope is not { } scope) return;
        _loaded = true;
        var forceRefresh = false;
        if (to is null && from == scope.Tip
            && string.Equals(DiffRepositoryRouting.SelectedRepository(_git), scope.Root, StringComparison.OrdinalIgnoreCase))
        {
            SetCommitRange(null);
            GitTargetLabel = "";
            OnPropertyChanged(nameof(CanOpenCommitInGit));
            UpdateCanDiscard();
            if (!CompareBase.IsWorkingTree)
            {
                _applyingScope = true;
                try { CompareBase.ResetToWorkingTree(); }   // Changed 経由で読み直す
                finally { _applyingScope = false; }
                return;
            }
        }
        else if (to is null)
        {
            SetCommitRange(null);
            _rangeRepository = scope.Root;
            _pendingRange = new DiffOpenTarget.PointsRange(
                GitCompareEndpoint.Ref(from),
                new GitCompareEndpoint(GitCompareEndpointKind.Worktree, scope.Root, scope.Label.Length > 0 ? $"{scope.Label}（作業中）" : "作業中"),
                FromMergeBase: false, label);
            GitTargetLabel = label;
            // 一覧・本文は空にしない：2 点を固める間は今の一覧を出したままにして、組み上がったら差し替える
            // （空にしてから出し直すと、場所を移るたびに一覧と本文が消えて出直してチカチカする）。
            forceRefresh = true;   // 中身の見た目が同じ一覧でも、範囲が変わったので本文ごと組み直す
        }
        else
        {
            _rangeRepository = scope.Root;
            SetCommitRange((single ? null : from, to));
            GitTargetLabel = label;
        }
        OnPropertyChanged(nameof(CanOpenCommitInGit));
        UpdateCanDiscard();
        if (!IsGitMode)
            IsGitMode = true;
        else
            _ = RefreshAsync(forceRefresh, quiet);
    }
}
