using System.IO;
using System.Windows;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.App.Views;
using sk0ya.Loomo.Core.Http;

namespace ViewHarness.Scenes;

/// <summary>§24.30.3：.http の応答の見出しの「前と比べる」。前の応答があるリクエストと、無いリクエスト。
/// 実物の <see cref="HttpRequestView"/>＋実物の <see cref="HttpRequestPanelViewModel"/>。応答は一時フォルダーに置いた保存の形から読み戻す
/// （通信しない・%APPDATA% へ書かない）。</summary>
public sealed class HttpResponseHistoryScene : IScene
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "loomo-vh-http", Guid.NewGuid().ToString("N"));
    private HttpRequestPanelViewModel? _vm;

    public string Name => "http-response-history";
    public string Description => ".http の応答の見出し（前の応答があるときの「前と比べる」）";
    public Size Size => new(760, 420);

    public FrameworkElement Build()
    {
        // 本体は UI スレッドの同期コンテキストで読み戻しの続きを走らせる。ハーネスの Main には無いので置く。
        if (SynchronizationContext.Current is null)
            SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
        Directory.CreateDirectory(_folder);
        var file = Path.Combine(_folder, "api.http");
        const string text = "# @name login\nPOST https://api.example.test/login\n\n###\n\nGET https://api.example.test/users?page=2\n";
        File.WriteAllText(file, text);

        var support = new HttpEditorSupport(_folder, vm => new HttpRequestView { DataContext = vm });
        var at = new DateTimeOffset(2026, 12, 22, 10, 12, 0, TimeSpan.FromHours(9));
        var json = HttpResponseArchive.Serialize(file,
            [
                KeyValuePair.Create("@login", Result("POST", "https://api.example.test/login", 200, "OK", "{\"token\":\"abc\",\"expires\":3600}", at)),
                KeyValuePair.Create("GET https://api.example.test/users?page=2",
                    Result("GET", "https://api.example.test/users?page=2", 500, "Internal Server Error", "{\"error\":\"db timeout\"}", at.AddMinutes(1))),
            ],
            key => key == "@login" ? [Result("POST", "https://api.example.test/login", 401, "Unauthorized", "{\"error\":\"bad password\"}", at.AddMinutes(-5))] : []);
        File.WriteAllText(support.ArchivePath(HttpEditorSupport.Normalize(file)), json);

        _vm = new HttpRequestPanelViewModel(support);
        var document = HttpRequestFile.Parse(text);
        _vm.Update(file, document);
        // 読み戻しは裏で読んで UI へ戻す。撮る前の落ち着き待ち（Settle）の間に入る。
        _ = support.EnsureLoadedAsync(file).ContinueWith(_ => _vm.Update(file, document), TaskScheduler.FromCurrentSynchronizationContext());
        return new HttpRequestView { DataContext = _vm };
    }

    public IEnumerable<SceneStep> Steps(FrameworkElement root) =>
    [
        // 前の応答が無いリクエスト：「前と比べる」は出ない
        new SceneStep("no-previous", () => _vm!.Selected = _vm.Requests.Last()),
        new SceneStep("headers", () => { _vm!.Selected = _vm.Requests.First(); _vm.ShowHeaders = true; }),
    ];

    private static HttpExchangeResult Result(string method, string url, int status, string reason, string body, DateTimeOffset at) => new(
        new PreparedHttpRequest(method, url, [KeyValuePair.Create("Accept", "application/json")], null, [], null),
        at, TimeSpan.FromMilliseconds(84), status, reason, "HTTP/1.1",
        [KeyValuePair.Create("Content-Type", "application/json")], "application/json", body.Length, body, body, false, false, null);
}
