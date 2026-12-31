using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace sk0ya.Loomo.App.Converters;

/// <summary>Git の状態文字（M/A/D/R/?/U…）や参照の種類に応じた色を付ける添付プロパティ。色はテーマの鍵（Git*）への参照として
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

    /// <summary>コミットに付いた参照の種類（ブランチ／リモート／タグを一目で分ける）。枠なら線の色、文字なら文字色に付く。</summary>
    public static readonly DependencyProperty RefKindProperty = DependencyProperty.RegisterAttached(
        "RefKind", typeof(GitRefKind?), typeof(GitStatusColor),
        new PropertyMetadata(null, (o, e) => Paint(o, KeyFor(e.NewValue as GitRefKind?))));

    public static GitRefKind? GetRefKind(DependencyObject o) => (GitRefKind?)o.GetValue(RefKindProperty);
    public static void SetRefKind(DependencyObject o, GitRefKind? value) => o.SetValue(RefKindProperty, value);

    internal static string KeyFor(GitRefKind? kind) => kind switch
    {
        GitRefKind.LocalBranch => "GitRenamed",
        GitRefKind.RemoteBranch => "GitRemote",
        GitRefKind.Tag => "GitModified",
        GitRefKind.Head => "GitAdded",
        _ => "GitIgnored",
    };

    private static void OnStatusChanged(DependencyObject o, DependencyPropertyChangedEventArgs e)
        => Paint(o, KeyFor(e.NewValue as string));

    private static void Paint(DependencyObject o, string key)
    {
        if (o is Border border)
            border.SetResourceReference(Border.BorderBrushProperty, key);
        else if (o is FrameworkElement element)
            element.SetResourceReference(TextElement.ForegroundProperty, key);
        else if (o is FrameworkContentElement content)
            content.SetResourceReference(TextElement.ForegroundProperty, key);
    }
}
