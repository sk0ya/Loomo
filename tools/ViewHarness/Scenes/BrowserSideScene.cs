using System.Windows;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.App.Views;

namespace ViewHarness.Scenes;

/// <summary>Browser ペインの右側（§41.1.1）：ペインの半分の幅と、最小幅に縮めたときのブラウザサポート。</summary>
public sealed class BrowserSideScene : IScene
{
    private const string PullRequest = "https://github.com/sample-organization/sample-repository/pull/1234";
    private BrowserSupportViewModel _model = new();

    public string Name => "browser-side";
    public string Description => "Browser ペインの右側：ページが無いときの案内・PR のページの道具・長い知らせ・最小幅";
    public Size Size => new(460, 640);

    public FrameworkElement Build() => new BrowserSupportPaneView { DataContext = _model = new BrowserSupportViewModel() };

    public IEnumerable<SceneStep> Steps(FrameworkElement root) =>
    [
        new SceneStep("pull-request", () =>
        {
            var page = BrowserSupportCatalog.Describe(PullRequest)!;
            _model.Show(page, PullRequest);
            _model.SetClaudeAvailable(true);
            _model.SetRepository(page, @"C:\room", @"手元のクローン: src\sample-repository · リモート origin");
            _model.SetSection(page, "origin", "調べ始めた場所", 0,
                [new BrowserSupportRow("SampleDocumentRepositoryService.cs:128", "「WebView2 focus」を調べています",
                    [new BrowserSupportButton("戻る", () => { })], BrowserSupportRowLook.Path)], emphasis: true);
        }),
        new SceneStep("long-status", () => _model.ReportStatus(
            "ワークスペースに sample-organization/sample-repository のクローンがありません。差分・ファイルを開くには、そのリポジトリのフォルダーを開いてください。")),
        new SceneStep("narrow", () => { root.Width = 240; root.HorizontalAlignment = HorizontalAlignment.Left; }),
    ];
}
