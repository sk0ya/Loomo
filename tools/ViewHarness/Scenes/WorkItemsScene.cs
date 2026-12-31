using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.App.Views;
using sk0ya.Loomo.Core.Settings;
using sk0ya.Loomo.Services;
using sk0ya.Loomo.Services.Settings;

namespace ViewHarness.Scenes;

/// <summary>自分の Work Items（§24.140）。実物の <see cref="WorkItemsView"/> と <see cref="WorkItemsViewModel"/> に、
/// 見本の応答を返す HTTP をつなぐ（外へは出ない）。設定・トークンの置き場は一時フォルダー。
/// サインイン済み・受け付けられなかった状態は、実際には Entra へ行かないと作れないので VM の中の値を差し替えて撮る。</summary>
public sealed class WorkItemsScene : IScene
{
    private readonly Sample _http = new();
    private WorkItemsViewModel _vm = null!;
    private AzureDevOpsSignIn _signIn = null!;

    public string Name => "work-items";
    public string Description => "自分の Work Items（一覧と中身・PR・読み込み中・読めない・空・サインイン・設定）";
    public Size Size => new(950, 590);

    public FrameworkElement Build()
    {
        var temp = Path.Combine(Path.GetTempPath(), "loomo-vh-work-items");
        Directory.CreateDirectory(temp);
        var settings = new LoomoSettings();
        settings.AzureDevOps.OrganizationUrl = Organization;
        settings.AzureDevOps.Project = "Sample";
        _signIn = new AzureDevOpsSignIn(Path.Combine(temp, "msal"));
        _vm = new WorkItemsViewModel(settings, new SettingsStore(Path.Combine(temp, "settings.json")),
            new AzureDevOpsPatStore(), _signIn, new AzureDevOpsWorkItemClient(new HttpClient(_http)))
        {
            OrganizationName = "Sample", StatusText = "6 件 ・ PR 2 件 ・ 更新 10:24",
        };
        Fill();
        _vm.IsShown = true;
        Select(1);
        return new Border
        {
            Padding = new Thickness(8),
            Child = new WorkItemsView { DataContext = _vm, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top },
        };
    }

    private const string Organization = "https://example.invalid/org";

    private void Fill()
    {
        AzureDevOpsWorkItem Item(int id, string title, string type, string state, int parent = 0)
            => new(id, title, type, state, "Sample", "Sample\\Sprint 12", parent, null, $"{Organization}/Sample/_workitems/edit/{id}");
        AzureDevOpsPullRequest Pull(int id, string title, bool draft, params int[] items)
            => new(id, title, "Sample", "web", draft, $"{Organization}/Sample/_git/web/pullrequest/{id}", items, "山田", "refs/heads/feature/x", "refs/heads/main");
        var items = new[]
        {
            Item(101, "請求書を PDF で受け取れるようにする", "User Story", "Active"),
            Item(102, "PDF の余白をそろえる", "Task", "Active", 101),
            Item(103, "とても長い題名の課題で、一覧の幅に収まりきらないときにどう見えるかを確かめるためのもの", "Task", "New", 101),
            Item(104, "金額が 0 円のとき保存できない", "Bug", "Active"),
            Item(105, "説明の無い課題", "Task", "New"),
        };
        _vm.TakeIn(Organization, AzureDevOpsPatStore.CreateHeader("x"), WorkItemList.Build(WorkItemTree.Arrange(items, []),
            [Pull(31, "PDF の余白をそろえる", false, 102), Pull(32, "依存の更新", true)]));
    }

    private void Select(int id) => _vm.Selected = _vm.Items[id];

    public IEnumerable<SceneStep> Steps(FrameworkElement root) =>
    [
        new SceneStep("pull-request", () => _vm.Selected = _vm.Items.First(i => i.IsPullRequest)),
        new SceneStep("nothing-written", () => _vm.Selected = _vm.Items.First(i => i.Title == "説明の無い課題")),
        new SceneStep("loading", () => { _http.Hold = true; _vm.Selected = _vm.Items.First(i => i.Title.StartsWith("金額")); }),
        new SceneStep("unreadable", () => { _http.Hold = false; _http.Fail = true; _vm.Selected = _vm.Items.First(i => i.Title.StartsWith("とても")); }),
        new SceneStep("filtered-empty", () => _vm.FilterText = "見つからない語"),
        new SceneStep("first-time", () =>
        {
            _http.Fail = false;
            _vm.FilterText = "";
            _vm.TakeIn(Organization, AzureDevOpsPatStore.CreateHeader("x"), []);
            _vm.StatusText = "";
            _vm.EmptyText = "";
            Set("SignInChecked", true);
            _vm.ErrorText = "サインインしていません。上の「Microsoft アカウントでサインイン」を押してください。";
            Notify();
        }),
        new SceneStep("rejected", () =>
        {
            SetAccount("someone.with.a.long.name@contoso-engineering.example.com");
            Set("SignInRejected", true);
            _vm.ErrorText = "Azure DevOps が HTTP 401 Unauthorized を返しました: TF400813: The user is not authorized to access this resource.";
            Notify();
        }),
        new SceneStep("signed-in-settings", () =>
        {
            Set("SignInRejected", false);
            _vm.ErrorText = "";
            _vm.IsSettingsVisible = true;
            Notify();
        }),
    ];

    /// <summary>サインインの様子（読みに行った・断られた）を、読みに行かずに作る。</summary>
    private void Set(string property, object value)
    {
        var access = typeof(WorkItemsViewModel).GetField("_access", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(_vm)!;
        access.GetType().GetProperty(property)!.SetValue(access, value);
    }

    private void SetAccount(string account)
        => typeof(AzureDevOpsSignIn).GetProperty(nameof(AzureDevOpsSignIn.Account))!.SetValue(_signIn, account);

    private void Notify()
        => typeof(WorkItemsViewModel).GetMethod("NotifySignInChanged", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(_vm, null);

    /// <summary>見本の応答。</summary>
    private sealed class Sample : HttpMessageHandler
    {
        public bool Hold, Fail;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (Hold)
                await Task.Delay(Timeout.Infinite, cancellationToken);
            var path = request.RequestUri!.AbsolutePath;
            object body =
                Fail ? new { message = "読めませんでした" }
                : path.EndsWith("/comments") ? path.Contains("/105/") ? new { comments = Array.Empty<object>() } : new
                {
                    comments = new[]
                    {
                        new { text = "<div>印刷したときの余白も同じにしてください。</div>", createdBy = new { displayName = "佐藤" }, createdDate = "2026-12-29T02:10:00Z" },
                        new { text = "<div>了解です。<br>あわせて直します。</div>", createdBy = new { displayName = "山田" }, createdDate = "2026-12-28T07:00:00Z" },
                    },
                }
                : path.EndsWith("/threads") ? new
                {
                    value = new[]
                    {
                        new { id = 1, status = "active", threadContext = new { filePath = "/src/pdf/margin.ts", rightFileStart = new { line = 42 } },
                            comments = new[] { new { content = "ここは定数にしませんか？", author = new { displayName = "佐藤" }, publishedDate = "2026-12-29T02:10:00Z" } } },
                    },
                }
                : path.Contains("/pullrequests/") ? new
                {
                    pullRequestId = 31, title = "PDF の余白をそろえる", status = "active", mergeStatus = "conflicts",
                    description = "余白を 20mm にそろえた。\n\n- 表紙\n- 明細", sourceRefName = "refs/heads/feature/pdf-margin", targetRefName = "refs/heads/main",
                    reviewers = new[] { new { displayName = "佐藤", vote = 10, isRequired = true }, new { displayName = "鈴木", vote = 0, isRequired = false } },
                }
                : path.EndsWith("/105") ? new { fields = new Dictionary<string, object> { ["System.State"] = "New" } }
                : new
                {
                    fields = new Dictionary<string, object>
                    {
                        ["System.State"] = "Active",
                        ["System.AssignedTo"] = new { displayName = "山田 太郎" },
                        ["Microsoft.VSTS.Common.Priority"] = 2,
                        ["Microsoft.VSTS.Scheduling.DueDate"] = "2027-01-15T03:00:00Z",
                        ["Microsoft.VSTS.Scheduling.OriginalEstimate"] = 8,
                        ["Microsoft.VSTS.Scheduling.RemainingWork"] = 3.5,
                        ["System.IterationPath"] = "Sample\\Sprint 12",
                        ["System.Tags"] = "請求; PDF",
                        ["System.Description"] = "<div>表紙と明細で余白がずれている。</div><ul><li>表紙は 25mm</li><li>明細は 18mm</li></ul><p>どちらも <b>20mm</b> にそろえる。見本は <a href=\"https://example.invalid/spec\">仕様書</a> の 3 ページ。</p>"
                            + string.Concat(Enumerable.Repeat("<p>長い説明でも、右側だけを送って最後まで読める。</p>", 6)),
                        ["Microsoft.VSTS.Common.AcceptanceCriteria"] = "<ol><li>表紙と明細の余白が 20mm</li><li>A4 と B5 のどちらでも同じ</li></ol>",
                    },
                };
            return new HttpResponseMessage(Fail ? HttpStatusCode.InternalServerError : HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"),
            };
        }
    }
}
