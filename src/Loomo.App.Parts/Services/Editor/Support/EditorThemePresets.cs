namespace sk0ya.Loomo.App.Services;

/// <summary>テーマの 13 色（<see cref="ThemeSchemas.Editor"/>）から、エディタの配色を作る。行番号・カレント行・インデントガイドなどの
/// 地味な色は背景と文字色の混色（<see cref="Mix"/>）で決めるので、明るいテーマでも正しい方向へ寄る。
/// 選択範囲（SelectionBg）は <see cref="ShellAppearanceCoordinator.BuildEditorTheme"/> がアクセント色で上書きするため、
/// ここでの値は使われない。</summary>
internal static class EditorThemePresets
{
    /// <summary>同梱のエディタのテーマ。無ければ null。</summary>
    internal static EditorTheme? TryGet(string? name) => BuiltInThemes.Find(CustomThemeKind.Editor, name) is { } theme ? FromCustom(theme) : null;

    /// <summary>テーマから配色を作る。保存し直すと別インスタンスになるので、同じインスタンスにだけ使い回す。</summary>
    internal static EditorTheme FromCustom(CustomTheme theme) => Built.GetValue(theme, Build);

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<CustomTheme, EditorTheme> Built = new();

    /// <summary>基準色から <see cref="EditorTheme"/> を組み立てる。地の色は背景←→文字色の混色で派生させ、
    /// ステータスバーの文字色はアクセントの明度から黒／白を選ぶ（明色アクセントでも文字が沈まないように）。</summary>
    private static EditorTheme Build(CustomTheme t)
    {
        var (bg, fg, accent) = (t["background"], t["foreground"], t["accent"]);
        var (red, yellow, green) = (t["error"], t["warning"], t["added"]);
        var dark = Luminance(bg) < 0.5;

        return new EditorTheme
        {
            Background = Solid(bg),
            Foreground = Solid(fg),
            CursorBackground = Solid(fg),
            CursorForeground = Solid(bg),
            InsertCursor = Solid(accent),
            LineNumberFg = Solid(t["comment"]),
            CurrentLineNumberFg = Solid(fg),
            LineNumberBg = Solid(Shade(bg, dark ? -8 : -6)),
            CurrentLineBg = Solid(Mix(bg, fg, 0.10)),
            SelectionBg = Solid(accent, 0x66),
            SearchHighlightBg = Solid(yellow, 0xA0),
            StatusBarNormal = Solid(accent),
            StatusBarInsert = Solid(green),
            StatusBarVisual = Solid(yellow),
            StatusBarReplace = Solid(red),
            StatusBarFg = Solid(Luminance(accent) > 0.55 ? Parse("#101010") : Parse("#FFFFFF")),

            GitAdded = Solid(green),
            GitModified = Solid(yellow),
            GitDeleted = Solid(red),

            MatchingBracketBackground = Solid(accent, 0x66),
            DocumentHighlightBackground = Solid(accent, 0x44),
            ColorColumnBrush = Solid(Mix(bg, fg, 0.16)),
            ListCharBrush = Solid(Mix(bg, fg, 0.32)),
            IndentGuideBrush = Solid(Mix(bg, fg, 0.20)),
            // 括弧の色分けは、そのテーマの黄・キーワード・関数の色（VS Code の金・紫・青に当たる）。
            BracketPairBrushes = [Solid(yellow), Solid(t["keyword"]), Solid(t["function"])],
            FullWidthSpaceBackground = Solid(yellow, 0x50),
            TrailingWhitespaceBackground = Solid(red, 0x50),

            ConflictOursHeader = Solid(red, 0x55),
            ConflictSeparator = Solid(yellow, 0x55),
            ConflictTheirsHeader = Solid(accent, 0x55),
            ConflictOurs = Solid(red, 0x22),
            ConflictTheirs = Solid(accent, 0x22),

            ScrollbarTrack = Solid(fg, 0x18),
            ScrollbarThumb = Solid(fg, 0x50),
            MinimapBackground = Solid(Mix(bg, fg, 0.04), 0xD0),
            MinimapViewport = Solid(accent, 0x55),
            LinkColor = Solid(accent),

            DiagnosticError = Solid(red),
            DiagnosticWarning = Solid(yellow),
            DiagnosticInfo = Solid(accent),
            DiagnosticHint = Solid(t["comment"]),

            TokenKeyword = Solid(t["keyword"]),
            TokenString = Solid(t["string"]),
            TokenComment = Solid(t["comment"]),
            TokenNumber = Solid(t["number"]),
            TokenPreprocessor = Solid(t["comment"]),
            TokenType = Solid(t["type"]),
            TokenAttribute = Solid(t["attribute"]),
            TokenIdentifier = Solid(fg),
            TokenFunction = Solid(t["function"]),
        };
    }

    private static Color Parse(string hex) => (Color)ColorConverter.ConvertFromString(hex)!;

    /// <summary>凍結済みブラシを作る（プリセットは静的に共有され、UIスレッド外からも読まれ得るため）。</summary>
    private static SolidColorBrush Solid(Color color, byte alpha = 0xFF)
    {
        var brush = new SolidColorBrush(Color.FromArgb(alpha, color.R, color.G, color.B));
        brush.Freeze();
        return brush;
    }

    /// <summary><paramref name="from"/> を <paramref name="to"/> 方向へ <paramref name="ratio"/> だけ混ぜる。
    /// 背景←→文字色の混色なので、暗色テーマでは明るく、明色テーマでは暗くなる。</summary>
    private static Color Mix(Color from, Color to, double ratio) => Color.FromRgb(
        (byte)(from.R + (to.R - from.R) * ratio),
        (byte)(from.G + (to.G - from.G) * ratio),
        (byte)(from.B + (to.B - from.B) * ratio));

    private static Color Shade(Color color, int delta) => Color.FromRgb(
        Clamp(color.R + delta), Clamp(color.G + delta), Clamp(color.B + delta));

    private static byte Clamp(int value) => (byte)Math.Clamp(value, 0, 255);

    /// <summary>相対的な明るさ（0=黒〜1=白）。明暗どちらのテーマかの判定と文字色選択に使う。</summary>
    private static double Luminance(Color c) => (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255.0;
}
