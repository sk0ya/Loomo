using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.App.Views;
using sk0ya.Loomo.Core.Abstractions;
using sk0ya.Loomo.Core.Settings;
using sk0ya.Loomo.Services;

namespace ViewHarness.Scenes;

/// <summary>
/// Diff の左右並び（2026-12-05 の作り直し）。実物の <see cref="DiffSessionView"/> と <see cref="DiffSessionViewModel"/> を、一時フォルダーに作った
/// 本物の git リポジトリで描く：書き換え（似た行）・足しただけの塊・消しただけの塊・長い行・深いフォルダーのファイル。
/// 見取り図の帯・書き換えの色・無地の空き行・行の詳細・フォルダーで分けない一覧を、最初・次の変更・長い行・フォルダー別・詳細を畳む、で撮る。
/// 足したファイル・消したファイル（片側だけを全幅で出す・§24.117）と、そこから左右へ戻るところも撮る。
/// </summary>
public sealed class DiffSideScene : IScene
{
    private DiffSessionViewModel? _vm;
    private string _repo = "";
    private string _start = "";

    public string Name => "diff-side";
    public string Description => "Diff の左右並び（見取り図の帯・書き換えの色・行の詳細・ファイル名を頭にした一覧）";
    public Size Size => new(1280, 720);

    public FrameworkElement Build()
    {
        _repo = Path.Combine(Path.GetTempPath(), "loomo-harness-side-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_repo);
        Git("init", "-q");
        Git("config", "core.autocrlf", "false");

        var original = Enumerable.Range(1, 160).Select(i => i switch
        {
            12 => "        var total = Sum(items);",
            13 => "        return total;",
            40 => "    // 端末の常駐ホスト：最後の Loomo が正常に終わるならシェルを残さない。落ちたときはここを通らず、シェルは生き残って次の起動で戻る。",
            _ => $"    line {i:000}: something.Do({i});",
        }).ToList();
        WriteFile("src/Loomo.App/Views/Shell/Workspace/ShellWindow.Sessions.cs", original);
        WriteFile("tests/Loomo.Tests/ShellSessionTests.cs", ["a", "b", "c"]);
        WriteFile("README.md", ["# readme"]);
        Git("add", "-A");
        Git("-c", "user.name=Loomo", "-c", "user.email=loomo@example.test", "commit", "-q", "-m", "はじめ");
        _start = Git("rev-parse", "HEAD").Trim();

        var changed = new List<string>(original);
        changed[11] = "        var total = Sum(items, tax);";                       // 書き換え（似た行）
        changed[39] = "    // 端末の常駐ホスト（§34.6）：最後の Loomo が正常に終わるならシェルを残さない。乗り換えのときは伝えない（シェルを次の版へ渡す）。";
        changed.RemoveRange(70, 6);                                                   // 消しただけの塊
        changed.InsertRange(120, Enumerable.Range(1, 18).Select(i => $"    added {i}: Handoff.Step({i});"));  // 足しただけの塊
        WriteFile("src/Loomo.App/Views/Shell/Workspace/ShellWindow.Sessions.cs", changed);
        WriteFile("tests/Loomo.Tests/ShellSessionTests.cs", ["a", "B", "c", "d"]);
        WriteFile("tools/dev/Restart-LoomoStable.ps1", ["param()", "Write-Host 'restart'"]);
        File.Delete(Path.Combine(_repo, "README.md"));                                // 消したファイル（左だけを出す・§24.117）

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
        new SceneStep("open", () => OnUi(SelectSessions)),
        new SceneStep("first-change", () => OnUi(() => _vm!.JumpToFirstChange())),
        new SceneStep("long-line", () => OnUi(() => { _vm!.JumpToNextChangeCommand.Execute(null); })),
        new SceneStep("added-block", () => OnUi(() =>
        {
            _vm!.JumpToNextChangeCommand.Execute(null);
            _vm.JumpToNextChangeCommand.Execute(null);
        })),
        // 一覧の既定はフォルダー別。切ると、ファイル名を頭にフォルダーを後ろへ淡く添える。
        new SceneStep("flat-list", () => OnUi(() => _vm!.GroupFilesByFolder = false)),
        new SceneStep("detail-off", () => OnUi(() =>
        {
            _vm!.GroupFilesByFolder = true;
            _vm.ShowLineDetail = false;
        })),
        // §24.117：片側にしか中身が無いファイルは、ある側のエディタだけを全幅で出す。両側あるファイルへ戻ると左右に戻る。
        new SceneStep("added-file", () => OnUi(() =>
        {
            _vm!.ShowLineDetail = true;
            Select("Restart-LoomoStable.ps1");
        })),
        new SceneStep("deleted-file", () => OnUi(() => Select("README.md"))),
        // Markdown では表示形式の隣に「テキスト／描画」の選び口（いまの値の 1 語）。描画にすると表示形式と空白の選び口は退く。
        new SceneStep("markdown-render", () => OnUi(() => _vm!.IsMarkdownRender = true)),
        new SceneStep("back-to-both", () => OnUi(SelectSessions)),
    ];

    private void Select(string fileName)
        => _vm!.SelectedFile = _vm.Files.FirstOrDefault(f => f.DisplayPath.EndsWith(fileName)) ?? _vm.SelectedFile;

    private void SelectSessions()
        => _vm!.SelectedFile = _vm.Files.FirstOrDefault(f => f.DisplayPath.EndsWith("ShellWindow.Sessions.cs")) ?? _vm.SelectedFile;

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
