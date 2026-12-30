using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace sk0ya.Loomo.Services;

/// <summary>Azure DevOps の説明・コメントの HTML を、読むための文字にする（純粋）。段落・箇条書き・表の区切りだけを残す。</summary>
public static partial class HtmlPlainText
{
    [GeneratedRegex(@"<!--.*?-->|<(style|script)\b[^>]*>.*?</\1\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex Hidden();

    // 属性の値に > が入っていても、そこで切らない。
    [GeneratedRegex(@"<(?<close>/?)(?<name>[a-zA-Z][a-zA-Z0-9]*)(?:""[^""]*""|'[^']*'|[^'"">])*>")]
    private static partial Regex Tag();

    [GeneratedRegex(@"[ \t\r\n\f]+")]
    private static partial Regex Whitespace();

    public static string From(string? html)
    {
        if (string.IsNullOrWhiteSpace(html))
            return "";
        var source = Hidden().Replace(html, "");
        var text = new StringBuilder();
        var lists = new Stack<int>();   // 番号つきなら次の番号、箇条書きなら 0
        var pre = 0;
        var at = 0;
        foreach (Match tag in Tag().Matches(source))
        {
            Write(source[at..tag.Index]);
            at = tag.Index + tag.Length;
            var close = tag.Groups["close"].Length > 0;
            switch (tag.Groups["name"].Value.ToLowerInvariant())
            {
                case "br": text.Append('\n'); break;
                case "p" or "h1" or "h2" or "h3" or "h4" or "h5" or "h6" or "blockquote" or "table":
                    BreakLine();
                    if (close) text.Append('\n');
                    break;
                case "div" or "tr" or "section" or "article": BreakLine(); break;
                case "td" or "th" when close: text.Append('\t'); break;
                case "pre":
                    BreakLine();
                    pre = Math.Max(0, pre + (close ? -1 : 1));
                    break;
                case "ul" or "ol":
                    BreakLine();
                    if (!close)
                        lists.Push(tag.Groups["name"].Value.Equals("ol", StringComparison.OrdinalIgnoreCase) ? 1 : 0);
                    else if (lists.Count > 0)
                        lists.Pop();
                    break;
                case "li" when !close:
                    BreakLine();
                    var number = lists.Count > 0 ? lists.Pop() : 0;
                    lists.Push(number > 0 ? number + 1 : 0);
                    text.Append(' ', (lists.Count - 1) * 2).Append(number > 0 ? $"{number}. " : "・");
                    break;
                case "img": text.Append("［画像］"); break;
            }
        }
        Write(source[at..]);
        return Tidy(text.ToString());

        void Write(string raw)
        {
            if (raw.Length == 0)
                return;
            var piece = pre > 0 ? raw : Whitespace().Replace(raw, " ");
            if (pre == 0 && (text.Length == 0 || text[^1] is '\n' or '\t' or ' '))
                piece = piece.TrimStart(' ');
            text.Append(WebUtility.HtmlDecode(piece).Replace('\u00A0', ' '));
        }

        void BreakLine()
        {
            if (text.Length > 0 && text[^1] != '\n')
                text.Append('\n');
        }
    }

    /// <summary>行末の空白を落とし、続く空行を 1 つにまとめる。</summary>
    public static string Tidy(string text)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n').Select(line => line.TrimEnd());
        var kept = new List<string>();
        foreach (var line in lines)
            if (line.Length > 0 || kept.Count > 0 && kept[^1].Length > 0)
                kept.Add(line);
        return string.Join("\n", kept).TrimEnd('\n');
    }
}
