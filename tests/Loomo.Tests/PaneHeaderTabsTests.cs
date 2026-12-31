using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.App.Views;

namespace sk0ya.Loomo.Tests;

/// <summary>ペインのヘッダーに出すタブと、その並べ方（§21.4）。</summary>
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
    public void 開いているタブを一覧と同じ並びで全部渡し切り替えても項目は変わらない()
    {
        var (tabs, ids) = Editors(@"C:\w\a.cs", @"C:\w\b.cs", @"C:\w\c.cs", @"C:\w\d.cs", @"C:\w\e.cs");
        var before = tabs.EditorHeader.Items.ToArray();

        tabs.SetActive(TabEntryKind.Editor, ids[3]);

        Assert.Equal(["a.cs", "b.cs", "c.cs", "d.cs", "e.cs"], Labels(tabs));
        Assert.Equal(before, tabs.EditorHeader.Items);
    }

    [Fact]
    public void 並べ替えは持ち主へ頼み_持ち主が動かすと帯も動く()
    {
        var (tabs, ids) = Editors(@"C:\w\a.cs", @"C:\w\b.cs", @"C:\w\c.cs");
        tabs.TabMoveRequested += (tab, target) => tabs.MoveTab(tab.Id, target.Id);

        tabs.EditorHeader.MoveCommand.Execute(new PaneHeaderTabMove(0, 2));

        Assert.Equal(["b.cs", "c.cs", "a.cs"], Labels(tabs));
        Assert.Equal([ids[1], ids[2], ids[0]], tabs.EditorTabs.Select(t => t.Id));
    }

    [Fact]
    public void 同じ名前が並ぶときだけフォルダー名を添える()
    {
        var (tabs, ids) = Editors(@"C:\w\x\index.ts", @"C:\w\y\index.ts", @"C:\w\y\main.ts");
        tabs.UpdateEditorTab(ids[1], @"C:\w\y\index.ts", isModified: true);
        Assert.Equal(["x/index.ts", "y/index.ts *", "main.ts"], Labels(tabs));

        tabs.Remove(TabEntryKind.Editor, ids[1]);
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
    [InlineData(500, 0, 0, new[] { 0, 1, 2, 3, 4 })]   // 全部入る
    [InlineData(250, 0, 0, new[] { 0, 1, 2 })]         // 入るだけ。途中で切れるものは出さない
    [InlineData(250, 4, 0, new[] { 2, 3, 4 })]         // 見ているタブが見える所まで寄せる
    [InlineData(250, 0, 1, new[] { 1, 2, 3 })]         // ホイールで送る（見ているタブは隠れてよい）
    [InlineData(250, 0, 9, new[] { 2, 3, 4 })]         // 端で止まる
    [InlineData(250, 4, -1, new[] { 1, 2, 3 })]
    [InlineData(30, 3, 0, new[] { 3 })]                // どんなに狭くても 1 枚は残す
    public void 空いている幅に収まるだけ出す(double width, int active, int scroll, int[] expected) => OnSta(() =>
    {
        var panel = Panel(5, active);
        Layout(panel, width);
        panel.ScrollBy(scroll);
        Layout(panel, width);

        Assert.Equal(expected, Shown(panel));
        Assert.Equal(expected.Length, panel.ShownCount);
    });

    [Fact]
    public void 送ったあとは幅が少し変わっても戻らず_切り替えたら寄せる() => OnSta(() =>
    {
        var panel = Panel(6, 0);
        Layout(panel, 250);
        panel.ScrollBy(2);
        Layout(panel, 250);
        Layout(panel, 242);   // 「+3 ▾」の桁が変わったぶん
        Assert.Equal([2, 3, 4], Shown(panel));

        PaneHeaderTabPanel.SetIsActive(panel.Children[0], false);
        PaneHeaderTabPanel.SetIsActive(panel.Children[1], true);
        Layout(panel, 242);
        Assert.Equal([1, 2, 3], Shown(panel));
    });

    [Fact]
    public void 掴んで運ぶと隣が避け_離したときに並べ替えを頼む() => OnSta(() =>
    {
        var panel = Panel(4, 0);
        PaneHeaderTabMove? asked = null;
        panel.MoveCommand = new CommunityToolkit.Mvvm.Input.RelayCommand<PaneHeaderTabMove>(m => asked = m);
        Layout(panel, 500);

        Assert.True(panel.BeginDrag(panel.Children[0], 10));
        panel.DragTo(140);   // 左端 130・右端 210 ＝ 2 枚目の中心 120 と 3 枚目の中心 200 を越えた
        Layout(panel, 500);
        Assert.Equal([130, 0, 80, 240], Lefts(panel));
        Assert.Null(asked);

        panel.EndDrag(commit: true);
        Assert.Equal(new PaneHeaderTabMove(0, 2), asked);
    });

    [Fact]
    public void 元の場所へ戻して離せば何も頼まない() => OnSta(() =>
    {
        var panel = Panel(3, 0);
        var asked = false;
        panel.MoveCommand = new CommunityToolkit.Mvvm.Input.RelayCommand<PaneHeaderTabMove>(_ => asked = true);
        Layout(panel, 500);
        panel.BeginDrag(panel.Children[0], 10);
        panel.DragTo(140);
        Layout(panel, 500);
        panel.DragTo(10);
        Layout(panel, 500);
        panel.EndDrag(commit: true);
        Layout(panel, 500);

        Assert.False(asked);
        Assert.Equal([0, 80, 160], Lefts(panel));
    });

    [Fact]
    public void 端の外へ運ぶと隠れているタブの側へ進む() => OnSta(() =>
    {
        var panel = Panel(5, 0);
        PaneHeaderTabMove? asked = null;
        panel.MoveCommand = new CommunityToolkit.Mvvm.Input.RelayCommand<PaneHeaderTabMove>(m => asked = m);
        Layout(panel, 250);
        panel.BeginDrag(panel.Children[0], 10);
        panel.DragTo(400);
        for (var i = 0; i < 6; i++)
        {
            Layout(panel, 250);
            panel.StepAtEdge();
        }
        Layout(panel, 250);
        Assert.Equal([0, 3, 4], Shown(panel));

        panel.EndDrag(commit: true);
        Assert.Equal(new PaneHeaderTabMove(0, 4), asked);
    });

    private static PaneHeaderTabPanel Panel(int count, int active)
    {
        var panel = new PaneHeaderTabPanel();
        for (var i = 0; i < count; i++)
        {
            var child = new Border { Width = 80 };
            PaneHeaderTabPanel.SetIsActive(child, i == active);
            panel.Children.Add(child);
        }
        return panel;
    }

    private static void Layout(PaneHeaderTabPanel panel, double width)
    {
        panel.InvalidateMeasure();
        panel.Measure(new Size(width, 26));
        panel.Arrange(new Rect(0, 0, panel.DesiredSize.Width, 26));
    }

    private static IEnumerable<int> Shown(PaneHeaderTabPanel panel)
        => Enumerable.Range(0, panel.Children.Count).Where(i => panel.Children[i].Visibility == Visibility.Visible);

    private static IEnumerable<double> Lefts(PaneHeaderTabPanel panel)
        => panel.Children.Cast<FrameworkElement>().Select(c => System.Windows.Controls.Primitives.LayoutInformation.GetLayoutSlot(c).X);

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
