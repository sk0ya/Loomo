namespace sk0ya.Loomo.App.Services;

/// <summary>エディタの配色プリセットのうち、ライブラリ（<see cref="EditorTheme"/> の静的プロパティ）が
/// 持っていないものを Loomo 側で定義する。<see cref="EditorTheme"/> は全プロパティが公開の init セッターを
/// 持つただのクラスなので、ライブラリの更新を待たずにテーマを増やせる。
///
/// 各テーマは「基準色（<see cref="Palette"/>）だけを列挙し、残りは派生させる」方式にする。ライブラリ内蔵
/// テーマのように50個近いブラシを1つずつ書き並べるとテーマ追加のたびに書き漏らしが出るため、行番号・
/// カレント行・インデントガイドなどの地味な色は背景と文字色の混色（<see cref="Mix"/>）で機械的に決める。
/// これにより明色系テーマ（Light / Solarized Light / Catppuccin Latte）でも自動で正しい方向へ寄る。
/// なお選択範囲（SelectionBg）は <see cref="ShellAppearanceCoordinator.BuildEditorTheme"/> がアクセント色で
/// 上書きするため、ここでの値は使われない。</summary>
internal static class EditorThemePresets
{
    /// <summary>名前（小文字化済み）に対応するプリセットを返す。無ければ null（＝ライブラリ側／既定に委ねる）。</summary>
    internal static EditorTheme? TryGet(string? name) => name?.Trim().ToLowerInvariant() switch
    {
        "solarizeddark" => SolarizedDark,
        "monokai" => Monokai,
        "gruvboxdark" => GruvboxDark,
        "catppuccinmocha" => CatppuccinMocha,
        "kanagawa" => Kanagawa,
        "rosepine" => RosePine,
        "everforestdark" => EverforestDark,
        "nightowl" => NightOwl,
        "ayudark" => AyuDark,
        "highcontrast" => HighContrast,
        "light" => Light,
        "solarizedlight" => SolarizedLight,
        "catppuccinlatte" => CatppuccinLatte,
        "rosepinedawn" => RosePineDawn,
        "gruvboxlight" => GruvboxLight,
        "onelight" => OneLight,
        "githubdark" => GitHubDark,
        "catppuccinfrappe" => CatppuccinFrappe,
        "catppuccinmacchiato" => CatppuccinMacchiato,
        "kanagawadragon" => KanagawaDragon,
        "palenight" => Palenight,
        "oxocarbon" => Oxocarbon,
        "poimandres" => Poimandres,
        "vesper" => Vesper,
        "githublight" => GitHubLight,
        "tokyonightday" => TokyoNightDay,
        "everforestlight" => EverforestLight,
        "ayulight" => AyuLight,
        "kanagawalotus" => KanagawaLotus,
        "tokyonightstorm" => TokyoNightStorm,
        "tokyonightmoon" => TokyoNightMoon,
        "rosepinemoon" => RosePineMoon,
        "ayumirage" => AyuMirage,
        "githubdarkdimmed" => GitHubDarkDimmed,
        "gruvboxmaterial" => GruvboxMaterial,
        "nightfox" => Nightfox,
        "carbonfox" => Carbonfox,
        "duskfox" => Duskfox,
        "terafox" => Terafox,
        "icebergdark" => IcebergDark,
        "flexokidark" => FlexokiDark,
        "zenburn" => Zenburn,
        "melange" => Melange,
        "modusvivendi" => ModusVivendi,
        "synthwave84" => Synthwave84,
        "cobalt2" => Cobalt2,
        "horizon" => Horizon,
        "materialocean" => MaterialOcean,
        "andromeda" => Andromeda,
        "sonokai" => Sonokai,
        "tomorrownight" => TomorrowNight,
        "dayfox" => Dayfox,
        "iceberglight" => IcebergLight,
        "flexokilight" => FlexokiLight,
        "modusoperandi" => ModusOperandi,
        "tomorrow" => Tomorrow,
        "nightowllight" => NightOwlLight,
        "papercolorlight" => PaperColorLight,
        _ => null,
    };

    /// <summary>プリセットの基準色。Dim は行番号・コメント、Accent はカーソル・関数名・ステータスバー、
    /// Red/Yellow/Green は診断・git差分・強調（検索/全角空白/行末空白）に使う。</summary>
    private sealed record Palette(
        string Bg, string Fg, string Dim, string Accent,
        string Keyword, string Str, string Number, string Type, string Attribute,
        string Red, string Yellow, string Green, string? Function = null);

    /// <summary>自分のエディタのテーマ（<see cref="CustomTheme"/>）から配色を作る。欄は <see cref="Palette"/> と一対一
    /// （<see cref="ThemeSchemas.Editor"/>）。保存し直すと別インスタンスになるので、同じインスタンスにだけ使い回す。</summary>
    internal static EditorTheme FromCustom(CustomTheme t) => UserCache.GetValue(t, x => Build(new Palette(
        Bg: x.Hex("background"), Fg: x.Hex("foreground"), Dim: x.Hex("comment"), Accent: x.Hex("accent"),
        Keyword: x.Hex("keyword"), Str: x.Hex("string"), Number: x.Hex("number"),
        Type: x.Hex("type"), Attribute: x.Hex("attribute"),
        Red: x.Hex("error"), Yellow: x.Hex("warning"), Green: x.Hex("added"),
        Function: x.Hex("function"))));

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<CustomTheme, EditorTheme> UserCache = new();

    private static readonly EditorTheme SolarizedDark = Build(new Palette(
        Bg: "#002B36", Fg: "#93A1A1", Dim: "#586E75", Accent: "#268BD2",
        Keyword: "#859900", Str: "#2AA198", Number: "#D33682", Type: "#B58900", Attribute: "#6C71C4",
        Red: "#DC322F", Yellow: "#B58900", Green: "#859900"));

    private static readonly EditorTheme Monokai = Build(new Palette(
        Bg: "#272822", Fg: "#F8F8F2", Dim: "#75715E", Accent: "#66D9EF",
        Keyword: "#F92672", Str: "#E6DB74", Number: "#AE81FF", Type: "#66D9EF", Attribute: "#A6E22E",
        Red: "#F92672", Yellow: "#E6DB74", Green: "#A6E22E"));

    private static readonly EditorTheme GruvboxDark = Build(new Palette(
        Bg: "#282828", Fg: "#EBDBB2", Dim: "#928374", Accent: "#83A598",
        Keyword: "#FB4934", Str: "#B8BB26", Number: "#D3869B", Type: "#FABD2F", Attribute: "#8EC07C",
        Red: "#FB4934", Yellow: "#FABD2F", Green: "#B8BB26"));

    private static readonly EditorTheme CatppuccinMocha = Build(new Palette(
        Bg: "#1E1E2E", Fg: "#CDD6F4", Dim: "#6C7086", Accent: "#89B4FA",
        Keyword: "#CBA6F7", Str: "#A6E3A1", Number: "#FAB387", Type: "#F9E2AF", Attribute: "#89DCEB",
        Red: "#F38BA8", Yellow: "#F9E2AF", Green: "#A6E3A1"));

    private static readonly EditorTheme Kanagawa = Build(new Palette(
        Bg: "#1F1F28", Fg: "#DCD7BA", Dim: "#9C9A8E", Accent: "#7E9CD8",
        Keyword: "#957FB8", Str: "#98BB6C", Number: "#D27E99", Type: "#7AA89F", Attribute: "#7FB4CA",
        Red: "#E46876", Yellow: "#C0A36E", Green: "#98BB6C"));

    private static readonly EditorTheme RosePine = Build(new Palette(
        Bg: "#191724", Fg: "#E0DEF4", Dim: "#908CAA", Accent: "#C4A7E7",
        Keyword: "#31748F", Str: "#F6C177", Number: "#EBBCBA", Type: "#9CCFD8", Attribute: "#C4A7E7",
        Red: "#EB6F92", Yellow: "#F6C177", Green: "#9CCFD8"));

    private static readonly EditorTheme EverforestDark = Build(new Palette(
        Bg: "#2D353B", Fg: "#D3C6AA", Dim: "#859289", Accent: "#A7C080",
        Keyword: "#E67E80", Str: "#A7C080", Number: "#D699B6", Type: "#DBBC7F", Attribute: "#83C092",
        Red: "#E67E80", Yellow: "#DBBC7F", Green: "#A7C080"));

    private static readonly EditorTheme NightOwl = Build(new Palette(
        Bg: "#011627", Fg: "#D6DEEB", Dim: "#8BA1B1", Accent: "#82AAFF",
        Keyword: "#C792EA", Str: "#ECC48D", Number: "#F78C6C", Type: "#7FDBCA", Attribute: "#ADDB67",
        Red: "#EF5350", Yellow: "#ECC48D", Green: "#22DA6E"));

    private static readonly EditorTheme AyuDark = Build(new Palette(
        Bg: "#0B0E14", Fg: "#BFBDB6", Dim: "#8A9199", Accent: "#E6B450",
        Keyword: "#FFB454", Str: "#AAD94C", Number: "#D2A6FF", Type: "#59C2FF", Attribute: "#39BAE6",
        Red: "#F07178", Yellow: "#E6B450", Green: "#AAD94C"));

    // 高コントラスト：背景は純黒、コメント（Dim）も読める明度まで上げる。
    private static readonly EditorTheme HighContrast = Build(new Palette(
        Bg: "#000000", Fg: "#FFFFFF", Dim: "#B4B4B4", Accent: "#1AEBFF",
        Keyword: "#6FC3FF", Str: "#FFC68A", Number: "#A5FFB0", Type: "#4EE6C0", Attribute: "#E0E0E0",
        Red: "#FF6B6B", Yellow: "#FFD700", Green: "#4CFF4C"));

    private static readonly EditorTheme Light = Build(new Palette(
        Bg: "#FFFFFF", Fg: "#1F1F1F", Dim: "#6E7781", Accent: "#005FB8",
        Keyword: "#0000FF", Str: "#A31515", Number: "#098658", Type: "#267F99", Attribute: "#001080",
        Red: "#D13438", Yellow: "#BF8700", Green: "#107C10"));

    private static readonly EditorTheme SolarizedLight = Build(new Palette(
        Bg: "#FDF6E3", Fg: "#586E75", Dim: "#93A1A1", Accent: "#1E76B8",
        Keyword: "#859900", Str: "#2AA198", Number: "#D33682", Type: "#B58900", Attribute: "#6C71C4",
        Red: "#DC322F", Yellow: "#B58900", Green: "#859900"));

    private static readonly EditorTheme CatppuccinLatte = Build(new Palette(
        Bg: "#EFF1F5", Fg: "#4C4F69", Dim: "#8C8FA1", Accent: "#1E66F5",
        Keyword: "#8839EF", Str: "#40A02B", Number: "#FE640B", Type: "#DF8E1D", Attribute: "#04A5E5",
        Red: "#D20F39", Yellow: "#DF8E1D", Green: "#40A02B"));

    private static readonly EditorTheme RosePineDawn = Build(new Palette(
        Bg: "#FAF4ED", Fg: "#575279", Dim: "#797593", Accent: "#907AA9",
        Keyword: "#286983", Str: "#9A7414", Number: "#B4637A", Type: "#3E7B7F", Attribute: "#907AA9",
        Red: "#B4637A", Yellow: "#9A7414", Green: "#3E7B7F"));

    private static readonly EditorTheme GruvboxLight = Build(new Palette(
        Bg: "#FBF1C7", Fg: "#3C3836", Dim: "#7C6F64", Accent: "#B57614",
        Keyword: "#9D0006", Str: "#79740E", Number: "#8F3F71", Type: "#B57614", Attribute: "#427B58",
        Red: "#9D0006", Yellow: "#B57614", Green: "#79740E"));

    private static readonly EditorTheme OneLight = Build(new Palette(
        Bg: "#FAFAFA", Fg: "#383A42", Dim: "#7C7F8A", Accent: "#4078F2",
        Keyword: "#A626A4", Str: "#50A14F", Number: "#986801", Type: "#C18401", Attribute: "#0184BC",
        Red: "#E45649", Yellow: "#C18401", Green: "#50A14F"));

    private static readonly EditorTheme GitHubDark = Build(new Palette(
        Bg: "#0D1117", Fg: "#E6EDF3", Dim: "#8B949E", Accent: "#58A6FF",
        Keyword: "#FF7B72", Str: "#A5D6FF", Number: "#79C0FF", Type: "#FFA657", Attribute: "#D2A8FF",
        Red: "#FF7B72", Yellow: "#D29922", Green: "#3FB950"));

    private static readonly EditorTheme CatppuccinFrappe = Build(new Palette(
        Bg: "#303446", Fg: "#C6D0F5", Dim: "#737994", Accent: "#8CAAEE",
        Keyword: "#CA9EE6", Str: "#A6D189", Number: "#EF9F76", Type: "#E5C890", Attribute: "#99D1DB",
        Red: "#E78284", Yellow: "#E5C890", Green: "#A6D189"));

    private static readonly EditorTheme CatppuccinMacchiato = Build(new Palette(
        Bg: "#24273A", Fg: "#CAD3F5", Dim: "#6E738D", Accent: "#8AADF4",
        Keyword: "#C6A0F6", Str: "#A6DA95", Number: "#F5A97F", Type: "#EED49F", Attribute: "#91D7E3",
        Red: "#ED8796", Yellow: "#EED49F", Green: "#A6DA95"));

    private static readonly EditorTheme KanagawaDragon = Build(new Palette(
        Bg: "#181616", Fg: "#C5C9C5", Dim: "#737C73", Accent: "#8BA4B0",
        Keyword: "#8992A7", Str: "#8A9A7B", Number: "#A292A3", Type: "#8EA4A2", Attribute: "#B6927B",
        Red: "#C4746E", Yellow: "#C4B28A", Green: "#87A987"));

    private static readonly EditorTheme Palenight = Build(new Palette(
        Bg: "#292D3E", Fg: "#BFC7D5", Dim: "#676E95", Accent: "#82AAFF",
        Keyword: "#C792EA", Str: "#C3E88D", Number: "#F78C6C", Type: "#FFCB6B", Attribute: "#89DDFF",
        Red: "#F07178", Yellow: "#FFCB6B", Green: "#C3E88D"));

    private static readonly EditorTheme Oxocarbon = Build(new Palette(
        Bg: "#161616", Fg: "#F2F4F8", Dim: "#8D8D8D", Accent: "#78A9FF",
        Keyword: "#78A9FF", Str: "#BE95FF", Number: "#82CFFF", Type: "#3DDBD9", Attribute: "#FF7EB6",
        Red: "#EE5396", Yellow: "#F1C21B", Green: "#42BE65"));

    private static readonly EditorTheme Poimandres = Build(new Palette(
        Bg: "#1B1E28", Fg: "#A6ACCD", Dim: "#767C9D", Accent: "#5DE4C7",
        Keyword: "#91B4D5", Str: "#5DE4C7", Number: "#5FB3A1", Type: "#FFFAC2", Attribute: "#ADD7FF",
        Red: "#D0679D", Yellow: "#FFFAC2", Green: "#5DE4C7"));

    private static readonly EditorTheme Vesper = Build(new Palette(
        Bg: "#101010", Fg: "#FFFFFF", Dim: "#8B8B8B", Accent: "#FFC799",
        Keyword: "#A0A0A0", Str: "#99FFE4", Number: "#FFC799", Type: "#FFC799", Attribute: "#FFFFFF",
        Red: "#FF8080", Yellow: "#FFC799", Green: "#99FFE4"));

    private static readonly EditorTheme GitHubLight = Build(new Palette(
        Bg: "#FFFFFF", Fg: "#1F2328", Dim: "#59636E", Accent: "#0969DA",
        Keyword: "#CF222E", Str: "#0A3069", Number: "#0550AE", Type: "#953800", Attribute: "#8250DF",
        Red: "#CF222E", Yellow: "#9A6700", Green: "#1A7F37"));

    private static readonly EditorTheme TokyoNightDay = Build(new Palette(
        Bg: "#E1E2E7", Fg: "#3760BF", Dim: "#848CB5", Accent: "#2E7DE9",
        Keyword: "#9854F1", Str: "#587539", Number: "#B15C00", Type: "#007197", Attribute: "#2E7DE9",
        Red: "#F52A65", Yellow: "#8C6C3E", Green: "#587539"));

    private static readonly EditorTheme EverforestLight = Build(new Palette(
        Bg: "#FDF6E3", Fg: "#5C6A72", Dim: "#939F91", Accent: "#8DA101",
        Keyword: "#F85552", Str: "#8DA101", Number: "#DF69BA", Type: "#DFA000", Attribute: "#35A77C",
        Red: "#F85552", Yellow: "#DFA000", Green: "#8DA101"));

    private static readonly EditorTheme AyuLight = Build(new Palette(
        Bg: "#F8F9FA", Fg: "#5C6166", Dim: "#8A9199", Accent: "#FFAA33",
        Keyword: "#FA8D3E", Str: "#86B300", Number: "#A37ACC", Type: "#399EE6", Attribute: "#55B4D4",
        Red: "#F07171", Yellow: "#F2AE49", Green: "#86B300"));

    private static readonly EditorTheme KanagawaLotus = Build(new Palette(
        Bg: "#F2ECBC", Fg: "#545464", Dim: "#8A8980", Accent: "#4D699B",
        Keyword: "#624C83", Str: "#6F894E", Number: "#B35B79", Type: "#597B75", Attribute: "#4E8CA2",
        Red: "#C84053", Yellow: "#77713F", Green: "#6F894E"));

    private static readonly EditorTheme TokyoNightStorm = Build(new Palette(
        Bg: "#24283B", Fg: "#C0CAF5", Dim: "#565F89", Accent: "#7AA2F7",
        Keyword: "#BB9AF7", Str: "#9ECE6A", Number: "#FF9E64", Type: "#E0AF68", Attribute: "#7DCFFF",
        Red: "#F7768E", Yellow: "#E0AF68", Green: "#9ECE6A", Function: "#7AA2F7"));

    private static readonly EditorTheme TokyoNightMoon = Build(new Palette(
        Bg: "#222436", Fg: "#C8D3F5", Dim: "#636DA6", Accent: "#82AAFF",
        Keyword: "#C099FF", Str: "#C3E88D", Number: "#FF966C", Type: "#FFC777", Attribute: "#86E1FC",
        Red: "#FF757F", Yellow: "#FFC777", Green: "#C3E88D", Function: "#82AAFF"));

    private static readonly EditorTheme RosePineMoon = Build(new Palette(
        Bg: "#232136", Fg: "#E0DEF4", Dim: "#6E6A86", Accent: "#C4A7E7",
        Keyword: "#C4A7E7", Str: "#3E8FB0", Number: "#EA9A97", Type: "#F6C177", Attribute: "#9CCFD8",
        Red: "#EB6F92", Yellow: "#F6C177", Green: "#3E8FB0", Function: "#3E8FB0"));

    private static readonly EditorTheme AyuMirage = Build(new Palette(
        Bg: "#1F2430", Fg: "#CCCAC2", Dim: "#707A8C", Accent: "#FFCC66",
        Keyword: "#DFBFFF", Str: "#D5FF80", Number: "#FFA659", Type: "#FFD173", Attribute: "#95E6CB",
        Red: "#F28779", Yellow: "#FFD173", Green: "#D5FF80", Function: "#73D0FF"));

    private static readonly EditorTheme GitHubDarkDimmed = Build(new Palette(
        Bg: "#22272E", Fg: "#ADBAC7", Dim: "#768390", Accent: "#539BF5",
        Keyword: "#B083F0", Str: "#57AB5A", Number: "#F69D50", Type: "#C69026", Attribute: "#39C5CF",
        Red: "#F47067", Yellow: "#C69026", Green: "#57AB5A", Function: "#539BF5"));

    private static readonly EditorTheme GruvboxMaterial = Build(new Palette(
        Bg: "#282828", Fg: "#D4BE98", Dim: "#928374", Accent: "#7DAEA3",
        Keyword: "#D3869B", Str: "#A9B665", Number: "#E78A4E", Type: "#D8A657", Attribute: "#89B482",
        Red: "#EA6962", Yellow: "#D8A657", Green: "#A9B665", Function: "#7DAEA3"));

    private static readonly EditorTheme Nightfox = Build(new Palette(
        Bg: "#192330", Fg: "#CDCECF", Dim: "#738091", Accent: "#719CD6",
        Keyword: "#9D79D6", Str: "#81B29A", Number: "#F4A261", Type: "#DBC074", Attribute: "#63CDCF",
        Red: "#C94F6D", Yellow: "#DBC074", Green: "#81B29A", Function: "#719CD6"));

    private static readonly EditorTheme Carbonfox = Build(new Palette(
        Bg: "#161616", Fg: "#F2F4F8", Dim: "#6E6F70", Accent: "#78A9FF",
        Keyword: "#BE95FF", Str: "#25BE6A", Number: "#FF7EB6", Type: "#08BDBA", Attribute: "#33B1FF",
        Red: "#EE5396", Yellow: "#08BDBA", Green: "#25BE6A", Function: "#78A9FF"));

    private static readonly EditorTheme Duskfox = Build(new Palette(
        Bg: "#232136", Fg: "#E0DEF4", Dim: "#817C9C", Accent: "#569FBA",
        Keyword: "#C4A7E7", Str: "#A3BE8C", Number: "#EA9A97", Type: "#F6C177", Attribute: "#9CCFD8",
        Red: "#EB6F92", Yellow: "#F6C177", Green: "#A3BE8C", Function: "#569FBA"));

    private static readonly EditorTheme Terafox = Build(new Palette(
        Bg: "#152528", Fg: "#E6EAEA", Dim: "#6D7F8B", Accent: "#5A93AA",
        Keyword: "#AD5C7C", Str: "#7AA4A1", Number: "#FF8349", Type: "#FDA47F", Attribute: "#A1CDD8",
        Red: "#E85C51", Yellow: "#FDA47F", Green: "#7AA4A1", Function: "#5A93AA"));

    private static readonly EditorTheme IcebergDark = Build(new Palette(
        Bg: "#161821", Fg: "#C6C8D1", Dim: "#6B7089", Accent: "#84A0C6",
        Keyword: "#A093C7", Str: "#B4BE82", Number: "#E2A478", Type: "#E2A478", Attribute: "#89B8C2",
        Red: "#E27878", Yellow: "#E2A478", Green: "#B4BE82", Function: "#84A0C6"));

    private static readonly EditorTheme FlexokiDark = Build(new Palette(
        Bg: "#100F0F", Fg: "#CECDC3", Dim: "#878580", Accent: "#4385BE",
        Keyword: "#8B7EC8", Str: "#879A39", Number: "#DA702C", Type: "#D0A215", Attribute: "#3AA99F",
        Red: "#D14D41", Yellow: "#D0A215", Green: "#879A39", Function: "#4385BE"));

    private static readonly EditorTheme Zenburn = Build(new Palette(
        Bg: "#3F3F3F", Fg: "#DCDCCC", Dim: "#7F9F7F", Accent: "#8CD0D3",
        Keyword: "#DC8CC3", Str: "#7F9F7F", Number: "#DFAF8F", Type: "#F0DFAF", Attribute: "#93E0E3",
        Red: "#CC9393", Yellow: "#F0DFAF", Green: "#7F9F7F", Function: "#8CD0D3"));

    private static readonly EditorTheme Melange = Build(new Palette(
        Bg: "#292522", Fg: "#ECE1D7", Dim: "#867462", Accent: "#E49B5D",
        Keyword: "#CF9BC2", Str: "#85B695", Number: "#E49B5D", Type: "#EBC06D", Attribute: "#89B3B6",
        Red: "#D47766", Yellow: "#EBC06D", Green: "#85B695", Function: "#A3A9CE"));

    private static readonly EditorTheme ModusVivendi = Build(new Palette(
        Bg: "#000000", Fg: "#FFFFFF", Dim: "#989898", Accent: "#2FAFFF",
        Keyword: "#B6A0FF", Str: "#44BC44", Number: "#FF9F80", Type: "#D0BC00", Attribute: "#00D3D0",
        Red: "#FF5F59", Yellow: "#D0BC00", Green: "#44BC44", Function: "#2FAFFF"));

    private static readonly EditorTheme Synthwave84 = Build(new Palette(
        Bg: "#262335", Fg: "#F0EFF1", Dim: "#848BBD", Accent: "#FF7EDB",
        Keyword: "#FF7EDB", Str: "#72F1B8", Number: "#F97E72", Type: "#FEDE5D", Attribute: "#36F9F6",
        Red: "#FE4450", Yellow: "#FEDE5D", Green: "#72F1B8", Function: "#03EDF9"));

    private static readonly EditorTheme Cobalt2 = Build(new Palette(
        Bg: "#193549", Fg: "#FFFFFF", Dim: "#0088FF", Accent: "#FFC600",
        Keyword: "#FB94FF", Str: "#3AD900", Number: "#FF9D00", Type: "#FFC600", Attribute: "#80FCFF",
        Red: "#FF628C", Yellow: "#FFC600", Green: "#3AD900", Function: "#0088FF"));

    private static readonly EditorTheme Horizon = Build(new Palette(
        Bg: "#1C1E26", Fg: "#D5D8DA", Dim: "#6C6F93", Accent: "#E95678",
        Keyword: "#EE64AE", Str: "#29D398", Number: "#FAB795", Type: "#FAC29A", Attribute: "#59E3E3",
        Red: "#E95678", Yellow: "#FAC29A", Green: "#29D398", Function: "#26BBD9"));

    private static readonly EditorTheme MaterialOcean = Build(new Palette(
        Bg: "#0F111A", Fg: "#A6ACCD", Dim: "#717CB4", Accent: "#84FFFF",
        Keyword: "#C792EA", Str: "#C3E88D", Number: "#F78C6C", Type: "#FFCB6B", Attribute: "#89DDFF",
        Red: "#F07178", Yellow: "#FFCB6B", Green: "#C3E88D", Function: "#82AAFF"));

    private static readonly EditorTheme Andromeda = Build(new Palette(
        Bg: "#23262E", Fg: "#D5CED9", Dim: "#8A8C93", Accent: "#00E8C6",
        Keyword: "#C74DED", Str: "#96E072", Number: "#F39C12", Type: "#FFE66D", Attribute: "#00E8C6",
        Red: "#EE5D43", Yellow: "#FFE66D", Green: "#96E072", Function: "#7CB7FF"));

    private static readonly EditorTheme Sonokai = Build(new Palette(
        Bg: "#2C2E34", Fg: "#E2E2E3", Dim: "#7F8490", Accent: "#76CCE0",
        Keyword: "#B39DF3", Str: "#9ED072", Number: "#F39660", Type: "#E7C664", Attribute: "#76CCE0",
        Red: "#FC5D7C", Yellow: "#E7C664", Green: "#9ED072", Function: "#76CCE0"));

    private static readonly EditorTheme TomorrowNight = Build(new Palette(
        Bg: "#1D1F21", Fg: "#C5C8C6", Dim: "#969896", Accent: "#81A2BE",
        Keyword: "#B294BB", Str: "#B5BD68", Number: "#DE935F", Type: "#F0C674", Attribute: "#8ABEB7",
        Red: "#CC6666", Yellow: "#F0C674", Green: "#B5BD68", Function: "#81A2BE"));

    private static readonly EditorTheme Dayfox = Build(new Palette(
        Bg: "#F6F2EE", Fg: "#3D2B5A", Dim: "#837A72", Accent: "#2848A9",
        Keyword: "#6E33CE", Str: "#396847", Number: "#955F61", Type: "#AC5402", Attribute: "#287980",
        Red: "#A5222F", Yellow: "#AC5402", Green: "#396847", Function: "#2848A9"));

    private static readonly EditorTheme IcebergLight = Build(new Palette(
        Bg: "#E8E9EC", Fg: "#33374C", Dim: "#8389A3", Accent: "#2D539E",
        Keyword: "#7759B4", Str: "#668E3D", Number: "#C57339", Type: "#C57339", Attribute: "#3F83A6",
        Red: "#CC517A", Yellow: "#C57339", Green: "#668E3D", Function: "#2D539E"));

    private static readonly EditorTheme FlexokiLight = Build(new Palette(
        Bg: "#FFFCF0", Fg: "#100F0F", Dim: "#6F6E69", Accent: "#205EA6",
        Keyword: "#5E409D", Str: "#66800B", Number: "#BC5215", Type: "#AD8301", Attribute: "#24837B",
        Red: "#AF3029", Yellow: "#AD8301", Green: "#66800B", Function: "#205EA6"));

    private static readonly EditorTheme ModusOperandi = Build(new Palette(
        Bg: "#FFFFFF", Fg: "#000000", Dim: "#595959", Accent: "#0031A9",
        Keyword: "#721045", Str: "#006800", Number: "#973300", Type: "#6F5500", Attribute: "#005E8B",
        Red: "#A60000", Yellow: "#6F5500", Green: "#006800", Function: "#0031A9"));

    private static readonly EditorTheme Tomorrow = Build(new Palette(
        Bg: "#FFFFFF", Fg: "#4D4D4C", Dim: "#8E908C", Accent: "#4271AE",
        Keyword: "#8959A8", Str: "#718C00", Number: "#F5871F", Type: "#B08000", Attribute: "#3E999F",
        Red: "#C82829", Yellow: "#B08000", Green: "#718C00", Function: "#4271AE"));

    private static readonly EditorTheme NightOwlLight = Build(new Palette(
        Bg: "#FBFBFB", Fg: "#403F53", Dim: "#989FB1", Accent: "#4876D6",
        Keyword: "#994CC3", Str: "#08916A", Number: "#C96765", Type: "#B08800", Attribute: "#0C969B",
        Red: "#DE3D3B", Yellow: "#B08800", Green: "#08916A", Function: "#4876D6"));

    private static readonly EditorTheme PaperColorLight = Build(new Palette(
        Bg: "#EEEEEE", Fg: "#444444", Dim: "#878787", Accent: "#0087AF",
        Keyword: "#8700AF", Str: "#008700", Number: "#D75F00", Type: "#AF8700", Attribute: "#005F87",
        Red: "#AF0000", Yellow: "#AF8700", Green: "#008700", Function: "#0087AF"));

    /// <summary>基準色から <see cref="EditorTheme"/> を組み立てる。地の色は背景←→文字色の混色で派生させ、
    /// ステータスバーの文字色はアクセントの明度から黒／白を選ぶ（明色アクセントでも文字が沈まないように）。</summary>
    private static EditorTheme Build(Palette p)
    {
        var bg = Parse(p.Bg);
        var fg = Parse(p.Fg);
        var accent = Parse(p.Accent);
        var red = Parse(p.Red);
        var yellow = Parse(p.Yellow);
        var green = Parse(p.Green);
        var dark = Luminance(bg) < 0.5;

        return new EditorTheme
        {
            Background = Solid(bg),
            Foreground = Solid(fg),
            CursorBackground = Solid(fg),
            CursorForeground = Solid(bg),
            InsertCursor = Solid(accent),
            LineNumberFg = Brush(p.Dim),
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
            BracketPairBrushes = [Solid(yellow), Solid(Parse(p.Keyword)), Solid(Parse(p.Function ?? p.Accent))],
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
            DiagnosticHint = Brush(p.Dim),

            TokenKeyword = Brush(p.Keyword),
            TokenString = Brush(p.Str),
            TokenComment = Brush(p.Dim),
            TokenNumber = Brush(p.Number),
            TokenPreprocessor = Brush(p.Dim),
            TokenType = Brush(p.Type),
            TokenAttribute = Brush(p.Attribute),
            TokenIdentifier = Solid(fg),
            TokenFunction = p.Function is { } function ? Brush(function) : Solid(accent),
        };
    }

    private static Color Parse(string hex) => (Color)ColorConverter.ConvertFromString(hex)!;

    private static SolidColorBrush Brush(string hex) => Solid(Parse(hex));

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
