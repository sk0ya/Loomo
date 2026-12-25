using System.IO;
using System.Threading;
using System.Windows.Threading;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Services;

namespace sk0ya.Loomo.Tests;

/// <summary>
/// Git ペインのコミット絞り込み。守りたいのは「読み込み済みページの外も検索できる」ことと、
/// その副作用で「作者ドロップダウンが痩せない」こと。
/// 読み直しは実際には打鍵から少し遅れて走る（デバウンス）ので、ここでは <c>ReloadAsync</c> を直接呼ぶ。
///
/// <para>一覧は <see cref="System.Windows.Data.CollectionViewSource"/> 経由の
/// <c>ICollectionView</c> を持ち、<b>作った側のスレッドからしか変更できない</b>。
/// テストの <c>await</c> が既定でスレッドプールへ戻ると例外になるので、
/// VM の生成から後始末までを1本のディスパッチャースレッド上で回す（＝実アプリと同じ形）。</para>
/// </summary>
[Collection(GitProcessTests.Name)]
public sealed class GitHistoryFilterTests : IAsyncLifetime
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "loomo-git-history-tests", Guid.NewGuid().ToString("N"));
    private GitService _git = null!;
    private GitHistoryViewModel _history = null!;

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_root);
        var workspace = new FakeWorkspaceService();
        workspace.OpenFolder(_root);
        _git = new GitService(workspace);

        await MustRunAsync("init", "-b", "main");
        await MustRunAsync("config", "user.email", "loomo@example.invalid");
    }

    public Task DisposeAsync()
    {
        try { Directory.Delete(_root, recursive: true); } catch { /* 競合は無視 */ }
        return Task.CompletedTask;
    }

    [Fact]
    public void 検索語は一覧そのものを絞る() => RunOnDispatcher(async () =>
    {
        await CommitAsync("Alice", "a.txt", "ずっと前の修正");
        await CommitAsync("Alice", "b.txt", "ふつうのコミット");

        _history.LogFilter = "ずっと前";
        await _history.ReloadAsync();

        // 見えている一覧（篩後）だけでなく、<b>読み込んだ行そのもの</b>が絞られている
        // ＝git に条件が渡っている証拠。クライアント側の篩だけなら LogRows には2件残る。
        Assert.Equal(new[] { "ずっと前の修正" }, Subjects());
        Assert.Equal(new[] { "ずっと前の修正" },
            _history.LogRows.Where(row => row.IsCommit).Select(row => row.Subject).ToArray());
    });

    [Fact]
    public void 作者で絞り込んでも作者の選択肢は痩せない() => RunOnDispatcher(async () =>
    {
        await CommitAsync("Alice", "a.txt", "alice のコミット");
        await CommitAsync("Bob", "b.txt", "bob のコミット");
        await _history.ReloadAsync();

        var before = _history.AuthorOptions;
        Assert.Equal(new[] { GitHistoryViewModel.AllAuthorsLabel, "Alice", "Bob" }, before);

        _history.AuthorSelection = "Alice";
        await _history.ReloadAsync();

        // 一覧は Alice だけになるが、選択肢が1件に痩せると他の作者へ切り替えられなくなる
        Assert.Equal(new[] { "alice のコミット" }, Subjects());
        Assert.Equal(new[] { GitHistoryViewModel.AllAuthorsLabel, "Alice", "Bob" }, _history.AuthorOptions);
        // 顔ぶれが変わらないので同じインスタンス（ComboBox の状態を壊さない）
        Assert.Same(before, _history.AuthorOptions);
    });

    [Fact]
    public void スコープを変えると作者の顔ぶれを引き直す() => RunOnDispatcher(async () =>
    {
        await CommitAsync("Alice", "a.txt", "alice のコミット");
        await CommitAsync("Bob", "b.txt", "bob のコミット");
        await _history.ReloadAsync();
        Assert.Contains("Bob", _history.AuthorOptions);

        // a.txt を触ったのは Alice だけ
        await _history.ShowPathAsync(_root, Path.Combine(_root, "a.txt"));

        Assert.Equal(new[] { GitHistoryViewModel.AllAuthorsLabel, "Alice" }, _history.AuthorOptions);
    });

    [Fact]
    public void ファイル履歴はリネームをまたいで続く() => RunOnDispatcher(async () =>
    {
        await CommitAsync("Alice", "old.txt", "作成");
        await MustRunAsync("mv", "old.txt", "new.txt");
        await MustRunAsync("commit", "-m", "改名");

        await _history.ShowPathAsync(_root, Path.Combine(_root, "new.txt"));

        Assert.Equal(new[] { "改名", "作成" }, Subjects());
        Assert.True(_history.IsFileScoped);
        Assert.Equal("new.txt", _history.ScopedPath);
    });

    [Fact]
    public void 選んだ行の履歴はその行を変えたコミットだけを出す() => RunOnDispatcher(async () =>
    {
        // 1〜3 行目と 5〜6 行目を別々のコミットで変える（§24.38）。
        var path = Path.Combine(_root, "lines.txt");
        await File.WriteAllTextAsync(path, "a\nb\nc\nd\ne\nf\n");
        await MustRunAsync("add", "-A");
        await MustRunAsync("commit", "-m", "作成");
        await File.WriteAllTextAsync(path, "A\nb\nc\nd\ne\nf\n");
        await MustRunAsync("commit", "-am", "上を変える");
        await File.WriteAllTextAsync(path, "A\nb\nc\nd\nE\nf\n");
        await MustRunAsync("commit", "-am", "下を変える");

        await _history.ShowPathAsync(_root, path, lineRange: (5, 6));

        Assert.Equal(new[] { "下を変える", "作成" }, Subjects());
        Assert.Equal("lines.txt:5-6", _history.PathScopeLabel);
    });

    [Fact]
    public void 行の範囲は起点をHEADにし_差分もパス指定も付けない()
    {
        var args = new GitLogQuery { PathFilter = "src/a.cs", FollowRenames = true, LineRange = (3, 9) }.ToArguments();

        Assert.Contains("HEAD", args);
        Assert.DoesNotContain("--all", args);
        Assert.Contains("-s", args);
        Assert.Contains("-L3,9:src/a.cs", args);
        Assert.DoesNotContain("--follow", args);
        Assert.DoesNotContain("--", args);
    }

    [Fact]
    public void フォルダーの履歴はリネーム追跡を使わない() => RunOnDispatcher(async () =>
    {
        // --follow は pathspec 1件のファイル向け。フォルダーに付けると git が fatal で終わり、
        // 履歴が丸ごと空になる（サービス側の再試行が効いていることの確認も兼ねる）
        Directory.CreateDirectory(Path.Combine(_root, "docs"));
        await CommitAsync("Alice", Path.Combine("docs", "a.md"), "文書を追加");

        await _history.ShowPathAsync(_root, Path.Combine(_root, "docs"));

        Assert.False(_history.IsFileScoped);
        Assert.Equal(new[] { "文書を追加" }, Subjects());
    });

    [Fact]
    public void コミットへ手繰るときは絞り込みを外す() => RunOnDispatcher(async () =>
    {
        var target = await CommitAsync("Alice", "a.txt", "目的のコミット");
        await CommitAsync("Alice", "b.txt", "別のコミット");
        await _history.ReloadAsync();

        _history.LogFilter = "別の";
        await _history.ReloadAsync();
        Assert.Equal(new[] { "別のコミット" }, Subjects());

        await _history.SelectCommitAsync(target);

        // 絞り込みが残っていると git 側が篩ってしまい、目的のコミットへ着地できない
        Assert.Equal("", _history.LogFilter);
        Assert.Equal(target, _history.SelectedLogRow?.Hash);
    });

    [Fact]
    public void 追加読み込みは進めたかどうかを答える() => RunOnDispatcher(async () =>
    {
        // 「そのコミットまで読み進める」側はこの答えで輪を抜ける。進んだかを見ずに
        // HasMoreLog だけで回すと、進まない状態のまま回り続けて画面ごと固まる。
        await CommitAsync("Alice", "a.txt", "ひとつめ");
        await _history.ReloadAsync();

        Assert.False(_history.HasMoreLog);
        Assert.False(await _history.LoadMoreAsync(), "読むものが無いのに進んだと答えている");

        // 手元に無いコミットを指しても、読み進められないだけで戻ってくる（回り続けない）。
        await _history.SelectCommitAsync(new string('0', 40));
    });

    [Fact]
    public void 渡したコミットは_絞り込みを外して複数選択で選ぶ() => RunOnDispatcher(async () =>
    {
        var first = await CommitAsync("Alice", "a.txt", "Claude の一つ目");
        await CommitAsync("Bob", "b.txt", "人のコミット");
        var second = await CommitAsync("Alice", "c.txt", "Claude の二つ目");
        _history.LogFilter = "人の";
        await _history.ReloadAsync();
        IReadOnlyList<GitLogRow>? requested = null;
        _history.SelectRowsRequested += rows => requested = rows;

        var selected = await _history.SelectCommitsAsync([first, second]);

        // 渡した 2 件だけを新しい順で（人のコミットは入れない）。篩が残っていると選んだ行が見えない。
        Assert.Equal(2, selected);
        Assert.Equal(new[] { second, first }, requested!.Select(row => row.Hash).ToArray());
        Assert.Equal("", _history.LogFilter);
    });

    [Fact]
    public void 渡したコミットが一つなら_その行を選び_履歴に無いものは数えない() => RunOnDispatcher(async () =>
    {
        var only = await CommitAsync("Alice", "a.txt", "Claude のコミット");
        await CommitAsync("Bob", "b.txt", "人のコミット");
        var requested = 0;
        _history.SelectRowsRequested += _ => requested++;

        Assert.Equal(1, await _history.SelectCommitsAsync([only, new string('0', 40)]));
        Assert.Equal(only, _history.SelectedLogRow?.Hash);
        Assert.Equal(0, requested);
        Assert.Equal(0, await _history.SelectCommitsAsync([new string('1', 40)]));
    });

    // ===== 補助 =====

    /// <summary>
    /// ディスパッチャー付きの STA スレッドで非同期の本体を回す。<c>await</c> の続きが同じスレッドへ
    /// 戻るので、<c>ICollectionView</c> を持つ VM を実アプリと同じ条件で扱える。
    /// </summary>
    private void RunOnDispatcher(Func<Task> body)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(
                new DispatcherSynchronizationContext(dispatcher));
            var frame = new DispatcherFrame();
            dispatcher.BeginInvoke(new Action(async () =>
            {
                try
                {
                    _history = new GitHistoryViewModel(new GitSessionQuery(_git));
                    await body();
                }
                catch (Exception exception) { error = exception; }
                finally { frame.Continue = false; }
            }));
            Dispatcher.PushFrame(frame);
            dispatcher.InvokeShutdown();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null) throw error;
    }

    private string[] Subjects() =>
        _history.LogView.Cast<GitLogRow>().Where(row => row.IsCommit).Select(row => row.Subject!).ToArray();

    private async Task<string> CommitAsync(string author, string relativePath, string message)
    {
        await File.WriteAllTextAsync(Path.Combine(_root, relativePath), message);
        await MustRunAsync("add", "-A");
        await MustRunAsync("config", "user.name", author);
        await MustRunAsync("commit", "-m", message);
        return (await MustRunAsync("rev-parse", "HEAD")).Output.Trim();
    }

    private async Task<GitCommandResult> MustRunAsync(params string[] args)
    {
        var result = await _git.RunAsync(args);
        Assert.True(result.Success, $"git {string.Join(' ', args)}: {result.Message}");
        return result;
    }
}
