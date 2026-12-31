using System.Windows;
using System.Windows.Documents;

namespace sk0ya.Loomo.App.Converters;

/// <summary>Git の状態文字（M/A/D/R/?/U…）に応じた文字色を付ける添付プロパティ。色はテーマの鍵（Git*）への参照として
/// 置くので、テーマを切り替えるとその場で変わる。</summary>
public static class GitStatusColor
{
    public static readonly DependencyProperty StatusProperty = DependencyProperty.RegisterAttached(
        "Status", typeof(string), typeof(GitStatusColor), new PropertyMetadata(null, OnStatusChanged));

    public static string? GetStatus(DependencyObject o) => (string?)o.GetValue(StatusProperty);
    public static void SetStatus(DependencyObject o, string? value) => o.SetValue(StatusProperty, value);

    internal static string KeyFor(string? status) => status switch
    {
        "M" => "GitModified",
        "A" or "?" or "C" => "GitAdded",
        "D" or "U" => "GitConflicted",
        "R" => "GitRenamed",
        _ => "FgDim",
    };

    private static void OnStatusChanged(DependencyObject o, DependencyPropertyChangedEventArgs e)
    {
        var key = KeyFor(e.NewValue as string);
        if (o is FrameworkElement element)
            element.SetResourceReference(TextElement.ForegroundProperty, key);
        else if (o is FrameworkContentElement content)
            content.SetResourceReference(TextElement.ForegroundProperty, key);
    }
}
