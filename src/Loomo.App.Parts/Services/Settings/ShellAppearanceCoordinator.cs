using sk0ya.Loomo.Services.Languages;

namespace sk0ya.Loomo.App.Services;

/// <summary>エディタとターミナルへの設定・テーマ適用を一元管理する。</summary>
public sealed class ShellAppearanceCoordinator
{
    private readonly LoomoSettings _settings;
    private readonly Func<Color> _accentColor;

    public ShellAppearanceCoordinator(LoomoSettings settings, Func<Color> accentColor)
    {
        _settings = settings;
        _accentColor = accentColor;
    }

    public void ApplyEditorOptions(VimEditorControl control)
    {
        var settings = _settings.Editor;
        control.Engine.Options.HighlightWhitespace = settings.HighlightWhitespace;
        control.InvalidateVisual();
        SetOption(control, "number", settings.ShowLineNumbers);
        SetOption(control, "relativenumber", settings.RelativeLineNumbers);
        SetOption(control, "cursorline", settings.HighlightCurrentLine);
        SetOption(control, "wrap", settings.WordWrap);
        SetOption(control, "minimap", settings.ShowMinimap);
        SetOption(control, "indentguides", settings.ShowIndentGuides);
        SetOption(control, "pairs", settings.AutoClosePairs);
        // 連動編集（タグ名の開き/閉じを同時に書き換える）。未対応の Editor では set が黙って無視される。
        SetOption(control, "linkedediting", settings.LinkedEditing);
        SetOption(control, "inlayhints", settings.ShowInlayHints);
        control.ShowCaretLineBlame = settings.ShowCaretLineBlame;
        SetOption(control, "inlinesuggest", settings.InlineSuggest);
        SetOption(control, "stickylines", settings.StickyLines);
        SetOption(control, "breadcrumb", settings.ShowBreadcrumb);
        SetOption(control, "yankhighlight", settings.YankHighlight);
        SetOption(control, "rainbowbrackets", settings.RainbowBrackets);
        SetOption(control, "scrollanimation", settings.SmoothScrolling);
        control.SetTabWidth(settings.TabWidth, settings.UseSpacesForTab);
        control.ImagePasteOptions = new Editor.Core.Editing.ImagePasteOptions
        {
            Directory = settings.ImagePasteDirectory,
            FileName = settings.ImagePasteFileName,
            AltText = settings.ImagePasteAltText
        };
    }

    /// <summary>C# ファイルを読み込んだ<b>その場で</b> using 節を閉じる。
    ///
    /// <para>以前は LSP の foldingRange が <c>FoldManager</c> へ現れるのを 100ms 間隔・最大10秒
    /// 待っていた。待てば当然、本文が読めるようになった後で畳まれて文字が動く——しかも実測で
    /// Roslyn は using 節を範囲として返さないことがあり、その 10 秒は空振りに終わる。
    /// using の固まりは文字を見れば分かるので、サーバーを待たずにここで閉じる。
    /// 呼び出し元は <c>LoadFile</c> の直後（同じ UI スレッドの同じ間）なので、
    /// <b>最初の描画からもう閉じている</b>。</para></summary>
    public void ApplyUsingFoldingOnOpen(VimEditorControl control)
    {
        if (!_settings.Editor.CollapseUsingsOnOpen
            || !string.Equals(Path.GetExtension(control.FilePath), ".cs", StringComparison.OrdinalIgnoreCase))
            return;

        var usingRanges = CSharpUsingFoldMatcher.Find(control.Text);
        if (usingRanges.Count == 0) return;

        CloseUsingRanges(control.Engine.CurrentBuffer.Folds, usingRanges);

        // FoldManager は Core の状態なので、既存の OptionsChanged 経路で Canvas へ再描画を通知する。
        control.ExecuteCommand($"set {(control.Engine.Options.Number ? "" : "no")}number");
    }

    internal static void CloseUsingRanges(
        Editor.Core.Folds.FoldManager folds,
        IReadOnlyList<Editor.Core.Lsp.LspFoldingRange> usingRanges)
    {
        foreach (var range in usingRanges)
        {
            // 範囲がまだ無ければ作る（作った時点で閉じている・以後サーバーの範囲では消えない）。
            folds.CreateFold(range.StartLine, range.EndLine);
            // ただし CreateFold は既存の範囲と重なると何もしない。namespace X { using …; } のように
            // using が他の範囲の内側に居ると作られず、そのまま CloseFold(先頭行) を呼べば閉じるのは
            // その行の最内フォールド＝namespace そのもの——頼んでいないのにファイルが丸ごと畳まれる。
            // 読み込み直後は Folds が空なので出ないが、設定の再適用（ApplyEditorSettingsToOpenEditorTabs）は
            // foldingRange が届いたあとの既存タブに掛かる。閉じるのは、その行の最内フォールドが
            // using の固まりそのものだったときだけ。畳めないなら畳まない＝他人の範囲には触らない。
            if (folds.FindFoldAt(range.StartLine) is { } fold
                && fold.StartLine == range.StartLine && fold.EndLine == range.EndLine
                && !fold.IsClosed)
                folds.CloseFold(range.StartLine);
        }
    }

    public void ApplyEditorAppearance(VimEditorControl control)
    {
        control.SetTheme(BuildEditorTheme());
        var appearance = _settings.Appearance;
        if (!string.IsNullOrWhiteSpace(appearance.EditorFontFamily))
            control.EditorFontFamily = appearance.EditorFontFamily;
        if (appearance.EditorFontSize > 0)
            control.EditorFontSize = appearance.EditorFontSize;
    }

    public void ApplyTerminalAppearance(TerminalTabView view)
    {
        var appearance = _settings.Appearance;
        view.SetColorTheme(BuildTerminalColorTheme(appearance.TerminalTheme));
        var family = string.IsNullOrWhiteSpace(appearance.TerminalFontFamily)
            ? view.FontFamilyName : appearance.TerminalFontFamily;
        var size = appearance.TerminalFontSize > 0 ? appearance.TerminalFontSize : view.TerminalFontSize;
        view.SetFont(family, size);
        view.SetFontLigaturesEnabled(appearance.TerminalFontLigatures);
        view.ShowLineTimeOnHover = appearance.TerminalLineTimeOnHover;
    }

    internal EditorTheme BuildEditorTheme()
    {
        var accent = _accentColor();
        var selection = new SolidColorBrush(Color.FromArgb(0x99, accent.R, accent.G, accent.B));
        var baseTheme = ResolveEditorTheme(_settings.Appearance.EditorTheme);
        var clone = new EditorTheme();
        foreach (var property in typeof(EditorTheme).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!property.CanRead || !property.CanWrite)
                continue;
            property.SetValue(clone,
                property.Name == nameof(EditorTheme.SelectionBg) ? selection : property.GetValue(baseTheme));
        }
        return clone;
    }

    /// <summary>保存名から配色を解決する。ライブラリ内蔵のプリセットを先に見て、無ければ Loomo 側で定義した
    /// <see cref="EditorThemePresets"/>（Monokai・明色系など）を探し、どちらにも無ければ既定の Dracula。</summary>
    internal static EditorTheme ResolveEditorTheme(string? name) => name?.Trim().ToLowerInvariant() switch
    {
        "dark" => EditorTheme.Dark, "nord" => EditorTheme.Nord,
        "tokyonight" => EditorTheme.TokyoNight, "onedark" => EditorTheme.OneDark,
        var other when UserThemes.TryGet(CustomThemeKind.Editor, other) is { } user => EditorThemePresets.FromCustom(user),
        var other => EditorThemePresets.TryGet(other) ?? EditorTheme.Dracula,
    };

    private static void SetOption(VimEditorControl control, string name, bool value)
        => control.ExecuteCommand($"set {(value ? "" : "no")}{name}");

    internal static TerminalColorTheme BuildTerminalColorTheme(string? name) =>
        UserThemes.TryGet(CustomThemeKind.Terminal, name) is { } user ? FromCustom(user) : BuildBuiltInTerminalColorTheme(name);

    /// <summary>自分のターミナルのテーマ → 配色。ANSI の 16 色は欄の並び（黒・赤・緑・黄・青・紫・水色・白 → 明るい版）どおり。</summary>
    private static TerminalColorTheme FromCustom(CustomTheme t) => TerminalUserCache.GetValue(t, x =>
    {
        var selection = x["selection"];
        return new TerminalColorTheme(x["foreground"], x["background"], ThemeSchemas.AnsiKeys.Select(k => x[k]).ToArray(), x["cursor"],
            Color.FromArgb(x.IsLight ? (byte)0xFF : (byte)0xDD, selection.R, selection.G, selection.B));
    });

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<CustomTheme, TerminalColorTheme> TerminalUserCache = new();

    private static TerminalColorTheme BuildBuiltInTerminalColorTheme(string? name) => name?.Trim().ToLowerInvariant() switch
    {
        "light" => MakeTerminalTheme("#1F1F1F", "#FFFFFF", LightAnsiPalette, "#1F1F1F", "#FFADD1FF"),
        "dracula" => MakeTerminalTheme("#F8F8F2", "#282A36", DraculaAnsiPalette, "#F8F8F0", "#DD5A5E7A"),
        "nord" => MakeTerminalTheme("#D8DEE9", "#2E3440", NordAnsiPalette, "#D8DEE9", "#DD4C566A"),
        "solarizeddark" => MakeTerminalTheme("#93A1A1", "#002B36", SolarizedDarkAnsiPalette, "#93A1A1", "#EE15687F"),
        "tokyonight" => MakeTerminalTheme("#C0CAF5", "#1A1B26", TokyoNightAnsiPalette, "#C0CAF5", "#DD33467C"),
        "onedark" => MakeTerminalTheme("#ABB2BF", "#282C34", OneDarkAnsiPalette, "#61AFEF", "#DD3B5273"),
        "monokai" => MakeTerminalTheme("#F8F8F2", "#272822", MonokaiAnsiPalette, "#F8F8F0", "#DD57564A"),
        "gruvboxdark" => MakeTerminalTheme("#EBDBB2", "#282828", GruvboxDarkAnsiPalette, "#FABD2F", "#DD665C54"),
        "catppuccinmocha" => MakeTerminalTheme("#CDD6F4", "#1E1E2E", CatppuccinMochaAnsiPalette, "#F5E0DC", "#DD45475A"),
        "kanagawa" => MakeTerminalTheme("#DCD7BA", "#1F1F28", KanagawaAnsiPalette, "#C8C093", "#DD2D4F67"),
        "rosepine" => MakeTerminalTheme("#E0DEF4", "#191724", RosePineAnsiPalette, "#E0DEF4", "#DD403D52"),
        "everforestdark" => MakeTerminalTheme("#D3C6AA", "#2D353B", EverforestDarkAnsiPalette, "#D3C6AA", "#DD475258"),
        "nightowl" => MakeTerminalTheme("#D6DEEB", "#011627", NightOwlAnsiPalette, "#80A4C2", "#DD1D3B53"),
        "ayudark" => MakeTerminalTheme("#BFBDB6", "#0B0E14", AyuDarkAnsiPalette, "#E6B450", "#DD1F3A52"),
        "solarizedlight" => MakeTerminalTheme("#586E75", "#FDF6E3", SolarizedLightAnsiPalette, "#586E75", "#FFCFE3EF"),
        "catppuccinlatte" => MakeTerminalTheme("#4C4F69", "#EFF1F5", CatppuccinLatteAnsiPalette, "#DC8A78", "#FFD3DBF5"),
        "rosepinedawn" => MakeTerminalTheme("#575279", "#FAF4ED", RosePineDawnAnsiPalette, "#575279", "#FFDFDAD9"),
        "gruvboxlight" => MakeTerminalTheme("#3C3836", "#FBF1C7", GruvboxLightAnsiPalette, "#3C3836", "#FFDCC79A"),
        "onelight" => MakeTerminalTheme("#383A42", "#FAFAFA", OneLightAnsiPalette, "#4078F2", "#FFD7E4FB"),
        "githubdark" => MakeTerminalTheme("#E6EDF3", "#0D1117", GitHubDarkAnsiPalette, "#2F81F7", "#DD264F78"),
        "catppuccinfrappe" => MakeTerminalTheme("#C6D0F5", "#303446", CatppuccinFrappeAnsiPalette, "#F2D5CF", "#DD51576D"),
        "catppuccinmacchiato" => MakeTerminalTheme("#CAD3F5", "#24273A", CatppuccinMacchiatoAnsiPalette, "#F4DBD6", "#DD494D64"),
        "kanagawadragon" => MakeTerminalTheme("#C5C9C5", "#181616", KanagawaDragonAnsiPalette, "#C8C093", "#DD2D4F67"),
        "palenight" => MakeTerminalTheme("#BFC7D5", "#292D3E", PalenightAnsiPalette, "#FFCC00", "#DD444267"),
        "oxocarbon" => MakeTerminalTheme("#F2F4F8", "#161616", OxocarbonAnsiPalette, "#F2F4F8", "#DD393939"),
        "poimandres" => MakeTerminalTheme("#A6ACCD", "#1B1E28", PoimandresAnsiPalette, "#A6ACCD", "#DD303340"),
        "vesper" => MakeTerminalTheme("#FFFFFF", "#101010", VesperAnsiPalette, "#FFC799", "#DD343434"),
        "githublight" => MakeTerminalTheme("#1F2328", "#FFFFFF", GitHubLightAnsiPalette, "#0969DA", "#FFDDF4FF"),
        "tokyonightday" => MakeTerminalTheme("#3760BF", "#E1E2E7", TokyoNightDayAnsiPalette, "#3760BF", "#FFB7C1E3"),
        "everforestlight" => MakeTerminalTheme("#5C6A72", "#FDF6E3", EverforestLightAnsiPalette, "#5C6A72", "#FFE6E9C4"),
        "ayulight" => MakeTerminalTheme("#5C6166", "#F8F9FA", AyuLightAnsiPalette, "#FFAA33", "#FFD6E4F2"),
        "kanagawalotus" => MakeTerminalTheme("#545464", "#F2ECBC", KanagawaLotusAnsiPalette, "#43436C", "#FFC9CBD1"),
        "tokyonightstorm" => MakeTerminalTheme("#C0CAF5", "#24283B", TokyoNightStormAnsiPalette, "#7AA2F7", "#DD2E3C64"),
        "tokyonightmoon" => MakeTerminalTheme("#C8D3F5", "#222436", TokyoNightMoonAnsiPalette, "#82AAFF", "#DD2D3F76"),
        "rosepinemoon" => MakeTerminalTheme("#E0DEF4", "#232136", RosePineMoonAnsiPalette, "#C4A7E7", "#DD393552"),
        "ayumirage" => MakeTerminalTheme("#CCCAC2", "#1F2430", AyuMirageAnsiPalette, "#FFCC66", "#DD33415E"),
        "githubdarkdimmed" => MakeTerminalTheme("#ADBAC7", "#22272E", GitHubDarkDimmedAnsiPalette, "#539BF5", "#DD2B4266"),
        "gruvboxmaterial" => MakeTerminalTheme("#D4BE98", "#282828", GruvboxMaterialAnsiPalette, "#7DAEA3", "#DD45403D"),
        "nightfox" => MakeTerminalTheme("#CDCECF", "#192330", NightfoxAnsiPalette, "#719CD6", "#DD2B3B51"),
        "carbonfox" => MakeTerminalTheme("#F2F4F8", "#161616", CarbonfoxAnsiPalette, "#78A9FF", "#DD2A2A2A"),
        "duskfox" => MakeTerminalTheme("#E0DEF4", "#232136", DuskfoxAnsiPalette, "#569FBA", "#DD433C59"),
        "terafox" => MakeTerminalTheme("#E6EAEA", "#152528", TerafoxAnsiPalette, "#5A93AA", "#DD293E40"),
        "icebergdark" => MakeTerminalTheme("#C6C8D1", "#161821", IcebergDarkAnsiPalette, "#84A0C6", "#DD272C42"),
        "flexokidark" => MakeTerminalTheme("#CECDC3", "#100F0F", FlexokiDarkAnsiPalette, "#4385BE", "#DD282726"),
        "zenburn" => MakeTerminalTheme("#DCDCCC", "#3F3F3F", ZenburnAnsiPalette, "#8CD0D3", "#DD5F5F5F"),
        "melange" => MakeTerminalTheme("#ECE1D7", "#292522", MelangeAnsiPalette, "#E49B5D", "#DD4D453E"),
        "modusvivendi" => MakeTerminalTheme("#FFFFFF", "#000000", ModusVivendiAnsiPalette, "#2FAFFF", "#DD5A5A5A"),
        "synthwave84" => MakeTerminalTheme("#F0EFF1", "#262335", Synthwave84AnsiPalette, "#FF7EDB", "#DD463465"),
        "cobalt2" => MakeTerminalTheme("#FFFFFF", "#193549", Cobalt2AnsiPalette, "#FFC600", "#DD185294"),
        "horizon" => MakeTerminalTheme("#D5D8DA", "#1C1E26", HorizonAnsiPalette, "#E95678", "#DD3D4052"),
        "materialocean" => MakeTerminalTheme("#A6ACCD", "#0F111A", MaterialOceanAnsiPalette, "#84FFFF", "#DD2A2F45"),
        "andromeda" => MakeTerminalTheme("#D5CED9", "#23262E", AndromedaAnsiPalette, "#00E8C6", "#DD3D4352"),
        "sonokai" => MakeTerminalTheme("#E2E2E3", "#2C2E34", SonokaiAnsiPalette, "#76CCE0", "#DD3B3E48"),
        "tomorrownight" => MakeTerminalTheme("#C5C8C6", "#1D1F21", TomorrowNightAnsiPalette, "#81A2BE", "#DD373B41"),
        "dayfox" => MakeTerminalTheme("#3D2B5A", "#F6F2EE", DayfoxAnsiPalette, "#3D2B5A", "#FFE7D2BE"),
        "iceberglight" => MakeTerminalTheme("#33374C", "#E8E9EC", IcebergLightAnsiPalette, "#33374C", "#FFC9CDD7"),
        "flexokilight" => MakeTerminalTheme("#100F0F", "#FFFCF0", FlexokiLightAnsiPalette, "#100F0F", "#FFE6E4D9"),
        "modusoperandi" => MakeTerminalTheme("#000000", "#FFFFFF", ModusOperandiAnsiPalette, "#000000", "#FFBDBDBD"),
        "tomorrow" => MakeTerminalTheme("#4D4D4C", "#FFFFFF", TomorrowAnsiPalette, "#4D4D4C", "#FFD6D6D6"),
        "nightowllight" => MakeTerminalTheme("#403F53", "#FBFBFB", NightOwlLightAnsiPalette, "#403F53", "#FFE0E0E0"),
        "papercolorlight" => MakeTerminalTheme("#444444", "#EEEEEE", PaperColorLightAnsiPalette, "#444444", "#FFD0D0D0"),
        _ => MakeTerminalTheme("#D4D4D4", "#1E1E1E", DarkAnsiPalette, "#5FAFFF", "#DD2E5C8A"),
    };

    private static TerminalColorTheme MakeTerminalTheme(
        string foreground, string background, string[] palette, string cursor, string selection) =>
        new(ParseColor(foreground), ParseColor(background), palette.Select(ParseColor).ToArray(),
            ParseColor(cursor), ParseColor(selection));

    private static Color ParseColor(string hex) => (Color)ColorConverter.ConvertFromString(hex)!;

    private static readonly string[] GitHubDarkAnsiPalette =
    [
        "#484F58", "#FF7B72", "#3FB950", "#D29922", "#58A6FF", "#BC8CFF", "#39C5CF", "#B1BAC4",
        "#6E7681", "#FFA198", "#56D364", "#E3B341", "#79C0FF", "#D2A8FF", "#56D4DD", "#FFFFFF"
    ];
    private static readonly string[] CatppuccinFrappeAnsiPalette =
    [
        "#51576D", "#E78284", "#A6D189", "#E5C890", "#8CAAEE", "#F4B8E4", "#81C8BE", "#B5BFE2",
        "#626880", "#E78284", "#A6D189", "#E5C890", "#8CAAEE", "#F4B8E4", "#81C8BE", "#A5ADCE"
    ];
    private static readonly string[] CatppuccinMacchiatoAnsiPalette =
    [
        "#494D64", "#ED8796", "#A6DA95", "#EED49F", "#8AADF4", "#F5BDE6", "#8BD5CA", "#B8C0E0",
        "#5B6078", "#ED8796", "#A6DA95", "#EED49F", "#8AADF4", "#F5BDE6", "#8BD5CA", "#A5ADCB"
    ];
    private static readonly string[] KanagawaDragonAnsiPalette =
    [
        "#0D0C0C", "#C4746E", "#8A9A7B", "#C4B28A", "#8BA4B0", "#A292A3", "#8EA4A2", "#C8C093",
        "#A6A69C", "#E46876", "#87A987", "#E6C384", "#7FB4CA", "#938AA9", "#7AA89F", "#C5C9C5"
    ];
    private static readonly string[] PalenightAnsiPalette =
    [
        "#3A3F58", "#F07178", "#C3E88D", "#FFCB6B", "#82AAFF", "#C792EA", "#89DDFF", "#D0D0D0",
        "#676E95", "#FF8B92", "#DDFFA7", "#FFE585", "#9CC4FF", "#E1ACFF", "#A3F7FF", "#FFFFFF"
    ];
    private static readonly string[] OxocarbonAnsiPalette =
    [
        "#262626", "#EE5396", "#42BE65", "#F1C21B", "#33B1FF", "#BE95FF", "#3DDBD9", "#DDE1E6",
        "#525252", "#FF7EB6", "#6FDC8C", "#FDDC69", "#78A9FF", "#D4BBFF", "#08BDBA", "#FFFFFF"
    ];
    private static readonly string[] PoimandresAnsiPalette =
    [
        "#303340", "#D0679D", "#5DE4C7", "#FFFAC2", "#89DDFF", "#FCC5E9", "#ADD7FF", "#FFFFFF",
        "#A6ACCD", "#D0679D", "#5DE4C7", "#FFFAC2", "#ADD7FF", "#FAE4FC", "#89DDFF", "#FFFFFF"
    ];
    private static readonly string[] VesperAnsiPalette =
    [
        "#1C1C1C", "#FF8080", "#99FFE4", "#FFC799", "#AAC4E6", "#D4B8E6", "#99FFE4", "#C8C8C8",
        "#505050", "#FF9E9E", "#B8FFEC", "#FFD9B8", "#C4D8F0", "#E4CCF2", "#B8FFEC", "#FFFFFF"
    ];
    private static readonly string[] GitHubLightAnsiPalette =
    [
        "#24292F", "#CF222E", "#116329", "#4D2D00", "#0969DA", "#8250DF", "#1B7C83", "#6E7781",
        "#57606A", "#A40E26", "#1A7F37", "#633C01", "#218BFF", "#A475F9", "#3192AA", "#8C959F"
    ];
    private static readonly string[] TokyoNightDayAnsiPalette =
    [
        "#B4B5B9", "#F52A65", "#587539", "#8C6C3E", "#2E7DE9", "#9854F1", "#007197", "#6172B0",
        "#A1A6C5", "#F52A65", "#587539", "#8C6C3E", "#2E7DE9", "#9854F1", "#007197", "#3760BF"
    ];
    private static readonly string[] EverforestLightAnsiPalette =
    [
        "#5C6A72", "#F85552", "#8DA101", "#DFA000", "#3A94C5", "#DF69BA", "#35A77C", "#E0DCC7",
        "#829181", "#F85552", "#8DA101", "#DFA000", "#3A94C5", "#DF69BA", "#35A77C", "#F4F0D9"
    ];
    private static readonly string[] AyuLightAnsiPalette =
    [
        "#000000", "#EA6C73", "#86B300", "#F2AE49", "#399EE6", "#A37ACC", "#4CBF99", "#C7C7C7",
        "#686868", "#F07178", "#86B300", "#F2AE49", "#399EE6", "#A37ACC", "#4CBF99", "#D1D1D1"
    ];
    private static readonly string[] KanagawaLotusAnsiPalette =
    [
        "#1F1F28", "#C84053", "#6F894E", "#77713F", "#4D699B", "#B35B79", "#597B75", "#545464",
        "#8A8980", "#D7474B", "#6E915F", "#836F4A", "#6693BF", "#624C83", "#5E857A", "#43436C"
    ];
    private static readonly string[] TokyoNightStormAnsiPalette =
    [
        "#3B4261", "#F7768E", "#9ECE6A", "#E0AF68", "#7AA2F7", "#BB9AF7", "#7DCFFF", "#A9B2D9",
        "#565F89", "#F88B9F", "#ADD580", "#E5BB7F", "#8EB0F8", "#C5A9F8", "#90D6FF", "#C0CAF5"
    ];
    private static readonly string[] TokyoNightMoonAnsiPalette =
    [
        "#3B4261", "#FF757F", "#C3E88D", "#FFC777", "#82AAFF", "#C099FF", "#86E1FC", "#AFB9D8",
        "#636DA6", "#FF8A92", "#CCEB9E", "#FFCF8B", "#95B7FF", "#C9A8FF", "#98E6FC", "#C8D3F5"
    ];
    private static readonly string[] RosePineMoonAnsiPalette =
    [
        "#44415A", "#EB6F92", "#3E8FB0", "#F6C177", "#3E8FB0", "#C4A7E7", "#9CCFD8", "#C4C2D8",
        "#6E6A86", "#EE85A2", "#5BA0BC", "#F7CA8B", "#5BA0BC", "#CDB4EB", "#ABD6DE", "#E0DEF4"
    ];
    private static readonly string[] AyuMirageAnsiPalette =
    [
        "#343F4C", "#F28779", "#D5FF80", "#FFD173", "#73D0FF", "#DFBFFF", "#95E6CB", "#B2B1AC",
        "#707A8C", "#F4998D", "#DBFF93", "#FFD888", "#88D7FF", "#E4C9FF", "#A5EAD3", "#CCCAC2"
    ];
    private static readonly string[] GitHubDarkDimmedAnsiPalette =
    [
        "#444C56", "#F47067", "#57AB5A", "#C69026", "#539BF5", "#B083F0", "#39C5CF", "#98A4B0",
        "#768390", "#F6857E", "#70B873", "#CFA147", "#6DAAF6", "#BC96F2", "#57CED6", "#ADBAC7"
    ];
    private static readonly string[] GruvboxMaterialAnsiPalette =
    [
        "#504945", "#EA6962", "#A9B665", "#D8A657", "#7DAEA3", "#D3869B", "#89B482", "#BAA887",
        "#928374", "#ED807A", "#B6C17C", "#DEB370", "#90BAB1", "#DA98AA", "#9BBF95", "#D4BE98"
    ];
    private static readonly string[] NightfoxAnsiPalette =
    [
        "#39506D", "#C94F6D", "#81B29A", "#DBC074", "#719CD6", "#9D79D6", "#63CDCF", "#B2B4B7",
        "#738091", "#D16983", "#94BEA9", "#E0C989", "#86ABDC", "#AC8DDC", "#7AD4D6", "#CDCECF"
    ];
    private static readonly string[] CarbonfoxAnsiPalette =
    [
        "#3D3D3D", "#EE5396", "#25BE6A", "#08BDBA", "#78A9FF", "#BE95FF", "#33B1FF", "#D1D3D6",
        "#6E6F70", "#F16DA6", "#46C880", "#2DC7C4", "#8CB6FF", "#C8A5FF", "#52BDFF", "#F2F4F8"
    ];
    private static readonly string[] DuskfoxAnsiPalette =
    [
        "#4B4673", "#EB6F92", "#A3BE8C", "#F6C177", "#569FBA", "#C4A7E7", "#9CCFD8", "#C4C2D8",
        "#817C9C", "#EE85A2", "#B1C89D", "#F7CA8B", "#6FADC4", "#CDB4EB", "#ABD6DE", "#E0DEF4"
    ];
    private static readonly string[] TerafoxAnsiPalette =
    [
        "#254147", "#E85C51", "#7AA4A1", "#FDA47F", "#5A93AA", "#AD5C7C", "#A1CDD8", "#C7CCCD",
        "#6D7F8B", "#EB746B", "#8EB2AF", "#FDB292", "#73A3B7", "#B97490", "#AFD4DE", "#E6EAEA"
    ];
    private static readonly string[] IcebergDarkAnsiPalette =
    [
        "#2E3244", "#E27878", "#B4BE82", "#E2A478", "#84A0C6", "#A093C7", "#89B8C2", "#ACAEB7",
        "#6B7089", "#E68C8C", "#BFC895", "#E6B28C", "#96AECF", "#AEA3CF", "#9BC3CB", "#C6C8D1"
    ];
    private static readonly string[] FlexokiDarkAnsiPalette =
    [
        "#343331", "#D14D41", "#879A39", "#D0A215", "#4385BE", "#8B7EC8", "#3AA99F", "#B2B0A8",
        "#878580", "#D8685E", "#99A957", "#D7B038", "#5F97C8", "#9C91D0", "#58B6AD", "#CECDC3"
    ];
    private static readonly string[] ZenburnAnsiPalette =
    [
        "#4F4F4F", "#CC9393", "#7F9F7F", "#F0DFAF", "#8CD0D3", "#DC8CC3", "#93E0E3", "#C4C4B7",
        "#7F9F7F", "#D4A3A3", "#92AD92", "#F2E4BB", "#9DD7DA", "#E19DCC", "#A3E5E7", "#DCDCCC"
    ];
    private static readonly string[] MelangeAnsiPalette =
    [
        "#403A36", "#D47766", "#85B695", "#EBC06D", "#A3A9CE", "#CF9BC2", "#89B3B6", "#CFC5BC",
        "#867462", "#DA8B7D", "#97C1A5", "#EEC983", "#B1B6D5", "#D6AACB", "#9BBEC1", "#ECE1D7"
    ];
    private static readonly string[] ModusVivendiAnsiPalette =
    [
        "#535353", "#FF5F59", "#44BC44", "#D0BC00", "#2FAFFF", "#B6A0FF", "#00D3D0", "#D9D9D9",
        "#989898", "#FF7772", "#60C660", "#D7C626", "#4EBBFF", "#C1AEFF", "#26DAD7", "#FFFFFF"
    ];
    private static readonly string[] Synthwave84AnsiPalette =
    [
        "#34294F", "#FE4450", "#72F1B8", "#FEDE5D", "#03EDF9", "#FF7EDB", "#36F9F6", "#D2D0D5",
        "#848BBD", "#FE606A", "#87F3C3", "#FEE375", "#29F0FA", "#FF91E0", "#54FAF7", "#F0EFF1"
    ];
    private static readonly string[] Cobalt2AnsiPalette =
    [
        "#234E6D", "#FF628C", "#3AD900", "#FFC600", "#0088FF", "#FB94FF", "#80FCFF", "#DCE1E4",
        "#0088FF", "#FF7A9D", "#58DF26", "#FFCF26", "#269AFF", "#FCA4FF", "#93FCFF", "#FFFFFF"
    ];
    private static readonly string[] HorizonAnsiPalette =
    [
        "#2E303E", "#E95678", "#29D398", "#FAC29A", "#26BBD9", "#EE64AE", "#59E3E3", "#B9BCBF",
        "#6C6F93", "#EC6F8C", "#49DAA7", "#FBCBA9", "#47C5DF", "#F17BBA", "#72E7E7", "#D5D8DA"
    ];
    private static readonly string[] MaterialOceanAnsiPalette =
    [
        "#1F2233", "#F07178", "#C3E88D", "#FFCB6B", "#82AAFF", "#C792EA", "#89DDFF", "#8F95B2",
        "#717CB4", "#F2868C", "#CCEB9E", "#FFD381", "#95B7FF", "#CFA2ED", "#9BE2FF", "#A6ACCD"
    ];
    private static readonly string[] AndromedaAnsiPalette =
    [
        "#373941", "#EE5D43", "#96E072", "#FFE66D", "#7CB7FF", "#C74DED", "#00E8C6", "#BAB5BF",
        "#8A8C93", "#F1755F", "#A6E587", "#FFEA83", "#90C2FF", "#CF68F0", "#26EBCF", "#D5CED9"
    ];
    private static readonly string[] SonokaiAnsiPalette =
    [
        "#414550", "#FC5D7C", "#9ED072", "#E7C664", "#76CCE0", "#B39DF3", "#76CCE0", "#C7C7C9",
        "#7F8490", "#FC7590", "#ADD787", "#EBCF7B", "#8BD4E5", "#BEACF5", "#8BD4E5", "#E2E2E3"
    ];
    private static readonly string[] TomorrowNightAnsiPalette =
    [
        "#373B41", "#CC6666", "#B5BD68", "#F0C674", "#81A2BE", "#B294BB", "#8ABEB7", "#ACAFAD",
        "#969896", "#D47D7D", "#C0C77F", "#F2CF89", "#94B0C8", "#BEA4C5", "#9CC8C2", "#C5C8C6"
    ];
    private static readonly string[] DayfoxAnsiPalette =
    [
        "#3D2B5A", "#A5222F", "#396847", "#AC5402", "#2848A9", "#6E33CE", "#287980", "#C8C0C9",
        "#837A72", "#911E29", "#325C3E", "#974A02", "#233F95", "#612DB5", "#236A71", "#E0DADC"
    ];
    private static readonly string[] IcebergLightAnsiPalette =
    [
        "#33374C", "#CC517A", "#668E3D", "#C57339", "#2D539E", "#7759B4", "#3F83A6", "#BBBCC4",
        "#8389A3", "#B4476B", "#5A7D36", "#AD6532", "#28498B", "#694E9E", "#377392", "#D2D4D9"
    ];
    private static readonly string[] FlexokiLightAnsiPalette =
    [
        "#100F0F", "#AF3029", "#66800B", "#AD8301", "#205EA6", "#5E409D", "#24837B", "#C3C1B8",
        "#6F6E69", "#9A2A24", "#5A710A", "#987301", "#1C5392", "#53388A", "#20736C", "#E2E0D5"
    ];
    private static readonly string[] ModusOperandiAnsiPalette =
    [
        "#000000", "#A60000", "#006800", "#6F5500", "#0031A9", "#721045", "#005E8B", "#BFBFBF",
        "#595959", "#920000", "#005C00", "#624B00", "#002B95", "#640E3D", "#00537A", "#E0E0E0"
    ];
    private static readonly string[] TomorrowAnsiPalette =
    [
        "#4D4D4C", "#C82829", "#718C00", "#B08000", "#4271AE", "#8959A8", "#3E999F", "#D2D2D2",
        "#8E908C", "#B02324", "#637B00", "#9B7100", "#3A6399", "#794E94", "#37878C", "#EAEAEA"
    ];
    private static readonly string[] NightOwlLightAnsiPalette =
    [
        "#403F53", "#DE3D3B", "#08916A", "#B08800", "#4876D6", "#994CC3", "#0C969B", "#CCCCD1",
        "#989FB1", "#C33634", "#07805D", "#9B7800", "#3F68BC", "#8743AC", "#0B8488", "#E5E4E7"
    ];
    private static readonly string[] PaperColorLightAnsiPalette =
    [
        "#444444", "#AF0000", "#008700", "#AF8700", "#0087AF", "#8700AF", "#005F87", "#C4C4C4",
        "#878787", "#9A0000", "#007700", "#9A7700", "#00779A", "#77009A", "#005477", "#DADADA"
    ];
    private static readonly string[] DarkAnsiPalette =
    [
        "#0C0C0C", "#C50F1F", "#13A10E", "#C19C00", "#0037DA", "#881798", "#3A96DD", "#CCCCCC",
        "#9D9D9D", "#E74856", "#16C60C", "#F9F1A5", "#3B78FF", "#B4009E", "#61D6D6", "#F2F2F2"
    ];
    private static readonly string[] LightAnsiPalette =
    [
        "#000000", "#C50F1F", "#13A10E", "#B58900", "#0037DA", "#881798", "#3A96DD", "#777777",
        "#5A5A5A", "#A4262C", "#0E8016", "#986801", "#0037DA", "#A100A1", "#178C92", "#1F1F1F"
    ];
    private static readonly string[] DraculaAnsiPalette =
    [
        "#21222C", "#FF5555", "#50FA7B", "#F1FA8C", "#BD93F9", "#FF79C6", "#8BE9FD", "#F8F8F2",
        "#8A95C2", "#FF6E6E", "#69FF94", "#FFFFA5", "#D6ACFF", "#FF92DF", "#A4FFFF", "#FFFFFF"
    ];
    private static readonly string[] NordAnsiPalette =
    [
        "#3B4252", "#BF616A", "#A3BE8C", "#EBCB8B", "#81A1C1", "#B48EAD", "#88C0D0", "#E5E9F0",
        "#909FBB", "#BF616A", "#A3BE8C", "#EBCB8B", "#81A1C1", "#B48EAD", "#8FBCBB", "#ECEFF4"
    ];
    private static readonly string[] SolarizedDarkAnsiPalette =
    [
        "#073642", "#DC322F", "#859900", "#B58900", "#268BD2", "#D33682", "#2AA198", "#EEE8D5",
        "#839496", "#CB4B16", "#586E75", "#657B83", "#839496", "#6C71C4", "#93A1A1", "#FDF6E3"
    ];
    private static readonly string[] TokyoNightAnsiPalette =
    [
        "#15161E", "#F7768E", "#9ECE6A", "#E0AF68", "#7AA2F7", "#BB9AF7", "#7DCFFF", "#A9B1D6",
        "#414868", "#FF7A93", "#B9F27C", "#FF9E64", "#7DA6FF", "#BB9AF7", "#0DB9D7", "#C0CAF5"
    ];
    private static readonly string[] OneDarkAnsiPalette =
    [
        "#282C34", "#E06C75", "#98C379", "#E5C07B", "#61AFEF", "#C678DD", "#56B6C2", "#ABB2BF",
        "#5C6370", "#EF8A92", "#B2D89A", "#D19A66", "#82C4FF", "#D69BE6", "#7FD1DD", "#FFFFFF"
    ];
    private static readonly string[] MonokaiAnsiPalette =
    [
        "#272822", "#F92672", "#A6E22E", "#F4BF75", "#66D9EF", "#AE81FF", "#A1EFE4", "#F8F8F2",
        "#75715E", "#FF6188", "#BCE651", "#FFD866", "#8FE7F5", "#C4A0FF", "#BDF5EC", "#F9F8F5"
    ];
    private static readonly string[] GruvboxDarkAnsiPalette =
    [
        "#282828", "#CC241D", "#98971A", "#D79921", "#458588", "#B16286", "#689D6A", "#A89984",
        "#928374", "#FB4934", "#B8BB26", "#FABD2F", "#83A598", "#D3869B", "#8EC07C", "#EBDBB2"
    ];
    private static readonly string[] CatppuccinMochaAnsiPalette =
    [
        "#45475A", "#F38BA8", "#A6E3A1", "#F9E2AF", "#89B4FA", "#F5C2E7", "#94E2D5", "#BAC2DE",
        "#585B70", "#FFA0BB", "#B8ECB3", "#FFEEC2", "#A6C8FF", "#FFD4F0", "#A8EEE2", "#A6ADC8"
    ];
    private static readonly string[] KanagawaAnsiPalette =
    [
        "#090618", "#C34043", "#76946A", "#C0A36E", "#7E9CD8", "#957FB8", "#6A9589", "#C8C093",
        "#727169", "#E82424", "#98BB6C", "#E6C384", "#7FB4CA", "#938AA9", "#7AA89F", "#DCD7BA"
    ];
    private static readonly string[] RosePineAnsiPalette =
    [
        "#26233A", "#EB6F92", "#31748F", "#F6C177", "#9CCFD8", "#C4A7E7", "#EBBCBA", "#E0DEF4",
        "#6E6A86", "#FF8FAC", "#3E8FB0", "#FFD79A", "#B4E3EA", "#D6C0F0", "#F5D0CE", "#F0EEFF"
    ];
    private static readonly string[] EverforestDarkAnsiPalette =
    [
        "#343F44", "#E67E80", "#A7C080", "#DBBC7F", "#7FBBB3", "#D699B6", "#83C092", "#D3C6AA",
        "#859289", "#F08C8E", "#B8CE95", "#E5CB94", "#93C9C1", "#E1AAC4", "#95CDA2", "#E2D8C0"
    ];
    private static readonly string[] NightOwlAnsiPalette =
    [
        "#011627", "#EF5350", "#22DA6E", "#ADDB67", "#82AAFF", "#C792EA", "#21C7A8", "#D6DEEB",
        "#575656", "#FF6E67", "#5BFA9E", "#FFEB95", "#A6C4FF", "#DDB2FF", "#7FDBCA", "#FFFFFF"
    ];
    private static readonly string[] AyuDarkAnsiPalette =
    [
        "#1E232B", "#F07178", "#AAD94C", "#FFB454", "#59C2FF", "#D2A6FF", "#39BAE6", "#BFBDB6",
        "#6C7380", "#FF8A91", "#C4EE6E", "#FFD173", "#73B8FF", "#DFBFFF", "#95E6CB", "#FCFCFC"
    ];
    // 明色系ターミナル：白背景でも読めるよう暗色寄りの前景を使う。
    private static readonly string[] SolarizedLightAnsiPalette =
    [
        "#073642", "#DC322F", "#6D8A00", "#B58900", "#268BD2", "#D33682", "#2AA198", "#EEE8D5",
        "#002B36", "#CB4B16", "#586E75", "#657B83", "#1E6FA8", "#6C71C4", "#1F8A82", "#93A1A1"
    ];
    private static readonly string[] CatppuccinLatteAnsiPalette =
    [
        "#5C5F77", "#D20F39", "#40A02B", "#DF8E1D", "#1E66F5", "#EA76CB", "#179299", "#ACB0BE",
        "#6C6F85", "#B4082B", "#2F8020", "#B87415", "#1552CC", "#C25CA9", "#0F7379", "#8C90A1"
    ];
    private static readonly string[] RosePineDawnAnsiPalette =
    [
        "#575279", "#B4637A", "#286983", "#9A7414", "#56949F", "#907AA9", "#3E7B7F", "#9893A5",
        "#797593", "#A0576D", "#1F5E77", "#8A6612", "#4A8590", "#7F6B98", "#357071", "#6E6A86"
    ];
    private static readonly string[] GruvboxLightAnsiPalette =
    [
        "#3C3836", "#9D0006", "#79740E", "#B57614", "#076678", "#8F3F71", "#427B58", "#7C6F64",
        "#928374", "#CC241D", "#98971A", "#D79921", "#458588", "#B16286", "#689D6A", "#504945"
    ];
    private static readonly string[] OneLightAnsiPalette =
    [
        "#383A42", "#E45649", "#50A14F", "#C18401", "#4078F2", "#A626A4", "#0184BC", "#A0A1A7",
        "#696C77", "#CA1243", "#3F8A3E", "#986801", "#2C5FD0", "#8B1F8A", "#016C99", "#5C5F6B"
    ];
}
