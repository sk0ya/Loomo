using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace sk0ya.Loomo.Tests;

/// <summary>
/// Loomo.Room に置くのは XAML・その code-behind（x:Class の partial）・起動と DI の組み立てだけ。
/// それ以外（サービス・ViewModel・XAML の無いコントロール）は XAML の無い側（Loomo.App.Logic・領域ごとのプロジェクト・Loomo.App.Parts。
/// 分け方は eng/AppLayer.props）に置く。
/// WPF は XAML が自プロジェクトの型を参照していると仮アセンブリで二度コンパイルするので、Room に足した分だけ
/// 再ビルドが遅くなる。ロジックがビューの型に触れたくなったら、Logic 側に契約（インターフェース・生成関数）を置き、
/// ビューに実装させて Room から渡す（ICodeOutlineView・IDetachedPaneWindow・Dialogs などと同じ形）。
/// </summary>
public sealed class AppProjectBoundaryTests
{
    private static readonly Regex XClass = new("x:Class=\"(?<name>[\\w.]+)\"", RegexOptions.Compiled);

    // ファイル直下（字下げ無し）の型宣言。入れ子の型は外側の型に属するので数えない。
    private static readonly Regex TopLevelType = new(
        @"(?m)^(?:\[[^\]]*\]\s*)*(?:(?:public|internal|sealed|static|abstract|partial|readonly|file|unsafe)\s+)*" +
        @"(?:class|struct|interface|enum|record(?:\s+struct|\s+class)?|delegate\s+[\w<>\[\],.? ]+?)\s+(?<name>\w+)",
        RegexOptions.Compiled);

    [Theory]
    [InlineData("Loomo.App", false)]
    [InlineData("Loomo.Room", true)]
    public void Appに置くcsはXAMLのクラスのpartialと起動の組み立てだけ(string project, bool hasViews)
    {
        var app = Path.Combine(RepoRoot(), "src", project);
        var xamlClasses = Directory.EnumerateFiles(app, "*.xaml", SearchOption.AllDirectories)
            .Where(path => !IsBuildOutput(app, path))
            .Select(path => XClass.Match(File.ReadAllText(path)))
            .Where(match => match.Success)
            .Select(match => match.Groups["name"].Value.Split('.')[^1])
            .ToHashSet(StringComparer.Ordinal);
        Assert.Equal(hasViews, xamlClasses.Count > 0);

        var strays = new List<string>();
        foreach (var path in Directory.EnumerateFiles(app, "*.cs", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(app, path);
            if (IsBuildOutput(app, path) || IsCompositionRoot(relative))
                continue;
            foreach (Match match in TopLevelType.Matches(File.ReadAllText(path)))
            {
                var name = match.Groups["name"].Value;
                if (!xamlClasses.Contains(name))
                    strays.Add($"{relative}: {name}");
            }
        }

        Assert.True(strays.Count == 0,
            $"XAML のクラスではない型が {project} にある（Loomo.App.Logic か領域のプロジェクトへ移す）:\n" + string.Join("\n", strays));
    }

    /// <summary>起動と DI の組み立て（ビューを知っていてよい唯一の場所）と、アセンブリの設定。</summary>
    private static bool IsCompositionRoot(string relative)
        => relative is "Program.cs" or "AssemblyInfo.cs" or "GlobalUsings.cs"
           || relative.StartsWith("DependencyInjection" + Path.DirectorySeparatorChar, StringComparison.Ordinal);

    private static bool IsBuildOutput(string app, string path)
    {
        var first = Path.GetRelativePath(app, path).Split(Path.DirectorySeparatorChar)[0];
        return first is "bin" or "obj";
    }

    private static string RepoRoot([CallerFilePath] string sourceFile = "")
    {
        // AppContext.BaseDirectory はテストを一時出力先へ分離して実行するとリポジトリ外に
        // なるため、コンパイル時のこのテストファイルの場所を正本にする。
        var root = new DirectoryInfo(Path.GetDirectoryName(sourceFile)!);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "sk0ya.Loomo.sln")))
            root = root.Parent;
        Assert.NotNull(root);
        return root!.FullName;
    }
}
