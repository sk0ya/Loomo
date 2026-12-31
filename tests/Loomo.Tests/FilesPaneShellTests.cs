using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
namespace sk0ya.Loomo.Tests;

/// <summary>ロードマップの「Windowsシェル連携」はファイル一覧（エクスプローラー相当）の話だが、
/// 実装はサイドバーのツリーにだけ入っていた。ファイル一覧からも同じ操作へ届くことを見る。
/// 実体はツリーと同じ DI インスタンスであること（クイックアクセスの状態が2つに割れないこと）も含む。</summary>
public sealed class FilesPaneShellTests : IDisposable
{
    /// <summary>作った ViewModel（フォルダーを見張っている）。一時フォルダーを消す前に捨てる——残すと消した後に監視が発火し、
    /// 共有の UI スレッドで別スレッドの一覧を書き換えてテストホストごと落とす。</summary>
    private readonly List<IDisposable> _created = new();

    private readonly string _base;
    private readonly string _root;
    private readonly FakeWorkspaceService _workspace = new();
    private readonly FakeQuickAccess _quickAccess = new() { Available = true };
    private readonly RecordingShellOperations _shell = new();
    // 履歴は DI で 1 個（シングルトン）。ツリーとファイル一覧はこれを共有する。
    private readonly FileOperationHistory _history = new();
    // CreateColumn が UI スレッド（TestDispatcher）の上で作る。
    private FolderTreeViewModel _tree = null!;

    public FilesPaneShellTests()
    {
        _base = Path.Combine(Path.GetTempPath(), $"loomo-files-shell-{Guid.NewGuid():N}");
        _root = Path.Combine(_base, "ws");
        Directory.CreateDirectory(Path.Combine(_root, "docs"));
        File.WriteAllText(Path.Combine(_root, "a.txt"), "a");
        File.WriteAllText(Path.Combine(_root, "b.txt"), "b");
        _workspace.OpenFolder(_root);
    }

    public void Dispose()
    {
        foreach (var created in _created) created.Dispose();
        try { Directory.Delete(_base, recursive: true); } catch { /* 一時フォルダの削除失敗は無視 */ }
    }

    /// <summary>ツリーと一覧は、読み込みの続きが UI スレッドへ順に戻る前提で書かれている。<see cref="TestDispatcher"/> の中で
    /// 呼ぶこと——外だと続きがプールで割り込み、読み直しの Cancel と前の読み込みの Dispose がぶつかって落ちる（2026-12-30）。</summary>
    private FilesColumnViewModel CreateColumn()
    {
        Assert.NotNull(SynchronizationContext.Current);
        _tree = new FolderTreeViewModel(_workspace,
            new FolderTreeCommandHandler(_workspace, _history), new FolderTreeQuery(),
            shellOperations: _shell, quickAccess: _quickAccess);
        _tree.LoadRoot(_root);
        var column = new FilesColumnViewModel(
            _workspace,
            FolderTreeCommandHandler.Unconfined(_workspace, _history),
            _tree, shellOperations: _shell, quickAccess: _quickAccess);
        column.Restore(snapshot: null, fallbackFolder: _root);
        _created.Add(column);
        return column;
    }

    // 一覧の行は自前で組む。実際の一覧は Git 状態の非同期取得が UI スレッドへ戻る前提で
    // 書かれており（WPF では常にそうなる）、SynchronizationContext の無いテストでは
    // その戻りが別スレッドで走って行の並びが不安定になる。ここで見たいのは
    // 「選択をどこへ渡すか」なので、行の生成そのものには依存しない。
    private FileEntryViewModel Entry(string name, bool isDirectory = false)
        => new(Path.Combine(_root, name), isDirectory, 0, DateTime.Now);

    [Fact]
    public void シェル操作の実体は渡されたものを使う() => TestDispatcher.Run(() =>
    {
        var column = CreateColumn();

        // 別インスタンスを new すると、クイックアクセスの状態が一覧どうしで割れる。
        Assert.Same(_shell, column.ShellOperations);
        Assert.Same(_quickAccess, column.QuickAccess);
        return Task.CompletedTask;
    });

    [Fact]
    public void アプリで開くを選択パスへ渡す() => TestDispatcher.Run(() =>
    {
        var column = CreateColumn();
        var paths = new[] { Path.Combine(_root, "a.txt"), Path.Combine(_root, "b.txt") };

        column.ShellOperations.Execute(ShellFileAction.OpenWith, paths);

        Assert.Equal(new[] { ShellFileAction.OpenWith }, _shell.Calls.Select(call => call.Action));
        Assert.All(_shell.Calls, call => Assert.Equal(paths, call.Paths));
        return Task.CompletedTask;
    });

    [Fact]
    public void 選択項目をZIPにまとめて履歴から取り消せる() => TestDispatcher.Run(async () =>
    {
        var column = CreateColumn();
        var entries = new[] { Entry("a.txt"), Entry("b.txt") };

        var archive = await column.CompressEntriesAsync(entries);

        Assert.True(File.Exists(archive));
        Assert.Equal(_root, Path.GetDirectoryName(archive));

        // 履歴はツリーと共有しているので、ツリー側の Undo でも生成物が消える。
        _tree.UndoFileOperation();
        Assert.False(File.Exists(archive));
    });

    [Fact]
    public void クイックアクセスへのピン留めはフォルダーだけを対象にする() => TestDispatcher.Run(async () =>
    {
        var column = CreateColumn();
        var folder = Entry("docs", isDirectory: true);
        var file = Entry("a.txt");

        Assert.False(column.CanPinToQuickAccess(new[] { file }));
        Assert.True(column.CanPinToQuickAccess(new[] { folder }));

        var pinned = await column.SetQuickAccessPinnedAsync(new[] { folder, file }, pin: true);
        Assert.Equal(1, pinned.SucceededCount);
        Assert.False(pinned.HasFailures);
        Assert.Equal(new[] { folder.FullPath }, _quickAccess.Pinned);

        // 留めたあとは「留める」が消えて「解除」が出る。
        Assert.False(column.CanPinToQuickAccess(new[] { folder }));
        Assert.True(column.CanUnpinFromQuickAccess(new[] { folder }));

        var unpinned = await column.SetQuickAccessPinnedAsync(new[] { folder }, pin: false);
        Assert.Equal(1, unpinned.SucceededCount);
        Assert.Empty(_quickAccess.Pinned);
    });

    [Fact]
    public void 右クリックは余白なら今のフォルダー_1件ならその行が対象() => TestDispatcher.Run(() =>
    {
        var column = CreateColumn();
        var folder = Entry("docs", isDirectory: true);

        var background = Menu(column);
        Assert.Contains("エクスプローラーで開く", background);
        Assert.Contains("貼り付け", background);
        Assert.DoesNotContain(background, header => header is "開く" or "コピー" or "Explorer のメニュー…");

        var single = Menu(column, folder);
        Assert.Contains("開く", single);
        Assert.Contains("ZIPに圧縮", single);
        Assert.Contains("Explorer のメニュー…", single);

        var several = Menu(column, folder, Entry("a.txt"));
        Assert.Contains("コピー", several);
        Assert.DoesNotContain(several, header => header is "開く" or "名前の変更" or "次で開く" or "ZIPに圧縮");
        return Task.CompletedTask;
    });

    [Fact]
    public void ワークスペースを開いていない間は_部屋の画面が要る項目だけ選べない() => TestDispatcher.Run(() =>
    {
        var column = CreateColumn();
        var file = Entry("a.txt");
        MenuRow Terminal() => new FileMenu(column, null!, file, [file]).ListRows(column, file).Single(r => r?.Header == "ペインへ送る")!.Items.First(r => r?.Header == "ターミナル")!;
        Assert.True(Terminal().Enabled);

        column.SetHasRoom(false);
        Assert.False(Terminal().Enabled);
        Assert.True(new FileMenu(column, null!, file, [file]).ListRows(column, file).Single(r => r?.Header == "コピー")!.Enabled);
        return Task.CompletedTask;
    });

    private static List<string> Menu(FilesColumnViewModel column, params FileEntryViewModel[] selection)
    {
        var single = selection is [var only] ? only : null;
        return new FileMenu(column, null!, single, selection).ListRows(column, single).OfType<MenuRow>().Select(row => row.Header).ToList();
    }

    private sealed record ShellCall(ShellFileAction Action, IReadOnlyList<string> Paths);

    private sealed class RecordingShellOperations : IShellFileOperations
    {
        public List<ShellCall> Calls { get; } = new();

        public ShellFileOperationResult Execute(
            ShellFileAction action, IEnumerable<string> paths, CancellationToken cancellationToken = default)
        {
            var list = paths.ToList();
            Calls.Add(new ShellCall(action, list));
            return new(action, list, Array.Empty<string>(), false, null);
        }
    }

    private sealed class FakeQuickAccess : IQuickAccessService
    {
        public bool Available { get; set; }
        public List<string> Pinned { get; } = new();
        public bool IsAvailable => Available;
        public bool IsPinned(string path) => Pinned.Contains(path, StringComparer.OrdinalIgnoreCase);
        public bool CanPin(string path) => Available && Directory.Exists(path) && !IsPinned(path);

        public QuickAccessOperationResult Pin(string path)
        {
            if (!CanPin(path))
                return new(QuickAccessOperationStatus.AlreadyInRequestedState);
            Pinned.Add(path);
            return new(QuickAccessOperationStatus.Succeeded);
        }

        public QuickAccessOperationResult Unpin(string path)
        {
            var index = Pinned.FindIndex(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
            if (index < 0)
                return new(QuickAccessOperationStatus.AlreadyInRequestedState);
            Pinned.RemoveAt(index);
            return new(QuickAccessOperationStatus.Succeeded);
        }

        public QuickAccessBatchResult PinMany(IEnumerable<string> paths) => Apply(paths, Pin);

        public QuickAccessBatchResult UnpinMany(IEnumerable<string> paths) => Apply(paths, Unpin);

        public void Invalidate() { }

        private static QuickAccessBatchResult Apply(
            IEnumerable<string> paths, Func<string, QuickAccessOperationResult> action)
        {
            var succeeded = 0;
            var failed = new List<string>();
            foreach (var path in paths)
            {
                if (action(path).Succeeded) succeeded++;
                else failed.Add(path);
            }
            return new(succeeded, failed, failed.Count == 0 ? null : "fake failure");
        }
    }
}
