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

/// <summary>Diff を Claude の説明する順で読む画面（§15.4.4）。実物の View と VM を、一時フォルダーの本物の git リポジトリで描く。</summary>
public sealed class DiffChaptersScene : IScene
{
    private DiffSessionViewModel? _vm;
    private string _repo = "";
    private string _start = "";

    public string Name => "diff-chapters";
    public string Description => "Diff の説明の順（章の一覧・読んだ印・見つからない場所・どの章にも無い変更）";
    public Size Size => new(1280, 720);

    public FrameworkElement Build()
    {
        _repo = Path.Combine(Path.GetTempPath(), "loomo-harness-chapters-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_repo);
        Git("init", "-q");
        Git("config", "core.autocrlf", "false");

        WriteFile("src/Window/Placement.cs", Enumerable.Range(1, 30).Select(i => $"    Line{i}();"));
        WriteFile("docs/design.md", ["# 窓の位置"]);
        Git("add", "-A");
        Git("-c", "user.name=Loomo", "-c", "user.email=loomo@example.test", "commit", "-q", "-m", "はじめ");
        _start = Git("rev-parse", "HEAD").Trim();

        var code = Enumerable.Range(1, 30).Select(i => $"    Line{i}();").ToList();
        code[4] = "    var monitors = MonitorKey(areas);";
        code.Insert(20, "    Forget(oldest);   // 12 組まで");
        WriteFile("src/Window/Placement.cs", code);
        WriteFile("src/Window/MonitorKey.cs", ["namespace Window;", "", "static class Key", "{", "    // 左から順に並べる", "}"]);
        WriteFile("docs/design.md", ["# 窓の位置", "モニターの組み合わせごとに覚える。"]);

        var workspace = new WorkspaceService();
        workspace.OpenFolder(_repo);
        var git = new GitService(workspace);
        _vm = new DiffSessionViewModel(git, new NoEditor(), workspace, new DiffFileGateway(),
            new DiffSessionQuery(git), new DiffSessionCommandHandler(git), new LoomoSettings(),
            new GitCompareBaseViewModel(git));
        var view = new DiffSessionView { DataContext = _vm };
        view.ShowStandaloneToolbar();
        OnUi(() => _ = _vm.ShowAsync(new DiffOpenTarget.CommitScope(_repo, _start, null, "作業中の変更")
        {
            Chapters =
            [
                new DiffChapter("組み合わせの名前を作る", "同じモニターを同じ並びで繋げば同じ名前になる。並べ替えている理由だけ見れば十分です。",
                    [new("src/Window/MonitorKey.cs", 0, 0)]),
                new DiffChapter("覚えている置き場所を、いまの組み合わせで引くように変える（長い見出しは折り返す）", "初めての組み合わせでは最後の置き場所を使う。",
                    [new("src/Window/Placement.cs", 5, 5), new("src/Window/Old.cs", 10, 20)]),
                new DiffChapter("設計書", "", [new("docs/design.md", 0, 0)]),
            ],
        }));
        return view;
    }

    public IEnumerable<SceneStep> Steps(FrameworkElement root) =>
    [
        new SceneStep("open", () => { }),
        new SceneStep("second", () => OnUi(() => _vm!.MarkViewedAndNextCommand.Execute(null))),
        new SceneStep("unexplained", () => OnUi(() =>
        {
            _vm!.MarkViewedAndNextCommand.Execute(null);
            _vm.MarkViewedAndNextCommand.Execute(null);
        })),
        new SceneStep("file-order", () => OnUi(() => _vm!.IsFileOrder = true)),
    ];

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
