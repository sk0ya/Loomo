using System.Diagnostics;
using System.IO;
using System.Text.Json;
using sk0ya.Loomo.Services;
using sk0ya.Loomo.Services.ClaudeCode;

namespace sk0ya.Loomo.Tests;

/// <summary>Claude の会話でしたこと（§15.4）：記録からコミットと最後のターンの変更を読み、起点を決める。</summary>
public sealed class ClaudeSessionWorkTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "loomo-session-work", Guid.NewGuid().ToString("N"));

    public ClaudeSessionWorkTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
                File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(_root, recursive: true);
        }
        catch { }
    }

    [Fact]
    public void 記録からコミットを古い順に拾い_最後のターンで変えたかを見る()
    {
        var lines = new[]
        {
            Prompt("直して", @"C:\repo"),
            ToolUse("t1", "Edit", new { file_path = @"C:\repo\a.cs" }),
            ToolResult("t1", "ok"),
            ToolUse("t2", "Bash", new { command = "git commit -m 'fix'" }),
            ToolResult("t2", "[main 1a2b3c4] fix\n 1 file changed"),
            ToolUse("t3", "Bash", new { command = "git commit --amend --no-edit" }),
            ToolResult("t3", "[main (root-commit) 9f8e7d6] fix\n"),
            Prompt("説明して", @"C:\repo\.claude\worktrees\wt"),
            ToolUse("t4", "Read", new { file_path = @"C:\repo\a.cs" }),
            ToolResult("t4", "..."),
            ToolUse("t5", "Bash", new { command = "echo '[main abcdef1] not git'" }),
            ToolResult("t5", "[main abcdef1] not git"),
        };

        var work = ClaudeSessionWorkReader.Parse(lines);

        Assert.Equal(["1a2b3c4", "9f8e7d6"], work.Commits.Where(c => c.SearchPaths is null).Select(c => c.Hash));
        Assert.All(work.Commits.Where(c => c.SearchPaths is null), c => Assert.Equal(@"C:\repo", c.Directory));
        // git でないコマンドの結果の行は候補（本物かは場所で確かめる）。
        Assert.Equal("abcdef1", Assert.Single(work.Commits, c => c.SearchPaths is not null).Hash);
        Assert.Equal([@"C:\repo\a.cs"], work.WrittenFiles);
        Assert.False(work.LastTurnChanged);   // 最後の頼みごとは読んだだけ（git でない echo は数えない）
        Assert.Equal(@"C:\repo\.claude\worktrees\wt", work.Cwd);   // 会話の途中で移った先
    }

    [Fact]
    public void 失敗した編集は変更に数えず_成功した編集とコミットは数える()
    {
        Assert.False(ClaudeSessionWorkReader.Parse([
            Prompt("直して", @"C:\repo"),
            ToolUse("t1", "Edit", new { file_path = "a" }),
            ToolResult("t1", "String not found", isError: true),
        ]).LastTurnChanged);
        Assert.True(ClaudeSessionWorkReader.Parse([
            Prompt("直して", @"C:\repo"),
            ToolUse("t1", "Write", new { file_path = "a" }),
            ToolResult("t1", "ok"),
        ]).LastTurnChanged);
        Assert.True(ClaudeSessionWorkReader.Parse([
            Prompt("コミットして", @"C:\repo"),
            ToolUse("t1", "Bash", new { command = "git commit -am x" }),
            ToolResult("t1", "[feature/x 0123abc] x"),
        ]).LastTurnChanged);
    }

    [Fact]
    public void 静かなコミットはハッシュの代わりに動かした間を覚える_PowerShell_の道具も数える()
    {
        var work = ClaudeSessionWorkReader.Parse([
            Prompt("直してコミットして", @"C:\repo"),
            At(ToolUse("t1", "Bash", new { command = "git add -A && git commit -q -F - <<'EOF'\nfix\nEOF" }), "2026-12-05T07:00:00.500Z"),
            At(ToolResult("t1", "warning: CRLF will be replaced by LF in a.cs."), "2026-12-05T07:00:02.100Z"),
            At(ToolUse("t2", "PowerShell", new { command = "git -C C:\\other commit -q -m x" }), "2026-12-05T07:01:00Z"),
            At(ToolResult("t2", ""), "2026-12-05T07:01:01Z"),
            At(ToolUse("t3", "Bash", new { command = "git commit -q -m nothing" }), "2026-12-05T07:02:00Z"),
            At(ToolResult("t3", "nothing to commit", isError: true), "2026-12-05T07:02:01Z"),
        ]);

        Assert.True(work.LastTurnChanged);   // 編集のツールを使わずコミットだけでも、このターンで変えた
        Assert.Collection(work.Commits,
            c =>
            {
                Assert.Equal("", c.Hash);
                Assert.Equal(@"C:\repo", c.Directory);
                Assert.Equal(DateTimeOffset.Parse("2026-12-05T07:00:00.500Z"), c.Window!.Value.From);
                Assert.Equal(DateTimeOffset.Parse("2026-12-05T07:00:02.100Z"), c.Window!.Value.To);
            },
            c => Assert.Equal(@"C:\other", c.Directory));   // 失敗したコミットは覚えない
    }

    [Fact]
    public async Task 静かなコミットは動かした間の_reflog_から拾って起点にする()
    {
        var repo = Repo("quiet");
        var before = Git(repo, "rev-parse", "HEAD").Trim();
        var from = DateTimeOffset.UtcNow.AddSeconds(-1);
        Commit(repo, "b.txt", "first by claude");
        var first = Git(repo, "rev-parse", "HEAD").Trim();
        Commit(repo, "c.txt", "second by claude");
        var window = (from, DateTimeOffset.UtcNow.AddSeconds(1));
        var git = new GitService(new FakeWorkspaceService(repo));

        var scope = await ClaudeWorkScopeResolver.ResolveAsync(git,
            new ClaudeSessionWork([new("", repo) { Window = window }], true, repo));

        Assert.Equal(before, scope!.StartCommit);
        Assert.Equal(2, scope.CommitCount);
        Assert.Contains(first, scope.SessionCommits);

        // 間の外のコミットは拾わない。
        var earlier = await ClaudeWorkScopeResolver.ResolveAsync(git,
            new ClaudeSessionWork([new("", repo) { Window = (from.AddHours(-2), from.AddHours(-1)) }], true, repo));
        Assert.Equal(Git(repo, "rev-parse", "HEAD").Trim(), earlier!.StartCommit);
    }

    [Fact]
    public async Task git_の見えないスクリプトのコミットも結果の行から拾い_名前の出たパスのリポジトリで探す()
    {
        // ハーネスのリポジトリでスクリプトを動かし、コミットは -Repo に渡した別のリポジトリへ。
        var harness = Repo("harness");
        var product = Repo("product");
        var start = Git(product, "rev-parse", "HEAD").Trim();
        Commit(product, "lib.cs", "スクリプトのコミット");
        var hash = Git(product, "rev-parse", "--short", "HEAD").Trim();
        var work = ClaudeSessionWorkReader.Parse([
            Prompt("コミットして", harness),
            ToolUse("s1", "PowerShell", new { command = $"./tools/Commit-Work.ps1 -Repo {product} -Message x" }),
            ToolResult("s1", $"[main {hash}] スクリプトのコミット\n 1 file changed"),
            ToolUse("s2", "Bash", new { command = $"echo '[main 0123456] 文字だけ' {product}" }),
            ToolResult("s2", "[main 0123456] 文字だけ"),
        ]);

        var places = await ClaudeWorkScopeResolver.ResolveAllAsync(new GitService(new FakeWorkspaceService(harness)), work);

        // cwd（harness）にそのハッシュは無いので、名前の出た product で見つける。どこにも無いハッシュ（echo）は数えない。
        var scope = Assert.Single(places.Repositories);
        Assert.Equal(product, scope.RepositoryRoot);
        Assert.Equal(start, scope.StartCommit);
        Assert.Equal([Git(product, "rev-parse", "HEAD").Trim()], scope.SessionCommits);
        Assert.Contains(Path.Combine(product, "lib.cs"), scope.SessionFiles);
    }

    [Fact]
    public void reflog_の行を読み_コミットを作った動きだけを間で拾う()
    {
        var reflog = ClaudeWorkScopeResolver.ParseReflog(string.Join("\n",
            "c3\tHEAD@{1000010}\tcommit (amend): x",
            "c2\tHEAD@{1000005}\treset: moving to HEAD~1",
            "c1\tHEAD@{1000004}\trebase (pick): y",
            "c0\tHEAD@{1000003}\tcommit: z",
            "old\tHEAD@{999000}\tcommit: old"));
        var at = DateTimeOffset.FromUnixTimeSeconds(1000004);

        // 秒の切り捨てぶん前後 1 秒。rebase は作り直しなので数えない（会話のコミットなら元のハッシュから追う）。
        Assert.Equal(["c0"], ClaudeWorkScopeResolver.CommitsIn(reflog, (at, at)));
        Assert.Equal(["c0", "c3"], ClaudeWorkScopeResolver.CommitsIn(reflog, (at, at.AddSeconds(9))));

        // 早送りのマージ・リベースの始まりは、取り込んだ先（ほかの人のコミット）へ移っただけ。
        var moved = ClaudeWorkScopeResolver.ParseReflog(string.Join("\n",
            "m2\tHEAD@{1000002}\tmerge main: Merge made by the 'ort' strategy.",
            "ff\tHEAD@{1000001}\tmerge main: Fast-forward",
            "up\tHEAD@{1000000}\trebase (start): checkout main"));
        Assert.Equal(["m2"], ClaudeWorkScopeResolver.CommitsIn(moved, (DateTimeOffset.FromUnixTimeSeconds(1000000), DateTimeOffset.FromUnixTimeSeconds(1000002))));
    }

    [Fact]
    public void リベースだけのコマンドはコミットを作ったことにしない_履歴を動かすコマンドの印を付ける()
    {
        var work = ClaudeSessionWorkReader.Parse([
            Prompt("取り込んで", @"C:\repo"),
            At(ToolUse("r1", "Bash", new { command = "git fetch && git rebase origin/main" }), "2026-12-05T07:00:00Z"),
            At(ToolResult("r1", "Successfully rebased and updated refs/heads/main."), "2026-12-05T07:00:02Z"),
            At(ToolUse("r2", "Bash", new { command = "git rebase --continue" }), "2026-12-05T07:01:00Z"),
            At(ToolResult("r2", "[detached HEAD 1a2b3c4] 人のコミット\n"), "2026-12-05T07:01:01Z"),
            At(ToolUse("r3", "Bash", new { command = "git pull --rebase -q" }), "2026-12-05T07:02:00Z"),
            At(ToolResult("r3", ""), "2026-12-05T07:02:01Z"),
            At(ToolUse("c1", "Bash", new { command = "git commit -q -m x && git pull --rebase" }), "2026-12-05T07:03:00Z"),
            At(ToolResult("c1", ""), "2026-12-05T07:03:01Z"),
            At(ToolUse("s1", "Bash", new { command = "sed -i 's/a/b/' a.txt" }), "2026-12-05T07:04:00Z"),
            At(ToolResult("s1", ""), "2026-12-05T07:04:01Z"),
        ]);

        // コミットしたコマンドだけ（リベースだけのコマンドの結果の行・間は拾わない）。
        var commit = Assert.Single(work.Commits);
        Assert.Equal(DateTimeOffset.Parse("2026-12-05T07:03:00Z"), commit.Window!.Value.From);
        Assert.Equal([true, true, true, true, false], work.ShellRuns.Select(run => run.MovesHistory));
    }

    [Fact]
    public async Task リベースで取り込んだコミットは会話の変更にせず_作り直した会話のコミットへ付け替える()
    {
        var repo = Repo("rebase");
        Git(repo, "branch", "-M", "main");
        Git(repo, "checkout", "-q", "-b", "feature");
        // この会話：feature で mine.txt をコミットした。
        Commit(repo, "mine.txt", "会話のコミット");
        var made = Git(repo, "rev-parse", "HEAD").Trim();
        // ほかの人：main に other.txt をコミットした（作者も時刻も違う）。
        Git(repo, "checkout", "-q", "main");
        CommitAs(repo, "other.txt", "人のコミット", "other@example.com", "2026-01-01T00:00:00Z");
        var upstream = Git(repo, "rev-parse", "HEAD").Trim();
        Git(repo, "checkout", "-q", "feature");
        // この会話：git rebase main（取り込んだ other.txt はこの間に作業ツリーへ書かれる）。
        var from = DateTimeOffset.UtcNow.AddSeconds(-1);
        Git(repo, "-c", "user.name=t", "-c", "user.email=t@t", "rebase", "-q", "main");
        var to = DateTimeOffset.UtcNow.AddSeconds(1);
        var rebased = Git(repo, "rev-parse", "HEAD").Trim();
        Assert.NotEqual(made, rebased);
        // リベースのあとも作業中の変更を続けた。
        File.WriteAllText(Path.Combine(repo, "mine.txt"), "続きの作業");
        var lines = new[]
        {
            Prompt("直して", repo),
            ToolUse("g1", "Bash", new { command = "git add mine.txt && git commit -m x" }),
            ToolResult("g1", $"[feature {made[..7]}] 会話のコミット"),
            At(ToolUse("g2", "Bash", new { command = "git rebase main" }), from.ToString("O")),
            At(ToolResult("g2", "Successfully rebased and updated refs/heads/feature."), to.ToString("O")),
            ToolUse("w1", "Edit", new { file_path = Path.Combine(repo, "mine.txt") }),
            ToolResult("w1", "ok"),
        };
        var git = new GitService(new FakeWorkspaceService(repo));

        var scope = Assert.Single((await ClaudeWorkScopeResolver.ResolveAllAsync(git, ClaudeSessionWorkReader.Parse(lines))).Repositories);

        Assert.Equal(upstream, scope.StartCommit);       // 取り込んだ先の後から（人のコミットは範囲に入らない）
        Assert.Equal([rebased], scope.SessionCommits);   // 作り直した会話のコミット
        Assert.Equal(1, scope.CommitCount);
        Assert.Equal([Path.Combine(repo, "mine.txt")], scope.SessionFiles);
        Assert.DoesNotContain(scope.ChangedFiles, f => f.Path == "other.txt");
        Assert.Equal(1, scope.CountSessionFiles(scope.ChangedFiles.Select(f => (f.Path, f.OrigPath))));
    }

    [Fact]
    public async Task amend_で作り直した会話のコミットも付け替える()
    {
        var repo = Repo("amend");
        var before = Git(repo, "rev-parse", "HEAD").Trim();
        // 作者の時刻を最初のコミットとずらす（同じ秒の同じ作者が幾つもあると、件名で絞る——amend で件名を変えると当たらない）。
        CommitAs(repo, "mine.txt", "会話のコミット", "t@t", "2026-02-01T00:00:00Z");
        var made = Git(repo, "rev-parse", "HEAD").Trim();
        Git(repo, "-c", "user.name=t", "-c", "user.email=t@t", "commit", "-q", "--amend", "-m", "件名を直した");
        var amended = Git(repo, "rev-parse", "HEAD").Trim();
        var git = new GitService(new FakeWorkspaceService(repo));

        var scope = await ClaudeWorkScopeResolver.ResolveAsync(git, new ClaudeSessionWork([new(made[..7], repo)], true, repo));

        Assert.Equal(before, scope!.StartCommit);
        Assert.Equal([amended], scope.SessionCommits);
    }

    [Fact]
    public async Task 起点は会話で最初に作ったコミットの親_書き直されて辿れないものは飛ばす()
    {
        var repo = Repo("repo");
        var before = Git(repo, "rev-parse", "HEAD").Trim();
        Commit(repo, "b.txt", "first by claude");
        var first = Git(repo, "rev-parse", "HEAD").Trim();
        Commit(repo, "c.txt", "second by claude");
        var git = new GitService(new FakeWorkspaceService(repo));

        // 記録の最初のハッシュは amend で消えた（どこからも辿れない）もの。
        var scope = await ClaudeWorkScopeResolver.ResolveAsync(git,
            new ClaudeSessionWork([new("deadbee", null), new(first[..7], null), new("0000000", null)], true, Path.Combine(repo, "sub")));

        Assert.NotNull(scope);
        Assert.Equal(repo, scope.RepositoryRoot);
        Assert.Equal(before, scope.StartCommit);
        Assert.Equal(2, scope.CommitCount);
        Assert.False(scope.IsWorktree);

        // まだコミットしていない会話：起点は HEAD（作業中の変更だけ）。
        var none = await ClaudeWorkScopeResolver.ResolveAsync(git, new ClaudeSessionWork([], true, repo));
        Assert.Equal(Git(repo, "rev-parse", "HEAD").Trim(), none!.StartCommit);
        Assert.Equal(0, none.CommitCount);
    }

    [Fact]
    public async Task ワークツリーで作業した会話はそのワークツリーを範囲にする()
    {
        var repo = Repo("main");
        var worktree = Path.Combine(_root, "wt-feature");
        Git(repo, "worktree", "add", "-q", "-b", "feature", worktree);
        Commit(worktree, "w.txt", "in worktree");
        var made = Git(worktree, "rev-parse", "--short", "HEAD").Trim();
        var git = new GitService(new FakeWorkspaceService(repo));

        var scope = await ClaudeWorkScopeResolver.ResolveAsync(git, new ClaudeSessionWork([new(made, null)], true, worktree));

        Assert.NotNull(scope);
        Assert.Equal(worktree, scope.RepositoryRoot);
        Assert.True(scope.IsWorktree);
        Assert.Equal("wt-feature", scope.Label);
        Assert.Equal(Git(repo, "rev-parse", "HEAD").Trim(), scope.StartCommit);
        Assert.Equal(1, scope.CommitCount);
    }

    [Fact]
    public async Task 作業フォルダーとは別のリポジトリ_ワークツリー_git_の外に書いた会話は_場所ごとに範囲を持つ()
    {
        // ハーネスのリポジトリで動かし、成果物は別のリポジトリ（product）とそのワークツリー（wt-api）へ。
        var harness = Repo("harness");
        var product = Repo("product");
        var productStart = Git(product, "rev-parse", "HEAD").Trim();
        var worktree = Path.Combine(_root, "wt-api");
        Git(product, "worktree", "add", "-q", "-b", "api", worktree);
        var worktreeStart = Git(worktree, "rev-parse", "HEAD").Trim();
        Commit(product, "lib.cs", "product の変更");
        var productCommit = Git(product, "rev-parse", "--short", "HEAD").Trim();
        Commit(worktree, "api.cs", "api の変更");
        var worktreeCommit = Git(worktree, "rev-parse", "--short", "HEAD").Trim();
        File.WriteAllText(Path.Combine(product, "lib.cs"), "作業中");
        var plain = Path.Combine(_root, "notes");
        Directory.CreateDirectory(plain);
        var lines = new[]
        {
            Prompt("作って", harness),
            ToolUse("w1", "Write", new { file_path = Path.Combine(product, "lib.cs") }),
            ToolResult("w1", "ok"),
            ToolUse("g1", "Bash", new { command = $"git -C \"{product}\" commit -am x" }),
            ToolResult("g1", $"[main {productCommit}] product の変更"),
            ToolUse("w2", "Edit", new { file_path = Path.Combine(worktree, "api.cs") }),
            ToolResult("w2", "ok"),
            ToolUse("g2", "Bash", new { command = $"cd {worktree.Replace('\\', '/')} && git commit -am y" }),
            ToolResult("g2", $"[api {worktreeCommit}] api の変更"),
            ToolUse("w3", "Write", new { file_path = Path.Combine(plain, "memo.md") }),
            ToolResult("w3", "ok"),
        };
        var work = ClaudeSessionWorkReader.Parse(lines);
        Assert.Equal(product, work.Commits[0].Directory);
        Assert.Equal(worktree, work.Commits[1].Directory);

        var places = await ClaudeWorkScopeResolver.ResolveAllAsync(new GitService(new FakeWorkspaceService(harness)), work);

        // 作業フォルダー（harness）には書いていないので出ない。product・ワークツリーの順（触った順）。
        Assert.Equal([product, worktree], places.Repositories.Select(s => s.RepositoryRoot));
        var p = places.Repositories[0];
        Assert.Equal(productStart, p.StartCommit);
        Assert.False(p.IsWorktree);
        Assert.Equal(Git(product, "symbolic-ref", "--short", "HEAD").Trim(), p.Branch);
        Assert.Single(p.SessionCommits);
        var w = places.Repositories[1];
        Assert.True(w.IsWorktree);
        Assert.Equal(worktreeStart, w.StartCommit);
        Assert.Equal("wt-api", w.Label);
        Assert.Equal([Path.Combine(plain, "memo.md")], places.OutsideGitFiles);
    }

    [Fact]
    public async Task 消したワークツリーは見つからない場所として残す()
    {
        var gone = Path.Combine(_root, "deleted-wt");
        var work = new ClaudeSessionWork([], true, null) { WrittenFiles = [Path.Combine(gone, "a.cs")] };
        Directory.CreateDirectory(gone);
        File.WriteAllText(Path.Combine(gone, ".git"), "gitdir: C:/nowhere/.git/worktrees/deleted-wt");

        var places = await ClaudeWorkScopeResolver.ResolveAllAsync(new GitService(new FakeWorkspaceService(_root)), work);

        Assert.True(Assert.Single(places.Repositories).Missing);
    }

    [Fact]
    public async Task 消したワークツリーは外側のリポジトリに数えず_コミットしていたら見つからない場所にする()
    {
        var repo = Repo("main");
        var worktree = Path.Combine(repo, ".claude", "worktrees", "wt");
        Git(repo, "worktree", "add", "-q", "-b", "wt", worktree);
        Commit(worktree, "w.txt", "in worktree");
        var made = Git(worktree, "rev-parse", "--short", "HEAD").Trim();
        Git(repo, "worktree", "remove", "--force", worktree);
        var git = new GitService(new FakeWorkspaceService(repo));
        var written = Path.Combine(worktree, "src", "a.cs");

        var committed = await ClaudeWorkScopeResolver.ResolveAllAsync(git,
            new ClaudeSessionWork([new(made, worktree)], true, null) { WrittenFiles = [written] });
        var place = Assert.Single(committed.Repositories);
        Assert.True(place.Missing);
        Assert.False(place.Unborn);
        Assert.Equal(worktree, place.RepositoryRoot);
        Assert.Empty(committed.OutsideGitFiles);

        // 書いただけ（コミットなし）なら、いま見せるものは無い。外側の main の変更にはしない。
        var writtenOnly = await ClaudeWorkScopeResolver.ResolveAllAsync(git,
            new ClaudeSessionWork([], true, null) { WrittenFiles = [written] });
        Assert.Empty(writtenOnly.Repositories);
        Assert.Empty(writtenOnly.OutsideGitFiles);
    }

    [Fact]
    public async Task リポジトリの中で消したフォルダーはそのリポジトリの変更に数える()
    {
        var repo = Repo("repo");
        Directory.CreateDirectory(Path.Combine(repo, "old"));
        Commit(repo, Path.Combine("old", "x.txt"), "tracked");
        Directory.Delete(Path.Combine(repo, "old"), recursive: true);

        var places = await ClaudeWorkScopeResolver.ResolveAllAsync(new GitService(new FakeWorkspaceService(repo)),
            new ClaudeSessionWork([], true, null) { WrittenFiles = [Path.Combine(repo, "old", "x.txt")] });

        var scope = Assert.Single(places.Repositories);
        Assert.Equal(repo, scope.RepositoryRoot);
        Assert.False(scope.Missing);
    }

    [Fact]
    public async Task コミットがまだ無いリポジトリは見つからないではなくコミット前として残す()
    {
        var fresh = Path.Combine(_root, "fresh");
        Directory.CreateDirectory(fresh);
        Git(fresh, "init", "-q");
        File.WriteAllText(Path.Combine(fresh, "a.txt"), "new");

        var places = await ClaudeWorkScopeResolver.ResolveAllAsync(new GitService(new FakeWorkspaceService(fresh)),
            new ClaudeSessionWork([], true, null) { WrittenFiles = [Path.Combine(fresh, "a.txt")] });

        var scope = Assert.Single(places.Repositories);
        Assert.True(scope.Missing);
        Assert.True(scope.Unborn);
    }

    [Fact]
    public async Task この会話のファイルは書いたファイルと会話のコミットのファイル_ほかのタブや人の変更は入らない()
    {
        var repo = Repo("shared");
        Commit(repo, "other.txt", "人のファイル");
        Commit(repo, "mine.txt", "会話が書くファイル");
        var start = Git(repo, "rev-parse", "HEAD").Trim();
        // この会話：mine.txt を書き、日本語名のファイルをコミットした。
        Commit(repo, "会話の.txt", "会話のコミット");
        var made = Git(repo, "rev-parse", "--short", "HEAD").Trim();
        File.WriteAllText(Path.Combine(repo, "mine.txt"), "会話が書いた");
        // ほかのタブの Claude・人の手：other.txt と a.txt を書き換えた（作業中）。
        File.WriteAllText(Path.Combine(repo, "other.txt"), "人が書いた");
        File.WriteAllText(Path.Combine(repo, "a.txt"), "別のタブが書いた");
        var lines = new[]
        {
            Prompt("直して", repo),
            ToolUse("w1", "Edit", new { file_path = Path.Combine(repo, "mine.txt") }),
            ToolResult("w1", "ok"),
            ToolUse("g1", "Bash", new { command = "git commit -am x" }),
            ToolResult("g1", $"[main {made}] 会話のコミット"),
        };
        var git = new GitService(new FakeWorkspaceService(repo));

        var places = await ClaudeWorkScopeResolver.ResolveAllAsync(git, ClaudeSessionWorkReader.Parse(lines));

        var scope = Assert.Single(places.Repositories);
        Assert.Equal(start, scope.StartCommit);
        Assert.Equal(
            new[] { Path.Combine(repo, "mine.txt"), Path.Combine(repo, "会話の.txt") }.Order(StringComparer.OrdinalIgnoreCase),
            scope.SessionFiles.Order(StringComparer.OrdinalIgnoreCase));
        var changed = (await git.For(repo).GetCompareChangesAsync(scope.StartCommit)).Files;
        Assert.Equal(4, changed.Count);
        Assert.Equal(2, scope.CountSessionFiles(changed.Select(f => (f.Path, f.OrigPath))));
    }

    [Fact]
    public async Task コマンドで書いたファイルも会話のファイル_ワークツリーとgitの外も拾い_通っただけの場所は足さない()
    {
        var repo = Repo("main");
        Commit(repo, "edited.txt", "元");
        Commit(repo, "gone.txt", "消すファイル");
        Commit(repo, "moved.txt", "動かすファイル");
        var worktree = Repo("wt");        // ワークツリーの代わり（場所として別のリポジトリ）
        var readOnly = Repo("readonly");  // コマンドで読んだだけ
        var outside = Path.Combine(_root, "scratch");
        Directory.CreateDirectory(outside);
        var old = DateTime.UtcNow.AddHours(-1);
        var from = DateTimeOffset.UtcNow.AddSeconds(-5);

        // この会話のコマンドが書いた：sed -i・cat > の新しいファイル・rm・mv・ワークツリーへ cd して書いた・git の外へ書いた。
        File.WriteAllText(Path.Combine(repo, "edited.txt"), "sed で書いた");
        File.WriteAllText(Path.Combine(repo, "made.txt"), "cat で作った");
        File.Delete(Path.Combine(repo, "gone.txt"));
        Git(repo, "mv", "moved.txt", "renamed.txt");
        File.SetLastWriteTimeUtc(Path.Combine(repo, "renamed.txt"), old);   // mv は更新時刻を変えない
        File.WriteAllText(Path.Combine(worktree, "a.txt"), "ワークツリーで書いた");
        File.WriteAllText(Path.Combine(outside, "note.txt"), "外に書いた");
        File.WriteAllText(Path.Combine(outside, "read.txt"), "読んだだけ");
        File.SetLastWriteTimeUtc(Path.Combine(outside, "read.txt"), old);
        File.WriteAllText(Path.Combine(readOnly, "a.txt"), "人が前に書いた");
        File.SetLastWriteTimeUtc(Path.Combine(readOnly, "a.txt"), old);
        // ほかのタブ・人：コマンドの間の外に書き換えた。
        File.WriteAllText(Path.Combine(repo, "other.txt"), "人が書いた");
        File.SetLastWriteTimeUtc(Path.Combine(repo, "other.txt"), old);
        var to = DateTimeOffset.UtcNow.AddSeconds(1);
        static string Stamp(DateTimeOffset at) => at.ToString("O");
        static string Slash(string path) => path.Replace('\\', '/');

        var lines = new[]
        {
            Prompt("直して", repo),
            At(ToolUse("b1", "Bash", new { command = "sed -i 's/元/x/' edited.txt && cat > made.txt <<'EOF'\nx\nEOF\nrm gone.txt && git mv moved.txt renamed.txt" }), Stamp(from)),
            At(ToolResult("b1", ""), Stamp(to)),
            At(ToolUse("b2", "Bash", new { command = $"cd {Slash(worktree)}\necho x > a.txt" }), Stamp(from)),
            At(ToolResult("b2", ""), Stamp(to)),
            At(ToolUse("b3", "PowerShell", new { command = $"Set-Content -Path '{Path.Combine(outside, "note.txt")}' x; Get-Content '{Path.Combine(outside, "read.txt")}'" }), Stamp(from)),
            At(ToolResult("b3", ""), Stamp(to)),
            At(ToolUse("b4", "Bash", new { command = $"cat {Slash(Path.Combine(readOnly, "a.txt"))}" }), Stamp(from)),
            At(ToolResult("b4", "人が前に書いた"), Stamp(to)),
        };
        var git = new GitService(new FakeWorkspaceService(repo));

        var places = await ClaudeWorkScopeResolver.ResolveAllAsync(git, ClaudeSessionWorkReader.Parse(lines));

        Assert.Equal([repo, worktree], places.Repositories.Select(s => s.RepositoryRoot));   // 読んだだけのリポジトリは場所にしない
        var main = places.Repositories[0];
        Assert.Equal(
            new[] { "edited.txt", "made.txt", "gone.txt", "renamed.txt" }.Select(f => Path.Combine(repo, f)).Order(StringComparer.OrdinalIgnoreCase),
            main.SessionFiles.Order(StringComparer.OrdinalIgnoreCase));
        Assert.Contains(main.ChangedFiles, f => f.Path == "made.txt" && f.Status == '?');   // 未追跡も数える
        Assert.Contains(main.ChangedFiles, f => f.Path == "other.txt");
        Assert.Equal(4, main.CountSessionFiles(main.ChangedFiles.Select(f => (f.Path, f.OrigPath))));
        Assert.Equal([Path.Combine(worktree, "a.txt")], places.Repositories[1].SessionFiles);
        Assert.Equal([Path.Combine(outside, "note.txt")], places.OutsideGitFiles);
    }

    [Fact]
    public void コマンドに名前の出たパスを場所から解く()
    {
        var paths = ClaudeSessionWorkReader.CommandPaths(
            "f=src/a.cs; sed -i 's/x/y/' \"$f\" b.txt --output=out/c.json /c/Work/d.md 2>/dev/null; curl https://x.example/a.js; ls *.cs; echo hello",
            @"C:\repo");
        Assert.Contains(@"C:\repo\src\a.cs", paths);
        Assert.Contains(@"C:\repo\b.txt", paths);
        Assert.Contains(@"C:\repo\out\c.json", paths);
        Assert.Contains(@"C:\Work\d.md", paths);
        Assert.DoesNotContain(paths, p => p.Contains("example", StringComparison.Ordinal) || p.Contains('*') || p.EndsWith("hello", StringComparison.Ordinal));
    }

    [Fact]
    public void サブエージェントの記録の書き込みとコマンドも会話に足す()
    {
        var transcript = Path.Combine(_root, "session.jsonl");
        File.WriteAllLines(transcript, [
            Prompt("直して", @"C:\repo"),
            ToolUse("t1", "Edit", new { file_path = @"C:\repo\a.cs" }),
            ToolResult("t1", "ok"),
        ]);
        var subagents = Path.Combine(_root, "session", "subagents");
        Directory.CreateDirectory(subagents);
        File.WriteAllLines(Path.Combine(subagents, "agent-1.jsonl"), [
            Prompt("ワークツリーで直して", @"C:\repo\.claude\worktrees\w"),
            ToolUse("s1", "Write", new { file_path = "b.cs" }),
            ToolResult("s1", "ok"),
            At(ToolUse("s2", "Bash", new { command = "git commit -am x" }), "2026-12-05T07:00:00Z"),
            At(ToolResult("s2", "[w 1a2b3c4] x"), "2026-12-05T07:00:01Z"),
        ]);

        var work = ClaudeSessionWorkReader.Read(transcript);

        Assert.Equal([@"C:\repo\a.cs", @"C:\repo\.claude\worktrees\w\b.cs"], work.WrittenFiles);
        var commit = Assert.Single(work.Commits);
        Assert.Equal(@"C:\repo\.claude\worktrees\w", commit.Directory);
        Assert.Single(work.ShellRuns);
        Assert.Equal(@"C:\repo", work.Cwd);   // 居た場所は本体のもの
    }

    [Fact]
    public void 名前の一覧は_NUL区切りとコミットの間の改行を読む()
    {
        Assert.Equal(["a.txt", "dir/b c.txt", "日本語.txt"],
            ClaudeWorkScopeResolver.ParseNameList("a.txt\0dir/b c.txt\0\n日本語.txt\0"));
    }

    private static string Prompt(string text, string cwd)
        => JsonSerializer.Serialize(new { type = "user", cwd, message = new { role = "user", content = text } });

    private static string ToolUse(string id, string name, object input)
        => JsonSerializer.Serialize(new
        {
            type = "assistant", cwd = (string?)null,
            message = new { role = "assistant", content = new object[] { new { type = "tool_use", id, name, input } } },
        });

    private static string ToolResult(string id, string text, bool isError = false)
        => JsonSerializer.Serialize(new
        {
            type = "user",
            message = new { role = "user", content = new object[] { new { type = "tool_result", tool_use_id = id, content = text, is_error = isError } } },
        });

    /// <summary>記録の行に時刻を付ける。</summary>
    private static string At(string line, string timestamp)
    {
        var node = System.Text.Json.Nodes.JsonNode.Parse(line)!.AsObject();
        node["timestamp"] = timestamp;
        return node.ToJsonString();
    }

    private string Repo(string name)
    {
        var path = Path.Combine(_root, name);
        Directory.CreateDirectory(path);
        Directory.CreateDirectory(Path.Combine(path, "sub"));
        Git(path, "init", "-q");
        Git(path, "config", "core.autocrlf", "false");
        Commit(path, "a.txt", "initial");
        return path;
    }

    private static void Commit(string repo, string file, string message)
    {
        File.WriteAllText(Path.Combine(repo, file), message);
        Git(repo, "add", file);
        Git(repo, "-c", "user.name=t", "-c", "user.email=t@t", "commit", "-q", "-m", message);
    }

    /// <summary>別の作者・作者の時刻でコミットする（ほかの人のコミット）。</summary>
    private static void CommitAs(string repo, string file, string message, string email, string authorDate)
    {
        File.WriteAllText(Path.Combine(repo, file), message);
        Git(repo, "add", file);
        Git(repo, "-c", "user.name=other", "-c", $"user.email={email}", "commit", "-q", "--date", authorDate, "-m", message);
    }

    internal static string Git(string directory, params string[] args)
    {
        var info = new ProcessStartInfo("git") { WorkingDirectory = directory, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        using var process = Process.Start(info)!;
        var error = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, error.Result);
        return output;
    }
}
