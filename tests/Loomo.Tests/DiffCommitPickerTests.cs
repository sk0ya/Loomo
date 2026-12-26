using System.IO;
using System.Windows.Threading;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Services;

namespace sk0ya.Loomo.Tests;

/// <summary>
/// Diff のコミット一覧（§15.4）を実物の git と実物の VM で通す：範囲（起点から作業中まで）を開くと、範囲のコミットだけが並び、
/// 1 つ選ぶとそのコミットだけ・範囲で選ぶとその間だけ・「全体」で元に戻る。範囲より前は ‹ ・先は › で足せる。
/// </summary>
public sealed class DiffCommitPickerTests : IDisposable
{
    private readonly string _repo = Path.Combine(Path.GetTempPath(), "loomo-commit-picker-" + Guid.NewGuid().ToString("N"));
    private string _start = "";

    public DiffCommitPickerTests()
    {
        Directory.CreateDirectory(_repo);
        Git("init", "-q");
        Git("config", "core.autocrlf", "false");
        Commit("a.txt", "initial");
        _start = Git("rev-parse", "HEAD").Trim();
        Commit("b.txt", "b を足す");
        Commit("c.txt", "c を足す");
        Commit("d.txt", "d を足す");
        File.WriteAllText(Path.Combine(_repo, "e.txt"), "まだコミットしていない");
    }

    public void Dispose()
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(_repo, "*", SearchOption.AllDirectories))
                File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(_repo, recursive: true);
        }
        catch { }
    }

    [Fact]
    public void 範囲のコミットだけが並び_選んだコミットや範囲に絞れて_全体へ戻れる() => RunSta(() =>
    {
        var vm = CreateViewModel();
        var show = vm.ShowAsync(new DiffOpenTarget.CommitScope(_repo, _start, null, "Claude の変更"));
        PumpUntil(() => show.IsCompleted && vm.ScopeCommitCount == 3 && vm.Files.Count == 4);

        // 全体：起点のあとの 3 コミット＋作業中の変更。範囲より前（initial）は並ばない。
        Assert.Equal(["b.txt", "c.txt", "d.txt", "e.txt"], Names(vm));
        Assert.Equal(["作業中の変更（コミット前）", "d を足す", "c を足す", "b を足す"], vm.CommitRows.Select(r => r.Subject));
        Assert.True(vm.IsWholeScopeShown);
        Assert.True(vm.IsCommitPickerOpen);   // 点の段は出しっぱなし（畳むトグルは無い）

        // 1 つ選ぶ：そのコミットだけ。
        vm.CommitRows.Single(r => r.Subject == "c を足す").IsSelected = true;
        PumpUntil(() => vm.Files.Count == 1 && vm.Files[0].DisplayPath == "c.txt");
        Assert.False(vm.IsWholeScopeShown);
        Assert.StartsWith(vm.CommitRows.Single(r => r.Subject == "c を足す").ShortHash, vm.GitTargetLabel);

        // 範囲（飛び飛びに選んでも間は埋まる）：作業中の変更から b まで＝全部。
        vm.CommitRows.First(r => r.IsWorking).IsSelected = true;
        vm.CommitRows.Single(r => r.Subject == "b を足す").IsSelected = true;
        PumpUntil(() => vm.Files.Count == 4);
        Assert.All(vm.CommitRows, row => Assert.True(row.IsSelected));
        Assert.Contains("〜 作業中", vm.GitTargetLabel);

        // コミットだけの範囲：c から d まで。
        foreach (var row in vm.CommitRows) row.IsSelected = false;
        vm.CommitRows.Single(r => r.Subject == "d を足す").IsSelected = true;
        vm.CommitRows.Single(r => r.Subject == "c を足す").IsSelected = true;
        PumpUntil(() => Names(vm).SequenceEqual(["c.txt", "d.txt"]));
        Assert.Contains("（2 件）", vm.GitTargetLabel);

        // 全体へ戻る。
        vm.ShowWholeScopeCommand.Execute(null);
        PumpUntil(() => vm.Files.Count == 4 && vm.IsWholeScopeShown);
        Assert.DoesNotContain(vm.CommitRows, row => row.IsSelected);

        // 範囲より前を足すと、起点（initial）が薄い行で並ぶ。
        var earlier = vm.ShowEarlierCommitsCommand.ExecuteAsync(null);
        PumpUntil(() => earlier.IsCompleted);
        var outside = Assert.Single(vm.CommitRows, row => row.IsOutsideScope);
        Assert.Equal("initial", outside.Subject);
        Assert.False(vm.ShowEarlierCommitsCommand.CanExecute(null));   // 根まで足したら押せない
    });

    [Fact]
    public void 選んでいる変更を入れたコミットの点に輪が付く() => RunSta(() =>
    {
        var vm = CreateViewModel();
        var show = vm.ShowAsync(new DiffOpenTarget.CommitScope(_repo, _start, null, "Claude の変更"));
        PumpUntil(() => show.IsCompleted && vm.ScopeCommitCount == 3 && vm.Files.Count == 4);

        PumpUntil(() => vm.SelectedFile is not null && vm.SideRows.Count > 0);   // 最初のファイルが出るまで（自動選択に上書きされないよう）

        // コミットで入った行 → そのコミットの点。
        vm.SelectedFile = vm.Files.Single(f => f.DisplayPath == "c.txt");
        PumpUntil(() => vm.SideRows.Any(r => r.RightText == "c を足す"));
        vm.JumpToFirstChange();
        PumpUntil(() => vm.CommitRows.Any(r => r.IsOriginOfCurrentChange));
        Assert.Equal("c を足す", Assert.Single(vm.CommitRows, r => r.IsOriginOfCurrentChange).Subject);

        // まだコミットしていない行 → 作業中の点。
        vm.SelectedFile = vm.Files.Single(f => f.DisplayPath == "e.txt");
        PumpUntil(() => vm.SideRows.Any(r => r.RightText == "まだコミットしていない"));
        vm.JumpToFirstChange();
        PumpUntil(() => vm.CommitRows.Any(r => r.IsOriginOfCurrentChange && r.IsWorking));
        Assert.Single(vm.CommitRows, r => r.IsOriginOfCurrentChange);
    });

    [Fact]
    public void 外から別の差分を開くと範囲を捨て_帯は今の表示から作り直す() => RunSta(() =>
    {
        var vm = CreateViewModel();
        var show = vm.ShowAsync(new DiffOpenTarget.CommitScope(_repo, _start, null, "Claude の変更"));
        PumpUntil(() => show.IsCompleted && vm.ScopeCommitCount == 3);
        Assert.True(vm.IsCommitPickerOpen);   // コミットがあれば帯は出ている

        // 開き直さなくても、いま見ている 1 コミットが範囲になって帯に並ぶ。
        var head = Git("rev-parse", "HEAD").Trim();
        var other = vm.ShowAsync(new DiffOpenTarget.CommitRange(null, head, "d"));
        PumpUntil(() => other.IsCompleted && vm.Files.Count == 1 && vm.ScopeCommitCount == 1);
        Assert.Equal("d を足す", Assert.Single(vm.CommitRows).Subject);
        Assert.True(vm.IsCommitPickerOpen);
    });

    [Fact]
    public void 途中のコミットを開くと_その先のコミットも薄く並び_選べば先まで広がる() => RunSta(() =>
    {
        var vm = CreateViewModel();
        var c = Git("rev-parse", "HEAD~1").Trim();   // 「c を足す」
        var show = vm.ShowAsync(new DiffOpenTarget.CommitRange(null, c, "c"));
        PumpUntil(() => show.IsCompleted && vm.ScopeCommitCount == 1 && vm.CommitRows.Count == 2);

        Assert.Equal(["d を足す", "c を足す"], vm.CommitRows.Select(r => r.Subject));
        Assert.True(vm.CommitRows[0].IsOutsideScope);
        Assert.False(vm.CommitRows[1].IsOutsideScope);

        // 先はもう無い（d が HEAD）ので › は押せない。前（b・initial）はあるので ‹ は押せる。
        Assert.False(vm.ShowLaterCommitsCommand.CanExecute(null));
        Assert.True(vm.ShowEarlierCommitsCommand.CanExecute(null));

        // 先の d と c を選ぶ：c から d まで。
        vm.CommitRows[0].IsSelected = true;
        vm.CommitRows[1].IsSelected = true;
        PumpUntil(() => Names(vm).SequenceEqual(["c.txt", "d.txt"]));
    });

    [Fact]
    public void Git_で開くは_選んだコミットか_無ければ範囲の最後のコミットを渡す() => RunSta(() =>
    {
        var vm = CreateViewModel();
        var asked = new List<string>();
        vm.CommitOpenInGitRequested += (_, hash) => asked.Add(hash);
        var show = vm.ShowAsync(new DiffOpenTarget.CommitScope(_repo, _start, null, "Claude の変更"));
        PumpUntil(() => show.IsCompleted && vm.ScopeCommitCount == 3);

        vm.OpenPickedCommitInGitCommand.Execute(null);
        Assert.Equal([Git("rev-parse", "HEAD").Trim()], asked);

        var c = vm.CommitRows.Single(r => r.Subject == "c を足す");
        c.IsSelected = true;
        PumpUntil(() => !vm.IsWholeScopeShown);
        vm.OpenPickedCommitInGitCommand.Execute(null);
        Assert.Equal(c.Hash, asked[^1]);
    });

    [Fact]
    public void 点にカーソルを載せると_そのコミットが触ったファイルの行に印が付く() => RunSta(() =>
    {
        var vm = CreateViewModel();
        var show = vm.ShowAsync(new DiffOpenTarget.CommitScope(_repo, _start, null, "Claude の変更"));
        PumpUntil(() => show.IsCompleted && vm.ScopeCommitCount == 3 && vm.Files.Count == 4);

        var preview = vm.PreviewCommitFilesAsync(vm.CommitRows.Single(r => r.Subject == "c を足す"));
        PumpUntil(() => preview.IsCompleted);
        Assert.Equal(["c.txt"], DiffFileTreeNode.Leaves(vm.FileTree).Where(n => n.IsTouchedByHoveredCommit).Select(n => n.File!.DisplayPath));
        Assert.Equal(4, vm.Files.Count);   // 絞り込みはしない

        var clear = vm.PreviewCommitFilesAsync(null);
        PumpUntil(() => clear.IsCompleted);
        Assert.DoesNotContain(DiffFileTreeNode.Leaves(vm.FileTree), n => n.IsTouchedByHoveredCommit);
    });

    [Fact]
    public void 会話で触ったほかの場所へ切り替えられ_Claude_が作ったコミットに印が付く() => RunSta(() =>
    {
        var other = _repo + "-other";
        Directory.CreateDirectory(other);
        ClaudeSessionWorkTests.Git(other, "init", "-q");
        File.WriteAllText(Path.Combine(other, "x.txt"), "x");
        ClaudeSessionWorkTests.Git(other, "add", "x.txt");
        ClaudeSessionWorkTests.Git(other, "-c", "user.name=t", "-c", "user.email=t@t", "commit", "-q", "-m", "x");
        var otherStart = ClaudeSessionWorkTests.Git(other, "rev-parse", "HEAD").Trim();
        File.WriteAllText(Path.Combine(other, "y.txt"), "作業中");
        try
        {
            var claudeMade = Git("rev-parse", "HEAD~1").Trim();   // 「c を足す」
            var here = new DiffOpenTarget.CommitScope(_repo, _start, null, "ここ") { PlaceName = "here", SessionCommits = [claudeMade] };
            var there = new DiffOpenTarget.CommitScope(other, otherStart, null, "あちら") { PlaceName = "there" };
            var vm = CreateViewModel();
            var show = vm.ShowAsync(here with { Places = [here, there] });
            PumpUntil(() => show.IsCompleted && vm.ScopeCommitCount == 3 && vm.Files.Count == 4);

            Assert.True(vm.HasScopeChoices);
            Assert.Equal(["here", "there"], vm.ScopeChoices.Select(c => c.Name));
            Assert.True(vm.ScopeChoices[0].IsCurrent);
            Assert.Equal(["c を足す"], vm.CommitRows.Where(r => r.IsSessionCommit).Select(r => r.Subject));

            // 移る間も、場所の段・点・一覧は空にならない（空にしてから出し直すとチカチカする）。画面に出るのは
            // ディスパッチャーの手番の合間なので、合間ごとに見る。
            var blanks = new List<string>();
            var move = vm.SwitchScopeCommand.ExecuteAsync(vm.ScopeChoices[1]);
            PumpUntil(() =>
            {
                if (!vm.HasScopeChoices) blanks.Add("場所の段");
                if (vm.CommitRows.Count == 0) blanks.Add("点");
                if (vm.Files.Count == 0) blanks.Add("一覧");
                return move.IsCompleted && vm.Files.Count == 1 && vm.Files[0].DisplayPath == "y.txt"
                    && vm.CommitRows.Any(r => r.IsWorking) && vm.CommitRows.All(r => r.Subject != "d を足す");
            });
            Assert.Empty(blanks.Distinct());
            Assert.True(vm.IsCommitPickerOpen);
            Assert.True(vm.ScopeChoices[1].IsCurrent);
            Assert.Equal(2, vm.ScopeChoices.Count);   // 移った先でもほかの場所へ戻れる
        }
        finally
        {
            try
            {
                foreach (var file in Directory.EnumerateFiles(other, "*", SearchOption.AllDirectories))
                    File.SetAttributes(file, FileAttributes.Normal);
                Directory.Delete(other, recursive: true);
            }
            catch { }
        }
    });

    [Fact]
    public void 札から開くとまずこの会話のファイルだけ_チェックを外すと同じリポジトリのほかの変更も並ぶ() => RunSta(() =>
    {
        var vm = CreateViewModel();
        // この会話が書いたのは c.txt と e.txt。b・d はほかのタブの Claude や人のコミット。
        var show = vm.ShowAsync(new DiffOpenTarget.CommitScope(_repo, _start, null, "Claude の変更")
        {
            SessionFiles = [Path.Combine(_repo, "c.txt"), Path.Combine(_repo, "e.txt")],
        });
        PumpUntil(() => show.IsCompleted && vm.Files.Count == 2);

        Assert.True(vm.HasSessionFileFilter);
        Assert.True(vm.OnlySessionFiles);
        Assert.Equal(["c.txt", "e.txt"], Names(vm));
        Assert.Equal("この会話のファイルだけ（2）", vm.SessionFilterLabel);

        vm.OnlySessionFiles = false;
        PumpUntil(() => vm.Files.Count == 4);

        // この会話のファイルが無いコミットを選ぶと、空の理由とチェックを外す道を言う。
        vm.OnlySessionFiles = true;
        PumpUntil(() => vm.Files.Count == 2);
        vm.CommitRows.Single(r => r.Subject == "b を足す").IsSelected = true;
        PumpUntil(() => vm.Files.Count == 0 && vm.EmptyMessage.Length > 0);
        Assert.Contains("「この会話のファイルだけ」を外す", vm.EmptyMessage);
    });

    [Fact]
    public void 会話のファイルを渡さない開き方には切り替えを出さない() => RunSta(() =>
    {
        var vm = CreateViewModel();
        var show = vm.ShowAsync(new DiffOpenTarget.CommitScope(_repo, _start, null, "Claude の変更"));
        PumpUntil(() => show.IsCompleted && vm.Files.Count == 4);
        Assert.False(vm.HasSessionFileFilter);
    });

    [Fact]
    public void 起点が見つからなければ理由を出したまま止まる() => RunSta(() =>
    {
        var vm = CreateViewModel();
        var show = vm.ShowAsync(new DiffOpenTarget.CommitScope(_repo, "no-such-ref", null, "Claude の変更"));
        PumpUntil(() => show.IsCompleted && vm.EmptyMessage.Length > 0);
        Assert.Empty(vm.Files);
        Assert.Contains("no-such-ref", vm.EmptyMessage);
    });

    [Fact]
    public void 作業中まで見る範囲は_あとから書いたファイルも追いかけて一覧に入れる() => RunSta(() =>
    {
        var vm = CreateViewModel();
        var show = vm.ShowAsync(new DiffOpenTarget.CommitScope(_repo, _start, null, "Claude の変更"));
        PumpUntil(() => show.IsCompleted && vm.Files.Count == 4);
        var e = vm.Files.Single(f => f.DisplayPath == "e.txt");

        // 開いたあとで書き足した・新しく作った → リポジトリが変わった知らせで読み直す。
        File.WriteAllText(Path.Combine(_repo, "e.txt"), "まだコミットしていない\n書き足した\n");
        File.WriteAllText(Path.Combine(_repo, "f.txt"), "あとから作った");
        var refresh = vm.RefreshAfterRepositoryChangeAsync();
        Assert.False(vm.IsBusy);   // 裏の読み直しでは帯を出さない
        PumpUntil(() => refresh.IsCompleted);

        Assert.Equal(["b.txt", "c.txt", "d.txt", "e.txt", "f.txt"], Names(vm));
        Assert.True(vm.IsWholeScopeShown);
        Assert.NotEqual(e.Stats, vm.Files.Single(f => f.DisplayPath == "e.txt").Stats);   // 書き足した行も数える

        // もう一度書いても追いかける（固め直すのは 1 回きりではない）。
        File.WriteAllText(Path.Combine(_repo, "g.txt"), "さらに作った");
        refresh = vm.RefreshAfterRepositoryChangeAsync();
        PumpUntil(() => refresh.IsCompleted);
        Assert.Equal(6, vm.Files.Count);
    });

    [Fact]
    public void コミットを作り変えると_帯の点も本文も新しいコミットへ付け直す() => RunSta(() =>
    {
        var vm = CreateViewModel();
        var oldD = Git("rev-parse", "HEAD").Trim();
        var show = vm.ShowAsync(new DiffOpenTarget.CommitScope(_repo, _start, null, "Claude の変更") { SessionCommits = [oldD] });
        PumpUntil(() => show.IsCompleted && vm.ScopeCommitCount == 3);

        // d を選んで見ている間に amend（件名は同じ・中身を変える）→ 点は新しい d に替わり、選択も付いていく。
        vm.CommitRows.Single(r => r.Subject == "d を足す").IsSelected = true;
        PumpUntil(() => vm.Files.Count == 1 && vm.Files[0].DisplayPath == "d.txt");
        Amend("d.txt", "d を作り直した", "d を足す");
        var newD = Git("rev-parse", "HEAD").Trim();
        var refresh = vm.RefreshAfterRepositoryChangeAsync();
        PumpUntil(() => refresh.IsCompleted && vm.CommitRows.Any(r => r.Hash == newD));
        Assert.DoesNotContain(vm.CommitRows, r => r.Hash == oldD);
        Assert.Equal(3, vm.ScopeCommitCount);
        var amended = Assert.Single(vm.CommitRows, r => r.Hash == newD);
        Assert.True(amended.IsSelected);
        Assert.True(amended.IsSessionCommit);   // Claude が作った印も引き継ぐ
        PumpUntil(() => vm.GitTargetLabel.StartsWith(newD[..7], StringComparison.Ordinal) && vm.Files.Count == 1);

        // 続けて足したコミットも帯に並ぶ（先を今の HEAD へ）。
        Commit("h.txt", "h を足す");
        refresh = vm.RefreshAfterRepositoryChangeAsync();
        PumpUntil(() => refresh.IsCompleted && vm.ScopeCommitCount == 4);
        Assert.Contains(vm.CommitRows, r => r.Subject == "h を足す" && !r.IsOutsideScope);
    });

    [Fact]
    public void 起点のコミットを作り変えると_分岐点から並べ直して作り変えたコミットも範囲に入れる() => RunSta(() =>
    {
        var head = Git("rev-parse", "HEAD").Trim();
        var vm = CreateViewModel();
        var show = vm.ShowAsync(new DiffOpenTarget.CommitScope(_repo, head, null, "Claude の変更"));
        PumpUntil(() => show.IsCompleted && vm.Files.Count == 1);   // 作業中の e.txt だけ

        Amend("d.txt", "d を作り直した", "d を作り直す");
        var refresh = vm.RefreshAfterRepositoryChangeAsync();
        PumpUntil(() => refresh.IsCompleted && vm.ScopeCommitCount == 1);
        Assert.Equal("d を作り直す", Assert.Single(vm.CommitRows, r => r.IsCommitKind).Subject);
        Assert.Contains("作り変えられた", vm.CommitPickerCaption);
        PumpUntil(() => Names(vm).SequenceEqual(["d.txt", "e.txt"]));
    });

    [Fact]
    public void 開いている間に会話のコミットをリベースすると_取り込んだコミットは範囲に入れず起点を付け替える() => RunSta(() =>
    {
        // 札が開いた範囲：c のあと（d が会話のコミット）から作業中まで。
        Git("branch", "-M", "main");
        var c = Git("rev-parse", "HEAD~1").Trim();
        var oldD = Git("rev-parse", "HEAD").Trim();
        var vm = CreateViewModel();
        var show = vm.ShowAsync(new DiffOpenTarget.CommitScope(_repo, c, null, "Claude の変更") { SessionCommits = [oldD] });
        PumpUntil(() => show.IsCompleted && vm.ScopeCommitCount == 1);

        // ほかの人が c の上に u をコミットし、会話が d をその上へリベースした。
        Git("stash", "-q", "-u");
        Git("checkout", "-q", "-b", "upstream", c);
        File.WriteAllText(Path.Combine(_repo, "u.txt"), "人の");
        Git("add", "u.txt");
        Git("-c", "user.name=other", "-c", "user.email=other@example.com", "commit", "-q", "--date", "2026-01-01T00:00:00Z", "-m", "人のコミット");
        var upstream = Git("rev-parse", "HEAD").Trim();
        Git("checkout", "-q", "main");
        Git("-c", "user.name=t", "-c", "user.email=t@t", "rebase", "-q", "upstream");
        Git("stash", "pop", "-q");
        var newD = Git("rev-parse", "HEAD").Trim();

        var refresh = vm.RefreshAfterRepositoryChangeAsync();
        PumpUntil(() => refresh.IsCompleted && vm.CommitRows.Any(r => r.Hash == newD));
        Assert.Equal(1, vm.ScopeCommitCount);   // 人のコミット（u）は入らない
        Assert.DoesNotContain(vm.CommitRows, r => r.Hash == upstream && r.IsCommitKind);
        Assert.True(Assert.Single(vm.CommitRows, r => r.Hash == newD).IsSessionCommit);
        Assert.Contains("Claude のコミットが作り直された", vm.CommitPickerCaption);
        PumpUntil(() => Names(vm).SequenceEqual(["d.txt", "e.txt"]));
    });

    [Fact]
    public void 開いていたコミットを作り変えると_同じ件名の新しいコミットを見せる() => RunSta(() =>
    {
        var vm = CreateViewModel();
        var oldD = Git("rev-parse", "HEAD").Trim();
        var show = vm.ShowAsync(new DiffOpenTarget.CommitRange(null, oldD, "d"));
        PumpUntil(() => show.IsCompleted && vm.ScopeCommitCount == 1);

        Amend("d2.txt", "足した", "d を足す");
        var newD = Git("rev-parse", "HEAD").Trim();
        var refresh = vm.RefreshAfterRepositoryChangeAsync();
        PumpUntil(() => refresh.IsCompleted && vm.CommitRows.Any(r => r.Hash == newD));
        PumpUntil(() => Names(vm).SequenceEqual(["d.txt", "d2.txt"]));
        Assert.DoesNotContain(vm.CommitRows, r => r.Hash == oldD);
    });

    [Fact]
    public void 点の段の右には_載せた点か1つだけ選んだ点の件名が出る() => RunSta(() =>
    {
        var vm = CreateViewModel();
        var show = vm.ShowAsync(new DiffOpenTarget.CommitScope(_repo, _start, null, "Claude の変更"));
        PumpUntil(() => show.IsCompleted && vm.ScopeCommitCount == 3);
        Assert.Null(vm.ShownCommit);

        var c = vm.CommitRows.Single(r => r.Subject == "c を足す");
        var b = vm.CommitRows.Single(r => r.Subject == "b を足す");
        _ = vm.PreviewCommitFilesAsync(b);
        Assert.Same(b, vm.ShownCommit);
        _ = vm.PreviewCommitFilesAsync(null);
        Assert.Null(vm.ShownCommit);

        c.IsSelected = true;
        Assert.Same(c, vm.ShownCommit);
        _ = vm.PreviewCommitFilesAsync(b);   // 載せている間は載せた点が勝つ
        Assert.Same(b, vm.ShownCommit);
        _ = vm.PreviewCommitFilesAsync(null);
        Assert.Same(c, vm.ShownCommit);

        b.IsSelected = true;                 // 範囲で選んだら件名は出さない（札が範囲を名乗る）
        Assert.Null(vm.ShownCommit);
    });

    [Fact]
    public void マージコミットの点は_マージと分かる() => RunSta(() =>
    {
        Git("checkout", "-q", "-b", "topic");
        Commit("t.txt", "枝で足す");
        Git("checkout", "-q", "-");
        Git("-c", "user.name=t", "-c", "user.email=t@t", "merge", "-q", "--no-ff", "-m", "topic を取り込む", "topic");
        var vm = CreateViewModel();
        var show = vm.ShowAsync(new DiffOpenTarget.CommitScope(_repo, _start, null, "Claude の変更"));
        PumpUntil(() => show.IsCompleted && vm.CommitRows.Any(r => r.Subject == "topic を取り込む"));

        var merge = vm.CommitRows.Single(r => r.Subject == "topic を取り込む");
        Assert.True(merge.IsMerge);
        Assert.Contains("マージコミット（親 2 つ）", merge.ToolTipText);
        Assert.Contains("マージ", merge.AccessibleName);
        Assert.All(vm.CommitRows.Where(r => r != merge), row => Assert.False(row.IsMerge));
    });

    private void Amend(string file, string content, string message)
    {
        File.WriteAllText(Path.Combine(_repo, file), content);
        Git("add", file);
        Git("-c", "user.name=t", "-c", "user.email=t@t", "commit", "-q", "--amend", "-m", message);
    }

    private DiffSessionViewModel CreateViewModel()
    {
        var workspace = new FakeWorkspaceService(_repo);
        var git = new GitService(workspace);
        return new DiffSessionViewModel(git, new FakeEditorService(), workspace, new DiffFileGateway(),
            new DiffSessionQuery(git), new DiffSessionCommandHandler(git), new LoomoSettings(),
            new GitCompareBaseViewModel(git));
    }

    private static string[] Names(DiffSessionViewModel vm) => vm.Files.Select(f => f.DisplayPath).OrderBy(p => p).ToArray();

    private void Commit(string file, string message)
    {
        File.WriteAllText(Path.Combine(_repo, file), message);
        Git("add", file);
        Git("-c", "user.name=t", "-c", "user.email=t@t", "commit", "-q", "-m", message);
    }

    private string Git(params string[] args) => ClaudeSessionWorkTests.Git(_repo, args);

    private static void PumpUntil(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("条件が満たされないまま時間切れ");
            var frame = new DispatcherFrame();
            _ = Dispatcher.CurrentDispatcher.BeginInvoke(
                DispatcherPriority.ApplicationIdle, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
            Thread.Sleep(10);
        }
    }

    private static void RunSta(Action action)
    {
        Exception? exception = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { exception = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (exception is not null)
            throw exception;
    }
}
