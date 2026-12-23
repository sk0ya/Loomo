using System.Diagnostics;
using System.IO;
using System.Windows;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.App.Views;
using sk0ya.Loomo.Core.Abstractions;
using sk0ya.Loomo.Core.Settings;
using sk0ya.Loomo.Services;

namespace ViewHarness.Scenes;

/// <summary>
/// Diff のコミット一覧（§15.4）。実物の <see cref="DiffSessionView"/> と <see cref="DiffSessionViewModel"/> を、一時フォルダーに作った
/// 本物の git リポジトリ（起点のあとに 4 コミット・1 つは長い件名・枝を 1 本取り込んだマージ・作業中の変更あり）で描く。閉じた状態・開いた状態・
/// 1 つ選んだ・範囲で選んだ・前を足した・範囲にコミットが無い、を撮る（2026-11-28）。
/// </summary>
public sealed class DiffCommitPickerScene : IScene
{
    private DiffSessionViewModel? _vm;
    private string _repo = "";
    private string _start = "";

    public string Name => "diff-commit-picker";
    public string Description => "Diff のコミット帯（出した・ホバー・1 つ・範囲・前を足す・コミット無し）";
    public Size Size => new(980, 560);

    private DiffOpenTarget.CommitScope? _here;
    private DiffSessionView? _view;
    private System.Windows.Controls.Canvas? _overlay;

    /// <summary>ポップアップの中身を、本体と同じ位置（点の段の真下・右寄せ）の重ね板へ移して撮れるようにする。</summary>
    private void ShowCommitListOnOverlay()
    {
        var popup = (System.Windows.Controls.Primitives.Popup)_view!.FindName("CommitListPopup");
        var row = (FrameworkElement)_view.FindName("CommitDotsRow");
        if (popup.Child is not FrameworkElement list) return;
        popup.Child = null;
        list.DataContext = _vm;
        var at = row.TranslatePoint(new Point(0, row.ActualHeight), _overlay!);
        System.Windows.Controls.Canvas.SetLeft(list, at.X + Math.Max(0, row.ActualWidth - list.Width));
        System.Windows.Controls.Canvas.SetTop(list, at.Y);
        _overlay!.Children.Add(list);
    }
    private DiffOpenTarget.CommitScope[]? _places;

    public FrameworkElement Build()
    {
        _repo = Path.Combine(Path.GetTempPath(), "loomo-harness-picker-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_repo);
        Git("init", "-q");
        Git("config", "core.autocrlf", "false");
        Commit("README.md", "はじめのコミット");
        _start = Git("rev-parse", "HEAD").Trim();
        Commit("src/Parser.cs", "字句の切り方を直す");
        Commit("src/Diff/CommitPicker.cs", "Diff のコミット一覧を足し、範囲の中の 1 つ・一部だけを選んで差分を見られるようにする（ワークツリーで作業したときも）");
        Commit("tests/PickerTests.cs", "テストを足す");
        // 枝を 1 本取り込む：マージコミットの点はひし形になる。
        Git("checkout", "-q", "-b", "topic");
        Commit("src/Topic.cs", "枝で足す");
        Git("checkout", "-q", "-");
        Git("-c", "user.name=Loomo", "-c", "user.email=loomo@example.test", "merge", "-q", "--no-ff", "-m", "topic を取り込む", "topic");
        Commit("docs/notes.md", "メモ");
        // 長いファイル名（真ん中で省く）と、2 コミットにまたがる変更（範囲全体では 1 つの追加になり、輪は最初のコミットに付く）。
        Write("src/Detach/DetachedWindowManagerService.cs", "a\nb\nc\nd\ne\nf\n");
        CommitStaged("長い名前のファイルを足す");
        Write("src/Detach/DetachedWindowManagerService.cs", "a\nb\nc\nd\ne\nf\ng\nh\n");
        CommitStaged("末尾に 2 行足す");
        File.WriteAllText(Path.Combine(_repo, "src", "Parser.cs"), "作業中の変更");

        var workspace = new WorkspaceService();
        workspace.OpenFolder(_repo);
        var git = new GitService(workspace);
        _vm = new DiffSessionViewModel(git, new NoEditor(), workspace, new DiffFileGateway(),
            new DiffSessionQuery(git), new DiffSessionCommandHandler(git), new LoomoSettings(),
            new GitCompareBaseViewModel(git));
        var view = new DiffSessionView { DataContext = _vm };
        view.ShowStandaloneToolbar();
        // 同じ会話で触ったほかの場所（別のリポジトリ・ワークツリー）と、Claude が作ったコミットの印も出す（§15.4.1）。
        var made = Git("log", "-2", "--format=%H").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var here = new DiffOpenTarget.CommitScope(_repo, _start, null, "Claude の変更",
            "この会話で Claude が作ったコミット（起点のあと）と作業中の変更") { PlaceName = "harness・main", SessionCommits = made };
        var places = new[]
        {
            here,
            here with { PlaceName = "product-b・feature/api" },
            here with { PlaceName = "ワークツリー diff-commit-picker・feature/diff" },
        };
        (_here, _places) = (here, places);
        OnUi(() => _ = _vm.ShowAsync(here with { Places = places }));
        _view = view;
        // ポップアップ（コミットの一覧）は別の窓なので RenderTargetBitmap に写らない。撮るときは中身を同じ位置の重ね板へ移す。
        _overlay = new System.Windows.Controls.Canvas { IsHitTestVisible = false };
        var root = new System.Windows.Controls.Grid();
        root.Children.Add(view);
        root.Children.Add(_overlay);
        return root;
    }

    // 手順はディスパッチャーを通して流す：本体ではコマンドは UI のイベントから走り、await のあとも UI スレッドへ戻る。
    // ハーネスの手順はディスパッチャーの外で呼ばれるので、そのままだと await のあとがスレッドプールで部品に触ってしまう。
    public IEnumerable<SceneStep> Steps(FrameworkElement root) =>
    [
        new SceneStep("strip", () => { }),
        new SceneStep("hover", () => OnUi(() => _ = _vm!.PreviewCommitFilesAsync(_vm.CommitRows.First(r => r.Subject == "テストを足す")))),
        new SceneStep("one", () => OnUi(() => { _ = _vm!.PreviewCommitFilesAsync(null); }) ),
        new SceneStep("one-picked", () => OnUi(() => _vm!.CommitRows.First(r => r.Subject.StartsWith("Diff のコミット一覧")).IsSelected = true)),
        new SceneStep("range", () => OnUi(() =>
        {
            _vm!.CommitRows.First(r => r.IsWorking).IsSelected = true;
            _vm.CommitRows.First(r => r.Subject == "字句の切り方を直す").IsSelected = true;
        })),
        new SceneStep("whole-again", () => OnUi(() => _vm!.ShowWholeScopeCommand.Execute(null))),
        new SceneStep("file-long-name", () => OnUi(() =>
            _vm!.SelectedFile = _vm.Files.FirstOrDefault(f => f.DisplayPath.EndsWith("DetachedWindowManagerService.cs")))),
        new SceneStep("change-origin", () => OnUi(() => _vm!.JumpToFirstChange())),
        new SceneStep("earlier", () => OnUi(() => _vm!.ShowEarlierCommitsCommand.Execute(null))),
        new SceneStep("whole", () => OnUi(() => _vm!.ShowWholeScopeCommand.Execute(null))),
        // 札から開いた形（§15.4）：この会話のファイルだけ → チェックを外す → この会話のファイルが無いコミットを選んだ空。
        new SceneStep("session-files", () => OnUi(() => _ = _vm!.ShowAsync(_here! with
        {
            Places = _places!,
            SessionFiles = [Path.Combine(_repo, "src", "Detach", "DetachedWindowManagerService.cs"), Path.Combine(_repo, "src", "Parser.cs")],
        }))),
        new SceneStep("session-all", () => OnUi(() => _vm!.OnlySessionFiles = false)),
        new SceneStep("session-empty", () => OnUi(() =>
        {
            _vm!.OnlySessionFiles = true;
            _vm.CommitRows.First(r => r.Subject == "テストを足す").IsSelected = true;
        })),
        // コミットの一覧（点の段の「一覧」）：全体・1 つ選んだ・範囲で選んだ。
        new SceneStep("list", () => OnUi(() =>
        {
            _ = _vm!.ShowAsync(_here! with { Places = _places! });
        })),
        new SceneStep("list-open", () => OnUi(ShowCommitListOnOverlay)),
        new SceneStep("list-picked", () => OnUi(() => _vm!.CommitRows.First(r => r.IsMerge).IsSelected = true)),
        new SceneStep("list-range", () => OnUi(() => _vm!.CommitRows.First(r => r.Subject == "字句の切り方を直す").IsSelected = true)),
        new SceneStep("no-commits", () => OnUi(() =>
        {
            _ = _vm!.ShowAsync(new DiffOpenTarget.CommitScope(_repo, "HEAD", null, "Claude の変更"));
            _vm.IsCommitPickerOpen = true;   // 作業中だけなら帯は出ない。見出しの「コミット」で出した状態
        })),
    ];

    private static void OnUi(Action action)
        => System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(action);

    private void Commit(string file, string message)
    {
        var path = Path.Combine(_repo, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, message + "\n");
        Git("add", file);
        Git("-c", "user.name=Loomo", "-c", "user.email=loomo@example.test", "commit", "-q", "-m", message);
    }

    private void Write(string file, string text)
    {
        var path = Path.Combine(_repo, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        Git("add", file);
    }

    private void CommitStaged(string message)
        => Git("-c", "user.name=Loomo", "-c", "user.email=loomo@example.test", "commit", "-q", "-m", message);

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
