using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using sk0ya.Loomo.App.Layout;

namespace sk0ya.Loomo.App.Services;

/// <summary>タイル表示の見本 1 枚分：並び方の候補と、その候補での各タブの場所。</summary>
public sealed record TabTilePreview(
    IReadOnlyList<TabTileTab> Tabs, IReadOnlyList<TabTileChoice> Choices, Func<TabTileChoice, IReadOnlyList<Rect>> RectsOf);

/// <summary>見本の画面（実体は <c>TabTilePreviewView</c>）。</summary>
public interface ITabTilePreviewView
{
    void Open(TabTilePreview preview);
    void Close();
    bool IsOpen { get; }
    event Action<TabTileChoice>? Confirmed;
    /// <summary>やめた。引数は、元の場所へ焦点を戻すか（ほかの場所を押して離れたときは戻さない）。</summary>
    event Action<bool>? Canceled;
}

/// <summary>タイル表示が部屋に頼むこと（実体は ShellWindow）。</summary>
public interface ITabTileRoomView
{
    /// <summary>いま並べられない理由（全画面の最中など）。並べられるなら null。</summary>
    string? WhyUnavailable();

    /// <summary>その並びにしたときの、各ペインの中身（見出しを除く）の場所。見本の器の座標で。部屋には触らない。</summary>
    IReadOnlyDictionary<PaneKind, Rect> ContentRects(TabTileChoice choice);

    /// <summary>まだ開いているタブか。</summary>
    bool Exists(TabTileTab tab);

    /// <summary>ペインを置き、中を分けて、最初のタブへ焦点を移す。</summary>
    void Apply(TabTileChoice choice, IReadOnlyList<TabTileTab> tabs);

    /// <summary>見本を出す前に居た場所へ焦点を戻す。</summary>
    void RestoreFocus();
}

/// <summary>
/// 選んだタブを並べる（§24.131）：仕上がりの見本を画面の上に重ね、並び方を選んで確定するまで、タブにもペインの中の分け方にも
/// 触らない。画面の座標とペインの置き方は <see cref="ITabTileRoomView"/>、候補は <see cref="TabTilePlan"/>。
/// </summary>
public sealed class TabTileFeature
{
    /// <summary>ペインの中の仕切りの太さ（<see cref="PaneSplitView"/> と同じ）。</summary>
    internal const double TileGap = PaneSplitView.SplitterThickness;

    private readonly ITabTileRoomView _room;
    private readonly ITabTilePreviewView _view;
    private readonly Action _done;
    private IReadOnlyList<TabTileTab> _tabs = [];

    /// <param name="done">並べ終えた（選択を外す）。</param>
    public TabTileFeature(ITabTileRoomView room, ITabTilePreviewView view, Action done)
    {
        _room = room;
        _view = view;
        _done = done;
        _view.Confirmed += Confirm;
        _view.Canceled += OnCanceled;
    }

    public void Start(IReadOnlyList<TabTileTab> tabs)
    {
        _view.Close();
        var choices = TabTilePlan.Choices(tabs);
        if (choices.Count == 0)
        {
            ToastService.Info($"TABS でタブを {TabTilePlan.MinTabs}〜{TabTilePlan.MaxTabs} 個選んでください（Ctrl＋クリック）");
            return;
        }
        if (_room.WhyUnavailable() is { } reason)
        {
            ToastService.Info(reason);
            return;
        }
        _tabs = tabs;
        // 1 つぶんが狭すぎて中身が切れる並び方は、選ばせない。
        var fitting = choices.Where(choice => RectsOf(choice).All(Fits)).ToList();
        if (fitting.Count == 0)
        {
            ToastService.Info("場所が狭くて並べられません。ペインかウィンドウを広げてください");
            return;
        }
        _view.Open(new TabTilePreview(tabs, fitting, RectsOf));
    }

    private static bool Fits(Rect rect)
        => rect.Width >= PaneSplitView.MinViewportWidth && rect.Height >= PaneSplitView.MinViewportHeight;

    /// <summary>候補を選んだときの各タブの場所（タブの並び順）。</summary>
    private IReadOnlyList<Rect> RectsOf(TabTileChoice choice)
    {
        var panes = _room.ContentRects(choice);
        var rects = new Rect[_tabs.Count];
        foreach (var group in choice.Groups)
            if (panes.TryGetValue(group.Pane, out var area))
                foreach (var (index, rect) in group.Inner.Arrange(area, TileGap))
                    rects[index] = rect;
        return rects;
    }

    private void Confirm(TabTileChoice choice)
    {
        _view.Close();
        var tabs = _tabs;
        if (!tabs.All(_room.Exists))
        {
            ToastService.Info("選んだタブの一部が閉じられたので、並べませんでした");
            return;
        }
        _room.Apply(choice, tabs);
        _done();
    }

    private void OnCanceled(bool restoreFocus)
    {
        _view.Close();
        if (restoreFocus)
            _room.RestoreFocus();
    }
}

/// <summary>見本の 1 区画（番号・タブ名・場所）。</summary>
public sealed record TilePreviewRegion(int Number, string Title, Rect Area);

/// <summary>並び方の候補 1 つ（選んでいるか）。</summary>
public sealed partial class TileChoiceItem(TabTileChoice choice) : ObservableObject
{
    public TabTileChoice Choice { get; } = choice;
    [ObservableProperty] private bool _isSelected;
}
