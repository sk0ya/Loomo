using System;
using System.Collections.Generic;
using System.Linq;
using sk0ya.Loomo.App.Input;
using sk0ya.Loomo.App.Services;
using Xunit;

namespace sk0ya.Loomo.Tests;

/// <summary>パレットを英語でも引ける（format → ドキュメントを整形）ことと、キーでしか引けなかった操作をカタログから足すことの検証。</summary>
public class PaletteCatalogCommandsTests
{
    [Theory]
    [InlineData("editor.csharp.format", "editor format")]
    [InlineData("pane.layout.rotateClockwise", "pane layout rotate clockwise")]
    [InlineData("tab.goto1", "tab goto 1")]
    [InlineData(null, "")]
    public void Keywords_split_the_id_into_words(string? id, string expected)
        => Assert.Equal(expected, PaletteKeywords.FromId(id));

    [Theory]
    [InlineData("format", LspEditorCommandCatalog.Format)]
    [InlineData("rename", LspEditorCommandCatalog.Rename)]
    [InlineData("references", LspEditorCommandCatalog.FindReferences)]
    public void English_word_finds_the_japanese_titled_command(string query, string expectedId)
    {
        var commands = LspEditorCommandCatalog.All.Select(c => new PaletteCommand("エディタ", c.Title, () => { }, null, c.Id)).ToList();
        var result = PaletteFilter.Filter(commands, query);
        Assert.Equal(expectedId, result.First().Id);
    }

    [Fact]
    public void Keywords_are_not_used_for_subsequence_matching()
    {
        // 「git」が goToImplementation の g…i…t に飛び石で当たって全行が濁らない。
        var commands = new[] { new PaletteCommand("エディタ", "実装へ移動", () => { }, null, LspEditorCommandCatalog.GoToImplementation) };
        Assert.Empty(PaletteFilter.Filter(commands, "git"));
    }

    [Fact]
    public void Missing_adds_catalog_commands_not_listed_by_hand()
    {
        var listed = new[] { new PaletteCommand("エディタ", "現在のファイルを保存", () => { }, null, "editor.save") };
        var added = PaletteCatalogCommands.Missing(CommandCatalog.All, listed, _ => () => { }, _ => true, _ => null).ToList();
        var ids = added.Select(c => c.Id).ToHashSet();

        Assert.Contains("pane.zoom", ids);
        Assert.Contains("pane.split.vertical", ids);
        Assert.Contains("problems.next", ids);
        Assert.DoesNotContain("editor.save", ids);          // 手書きの行が勝つ
        Assert.DoesNotContain("palette.open", ids);         // パレットの中で使うキー
        Assert.DoesNotContain("tab.switchRecent", ids);     // 押したまま巡るキー
        Assert.DoesNotContain("pane.resize.left", ids);     // 連打で伸縮するモード
        Assert.Equal(added.Count, ids.Count);
    }

    [Fact]
    public void Missing_skips_unavailable_and_unwired_commands()
    {
        var added = PaletteCatalogCommands.Missing(CommandCatalog.All, Array.Empty<PaletteCommand>(),
            id => id == "browser.reload" ? null : () => { },
            id => !id.StartsWith("problems.", StringComparison.Ordinal),
            _ => null).Select(c => c.Id).ToList();

        Assert.DoesNotContain("browser.reload", added);
        Assert.DoesNotContain("problems.next", added);
        Assert.Contains("browser.back", added);
    }
}
