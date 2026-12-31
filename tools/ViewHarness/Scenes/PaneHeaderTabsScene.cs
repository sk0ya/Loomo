using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using sk0ya.Loomo.App.ViewModels;

namespace ViewHarness.Scenes;

/// <summary>ペインのヘッダーの印と最近使ったタブ（§21.4）。スタイルとパネルは本物、右端のボタンは見本。</summary>
public sealed class PaneHeaderTabsScene : IScene
{
    private TabsViewModel _tabs = new();
    private readonly Guid[] _editors = Enumerable.Range(0, 6).Select(_ => Guid.NewGuid()).ToArray();
    private readonly Guid[] _terminals = Enumerable.Range(0, 2).Select(_ => Guid.NewGuid()).ToArray();

    public string Name => "pane-header-tabs";
    public string Description => "ペインのヘッダーの印と最近使ったタブ：広い・狭い・長い名前・同名・色・プレビュー・1枚・0枚";
    public Size Size => new(760, 330);

    public FrameworkElement Build()
    {
        _tabs = new();   // テーマ×文字サイズごとに組み直される
        string[] paths = [@"C:\w\src\ShellWindow.xaml", @"C:\w\a\index.ts", @"C:\w\b\index.ts", @"C:\w\README.md", @"C:\w\x.cs", @"C:\w\y.cs"];
        for (var i = 0; i < paths.Length; i++)
            _tabs.AddEditorTab(_editors[i], paths[i], i == 1, false);
        foreach (var i in new[] { 0, 1, 2 })
            _tabs.ActivateEditorTab(_editors[i]);
        _tabs.AddTerminalTab(_terminals[0], "✳ ヘッダー改善", true, colorKey: "red");
        _tabs.AddTerminalTab(_terminals[1], "pwsh", false);
        _tabs.AddBrowserTab(Guid.NewGuid(), "とても長いページの題名がここに入るので途中で省く", true, "https://example.com/");
        _tabs.AddBrowserTab(Guid.NewGuid(), "", false);

        var root = new StackPanel { DataContext = new { Tabs = _tabs } };
        foreach (var (kind, width) in new[] { ("Terminal", 720.0), ("Editor", 720), ("Browser", 720), ("Editor", 380), ("Browser", 260), ("Editor", 200) })
            root.Children.Add(Bar(kind, width));
        return root;
    }

    public IEnumerable<SceneStep> Steps(FrameworkElement root) =>
    [
        new("switch", () => _tabs.ActivateEditorTab(_editors[0])),
        new("preview-missing", () =>
        {
            _tabs.SetEditorTabPreview(_editors[0], true);
            _tabs.UpdateEditorTab(_editors[2], @"C:\w\b\index.ts", false, isMissing: true);
        }),
        new("few", () =>
        {
            foreach (var id in _editors.Skip(1)) _tabs.RemoveEditorTab(id);
            foreach (var id in _terminals) _tabs.RemoveTerminalTab(id);
        }),
    ];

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
