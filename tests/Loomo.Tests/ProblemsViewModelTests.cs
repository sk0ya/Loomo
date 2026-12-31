using sk0ya.Loomo.App.ViewModels;
using Editor.Core.Lsp;
using Xunit;

namespace sk0ya.Loomo.Tests;

/// <summary>問題の集計（LSP の診断）のテスト。</summary>
public class ProblemsViewModelTests
{
    [Fact]
    public void Diagnostics_are_grouped_by_file_errors_first()
    {
        var vm = new ProblemsViewModel();
        vm.SeedBuildOutput(string.Join("\n",
            @"C:\src\B.cs(3,1): warning CS0219: 未使用 [C:\src\P.csproj]",
            @"C:\src\A.cs(9,1): error CS1002: ; が必要です [C:\src\P.csproj]",
            @"C:\src\A.cs(2,1): warning CS0168: 未使用 [C:\src\P.csproj]"));

        Assert.Equal(2, vm.Groups.Count);
        Assert.Equal("A.cs", vm.Groups[0].FileName);            // エラーを含むファイルが先
        Assert.Equal(2, vm.Groups[0].Items.Count);
        Assert.Equal(2, vm.Groups[0].Items[0].Line1);           // 配下は行順

        vm.ClearLspDiagnostics();
        Assert.Empty(vm.Groups);
    }

    [Fact]
    public void Lsp_diagnostics_are_merged_and_cleared_per_file()
    {
        var vm = new ProblemsViewModel();
        vm.SeedBuildOutput(@"C:\src\A.cs(2,3): warning CS0168: unused [C:\src\P.csproj]");
        var uri = new Uri(@"C:\src\B.cs").AbsoluteUri;

        vm.SetLspDiagnostics(uri,
        [
            new(new(new(4, 6), new(4, 8)), "型が見つかりません", DiagnosticSeverity.Error, "csharp"),
            new(new(new(0, 0), new(0, 1)), "ヒント", DiagnosticSeverity.Hint, "csharp"),
        ]);

        var lsp = vm.Groups.Single(g => g.FileName == "B.cs").Items
            .Single(item => item.Severity == ProblemSeverity.Error);
        Assert.Equal(5, lsp.Line1);
        Assert.Equal(7, lsp.Column1);

        vm.SetLspDiagnostics(uri, []);
        Assert.DoesNotContain(vm.Groups, g => g.FileName == "B.cs");
        Assert.Single(vm.Groups);
    }

    [Fact]
    public void Lsp_diagnostics_land_on_the_right_file_when_the_server_encodes_the_drive_colon()
    {
        // tsserver 系の "file:///c%3A/src/App.ts"。Uri.LocalPath 直読みだと "/c:/src/App.ts" →
        // GetFullPath で "C:\c:\src\App.ts" となり、問題パネルの行から飛べなくなる。
        var vm = new ProblemsViewModel();

        vm.SetLspDiagnostics("file:///c%3A/src/App.ts",
        [
            new(new(new(2, 0), new(2, 4)), "型が合いません", DiagnosticSeverity.Error, "ts"),
        ]);

        var group = Assert.Single(vm.Groups);
        Assert.Equal("App.ts", group.FileName);
        Assert.Equal(@"c:\src\App.ts", Assert.Single(group.Items).FilePath, ignoreCase: true);
    }

    [Fact]
    public void Next_and_previous_wrap_in_visible_order()
    {
        var vm = new ProblemsViewModel();
        vm.SeedBuildOutput(string.Join("\n",
            @"C:\src\A.cs(1,1): error CS1001: first [C:\src\P.csproj]",
            @"C:\src\A.cs(2,1): error CS1002: second [C:\src\P.csproj]"));
        var opened = new List<string>();
        vm.OpenRequested += item => opened.Add(item.Code);

        vm.NextCommand.Execute(null);
        vm.NextCommand.Execute(null);
        vm.NextCommand.Execute(null);
        vm.PreviousCommand.Execute(null);

        Assert.Equal(["CS1001", "CS1002", "CS1001", "CS1002"], opened);
    }

    /// <summary>コードを持たない LSP 診断は、Code に発生源名（"LSP" 等）が代入される。
    /// 重複排除の鍵を FilePath|行|列|Code だけにすると、同じ位置に出た別々の診断が
    /// 1 件に潰れて一覧から消える。メッセージまで見て区別すること。</summary>
    [Fact]
    public void Code_less_lsp_diagnostics_at_the_same_position_are_both_listed()
    {
        var vm = new ProblemsViewModel();
        var range = new LspRange(new LspPosition(3, 0), new LspPosition(3, 8));

        vm.SetLspDiagnostics("file:///C:/src/A.ts", [
            new LspDiagnostic(range, "未使用の変数です", DiagnosticSeverity.Warning),
            new LspDiagnostic(range, "この式は常に true です", DiagnosticSeverity.Warning),
        ]);

        var items = vm.Groups.SelectMany(g => g.Items).ToList();
        Assert.Equal(2, items.Count);
        Assert.Contains(items, i => i.Message == "未使用の変数です");
        Assert.Contains(items, i => i.Message == "この式は常に true です");
    }

    /// <summary>コードを持つ診断は従来どおり、同じ ID・同じ位置なら 1 件に畳む。</summary>
    [Fact]
    public void Same_code_at_the_same_position_is_still_deduplicated()
    {
        var vm = new ProblemsViewModel();
        var range = new LspRange(new LspPosition(3, 0), new LspPosition(3, 8));

        vm.SetLspDiagnostics("file:///C:/src/A.cs", [
            new LspDiagnostic(range, "; が必要です", DiagnosticSeverity.Error, "csharp", "CS1002"),
            new LspDiagnostic(range, "; expected", DiagnosticSeverity.Error, "csharp", "CS1002"),
        ]);

        Assert.Single(vm.Groups.SelectMany(g => g.Items));
    }
}
