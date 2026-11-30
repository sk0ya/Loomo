using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace sk0ya.Loomo.Tests;

/// <summary>
/// ShellWindow（部屋）の code-behind の線引き（AGENTS.md「Architecture」）。部屋の機能は Loomo.App.Logic の自分のクラスで、
/// 部屋には窓口（<c>Services/Room/IRoom*</c>）からだけ触れる。ShellWindow そのものは渡さない。
/// </summary>
public sealed class ShellWindowBoundaryTests
{
    // ShellWindow を抱える入れ子の型（部屋の内部を直に触る取り次ぎ）。窓口を ShellWindow に明示的に実装する形にする。
    private static readonly Regex NestedHoldingShell = new(
        @"(?m)^ {4}(?:private |internal |public )?(?:sealed |static )*(?:class|record|struct) (?<name>\w+)[^\n{]*\bShellWindow\b",
        RegexOptions.Compiled);

    // 窓口の明示的な実装（例：「void IRoomPanes.Focus(」「EditorTab? IRoomEditors.ActiveTab =>」）。
    private static readonly Regex RoomPortMember = new(@"\bIRoom\w+\.\w+\s*(?:\(|=>|\{)", RegexOptions.Compiled);

    [Fact]
    public void ShellWindowのpartialにShellWindowを抱える入れ子の型は無い()
    {
        var strays = ShellPartials()
            .SelectMany(path => NestedHoldingShell.Matches(File.ReadAllText(path))
                .Select(match => $"{Path.GetFileName(path)}: {match.Groups["name"].Value}"))
            .ToList();
        Assert.True(strays.Count == 0,
            "ShellWindow を抱える取り次ぎの型がある（窓口を ShellWindow に実装するか、Logic の機能クラスへ移す）:\n" + string.Join("\n", strays));
    }

    [Fact]
    public void 部屋の窓口はShellWindowRoomcsだけで実装する()
    {
        var strays = ShellPartials()
            .Where(path => Path.GetFileName(path) != "ShellWindow.Room.cs")
            .Where(path => RoomPortMember.IsMatch(StripComments(File.ReadAllText(path))))
            .Select(Path.GetFileName)
            .ToList();
        Assert.True(strays.Count == 0,
            "部屋の窓口（IRoom*）の実装が ShellWindow.Room.cs の外にある:\n" + string.Join("\n", strays));
    }

    [Fact]
    public void 部屋の窓口はShellWindowが全部を実装している()
    {
        var logic = Path.Combine(RepoRoot(), "src", "Loomo.App.Logic", "Services", "Room");
        var ports = Directory.EnumerateFiles(logic, "IRoom*.cs").Select(Path.GetFileNameWithoutExtension).ToList();
        Assert.NotEmpty(ports);
        var room = File.ReadAllText(Path.Combine(ShellFolder(), "ShellWindow.Room.cs"));
        var declaration = room[..room.IndexOf('{')];
        var missing = ports.Where(port => !Regex.IsMatch(declaration, $@"\b{port}\b")).ToList();
        Assert.True(missing.Count == 0, "ShellWindow が実装していない窓口:\n" + string.Join("\n", missing));
    }

    private static string StripComments(string source)
        => Regex.Replace(source, @"(?m)^\s*///.*$|//.*$", "");

    private static IEnumerable<string> ShellPartials()
        => Directory.EnumerateFiles(ShellFolder(), "ShellWindow*.cs", SearchOption.AllDirectories);

    private static string ShellFolder() => Path.Combine(RepoRoot(), "src", "Loomo.App", "Views", "Shell");

    private static string RepoRoot([CallerFilePath] string sourceFile = "")
    {
        var root = new DirectoryInfo(Path.GetDirectoryName(sourceFile)!);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "sk0ya.Loomo.sln")))
            root = root.Parent;
        Assert.NotNull(root);
        return root!.FullName;
    }
}
