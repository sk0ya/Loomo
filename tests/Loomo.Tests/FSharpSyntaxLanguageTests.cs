using System.Linq;
using Editor.Core.Engine;
using Editor.Core.Syntax;
using sk0ya.Loomo.Services.Languages;
using sk0ya.Loomo.Services.Lsp;

namespace sk0ya.Loomo.Tests;

/// <summary>F# の色分け（<see cref="FSharpSyntaxLanguage"/>）と、F# の言語サーバーの組み込み既定。</summary>
public sealed class FSharpSyntaxLanguageTests
{
    private static LineTokens[] Tokenize(params string[] lines) => new FSharpSyntaxLanguage().Tokenize(lines);

    /// <summary>行 <paramref name="line"/> の <paramref name="text"/> が始まる桁にある字句の種類。</summary>
    private static TokenKind? KindAt(LineTokens[] tokens, string[] lines, int line, string text)
    {
        int column = lines[line].IndexOf(text, System.StringComparison.Ordinal);
        Assert.True(column >= 0, $"'{text}' が行 {line} に無い");
        return tokens[line].Tokens.Where(t => t.StartColumn <= column && column < t.StartColumn + t.Length)
            .Select(t => (TokenKind?)t.Kind).FirstOrDefault();
    }

    [Theory]
    [InlineData("Program.fs")]
    [InlineData("Library.fsi")]
    [InlineData("script.fsx")]
    public void Loomoの登録でF_Sharpのファイルに色が付く(string fileName)
    {
        var services = VimEngineServices.CreateIsolated();
        DotNetSyntaxLanguages.Configure(services.SyntaxLanguages);
        var syntax = new SyntaxEngine(services.SyntaxLanguages);

        syntax.DetectLanguage(fileName);

        Assert.Equal("F#", syntax.LanguageName);
    }

    [Fact]
    public void キーワード_組み込み型_型引数_計算式のbangを分ける()
    {
        string[] lines =
        [
            "let rec map (f: 'a -> 'b) (xs: int list) =",
            "    async { let! x = fetch () in return! x }",
        ];
        var tokens = Tokenize(lines);

        Assert.Equal(TokenKind.Keyword, KindAt(tokens, lines, 0, "let"));
        Assert.Equal(TokenKind.Keyword, KindAt(tokens, lines, 0, "rec"));
        Assert.Equal(TokenKind.Type, KindAt(tokens, lines, 0, "'a"));
        Assert.Equal(TokenKind.Type, KindAt(tokens, lines, 0, "int"));
        Assert.Equal(TokenKind.Type, KindAt(tokens, lines, 0, "list"));
        var letBang = tokens[1].Tokens.Single(t => t.StartColumn == lines[1].IndexOf("let!"));
        Assert.Equal((TokenKind.Keyword, 4), (letBang.Kind, letBang.Length));
        var returnBang = tokens[1].Tokens.Single(t => t.StartColumn == lines[1].IndexOf("return!"));
        Assert.Equal((TokenKind.Keyword, 7), (returnBang.Kind, returnBang.Length));
    }

    [Fact]
    public void ブロックコメントは入れ子にでき_行をまたいで続く()
    {
        string[] lines =
        [
            "let a = 1 (* outer (* inner *)",
            "still comment *) let b = 2",
            "let mul = (*) 2 3",
        ];
        var tokens = Tokenize(lines);

        Assert.Equal(TokenKind.Comment, KindAt(tokens, lines, 0, "(* outer"));
        Assert.Equal(TokenKind.Comment, KindAt(tokens, lines, 1, "still"));
        Assert.Equal(TokenKind.Keyword, KindAt(tokens, lines, 1, "let"));
        // (*) は掛け算の演算子で、コメントの始まりではない。
        Assert.Equal(TokenKind.Number, KindAt(tokens, lines, 2, "2"));
    }

    [Fact]
    public void 文字列の各形式と行をまたぐ三重引用符()
    {
        string[] lines =
        [
            "let s = \"a\\\"b\" + @\"c:\\x\"\"y\" + $\"{n}\" + \"bytes\"B",
            "let t = \"\"\"first",
            "second \"quoted\" \"\"\" + 'c' + '\\n'",
        ];
        var tokens = Tokenize(lines);

        var strings = tokens[0].Tokens.Where(t => t.Kind == TokenKind.String).ToArray();
        Assert.Equal(4, strings.Length);
        Assert.Equal("\"a\\\"b\"", lines[0].Substring(strings[0].StartColumn, strings[0].Length));
        Assert.Equal("@\"c:\\x\"\"y\"", lines[0].Substring(strings[1].StartColumn, strings[1].Length));
        Assert.Equal("$\"{n}\"", lines[0].Substring(strings[2].StartColumn, strings[2].Length));
        Assert.Equal("\"bytes\"B", lines[0].Substring(strings[3].StartColumn, strings[3].Length));

        Assert.Equal(TokenKind.String, KindAt(tokens, lines, 1, "\"\"\"first"));
        Assert.Equal(TokenKind.String, KindAt(tokens, lines, 2, "quoted"));
        Assert.Equal(TokenKind.String, KindAt(tokens, lines, 2, "'c'"));
        Assert.Equal(TokenKind.String, KindAt(tokens, lines, 2, "'\\n'"));
    }

    [Fact]
    public void 属性_プリプロセッサ_数値_行コメント()
    {
        string[] lines =
        [
            "#r \"nuget: FSharp.Data\"",
            "[<EntryPoint>]",
            "let xs = [ 1..10 ] |> List.map ((+) 1.5e-3) // done",
        ];
        var tokens = Tokenize(lines);

        Assert.Equal(TokenKind.Preprocessor, KindAt(tokens, lines, 0, "#r"));
        Assert.Equal(TokenKind.String, KindAt(tokens, lines, 0, "\"nuget"));
        Assert.Equal(TokenKind.Attribute, KindAt(tokens, lines, 1, "[<"));
        var one = tokens[2].Tokens.Single(t => t.StartColumn == lines[2].IndexOf("1..10"));
        Assert.Equal((TokenKind.Number, 1), (one.Kind, one.Length));   // 範囲の .. は数値に含めない
        var exp = tokens[2].Tokens.Single(t => t.StartColumn == lines[2].IndexOf("1.5e-3"));
        Assert.Equal((TokenKind.Number, 6), (exp.Kind, exp.Length));
        Assert.Equal(TokenKind.Comment, KindAt(tokens, lines, 2, "// done"));
    }

    [Theory]
    [InlineData(".fs")]
    [InlineData(".fsi")]
    [InlineData(".fsx")]
    public void F_Sharpの組み込み既定はfsautocomplete(string ext)
    {
        var info = LspServerCatalog.ByExtension(ext).Single();

        Assert.Equal("fsautocomplete", info.Executable);
        Assert.Equal("fsharp", info.LanguageIdFor(ext));
        Assert.Contains($"dotnet tool install --global {info.Executable}", info.InstallCommand);
        Assert.Equal("fsautocomplete", new LspServerTable(null).GetForExtension(ext)!.Executable);
    }
}
