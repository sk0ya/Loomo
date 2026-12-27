using Editor.Core.Syntax;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// エディタの配色のうち<b>構文トークンの色</b>を、エディタ以外の面（Diff ペインの差分本体）からも引けるようにする。
/// 正本は <see cref="ShellAppearanceCoordinator.BuildEditorTheme"/> が組む <see cref="EditorTheme"/> ひとつで、
/// 外観設定が変わるたびに ShellWindow が <see cref="Apply"/> で流し込む（＝エディタと差分の色が食い違わない）。
/// </summary>
internal static class EditorSyntaxColors
{
    private static EditorTheme _theme = ShellAppearanceCoordinator.ResolveEditorTheme(null);

    /// <summary>配色が変わった（設定でエディタテーマを変えた）。購読側は色を付け直す。</summary>
    internal static event Action? Changed;

    /// <summary>配色を差し替えた回数。<b>表示している間だけ購読する</b>側（静的イベントを掴んだままだと
    /// ビューがプロセスの最後まで生き残るため）が、「離れている間に色が変わったか」を判定するのに使う。</summary>
    internal static int Generation { get; private set; }

    internal static void Apply(EditorTheme theme)
    {
        _theme = theme;
        Generation++;
        Changed?.Invoke();
    }

    /// <summary>
    /// このファイルの字句解析器。拡張子から言語が決まるときだけ返す（決まらなければ色付けしない）。
    /// エディタ以外の面（差分本体・パレットのプレビュー）が<b>同じ解析器</b>を使うための口——
    /// 同じファイルをエディタで開いたときと色が食い違わないのが要点。
    /// </summary>
    internal static SyntaxEngine? CreateEngine(string filePath)
    {
        if (string.IsNullOrEmpty(filePath)) return null;
        var languages = SyntaxLanguageRegistry.CreateDefault();
        sk0ya.Loomo.Services.Languages.DotNetSyntaxLanguages.Configure(languages);
        var engine = new SyntaxEngine(languages);
        engine.DetectLanguage(filePath);
        return engine.LanguageName is null ? null : engine;
    }

    /// <summary>
    /// トークン種別の前景色。<b>既定色でよい種別（Text / Identifier / Operator）は null</b> を返し、
    /// 呼び出し側にアプリのテーマ色（<c>Fg</c>）を使わせる——エディタの既定前景は「暗い背景の上の明るい灰」で、
    /// アプリ側だけ明色テーマにしているとき本文がほぼ読めなくなるため。色を付けるのはキーワード・文字列・
    /// コメントのように<b>その色自体に意味がある</b>種別だけに絞る。
    /// その色も、アプリとエディタの明暗が食い違うときは地に沈む（明るい地の上の Dracula の黄色など）ので、色相を保って寄せる。
    /// </summary>
    internal static Brush? Foreground(TokenKind kind) => kind switch
    {
        TokenKind.Text or TokenKind.Identifier or TokenKind.Operator => null,
        _ => ReadableOn(Application.Current?.TryFindResource("BgAlt") as SolidColorBrush, _theme.GetTokenBrush(kind)),
    };

    private static readonly Dictionary<(Color Surface, Color Token), Brush> Adjusted = new();

    private static Brush? ReadableOn(SolidColorBrush? surface, Brush? token)
    {
        if (surface is null || token is not SolidColorBrush solid || _theme.Background is not SolidColorBrush editor) return token;
        var color = Readable(solid.Color, editor.Color, surface.Color);
        if (color == solid.Color) return token;
        if (Adjusted.TryGetValue((surface.Color, solid.Color), out var known)) return known;
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return Adjusted[(surface.Color, solid.Color)] = brush;
    }

    /// <summary>
    /// エディタの地の上で選ばれた色を、明暗の逆な地の上でも読める色にする。明暗が同じなら<b>触らない</b>——エディタと同じ色で
    /// 読めることの方が大事で、淡いコメントのような配色の意図も残すため。
    /// </summary>
    internal static Color Readable(Color token, Color editorBackground, Color surface)
    {
        var light = IsLight(surface);
        if (IsLight(editorBackground) == light) return token;
        var toward = light ? Colors.Black : Colors.White;
        var color = token;
        for (var step = 1; step <= 20 && ThemeManager.Contrast(color, surface) < MinContrast; step++)
        {
            var k = step / 20.0;
            byte Mix(byte from, byte to) => (byte)Math.Round(from + (to - from) * k);
            color = Color.FromRgb(Mix(token.R, toward.R), Mix(token.G, toward.G), Mix(token.B, toward.B));
        }
        return color;
    }

    /// <summary>追加・削除の行と行内差分の濃い塗りの上でも読めるよう、地に対しては 4.5 より余裕を持たせる。</summary>
    private const double MinContrast = 6.0;

    private static bool IsLight(Color color)
        => ThemeManager.Contrast(color, Colors.Black) > ThemeManager.Contrast(color, Colors.White);
}
