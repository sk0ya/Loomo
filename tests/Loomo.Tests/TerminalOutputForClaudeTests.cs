using System.Linq;
using System.Text.Json.Nodes;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.Services.ClaudeCode;
using System.IO;
using sk0ya.Loomo.Core.Settings;
using sk0ya.Loomo.Services.Settings;
using Xunit;

namespace sk0ya.Loomo.Tests;

/// <summary>MCP の terminal_output（§45.5）：人が回したコマンドと出力を Claude に読ませる形。</summary>
public class TerminalOutputForClaudeTests
{
    private static readonly Guid Human = Guid.NewGuid();
    private static readonly Guid Claude = Guid.NewGuid();
    private static readonly DateTime T0 = new(2026, 12, 13, 8, 0, 0, DateTimeKind.Utc);

    private static TerminalCommandOutput Output(string command, string text, Guid tab, int minutes, int? exit = 0)
        => new(command, text, exit, T0.AddMinutes(minutes), false, tab, @"C:\repo");

    [Fact]
    public void 新しい順に並べ_呼んだClaude自身のタブの分は返さない()
    {
        var text = TerminalOutputForClaude.Describe(
            [Output("dotnet build", "Build FAILED. error CS1002", Human, 1, exit: 1),
             Output("npm test", "Claude が回した", Claude, 2),
             Output("git status", "clean", Human, 3)],
            Claude, id => id == Human ? "build" : null);

        Assert.DoesNotContain("npm test", text);
        Assert.True(text.IndexOf("$ git status", StringComparison.Ordinal) < text.IndexOf("$ dotnet build", StringComparison.Ordinal));
        Assert.Contains(@"exit 1; tab ""build""; in C:\repo", text);
        Assert.Contains("error CS1002", text);
    }

    [Fact]
    public void 秘密を伏せる()
    {
        var text = TerminalOutputForClaude.Describe(
            [Output("$env:NUGET_API_KEY = \"oy2abc\"", "key AKIAABCDEFGHIJKLMNOP", Human, 1)], null, _ => null);

        Assert.DoesNotContain("oy2abc", text);
        Assert.DoesNotContain("AKIAABCDEFGHIJKLMNOP", text);
    }

    [Fact]
    public void 長い出力は末尾を残して切ったと書く()
    {
        var text = TerminalOutputForClaude.Describe(
            [Output("long", new string('x', 40_000) + "THE END", Human, 1)], null, _ => null);

        Assert.True(text.Length < TerminalOutputForClaude.MaxChars + 1_000);
        Assert.Contains("THE END", text);
        Assert.Contains("output head omitted", text);
    }

    [Fact]
    public void 何も無ければそう言う()
        => Assert.Contains("No finished commands", TerminalOutputForClaude.Describe([], null, _ => null));

    [Fact]
    public void 設定で許したときだけ道具の一覧に出る()
    {
        static bool Has(JsonArray tools) => tools.Any(t => t?["name"]?.GetValue<string>() == "terminal_output");
        Assert.False(Has(LoomoMcpTools.List()));
        Assert.True(Has(LoomoMcpTools.List(includeTerminalOutput: true)));
    }
    [Fact]
    public void 読ませる設定は保存されて読み直せ_旧設定は切のまま()
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}-loomo-settings.json");
        var store = new SettingsStore(path);
        try
        {
            File.WriteAllText(path, "{}");
            var old = new LoomoSettings();
            store.Load(old);
            Assert.False(old.ClaudeReadsTerminalOutput);

            store.Save(new LoomoSettings { ClaudeReadsTerminalOutput = true });
            var reloaded = new LoomoSettings();
            store.Load(reloaded);
            Assert.True(reloaded.ClaudeReadsTerminalOutput);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
