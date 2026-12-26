using sk0ya.Loomo.App.Services;

namespace sk0ya.Loomo.Tests;

/// <summary>クリップボードの履歴（Ctrl+Shift+V）の溜め方と一覧の見せ方。</summary>
public class ClipboardHistoryTests
{
    [Fact]
    public void NewestFirst_AndTheSameTextMovesToTheTop()
    {
        var history = new ClipboardHistory();
        history.Add("a");
        history.Add("b");
        history.Add("a");
        Assert.Equal(["a", "b"], history.Items);
    }

    [Fact]
    public void KeepsAtMostTheCapacity()
    {
        var history = new ClipboardHistory();
        for (int i = 0; i < ClipboardHistory.Capacity + 5; i++)
            history.Add($"item {i}");
        Assert.Equal(ClipboardHistory.Capacity, history.Items.Count);
        Assert.Equal($"item {ClipboardHistory.Capacity + 4}", history.Items[0]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   \n  ")]
    [InlineData(null)]
    public void BlankText_IsNotKept(string? text)
    {
        var history = new ClipboardHistory();
        Assert.False(history.Add(text));
        Assert.Empty(history.Items);
    }

    [Fact]
    public void TooLongText_IsNotKept()
        => Assert.False(new ClipboardHistory().Add(new string('x', ClipboardHistory.MaxLength + 1)));

    [Theory]
    [InlineData("hello", "hello")]
    [InlineData("\n  first line  \nsecond\n", "first line（3 行）")]
    [InlineData("one\r\ntwo", "one（2 行）")]
    public void Summary_IsTheFirstNonBlankLine_AndTheLineCount(string text, string expected)
        => Assert.Equal(expected, ClipboardHistory.Summary(text));

    [Fact]
    public void Summary_CutsLongLines()
        => Assert.EndsWith("…", ClipboardHistory.Summary(new string('x', 200)));

    [Fact]
    public void Preview_ShowsTheHeadOfLongText()
    {
        var text = string.Join("\n", Enumerable.Range(1, 50).Select(i => $"line {i}"));
        var preview = ClipboardHistory.Preview(text);
        Assert.StartsWith("line 1\n", preview);
        Assert.EndsWith("…（ほか 10 行）", preview);
    }
}
