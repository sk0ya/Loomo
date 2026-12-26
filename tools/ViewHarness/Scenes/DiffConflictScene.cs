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
/// Diff の競合の表示（§24.124・§24.125）。一時フォルダーの本物の git リポジトリでマージを止め、実物の <see cref="DiffSessionView"/> で撮る：
/// 片方が消して片方が直した衝突（どちらが何をしたか・元の版からの差分）と、マーカーのある衝突の「現在地」の帯（Ours／Theirs を書いたコミット）。
/// </summary>
public sealed class DiffConflictScene : IScene
{
    private DiffSessionViewModel? _vm;
    private GitService? _git;
    private string _repo = "";

    public string Name => "diff-conflict";
    public string Description => "Diff の競合（消した側と直した側の差分・現在地の帯の「Ours／Theirs を書いたコミット」）";
    public Size Size => new(1280, 720);

    public FrameworkElement Build()
    {
        _repo = Path.Combine(Path.GetTempPath(), "loomo-harness-conflict-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_repo);
        Git("init", "-q", "-b", "main");
        Git("config", "core.autocrlf", "false");
        Git("config", "user.name", "Loomo");
        Git("config", "user.email", "loomo@example.test");

        var settings = Enumerable.Range(1, 30).Select(i => $"setting{i} = {i}").ToList();
        WriteFile("config/settings.ini", settings);
        WriteFile("src/greeting.txt", ["こんにちは", "今日はいい天気です", "さようなら"]);
        Git("add", "-A");
        Git("commit", "-q", "-m", "はじめ");

        Git("switch", "-q", "-c", "feature");
        Git("rm", "-q", "config/settings.ini");
        WriteFile("src/greeting.txt", ["こんにちは", "今日は雨が降っています（とても長い一行で、横に広い画面でも欠けないかを見るための文です）", "さようなら"]);
        Git("add", "-A");
        Git("commit", "-q", "-m", "設定ファイルをやめて、挨拶を雨の日に");

        Git("switch", "-q", "main");
        settings[4] = "setting5 = 50   # 値を上げた";
        settings.Add("setting31 = 31");
        WriteFile("config/settings.ini", settings);
        WriteFile("src/greeting.txt", ["こんにちは", "今日は晴れています", "さようなら"]);
        Git("add", "-A");
        Git("commit", "-q", "-m", "設定を足し、挨拶を晴れの日に");
        Git("merge", "feature");

        var workspace = new WorkspaceService();
        workspace.OpenFolder(_repo);
        _git = new GitService(workspace);
        _vm = new DiffSessionViewModel(_git, new NoEditor(), workspace, new DiffFileGateway(),
            new DiffSessionQuery(_git), new DiffSessionCommandHandler(_git), new LoomoSettings(),
            new GitCompareBaseViewModel(_git));
        var view = new DiffSessionView { DataContext = _vm };
        view.ShowStandaloneToolbar();
        OnUi(() => _ = ShowAsync("config/settings.ini"));
        return view;
    }

    public IEnumerable<SceneStep> Steps(FrameworkElement root) =>
    [
        new SceneStep("modify-delete", () => OnUi(() => _ = ShowAsync("config/settings.ini"))),
        new SceneStep("markers", () => OnUi(() => _ = ShowAsync("src/greeting.txt"))),
        new SceneStep("theirs-origin", () => OnUi(() => _vm!.Conflict.OpenCurrentTheirsOriginCommand.Execute(null))),
    ];

    private async Task ShowAsync(string path)
    {
        var status = await _git!.GetStatusAsync();
        var entry = status.Unstaged.Concat(status.Staged).First(e => e.Path == path);
        await _vm!.ShowWorkingTreeFileAsync(entry);
    }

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
        var info = new ProcessStartInfo("git") { WorkingDirectory = _repo, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        using var process = Process.Start(info)!;
        var output = process.StandardOutput.ReadToEnd();
        process.StandardError.ReadToEnd();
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
