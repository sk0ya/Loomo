using System;
using sk0ya.Loomo.Services;
using Xunit;

namespace sk0ya.Loomo.Tests;

/// <summary>コミット一覧の日時の列は短く書き、全文はツールチップに回す（2026-12-25）。</summary>
public class GitLogRowDateLabelTests
{
    private static readonly DateTime Now = new(2026, 12, 25, 22, 0, 0);

    [Theory]
    [InlineData("2026-12-25 21:57", "今日 21:57")]
    [InlineData("2026-12-24 09:05", "昨日 09:05")]
    [InlineData("2026-12-23 20:41", "12/23 20:41")]
    [InlineData("2025-12-23 20:41", "2025/12/23")]
    public void ShortDate_ByHowLongAgo(string date, string expected) =>
        Assert.Equal(expected, GitLogRow.ShortDate(date, Now));

    [Theory]
    [InlineData(null, null)]
    [InlineData("", "")]
    [InlineData("きのう", "きのう")]
    public void ShortDate_UnreadableIsShownAsIs(string? date, string? expected) =>
        Assert.Equal(expected, GitLogRow.ShortDate(date, Now));
}
