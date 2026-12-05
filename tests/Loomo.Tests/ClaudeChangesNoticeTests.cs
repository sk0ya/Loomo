using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Services.ClaudeCode;

namespace sk0ya.Loomo.Tests;

/// <summary>ターミナルの札（§15.4・§15.4.1）：1 行の札にするか、場所ごとの行にするか。</summary>
public sealed class ClaudeChangesNoticeTests
{
    [Fact]
    public void 見せられない場所が1つだけなら_差分を見るは出さず行で出す()
    {
        var vm = new ClaudeChangesNoticeViewModel();
        var tab = Guid.NewGuid();
        vm.ShowFor(tab);
        var shown = 0;
        vm.ShowRequested += (_, _) => shown++;
        var gone = new ClaudeWorkScope(@"C:\nowhere\wt", "", "wt", true, 0) { Missing = true };

        vm.Post(tab, new ClaudeWorkPlaces([gone], []), new Dictionary<string, int>());

        Assert.True(vm.IsVisible);
        Assert.False(vm.IsSingle);
        Assert.False(Assert.Single(vm.Places).CanShow);
        vm.ShowChangesCommand.Execute(null);
        Assert.Equal(0, shown);
        Assert.True(vm.IsVisible);   // 押せないものを押した扱いで札を消さない
    }

    [Fact]
    public void 一つだけの札のコミット数は_この会話で作ったコミットだけを数える()
    {
        var vm = new ClaudeChangesNoticeViewModel();
        var tab = Guid.NewGuid();
        vm.ShowFor(tab);
        // 範囲には人のコミットも入って 3 件、そのうち Claude が作ったのは 1 件。
        var scope = new ClaudeWorkScope(@"C:\repo", "abc", "repo", false, 3) { SessionCommits = [new string('a', 40)] };

        vm.Post(tab, new ClaudeWorkPlaces([scope], []), new Dictionary<string, int> { [@"C:\repo"] = 2 });

        Assert.True(vm.IsSingle);
        Assert.Equal("Claude が 2 ファイルを変更しました・コミット 1（repo）", vm.Message);
    }
}
