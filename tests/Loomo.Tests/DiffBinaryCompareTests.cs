using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Services;

namespace sk0ya.Loomo.Tests;

/// <summary>§24.116 画像・PDF の変更を、前の版と後の版で左右に並べる（実物の git と実物の VM）。</summary>
public class DiffBinaryCompareTests : IDisposable
{
    private readonly string _repo = Path.Combine(Path.GetTempPath(), "loomo-diffbinary-" + Guid.NewGuid().ToString("N"));

    // 0x00・0x0D 0x0A・0xFF を含む——文字列として読むと壊れる並び
    private static readonly byte[] Before = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0xFF, 0x10, 0x0D, 0x0A];
    private static readonly byte[] After = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0xFE, 0x20, 0x0A, 0x0D, 0x00];

    public DiffBinaryCompareTests()
    {
        Directory.CreateDirectory(_repo);
        Git("init", "-q");
        Git("config", "core.autocrlf", "false");
        File.WriteAllBytes(Path.Combine(_repo, "logo.png"), Before);
        Git("add", "logo.png");
        Git("-c", "user.name=t", "-c", "user.email=t@t", "commit", "-q", "-m", "init");
    }

    public void Dispose()
    {
        try { Directory.Delete(_repo, recursive: true); } catch { /* 後始末の失敗は無視 */ }
    }

    [Theory]
    [InlineData("a.png", BinaryPreviewKind.Image)]
    [InlineData("b.JPEG", BinaryPreviewKind.Image)]
    [InlineData("doc.pdf", BinaryPreviewKind.Pdf)]
    [InlineData("a.zip", BinaryPreviewKind.None)]
    [InlineData("icon.svg", BinaryPreviewKind.None)]   // SVG はテキストとして差分が読める
    public void 並べる種類はファイルの拡張子で決まる(string path, BinaryPreviewKind expected)
        => Assert.Equal(expected, BinaryComparePage.KindOf(path));

    [Fact]
    public async Task ある版のファイルをバイトのまま取り出し_上限を超えたら取り出さない()
    {
        var git = new GitService(new FakeWorkspaceService(_repo));
        var output = Path.Combine(_repo, "..", Guid.NewGuid().ToString("N") + ".png");
        try
        {
            var result = await git.WriteFileAtRevisionAsync("HEAD", "logo.png", output, 1024);
            Assert.True(result.Success, result.Error);
            Assert.Equal(Before, await File.ReadAllBytesAsync(output));

            var tooLarge = await git.WriteFileAtRevisionAsync("HEAD", "logo.png", output, 4);
            Assert.False(tooLarge.Success);
            Assert.Equal(GitService.ObjectTooLargeMessage, tooLarge.Error);
            Assert.False(File.Exists(output));

            Assert.False((await git.WriteFileAtRevisionAsync("HEAD", "missing.png", output, 1024)).Success);
        }
        finally { File.Delete(output); }
    }

    [Fact]
    public void 変更した画像を選ぶと前と後を並べたページになり_テキストの表示形式は出さない() => RunSta(() =>
    {
        File.WriteAllBytes(Path.Combine(_repo, "logo.png"), After);
        var vm = Show(new GitChangeEntry("logo.png", null, ' ', 'M', IsUntracked: false, IsConflicted: false));

        Assert.True(vm.IsMarkdownRenderActive);
        Assert.False(vm.CanRenderMarkdown);       // 「テキスト／描画」の切り替えは出さない
        Assert.False(vm.CanChooseTextLayout);     // 「左右／統合」も出さない
        var html = vm.MarkdownRenderHtml!;
        Assert.Contains("前：HEAD", html);
        Assert.Contains("後：作業ツリー", html);
        Assert.Equal(2, CountOf(html, "<img "));

        // 対応づけたフォルダーの下に、前と後の版がバイトのまま写っている
        var files = Directory.EnumerateFiles(vm.MarkdownRenderMapFolder, "logo.png", SearchOption.AllDirectories).ToList();
        Assert.Contains(files, f => ReadShared(f).SequenceEqual(Before) && f.Contains($"{Path.DirectorySeparatorChar}l{Path.DirectorySeparatorChar}"));
        Assert.Contains(files, f => ReadShared(f).SequenceEqual(After) && f.Contains($"{Path.DirectorySeparatorChar}r{Path.DirectorySeparatorChar}"));
    });

    [Fact]
    public void 追加したPDFは後の版だけを全幅で出す() => RunSta(() =>
    {
        File.WriteAllBytes(Path.Combine(_repo, "spec.pdf"), "%PDF-1.4\n"u8.ToArray());
        var vm = Show(new GitChangeEntry("spec.pdf", null, '?', '?', IsUntracked: true, IsConflicted: false));

        var html = vm.MarkdownRenderHtml!;
        Assert.Contains("追加されたファイル（前の版はありません）", html);
        Assert.Contains("後：作業ツリー", html);
        Assert.DoesNotContain("前：HEAD", html);              // 空の半分を並べない（§24.117）
        Assert.Equal(1, CountOf(html, "<section "));
        Assert.Equal(1, CountOf(html, "<iframe "));
    });

    [Fact]
    public void 削除した画像は前の版だけを全幅で出す() => RunSta(() =>
    {
        File.Delete(Path.Combine(_repo, "logo.png"));
        var vm = Show(new GitChangeEntry("logo.png", null, ' ', 'D', IsUntracked: false, IsConflicted: false));

        var html = vm.MarkdownRenderHtml!;
        Assert.Contains("削除されたファイル（後の版はありません）", html);
        Assert.Contains("前：HEAD", html);
        Assert.Equal(1, CountOf(html, "<section "));
        Assert.Equal(1, CountOf(html, "<img "));
    });

    [Fact]
    public void コミットの差分では前が親の版で後がそのコミットの版() => RunSta(() =>
    {
        File.WriteAllBytes(Path.Combine(_repo, "logo.png"), After);
        Git("-c", "user.name=t", "-c", "user.email=t@t", "commit", "-q", "-am", "change logo");
        var hash = Git("rev-parse", "HEAD").Trim();
        var workspace = new FakeWorkspaceService(_repo);
        var git = new GitService(workspace);
        var vm = new DiffSessionViewModel(git, new FakeEditorService(), workspace, new DiffFileGateway(),
            new DiffSessionQuery(git), new DiffSessionCommandHandler(git), new LoomoSettings(),
            new GitCompareBaseViewModel(git));

        var show = vm.ShowCommitFileAsync(hash, "コミット", Path.Combine(_repo, "logo.png"), 1);
        PumpUntil(() => show.IsCompleted && vm.MarkdownRenderHtml is not null);

        var html = vm.MarkdownRenderHtml!;
        Assert.Contains($"前：{hash[..7]} の親", html);
        Assert.Contains($"後：{hash[..7]}", html);
        var files = Directory.EnumerateFiles(vm.MarkdownRenderMapFolder, "logo.png", SearchOption.AllDirectories).ToList();
        Assert.Contains(files, f => ReadShared(f).SequenceEqual(Before));
        Assert.Contains(files, f => ReadShared(f).SequenceEqual(After));
    });

    [Fact]
    public void 大きすぎる側は並べたまま理由を出す()
    {
        // 「無い」と「出せない」は別：出せないだけなら版はあるので、左右に並べてその側に理由を書く。
        var html = BinaryComparePage.Build(BinaryPreviewKind.Pdf,
            new BinaryCompareSide("前：HEAD", null, "大きすぎるので並べません"),
            new BinaryCompareSide("後：作業ツリー", "https://preview.loomo/1/r/a.pdf"),
            new BinaryComparePalette("#000000", "#ffffff", "#888888", "#333333", 13));

        Assert.Equal(2, CountOf(html, "<section "));
        Assert.Contains("大きすぎるので並べません", html);
    }

    [Fact]
    public void ページは見出しの名前をエスケープし_片側が無いときは理由を出す()
    {
        var html = BinaryComparePage.Build(BinaryPreviewKind.Image,
            new BinaryCompareSide("前：<main>", null, "この版にはありません"),
            new BinaryCompareSide("後：作業ツリー", "https://preview.loomo/1/r/a%20b.png", Bytes: 2048),
            new BinaryComparePalette("#000000", "#ffffff", "#888888", "#333333", 13));

        Assert.Contains("前：&lt;main&gt;", html);
        Assert.Contains("この版にはありません", html);
        Assert.Contains("2 KB", html);
        Assert.Contains("https://preview.loomo/1/r/a%20b.png", html);
    }

    [Fact]
    public void テキストの左右並びは追加なら右だけ_削除なら左だけ_変更なら左右() => RunSta(() =>
    {
        // §24.117：片側にしか中身が無いなら、無い側のエディタは畳む（ビューは SideShown を読んで列を 0 にする）。
        File.WriteAllText(Path.Combine(_repo, "kept.txt"), "a\nb\n");
        File.WriteAllText(Path.Combine(_repo, "gone.txt"), "x\ny\n");
        Git("add", "kept.txt", "gone.txt");
        Git("-c", "user.name=t", "-c", "user.email=t@t", "commit", "-q", "-m", "text");
        File.WriteAllText(Path.Combine(_repo, "new.txt"), "1\n2\n");
        File.Delete(Path.Combine(_repo, "gone.txt"));
        File.WriteAllText(Path.Combine(_repo, "kept.txt"), "a\nB\n");

        Assert.Equal(DiffShownSides.RightOnly,
            ShowText(new GitChangeEntry("new.txt", null, '?', '?', IsUntracked: true, IsConflicted: false)).SideShown);
        Assert.Equal(DiffShownSides.LeftOnly,
            ShowText(new GitChangeEntry("gone.txt", null, ' ', 'D', IsUntracked: false, IsConflicted: false)).SideShown);
        Assert.Equal(DiffShownSides.Both,
            ShowText(new GitChangeEntry("kept.txt", null, ' ', 'M', IsUntracked: false, IsConflicted: false)).SideShown);
    });

    private DiffSessionViewModel ShowText(GitChangeEntry entry)
    {
        var workspace = new FakeWorkspaceService(_repo);
        var git = new GitService(workspace);
        var vm = new DiffSessionViewModel(git, new FakeEditorService(), workspace, new DiffFileGateway(),
            new DiffSessionQuery(git), new DiffSessionCommandHandler(git), new LoomoSettings(),
            new GitCompareBaseViewModel(git));
        Assert.True(vm.IsSideBySide);
        var show = vm.ShowWorkingTreeFileAsync(entry);
        PumpUntil(() => show.IsCompleted && vm.SideRows.Count > 0);
        return vm;
    }

    private DiffSessionViewModel Show(GitChangeEntry entry)
    {
        var workspace = new FakeWorkspaceService(_repo);
        var git = new GitService(workspace);
        var vm = new DiffSessionViewModel(git, new FakeEditorService(), workspace, new DiffFileGateway(),
            new DiffSessionQuery(git), new DiffSessionCommandHandler(git), new LoomoSettings(),
            new GitCompareBaseViewModel(git));
        var show = vm.ShowWorkingTreeFileAsync(entry);
        PumpUntil(() => show.IsCompleted && vm.MarkdownRenderHtml is not null);
        return vm;
    }

    /// <summary>一時フォルダーへ写した版を読む。書いた直後のファイルはウイルス対策などが開いていることがあるので、
    /// 共有を許して開き、開けなければ少し待って読み直す（テストが時々「使用中」で落ちていた）。</summary>
    private static byte[] ReadShared(string path)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var buffer = new MemoryStream();
                stream.CopyTo(buffer);
                return buffer.ToArray();
            }
            catch (IOException) when (attempt < 20)
            {
                Thread.Sleep(50);
            }
        }
    }

    private static int CountOf(string text, string part)
        => (text.Length - text.Replace(part, "").Length) / part.Length;

    private string Git(params string[] args)
    {
        var psi = new ProcessStartInfo("git") { WorkingDirectory = _repo, RedirectStandardOutput = true, UseShellExecute = false };
        foreach (var arg in args) psi.ArgumentList.Add(arg);
        using var process = Process.Start(psi)!;
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return output;
    }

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
