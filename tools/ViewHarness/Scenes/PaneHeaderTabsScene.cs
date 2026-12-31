using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.App.Views;

namespace ViewHarness.Scenes;

/// <summary>ペインのヘッダーの印とタブ（§21.4）。スタイルとパネルは本物、右端のボタンは見本。</summary>
public sealed class PaneHeaderTabsScene : IScene
{
    /// <summary>帯ごとに 1 つ（収まった枚数は帯の側が書き込むので、共有すると「+N」が混ざる）。</summary>
    private readonly List<TabsViewModel> _all = [];
    private readonly Guid[] _editors = Enumerable.Range(0, 6).Select(_ => Guid.NewGuid()).ToArray();
    private readonly Guid[] _terminals = Enumerable.Range(0, 2).Select(_ => Guid.NewGuid()).ToArray();

    public string Name => "pane-header-tabs";
    public string Description => "ペインのヘッダーの印とタブ：広い・狭い・長い名前・同名・色・プレビュー・ホイールで送る・掴んで運ぶ・1枚・0枚";
    public Size Size => new(760, 330);

    public FrameworkElement Build()
    {
        _all.Clear();   // テーマ×文字サイズごとに組み直される
        var root = new StackPanel();
        foreach (var (kind, width) in new[] { ("Terminal", 720.0), ("Editor", 720), ("Browser", 720), ("Editor", 380), ("Browser", 260), ("Editor", 200) })
        {
            var tabs = Tabs();
            _all.Add(tabs);
            var bar = Bar(kind, width);
            bar.DataContext = new { Tabs = tabs };
            root.Children.Add(bar);
        }
        return root;
    }

    private TabsViewModel Tabs()
    {
        var tabs = new TabsViewModel();
        string[] paths = [@"C:\w\src\ShellWindow.xaml", @"C:\w\a\index.ts", @"C:\w\b\index.ts", @"C:\w\README.md", @"C:\w\x.cs", @"C:\w\y.cs"];
        for (var i = 0; i < paths.Length; i++)
            tabs.AddEditorTab(_editors[i], paths[i], i == 1, i == 2);
        tabs.AddTerminalTab(_terminals[0], "✳ ヘッダー改善", true, colorKey: "red");
        tabs.AddTerminalTab(_terminals[1], "pwsh", false);
        tabs.AddBrowserTab(Guid.NewGuid(), "とても長いページの題名がここに入るので途中で省く", true, "https://example.com/");
        tabs.AddBrowserTab(Guid.NewGuid(), "", false);
        return tabs;
    }

    public IEnumerable<SceneStep> Steps(FrameworkElement root) =>
    [
        new("switch", () => _all.ForEach(t => t.SetActive(TabEntryKind.Editor, _editors[0]))),
        new("preview-missing", () => _all.ForEach(t =>
        {
            t.SetEditorTabPreview(_editors[0], true);
            t.UpdateEditorTab(_editors[2], @"C:\w\b\index.ts", false, isMissing: true);
        })),
        new("scrolled", () => { foreach (var panel in Panels(root)) panel.ScrollBy(-2); }),
        new("dragged", () => _all[1].EditorHeader.Items[2].IsDragged = true),
        new("few", () => _all.ForEach(t =>
        {
            foreach (var id in _editors.Skip(1)) t.Remove(TabEntryKind.Editor, id);
            foreach (var id in _terminals) t.Remove(TabEntryKind.Terminal, id);
        })),
    ];

    private static IEnumerable<PaneHeaderTabPanel> Panels(DependencyObject from)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(from); i++)
        {
            var child = VisualTreeHelper.GetChild(from, i);
            if (child is PaneHeaderTabPanel panel)
                yield return panel;
            else
                foreach (var inner in Panels(child))
                    yield return inner;
        }
    }

    private static FrameworkElement Bar(string kind, double width) => (FrameworkElement)XamlReader.Parse($$"""
        <DockPanel xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" Width="{{width}}" Margin="0,0,0,12"
                   HorizontalAlignment="Left" Style="{DynamicResource PaneHeaderBar}">
          <ContentControl DockPanel.Dock="Left" Style="{DynamicResource PaneHeaderIcon}" Content="{DynamicResource PaneIcon.{{kind}}}" />
          <Button DockPanel.Dock="Right" Style="{DynamicResource CaptionButton}" Width="30" Height="24" Content="—" ToolTip="このペインを隠す" />
          <Grid>
            <DockPanel HorizontalAlignment="Left" Margin="0,0,16,0">
              <Button DockPanel.Dock="Right" Style="{DynamicResource CaptionButton}" Width="Auto" MinWidth="26" Height="Auto" Content="+" FontSize="{DynamicResource Fs15}" ToolTip="新しいタブ" />
              <Button DockPanel.Dock="Right" Style="{DynamicResource CaptionButton}" Width="Auto" MinWidth="24" Height="Auto" ToolTip="タブ一覧">
                <TextBlock Text="{Binding Tabs.{{kind}}Header.OverflowLabel}" Margin="6,0" FontSize="{DynamicResource Fs11}" Foreground="{DynamicResource FgDim}" />
              </Button>
              <ItemsControl Style="{DynamicResource PaneHeaderTabStrip}" DataContext="{Binding Tabs.{{kind}}Header}" />
            </DockPanel>
          </Grid>
        </DockPanel>
        """);
}
