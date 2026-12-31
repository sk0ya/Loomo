using sk0ya.Loomo.App.Services;

namespace sk0ya.Loomo.Tests;

/// <summary>Explorer のメニューは同じフォルダーの項目しかまとめて扱えない。</summary>
public sealed class ShellContextMenuTests
{
    [Fact]
    public void 同じフォルダーの複数選択はまとめて渡す()
    {
        var targets = ShellContextMenu.SameParentTargets([@"C:\work\a.txt", @"C:\work\b.txt", @"C:\WORK\a.txt"]);

        Assert.Equal([@"C:\work\a.txt", @"C:\work\b.txt"], targets);
    }

    [Fact]
    public void 親が揃わなければ右クリックした先頭だけにする()
    {
        var targets = ShellContextMenu.SameParentTargets([@"C:\work\a.txt", @"C:\work\sub\b.txt"]);

        Assert.Equal([@"C:\work\a.txt"], targets);
    }

    [Fact]
    public void 末尾区切りのフォルダーも親で比べる()
    {
        var targets = ShellContextMenu.SameParentTargets([@"C:\work\src\", @"C:\work\a.txt"]);

        Assert.Equal(2, targets.Count);
    }
}
