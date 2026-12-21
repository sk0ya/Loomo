using System.IO;
using Editor.Controls;
using sk0ya.Loomo.App.Input;
using sk0ya.Loomo.App.Services;

namespace sk0ya.Loomo.Tests;

/// <summary>エディタの操作（<see cref="EditorCommandCatalog"/>）：行の範囲・インデントの変換と、それが頼るエディタの <c>:</c> コマンド。</summary>
public sealed class EditorCommandsTests
{
    [Theory]
    [InlineData("b\na\nc\n", null, "1,3")]          // 末尾の改行の空行は入れない
    [InlineData("b\na\nc", null, "1,3")]
    [InlineData("", null, null)]
    public void LineRange_whole_file(string text, string? _, string? expected)
        => Assert.Equal(expected, EditorTextCommands.LineRange(text, null));

    [Fact]
    public void LineRange_selection_drops_the_line_where_a_line_wise_selection_ends()
    {
        Assert.Equal("2,3", EditorTextCommands.LineRange("a\nb\nc\nd\n", (1, 2, 1)));
        Assert.Equal("2,3", EditorTextCommands.LineRange("a\nb\nc\nd\n", (1, 3, 0)));
        Assert.Equal("4,4", EditorTextCommands.LineRange("a\nb\nc\nd\n", (3, 4, 0)));
    }

    [Fact]
    public void IndentEdits_touch_only_leading_whitespace()
    {
        var text = "\tx  =  1;\n\t\ty\n    z\nplain\n   \n";
        var toSpaces = EditorTextCommands.IndentEdits(text, toSpaces: true, tabWidth: 4);
        Assert.Equal(new[] { (0, 1, "    "), (1, 2, "        ") }, toSpaces);

        var toTabs = EditorTextCommands.IndentEdits("      a  b\n    c\n\td\n", toSpaces: false, tabWidth: 4);
        Assert.Equal(new[] { (0, 6, "\t  "), (1, 4, "\t") }, toTabs);
    }

    [Fact]
    public void Catalog_ids_are_unique_and_reach_the_keyboard_catalog()
    {
        Assert.Equal(EditorCommandCatalog.All.Count, EditorCommandCatalog.All.Select(c => c.Id).Distinct().Count());
        Assert.All(EditorCommandCatalog.All, c => Assert.NotNull(CommandCatalog.Find(c.Id)));
        Assert.All(EditorCommandCatalog.All, c => Assert.NotEqual("その他", CommandCatalog.Find(c.Id)!.Area.Name));
    }

    [Theory]
    [InlineData(EditorCommandCatalog.SortLines, false, false)]
    [InlineData(EditorCommandCatalog.SortLines, true, true)]
    [InlineData(EditorCommandCatalog.ToggleWordWrap, false, true)]
    public void Gate_lets_text_commands_through_only_from_the_editor(string id, bool editorFocused, bool expected)
        => Assert.Equal(expected, KeyboardCommandGate.CanExecute(id, new KeyboardGateState(false, editorFocused, false, null, null)));
}

/// <summary>パレットのエディタの操作が頼る <c>:</c> コマンドが、Vim を切っていても入れていても同じに効くこと。</summary>
[Collection(WpfViewTests.Name)]
public sealed class EditorCommandsExContractTests
{
    private readonly WpfViewHost _host;
    public EditorCommandsExContractTests(WpfViewHost host) => _host = host;

    private static VimEditorControl Open(string text, bool vim)
    {
        var dir = Path.Combine(Path.GetTempPath(), $"loomo-editorcmd-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "a.txt");
        File.WriteAllText(path, text);
        var control = new VimEditorControl(new VimEditorControlOptions { WatchFileOnDisk = false }) { VimEnabled = vim };
        control.LoadFile(path);
        return control;
    }

    private static string Run(string text, string command, bool vim)
    {
        var control = Open(text, vim);
        control.ExecuteCommand(EditorTextCommands.LineRange(control.Text, null) + command);
        return control.Text;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Sort_and_trim_work_on_the_computed_range(bool vim) => _host.Run(() =>
    {
        Assert.Equal("a\na\nb\nc\n", Run("b\na\nc\na\n", "sort", vim));
        Assert.Equal("c\nb\na\na\n", Run("b\na\nc\na\n", "sort!", vim));
        Assert.Equal("a\nb\nc\n", Run("b\na\nc\na\n", "sort u", vim));
        Assert.Equal("A\na\nb\nc\n", Run("b\nA\nc\na\n", "sort i", vim));
        Assert.Equal("a\nb\nc\n", Run("a  \nb\t\nc\n", @"s/\s\+$//e", vim));
        Assert.Equal("x\n", Run("x\n", @"s/\s\+$//e", vim));   // 当たらなくてもエラーにしない
    });
}
