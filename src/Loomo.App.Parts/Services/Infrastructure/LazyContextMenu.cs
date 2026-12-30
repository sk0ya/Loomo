using System.Windows;
using System.Windows.Controls;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// 右クリックメニューを、初めて開くときに作る。<c>&lt;DockPanel.ContextMenu&gt;</c> に直接書いたメニューは、
/// 開かなくても行の数だけ実体ができる（ファイルツリーなら1行に数十項目）。代わりに
/// <c>svc:LazyContextMenu.Menu</c> へ <see cref="DataTemplate"/> で包んで置くと、開く直前まで作らない。
/// <para>作った後は普通の <see cref="FrameworkElement.ContextMenu"/> に入るので、位置・フォーカス・
/// Shift+F10 は WPF の標準のまま。メニューの中の <c>x:Name</c> はコードビハインドの欄にならないので、
/// コードから名指しで触るメニューには使わない。</para>
/// <para>コードから開くときは <see cref="FrameworkElement.ContextMenu"/> を直接読まず <see cref="Of"/> を使う
/// （まだ作っていなければ null のため）。</para>
/// </summary>
public static class LazyContextMenu
{
    public static readonly DependencyProperty MenuProperty = DependencyProperty.RegisterAttached(
        "Menu", typeof(DataTemplate), typeof(LazyContextMenu), new PropertyMetadata(null));

    // WPF がどの要素のメニューを開くか決めるのは UIElement に登録したクラスハンドラー。派生型（FrameworkElement）の
    // ハンドラーはその前に呼ばれるので、ここで作っておけば標準の流れがそのまま拾う。
    static LazyContextMenu() => EventManager.RegisterClassHandler(
        typeof(FrameworkElement), FrameworkElement.ContextMenuOpeningEvent,
        new ContextMenuEventHandler((sender, _) => Of((FrameworkElement)sender)));

    public static DataTemplate? GetMenu(DependencyObject element) => (DataTemplate?)element.GetValue(MenuProperty);

    public static void SetMenu(DependencyObject element, DataTemplate? value) => element.SetValue(MenuProperty, value);

    /// <summary>その要素がメニューを持つか（まだ作っていないものも数える。ここでは作らない）。</summary>
    public static bool Has(FrameworkElement element) => element.ContextMenu is not null || GetMenu(element) is not null;

    /// <summary>その要素のメニュー。まだ無ければ作って付ける。メニューを持たない要素は null。</summary>
    public static ContextMenu? Of(FrameworkElement element)
    {
        if (element.ContextMenu is null && GetMenu(element) is { } template)
            element.ContextMenu = (ContextMenu)template.LoadContent();
        return element.ContextMenu;
    }
}
