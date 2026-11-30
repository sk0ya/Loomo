namespace sk0ya.Loomo.App.Services;

/// <summary>
/// プレビューの相対パス画像解決に使う、仮想ホストのマップ先フォルダと base href の決定。
/// base href を埋め込む <see cref="MarkdownEditorSupport"/> と、実際にマップする ShellWindow の
/// 両方がここを通ることで、判断が食い違わないようにする。
/// </summary>
public static class MarkdownPreviewPaths
{
    /// <summary>
    /// ファイルが基準フォルダー配下なら、そのフォルダーをマップ先にして base href をファイルの
    /// フォルダ位置（例: https://preview.loomo/docs/）にする。これで <c>../assets/img.png</c> のように
    /// 基準内で上のフォルダへ遡る画像も解決できる。基準未設定・基準外（別ドライブ含む）は
    /// 従来どおりファイルのフォルダをマップ先にする。
    ///
    /// <para><paramref name="baseFolder"/> はマルチルートではその<b>ファイルを担当する</b>
    /// ワークスペースフォルダー（<c>IWorkspaceService.FolderForOrPrimary</c>）。プライマリ固定だと
    /// 追加フォルダーのファイルが常に「基準外」に落ちて、上へ遡る画像が解決できない。</para>
    /// </summary>
    public static (string MapFolder, string BaseHref) Resolve(string? baseFolder, string filePath)
    {
        var fileDir = Path.GetDirectoryName(filePath) ?? "";
        var hostRoot = $"https://{MarkdownRenderer.PreviewVirtualHost}/";

        if (string.IsNullOrWhiteSpace(baseFolder) || fileDir.Length == 0)
            return (fileDir, hostRoot);

        var rel = Path.GetRelativePath(baseFolder, fileDir);
        var outsideRoot = rel == ".."
            || rel.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            || Path.IsPathRooted(rel); // 別ドライブだと GetRelativePath は絶対パスを返す

        if (outsideRoot)
            return (fileDir, hostRoot);

        var href = rel == "."
            ? hostRoot
            : hostRoot + string.Join('/',
                rel.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                   .Select(Uri.EscapeDataString)) + "/";
        return (baseFolder, href);
    }
}
