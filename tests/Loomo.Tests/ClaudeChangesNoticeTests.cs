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
        vm.ToggleCommand.Execute(null);        // 出ている札は隠す
        Assert.False(vm.IsVisible);

        // 新しいターンの札は隠していても出る。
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
}
