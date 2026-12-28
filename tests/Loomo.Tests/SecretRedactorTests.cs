using System;
using System.Collections.Generic;
using System.Linq;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.Core.Safety;
using Xunit;

namespace sk0ya.Loomo.Tests;

/// <summary>§24.66 秘密をコマンドの記録とペグボードに残さない。</summary>
public sealed class SecretRedactorTests
{
    private static readonly DateTime T0 = new(2026, 10, 25, 3, 0, 0, DateTimeKind.Utc);

    // 実在しない値（形だけ合わせたもの）
    private const string GitHubToken = "ghp_abcdefghijklmnopqrstuvwxyz0123456789";

    [Theory]
    [InlineData("$env:GITHUB_TOKEN = \"" + GitHubToken + "\"")]
    [InlineData("gh auth login --with-token " + GitHubToken)]
    [InlineData("トークンは" + GitHubToken + "です")]
    [InlineData("鍵はAKIAABCDEFGHIJKLMNOPを使う")]
    [InlineData("github_pat_11ABCDEFG0123456789_abcdefghijklmnopqrstuvwxyz")]
    [InlineData("curl -H \"Authorization: Bearer abc.def.ghi\" https://api.example.com")]
    [InlineData("export OPENAI_API_KEY=sk-proj-abcdefghijklmnopqrstuvwx")]
    [InlineData("aws configure set aws_access_key_id AKIAABCDEFGHIJKLMNOP")]
    [InlineData("vault login hvs.CAESIabcdefghijklmnopqrstuvwxyz")]
    [InlineData("mysql --password=hunter2 -u root")]
    [InlineData("Invoke-Thing -Password 'hunter2'")]
    [InlineData("git clone https://me:hunter2@example.com/repo.git")]
    [InlineData("set DB_PASSWORD=hunter2")]
    [InlineData("eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0NTY3ODkwIn0.abcdefghijklmnop")]
    [InlineData("-----BEGIN OPENSSH PRIVATE KEY-----\nb3BlbnNzaC1rZXk\n-----END OPENSSH PRIVATE KEY-----")]
    [InlineData("curl -H \"Cookie: session=abc123; theme=dark\" https://example.com")]
    [InlineData("Set-Cookie: sid=abc123; Path=/; HttpOnly")]
    [InlineData("curl --cookie \"sid=abc123\" https://example.com")]
    [InlineData("curl -H \"X-Api-Key: abc123\" https://api.example.com")]
    [InlineData("curl -H 'Ocp-Apim-Subscription-Key: 0123abcd' https://example.azure-api.net")]
    [InlineData("curl --header \"PRIVATE-TOKEN: abc123\" https://gitlab.example.com/api/v4/projects")]
    [InlineData("curl \"https://maps.example.com/api?q=tokyo&key=abc123\"")]
    [InlineData("az storage blob download --blob-url \"https://a.blob.core.windows.net/c/f?sv=2024&sig=abc%2Bdef\"")]
    public void Finds_secrets(string text)
        => Assert.True(SecretRedactor.ContainsSecret(text));

    [Theory]
    [InlineData("dotnet build -p:Configuration=Release")]
    [InlineData("mkdir -p src/a/b")]
    [InlineData("git log --oneline -20")]
    [InlineData("$env:GITHUB_TOKEN = $(gh auth token)")]
    [InlineData("export GITHUB_TOKEN=$GH_TOKEN")]
    [InlineData("set API_KEY=%MY_KEY%")]
    [InlineData("Get-Content tokens.txt | Select-String password")]
    [InlineData("git push https://github.com/sk0ya/Loomo.git main")]
    [InlineData("cd C:\\Projects\\Loomo; dotnet test --filter Token")]
    [InlineData("4f9c1b2a7e8d3c6b5a49081726354f3e2d1c0b9a")]   // コミットのハッシュ
    [InlineData("curl -H \"X-Api-Key: $API_KEY\" https://api.example.com")]   // 変数の参照
    [InlineData("curl -H \"Cookie: $COOKIE\" https://example.com")]
    [InlineData("Get-Help Get-Cookie")]
    [InlineData("curl \"https://example.com/search?q=key&page=2\"")]   // key は値でなく語
    [InlineData("dotnet test --filter Category!=Slow")]
    public void Leaves_ordinary_commands_alone(string text)
        => Assert.False(SecretRedactor.ContainsSecret(text));

    [Fact]
    public void Redact_keeps_the_name_and_masks_only_the_value()
    {
        var redacted = SecretRedactor.Redact("$env:NUGET_API_KEY = \"oy2abc\"; mysql --password hunter2", out var count);
        Assert.Equal($"$env:NUGET_API_KEY = {SecretRedactor.Mask}; mysql --password {SecretRedactor.Mask}", redacted);
        Assert.Equal(2, count);
    }

    [Fact]
    public void Redact_masks_whole_tokens_once()
    {
        var redacted = SecretRedactor.Redact($"token: {GitHubToken}\nnext line", out var count);
        Assert.Equal($"token: {SecretRedactor.Mask}\nnext line", redacted);
        Assert.Equal(1, count);
    }

    [Fact]
    public void Redact_masks_url_password_but_keeps_user_and_host()
        => Assert.Equal($"https://me:{SecretRedactor.Mask}@example.com/r.git",
            SecretRedactor.Redact("https://me:hunter2@example.com/r.git"));

    [Fact]
    public void Redact_keeps_header_names_and_other_url_parameters()
    {
        Assert.Equal($"curl -H \"Cookie: {SecretRedactor.Mask}\" https://example.com",
            SecretRedactor.Redact("curl -H \"Cookie: session=abc123; theme=dark\" https://example.com"));
        Assert.Equal($"curl -H \"X-Api-Key: {SecretRedactor.Mask}\" https://api.example.com",
            SecretRedactor.Redact("curl -H \"X-Api-Key: abc123\" https://api.example.com"));
        Assert.Equal($"https://maps.example.com/api?q=tokyo&key={SecretRedactor.Mask}&lang=ja",
            SecretRedactor.Redact("https://maps.example.com/api?q=tokyo&key=abc123&lang=ja"));
    }

    // ===== 最近のコマンド =====

    [Fact]
    public void Recent_commands_do_not_record_a_line_with_a_secret()
        => Assert.Null(RecentTerminalCommands.Record(null,
            new RecentTerminalCommandRun($"$env:GITHUB_TOKEN=\"{GitHubToken}\"", 0, T0)));

    [Fact]
    public void Recent_commands_drop_secret_lines_recorded_by_an_older_version()
    {
        var current = new List<RecentTerminalCommandSnapshot>
        {
            new() { Command = $"gh auth login --with-token {GitHubToken}", RunCount = 1, LastRunUtc = T0 },
            new() { Command = "git status", RunCount = 1, LastRunUtc = T0 },
        };
        var updated = RecentTerminalCommands.Record(current, new RecentTerminalCommandRun("dotnet build", 0, T0))!;
        Assert.Equal(new[] { "dotnet build", "git status" }, updated.Select(c => c.Command));
    }
}
