using System;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using sk0ya.Loomo.Core.Models;

namespace sk0ya.Loomo.App.Services;

/// <summary>カラーテーマ（配色）とアクセントカラーの適用。
/// 配色は <see cref="Application"/> のマージ辞書から <c>Themes/Palette.*.xaml</c> を差し替える。
/// アクセントは <see cref="Application.Resources"/> 直下にブラシを置いてパレット定義を上書きする
/// （マージ辞書より直下のキーが優先されるため、テーマを切り替えても上書きは保持される）。
/// スタイル類は色を DynamicResource で参照しているため、いずれの変更も UI 全体へ即時反映される。</summary>
public sealed class ThemeManager
{
    private const string AccentKey = "Accent";
    private const string AccentHoverKey = "AccentHover";
    private const string AccentFgKey = "AccentFg";
    private const string PanelKey = "Panel";
    private const string PaneHeaderBgKey = "PaneHeaderBg";
    private const string FgDimKey = "FgDim";
    private const string ActivityBarBgKey = "ActivityBarBg";
    private const string PaneGapKey = "PaneGap";

    private AppTheme _theme = AppTheme.Dark;
    private CustomTheme? _userTheme;
    private string? _accent;

    /// <summary>いま当たっている配色が明色か。テーマ切替に追随しない外部コントロール（TSV グリッド・
    /// Excel・Markdown 表の編集窓など）へ明暗どちらの配色を渡すかはこれで決める。同梱テーマなら
    /// <see cref="AppThemeExtensions.IsLight"/>、自分のテーマならその背景の明るさ。</summary>
    public static bool IsLightActive { get; private set; }

    /// <summary>コード側で組んだパレット辞書（自分のテーマ）。差し替えるときに目印にする。</summary>
    private static ResourceDictionary? _builtPalette;

    /// <summary>テーマとアクセントをまとめて適用する（起動時に使用）。</summary>
    public void Apply(AppTheme theme, string? accentColor)
    {
        _theme = theme;
        _accent = accentColor;
        ApplyPalette(theme);
        ApplyAccent(accentColor);
    }

    /// <summary>自分のテーマ（アプリの画面の <see cref="CustomTheme"/>）を当てる。見つからない（ファイルを消した・読めない）
    /// ときは <paramref name="fallback"/> の同梱テーマで開く（起動時に画面が出ないまま落ちるのを防ぐ）。</summary>
    public void Apply(CustomTheme? userTheme, AppTheme fallback, string? accentColor)
    {
        _accent = accentColor;
        if (userTheme is null) { Apply(fallback, accentColor); return; }
        _theme = fallback;
        ApplyUserTheme(userTheme);
    }

    /// <summary>テーマ（パレット）だけを切り替える。現在のアクセント上書きは維持する。</summary>
    public void ApplyTheme(AppTheme theme)
    {
        _theme = theme;
        _userTheme = null;
        ApplyPalette(theme);
        ApplyAccent(_accent);   // パレット差し替え後も上書きを保つ
    }

    /// <summary>自分のテーマへ切り替える（保存し直したときもこれで当て直す）。アクセント上書きは維持する。</summary>
    public void ApplyUserTheme(CustomTheme theme)
    {
        _userTheme = theme;
        IsLightActive = theme.IsLight;
        ViewModels.FileIcons.UseLightPalette = theme.IsLight;

        var dict = new ResourceDictionary();
        foreach (var (key, color) in AppPaletteBuilder.Build(theme))
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            dict[key] = brush;
        }
        ReplacePalette(dict);
        _builtPalette = dict;
        ApplyAccent(_accent);
    }

    /// <summary>アクセントカラーだけを切り替える。null/空ならテーマ既定へ戻す。</summary>
    public void ApplyAccentColor(string? accentColor)
    {
        _accent = accentColor;
        ApplyAccent(accentColor);
    }

    private static void ApplyPalette(AppTheme theme)
    {
        // ファイル種別アイコンは DynamicResource を経由しない（描画済みの DrawingImage なので）ため、
        // 明暗どちらの配色を使うかをここで教える。切り替わった場合はツリー側が引き直す。
        ViewModels.FileIcons.UseLightPalette = theme.IsLight();
        IsLightActive = theme.IsLight();

        var app = Application.Current;
        if (app is null) return;

        var dict = LoadPalette(theme);
        // 対応するパレットが見つからない（列挙子追加漏れ・設定ファイル破損など）場合は
        // 既定の Dark へフォールバックし、起動時に画面が出ないまま落ちるのを防ぐ。
        if (dict is null && theme != AppTheme.Dark)
            dict = LoadPalette(AppTheme.Dark);
        if (dict is null) return;
        ReplacePalette(dict);
        _builtPalette = null;
    }

    /// <summary>マージ辞書のパレットを差し替える。同梱テーマは Source（Palette.*.xaml）で、自分のテーマは
    /// コードで組んだ辞書そのもので見分ける。</summary>
    private static void ReplacePalette(ResourceDictionary dict)
    {
        var app = Application.Current;
        if (app is null) return;
        var merged = app.Resources.MergedDictionaries;
        var existing = merged.FirstOrDefault(d =>
            ReferenceEquals(d, _builtPalette)
            || d.Source is { } s && s.OriginalString.Contains("Palette.", StringComparison.OrdinalIgnoreCase));

        if (existing is not null)
            merged[merged.IndexOf(existing)] = dict;   // パレットは Controls.xaml より前に保つ
        else
            merged.Insert(0, dict);
    }

    /// <summary>パレット辞書を読み込む。リソースが存在しない場合は null を返す（例外は投げない）。</summary>
    private static ResourceDictionary? LoadPalette(AppTheme theme)
    {
        try
        {
            return new ResourceDictionary
            {
                Source = new Uri($"Themes/Palette.{theme}.xaml", UriKind.Relative)
            };
        }
        catch
        {
            return null;
        }
    }

    private static void ApplyAccent(string? accentColor)
    {
        var app = Application.Current;
        if (app is null) return;
        var res = app.Resources;

        if (!TryParseColor(accentColor, out var color))
        {
            // 上書きを解除してパレット既定のアクセントを露出させる
            res.Remove(AccentKey);
            res.Remove(AccentHoverKey);
            res.Remove(AccentFgKey);
            // 文字色はパレット既定のアクセントからも同じ規則で作る（手書き値とカスタム指定で
            // 見え方が変わらないよう、規則を一本にする）。Remove 済みなのでマージ辞書側が引ける。
            if (res[AccentKey] is SolidColorBrush palette)
            {
                res[AccentFgKey] = new SolidColorBrush(AccentForeground(palette.Color));
                ApplyPaneHeader(res, palette.Color);
            }
            ApplyPaneGap(res);
            return;
        }

        res[AccentKey] = new SolidColorBrush(color);
        res[AccentHoverKey] = new SolidColorBrush(Lighten(color, 0.18));
        res[AccentFgKey] = new SolidColorBrush(AccentForeground(color));
        ApplyPaneHeader(res, color);
        ApplyPaneGap(res);
    }

    /// <summary>板（ペイン・サイドバー）どうしのすき間の色を、いまのパレットの Panel と ActivityBarBg から作る。
    /// すき間は地（ActivityBarBg）の色のままだと、半分以上のテーマで板とのコントラストが 1.12〜1.17 しかなく、
    /// 区切りに見えなかった（2026-12-23）。→ <see cref="PaneGapTint"/></summary>
    private static void ApplyPaneGap(ResourceDictionary res)
    {
        res.Remove(PaneGapKey);
        if (res[PanelKey] is SolidColorBrush panel && res[ActivityBarBgKey] is SolidColorBrush ground)
        {
            var brush = new SolidColorBrush(PaneGapTint(panel.Color, ground.Color));
            brush.Freeze();
            res[PaneGapKey] = brush;
        }
    }

    /// <summary>ペインヘッダー（と切り離し窓のタイトルバー）の帯を<b>テーマ自身の色</b>で塗る。
    /// パレットの PaneHeaderBg は灰色の一段持ち上げだけで、本体・ほかの chrome と同じ灰色の仲間に
    /// 見えて「どこが見出しか」が読めなかった。一方で利用者が選んだアクセント（臙脂など）を混ぜると、
    /// 帯が画面のあちこちで同じ色を叫び、焦点のあるペインの印も埋もれた。そこで帯にはパレットに書かれた
    /// テーマの Accent（Vesper なら琥珀、Tokyo Night なら青）を混ぜ、設定のアクセント上書きは使わない。
    /// パレット側の値は Application 無しで辞書だけ読む場面（テスト・デザイナ）の既定として残す。</summary>
    private static void ApplyPaneHeader(ResourceDictionary res, Color fallbackAccent)
    {
        res.Remove(PaneHeaderBgKey);   // 前回の上書きを外してからパレットの Panel を引く
        if (res[PanelKey] is SolidColorBrush panel)
            res[PaneHeaderBgKey] = new SolidColorBrush(PaneHeaderTint(
                panel.Color, PaletteAccent(res) ?? fallbackAccent, (res[FgDimKey] as SolidColorBrush)?.Color));
    }

    /// <summary>いま当たっているパレット（同梱の Palette.*.xaml か、自分のテーマで組んだ辞書）に書かれた
    /// Accent。Application.Resources 直下のアクセント上書きは見ない。</summary>
    private static Color? PaletteAccent(ResourceDictionary res)
    {
        var palette = res.MergedDictionaries.FirstOrDefault(d =>
            ReferenceEquals(d, _builtPalette)
            || d.Source is { } s && s.OriginalString.Contains("Palette.", StringComparison.OrdinalIgnoreCase));
        return palette?[AccentKey] is SolidColorBrush b ? b.Color : null;
    }

    /// <summary>帯の目標コントラスト（Panel との比）。暗色テーマ。灰色の持ち上げ（1.18 前後）よりはっきり強くし、
    /// テーマの色味と合わせて見出しだと一目で分かる量（見比べで「強め」を選んだ値, 2026-12-23）。</summary>
    public const double PaneHeaderContrast = 1.45;

    /// <summary>明色テーマの帯の目標コントラスト。明色は同じ比でも暗色より重く見えるので一段控える。</summary>
    public const double PaneHeaderContrastLight = 1.30;

    /// <summary>帯の上の FgDim（見出しの文字）に残すコントラストの下限。</summary>
    public const double PaneHeaderMinTextContrast = 2.8;

    /// <summary>Panel をアクセントへ寄せた帯の色。寄せる割合は固定にせず、Panel とのコントラストが
    /// <see cref="PaneHeaderContrast"/> に届く最小の量を探す（アクセントの明暗に関わらず同じ強さに見せる）。
    /// 向きは ActivityBarBg と同じ規則——暗色テーマは明るく、明色テーマは暗く——で、アクセントへ寄せても
    /// 逆向きになる・届かない（Panel に近い明るさのアクセント）ときは白／黒へ足して確保する。
    /// 帯に載る見出しの文字は FgDim なので、<paramref name="dimText"/> を渡すと帯の強さをその文字が
    /// <see cref="PaneHeaderMinTextContrast"/> を切らない所で頭打ちにする（Solarized Dark のように
    /// 本体の上でも FgDim が弱いテーマで、帯を持ち上げた分だけ見出しが沈むのを防ぐ）。</summary>
    public static Color PaneHeaderTint(Color panel, Color accent, Color? dimText = null)
    {
        var dark = Luminance(panel) < 0.18;
        var target = dark ? PaneHeaderContrast : PaneHeaderContrastLight;
        if (dimText is { } dim)
            target = Math.Max(1.15, Math.Min(target, Contrast(panel, dim) / PaneHeaderMinTextContrast));
        bool Ok(Color c) => (Luminance(c) > Luminance(panel)) == dark && Contrast(panel, c) >= target;
        // 帯の上の FgDim が本体の上で読めていた量をほぼ保つ下限。比の割り算（上の target の頭打ち）は近似なので、
        // 濃くしていく途中で実際に測り、割る手前で止める（Nord で 2.79 まで沈んだ）。
        var textFloor = dimText is { } d0
            ? Math.Max(Math.Min(Contrast(panel, d0) * 0.7, 3.0), Math.Min(PaneHeaderMinTextContrast, Contrast(panel, d0) * 0.85))
            : 0;
        bool TextOk(Color c) => dimText is not { } d1 || Contrast(c, d1) >= textFloor;

        Color tint = panel;
        for (var t = 0.005; t <= 0.60001; t += 0.005)
        {
            var next = Mix(panel, accent, t);
            if (!TextOk(next) && t > 0.005) return tint;
            tint = next;
            if (Ok(tint)) return tint;
        }

        // アクセントが Panel と同じ明るさ寄り（暗色テーマに濃紺など）。色味は保ったまま明暗を足す。
        var edge = dark ? Colors.White : Colors.Black;
        tint = Mix(panel, accent, 0.30);
        for (var i = 0; i < 200 && !Ok(tint); i++)
        {
            var next = Mix(tint, edge, 0.01);
            if (!TextOk(next) && TextOk(tint)) break;   // 文字が沈む手前で止める（ここも上と同じ下限）
            tint = next;
        }
        return tint;
    }

    /// <summary>すき間の目標コントラスト（Panel との比）。暗色テーマ。同梱の Dark（1.40）で区切りがはっきり読めていた量。</summary>
    public const double PaneGapContrast = 1.35;

    /// <summary>明色テーマのすき間の目標コントラスト。明色は同じ比でも重く見えるので一段控える。</summary>
    public const double PaneGapContrastLight = 1.25;

    /// <summary>すき間の色。地（ActivityBarBg）が板と十分に違えば地のまま。足りなければ地を板から離れる向き
    /// （板より明るい地は白へ、暗い地は黒へ）へ、目標のコントラストに届くまで寄せる。色味は地のものを保つので、
    /// アクセントの色味で塗るペインヘッダーの帯とは見分けがつく。その向きでは届かない（黒い板の上に暗い地）
    /// ときは、板から逆向きに作る。</summary>
    public static Color PaneGapTint(Color panel, Color ground)
    {
        var dark = Luminance(panel) < 0.18;
        var target = dark ? PaneGapContrast : PaneGapContrastLight;
        if (Contrast(panel, ground) >= target) return ground;

        Color Push(Color from, Color edge)
        {
            var c = from;
            for (var i = 0; i < 100 && Contrast(panel, c) < target; i++)
                c = Mix(from, edge, (i + 1) / 100.0);
            return c;
        }

        var lighter = Luminance(ground) >= Luminance(panel);
        var gap = Push(ground, lighter ? Colors.White : Colors.Black);
        if (Contrast(panel, gap) >= target) return gap;
        return Push(panel, lighter ? Colors.Black : Colors.White);
    }

    private static Color Mix(Color a, Color b, double t)
    {
        byte M(byte x, byte y) => (byte)Math.Clamp(Math.Round(x + (y - x) * t), 0, 255);
        return Color.FromRgb(M(a.R, b.R), M(a.G, b.G), M(a.B, b.B));
    }

    /// <summary>指定文字列が有効なカラー指定（"#RRGGBB" 等）かどうか。</summary>
    public static bool IsValidColor(string? hex) => TryParseColor(hex, out _);

    private static bool TryParseColor(string? hex, out Color color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(hex)) return false;
        try
        {
            if (ColorConverter.ConvertFromString(hex.Trim()) is Color c) { color = c; return true; }
        }
        catch { /* 不正な文字列は上書きしない */ }
        return false;
    }

    /// <summary>白へ向けて <paramref name="amount"/>（0..1）の割合でブレンドする。</summary>
    private static Color Lighten(Color c, double amount)
    {
        byte Mix(byte v) => (byte)Math.Clamp(v + (255 - v) * amount, 0, 255);
        return Color.FromRgb(Mix(c.R), Mix(c.G), Mix(c.B));
    }

    /// <summary>アクセント背景の上に載せる文字色を作る。純白／純黒はアクセントから浮くため、
    /// 同じ色相のごく濃い色／ごく淡い色（彩度は抑える）を候補にし、コントラスト比の高い方を採る。
    /// <see cref="MinContrast"/> に届かない場合だけ、明度を白か黒へ寄せて確保する。</summary>
    public static Color AccentForeground(Color accent)
    {
        var (h, s, _) = ToHsl(accent);

        // 濃い側は彩度をしっかり残して色味を出す（0.40/0.12 では黒に近すぎて色が乏しかった）。
        // 淡い側は同じだけ彩度を上げると濁るので控えめにする。
        var dark = Pull(h, Math.Min(s, 0.55), 0.16, accent, toward: 0.0);
        var light = Pull(h, Math.Min(s, 0.28), 0.94, accent, toward: 1.0);
        return Contrast(accent, dark) >= Contrast(accent, light) ? dark : light;
    }

    /// <summary>読める明暗差になるまで明度を <paramref name="toward"/>（0=黒 / 1=白）へ寄せる。
    /// 中間色のアクセントでは端まで寄せても届かないことがあるので、その場合は端の色を返す。</summary>
    private static Color Pull(double h, double s, double l, Color accent, double toward)
    {
        var color = FromHsl(h, s, l);
        for (var i = 0; i < 24 && Contrast(accent, color) < MinContrast; i++)
        {
            l += (toward - l) * 0.25;
            color = FromHsl(h, s, l);
        }
        return color;
    }

    /// <summary>本文として読める下限（WCAG 2.x の AA、通常サイズ）。</summary>
    private const double MinContrast = 4.5;

    /// <summary>WCAG 2.x の相対輝度によるコントラスト比（1.0〜21.0）。</summary>
    public static double Contrast(Color a, Color b)
    {
        var (l1, l2) = (Luminance(a), Luminance(b));
        if (l2 > l1) (l1, l2) = (l2, l1);
        return (l1 + 0.05) / (l2 + 0.05);
    }

    private static double Luminance(Color c)
    {
        static double Channel(byte v)
        {
            var s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
    }

    private static (double H, double S, double L) ToHsl(Color c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
        var l = (max + min) / 2;
        if (Math.Abs(max - min) < 1e-9) return (0, 0, l);

        var d = max - min;
        var s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
        var h = max == r ? (g - b) / d + (g < b ? 6 : 0)
              : max == g ? (b - r) / d + 2
              :            (r - g) / d + 4;
        return (h * 60, s, l);
    }

    private static Color FromHsl(double h, double s, double l)
    {
        l = Math.Clamp(l, 0, 1);
        if (s <= 0) return Gray(l);

        var c = (1 - Math.Abs(2 * l - 1)) * s;
        var x = c * (1 - Math.Abs(h / 60 % 2 - 1));
        var m = l - c / 2;
        var (r, g, b) = (h / 60) switch
        {
            < 1 => (c, x, 0.0),
            < 2 => (x, c, 0.0),
            < 3 => (0.0, c, x),
            < 4 => (0.0, x, c),
            < 5 => (x, 0.0, c),
            _   => (c, 0.0, x),
        };
        return Color.FromRgb(Byte(r + m), Byte(g + m), Byte(b + m));

        static Color Gray(double v) => Color.FromRgb(Byte(v), Byte(v), Byte(v));
        static byte Byte(double v) => (byte)Math.Clamp(Math.Round(v * 255), 0, 255);
    }
}
