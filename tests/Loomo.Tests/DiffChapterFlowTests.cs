using System.IO;
using System.Windows.Threading;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Core.Diff;
using sk0ya.Loomo.Services;

namespace sk0ya.Loomo.Tests;

/// <summary>説明の順で読む（§15.4.4）を、実物の git と実物の VM で通す。</summary>
public sealed class DiffChapterFlowTests : IDisposable
{
    private readonly string _repo = Path.Combine(Path.GetTempPath(), "loomo-chapters-" + Guid.NewGuid().ToString("N"));
    private string _start = "";

    public DiffChapterFlowTests()
    {
        Directory.CreateDirectory(_repo);
        Git("init", "-q");
        Git("config", "core.autocrlf", "false");
        Commit("a.txt", "initial");
        _start = Git("rev-parse", "HEAD").Trim();
        Commit("b.txt", "b を足す");
        Commit("c.txt", "c を足す");
        Commit("d.txt", "d を足す");
        File.WriteAllText(Path.Combine(_repo, "e.txt"), "まだコミットしていない");
    }

    public void Dispose()
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(_repo, "*", SearchOption.AllDirectories))
                File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(_repo, recursive: true);
        }
        catch { }
    }

    private static DiffChapter Chapter(string title, params string[] places)
        => new(title, "ひとこと", places.Select(p => DiffChapterPlace.Parse(p)!).ToList());

    private DiffChapterGaps? _gaps;

    private DiffSessionViewModel Open(params DiffChapter[] chapters)
    {
        var vm = CreateViewModel();
        var show = vm.ShowAsync(new DiffOpenTarget.CommitScope(_repo, _start, null, "Claude の変更") { Chapters = chapters, ChaptersApplied = g => _gaps = g });
        PumpUntil(() => show.IsCompleted && vm.Files.Count == 4 && (chapters.Length == 0 || _gaps is not null));
        return vm;
    }

    private static string[] Bodies(DiffSessionViewModel vm) => vm.DiffRows.Where(r => r.Kind == "Added").Select(r => r.Text).ToArray();

    [Fact]
    public void 章の順に並び_入らない変更は最後に出て_ファイル順へ戻れる() => RunSta(() =>
    {
        var vm = Open(Chapter("まず d", "d.txt", "b.txt:1"), Chapter("ずれた章", "c.txt:50-60"));

        Assert.True(vm.IsChapterView);
        Assert.Equal(["まず d", "ずれた章", DiffSessionViewModel.UnexplainedTitle], vm.Chapters.Select(c => c.Title));
        Assert.Equal(["+d を足す", "+b を足す"], Bodies(vm));
        Assert.Equal("d.txt", vm.SelectedFile!.DisplayPath);
        Assert.Equal("見つからない場所 1", vm.Chapters[1].MissingLabel);
        Assert.Equal(["c.txt", "e.txt"], _gaps!.Uncovered.Select(p => p.ToString()));   // Claude に返して入れ直させる
        Assert.Equal(["c.txt:50-60"], _gaps.Missing.Select(p => p.ToString()));

        vm.SelectedChapter = vm.Chapters[1];   // 一覧から移っても、見ていた章に印が付く
        Assert.Equal([true, false, false], vm.Chapters.Select(c => c.IsRead));
        Assert.Contains("c.txt:50-60", vm.DiffRows[0].Text);
        vm.MarkViewedAndNextCommand.Execute(null);
        Assert.Equal(["+c を足す", "+まだコミットしていない"], Bodies(vm));   // 指し損ねた変更も隠さない
        vm.MarkViewedAndNextCommand.Execute(null);
        Assert.Equal("すべての章を読みました。", vm.StatusMessage);

        vm.IsFileOrder = true;
        Assert.True(vm.HasChapters);
        Assert.Equal((true, 0), (vm.IsFileOrder, vm.LayoutIndex));   // 元の表示形式（左右）へ
        PumpUntil(() => vm.SideRows.Count > 0);
    });

    [Fact]
    public void 漏れが無ければ章だけが並び_あとの書き込みがあれば最後に出て_消えれば引っ込む() => RunSta(() =>
    {
        var vm = Open(Chapter("e の話", "e.txt"), Chapter("ほか", "b.txt", "c.txt", "d.txt"));
        Assert.Equal(["+まだコミットしていない"], Bodies(vm));
        Assert.Equal(["e の話", "ほか"], vm.Chapters.Select(c => c.Title));
        Assert.Empty(_gaps!.Uncovered);
        vm.MarkViewedAndNextCommand.Execute(null);

        File.WriteAllText(Path.Combine(_repo, "e.txt"), "先頭に足した\nまだコミットしていない");
        var refresh = vm.RefreshAfterRepositoryChangeAsync();
        PumpUntil(() => refresh.IsCompleted && vm.Chapters.Count == 3);
        Assert.True(vm.Chapters[0].IsRead);
        vm.SelectedChapter = vm.Chapters[2];
        Assert.Equal(["+先頭に足した"], Bodies(vm));

        File.WriteAllText(Path.Combine(_repo, "e.txt"), "まだコミットしていない");
        refresh = vm.RefreshAfterRepositoryChangeAsync();
        PumpUntil(() => refresh.IsCompleted && vm.Chapters.Count == 2);
        Assert.Same(vm.Chapters[1], vm.SelectedChapter);   // 見ていた行が消えたら、その手前へ
        Assert.True(vm.Chapters[0].IsRead);
    });

    [Fact]
    public void コミットを選ぶと章は引っ込み_全体で戻り_別の差分では消える() => RunSta(() =>
    {
        var vm = Open(Chapter("全部", "b.txt", "c.txt", "d.txt", "e.txt"));
        PumpUntil(() => vm.CommitRows.Any(r => r.Subject == "c を足す"));
        vm.CommitRows.Single(r => r.Subject == "c を足す").IsSelected = true;
        PumpUntil(() => vm.Files.Count == 1);
        Assert.False(vm.HasChapters);
        Assert.False(vm.IsChapterView);

        vm.ShowWholeScopeCommand.Execute(null);
        PumpUntil(() => vm.IsChapterView && vm.Files.Count == 4 && Bodies(vm).Length == 4);

        var show = vm.ShowAsync(new DiffOpenTarget.CommitScope(_repo, _start, null, "ふつう"));
        PumpUntil(() => show.IsCompleted && vm.Files.Count == 4 && !vm.IsBusy);
        Assert.False(vm.HasChapters);
        Assert.Empty(vm.Chapters);
        Assert.Equal(0, vm.LayoutIndex);
    });

    private DiffSessionViewModel CreateViewModel()
    {
        var workspace = new FakeWorkspaceService(_repo);
        var git = new GitService(workspace);
        return new DiffSessionViewModel(git, new FakeEditorService(), workspace, new DiffFileGateway(),
            new DiffSessionQuery(git), new DiffSessionCommandHandler(git), new LoomoSettings(),
            new GitCompareBaseViewModel(git));
    }

    private static string[] Names(DiffSessionViewModel vm) => vm.Files.Select(f => f.DisplayPath).OrderBy(p => p).ToArray();

    private void Commit(string file, string message)
    {
        File.WriteAllText(Path.Combine(_repo, file), message);
        Git("add", file);
        Git("-c", "user.name=t", "-c", "user.email=t@t", "commit", "-q", "-m", message);
    }

    private string Git(params string[] args) => ClaudeSessionWorkTests.Git(_repo, args);

    private static void PumpUntil(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("条件が満たされないまま時間切れ");
            var frame = new DispatcherFrame();
            _ = Dispatcher.CurrentDispatcher.BeginInvoke(
                DispatcherPriority.ApplicationIdle, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
            Thread.Sleep(10);
        }
    }

    private static void RunSta(Action action)
    {
        Exception? exception = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { exception = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (exception is not null)
            throw exception;
    }
}
