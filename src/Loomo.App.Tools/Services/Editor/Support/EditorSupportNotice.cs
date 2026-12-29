using System;
using System.IO;
namespace sk0ya.Loomo.App.Services;

/// <summary>
/// 読み取り専用プレビュー（SQLite・Parquet・フォント）で共有する、中身を出せないときの案内の体裁。
/// HTML 文書の組み立ては <see cref="MarkdownPage.BuildPage"/> に相乗りし、本文側だけに効く小さな <c>&lt;style&gt;</c> を差し込む。
/// </summary>
internal static class EditorSupportNotice
{
    /// <summary>本文の先頭へ入れる、案内の追加スタイル（body スコープ）。</summary>
    internal const string BodyStyle = """
        <style>
        .notice-empty { opacity: .6; font-size: .9em; margin: 4px 0 12px; }
        .notice-error { color: #F85149; }
        </style>
        """;

    /// <summary>読み込み・変換に失敗したときの、テーマ付きの案内ページ。</summary>
    internal static string ErrorPage(string filePath, Exception ex, string theme)
    {
        var body = BodyStyle +
            "<p class=\"notice-error\">このファイルを表示できませんでした：" +
            MarkdownRenderer.Encode(ex.Message) + "</p>" +
            "<p class=\"notice-empty\">" + MarkdownRenderer.Encode(Path.GetFileName(filePath)) + "</p>";
        return MarkdownPage.BuildPage(body, Path.GetFileName(filePath), theme);
    }
}
