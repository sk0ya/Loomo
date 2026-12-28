using sk0ya.Loomo.App.ViewModels;

namespace sk0ya.Loomo.Tests;

/// <summary>TABS の複数選択（§24.130）。</summary>
public sealed class TabsSelectionTests
{
    private static readonly Guid[] Ids = Enumerable.Range(0, 5).Select(_ => Guid.NewGuid()).ToArray();

    private static TabsViewModel Create()
    {
        var vm = new TabsViewModel();
        for (var i = 0; i < 4; i++)
            vm.AddTerminalTab(Ids[i], $"T{i}", isActive: i == 0);
        vm.AddEditorTab(Ids[4], null, isModified: false, isActive: true);
        return vm;
    }

    private static Guid[] Selected(TabsViewModel vm) => vm.SelectedTabs.Select(t => t.Id).ToArray();

    [Fact]
    public void 最初のCtrlクリックは見ているタブに足す()
    {
        var vm = Create();
        vm.ToggleSelection(vm.TerminalTabs[2]);
        Assert.Equal([Ids[0], Ids[2]], Selected(vm));
        Assert.True(vm.HasSelection);

        vm.ToggleSelection(vm.TerminalTabs[0]);
        Assert.Equal([Ids[2]], Selected(vm));
        Assert.False(vm.HasSelection);
    }

    [Fact]
    public void Shiftクリックは起点からの範囲を選び直す()
    {
        var vm = Create();
        vm.SelectRange(vm.TerminalTabs[2]);   // 起点が無ければ見ているタブから
        Assert.Equal(Ids[..3], Selected(vm));
        vm.SelectRange(vm.TerminalTabs[1]);
        Assert.Equal(Ids[..2], Selected(vm));
    }

    [Fact]
    public void ふつうに押すと外れて切り替わる()
    {
        var vm = Create();
        TabEntryViewModel? activated = null;
        vm.TabActivated += (_, tab) => activated = tab;
        vm.ToggleSelection(vm.TerminalTabs[2]);
        vm.ActivateTabCommand.Execute(vm.TerminalTabs[3]);
        Assert.Empty(Selected(vm));
        Assert.Equal(Ids[3], activated!.Id);
        Assert.False(vm.ClearSelection());
    }

    [Fact]
    public void 選んだ分だけをまとめて閉じるよう頼み選択は外れる()
    {
        var vm = Create();
        IReadOnlyList<TabEntryViewModel>? closing = null;
        vm.TabCloseSelectedRequested += (_, tabs) => closing = tabs;
        vm.ToggleSelection(vm.TerminalTabs[1]);
        Assert.Equal("選んだ 2 個", vm.CloseSelectedHeader);
        vm.CloseSelectedTabsCommand.Execute(null);
        Assert.Equal([Ids[0], Ids[1]], closing!.Select(t => t.Id));
        Assert.Empty(Selected(vm));
    }
}
