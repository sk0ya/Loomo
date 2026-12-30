using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Core.Settings;
using sk0ya.Loomo.Services;
using sk0ya.Loomo.Services.Settings;

namespace sk0ya.Loomo.Tests;

/// <summary>箱の Work Items（§24.140）の右側：課題・PR の中身。</summary>
public sealed class AzureDevOpsItemDetailTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("loomo-workitem-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Theory]
    [InlineData("<div>a</div><div>b</div>", "a\nb")]
    [InlineData("<p>a</p>\n<p>b&nbsp;&lt;c&gt;</p>", "a\n\nb <c>")]
    [InlineData("a<br/>b", "a\nb")]
    [InlineData("<ul><li>一</li><li>二<ul><li>三</li></ul></li></ul>", "・一\n・二\n  ・三")]
    [InlineData("<ol><li>一</li><li>二</li></ol>", "1. 一\n2. 二")]
    [InlineData("<pre>if (a)\n    b;</pre>", "if (a)\n    b;")]
    [InlineData("<span title=\"a > b\">語</span><img src=\"x\">", "語［画像］")]
    [InlineData("<style>p{}</style><!-- c -->語", "語")]
    [InlineData("x < 3 と y", "x < 3 と y")]
    [InlineData("  <div> </div> ", "")]
    [InlineData(null, "")]
    public void HTMLを読める文字にする(string? html, string expected) => Assert.Equal(expected, HtmlPlainText.From(html));

    [Fact]
    public void 値のある項目だけを出す()
    {
        using var doc = JsonDocument.Parse("""
            {"fields":{"System.State":"Active","System.AssignedTo":{"displayName":"山田"},"Microsoft.VSTS.Common.Priority":2,
              "Microsoft.VSTS.Scheduling.RemainingWork":3.5,"System.IterationPath":"Web\\2026\\Sprint 3","System.Tags":"a; b",
              "System.Description":"<div>説明</div>","Microsoft.VSTS.Common.AcceptanceCriteria":"<div> </div>"}}
            """);

        var detail = AzureDevOpsItemDetailReader.WorkItem(doc.RootElement, [new("佐藤", "見ました", null)]);

        Assert.Equal([new("状態", "Active"), new("担当", "山田"), new("優先度", "2"), new("時間", "残り 3.5 h"), new("スプリント", "2026\\Sprint 3"), new("タグ", "a、b")], detail.Facts);
        Assert.Equal([new("説明", "説明"), new("コメント", "佐藤\n見ました")], detail.Sections);
    }

    [Fact]
    public void Markdownで書かれた説明は記号を消さない()
    {
        using var doc = JsonDocument.Parse("""{"fields":{"System.IterationPath":"Web","System.Description":"List<int> を **使う**"},"multilineFieldsFormat":{"System.Description":"markdown"}}""");

        var detail = AzureDevOpsItemDetailReader.WorkItem(doc.RootElement, []);

        Assert.Empty(detail.Facts);   // スプリントを決めていない
        Assert.Equal("List<int> を **使う**", Assert.Single(detail.Sections).Value);
    }

    [Fact]
    public void PRは未解決のコメントだけを新しい順に出す()
    {
        AzureDevOpsThread Thread(string status, string text, int day, string? file = null)
            => new(file, file is null ? null : 7, status, [new("佐藤", text, new DateTimeOffset(2026, 12, day, 0, 0, 0, TimeSpan.Zero))]);
        var pull = new AzureDevOpsPullRequest(3, "題", "P", "R", false, "u", [], "", "refs/heads/x", "refs/heads/main");

        var detail = AzureDevOpsItemDetailReader.PullRequest(new AzureDevOpsPullRequestDetail(pull, "", "active", "conflicts",
            [new("鈴木", 0, false), new("佐藤", 10, true)], [Thread("active", "古い", 1), Thread("fixed", "済み", 2), Thread("active", "新しい", 3, "/a.cs")]));

        Assert.Equal([new("状態", "進行中"), new("マージ", "競合あり"), new("ブランチ", "x → main"), new("レビュアー", "佐藤：✓ 承認\n鈴木：未投票")], detail.Facts);
        var comments = Assert.Single(detail.Sections).Value;
        Assert.Contains("a.cs:7\n新しい", comments);
        Assert.True(comments.IndexOf("新しい") < comments.IndexOf("古い"));
        Assert.DoesNotContain("済み", comments);
    }

    [Fact]
    public async Task コメントが読めなくても残りは出す()
    {
        var client = new AzureDevOpsWorkItemClient(new HttpClient(new Handler { FailComments = true }));

        var detail = await client.GetWorkItemDetailAsync("https://tfs.example.net/c", "P", 1, AzureDevOpsPatStore.CreateHeader("a"), default);

        Assert.Equal("本文 1", detail.Sections[0].Value);
        Assert.Contains("読めませんでした", detail.Sections[1].Value);
    }

    [Fact]
    public async Task 選んだ課題の中身を読み_絞り込みで行が作り直されても選んだまま()
    {
        var handler = new Handler();
        var vm = Vm(handler);
        TakeIn(vm);
        vm.IsShown = true;

        Assert.Equal("項目 1", vm.Selected!.Title);
        await Until(() => vm.Detail?.Sections.Count > 0);
        vm.Selected = vm.Items[1];
        await Until(() => vm.Detail!.Sections.Count > 0);
        Assert.Equal("本文 2", vm.Detail!.Sections[0].Value);

        var shown = vm.Detail;
        vm.FilterText = "項目 2";
        Assert.Same(vm.Items.Single(), vm.Selected);
        Assert.True(vm.Selected.IsSelected);
        Assert.Same(shown, vm.Detail);

        // 戻ってきたときは読み直さない。一覧を取り直したら読み直す。
        vm.FilterText = "";
        var calls = handler.Calls;
        vm.Selected = vm.Items[0];
        Assert.Equal("本文 1", vm.Detail!.Sections[0].Value);
        Assert.Equal(calls, handler.Calls);
        TakeIn(vm);
        await Until(() => handler.Calls > calls);
    }

    [Fact]
    public async Task 読めなければ理由を出す()
    {
        var vm = Vm(new Handler { FailItems = true });
        TakeIn(vm);
        vm.IsShown = true;
        await Until(() => vm.Detail?.ErrorText.Length > 0);
        Assert.Contains("500", vm.Detail!.ErrorText);
        Assert.Equal("", vm.Detail.Note);
    }

    private WorkItemsViewModel Vm(Handler handler) => new(new LoomoSettings(), new SettingsStore(Path.Combine(_root, "settings.json")),
        new AzureDevOpsPatStore(), new AzureDevOpsSignIn(Path.Combine(_root, "msal")), new AzureDevOpsWorkItemClient(new HttpClient(handler)));

    private static void TakeIn(WorkItemsViewModel vm)
        => vm.TakeIn("https://tfs.example.net/c", AzureDevOpsPatStore.CreateHeader("a"), WorkItemList.Build(WorkItemTree.Arrange(
            [.. new[] { 1, 2 }.Select(id => new AzureDevOpsWorkItem(id, $"項目 {id}", "Task", "Active", "P", "P", 0, null, "u"))], []), []));

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 500 && !done(); i++)
            await Task.Delay(10);
        Assert.True(done());
    }

    private sealed class Handler : HttpMessageHandler
    {
        public int Calls;
        public bool FailComments, FailItems;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            var comments = path.EndsWith("/comments");
            if (!comments)
                Interlocked.Increment(ref Calls);
            var ok = comments ? !FailComments : !FailItems;
            return Task.FromResult(new HttpResponseMessage(ok ? HttpStatusCode.OK : HttpStatusCode.InternalServerError)
            {
                Content = new StringContent(comments ? "{}" : "{\"fields\":{\"System.Description\":\"本文 " + path[^1] + "\"}}"),
            });
        }
    }

    [Fact]
    public void 箱から部屋への頼みは_課題もPRもそのまま届く()
    {
        var ticket = new WorkItemOrder(Start: new WorkTicket(WorkTicketSource.AzureBoards, 12, "題", "u"));
        Assert.Equal(ticket, BoxOps.Read<WorkItemOrder>(BoxOps.Write(ticket)));

        var pull = new AzureDevOpsPullRequest(3, "題", "P", "R", true, "u", [12], "山田", "refs/heads/x", "refs/heads/main", DateTimeOffset.UnixEpoch);
        var received = BoxOps.Read<WorkItemOrder>(BoxOps.Write(new WorkItemOrder(Pull: pull)))!;
        Assert.Null(received.Start);
        Assert.Equal([12], received.Pull!.LinkedWorkItemIds);
        Assert.Equal(pull, received.Pull with { LinkedWorkItemIds = pull.LinkedWorkItemIds });
    }
}
