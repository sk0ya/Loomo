using sk0ya.Loomo.Services.ClaudeCode;

namespace sk0ya.Loomo.App.Services;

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

    private const int Limit = 300;

    /// <summary>いまの表示から範囲を決める（札・<c>show_diff</c> 以外の開き方で、一覧を開いたとき）。決められなければ null。</summary>
    /// <param name="points">2点比較で開いたときの要求。</param>
    /// <param name="range">いま出しているコミットの 2 点。null なら作業中の変更。</param>
    /// <param name="baseRef">比較基準の参照（作業ツリーの表示なら null）。</param>
    public static async Task<DiffCommitScope?> DeriveAsync(GitService service, DiffOpenTarget.PointsRange? points,
        (string? From, string To)? range, string? rangeRepository, string label, Func<Task<string?>> baseRef)
    {
        // 2点比較で右がワークツリー：起点（解決済みの左）からそのワークツリーの作業中まで。
        if (points is { To: { Kind: GitCompareEndpointKind.Worktree } place } && range is { From: { } left })
        {
            var worktree = service.ForRepository(place.Value);
            if (await worktree.ResolveCommitAsync("HEAD") is { } worktreeHead && await worktree.ResolveCommitAsync(left) is { } leftCommit)
                return new DiffCommitScope(place.Value, leftCommit, worktreeHead, true, points.Label,
                    $"{DiffOpenTarget.Short(leftCommit)} のあとから {place.Label}まで");
        }
        if (((range is not null ? rangeRepository : null) ?? DiffRepositoryRouting.SelectedRepository(service)) is not { } root) return null;
        var git = service.ForRepository(root);
        if (range is { } shown)
            return await git.ResolveCommitAsync(shown.To) is { } to && await git.ResolveCommitAsync(shown.From ?? to + "^") is { } from
                ? new DiffCommitScope(root, from, to, false, label, $"{DiffOpenTarget.Short(from)} のあとから {DiffOpenTarget.Short(to)} まで")
                : null;
        if (await git.ResolveCommitAsync("HEAD") is not { } head) return null;
        return await baseRef() is { } reference && await git.ResolveCommitAsync(reference) is { } baseCommit
            ? new DiffCommitScope(root, baseCommit, head, true, "", $"{reference} から作業中の変更まで") { StartFollowsTip = baseCommit == head }
            : new DiffCommitScope(root, head, head, true, "", "作業中の変更だけ（点の左の ‹ で前のコミットを足せます）") { StartFollowsTip = true };
    }

    /// <summary>選んだ行のいちばん新しいものからいちばん古いものまでの 2 点（<c>To</c> が null なら作業中まで）と札。
    /// 札は短く（ヘッダーの幅で切れる）：1 つなら「ハッシュ 件名」、範囲なら「古い 〜 新しい（N 件）」。</summary>
    /// <param name="rows">間も含めた行の数。</param>
    public (string From, string? To, string Label) RangeOf(DiffCommitRow newer, DiffCommitRow older, int rows)
    {
        static string Trim(string text) => text.Length <= 24 ? text : text[..23] + "…";
        return (older.IsWorking ? Tip : older.FirstParent ?? GitHistoryService.EmptyTreeHash,
            newer.IsWorking ? null : newer.Hash,
            newer.IsWorking && older.IsWorking ? "作業中の変更"
                : ReferenceEquals(newer, older) ? $"{newer.ShortHash} {Trim(newer.Subject)}"
                : $"{older.ShortHash} 〜 {(newer.IsWorking ? "作業中" : newer.ShortHash)}（{rows - (newer.IsWorking ? 1 : 0)} 件）");
    }

    /// <summary>
    /// 範囲を今の履歴へ付け直す（コミットが作り変えられた・足された・HEAD が動いた）。変わっていない・付け直せないなら null。
    /// </summary>
    /// <param name="sessionSubjects">Claude が作ったコミットの件名（同じ件名の新しいコミットへ印を引き継ぐ）。</param>
    public async Task<DiffCommitScope?> FollowAsync(GitService git, IReadOnlySet<string> sessionSubjects)
    {
        var tip = IncludesWorking
            ? await git.ResolveCommitAsync("HEAD")
            : await FollowCommitAsync(git, Tip);
        if (tip is null) return null;
        var start = Start;
        var startRewritten = false;
        var sessionStartMoved = false;
        // Claude が作ったコミットが作り直された（リベース・amend）：作り直したあとのコミットへ印を付け替え、起点がそのコミットの親だった
        // （＝札が「会話で最初に作ったコミットの親」を起点にした）なら、起点も作り直したコミットの親へ移す。起点をそのままにすると、
        // リベースで取り込んだほかの人のコミットまで範囲に入る（古い起点は取り込んだ先の祖先のまま）。
        IReadOnlyList<string>? followedSession = null;
        if (SessionCommits.Count > 0 && tip != Tip && !StartFollowsTip)
        {
            var lost = new List<string>();
            foreach (var commit in SessionCommits)
                if (!await git.IsAncestorAsync(commit, tip)) lost.Add(commit);
            if (lost.Count > 0)
            {
                followedSession = await ClaudeWorkScopeResolver.FollowRewrittenAsync(git, SessionCommits.ToList(), tip);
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
        }
        if (StartFollowsTip)
            start = tip;
        else if (!startRewritten && start != tip && !await git.IsAncestorAsync(start, tip))
        {
            if (await git.GetMergeBaseAsync(start, tip) is not { } mergeBase) return null;
            start = mergeBase;
            startRewritten = true;
        }
        if (tip == Tip && start == Start) return null;

        var caption = Caption;
        if (!IncludesWorking)
            caption = $"{DiffOpenTarget.Short(start)} のあとから {DiffOpenTarget.Short(tip)} まで";
        if (sessionStartMoved)
            caption += $"（Claude のコミットが作り直されたので、{DiffOpenTarget.Short(start)} のあとから）";
        else if (startRewritten)
            caption += $"（起点のコミットが作り変えられたので、{DiffOpenTarget.Short(start)} のあとから）";
        var followed = this with { Start = start, Tip = tip, Caption = caption };
        if (followedSession is { Count: > 0 })
            followed = followed with { SessionCommits = followedSession.ToHashSet(StringComparer.OrdinalIgnoreCase) };
        else if (sessionSubjects.Count > 0)
        {
            var log = await git.GetLogAsync(new GitLogQuery { BranchRef = $"{start}..{tip}", Limit = Limit });
            var session = SessionCommits.ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var group in log.Where(c => c.IsCommit && c.Hash is not null && sessionSubjects.Contains(c.Subject ?? "")).GroupBy(c => c.Subject))
                if (group.Count() == 1)
                    session.Add(group.Single().Hash!);
            followed = followed with { SessionCommits = session };
        }
        return followed;
    }

    /// <summary><paramref name="commit"/> が今も HEAD から辿れればそのまま。外れていたら（作り変えられた）、分岐点から HEAD までで
    /// 同じ件名のコミットが 1 つだけあればそれ、無ければ元のまま（古いコミットも git にはまだ残っている）。</summary>
    private static async Task<string> FollowCommitAsync(GitService git, string commit)
    {
        if (await git.ResolveCommitAsync("HEAD") is not { } head || await git.IsAncestorAsync(commit, head)) return commit;
        if (await git.GetMergeBaseAsync(commit, head) is not { } mergeBase) return commit;
        var subject = (await git.GetLogAsync(new GitLogQuery { BranchRef = commit, Limit = 1 })).FirstOrDefault(c => c.IsCommit)?.Subject;
        if (string.IsNullOrEmpty(subject)) return commit;
        var log = await git.GetLogAsync(new GitLogQuery { BranchRef = $"{mergeBase}..{head}", Limit = Limit });
        var matches = log.Where(c => c.IsCommit && c.Subject == subject && c.Hash is not null).ToList();
        return matches.Count == 1 ? matches[0].Hash! : commit;
    }

    /// <summary>範囲のコミットと、範囲より先（HEAD まで・範囲に近い順）のコミット、範囲より前がまだあるか。</summary>
    public async Task<(IReadOnlyList<GitLogRow> Commits, IReadOnlyList<GitLogRow> Later, bool HasEarlier)> LoadCommitsAsync(GitService git)
    {
        var commits = Start == Tip
            ? []
            : await git.GetLogAsync(new GitLogQuery { BranchRef = $"{Start}..{Tip}", Limit = Limit });
        // 途中のコミット（作業中まで届かない範囲）を開いたときは、その先（HEAD まで）のコミットも薄く並べる——
        // 前だけでなく先へも選び広げられるように。近いほうから LaterLimit 件まで。
        IReadOnlyList<GitLogRow> laterPool = [];
        if (!IncludesWorking && await git.ResolveCommitAsync("HEAD") is { } head && head != Tip)
        {
            var log = await git.GetLogAsync(new GitLogQuery { BranchRef = $"{Tip}..{head}", FirstParent = true, Limit = Limit });
            laterPool = log.Where(c => c.IsCommit).Reverse().ToList();   // 範囲に近い順
        }
        return (commits, laterPool, await git.ResolveCommitAsync(Start + "^") is not null);
    }
}
