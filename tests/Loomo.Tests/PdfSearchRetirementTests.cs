using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Core.Abstractions;
using sk0ya.Loomo.Services.Search;
using Xunit;

namespace sk0ya.Loomo.Tests;

/// <summary>PDF の本文検索をやめた後の約束（§23.3.2）：名前では見つかる・中身には当たらない・
/// 昔のタブに残した一致は壊れない・残ったキャッシュは消える。</summary>
public sealed class PdfSearchRetirementTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "LoomoPdfRetire_" + Guid.NewGuid().ToString("N"));

    public PdfSearchRetirementTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { /* 一時フォルダーの掃除失敗は無視 */ }
    }

    [Fact]
    public async Task 詳細検索の種類PDFは名前で見つかり_内容の条件を付けると当たらない()
    {
        File.WriteAllText(Path.Combine(_root, "spec.pdf"), "%PDF-1.4 needle");
        File.WriteAllText(Path.Combine(_root, "spec.txt"), "needle");
        var workspace = new FakeWorkspaceService();
        workspace.OpenFolder(_root);
        var search = new WorkspaceSearchService(workspace);

        var byName = await search.SearchFilesAsync(
            new AdvancedSearchOptions(FileNameQuery: "spec", Kind: SearchFileKind.Pdf), CancellationToken.None);
        var byContent = await search.SearchFilesAsync(
            new AdvancedSearchOptions(ContentQuery: "needle"), CancellationToken.None);

        Assert.Equal("spec.pdf", Assert.Single(byName).RelativePath);
        Assert.Equal("spec.txt", Assert.Single(byContent).RelativePath);
    }

    [Fact]
    public void 昔のタブに残したPDFの一致はページの表記のまま戻り_保存し直しても残る()
    {
        var tab = SearchResultTab.FromSnapshot(new SearchTabSnapshot
        {
            Query = "needle",
            Hits =
            [
                new SearchTabHitSnapshot { Path = @"C:\w\a.pdf", Line = 3, Column = 1, Text = "needle", Location = "p.3 (OCR)" },
                new SearchTabHitSnapshot { Path = @"C:\w\a.pdf", Line = 4, Column = 1, Text = "needle" },
            ],
        });

        Assert.NotNull(tab);
        var group = Assert.IsType<SearchFileGroup>(Assert.Single(tab!.GetRoots(new FakeWorkspaceService(@"C:\w"), new SearchResultTreeMapper())));
        Assert.Equal(new[] { "p.3 (OCR)", "p.4" }, group.Matches.Select(m => m.LineLabel));
        Assert.All(group.Matches, m => Assert.True(m.IsPdfHit));
        Assert.Equal("p.3 (OCR)", tab.ToSnapshot(isActive: false).Hits![0].Location);
    }

    [Fact]
    public void 残ったキャッシュだけを消す()
    {
        foreach (var name in new[] { "document-text", "pdf-text", "other" })
        {
            Directory.CreateDirectory(Path.Combine(_root, name));
            File.WriteAllText(Path.Combine(_root, name, "a.txt"), "x");
        }

        RetiredSearchCaches.Delete(_root);
        RetiredSearchCaches.Delete(_root);   // もう無くても黙って済む

        Assert.Equal("other", Path.GetFileName(Assert.Single(Directory.GetDirectories(_root))));
    }
}
