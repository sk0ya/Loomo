using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.App.Views;
using sk0ya.Loomo.Core.Abstractions;
using sk0ya.Loomo.Core.Diff;
using sk0ya.Loomo.Core.Settings;
using sk0ya.Loomo.Services;

namespace ViewHarness.Scenes;

/// <summary>
/// Diff の統合表示・通し（2026-12-09 の読みやすさの直し）。実物の <see cref="DiffSessionView"/> と <see cref="DiffSessionViewModel"/> を、
/// 一時フォルダーの本物の git リポジトリで描く：要素で包み直して字下げが深くなった XAML（中身の同じ行が多い）と、1 語だけ直した C#。
/// 行番号の欄・共通の字下げを詰めた本文・+／- だけの色・@@ の区切り・空白だけの違いに印を付けないこと、を
/// 既定（空白の量は無視）・空白も比べる・通し・全文で撮る。
/// </summary>
public sealed class DiffUnifiedScene : IScene
{
    private DiffSessionViewModel? _vm;
    private string _repo = "";
    private string _start = "";

    public string Name => "diff-unified";
    public string Description => "Diff の統合表示と通し（行番号・字下げ詰め・+／- の色・@@ の区切り）";
    public Size Size => new(1280, 720);

    private static readonly string[] Before =
    [
        "<UserControl>",
        "    <DockPanel>",
        "        <StackPanel Orientation=\"Horizontal\">",
        "            <Grid>",
        "                <CheckBox Content=\"行の詳細\"",
        "                          IsChecked=\"{Binding ShowLineDetail}\"",
        "                          Visibility=\"{Binding ShowSideText, Converter={StaticResource BoolToVis}}\" />",
        "                <!-- Markdown 差分のレンダリング表示。テキスト／描画の切り替えは",
        "                     対象が Markdown のときだけ出す。 -->",
        "                <Border Style=\"{StaticResource SegmentGroup}\"",
        "                        Visibility=\"{Binding CanRenderMarkdown, Converter={StaticResource BoolToVis}}\">",
        "                    <StackPanel Orientation=\"Horizontal\">",
        "                        <RadioButton Style=\"{StaticResource SourceToggle}\" Content=\"テキスト\"",
        "                                     ToolTip=\"パッチの行をそのまま読む（既定）\"",
        "                                     IsChecked=\"{Binding IsMarkdownRender, Converter={StaticResource InverseBool}}\" />",
        "                        <RadioButton Style=\"{StaticResource SourceToggle}\" Content=\"描画\"",
        "                                     ToolTip=\"Markdown をレンダリングし、追加・削除をその文書の中に混ぜて読む\"",
        "                                     IsChecked=\"{Binding IsMarkdownRender}\" />",
        "                    </StackPanel>",
        "                </Border>",
        "            </Grid>",
        "        </StackPanel>",
        "    </DockPanel>",
        "</UserControl>",
    ];

    private static readonly string[] After =
    [
        "<UserControl>",
        "    <DockPanel>",
        "        <StackPanel Orientation=\"Horizontal\">",
        "            <Grid>",
        "                <CheckBox Content=\"行の詳細\"",
        "                          IsChecked=\"{Binding ShowLineDetail}\"",
        "                          Visibility=\"{Binding ShowSideText, Converter={StaticResource BoolToVis}}\" />",
        "                <!-- Markdown 差分のレンダリング表示。テキスト／描画の切り替えは",
        "                     対象が Markdown のときだけ出す。表示形式と同じ選び口。 -->",
        "                <Grid Margin=\"0,0,8,0\" VerticalAlignment=\"Center\"",
        "                      Visibility=\"{Binding CanRenderMarkdown, Converter={StaticResource BoolToVis}}\">",
        "                    <Button x:Name=\"MarkdownViewPickerButton\" Style=\"{StaticResource PaneHeaderGhostButton}\"",
        "                            Content=\"{Binding MarkdownViewLabel}\" Click=\"PickerButton_Click\" />",
        "                    <Popup PlacementTarget=\"{Binding ElementName=MarkdownViewPickerButton}\" StaysOpen=\"True\">",
        "                        <Border Style=\"{StaticResource DiffPickerList}\">",
        "                            <StackPanel KeyboardNavigation.DirectionalNavigation=\"Cycle\">",
        "                                <RadioButton Content=\"テキスト\" ToolTip=\"パッチの行をそのまま読む（既定）\"",
        "                                             IsChecked=\"{Binding IsMarkdownRender, Converter={StaticResource InverseBool}}\" />",
        "                                <RadioButton Content=\"描画\" ToolTip=\"Markdown をレンダリングし、追加・削除をその文書の中に混ぜて読む\"",
        "                                             IsChecked=\"{Binding IsMarkdownRender}\" />",
        "                            </StackPanel>",
        "                        </Border>",
        "                    </Popup>",
        "                </Grid>",
        "            </Grid>",
        "        </StackPanel>",
        "    </DockPanel>",
        "</UserControl>",
    ];

    public FrameworkElement Build()
    {
        _repo = Path.Combine(Path.GetTempPath(), "loomo-harness-unified-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_repo);
        Git("init", "-q");
        Git("config", "core.autocrlf", "false");

        // 先頭に 1000 行ほど置いて、行番号が 4 桁になる所で撮る。
        var padding = Enumerable.Range(1, 1000).Select(i => $"<!-- {i} -->").ToList();
        WriteFile("src/Loomo.App/Views/Diff/DiffSessionView.xaml", padding.Concat(Before));
        var code = Enumerable.Range(1, 40).Select(i => $"        Step{i}();").ToList();
        code.Insert(0, "class C {");
        code.Add("}");
        WriteFile("src/Loomo.App.Inspect/ViewModels/Diff/DiffSessionViewModel.Continuous.cs", code);
        Git("add", "-A");
        Git("-c", "user.name=Loomo", "-c", "user.email=loomo@example.test", "commit", "-q", "-m", "はじめ");
        _start = Git("rev-parse", "HEAD").Trim();

        WriteFile("src/Loomo.App/Views/Diff/DiffSessionView.xaml", padding.Concat(After));
        code[20] = "        ResetChangeCursor();   // 行き先の並びが入れ替わる";
        code[21] = "        NotifyMarkdownRenderState();";
        WriteFile("src/Loomo.App.Inspect/ViewModels/Diff/DiffSessionViewModel.Continuous.cs", code);

        var workspace = new WorkspaceService();
        workspace.OpenFolder(_repo);
        var git = new GitService(workspace);
        _vm = new DiffSessionViewModel(git, new NoEditor(), workspace, new DiffFileGateway(),
            new DiffSessionQuery(git), new DiffSessionCommandHandler(git), new LoomoSettings(),
            new GitCompareBaseViewModel(git));
        var view = new DiffSessionView { DataContext = _vm };
        view.ShowStandaloneToolbar();
        OnUi(() => _ = _vm.ShowAsync(new DiffOpenTarget.CommitScope(_repo, _start, null, "作業中の変更")));
        return view;
    }

    public IEnumerable<SceneStep> Steps(FrameworkElement root) =>
    [
        new SceneStep("open", () => OnUi(() => _vm!.LayoutIndex = 1)),
        new SceneStep("unified", () => OnUi(SelectXaml)),
        // 直す前と同じ見方（空白も比べる）：包み直しで字下げの変わった行も赤と緑に入るが、行頭の空白には印を付けない。
        new SceneStep("compare-whitespace", () => OnUi(() => _vm!.Whitespace = DiffWhitespace.Compare)),
        new SceneStep("continuous", () => OnUi(() =>
        {
            _vm!.Whitespace = DiffWhitespace.IgnoreChange;
            _vm.LayoutIndex = 3;
        })),
        // コピーした文字に行番号が混ざらないこと・本文の色が染まっていないことは単体テストで見る。
        new SceneStep("full-file", () => OnUi(() =>
        {
            _vm!.LayoutIndex = 2;
            SelectXaml();
            _vm.JumpToFirstChange();
        })),
    ];

    private void SelectXaml()
        => _vm!.SelectedFile = _vm.Files.FirstOrDefault(f => f.DisplayPath.EndsWith("DiffSessionView.xaml")) ?? _vm.SelectedFile;

    private static void OnUi(Action action)
        => System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(action);

    private void WriteFile(string file, IEnumerable<string> lines)
    {
        var path = Path.Combine(_repo, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, string.Join("\n", lines) + "\n", new UTF8Encoding(false));
    }

    private string Git(params string[] args)
    {
        var info = new ProcessStartInfo("git") { WorkingDirectory = _repo, UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        using var process = Process.Start(info)!;
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return output;
    }

    private sealed class NoEditor : IEditorService
    {
        public string? ActiveFilePath => null;
        public Task OpenFileAsync(string path, CancellationToken ct = default) => Task.CompletedTask;
        public Task<string> GetActiveContentAsync(CancellationToken ct = default) => Task.FromResult("");
        public Task<string> GetSelectedTextAsync(CancellationToken ct = default) => Task.FromResult("");
        public Task OpenDocumentAsync(EditorDocument document, CancellationToken ct = default) => Task.CompletedTask;
    }
}
