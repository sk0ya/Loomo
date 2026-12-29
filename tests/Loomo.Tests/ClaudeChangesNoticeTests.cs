using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Services.ClaudeCode;

namespace sk0ya.Loomo.Tests;

/// <summary>ターミナルの札（§15.4・§15.4.1）：1 行の札にするか、場所ごとの行にするか。</summary>
public sealed class ClaudeChangesNoticeTests
{
    [Fact]
    public void 見つからない場所は_札に出さない()
    {
        var vm = new ClaudeChangesNoticeViewModel();
        var tab = Guid.NewGuid();
        vm.ShowFor(tab);
        var gone = new ClaudeWorkScope(@"C:\nowhere\wt", "", "wt", true, 0) { Missing = true };

        vm.Post(tab, new ClaudeWorkPlaces([gone], []), new Dictionary<string, ClaudeFileCounts>());
        Assert.False(vm.IsVisible);   // 見せるものが無い

        // ほかに見せられる場所があっても、見つからない場所は行にしない（1 行の札になる）。
        var repo = new ClaudeWorkScope(@"C:\repo", "abc", "repo", false, 0) { Branch = "main" };
        vm.Post(tab, new ClaudeWorkPlaces([repo, gone], []), new Dictionary<string, ClaudeFileCounts> { [@"C:\repo"] = new(1, 1) });
        Assert.True(vm.IsSingle);
        Assert.Equal("Claude が 1 ファイルを変更しました（repo・main）", vm.Message);
    }

    [Fact]
    public void まだコミットが無いリポジトリは_押せない行で出す()
    {
        var vm = new ClaudeChangesNoticeViewModel();
        var tab = Guid.NewGuid();
        vm.ShowFor(tab);
        var shown = 0;
        vm.ShowRequested += (_, _) => shown++;
        var unborn = new ClaudeWorkScope(@"C:\fresh", "", "fresh", false, 0) { Missing = true, Unborn = true };

        vm.Post(tab, new ClaudeWorkPlaces([unborn], []), new Dictionary<string, ClaudeFileCounts>());

        Assert.True(vm.IsVisible);
        Assert.False(vm.IsSingle);
        Assert.False(Assert.Single(vm.Places).CanShow);
        vm.ShowChangesCommand.Execute(null);
        Assert.Equal(0, shown);
        Assert.True(vm.IsVisible);   // 押せないものを押した扱いで札を消さない
    }

    [Fact]
    public void ワークツリーの呼び名にはブランチを添える()
    {
        var worktree = new ClaudeWorkScope(@"C:\wt\fix", "abc", "fix", true, 0) { Branch = "feature/fix" };
        Assert.Equal("ワークツリー fix・feature/fix", ClaudeChangesNoticeViewModel.PlaceName(worktree));
        Assert.Equal("ワークツリー fix", ClaudeChangesNoticeViewModel.PlaceName(worktree with { Branch = null }));   // HEAD を切り離している
        Assert.Equal("repo・main", ClaudeChangesNoticeViewModel.PlaceName(new ClaudeWorkScope(@"C:\repo", "abc", "repo", false, 0) { Branch = "main" }));
    }

    [Fact]
    public void 一つだけの札のコミット数は_この会話で作ったコミットだけを数える()
    {
        var vm = new ClaudeChangesNoticeViewModel();
        var tab = Guid.NewGuid();
        vm.ShowFor(tab);
        // 範囲には人のコミットも入って 3 件、そのうち Claude が作ったのは 1 件。
        var scope = new ClaudeWorkScope(@"C:\repo", "abc", "repo", false, 3) { SessionCommits = [new string('a', 40)] };

        vm.Post(tab, new ClaudeWorkPlaces([scope], []), new Dictionary<string, ClaudeFileCounts> { [@"C:\repo"] = new(2, 2) });

        Assert.True(vm.IsSingle);
        Assert.Equal("Claude が 2 ファイルを変更しました・コミット 1（repo）", vm.Message);
    }

    [Fact]
    public void 同じリポジトリのほかの変更は_この会話の数と分けて添える()
    {
        var vm = new ClaudeChangesNoticeViewModel();
        var tab = Guid.NewGuid();
        vm.ShowFor(tab);
        var scope = new ClaudeWorkScope(@"C:\repo", "abc", "repo", false, 0);

        vm.Post(tab, new ClaudeWorkPlaces([scope], []), new Dictionary<string, ClaudeFileCounts> { [@"C:\repo"] = new(3, 8) });

        Assert.Equal("Claude が 3 ファイルを変更しました（repo）・ほかの変更 5", vm.Message);
        Assert.Equal(ClaudeFileCounts.OtherExplanation, vm.MessageToolTip);

        // ほかの変更が無ければ添えない・説明も出さない。
        vm.Post(tab, new ClaudeWorkPlaces([scope], []), new Dictionary<string, ClaudeFileCounts> { [@"C:\repo"] = new(3, 3) });
        Assert.Equal("Claude が 3 ファイルを変更しました（repo）", vm.Message);
        Assert.Null(vm.MessageToolTip);
    }

    [Fact]
    public void この会話のファイルが残っていなくてもほかの変更があれば_そう言う()
    {
        var vm = new ClaudeChangesNoticeViewModel();
        var tab = Guid.NewGuid();
        vm.ShowFor(tab);
        var scope = new ClaudeWorkScope(@"C:\repo", "abc", "repo", false, 0);

        vm.Post(tab, new ClaudeWorkPlaces([scope], []), new Dictionary<string, ClaudeFileCounts> { [@"C:\repo"] = new(0, 4) });

        Assert.Equal("この会話のファイルに変更はありません（repo）・ほかの変更 4", vm.Message);
    }

    [Fact]
    public void 場所ごとの行は_この会話の数とほかの数を並べる()
    {
        var a = new ClaudeWorkScope(@"C:\a", "abc", "a", false, 0);
        var b = new ClaudeWorkScope(@"C:\b", "abc", "b", false, 0);

        var rows = ClaudeChangesNoticeViewModel.BuildPlaces(new ClaudeWorkPlaces([a, b], []),
            new Dictionary<string, ClaudeFileCounts>(StringComparer.OrdinalIgnoreCase) { [@"C:\a"] = new(2, 5), [@"C:\b"] = new(1, 1) });

        Assert.Equal(["2 ファイル・ほか 3", "1 ファイル"], rows.Select(r => r.Detail));
    }

    [Fact]
    public void 閉じた札と差分を見て隠れた札は_ヘッダーの差分で出し直せる()
    {
        var vm = new ClaudeChangesNoticeViewModel();
        var tab = Guid.NewGuid();
        vm.ShowFor(tab);
        Assert.False(vm.HasNotice);   // 札が無いタブでは「差分」を出さない
        var scope = new ClaudeWorkScope(@"C:\repo", "abc", "repo", false, 0);
        vm.Post(tab, new ClaudeWorkPlaces([scope], []), new Dictionary<string, ClaudeFileCounts> { [@"C:\repo"] = new(2, 2) });
        Assert.True(vm.IsVisible);
        Assert.True(vm.HasNotice);

        vm.CloseCommand.Execute(null);
        Assert.False(vm.IsVisible);
        Assert.True(vm.HasNotice);
        vm.ToggleCommand.Execute(null);
        Assert.True(vm.IsVisible);
        Assert.Equal("Claude が 2 ファイルを変更しました（repo）", vm.Message);

        vm.ShowChangesCommand.Execute(null);   // 1 つだけの札は差分を見ると隠れる
        Assert.False(vm.IsVisible);
        vm.ToggleCommand.Execute(null);
        Assert.True(vm.IsVisible);

        // 「差分」で隠れただけなら、次の変更でまた出る。
        vm.ShowChangesCommand.Execute(null);
        Assert.False(vm.IsVisible);
        vm.Post(tab, new ClaudeWorkPlaces([scope], []), new Dictionary<string, ClaudeFileCounts> { [@"C:\repo"] = new(3, 3) });
        Assert.True(vm.IsVisible);

        // ほかのタブへ移れば、そのタブに札が無いので出さない。
        vm.ShowFor(Guid.NewGuid());
        Assert.False(vm.HasNotice);
        vm.ShowFor(tab);

        // タブを閉じたら出し直せない。
        vm.Dismiss(tab);
        Assert.False(vm.HasNotice);
        Assert.False(vm.IsVisible);
    }

    [Theory]
    [InlineData(false)]   // 札の ×
    [InlineData(true)]    // ヘッダーの「差分」
    public void 人が隠した札は_出し直すまで新しい変更でも出ない(bool fromHeader)
    {
        var vm = new ClaudeChangesNoticeViewModel();
        var tab = Guid.NewGuid();
        var other = Guid.NewGuid();
        vm.ShowFor(tab);
        var scope = new ClaudeWorkScope(@"C:\repo", "abc", "repo", false, 0);
        void Post(Guid id, int files) => vm.Post(id, new ClaudeWorkPlaces([scope], []),
            new Dictionary<string, ClaudeFileCounts> { [@"C:\repo"] = new(files, files) });
        Post(tab, 1);
        (fromHeader ? vm.ToggleCommand : vm.CloseCommand).Execute(null);

        Post(tab, 2);
        Assert.False(vm.IsVisible);
        Assert.True(vm.HasNotice);

        // 変更がいったん無くなっても、隠したことは忘れない。
        Post(tab, 0);
        Assert.False(vm.HasNotice);
        Post(tab, 3);
        Assert.False(vm.IsVisible);

        // 隠すのはそのタブだけ。
        Post(other, 1);
        vm.ShowFor(other);
        Assert.True(vm.IsVisible);
        vm.ShowFor(tab);
        Assert.False(vm.IsVisible);

        // 出し直すと最新の数で出て、そのあとの変更でもまた出る。
        vm.ToggleCommand.Execute(null);
        Assert.Equal("Claude が 3 ファイルを変更しました（repo）", vm.Message);
        vm.ShowChangesCommand.Execute(null);
        Post(tab, 4);
        Assert.True(vm.IsVisible);
    }

    [Fact]
    public void 一つだけの札のGitは_その場所を渡し_札を隠さない()
    {
        var vm = new ClaudeChangesNoticeViewModel();
        var tab = Guid.NewGuid();
        vm.ShowFor(tab);
        ClaudeChangesPlace? requested = null;
        vm.GitRequested += place => requested = place;
        var scope = new ClaudeWorkScope(@"C:\repo", "abc", "repo", false, 1) { SessionCommits = [new string('a', 40)] };

        vm.Post(tab, new ClaudeWorkPlaces([scope], []), new Dictionary<string, ClaudeFileCounts> { [@"C:\repo"] = new(1, 1) });
        vm.ShowSingleInGitCommand.Execute(null);

        Assert.Same(scope, requested?.Scope);
        Assert.True(vm.IsVisible);   // 続けて「差分」も押せる
        Assert.Contains("この会話で Claude が作ったコミット", vm.SingleGitToolTip);
    }

    [Fact]
    public void 場所ごとの行のGitは_見た印を付けて札を残す()
    {
        var vm = new ClaudeChangesNoticeViewModel();
        var tab = Guid.NewGuid();
        vm.ShowFor(tab);
        var requested = new List<ClaudeChangesPlace>();
        vm.GitRequested += requested.Add;
        var a = new ClaudeWorkScope(@"C:\a", "abc", "a", false, 0);
        var b = new ClaudeWorkScope(@"C:\b", "abc", "b", false, 0);

        vm.Post(tab, new ClaudeWorkPlaces([a, b], []),
            new Dictionary<string, ClaudeFileCounts> { [@"C:\a"] = new(1, 1), [@"C:\b"] = new(1, 1) });
        vm.ShowPlaceInGitCommand.Execute(vm.Places[1]);

        Assert.Same(b, Assert.Single(requested).Scope);
        Assert.True(vm.Places[1].Viewed);
        Assert.False(vm.Places[0].Viewed);
        Assert.True(vm.IsVisible);
    }

    [Fact]
    public void git管理外とコミットの無いリポジトリの行は_Gitを押せない()
    {
        var vm = new ClaudeChangesNoticeViewModel();
        var tab = Guid.NewGuid();
        vm.ShowFor(tab);
        var requested = 0;
        vm.GitRequested += _ => requested++;
        var unborn = new ClaudeWorkScope(@"C:\fresh", "", "fresh", false, 0) { Missing = true, Unborn = true };

        vm.Post(tab, new ClaudeWorkPlaces([unborn], [@"C:\notes\memo.txt"]), new Dictionary<string, ClaudeFileCounts>());

        Assert.Equal(2, vm.Places.Count);
        Assert.All(vm.Places, place => Assert.False(place.CanShowInGit));
        Assert.Contains("コミットが無い", vm.Places[0].GitToolTip);
        Assert.Contains("git の外", vm.Places[1].GitToolTip);
        foreach (var place in vm.Places.ToList())
            vm.ShowPlaceInGitCommand.Execute(place);
        Assert.Equal(0, requested);
    }
}
