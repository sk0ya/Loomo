using System.Windows.Controls;
using sk0ya.Loomo.App.Views;

namespace sk0ya.Loomo.Tests;

/// <summary>
/// Diff ペインのファイル一覧のスクロール。フォルダー別の木は根が「src」1 つになりやすく、項目単位のスクロールでは
/// 実マウスのホイール 1 目盛りで端から端へ飛び、途中のファイルに止まれなかった（2026-12-26・本体で確認）。
/// 合成のホイールイベントではこの飛びが出ない（項目単位でも通る）ので、ピクセル単位であることを固定する。
/// </summary>
[Collection(WpfViewTests.Name)]
public sealed class DiffFileListScrollTests(WpfViewHost host)
{
    [Fact]
    public void ファイル一覧はピクセル単位でスクロールする()
    {
        host.Run(() =>
        {
            var view = new DiffSessionView();
            var tree = (TreeView)view.FindName("FileTreeView")!;
            Assert.True(VirtualizingPanel.GetIsVirtualizing(tree));
            Assert.Equal(ScrollUnit.Pixel, VirtualizingPanel.GetScrollUnit(tree));
        });
    }
}
