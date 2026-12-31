using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.App.Views;

namespace sk0ya.Loomo.Tests;

/// <summary>ペインのヘッダーに出す、最近使ったタブ（§21.4）。</summary>
public sealed class PaneHeaderTabsTests
{
    private static (TabsViewModel Tabs, Guid[] Ids) Editors(params string[] paths)
    {
        var tabs = new TabsViewModel(new TabIconService());
        var ids = paths.Select(_ => Guid.NewGuid()).ToArray();
        for (var i = 0; i < paths.Length; i++)
            tabs.AddEditorTab(ids[i], paths[i], isModified: false, isActive: false);
        return (tabs, ids);
    }

    private static string[] Labels(TabsViewModel tabs) => tabs.EditorHeader.Items.Select(i => i.Label).ToArray();

    [Fact]
    public void 最近使った3枚を元の並びで出す()
    {
        var (tabs, ids) = Editors(@"C:\w\a.cs", @"C:\w\b.cs", @"C:\w\c.cs", @"C:\w\d.cs", @"C:\w\e.cs");
        foreach (var i in new[] { 0, 4, 1, 3 })
            tabs.ActivateEditorTab(ids[i]);

        Assert.Equal(["b.cs", "d.cs", "e.cs"], Labels(tabs));
        Assert.Equal([1, 0, 2], tabs.EditorHeader.Items.Select(i => i.Rank));
    }

    [Fact]
    public void 出ているタブへ切り替えても並びも項目も変わらない()
    {
        var (tabs, ids) = Editors(@"C:\w\a.cs", @"C:\w\b.cs", @"C:\w\c.cs", @"C:\w\d.cs");
        foreach (var i in new[] { 0, 1, 2 })
            tabs.ActivateEditorTab(ids[i]);
        var before = tabs.EditorHeader.Items.ToArray();

        tabs.ActivateEditorTab(ids[0]);

        Assert.Equal(before, tabs.EditorHeader.Items);
        Assert.Equal(0, tabs.EditorHeader.Items[0].Rank);
    }

    [Fact]
    public void 閉じたら次に最近使ったタブが入る()
    {
        var (tabs, ids) = Editors(@"C:\w\a.cs", @"C:\w\b.cs", @"C:\w\c.cs", @"C:\w\d.cs");
        foreach (var i in new[] { 0, 1, 2, 3 })
            tabs.ActivateEditorTab(ids[i]);

        tabs.RemoveEditorTab(ids[2]);

        Assert.Equal(["a.cs", "b.cs", "d.cs"], Labels(tabs));
    }

    [Fact]
    public void 同じ名前が並ぶときだけフォルダー名を添える()
    {
        var (tabs, ids) = Editors(@"C:\w\x\index.ts", @"C:\w\y\index.ts", @"C:\w\y\main.ts");
        tabs.UpdateEditorTab(ids[1], @"C:\w\y\index.ts", isModified: true);
        Assert.Equal(["x/index.ts", "y/index.ts *", "main.ts"], Labels(tabs));

        tabs.RemoveEditorTab(ids[1]);
        Assert.Equal(["index.ts", "main.ts"], Labels(tabs));
        Assert.Equal(@"C:\w\x\index.ts", tabs.EditorHeader.Items[0].ToolTip);
    }

    [Fact]
    public void 出ていないタブの数をタブ一覧のボタンに添える()
    {
        var (tabs, _) = Editors(@"C:\w\a.cs", @"C:\w\b.cs", @"C:\w\c.cs", @"C:\w\d.cs");
        Assert.Equal("▾", tabs.EditorHeader.OverflowLabel);   // まだ測っていない

        tabs.EditorHeader.ShownCount = 1;
        Assert.Equal("+3 ▾", tabs.EditorHeader.OverflowLabel);
        tabs.EditorHeader.ShownCount = 4;
        Assert.Equal("▾", tabs.EditorHeader.OverflowLabel);
    }

    [Fact]
    public void 帯のタブは一覧と同じ口で切り替えと閉じるを頼む()
    {
        var (tabs, ids) = Editors(@"C:\w\a.cs");
        Guid? activated = null, closed = null;
        tabs.TabActivated += (_, t) => activated = t.Id;
        tabs.TabCloseRequested += (_, t) => closed = t.Id;

        tabs.EditorHeader.Items[0].ActivateCommand.Execute(null);
        tabs.EditorHeader.Items[0].CloseCommand.Execute(null);

        Assert.Equal(ids[0], activated);
        Assert.Equal(ids[0], closed);
    }

    [Theory]
    [InlineData(300, new[] { 0, 1, 2 })]
    [InlineData(170, new[] { 1, 2 })]
    [InlineData(60, new[] { 1 })]
    [InlineData(20, new[] { 1 })]
    public void 幅が足りなければ最近使っていないタブから出さない(double width, int[] expected) => OnSta(() =>
    {
        var panel = new PaneHeaderTabPanel();
        foreach (var rank in new[] { 2, 0, 1 })
        {
            var child = new Border { Width = 80 };
            PaneHeaderTabPanel.SetRank(child, rank);
            panel.Children.Add(child);
        }

        panel.Measure(new Size(width, 26));
        panel.Arrange(new Rect(0, 0, width, 26));

        Assert.Equal(expected.Length, panel.ShownCount);
        Assert.Equal(expected, Enumerable.Range(0, 3)
            .Where(i => System.Windows.Controls.Primitives.LayoutInformation.GetLayoutSlot((FrameworkElement)panel.Children[i]).Width > 0));
    });

    private static void OnSta(Action body)
    {
        ExceptionDispatchInfo? error = null;
        var thread = new Thread(() =>
        {
            try { body(); }
            catch (Exception ex) { error = ExceptionDispatchInfo.Capture(ex); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        error?.Throw();
    }
}
