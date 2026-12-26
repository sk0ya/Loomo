using System.Windows.Controls;
using sk0ya.Loomo.App.Views;

namespace sk0ya.Loomo.Tests;

/// <summary>
/// Todo ペインの木のスクロール。フォルダーの木は根が「src」1 つになりやすく、項目単位のスクロールでは実マウスのホイール
/// 1 目盛りで端から端へ飛ぶ（Diff のファイル一覧で本体確認、2026-12-26）。合成のホイールでは出ないので設定を固定する。
/// </summary>
[Collection(WpfViewTests.Name)]
public sealed class TodoTreeScrollUnitTests(WpfViewHost host)
{
    [Fact]
    public void 木はピクセル単位でスクロールする()
    {
        host.Run(() =>
        {
            var tree = (TreeView)new TodoTreeView().FindName("TodoTree")!;
            Assert.True(VirtualizingPanel.GetIsVirtualizing(tree));
            Assert.Equal(ScrollUnit.Pixel, VirtualizingPanel.GetScrollUnit(tree));
        });
    }
}
