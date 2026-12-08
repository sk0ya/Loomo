using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using sk0ya.Loomo.App.Views;

namespace sk0ya.Loomo.Tests;

/// <summary>
/// 切り離しウィンドウ（Git のコミット詳細のダブルクリック／Diff ペインが隠れているときの
/// 差分の行き先）のツールバー。
///
/// <para>読み方の段（変更間の移動・左右／統合…・エディタで開く）は差分本文の列の上にいつも出る。
/// 見ているもの（札・比較）だけはペインではペインのヘッダーが持ち、ヘッダーの無い切り離しウィンドウでは
/// この段に出す。固定したいのは、その出し分けと、主要操作が VM のコマンドに結線されていること。</para>
/// </summary>
[Collection(WpfViewTests.Name)]
public sealed class DiffStandaloneToolbarTests
{
    private readonly WpfViewHost _host;

    public DiffStandaloneToolbarTests(WpfViewHost host) => _host = host;

    [Fact]
    public void 読み方の段はいつも出て_見ているものの群は切り離しホストでだけ出る()
    {
        _host.Run(() =>
        {
            var view = new DiffSessionView();
            var bar = (FrameworkElement)view.FindName("StandaloneToolbar")!;
            var target = (FrameworkElement)view.FindName("ViewTargetGroup")!;

            // 読み方（左右・統合…）は本文の列の上にいつも出る。見ているもの（札・比較）はペインではヘッダー側が持つ。
            Assert.Equal(Visibility.Visible, bar.Visibility);
            Assert.Equal(Visibility.Collapsed, target.Visibility);

            view.ShowStandaloneToolbar();

            Assert.Equal(Visibility.Visible, target.Visibility);
        });
    }

    [Fact]
    public void 切り離しツールバーは差分ジャンプとエディタで開くを持つ()
    {
        _host.Run(() =>
        {
            var view = new DiffSessionView();
            view.ShowStandaloneToolbar();
            var bar = (FrameworkElement)view.FindName("StandaloneToolbar")!;

            var commands = Descendants(bar).OfType<ButtonBase>()
                .Select(b => BindingOperations.GetBinding(b, ButtonBase.CommandProperty)?.Path.Path)
                .Where(p => p is not null)
                .ToList();

            Assert.Contains("JumpToNextChangeCommand", commands);
            Assert.Contains("JumpToPrevChangeCommand", commands);
            Assert.Contains("OpenInEditorCommand", commands);
            Assert.Contains("OpenCommitInGitCommand", StripCommands(view));   // コミット範囲の札はコミット帯の段（§15.4）

            // 表示形式（左右/統合/全文/通し）の切替もヘッダー側にしか無かった。帯にはいまの形式 1 つを出し、
            // 4 つはマウスを乗せると出る選び口（Popup）の中にある。
            var toggles = Descendants(bar).OfType<RadioButton>()
                .Select(r => BindingOperations.GetBinding(r, ToggleButton.IsCheckedProperty)?.Path.Path)
                .ToList();
            Assert.Contains("IsLayoutSide", toggles);
            Assert.Contains("IsLayoutFullFile", toggles);     // 統合の全文
            Assert.Contains("IsLayoutContinuous", toggles);   // 通しで読む（§24.50）
            Assert.Contains("IsMarkdownRender", toggles);
            Assert.Contains(Descendants(bar).OfType<Button>(),
                b => BindingOperations.GetBinding(b, ContentControl.ContentProperty)?.Path.Path == "LayoutLabel");

            // 空白は WinMerge と同じ 3 択（比べる／量の違いを無視／すべて無視）、改行コードの無視は別の入／切。
            Assert.Contains("IsWhitespaceCompare", toggles);
            Assert.Contains("IsWhitespaceIgnoreChange", toggles);
            Assert.Contains("IsWhitespaceIgnoreAll", toggles);
            var switches = Descendants(bar).OfType<ToggleButton>().Where(t => t is not RadioButton)
                .Select(t => BindingOperations.GetBinding(t, ToggleButton.IsCheckedProperty)?.Path.Path);
            Assert.Contains("IgnoreLineEndings", switches);
        });
    }

    /// <summary>この窓は「Diff ペインが隠れているときの差分の行き先」でもある（§24.5.2）＝
    /// git の差分もアドホック比較もここへ来る。ペインヘッダーにしか無かった操作
    /// （比較の入替/再比較/閉じる・変更を破棄・作業ツリーへ戻す）が窓でも要るのはそのため。</summary>
    [Fact]
    public void 切り離しツールバーは比較と作業ツリーの操作も持つ()
    {
        _host.Run(() =>
        {
            var view = new DiffSessionView();
            view.ShowStandaloneToolbar();
            var bar = (FrameworkElement)view.FindName("StandaloneToolbar")!;

            var commands = Descendants(bar).OfType<ButtonBase>()
                .Select(b => BindingOperations.GetBinding(b, ButtonBase.CommandProperty)?.Path.Path)
                .Where(p => p is not null)
                .ToList();

            Assert.Contains("SwapComparisonCommand", commands);
            Assert.Contains("RecompareWithClipboardCommand", commands);
            Assert.Contains("CloseComparisonCommand", commands);
            Assert.Contains("DiscardCommand", commands);
            Assert.Contains("ClearGitTargetCommand", StripCommands(view));
            Assert.Contains("ShowStockedComparisonsCommand", commands);   // Git 表示から残った比較へ戻る口
        });
    }

    /// <summary>差分を開いた時点で見せるものは確定している（Git パネル・コミット一覧・「Diff へ送る」が決める）
    /// ので、ツールバーで中身（Git／比較・比較基準）は選ばせない。並ぶのは読み方（ジャンプ・左右/統合）で、
    /// 読む手の起点の ↑↓ は左端。</summary>
    [Fact]
    public void ツールバーは中身を選ばせずジャンプを左端に置く()
    {
        _host.Run(() =>
        {
            var view = new DiffSessionView();
            view.ShowStandaloneToolbar();
            var bar = (FrameworkElement)view.FindName("StandaloneToolbar")!;

            var toggles = Descendants(bar).OfType<RadioButton>()
                .Select(r => BindingOperations.GetBinding(r, ToggleButton.IsCheckedProperty)?.Path.Path)
                .ToList();
            Assert.DoesNotContain("IsGitMode", toggles);
            Assert.DoesNotContain("IsCompareMode", toggles);
            Assert.Empty(Descendants(bar).OfType<GitCompareBaseView>());

            var left = Descendants(bar).OfType<StackPanel>()
                .First(p => p.ReadLocalValue(DockPanel.DockProperty) is Dock.Left && p.Parent is DockPanel);
            var firstButton = Descendants(left).OfType<ButtonBase>().First();
            Assert.Equal("JumpToPrevChangeCommand",
                BindingOperations.GetBinding(firstButton, ButtonBase.CommandProperty)?.Path.Path);
        });
    }

    /// <summary>ボタンが視界の外でも手が届くよう、次/前の変更はキーでも叩ける（ペイン・窓の共通）。</summary>
    [Fact]
    public void 次と前の変更はキーからも叩ける()
    {
        _host.Run(() =>
        {
            var view = new DiffSessionView();

            var keys = view.InputBindings.OfType<KeyBinding>()
                .ToDictionary(
                    k => (k.Key, k.Modifiers),
                    k => ((Binding)BindingOperations.GetBinding(k, InputBinding.CommandProperty)!).Path.Path);

            Assert.Equal("JumpToNextChangeCommand", keys[(Key.F8, ModifierKeys.None)]);
            Assert.Equal("JumpToPrevChangeCommand", keys[(Key.F8, ModifierKeys.Shift)]);
            Assert.Equal("JumpToNextChangeCommand", keys[(Key.Down, ModifierKeys.Alt)]);
            Assert.Equal("JumpToPrevChangeCommand", keys[(Key.Up, ModifierKeys.Alt)]);
        });
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var nested in Descendants(child))
                yield return nested;
        }
    }

    private static List<string?> StripCommands(DiffSessionView view)
        => Descendants((FrameworkElement)view.FindName("CommitStrip")!).OfType<ButtonBase>()
            .Select(b => BindingOperations.GetBinding(b, ButtonBase.CommandProperty)?.Path.Path)
            .Where(p => p is not null)
            .ToList();
}
