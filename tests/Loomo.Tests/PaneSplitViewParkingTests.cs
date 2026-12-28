using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using sk0ya.Loomo.App.Layout;
using sk0ya.Loomo.App.Services;

namespace sk0ya.Loomo.Tests;

/// <summary>タブ切替で、見えていないタブのコントロールを付け直さない（付け直すと全タブに Unloaded / Loaded が走り、
/// 切替の重さがタブの数に比例する。Claude Code のタブを並べたときの切替の重さ・2026-12-09）。</summary>
public class PaneSplitViewParkingTests
{
    [Fact]
    public void タブを切り替えても待避中のコントロールは動かない()
    {
        RunSta(() =>
        {
            var (view, controls, ids) = Create(5);
            view.Activate(ids[0], focusControl: false);
            foreach (var c in controls) c.ParentChanges = 0;

            view.Activate(ids[1], focusControl: false);
            view.Activate(ids[2], focusControl: false);

            // 動くのは見せる側と、見せるのをやめた側だけ。ids[3], ids[4] は parking に居たまま。
            Assert.Equal(0, controls[3].ParentChanges);
            Assert.Equal(0, controls[4].ParentChanges);
            Assert.Equal(Visibility.Visible, controls[2].Visibility);
            Assert.Equal(Visibility.Collapsed, controls[0].Visibility);
            Assert.Equal(Visibility.Collapsed, controls[1].Visibility);
            Assert.All(controls.Where(c => c != controls[2]), c => Assert.Same(controls[3].Parent, c.Parent));
        });
    }

    [Fact]
    public void 分割しても待避中のコントロールは動かず_閉じたタブは降ろす()
    {
        RunSta(() =>
        {
            var (view, controls, ids) = Create(4, out var live);
            view.Activate(ids[0], focusControl: false);
            foreach (var c in controls) c.ParentChanges = 0;

            view.SplitFocused(SplitKind.Columns, ids[1]);
            Assert.Equal(0, controls[2].ParentChanges);
            Assert.Equal(0, controls[3].ParentChanges);
            Assert.Equal(Visibility.Visible, controls[0].Visibility);
            Assert.Equal(Visibility.Visible, controls[1].Visibility);

            // タブを閉じた（一覧から消えた）コントロールは次の組み直しで parking から外れる。
            live.Remove(controls[3]);
            view.Rebuild();
            Assert.Null(controls[3].Parent);
            Assert.NotNull(controls[2].Parent);
        });
    }

    [Fact]
    public void 並べているとき_一枚を替えても隣は載せ直さず_畳んだ後は組み直す()
    {
        RunSta(() =>
        {
            var (view, controls, ids) = Create(4, out var live);
            view.Activate(ids[0], focusControl: false);
            view.SplitFocused(SplitKind.Columns, ids[1]);
            foreach (var c in controls) c.ParentChanges = 0;

            view.Activate(ids[0], focusControl: false);   // もう映っているタブ
            Assert.All(controls, c => Assert.Equal(0, c.ParentChanges));

            view.Activate(ids[2], focusControl: false);   // 選んでいる区画の中身だけ替わる
            Assert.Equal(0, controls[1].ParentChanges);
            Assert.Equal([true, false], new[] { view.IsShown(ids[2]), view.IsShown(ids[0]) });
            Assert.Equal(Visibility.Collapsed, controls[0].Visibility);
            Assert.Same(controls[3].Parent, controls[0].Parent);

            // 閉じて畳んだ直後は、差し替えだけだと穴が残るので組み直す。
            live.Remove(controls[2]);
            view.RemoveTab(ids[2]);
            view.Activate(ids[1], focusControl: false);
            Assert.Equal(1, view.LeafCount);
            Assert.Single(((Grid)((Border)controls[1].Parent).Parent).Children.OfType<Border>());
        });
    }

    [Fact]
    public void 押したのでない焦点では選んでいる区画は変わらない()
    {
        RunSta(() =>
        {
            var (view, controls, ids) = Create(2);
            view.Activate(ids[0], focusControl: false);
            view.SplitFocused(SplitKind.Columns, ids[1]);

            view.SetFocusedFromElement(controls[0], byPointer: false);
            Assert.Equal(ids[1], view.FocusedTabId);
            view.SetFocusedFromElement(controls[0], byPointer: true);
            Assert.Equal(ids[0], view.FocusedTabId);
        });
    }

    private static (PaneSplitView, List<CountingBorder>, List<Guid>) Create(int count)
        => Create(count, out _);

    private static (PaneSplitView, List<CountingBorder>, List<Guid>) Create(int count, out List<CountingBorder> live)
    {
        var ids = Enumerable.Range(0, count).Select(_ => Guid.NewGuid()).ToList();
        var controls = ids.Select(_ => new CountingBorder()).ToList();
        var map = ids.Zip(controls).ToDictionary(p => p.First, p => p.Second);
        var current = controls.ToList();
        live = current;
        var view = new PaneSplitView(
            new Grid(),
            id => map.TryGetValue(id, out var c) && current.Contains(c) ? c : null,
            () => current,
            () => Brushes.Gray,
            () => Brushes.Blue,
            _ => { },
            () => { });
        return (view, controls, ids);
    }

    private sealed class CountingBorder : Border
    {
        public int ParentChanges { get; set; }

        protected override void OnVisualParentChanged(DependencyObject oldParent)
        {
            base.OnVisualParentChanged(oldParent);
            ParentChanges++;
        }
    }

    private static void RunSta(Action body)
    {
        Exception? ex = null;
        var thread = new Thread(() =>
        {
            try { body(); }
            catch (Exception e) { ex = e; }
            finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (ex is not null) throw ex;
    }
}
