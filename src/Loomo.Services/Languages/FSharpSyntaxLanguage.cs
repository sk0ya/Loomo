using System;
using System.Collections.Generic;
using System.Linq;
using Editor.Core.Syntax;

namespace sk0ya.Loomo.Services.Languages;

/// <summary>F#（.fs / .fsi / .fsx）の字句解析器。エディタ本体のパッケージには F# が無いので Loomo が持つ。
/// <para>言語サーバー（fsautocomplete）が付いていれば識別子の色は semantic token が上書きする。ここが受け持つのは
/// サーバー無しでも分かる範囲——キーワード・文字列・コメント・数値・属性・プリプロセッサ・型引数（'T）。</para>
/// <para>1行を「その行」と「前の行から持ち越す状態」だけで分ける（<see cref="ILineStateSyntaxLanguage"/>）。
/// 持ち越すのは入れ子になれるブロックコメント <c>(* … *)</c> の深さと、行をまたげる文字列の種類。</para></summary>
public sealed class FSharpSyntaxLanguage : ILineStateSyntaxLanguage
{
    private static readonly HashSet<string> Keywords = new(StringComparer.Ordinal)
    {
        "abstract", "and", "as", "assert", "base", "begin", "class", "const", "default", "delegate", "do",
        "done", "downcast", "downto", "elif", "else", "end", "exception", "extern", "false", "finally",
        "fixed", "for", "fun", "function", "global", "if", "in", "inherit", "inline", "interface",
        "internal", "lazy", "let", "match", "member", "module", "mutable", "namespace", "new", "not",
        "null", "of", "open", "or", "override", "private", "public", "rec", "return", "select", "sig",
        "static", "struct", "then", "to", "true", "try", "type", "upcast", "use", "val", "void", "when",
        "while", "with", "yield",
        "__SOURCE_DIRECTORY__", "__SOURCE_FILE__", "__LINE__",
    };

    /// <summary>計算式で <c>!</c> 付きになるキーワード（<c>let!</c> / <c>do!</c> …）。<c>!</c> までを1語として塗る。</summary>
    private static readonly HashSet<string> BangKeywords = new(StringComparer.Ordinal)
    {
        "let", "use", "do", "yield", "return", "match", "and",
    };

    /// <summary>組み込みの型略称。小文字なので PascalCase の推定では拾えない。</summary>
    private static readonly HashSet<string> BuiltinTypes = new(StringComparer.Ordinal)
    {
        "bool", "byte", "sbyte", "char", "decimal", "double", "float", "float32", "single", "int", "int8",
        "int16", "int32", "int64", "uint", "uint8", "uint16", "uint32", "uint64", "nativeint",
        "unativeint", "bigint", "string", "unit", "obj", "exn", "list", "option", "voption", "seq",
        "array", "ref", "byref", "inref", "outref",
    };

    public string Name => "F#";
    public string[] Extensions => [".fs", ".fsi", ".fsx"];
    public string? LineCommentPrefix => "//";
    public string? BlockCommentPrefix => "(*";
    public string? BlockCommentSuffix => "*)";

    /// <summary>行をまたいで続く文字列の種類。F# は普通の文字列も改行を含められる。</summary>
    private enum StringMode : byte { None, Normal, Verbatim, Triple }

    /// <summary>行をまたいで持ち越す状態。値で比べられる（差分の分け直しは、これが前回と一致した行で止まる）。</summary>
    private readonly record struct LineState(int CommentDepth, StringMode String);

    public object InitialState { get; } = new LineState(0, StringMode.None);

    public LineTokens[] Tokenize(string[] lines) => LineStateTokenizer.TokenizeAll(this, lines);

    public SyntaxToken[] TokenizeLine(string line, ref object state)
    {
        var (depth, mode) = (LineState)state;
        var tokens = new List<SyntaxToken>();
        TokenizeLine(line, tokens, ref depth, ref mode);
        LineStateTokenizer.Advance(ref state, new LineState(depth, mode));
        return [.. tokens];
    }

    private static void TokenizeLine(string line, List<SyntaxToken> tokens, ref int depth, ref StringMode mode)
    {
        int i = 0, len = line.Length;

        // 前の行から続くコメント・文字列の残り。
        if (depth > 0)
        {
            i = ScanComment(line, 0, ref depth);
            if (i > 0) tokens.Add(new SyntaxToken(0, i, TokenKind.Comment));
            if (depth > 0) return;
        }
        else if (mode != StringMode.None)
        {
            i = ScanString(line, 0, ref mode);
            if (i > 0) tokens.Add(new SyntaxToken(0, i, TokenKind.String));
            if (mode != StringMode.None) return;
        }

        while (i < len)
        {
            char c = line[i];

            if (c == '/' && i + 1 < len && line[i + 1] == '/')
            {
                tokens.Add(new SyntaxToken(i, len - i, TokenKind.Comment));
                return;
            }

            if (c == '(' && i + 1 < len && line[i + 1] == '*')
            {
                // (*) は掛け算の演算子を関数として書いたもので、コメントではない。
                if (i + 2 < len && line[i + 2] == ')') { i += 3; continue; }
                int start = i;
                depth = 1;
                i = ScanComment(line, i + 2, ref depth);
                tokens.Add(new SyntaxToken(start, i - start, TokenKind.Comment));
                if (depth > 0) return;
                continue;
            }

            if (c == '"' || ((c == '$' || c == '@') && StartsString(line, i)))
            {
                int start = i;
                bool verbatim = false;
                while (line[i] is '$' or '@') { verbatim |= line[i] == '@'; i++; }
                if (i + 2 < len && line[i + 1] == '"' && line[i + 2] == '"') { mode = StringMode.Triple; i += 3; }
                else { mode = verbatim ? StringMode.Verbatim : StringMode.Normal; i++; }
                i = ScanString(line, i, ref mode);
                tokens.Add(new SyntaxToken(start, i - start, TokenKind.String));
                if (mode != StringMode.None) return;
                continue;
            }

            if (c == '\'')
            {
                int charEnd = ScanCharLiteral(line, i);
                if (charEnd > i)
                {
                    tokens.Add(new SyntaxToken(i, charEnd - i, TokenKind.String));
                    i = charEnd;
                    continue;
                }
                // 'T / 'a は型引数。
                if (i + 1 < len && IsIdentStart(line[i + 1]))
                {
                    int start = i++;
                    while (i < len && IsIdentPart(line[i])) i++;
                    tokens.Add(new SyntaxToken(start, i - start, TokenKind.Type));
                    continue;
                }
                i++;
                continue;
            }

            if (c == '[' && i + 1 < len && line[i + 1] == '<')
            {
                int close = line.IndexOf(">]", i + 2, StringComparison.Ordinal);
                int end = close >= 0 ? close + 2 : len;
                tokens.Add(new SyntaxToken(i, end - i, TokenKind.Attribute));
                i = end;
                continue;
            }

            if (c == '#' && IsLineStart(line, i) && i + 1 < len && char.IsLetter(line[i + 1]))
            {
                int start = i++;
                while (i < len && char.IsLetter(line[i])) i++;
                tokens.Add(new SyntaxToken(start, i - start, TokenKind.Preprocessor));
                continue;
            }

            if (char.IsDigit(c))
            {
                int start = i;
                i = ScanNumber(line, i);
                tokens.Add(new SyntaxToken(start, i - start, TokenKind.Number));
                continue;
            }

            if (c == '`' && i + 1 < len && line[i + 1] == '`')
            {
                int close = line.IndexOf("``", i + 2, StringComparison.Ordinal);
                int end = close >= 0 ? close + 2 : len;
                tokens.Add(new SyntaxToken(i, end - i, TokenKind.Identifier));
                i = end;
                continue;
            }

            if (IsIdentStart(c))
            {
                int start = i;
                while (i < len && IsIdentPart(line[i])) i++;
                var word = line[start..i];
                if (Keywords.Contains(word))
                {
                    if (i < len && line[i] == '!' && BangKeywords.Contains(word)
                        && !(i + 1 < len && line[i + 1] == '=')) i++;
                    tokens.Add(new SyntaxToken(start, i - start, TokenKind.Keyword));
                }
                else if (BuiltinTypes.Contains(word))
                    tokens.Add(new SyntaxToken(start, i - start, TokenKind.Type));
                else
                    tokens.Add(new SyntaxToken(start, i - start, SyntaxHeuristics.ClassifyIdentifier(line, start, i)));
                continue;
            }

            i++;
        }
    }

    /// <summary>入れ子のブロックコメントを <paramref name="from"/> から読み進める。閉じ切ったらその直後、
    /// 閉じなければ行末を返す（<paramref name="depth"/> に残りの深さ）。</summary>
    private static int ScanComment(string line, int from, ref int depth)
    {
        int j = from;
        while (j < line.Length)
        {
            if (line[j] == '(' && j + 1 < line.Length && line[j + 1] == '*') { depth++; j += 2; continue; }
            if (line[j] == '*' && j + 1 < line.Length && line[j + 1] == ')')
            {
                depth--;
                j += 2;
                if (depth == 0) return j;
                continue;
            }
            j++;
        }
        return line.Length;
    }

    /// <summary>開いている文字列を <paramref name="from"/> から読み進める。閉じたら <paramref name="mode"/> を
    /// None にして直後（バイト列の接尾辞 B を含む）を返す。閉じなければ行末。</summary>
    private static int ScanString(string line, int from, ref StringMode mode)
    {
        int j = from, len = line.Length;
        if (mode == StringMode.Triple)
        {
            int close = line.IndexOf("\"\"\"", j, StringComparison.Ordinal);
            if (close < 0) return len;
            j = close + 3;
            while (j < len && line[j] == '"') j++;   // """a"""" のように閉じの手前に引用符が続く書き方
        }
        else
        {
            while (true)
            {
                if (j >= len) return len;
                char c = line[j];
                if (mode == StringMode.Normal && c == '\\') { j += 2; continue; }
                if (c == '"')
                {
                    if (mode == StringMode.Verbatim && j + 1 < len && line[j + 1] == '"') { j += 2; continue; }
                    j++;
                    break;
                }
                j++;
            }
        }
        mode = StringMode.None;
        if (j < len && line[j] == 'B') j++;
        return j;
    }

    /// <summary><c>$"</c> <c>@"</c> <c>$@"</c> <c>$$"""</c> のように、接頭辞の直後に引用符が来るか。</summary>
    private static bool StartsString(string line, int i)
    {
        int j = i;
        while (j < line.Length && line[j] is '$' or '@') j++;
        return j > i && j < line.Length && line[j] == '"';
    }

    /// <summary>文字リテラル（'a' / '\n' / 'A'）なら終端の直後、そうでなければ <paramref name="i"/>。</summary>
    private static int ScanCharLiteral(string line, int i)
    {
        int len = line.Length;
        if (i + 2 < len && line[i + 1] != '\\' && line[i + 2] == '\'')
            return i + 3 < len && line[i + 3] == 'B' ? i + 4 : i + 3;
        if (i + 3 < len && line[i + 1] == '\\')
        {
            int close = line.IndexOf('\'', i + 3);
            if (close > 0 && close - i <= 11) return close + 1;
        }
        return i;
    }

    private static int ScanNumber(string line, int i)
    {
        int len = line.Length;
        bool hex = line[i] == '0' && i + 1 < len && line[i + 1] is 'x' or 'X';
        while (i < len)
        {
            char c = line[i];
            if (char.IsLetterOrDigit(c) || c == '_') { i++; continue; }
            // 1..10 の範囲演算子の手前で止める。
            if (c == '.' && !(i + 1 < len && line[i + 1] == '.')) { i++; continue; }
            // 1e-5 の指数部の符号。
            if (!hex && c is '+' or '-' && line[i - 1] is 'e' or 'E') { i++; continue; }
            break;
        }
        return i;
    }

    private static bool IsLineStart(string line, int i)
    {
        for (int k = 0; k < i; k++)
            if (line[k] is not (' ' or '\t')) return false;
        return true;
    }

    private static bool IsIdentStart(char c) => char.IsLetter(c) || c == '_';

    /// <summary>F# の識別子は途中に ' を含められる（x' / f''）。</summary>
    private static bool IsIdentPart(char c) => char.IsLetterOrDigit(c) || c == '_' || c == '\'';
}
