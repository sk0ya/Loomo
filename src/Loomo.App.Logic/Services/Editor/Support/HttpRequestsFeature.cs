using System.IO;
using Editor.Core.Lsp;
using sk0ya.Loomo.Core.Http;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// .http のリクエスト（§24.30）の部屋の側の受け口。送受信は <see cref="HttpEditorSupport"/> が持ち、ここは
/// 応答をエディタ・ブラウザへ渡すことと、キャレットから送る入口だけ。
/// </summary>
/// <param name="support">.http の EditorSupport（登録されていなければ null。そのときは何もしない）。</param>
internal sealed class HttpRequestsFeature(
    HttpEditorSupport? support, IRoomEditors editors, IRoomBrowser browser, IRoomPanes panes, IRoomEditorSupport editorSupport,
    IRoomDiff diff)
{
    public void Start()
    {
        if (support is null)
            return;
        support.OpenInEditorRequested += (_, material) => editors.OpenUntitled(material.Text);
        support.OpenUrlRequested += (_, url) => _ = browser.OpenInNewTabAsync(url);
        support.AppendRequestRequested += (_, request) => AppendRequest(request);
        // 前の応答と比べる（§24.30.3）：コマンドの出力を前回と比べる（§24.21）のと同じ、Diff ペインのアドホック比較。
        support.CompareRequested += (_, comparison) => diff.Show(new DiffOpenTarget.Comparison(comparison.Value));
    }

    /// <summary>応答の中の URL を、その .http の選んだリクエストの後ろへ <c>GET</c> として書き足し、そこへ移る（§24.30.1）。
    /// 1 回の取り消せる編集として入れる（Ctrl+Z で戻る）。送りはしない——送るのはいつも ▶ を押したときだけ。</summary>
    private void AppendRequest(HttpAppendRequest request)
    {
        if (editors.FindTab(request.File) is not { IsRealized: true } tab)
            return;
        var text = tab.Control.Text;
        var document = HttpRequestFile.Parse(text);
        var after = document.Requests.FirstOrDefault(r => HttpEditorSupport.KeyOf(document, r) == request.Key) ?? request.After;
        var insertion = HttpResponseLinks.AppendGet(text, after, request.Url);
        var at = new LspPosition(insertion.Line, insertion.Column);
        if (!tab.Control.TryApplyLspTextEdits([new LspTextEdit(new LspRange(at, at), insertion.Text)], expectedVersion: null, out _))
        {
            ToastService.Info("リクエストを書き足せませんでした");
            return;
        }
        editors.Activate(tab);
        tab.Control.NavigateTo(insertion.RequestLine, 0);
        panes.Focus(PaneKind.Editor);
    }

    /// <summary>前に出ているタブが .http / .rest か（パレットに「キャレットのリクエストを送る」を出すか）。</summary>
    public bool CanSendFromActiveTab => support is not null && IsRequestFile(editors.ActiveTab?.PeekFilePath);

    private static bool IsRequestFile(string? path)
        => Path.GetExtension(path) is { } ext
           && (ext.Equals(".http", StringComparison.OrdinalIgnoreCase) || ext.Equals(".rest", StringComparison.OrdinalIgnoreCase));

    /// <summary>キャレットの行のリクエストを送る。パネルが出ていなければ出す（応答はそこに出る）。</summary>
    public void SendAtCaret()
    {
        if (support is null || editors.ActiveTab is not { } tab || !IsRequestFile(tab.PeekFilePath))
            return;
        editorSupport.ShowFor(tab);
        var path = tab.Control.FilePath!;
        _ = SendAsync(support, path, tab.Control.Text, tab.Control.Caret.Line);
    }

    private static async Task SendAsync(HttpEditorSupport support, string path, string text, int line)
    {
        var result = await support.SendAtLineAsync(path, text, line);
        if (result is null)
            ToastService.Info("カーソルの位置にリクエストがありません");
    }
}
