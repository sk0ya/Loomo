using Editor.Core.Lsp;

namespace sk0ya.Loomo.App.Services;

/// <summary>LSP の返す場所（URI）をローカルのパスにする。検索・パレット・エディタ支援が共通に使う。</summary>
internal static class LspLocalPath
{
    /// <summary>
    /// LSP の <c>Uri</c>（通常は <c>file://</c> URI・パーセントエンコード込み）をローカルパスへ変換する。
    /// file URI ならデコードしたローカルパスを、絶対 URI でなければ（既にパスとみなして）そのまま返す。
    /// </summary>
    internal static string? TryFromUri(string? uri)
    {
        if (string.IsNullOrEmpty(uri))
            return null;
        // 絶対 URI（Windows の rooted パス C:\… も file URI として解釈される）は file スキームだけ受け、
        // untitled:/http: 等の飛べないスキームは null（＝ジャンプ不可）にする。
        // 変換自体は LspUri に委ねる（tsserver 系が返す "file:///c%3A/…" を素の Uri.LocalPath で
        // 変換すると "/c:/…" になり、どのファイルにも当たらなくなるため）。
        if (Uri.TryCreate(uri, UriKind.Absolute, out _))
            return LspUri.TryToLocalPath(uri);
        return uri; // 絶対 URI でない＝相対パス等の素の文字列としてそのまま返す
    }
}
