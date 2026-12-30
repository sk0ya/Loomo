using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using sk0ya.Loomo.App.Detach;
using sk0ya.Loomo.App.Layout;
using sk0ya.Loomo.App.Services;

namespace sk0ya.Loomo.App.Views;

/// <summary>
/// 切り離しウィンドウの中のタイル表示（§24.132）。メイン窓（§24.131）と見本・並び方は同じだが、ここにはペインが無いので、
/// <b>種類を分けずに</b>窓いっぱいを 1 つの並びとして割る（エディタの隣にターミナル、その下にブラウザ、も 1 つの並び）。
/// </summary>
public partial class DetachedPaneWindow : ITabTileRoomView
{
    /// <summary>並び方の計算へ渡す種類。全部同じにすると「1 つの面の中を分ける」候補になる。</summary>
    private const PaneKind OneSurface = PaneKind.Editor;

    private readonly PaneSplitView _views;
    private TabTileFeature? _tabTile;
    private bool _selectingByClick;

    private PaneSplitView CreateViews()
    {
        ContentHost.PreviewGotKeyboardFocus += (_, e) => FollowFocus(e.NewFocus, IsPointerPressed());
        ContentHost.PreviewMouseDown += (_, e) => FollowFocus(e.OriginalSource, byPointer: true);   // 焦点を取らない中身（差分など）でも
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) ClearSelection(); };   // Esc は中身（Vim）にもそのまま渡す
        return new PaneSplitView(ContentHost,
            id => _items.FirstOrDefault(item => item.Id == id)?.Content,
            () => _items.Select(item => item.Content),
            () => (Brush)(TryFindResource("Border") ?? Brushes.Gray),
            () => (Brush)(TryFindResource("Accent") ?? Brushes.Gray),
            FocusContent, _manager.NotifyChanged);
    }

    private static bool IsPointerPressed()
        => Mouse.LeftButton == MouseButtonState.Pressed || Mouse.RightButton == MouseButtonState.Pressed
           || Mouse.MiddleButton == MouseButtonState.Pressed;

    private void FocusContent(FrameworkElement content)
    {
        if (_items.FirstOrDefault(item => ReferenceEquals(item.Content, content))?.Terminal is { } terminal)
            terminal.View.FocusTerminal();
        else if (!content.Focusable || !content.Focus())
            content.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
    }

    /// <summary>並べているほかの区画へ移った：選んでいるタブをそこへ合わせる。</summary>
    private void FollowFocus(object target, bool byPointer)
    {
        if (_views.LeafCount <= 1 || target is not Visual element || _views.SetFocusedFromElement(element, byPointer) is null)
            return;
        if (_items.FirstOrDefault(item => item.Id == _views.FocusedTabId) is { IsActive: false } item)
            MarkActive(item);
    }

    // ===== タブの選択（TABS と同じ：Ctrl＋クリックで足し引き・Shift＋クリックで範囲・ふつうに押すか Esc で外す） =====

    private bool TrySelectByClick(MouseButtonEventArgs e)
    {
        if (Keyboard.Modifiers is not (ModifierKeys.Control or ModifierKeys.Shift)
            || ResolveItem(e.OriginalSource) is not { } item || IsWithinButton(e.OriginalSource))
            return false;
        SelectTab(item, range: Keyboard.Modifiers == ModifierKeys.Shift);
        _selectingByClick = true;
        return true;
    }

    internal void SelectTab(DetachedItem item, bool range)
    {
        var active = _items.FirstOrDefault(it => it.IsActive);
        if (range)
        {
            int from = _items.IndexOf(active ?? item), to = _items.IndexOf(item);
            for (var i = 0; i < _items.Count; i++)
                _items[i].IsSelected = i >= Math.Min(from, to) && i <= Math.Max(from, to);
            return;
        }
        if (active is not null && !ReferenceEquals(active, item) && !_items.Any(it => it.IsSelected))
            active.IsSelected = true;   // 見ているタブと、押したタブ
        item.IsSelected = !item.IsSelected;
    }

    private void ClearSelection()
    {
        foreach (var item in _items)
            item.IsSelected = false;
    }

    // ===== 並べる・やめる =====

    /// <summary>並べる相手：2 個以上選んでいればそれ、選んでいなければ窓のタブ全部。</summary>
    private IReadOnlyList<DetachedItem> TileTargets
        => _items.Where(item => item.IsSelected).ToList() is { Count: > 1 } selected ? selected : _items;

    private string TileMenuHeader
        => TileTargets.Count <= TabTilePlan.MaxTabs ? "タイル表示…"
            : _items.Count(item => item.IsSelected) > 1 ? $"タイル表示（{TabTilePlan.MaxTabs} 個まで）"
            : $"タイル表示（Ctrl＋クリックで {TabTilePlan.MaxTabs} 個まで選ぶ）";

    private void StartTabTile()
    {
        if (_tabTile is null)
        {
            var view = new TabTilePreviewView();
            TabTileHost.Children.Add(view);
            _tabTile = new TabTileFeature(this, view, ClearSelection);
        }
        _tabTile.Start(TileTargets.Select(item => new TabTileTab(item.Id, OneSurface, item.Title)).ToList());
    }

    private bool IsTiled(DetachedItem item) => _views.TileOf(item.Id) is not null;

    /// <summary>並べて映すのをやめ、このタブだけを窓いっぱいに映す。映していない組なら解くだけ。ほかのタブは閉じない。</summary>
    private void Untile(DetachedItem item)
    {
        if (_views.TileOf(item.Id) is { } tile && tile != _views.ShownTile)
            _views.DropTile(tile);
        else
        {
            _views.Untile(item.Id);
            MarkActive(item);
        }
        _manager.NotifyChanged();
    }

    private void RestoreTiles(ViewportNodeSnapshot? layout)
    {
        if (layout is null || !_views.Restore(layout.SplitAsTile(), _items.Select(item => item.Id)))
            return;
        if (_items.FirstOrDefault(item => item.Id == _views.FocusedTabId) is { } focused)
            MarkActive(focused);
    }

    string? ITabTileRoomView.WhyUnavailable() => null;

    IReadOnlyDictionary<PaneKind, Rect> ITabTileRoomView.ContentRects(TabTileChoice choice)
        => new Dictionary<PaneKind, Rect> { [OneSurface] = new(TabTileHost.RenderSize) };

    bool ITabTileRoomView.Exists(TabTileTab tab) => _items.Any(item => item.Id == tab.Id);

    void ITabTileRoomView.Apply(TabTileChoice choice, IReadOnlyList<TabTileTab> tabs)
    {
        _views.Arrange(choice.Groups[0].Inner, tabs.Select(tab => tab.Id).ToList(), Guid.NewGuid());
        FocusFirst();
        // 作りたてのエディタは Loaded で自分に焦点を取るので、全部が出来てから 1 つ目へ合わせ直す。
        Dispatcher.BeginInvoke(DispatcherPriority.Background, FocusFirst);

        void FocusFirst()
        {
            if (_items.FirstOrDefault(item => item.Id == tabs[0].Id) is not { } first || !_views.MarkFocused(first.Id))
                return;
            MarkActive(first);
            _views.FocusFocused();
        }
    }

    void ITabTileRoomView.RestoreFocus() => _views.FocusFocused();
}
