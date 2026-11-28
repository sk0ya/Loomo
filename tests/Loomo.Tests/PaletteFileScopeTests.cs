using System;
using sk0ya.Loomo.App.Services;
using Xunit;

namespace sk0ya.Loomo.Tests;

/// <summary>パレットのファイル検索の <c>./</c>・<c>../</c>（見ているファイルのフォルダーを起点にする）の読み方。</summary>
public class PaletteFileScopeTests
{
    private const string Folder = @"C:\w\app";
    private const string Active = @"C:\w\app\src\Shell\Main.cs";

    private static string? FolderFor(string path)
        => path.StartsWith(Folder + @"\", StringComparison.OrdinalIgnoreCase) ? Folder : null;

    [Theory]
    [InlineData("main")]
    [InlineData(".gitignore")]
    [InlineData("")]
    public void 印で始まらなければいつもの検索(string query)
        => Assert.Null(PaletteFileScope.Resolve(query, Active, FolderFor));

    [Theory]
    [InlineData("./view", @"C:\w\app\src\Shell", "view")]
    [InlineData(@".\view", @"C:\w\app\src\Shell", "view")]
    [InlineData("./", @"C:\w\app\src\Shell", "")]
    [InlineData("../view", @"C:\w\app\src", "view")]
    [InlineData("../../", Folder, "")]
    [InlineData("./../view", @"C:\w\app\src", "view")]
    public void 見ているファイルのフォルダーから上がって探す(string query, string root, string rest)
    {
        var scope = PaletteFileScope.Resolve(query, Active, FolderFor);

        Assert.NotNull(scope);
        Assert.Equal(root, scope!.Root);
        Assert.Equal(rest, scope.Query);
        Assert.Null(scope.Note);
    }

    [Fact]
    public void ワークスペースのフォルダーより上へは上がらない()
        => Assert.Equal(Folder, PaletteFileScope.Resolve("../../../../x", Active, FolderFor)!.Root);

    [Fact]
    public void 見ているファイルが無ければ全体を探し理由を添える()
    {
        var scope = PaletteFileScope.Resolve("./view", null, FolderFor);

        Assert.Null(scope!.Root);
        Assert.Equal("view", scope.Query);
        Assert.Contains("見ているファイルが無い", scope.Note);
    }

    [Fact]
    public void ワークスペースの外のファイルなら全体を探し理由を添える()
        => Assert.Contains("ワークスペースの外", PaletteFileScope.Resolve("./view", @"D:\other\a.cs", FolderFor)!.Note);

    [Theory]
    [InlineData("/", 3, null, null, "3 件 ― ./ と打つと、見ているファイルのフォルダーから探せます")]
    [InlineData("/", 0, null, null, "一致なし")]
    [InlineData("/main", 3, null, null, "3 件")]
    [InlineData("/./main", 2, @"C:\w\app\src\Shell", "app/src/Shell", "2 件（app/src/Shell の下）")]
    public void 状態の行に起点と使い方を添える(string input, int count, string? root, string? label, string expected)
    {
        var scope = root is null ? null : new PaletteFileScope(root, "main", null);

        Assert.Equal(expected, PaletteSearchCoordinator.FileStatusFor(PaletteQuery.Parse(input), count, scope, label));
    }

    [Fact]
    public void 起点を決められなかった理由を状態の行に出す()
        => Assert.Equal("一致なし ― 見ているファイルが無いので、ワークスペース全体から探しています",
            PaletteSearchCoordinator.FileStatusFor(PaletteQuery.Parse("/./x"), 0,
                new PaletteFileScope(null, "x", "見ているファイルが無いので、ワークスペース全体から探しています"), null));
}
