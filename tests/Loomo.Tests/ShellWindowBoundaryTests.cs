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
        // 窓口は使う側の一番下の層に置く（多くは Loomo.App.Parts、差分の窓口は Loomo.App.Inspect、部屋の中心だけが使うものは Logic）。
        var ports = Directory.EnumerateDirectories(Path.Combine(RepoRoot(), "src"), "Loomo.App.*")
            .Select(project => Path.Combine(project, "Services", "Room"))
            .Where(Directory.Exists)
            .SelectMany(room => Directory.EnumerateFiles(room, "IRoom*.cs"))
            .Select(Path.GetFileNameWithoutExtension).ToList();
        Assert.NotEmpty(ports);
        var room = File.ReadAllText(Path.Combine(ShellFolder(), "ShellWindow.Room.cs"));
        var declaration = room[..room.IndexOf('{')];
        var missing = ports.Where(port => !Regex.IsMatch(declaration, $@"\b{port}\b")).ToList();
        Assert.True(missing.Count == 0, "ShellWindow が実装していない窓口:\n" + string.Join("\n", missing));
    }

    // 機能を初めて要るときに作るプロパティ：「private T Name => _field ??= new T(…);」と「=> _field ??= CreateX();」。
    private static readonly Regex LazyFeature = new(
        @"private \w+ (?<name>\w+) => _\w+ \?\?= (?:new \w+\((?<args>.*?)\);|(?<create>Create\w+)\(\);)", RegexOptions.Compiled | RegexOptions.Singleline);
    private static readonly Regex CreateMethod = new(
        @"private \w+ (?<name>Create\w+)\(\) \{(?<body>.*?)\n    \}", RegexOptions.Compiled | RegexOptions.Singleline);
    // 後で呼ばれるもの（ラムダの中）は作るときには評価されないので、輪にならない。
    private static readonly Regex Deferred = new(@"(?:\([\w, ]*\)|\b\w+)\s*=>\s*[^,;]*", RegexOptions.Compiled);

    [Fact]
    public void 機能を作るプロパティどうしが互いを作り合わない()
    {
        var sources = ShellPartials().Select(File.ReadAllText).ToList();
        var creates = sources.SelectMany(s => CreateMethod.Matches(s)).ToDictionary(m => m.Groups["name"].Value, m => m.Groups["body"].Value);
        var features = new Dictionary<string, string>();
        foreach (Match match in sources.SelectMany(s => LazyFeature.Matches(s)))
        {
            var args = match.Groups["create"].Success && creates.TryGetValue(match.Groups["create"].Value, out var body)
                ? body : match.Groups["args"].Value;
            features[match.Groups["name"].Value] = Deferred.Replace(args, "");
        }
        Assert.NotEmpty(features);
        var uses = features.ToDictionary(pair => pair.Key, pair => features.Keys
            .Where(other => other != pair.Key && Regex.IsMatch(pair.Value, $@"(?<![\w.]){other}\b")).ToList());

        var cycles = new List<string>();
        foreach (var start in uses.Keys)
        {
            var stack = new Stack<List<string>>();
            stack.Push([start]);
            while (stack.Count > 0 && cycles.Count < 5)
            {
                var path = stack.Pop();
                foreach (var next in uses[path[^1]])
                {
                    if (next == start)
                        cycles.Add(string.Join(" → ", path.Append(next)));
                    else if (!path.Contains(next))
                        stack.Push([.. path, next]);
                }
            }
        }
        Assert.True(cycles.Count == 0,
            "機能を作るときに互いを作り合っている（起動時にスタックが溢れる。片方をラムダで渡して後で引く）:\n" + string.Join("\n", cycles.Distinct()));
    }

    private static string StripComments(string source)
        => Regex.Replace(source, @"(?m)^\s*///.*$|//.*$", "");

    private static IEnumerable<string> ShellPartials()
        => Directory.EnumerateFiles(ShellFolder(), "ShellWindow*.cs", SearchOption.AllDirectories);

    private static string ShellFolder() => Path.Combine(RepoRoot(), "src", "Loomo.Room", "Views", "Shell");

    private static string RepoRoot([CallerFilePath] string sourceFile = "")
    {
        var root = new DirectoryInfo(Path.GetDirectoryName(sourceFile)!);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "sk0ya.Loomo.sln")))
            root = root.Parent;
        Assert.NotNull(root);
        return root!.FullName;
    }
}
