using System.IO;
using sk0ya.Loomo.Services.Formatting;

namespace sk0ya.Loomo.Tests;

/// <summary>保存時の空白規則が読む .editorconfig の解決（言語を問わない）。</summary>
public sealed class EditorConfigServiceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "loomo-editorconfig-" + Guid.NewGuid().ToString("N"));

    public EditorConfigServiceTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private static string? Get(IReadOnlyDictionary<string, string> properties, string key)
        => properties.TryGetValue(key, out var value) ? value : null;

    [Fact]
    public void 外側から内側の順に重ね_近い方が勝つ()
    {
        var nested = Directory.CreateDirectory(Path.Combine(_root, "src", "Feature")).FullName;
        var file = Path.Combine(nested, "widget.ts");
        File.WriteAllText(Path.Combine(_root, ".editorconfig"), """
            root = true

            [*.ts]
            indent_style = space
            indent_size = 4
            """);
        File.WriteAllText(Path.Combine(_root, "src", ".editorconfig"), """
            [**/*.ts]
            indent_size = 2
            """);

        var properties = new EditorConfigService().Resolve(file);

        Assert.Equal("space", Get(properties, "indent_style"));
        Assert.Equal("2", Get(properties, "indent_size"));
    }

    [Fact]
    public void 近い方の_root_trueで祖先の探索が止まる()
    {
        var nested = Directory.CreateDirectory(Path.Combine(_root, "src")).FullName;
        var file = Path.Combine(nested, "notes.md");
        File.WriteAllText(Path.Combine(_root, ".editorconfig"), """
            root = true
            [*.md]
            trim_trailing_whitespace = true
            """);
        File.WriteAllText(Path.Combine(nested, ".editorconfig"), """
            root = true
            [*.md]
            insert_final_newline = true
            """);

        var properties = new EditorConfigService().Resolve(file);

        Assert.Null(Get(properties, "trim_trailing_whitespace"));
        Assert.Equal("true", Get(properties, "insert_final_newline"));
    }

    [Fact]
    public void 波括弧の選択肢はワイルドカードのまま読む()
    {
        var file = Path.Combine(_root, "Widget.cs");
        File.WriteAllText(Path.Combine(_root, ".editorconfig"), """
            root = true

            [{*.cs,*.vb}]
            indent_size = 3
            """);

        Assert.Equal("3", Get(new EditorConfigService().Resolve(file), "indent_size"));
    }

    [Fact]
    public void プリアンブルのプロパティは無視し_セクション内の_rootでは探索を止めない()
    {
        var nested = Directory.CreateDirectory(Path.Combine(_root, "src")).FullName;
        var file = Path.Combine(nested, "Widget.cs");
        File.WriteAllText(Path.Combine(_root, ".editorconfig"), """
            root = true

            [*.cs]
            indent_size = 4
            """);
        File.WriteAllText(Path.Combine(nested, ".editorconfig"), """
            insert_final_newline = true

            [*.cs]
            root = true
            tab_width = 2
            """);

        var properties = new EditorConfigService().Resolve(file);

        // セクション内の root=true は意味を持たない＝祖先の .editorconfig も効いたまま。
        Assert.Equal("4", Get(properties, "indent_size"));
        Assert.Equal("2", Get(properties, "tab_width"));
        // プリアンブルのプロパティは root 以外、仕様上どのファイルにも適用しない。
        Assert.Null(Get(properties, "insert_final_newline"));
    }
}
