using System.IO;
using sk0ya.Loomo.App.Services;
using Xunit;

namespace sk0ya.Loomo.Tests;

/// <summary>TABS の「新しいファイル…」で作る場所。</summary>
public sealed class NewEditorFileTargetTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "loomo-newfile-" + Guid.NewGuid().ToString("N"));
    private readonly string _second;
    private readonly string _outside;

    public NewEditorFileTargetTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "a", "src"));
        _second = Path.Combine(_root, "b");
        Directory.CreateDirectory(_second);
        _outside = Path.Combine(_root, "outside");
        Directory.CreateDirectory(_outside);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private string Primary => Path.Combine(_root, "a");
    private string[] Folders => [Primary, _second];

    [Fact]
    public void ワークスペースの中のファイルならその隣()
    {
        var near = Path.Combine(Primary, "src", "Program.cs");
        Assert.Equal(Path.Combine(Primary, "src"), NewEditorFileTarget.DirectoryFor(Folders, Primary, near));
    }

    [Fact]
    public void 主でないフォルダーの中のファイルもその隣()
    {
        var near = Path.Combine(_second, "x.md");
        Assert.Equal(_second, NewEditorFileTarget.DirectoryFor(Folders, Primary, near));
    }

    [Fact]
    public void 部屋の外のファイルや無題のタブなら主フォルダー()
    {
        Assert.Equal(Primary, NewEditorFileTarget.DirectoryFor(Folders, Primary, Path.Combine(_outside, "settings.json")));
        Assert.Equal(Primary, NewEditorFileTarget.DirectoryFor(Folders, Primary, null));
    }

    [Fact]
    public void 隣のフォルダーが消えていれば主フォルダー()
    {
        var near = Path.Combine(Primary, "gone", "a.txt");
        Assert.Equal(Primary, NewEditorFileTarget.DirectoryFor(Folders, Primary, near));
    }

    [Fact]
    public void フォルダーを開いていなければ作る場所が無い()
        => Assert.Null(NewEditorFileTarget.DirectoryFor([], null, null));
}
