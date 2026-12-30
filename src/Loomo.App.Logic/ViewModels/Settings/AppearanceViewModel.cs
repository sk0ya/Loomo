using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.Core.Models;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>外観（カラーテーマ・アクセント・各ペインの配色／フォント）の設定パネルの ViewModel。
/// アプリ全体・エディタ・ターミナル・Markdownプレビューの配色は同じ欄（<see cref="ThemeFieldViewModel"/>）で選ぶ。選択は共有の <see cref="LoomoSettings"/>（Singleton）へ書き戻して
/// 即時適用＋<c>settings.json</c> へ永続化する。アプリ全体テーマは <see cref="ThemeManager"/> 経由、その他の
/// ペインは <see cref="AppearanceChanged"/> でホスト（ShellWindow）へ即時反映を促す。</summary>
public sealed partial class AppearanceViewModel : ObservableObject
{
    private readonly LoomoSettings _settings;
    private readonly SettingsStore _store;
    private readonly ThemeManager _themeManager;
    private readonly UiFontManager _UiFontManager;

    /// <summary>アプリ全体のカラーテーマの選択肢。<see cref="AppTheme"/> に値を足すだけで増やせる。</summary>
    public IReadOnlyList<PresetSwatch> Themes { get; private set; }

    /// <summary>アクセントカラーの選択肢。先頭は「テーマ既定」（Hex 空）。</summary>
    public IReadOnlyList<AccentSwatch> Accents { get; }

    /// <summary>エディタの配色テーマの選択肢。チップの色はライブラリ各プリセットの背景／文字／アクセント。</summary>
    public IReadOnlyList<PresetSwatch> EditorThemes { get; private set; }

    /// <summary>Markdownプレビューの配色テーマの選択肢。</summary>
    public IReadOnlyList<PresetSwatch> PreviewThemes { get; private set; }

    /// <summary>ターミナルの配色テーマの選択肢（背景／文字色／カーソル色）。</summary>
    public IReadOnlyList<PresetSwatch> TerminalThemes { get; private set; }

    /// <summary>アプリ UI 全体の基準フォントサイズ（本文の px）の選択肢。既定は 16px。</summary>
    public IReadOnlyList<FontSizeChoice> FontSizes { get; } = new[]
    {
        new FontSizeChoice(12, "12 px"),
        new FontSizeChoice(13, "13 px"),
        new FontSizeChoice(14, "14 px"),
        new FontSizeChoice(15, "15 px"),
        new FontSizeChoice(16, "16 px（既定）"),
        new FontSizeChoice(17, "17 px"),
        new FontSizeChoice(18, "18 px"),
        new FontSizeChoice(20, "20 px"),
        new FontSizeChoice(22, "22 px"),
    };

    /// <summary>「機能をペインに前面表示する」ときの配置の振る舞いの選択肢（メイン／サブ／ループ）。</summary>
    public IReadOnlyList<PaneOpenBehaviorChoice> PaneOpenBehaviors { get; } = new[]
    {
        new PaneOpenBehaviorChoice(PaneOpenBehavior.Main, "メイン（左上と入れ替え・従来）"),
        new PaneOpenBehaviorChoice(PaneOpenBehavior.Sub,  "サブ（サブと入れ替え・無ければメインの隣へ追加）"),
        new PaneOpenBehaviorChoice(PaneOpenBehavior.Loop, "ループ（サブに表示・サブ起点ならメインへ繰り上げ）"),
    };

    /// <summary>サブペインをメインのどちら側に置くか（横に並べる＝右／縦に並べる＝下）の選択肢。</summary>
    public IReadOnlyList<PaneSubDirectionChoice> PaneSubDirections { get; } = new[]
    {
        new PaneSubDirectionChoice(PaneSubDirection.Horizontal, "横に並べる（サブ＝右・既定）"),
        new PaneSubDirectionChoice(PaneSubDirection.Vertical,   "縦に並べる（サブ＝下）"),
    };

    /// <summary>袖（右端のミニチュア一覧）の列数の選択肢。</summary>
    public IReadOnlyList<WingColumnsChoice> WingColumnChoices { get; } = new[]
    {
        new WingColumnsChoice(1, "1列（既定）"),
        new WingColumnsChoice(2, "2列（枚数優先・カードは小さくなる）"),
    };

    /// <summary>コンボボックスで選択中の各項目。<c>SelectedItem</c> に双方向バインドする。</summary>
    [ObservableProperty] private PresetSwatch _selectedTheme;
    [ObservableProperty] private AccentSwatch? _selectedAccent;
    [ObservableProperty] private PresetSwatch _selectedEditorTheme;
    [ObservableProperty] private PresetSwatch _selectedPreviewTheme;
    [ObservableProperty] private PresetSwatch _selectedTerminalTheme;
    [ObservableProperty] private PaneOpenBehaviorChoice _selectedPaneOpenBehavior;
    [ObservableProperty] private PaneSubDirectionChoice _selectedPaneSubDirection;
    [ObservableProperty] private WingColumnsChoice _selectedWingColumns;
    [ObservableProperty] private FontSizeChoice _selectedFontSize;

    /// <summary>アクセントカラーの上書き（"#RRGGBB"）。空ならテーマ既定。コンボボックスと任意指定の入力欄で共有する。</summary>
    [ObservableProperty] private string _accentColor = "";

    [ObservableProperty] private string _status = "";

    [ObservableProperty] private string _editorFontFamily = "";
    [ObservableProperty] private string _editorFontSize = "";
    [ObservableProperty] private string _terminalFontFamily = "";
    [ObservableProperty] private string _terminalFontSize = "";
    [ObservableProperty] private bool _terminalFontLigatures;
    [ObservableProperty] private bool _terminalLineTimeOnHover;
    /// <summary>ターミナルのシェルを常駐ホストに持たせるか（§34）。外観ではないが、ターミナル設定の画面が
    /// この VM に載っているので同居させる。効くのは次に作るタブから（今のタブの持ち主は変えない）。</summary>
    [ObservableProperty] private bool _persistentTerminalSessions;
    [ObservableProperty] private bool _notifyLongTerminalCommands;
    [ObservableProperty] private bool _claudeCodeIdeIntegration;
    [ObservableProperty] private bool _claudeContinueOnBrokenMotion;
    [ObservableProperty] private bool _claudeReadsTerminalOutput;

    /// <summary>アクセント上書きを反映中の再入を防ぐフラグ（コンボ選択 ⇄ AccentColor の往復ループ回避）。</summary>
    private bool _syncingAccent;

    /// <summary>エディタ／プレビュー／ターミナルの配色・フォント設定が変わったときに発火する。
    /// ホスト（ShellWindow）が購読し、開いているタブやプレビューへ即時反映する。</summary>
    public event Action? AppearanceChanged;

    public AppearanceViewModel(LoomoSettings settings, SettingsStore store, ThemeManager themeManager,
        UiFontManager UiFontManager)
    {
        _settings = settings;
        _store = store;
        _themeManager = themeManager;
        _UiFontManager = UiFontManager;
        AppThemeField = new(this, CustomThemeKind.App, "カラーテーマ",
            "アプリの画面（サイドバー・パネル・設定など）の自分のテーマを作る・直す画面を開きます。作ったテーマは ★ 付きで一覧に並びます。");
        EditorThemeField = new(this, CustomThemeKind.Editor, "エディタのテーマ",
            "エディタの自分のテーマを作る・直す画面を開きます。作ったテーマは ★ 付きで一覧に並びます。");
        TerminalThemeField = new(this, CustomThemeKind.Terminal, "ターミナルのテーマ",
            "ターミナルの自分のテーマを作る・直す画面を開きます。作ったテーマは ★ 付きで一覧に並びます。");
        PreviewThemeField = new(this, CustomThemeKind.Preview, "Markdown プレビューのテーマ",
            "Markdown プレビューの自分のテーマを作る・直す画面を開きます。作ったテーマは ★ 付きで一覧に並びます。");

        // チップの色は各テーマの固定代表色（適用中の配色とは独立に表示）。Key は永続化値／照合に使う。
        Themes = new[]
        {
            // 暗色系
            new PresetSwatch(nameof(AppTheme.Dark),            "ダーク",             "#1E1E1E", "#0E639C", "#D4D4D4"),
            new PresetSwatch(nameof(AppTheme.SolarizedDark),   "Solarized Dark",     "#002B36", "#268BD2", "#93A1A1"),
            new PresetSwatch(nameof(AppTheme.Nord),            "Nord",               "#2E3440", "#5E81AC", "#D8DEE9"),
            new PresetSwatch(nameof(AppTheme.Dracula),         "Dracula",            "#282A36", "#BD93F9", "#F8F8F2"),
            new PresetSwatch(nameof(AppTheme.TokyoNight),      "Tokyo Night",        "#1A1B26", "#7AA2F7", "#C0CAF5"),
            new PresetSwatch(nameof(AppTheme.OneDark),         "One Dark",           "#282C34", "#61AFEF", "#ABB2BF"),
            new PresetSwatch(nameof(AppTheme.Monokai),         "Monokai",            "#272822", "#66D9EF", "#F8F8F2"),
            new PresetSwatch(nameof(AppTheme.GruvboxDark),     "Gruvbox Dark",       "#282828", "#D79921", "#EBDBB2"),
            new PresetSwatch(nameof(AppTheme.CatppuccinMocha), "Catppuccin Mocha",   "#1E1E2E", "#89B4FA", "#CDD6F4"),
            new PresetSwatch(nameof(AppTheme.Kanagawa),        "Kanagawa",           "#1F1F28", "#7E9CD8", "#DCD7BA"),
            new PresetSwatch(nameof(AppTheme.RosePine),        "Rosé Pine",          "#191724", "#C4A7E7", "#E0DEF4"),
            new PresetSwatch(nameof(AppTheme.EverforestDark),  "Everforest Dark",    "#2D353B", "#A7C080", "#D3C6AA"),
            new PresetSwatch(nameof(AppTheme.NightOwl),        "Night Owl",          "#011627", "#82AAFF", "#D6DEEB"),
            new PresetSwatch(nameof(AppTheme.AyuDark),         "Ayu Dark",           "#0B0E14", "#E6B450", "#BFBDB6"),
            new PresetSwatch(nameof(AppTheme.GitHubDark),        "GitHub Dark",        "#0D1117", "#2F81F7", "#E6EDF3"),
            new PresetSwatch(nameof(AppTheme.CatppuccinFrappe),  "Catppuccin Frappé",  "#303446", "#8CAAEE", "#C6D0F5"),
            new PresetSwatch(nameof(AppTheme.CatppuccinMacchiato),"Catppuccin Macchiato","#24273A", "#8AADF4", "#CAD3F5"),
            new PresetSwatch(nameof(AppTheme.KanagawaDragon),    "Kanagawa Dragon",    "#181616", "#8BA4B0", "#C5C9C5"),
            new PresetSwatch(nameof(AppTheme.Palenight),         "Palenight",          "#292D3E", "#82AAFF", "#BFC7D5"),
            new PresetSwatch(nameof(AppTheme.Oxocarbon),         "Oxocarbon",          "#161616", "#78A9FF", "#F2F4F8"),
            new PresetSwatch(nameof(AppTheme.Poimandres),        "Poimandres",         "#1B1E28", "#5DE4C7", "#E4F0FB"),
            new PresetSwatch(nameof(AppTheme.Vesper),            "Vesper",             "#101010", "#FFC799", "#FFFFFF"),
            // 2026-12-23 追加
            new PresetSwatch(nameof(AppTheme.TokyoNightStorm), "Tokyo Night Storm", "#24283B", "#7AA2F7", "#C0CAF5"),
            new PresetSwatch(nameof(AppTheme.TokyoNightMoon), "Tokyo Night Moon", "#222436", "#82AAFF", "#C8D3F5"),
            new PresetSwatch(nameof(AppTheme.RosePineMoon), "Rosé Pine Moon", "#232136", "#C4A7E7", "#E0DEF4"),
            new PresetSwatch(nameof(AppTheme.AyuMirage), "Ayu Mirage", "#1F2430", "#FFCC66", "#CCCAC2"),
            new PresetSwatch(nameof(AppTheme.GitHubDarkDimmed), "GitHub Dark Dimmed", "#22272E", "#539BF5", "#ADBAC7"),
            new PresetSwatch(nameof(AppTheme.GruvboxMaterial), "Gruvbox Material", "#282828", "#7DAEA3", "#D4BE98"),
            new PresetSwatch(nameof(AppTheme.Nightfox), "Nightfox", "#192330", "#719CD6", "#CDCECF"),
            new PresetSwatch(nameof(AppTheme.Carbonfox), "Carbonfox", "#161616", "#78A9FF", "#F2F4F8"),
            new PresetSwatch(nameof(AppTheme.Duskfox), "Duskfox", "#232136", "#569FBA", "#E0DEF4"),
            new PresetSwatch(nameof(AppTheme.Terafox), "Terafox", "#152528", "#5A93AA", "#E6EAEA"),
            new PresetSwatch(nameof(AppTheme.IcebergDark), "Iceberg Dark", "#161821", "#84A0C6", "#C6C8D1"),
            new PresetSwatch(nameof(AppTheme.FlexokiDark), "Flexoki Dark", "#100F0F", "#4385BE", "#CECDC3"),
            new PresetSwatch(nameof(AppTheme.Zenburn), "Zenburn", "#3F3F3F", "#8CD0D3", "#DCDCCC"),
            new PresetSwatch(nameof(AppTheme.Melange), "Melange", "#292522", "#E49B5D", "#ECE1D7"),
            new PresetSwatch(nameof(AppTheme.ModusVivendi), "Modus Vivendi", "#000000", "#2FAFFF", "#FFFFFF"),
            new PresetSwatch(nameof(AppTheme.Synthwave84), "Synthwave '84", "#262335", "#FF7EDB", "#F0EFF1"),
            new PresetSwatch(nameof(AppTheme.Cobalt2), "Cobalt2", "#193549", "#FFC600", "#FFFFFF"),
            new PresetSwatch(nameof(AppTheme.Horizon), "Horizon", "#1C1E26", "#E95678", "#D5D8DA"),
            new PresetSwatch(nameof(AppTheme.MaterialOcean), "Material Ocean", "#0F111A", "#84FFFF", "#A6ACCD"),
            new PresetSwatch(nameof(AppTheme.Andromeda), "Andromeda", "#23262E", "#00E8C6", "#D5CED9"),
            new PresetSwatch(nameof(AppTheme.Sonokai), "Sonokai", "#2C2E34", "#76CCE0", "#E2E2E3"),
            new PresetSwatch(nameof(AppTheme.TomorrowNight), "Tomorrow Night", "#1D1F21", "#81A2BE", "#C5C8C6"),
            new PresetSwatch(nameof(AppTheme.HighContrast),    "高コントラスト",     "#000000", "#1AEBFF", "#FFFFFF"),
            // 明色系
            new PresetSwatch(nameof(AppTheme.Light),           "ライト",             "#FFFFFF", "#005FB8", "#1F1F1F"),
            new PresetSwatch(nameof(AppTheme.SolarizedLight),  "Solarized Light",    "#FDF6E3", "#1E76B8", "#586E75"),
            new PresetSwatch(nameof(AppTheme.CatppuccinLatte), "Catppuccin Latte",   "#EFF1F5", "#1E66F5", "#4C4F69"),
            new PresetSwatch(nameof(AppTheme.RosePineDawn),    "Rosé Pine Dawn",     "#FAF4ED", "#907AA9", "#575279"),
            new PresetSwatch(nameof(AppTheme.GruvboxLight),    "Gruvbox Light",      "#FBF1C7", "#B57614", "#3C3836"),
            new PresetSwatch(nameof(AppTheme.OneLight),        "One Light",          "#FAFAFA", "#4078F2", "#383A42"),
            new PresetSwatch(nameof(AppTheme.GitHubLight),       "GitHub Light",       "#FFFFFF", "#0969DA", "#1F2328"),
            new PresetSwatch(nameof(AppTheme.TokyoNightDay),     "Tokyo Night Day",    "#E1E2E7", "#2E7DE9", "#3760BF"),
            new PresetSwatch(nameof(AppTheme.EverforestLight),   "Everforest Light",   "#FDF6E3", "#8DA101", "#5C6A72"),
            new PresetSwatch(nameof(AppTheme.AyuLight),          "Ayu Light",          "#F8F9FA", "#FFAA33", "#5C6166"),
            new PresetSwatch(nameof(AppTheme.KanagawaLotus),     "Kanagawa Lotus",     "#F2ECBC", "#4D699B", "#545464"),
            new PresetSwatch(nameof(AppTheme.Dayfox), "Dayfox", "#F6F2EE", "#2848A9", "#3D2B5A"),
            new PresetSwatch(nameof(AppTheme.IcebergLight), "Iceberg Light", "#E8E9EC", "#2D539E", "#33374C"),
            new PresetSwatch(nameof(AppTheme.FlexokiLight), "Flexoki Light", "#FFFCF0", "#205EA6", "#100F0F"),
            new PresetSwatch(nameof(AppTheme.ModusOperandi), "Modus Operandi", "#FFFFFF", "#0031A9", "#000000"),
            new PresetSwatch(nameof(AppTheme.Tomorrow), "Tomorrow", "#FFFFFF", "#4271AE", "#4D4D4C"),
            new PresetSwatch(nameof(AppTheme.NightOwlLight), "Night Owl Light", "#FBFBFB", "#4876D6", "#403F53"),
            new PresetSwatch(nameof(AppTheme.PaperColorLight), "PaperColor Light", "#EEEEEE", "#0087AF", "#444444"),
        };

        // 色相順に並べる（青→紫→赤→橙→黄→緑→水色→無彩色）。同じ色相は明るい方を後ろに置く。
        Accents = new[]
        {
            new AccentSwatch("テーマ既定", ""),
            new AccentSwatch("ブルー",     "#FF0E639C"),
            new AccentSwatch("スカイ",     "#FF2F81F7"),
            new AccentSwatch("ネイビー",   "#FF1E40AF"),
            new AccentSwatch("インディゴ", "#FF4F46E5"),
            new AccentSwatch("ペリウィンクル","#FF6E7FD9"),
            new AccentSwatch("バイオレット","#FF7C3AED"),
            new AccentSwatch("ラベンダー", "#FFA78BFA"),
            new AccentSwatch("パープル",   "#FF8957E5"),
            new AccentSwatch("プラム",     "#FF8E4585"),
            new AccentSwatch("フクシア",   "#FFC026D3"),
            new AccentSwatch("マゼンタ",   "#FFBF4080"),
            new AccentSwatch("ピンク",     "#FFDB2777"),
            new AccentSwatch("サクラ",     "#FFE8879C"),
            new AccentSwatch("ワイン",     "#FF9F1239"),
            new AccentSwatch("ローズ",     "#FFE11D48"),
            new AccentSwatch("クリムゾン", "#FFB91C1C"),
            new AccentSwatch("レッド",     "#FFD13438"),
            new AccentSwatch("テラコッタ", "#FFC2562F"),
            new AccentSwatch("コーラル",   "#FFE2725B"),
            new AccentSwatch("オレンジ",   "#FFD9730D"),
            new AccentSwatch("チョコレート","#FF7B4A2A"),
            new AccentSwatch("アンバー",   "#FFB45309"),
            new AccentSwatch("ブロンズ",   "#FF9A6B3F"),
            new AccentSwatch("イエロー",   "#FFCA8A04"),
            new AccentSwatch("ゴールド",   "#FFD4A017"),
            new AccentSwatch("オリーブ",   "#FF6B8E23"),
            new AccentSwatch("ライム",     "#FF65A30D"),
            new AccentSwatch("セージ",     "#FF7D9A7A"),
            new AccentSwatch("グリーン",   "#FF2EA043"),
            new AccentSwatch("フォレスト", "#FF15803D"),
            new AccentSwatch("シーグリーン","#FF2E8B57"),
            new AccentSwatch("エメラルド", "#FF10B981"),
            new AccentSwatch("ティール",   "#FF1B9E8F"),
            new AccentSwatch("ピーコック", "#FF00758F"),
            new AccentSwatch("シアン",     "#FF0891B2"),
            new AccentSwatch("アクア",     "#FF22D3EE"),
            new AccentSwatch("スチール",   "#FF4682B4"),
            new AccentSwatch("スレート",   "#FF64748B"),
            new AccentSwatch("グラファイト","#FF4B5563"),
        };

        // 代表色は ShellAppearanceCoordinator.ResolveEditorTheme が返す配色（背景／アクセント／文字）と一致させる。
        // 先頭5つはライブラリ内蔵、残りは Loomo 側定義（EditorThemePresets）。
        EditorThemes = new[]
        {
            new PresetSwatch("Dracula",         "Dracula",          "#282A36", "#BD93F9", "#F8F8F2"),
            // ライブラリ内蔵の Dark は背景が純黒（#1E1E1E ではない）。チップも実際の色に合わせる。
            new PresetSwatch("Dark",            "Dark",             "#000000", "#569CD6", "#FFFFFF"),
            new PresetSwatch("Nord",            "Nord",             "#2E3440", "#88C0D0", "#D8DEE9"),
            new PresetSwatch("TokyoNight",      "Tokyo Night",      "#1A1B26", "#7AA2F7", "#C0CAF5"),
            new PresetSwatch("OneDark",         "One Dark",         "#282C34", "#61AFEF", "#ABB2BF"),
            new PresetSwatch("SolarizedDark",   "Solarized Dark",   "#002B36", "#268BD2", "#93A1A1"),
            new PresetSwatch("Monokai",         "Monokai",          "#272822", "#66D9EF", "#F8F8F2"),
            new PresetSwatch("GruvboxDark",     "Gruvbox Dark",     "#282828", "#FABD2F", "#EBDBB2"),
            new PresetSwatch("CatppuccinMocha", "Catppuccin Mocha", "#1E1E2E", "#89B4FA", "#CDD6F4"),
            new PresetSwatch("Kanagawa",        "Kanagawa",         "#1F1F28", "#7E9CD8", "#DCD7BA"),
            new PresetSwatch("RosePine",        "Rosé Pine",        "#191724", "#C4A7E7", "#E0DEF4"),
            new PresetSwatch("EverforestDark",  "Everforest Dark",  "#2D353B", "#A7C080", "#D3C6AA"),
            new PresetSwatch("NightOwl",        "Night Owl",        "#011627", "#82AAFF", "#D6DEEB"),
            new PresetSwatch("AyuDark",         "Ayu Dark",         "#0B0E14", "#E6B450", "#BFBDB6"),
            new PresetSwatch("GitHubDark",        "GitHub Dark",      "#0D1117", "#58A6FF", "#E6EDF3"),
            new PresetSwatch("CatppuccinFrappe",  "Catppuccin Frappé","#303446", "#8CAAEE", "#C6D0F5"),
            new PresetSwatch("CatppuccinMacchiato","Catppuccin Macchiato","#24273A", "#8AADF4", "#CAD3F5"),
            new PresetSwatch("KanagawaDragon",    "Kanagawa Dragon",  "#181616", "#8BA4B0", "#C5C9C5"),
            new PresetSwatch("Palenight",         "Palenight",        "#292D3E", "#82AAFF", "#BFC7D5"),
            new PresetSwatch("Oxocarbon",         "Oxocarbon",        "#161616", "#78A9FF", "#F2F4F8"),
            new PresetSwatch("Poimandres",        "Poimandres",       "#1B1E28", "#5DE4C7", "#A6ACCD"),
            new PresetSwatch("Vesper",            "Vesper",           "#101010", "#FFC799", "#FFFFFF"),
            new PresetSwatch("TokyoNightStorm", "Tokyo Night Storm", "#24283B", "#7AA2F7", "#C0CAF5"),
            new PresetSwatch("TokyoNightMoon", "Tokyo Night Moon", "#222436", "#82AAFF", "#C8D3F5"),
            new PresetSwatch("RosePineMoon", "Rosé Pine Moon", "#232136", "#C4A7E7", "#E0DEF4"),
            new PresetSwatch("AyuMirage", "Ayu Mirage", "#1F2430", "#FFCC66", "#CCCAC2"),
            new PresetSwatch("GitHubDarkDimmed", "GitHub Dark Dimmed", "#22272E", "#539BF5", "#ADBAC7"),
            new PresetSwatch("GruvboxMaterial", "Gruvbox Material", "#282828", "#7DAEA3", "#D4BE98"),
            new PresetSwatch("Nightfox", "Nightfox", "#192330", "#719CD6", "#CDCECF"),
            new PresetSwatch("Carbonfox", "Carbonfox", "#161616", "#78A9FF", "#F2F4F8"),
            new PresetSwatch("Duskfox", "Duskfox", "#232136", "#569FBA", "#E0DEF4"),
            new PresetSwatch("Terafox", "Terafox", "#152528", "#5A93AA", "#E6EAEA"),
            new PresetSwatch("IcebergDark", "Iceberg Dark", "#161821", "#84A0C6", "#C6C8D1"),
            new PresetSwatch("FlexokiDark", "Flexoki Dark", "#100F0F", "#4385BE", "#CECDC3"),
            new PresetSwatch("Zenburn", "Zenburn", "#3F3F3F", "#8CD0D3", "#DCDCCC"),
            new PresetSwatch("Melange", "Melange", "#292522", "#E49B5D", "#ECE1D7"),
            new PresetSwatch("ModusVivendi", "Modus Vivendi", "#000000", "#2FAFFF", "#FFFFFF"),
            new PresetSwatch("Synthwave84", "Synthwave '84", "#262335", "#FF7EDB", "#F0EFF1"),
            new PresetSwatch("Cobalt2", "Cobalt2", "#193549", "#FFC600", "#FFFFFF"),
            new PresetSwatch("Horizon", "Horizon", "#1C1E26", "#E95678", "#D5D8DA"),
            new PresetSwatch("MaterialOcean", "Material Ocean", "#0F111A", "#84FFFF", "#A6ACCD"),
            new PresetSwatch("Andromeda", "Andromeda", "#23262E", "#00E8C6", "#D5CED9"),
            new PresetSwatch("Sonokai", "Sonokai", "#2C2E34", "#76CCE0", "#E2E2E3"),
            new PresetSwatch("TomorrowNight", "Tomorrow Night", "#1D1F21", "#81A2BE", "#C5C8C6"),
            new PresetSwatch("HighContrast",    "高コントラスト",   "#000000", "#1AEBFF", "#FFFFFF"),
            new PresetSwatch("Light",           "ライト",           "#FFFFFF", "#005FB8", "#1F1F1F"),
            new PresetSwatch("SolarizedLight",  "Solarized Light",  "#FDF6E3", "#1E76B8", "#586E75"),
            new PresetSwatch("CatppuccinLatte", "Catppuccin Latte", "#EFF1F5", "#1E66F5", "#4C4F69"),
            new PresetSwatch("RosePineDawn",    "Rosé Pine Dawn",   "#FAF4ED", "#907AA9", "#575279"),
            new PresetSwatch("GruvboxLight",    "Gruvbox Light",    "#FBF1C7", "#B57614", "#3C3836"),
            new PresetSwatch("OneLight",        "One Light",        "#FAFAFA", "#4078F2", "#383A42"),
            new PresetSwatch("GitHubLight",       "GitHub Light",     "#FFFFFF", "#0969DA", "#1F2328"),
            new PresetSwatch("TokyoNightDay",     "Tokyo Night Day",  "#E1E2E7", "#2E7DE9", "#3760BF"),
            new PresetSwatch("EverforestLight",   "Everforest Light", "#FDF6E3", "#8DA101", "#5C6A72"),
            new PresetSwatch("AyuLight",          "Ayu Light",        "#F8F9FA", "#FFAA33", "#5C6166"),
            new PresetSwatch("KanagawaLotus",     "Kanagawa Lotus",   "#F2ECBC", "#4D699B", "#545464"),
            new PresetSwatch("Dayfox", "Dayfox", "#F6F2EE", "#2848A9", "#3D2B5A"),
            new PresetSwatch("IcebergLight", "Iceberg Light", "#E8E9EC", "#2D539E", "#33374C"),
            new PresetSwatch("FlexokiLight", "Flexoki Light", "#FFFCF0", "#205EA6", "#100F0F"),
            new PresetSwatch("ModusOperandi", "Modus Operandi", "#FFFFFF", "#0031A9", "#000000"),
            new PresetSwatch("Tomorrow", "Tomorrow", "#FFFFFF", "#4271AE", "#4D4D4C"),
            new PresetSwatch("NightOwlLight", "Night Owl Light", "#FBFBFB", "#4876D6", "#403F53"),
            new PresetSwatch("PaperColorLight", "PaperColor Light", "#EEEEEE", "#0087AF", "#444444"),
        };

        PreviewThemes = new[]
        {
            new PresetSwatch("Dracula",         "Dracula",          "#282A36", "#8BE9FD", "#F8F8F2"),
            new PresetSwatch("Dark",            "Dark",             "#1E1E1E", "#4FC1FF", "#D4D4D4"),
            new PresetSwatch("Light",           "Light",            "#FFFFFF", "#0969DA", "#24292F"),
            new PresetSwatch("GitHub",          "GitHub",           "#FFFFFF", "#CF222E", "#24292F"),
            new PresetSwatch("Nord",            "Nord",             "#2E3440", "#88C0D0", "#D8DEE9"),
            new PresetSwatch("TokyoNight",      "Tokyo Night",      "#1A1B26", "#7AA2F7", "#C0CAF5"),
            new PresetSwatch("OneDark",         "One Dark",         "#282C34", "#61AFEF", "#ABB2BF"),
            new PresetSwatch("SolarizedDark",   "Solarized Dark",   "#002B36", "#268BD2", "#93A1A1"),
            new PresetSwatch("Monokai",         "Monokai",          "#272822", "#66D9EF", "#F8F8F2"),
            new PresetSwatch("GruvboxDark",     "Gruvbox Dark",     "#282828", "#FABD2F", "#EBDBB2"),
            new PresetSwatch("CatppuccinMocha", "Catppuccin Mocha", "#1E1E2E", "#89B4FA", "#CDD6F4"),
            new PresetSwatch("Kanagawa",        "Kanagawa",         "#1F1F28", "#7E9CD8", "#DCD7BA"),
            new PresetSwatch("RosePine",        "Rosé Pine",        "#191724", "#C4A7E7", "#E0DEF4"),
            new PresetSwatch("EverforestDark",  "Everforest Dark",  "#2D353B", "#A7C080", "#D3C6AA"),
            new PresetSwatch("NightOwl",        "Night Owl",        "#011627", "#82AAFF", "#D6DEEB"),
            new PresetSwatch("AyuDark",         "Ayu Dark",         "#0B0E14", "#59C2FF", "#BFBDB6"),
            new PresetSwatch("GitHubDark",        "GitHub Dark",      "#0D1117", "#58A6FF", "#E6EDF3"),
            new PresetSwatch("CatppuccinFrappe",  "Catppuccin Frappé","#303446", "#8CAAEE", "#C6D0F5"),
            new PresetSwatch("CatppuccinMacchiato","Catppuccin Macchiato","#24273A", "#8AADF4", "#CAD3F5"),
            new PresetSwatch("KanagawaDragon",    "Kanagawa Dragon",  "#181616", "#8BA4B0", "#C5C9C5"),
            new PresetSwatch("Palenight",         "Palenight",        "#292D3E", "#82AAFF", "#BFC7D5"),
            new PresetSwatch("Oxocarbon",         "Oxocarbon",        "#161616", "#78A9FF", "#F2F4F8"),
            new PresetSwatch("Poimandres",        "Poimandres",       "#1B1E28", "#ADD7FF", "#E4F0FB"),
            new PresetSwatch("Vesper",            "Vesper",           "#101010", "#FFC799", "#FFFFFF"),
            new PresetSwatch("TokyoNightStorm", "Tokyo Night Storm", "#24283B", "#7AA2F7", "#C0CAF5"),
            new PresetSwatch("TokyoNightMoon", "Tokyo Night Moon", "#222436", "#82AAFF", "#C8D3F5"),
            new PresetSwatch("RosePineMoon", "Rosé Pine Moon", "#232136", "#3E8FB0", "#E0DEF4"),
            new PresetSwatch("AyuMirage", "Ayu Mirage", "#1F2430", "#73D0FF", "#CCCAC2"),
            new PresetSwatch("GitHubDarkDimmed", "GitHub Dark Dimmed", "#22272E", "#539BF5", "#ADBAC7"),
            new PresetSwatch("GruvboxMaterial", "Gruvbox Material", "#282828", "#7DAEA3", "#D4BE98"),
            new PresetSwatch("Nightfox", "Nightfox", "#192330", "#719CD6", "#CDCECF"),
            new PresetSwatch("Carbonfox", "Carbonfox", "#161616", "#78A9FF", "#F2F4F8"),
            new PresetSwatch("Duskfox", "Duskfox", "#232136", "#569FBA", "#E0DEF4"),
            new PresetSwatch("Terafox", "Terafox", "#152528", "#5A93AA", "#E6EAEA"),
            new PresetSwatch("IcebergDark", "Iceberg Dark", "#161821", "#84A0C6", "#C6C8D1"),
            new PresetSwatch("FlexokiDark", "Flexoki Dark", "#100F0F", "#4385BE", "#CECDC3"),
            new PresetSwatch("Zenburn", "Zenburn", "#3F3F3F", "#8CD0D3", "#DCDCCC"),
            new PresetSwatch("Melange", "Melange", "#292522", "#A3A9CE", "#ECE1D7"),
            new PresetSwatch("ModusVivendi", "Modus Vivendi", "#000000", "#2FAFFF", "#FFFFFF"),
            new PresetSwatch("Synthwave84", "Synthwave '84", "#262335", "#03EDF9", "#F0EFF1"),
            new PresetSwatch("Cobalt2", "Cobalt2", "#193549", "#0088FF", "#FFFFFF"),
            new PresetSwatch("Horizon", "Horizon", "#1C1E26", "#26BBD9", "#D5D8DA"),
            new PresetSwatch("MaterialOcean", "Material Ocean", "#0F111A", "#82AAFF", "#A6ACCD"),
            new PresetSwatch("Andromeda", "Andromeda", "#23262E", "#7CB7FF", "#D5CED9"),
            new PresetSwatch("Sonokai", "Sonokai", "#2C2E34", "#76CCE0", "#E2E2E3"),
            new PresetSwatch("TomorrowNight", "Tomorrow Night", "#1D1F21", "#81A2BE", "#C5C8C6"),
            new PresetSwatch("SolarizedLight",  "Solarized Light",  "#FDF6E3", "#268BD2", "#586E75"),
            new PresetSwatch("CatppuccinLatte", "Catppuccin Latte", "#EFF1F5", "#1E66F5", "#4C4F69"),
            new PresetSwatch("RosePineDawn",    "Rosé Pine Dawn",   "#FAF4ED", "#907AA9", "#575279"),
            new PresetSwatch("GruvboxLight",    "Gruvbox Light",    "#FBF1C7", "#076678", "#3C3836"),
            new PresetSwatch("OneLight",        "One Light",        "#FAFAFA", "#4078F2", "#383A42"),
            new PresetSwatch("TokyoNightDay",     "Tokyo Night Day",  "#E1E2E7", "#2E7DE9", "#3760BF"),
            new PresetSwatch("EverforestLight",   "Everforest Light", "#FDF6E3", "#3A94C5", "#5C6A72"),
            new PresetSwatch("AyuLight",          "Ayu Light",        "#F8F9FA", "#399EE6", "#5C6166"),
            new PresetSwatch("KanagawaLotus",     "Kanagawa Lotus",   "#F2ECBC", "#4D699B", "#545464"),
            new PresetSwatch("Dayfox", "Dayfox", "#F6F2EE", "#2848A9", "#3D2B5A"),
            new PresetSwatch("IcebergLight", "Iceberg Light", "#E8E9EC", "#2D539E", "#33374C"),
            new PresetSwatch("FlexokiLight", "Flexoki Light", "#FFFCF0", "#205EA6", "#100F0F"),
            new PresetSwatch("ModusOperandi", "Modus Operandi", "#FFFFFF", "#0031A9", "#000000"),
            new PresetSwatch("Tomorrow", "Tomorrow", "#FFFFFF", "#4271AE", "#4D4D4C"),
            new PresetSwatch("NightOwlLight", "Night Owl Light", "#FBFBFB", "#4876D6", "#403F53"),
            new PresetSwatch("PaperColorLight", "PaperColor Light", "#EEEEEE", "#0087AF", "#444444"),
        };

        TerminalThemes = new[]
        {
            new PresetSwatch("Dark",            "Dark",             "#1E1E1E", "#5FAFFF", "#D4D4D4"),
            new PresetSwatch("Dracula",         "Dracula",          "#282A36", "#BD93F9", "#F8F8F2"),
            new PresetSwatch("Nord",            "Nord",             "#2E3440", "#88C0D0", "#D8DEE9"),
            new PresetSwatch("SolarizedDark",   "Solarized Dark",   "#002B36", "#268BD2", "#93A1A1"),
            new PresetSwatch("TokyoNight",      "Tokyo Night",      "#1A1B26", "#7AA2F7", "#C0CAF5"),
            new PresetSwatch("OneDark",         "One Dark",         "#282C34", "#61AFEF", "#ABB2BF"),
            new PresetSwatch("Monokai",         "Monokai",          "#272822", "#66D9EF", "#F8F8F2"),
            new PresetSwatch("GruvboxDark",     "Gruvbox Dark",     "#282828", "#FABD2F", "#EBDBB2"),
            new PresetSwatch("CatppuccinMocha", "Catppuccin Mocha", "#1E1E2E", "#89B4FA", "#CDD6F4"),
            new PresetSwatch("Kanagawa",        "Kanagawa",         "#1F1F28", "#7E9CD8", "#DCD7BA"),
            new PresetSwatch("RosePine",        "Rosé Pine",        "#191724", "#C4A7E7", "#E0DEF4"),
            new PresetSwatch("EverforestDark",  "Everforest Dark",  "#2D353B", "#A7C080", "#D3C6AA"),
            new PresetSwatch("NightOwl",        "Night Owl",        "#011627", "#82AAFF", "#D6DEEB"),
            new PresetSwatch("AyuDark",         "Ayu Dark",         "#0B0E14", "#E6B450", "#BFBDB6"),
            new PresetSwatch("GitHubDark",        "GitHub Dark",      "#0D1117", "#58A6FF", "#E6EDF3"),
            new PresetSwatch("CatppuccinFrappe",  "Catppuccin Frappé","#303446", "#8CAAEE", "#C6D0F5"),
            new PresetSwatch("CatppuccinMacchiato","Catppuccin Macchiato","#24273A", "#8AADF4", "#CAD3F5"),
            new PresetSwatch("KanagawaDragon",    "Kanagawa Dragon",  "#181616", "#8BA4B0", "#C5C9C5"),
            new PresetSwatch("Palenight",         "Palenight",        "#292D3E", "#82AAFF", "#BFC7D5"),
            new PresetSwatch("Oxocarbon",         "Oxocarbon",        "#161616", "#33B1FF", "#F2F4F8"),
            new PresetSwatch("Poimandres",        "Poimandres",       "#1B1E28", "#89DDFF", "#A6ACCD"),
            new PresetSwatch("Vesper",            "Vesper",           "#101010", "#FFC799", "#FFFFFF"),
            new PresetSwatch("TokyoNightStorm", "Tokyo Night Storm", "#24283B", "#7AA2F7", "#C0CAF5"),
            new PresetSwatch("TokyoNightMoon", "Tokyo Night Moon", "#222436", "#82AAFF", "#C8D3F5"),
            new PresetSwatch("RosePineMoon", "Rosé Pine Moon", "#232136", "#3E8FB0", "#E0DEF4"),
            new PresetSwatch("AyuMirage", "Ayu Mirage", "#1F2430", "#73D0FF", "#CCCAC2"),
            new PresetSwatch("GitHubDarkDimmed", "GitHub Dark Dimmed", "#22272E", "#539BF5", "#ADBAC7"),
            new PresetSwatch("GruvboxMaterial", "Gruvbox Material", "#282828", "#7DAEA3", "#D4BE98"),
            new PresetSwatch("Nightfox", "Nightfox", "#192330", "#719CD6", "#CDCECF"),
            new PresetSwatch("Carbonfox", "Carbonfox", "#161616", "#78A9FF", "#F2F4F8"),
            new PresetSwatch("Duskfox", "Duskfox", "#232136", "#569FBA", "#E0DEF4"),
            new PresetSwatch("Terafox", "Terafox", "#152528", "#5A93AA", "#E6EAEA"),
            new PresetSwatch("IcebergDark", "Iceberg Dark", "#161821", "#84A0C6", "#C6C8D1"),
            new PresetSwatch("FlexokiDark", "Flexoki Dark", "#100F0F", "#4385BE", "#CECDC3"),
            new PresetSwatch("Zenburn", "Zenburn", "#3F3F3F", "#8CD0D3", "#DCDCCC"),
            new PresetSwatch("Melange", "Melange", "#292522", "#A3A9CE", "#ECE1D7"),
            new PresetSwatch("ModusVivendi", "Modus Vivendi", "#000000", "#2FAFFF", "#FFFFFF"),
            new PresetSwatch("Synthwave84", "Synthwave '84", "#262335", "#03EDF9", "#F0EFF1"),
            new PresetSwatch("Cobalt2", "Cobalt2", "#193549", "#0088FF", "#FFFFFF"),
            new PresetSwatch("Horizon", "Horizon", "#1C1E26", "#26BBD9", "#D5D8DA"),
            new PresetSwatch("MaterialOcean", "Material Ocean", "#0F111A", "#82AAFF", "#A6ACCD"),
            new PresetSwatch("Andromeda", "Andromeda", "#23262E", "#7CB7FF", "#D5CED9"),
            new PresetSwatch("Sonokai", "Sonokai", "#2C2E34", "#76CCE0", "#E2E2E3"),
            new PresetSwatch("TomorrowNight", "Tomorrow Night", "#1D1F21", "#81A2BE", "#C5C8C6"),
            new PresetSwatch("Light",           "Light",            "#FFFFFF", "#0037DA", "#1F1F1F"),
            new PresetSwatch("SolarizedLight",  "Solarized Light",  "#FDF6E3", "#268BD2", "#586E75"),
            new PresetSwatch("CatppuccinLatte", "Catppuccin Latte", "#EFF1F5", "#1E66F5", "#4C4F69"),
            new PresetSwatch("RosePineDawn",    "Rosé Pine Dawn",   "#FAF4ED", "#907AA9", "#575279"),
            new PresetSwatch("GruvboxLight",    "Gruvbox Light",    "#FBF1C7", "#B57614", "#3C3836"),
            new PresetSwatch("OneLight",        "One Light",        "#FAFAFA", "#4078F2", "#383A42"),
            new PresetSwatch("GitHubLight",       "GitHub Light",     "#FFFFFF", "#0969DA", "#1F2328"),
            new PresetSwatch("TokyoNightDay",     "Tokyo Night Day",  "#E1E2E7", "#2E7DE9", "#3760BF"),
            new PresetSwatch("EverforestLight",   "Everforest Light", "#FDF6E3", "#3A94C5", "#5C6A72"),
            new PresetSwatch("AyuLight",          "Ayu Light",        "#F8F9FA", "#399EE6", "#5C6166"),
            new PresetSwatch("KanagawaLotus",     "Kanagawa Lotus",   "#F2ECBC", "#4D699B", "#545464"),
            new PresetSwatch("Dayfox", "Dayfox", "#F6F2EE", "#2848A9", "#3D2B5A"),
            new PresetSwatch("IcebergLight", "Iceberg Light", "#E8E9EC", "#2D539E", "#33374C"),
            new PresetSwatch("FlexokiLight", "Flexoki Light", "#FFFCF0", "#205EA6", "#100F0F"),
            new PresetSwatch("ModusOperandi", "Modus Operandi", "#FFFFFF", "#0031A9", "#000000"),
            new PresetSwatch("Tomorrow", "Tomorrow", "#FFFFFF", "#4271AE", "#4D4D4C"),
            new PresetSwatch("NightOwlLight", "Night Owl Light", "#FBFBFB", "#4876D6", "#403F53"),
            new PresetSwatch("PaperColorLight", "PaperColor Light", "#EEEEEE", "#0087AF", "#444444"),
        };

        // 同梱の選択肢を控え、自分のテーマ（themes/*.json）を後ろに足す。保存し直すと並べ直す。
        InitUserThemes();

        ReadSelections();
    }

    /// <summary>設定が外（別のプロセスの設定画面）で変わった：選択へ写し、配色と文字サイズを当て直して、開いているタブへ反映させる。</summary>
    public void TakeInOutsideChange()
    {
        ReadSelections();
        OnPropertyChanged(string.Empty);
        var userTheme = _settings.UserTheme is { } id ? UserThemes.TryGet(CustomThemeKind.App, CustomTheme.KeyPrefix + id) : null;
        _themeManager.Apply(userTheme, _settings.Theme, _settings.AccentColor);
        _UiFontManager.Apply(UiFontManager.Effective(_settings.Appearance.UiFontSize));
        AppearanceChanged?.Invoke();
    }

#pragma warning disable MVVMTK0034 // 生成プロパティを避けて背面フィールドへ直接書くのが目的
    /// <summary>設定の値を選択へ写す。背面フィールドへ直接代入する（プロパティ setter を介さず OnXxxChanged を発火させない）。</summary>
    [System.Diagnostics.CodeAnalysis.MemberNotNull(nameof(_selectedTheme), nameof(_selectedEditorTheme), nameof(_selectedPreviewTheme),
        nameof(_selectedTerminalTheme), nameof(_selectedPaneOpenBehavior), nameof(_selectedPaneSubDirection), nameof(_selectedWingColumns),
        nameof(_selectedFontSize))]
    private void ReadSelections()
    {
        var settings = _settings;
        var ap = settings.Appearance;
        _accentColor = settings.AccentColor ?? "";
        _selectedTheme = CurrentThemeChoice();
        _selectedAccent = Accents.FirstOrDefault(a => string.Equals(a.Hex, _accentColor, StringComparison.OrdinalIgnoreCase));
        _selectedEditorTheme = Match(EditorThemes, ap.EditorTheme, 0);
        _selectedPreviewTheme = Match(PreviewThemes, ap.MarkdownPreviewTheme, 0);
        _selectedTerminalTheme = Match(TerminalThemes, ap.TerminalTheme, 0);
        _selectedPaneOpenBehavior = PaneOpenBehaviors.FirstOrDefault(c => c.Value == settings.PaneOpenBehavior)
            ?? PaneOpenBehaviors[0];
        _selectedPaneSubDirection = PaneSubDirections.FirstOrDefault(c => c.Value == settings.PaneSubDirection)
            ?? PaneSubDirections[0];
        _selectedWingColumns = WingColumnChoices.FirstOrDefault(c => c.Value == ap.WingColumns)
            ?? WingColumnChoices[0];

        // 現在の基準フォントサイズ（未設定なら既定）に最も近いプリセットを選択に反映する。
        var effectiveSize = UiFontManager.Effective(ap.UiFontSize);
        _selectedFontSize = FontSizes.OrderBy(c => Math.Abs(c.Size - effectiveSize)).First();

        _editorFontFamily = ap.EditorFontFamily ?? "";
        _editorFontSize = ap.EditorFontSize > 0 ? ap.EditorFontSize.ToString("0.#") : "";
        _terminalFontFamily = ap.TerminalFontFamily ?? "";
        _terminalFontSize = ap.TerminalFontSize > 0 ? ap.TerminalFontSize.ToString("0.#") : "";
        _terminalFontLigatures = ap.TerminalFontLigatures;
        _terminalLineTimeOnHover = ap.TerminalLineTimeOnHover;
        _persistentTerminalSessions = _settings.PersistentTerminalSessions;
        _notifyLongTerminalCommands = _settings.NotifyLongTerminalCommands;
        _claudeCodeIdeIntegration = _settings.ClaudeCodeIdeIntegration;
        _claudeContinueOnBrokenMotion = _settings.ClaudeContinueOnBrokenMotion;
        _claudeReadsTerminalOutput = _settings.ClaudeReadsTerminalOutput;
    }
#pragma warning restore MVVMTK0034

    /// <summary>Key が保存値と一致する選択肢を返す。無ければ <paramref name="fallbackIndex"/> 番目（既定）。</summary>
    private static PresetSwatch Match(IReadOnlyList<PresetSwatch> choices, string? key, int fallbackIndex) =>
        choices.FirstOrDefault(c => string.Equals(c.Key, key, StringComparison.OrdinalIgnoreCase))
        ?? choices[fallbackIndex];

    /// <summary>アプリ全体テーマ（設定の一覧で選んだ）：同じ名前のエディタ・ターミナル・プレビューのテーマも一緒に当てる。
    /// 保存は少し待ってから（矢印で送り続ける間は書かない）。仕組みは AppearanceViewModel.ThemeSet.cs。</summary>
    partial void OnSelectedThemeChanged(PresetSwatch value)
    {
        if (_applyingSet || value is null) return;
        SelectSetFromList(value);
    }

    /// <summary>アクセント：選択を <see cref="AccentColor"/> 経由で適用する（空=テーマ既定）。</summary>
    partial void OnSelectedAccentChanged(AccentSwatch? value)
    {
        if (_syncingAccent || value is null) return;
        AccentColor = value.Hex;
    }

    partial void OnSelectedEditorThemeChanged(PresetSwatch value)
    {
        if (_applyingSet) return;   // テーマひとそろいで当てている最中（ThemeSet.cs が保存・反映する）
        if (value is null || string.Equals(_settings.Appearance.EditorTheme, value.Key, StringComparison.Ordinal)) return;
        _settings.Appearance.EditorTheme = value.Key;
        PersistAppearance("エディタのテーマを変更しました");
    }

    partial void OnSelectedPreviewThemeChanged(PresetSwatch value)
    {
        if (_applyingSet) return;   // テーマひとそろいで当てている最中（ThemeSet.cs が保存・反映する）
        if (value is null || string.Equals(_settings.Appearance.MarkdownPreviewTheme, value.Key, StringComparison.Ordinal)) return;
        _settings.Appearance.MarkdownPreviewTheme = value.Key;
        PersistAppearance("プレビューのテーマを変更しました");
    }

    partial void OnSelectedTerminalThemeChanged(PresetSwatch value)
    {
        if (_applyingSet) return;   // テーマひとそろいで当てている最中（ThemeSet.cs が保存・反映する）
        if (value is null || string.Equals(_settings.Appearance.TerminalTheme, value.Key, StringComparison.Ordinal)) return;
        _settings.Appearance.TerminalTheme = value.Key;
        PersistAppearance("ターミナルのテーマを変更しました");
    }

    /// <summary>アクセント指定が変わったら検証して即時適用＆永続化。空ならテーマ既定へ戻す。
    /// 適用後はコンボボックスの選択（<see cref="SelectedAccent"/>）を一致するプリセット（無ければ null）へ同期する。</summary>
    partial void OnAccentColorChanged(string value)
    {
        var trimmed = value?.Trim() ?? "";
        if (trimmed.Length == 0)
        {
            _settings.AccentColor = null;
            _themeManager.ApplyAccentColor(null);
            SyncAccentSelection("");
            Persist("アクセントをテーマ既定に戻しました");
            AppearanceChanged?.Invoke();
            return;
        }
        if (!ThemeManager.IsValidColor(trimmed))
        {
            Status = "無効なカラー指定です（例: #1E90FF）";
            // 入力欄を直前に適用済みの値へ戻し、表示と実際の配色のずれを残さない。
            // 背面フィールドを直接書き換えて OnAccentColorChanged の再入を避ける（エラー表示を保つ）。
            _accentColor = _settings.AccentColor ?? "";
            OnPropertyChanged(nameof(AccentColor));
            return;
        }
        _settings.AccentColor = trimmed;
        _themeManager.ApplyAccentColor(trimmed);
        SyncAccentSelection(trimmed);
        Persist("アクセントカラーを変更しました");
        AppearanceChanged?.Invoke();
    }

    /// <summary>コンボボックスの選択を現在のアクセント値に合わせる（一致が無ければ null＝任意指定中）。
    /// 再入フラグで OnSelectedAccentChanged → AccentColor の往復を防ぐ。</summary>
    private void SyncAccentSelection(string hex)
    {
        _syncingAccent = true;
        SelectedAccent = Accents.FirstOrDefault(a => string.Equals(a.Hex, hex, StringComparison.OrdinalIgnoreCase));
        _syncingAccent = false;
    }

    /// <summary>ペイン前面表示の配置の振る舞い：選択を即時反映＆永続化する（<see cref="AppearanceChanged"/> は不要
    /// ＝次回の前面化から効くので、開いているタブの再描画は起こさない）。</summary>
    partial void OnSelectedPaneOpenBehaviorChanged(PaneOpenBehaviorChoice value)
    {
        if (value is null || _settings.PaneOpenBehavior == value.Value) return;
        _settings.PaneOpenBehavior = value.Value;
        Persist("ペインの表示方法を変更しました");
    }

    /// <summary>サブペインの位置（横＝右／縦＝下）：選択を即時反映＆永続化する。既存の配置は動かさず、
    /// 次回の前面化（サブ／ループ）から効く。</summary>
    partial void OnSelectedPaneSubDirectionChanged(PaneSubDirectionChoice value)
    {
        if (value is null || _settings.PaneSubDirection == value.Value) return;
        _settings.PaneSubDirection = value.Value;
        Persist(value.Value == PaneSubDirection.Vertical
            ? "サブペインを下（縦に並べる）にしました"
            : "サブペインを右（横に並べる）にしました");
    }

    /// <summary>袖の列数：選択を即時反映＆永続化する。袖のカードはコードビハインドで幅を決めて組むため、
    /// <see cref="AppearanceChanged"/> でホスト（ShellWindow）に袖の組み直しを促す。</summary>
    partial void OnSelectedWingColumnsChanged(WingColumnsChoice value)
    {
        if (value is null || _settings.Appearance.WingColumns == value.Value) return;
        _settings.Appearance.WingColumns = value.Value;
        Persist($"袖を{value.Value}列表示にしました");
        AppearanceChanged?.Invoke();
    }

    /// <summary>アプリ UI の基準フォントサイズ：選択を即時適用＆永続化する。DynamicResource 参照のため
    /// 開いている画面へその場で反映される（エディタ／ターミナルの個別フォント設定とは連動しない）。
    /// 袖／俯瞰カードの名札のようにコードビハインドで <see cref="UiFontManager.Scaled"/> を使う箇所は
    /// DynamicResource が効かないため、<see cref="AppearanceChanged"/> でホストに組み直しを促す。</summary>
    partial void OnSelectedFontSizeChanged(FontSizeChoice value)
    {
        if (value is null || _settings.Appearance.UiFontSize == value.Size) return;
        _settings.Appearance.UiFontSize = value.Size;
        _UiFontManager.Apply(value.Size);
        Persist("文字サイズを変更しました");
        AppearanceChanged?.Invoke();
    }

    partial void OnEditorFontFamilyChanged(string value)
    {
        _settings.Appearance.EditorFontFamily = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        PersistAppearance("エディタのフォントを変更しました");
    }

    partial void OnEditorFontSizeChanged(string value) =>
        ApplyFontSize(value, v => _settings.Appearance.EditorFontSize = v,
            () => _settings.Appearance.EditorFontSize, () => _editorFontSize,
            v => _editorFontSize = v, nameof(EditorFontSize), "エディタのフォントサイズを変更しました");

    partial void OnTerminalFontFamilyChanged(string value)
    {
        _settings.Appearance.TerminalFontFamily = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        PersistAppearance("ターミナルのフォントを変更しました");
    }

    partial void OnTerminalFontSizeChanged(string value) =>
        ApplyFontSize(value, v => _settings.Appearance.TerminalFontSize = v,
            () => _settings.Appearance.TerminalFontSize, () => _terminalFontSize,
            v => _terminalFontSize = v, nameof(TerminalFontSize), "ターミナルのフォントサイズを変更しました");

    partial void OnTerminalFontLigaturesChanged(bool value)
    {
        if (_settings.Appearance.TerminalFontLigatures == value) return;
        _settings.Appearance.TerminalFontLigatures = value;
        PersistAppearance(value ? "ターミナルの合字を有効にしました" : "ターミナルの合字を無効にしました");
    }

    partial void OnTerminalLineTimeOnHoverChanged(bool value)
    {
        if (_settings.Appearance.TerminalLineTimeOnHover == value) return;
        _settings.Appearance.TerminalLineTimeOnHover = value;
        PersistAppearance(value ? "ターミナルの行に出た時刻を出します" : "ターミナルの行に出た時刻を出しません");
    }

    partial void OnClaudeContinueOnBrokenMotionChanged(bool value)
    {
        if (_settings.ClaudeContinueOnBrokenMotion == value) return;
        _settings.ClaudeContinueOnBrokenMotion = value;
        Persist(value
            ? "動きが悪くなったら Claude に直させます（ターンの終わりに動きを録ります）"
            : "動きが悪くなっても Claude を止めません");
    }

    partial void OnClaudeReadsTerminalOutputChanged(bool value)
    {
        if (_settings.ClaudeReadsTerminalOutput == value) return;
        _settings.ClaudeReadsTerminalOutput = value;
        Persist(value
            ? "ターミナルの出力を Claude が読めるようにしました（次に起動した claude から）"
            : "ターミナルの出力を Claude に読ませないようにしました");
    }

    partial void OnClaudeCodeIdeIntegrationChanged(bool value)
    {
        if (_settings.ClaudeCodeIdeIntegration == value) return;
        _settings.ClaudeCodeIdeIntegration = value;
        Persist(value
            ? "Claude Code との IDE 連携を有効にしました（Loomo の再起動後に効きます）"
            : "Claude Code との IDE 連携を無効にしました（Loomo の再起動後に効きます）");
    }

    partial void OnNotifyLongTerminalCommandsChanged(bool value)
    {
        if (_settings.NotifyLongTerminalCommands == value) return;
        _settings.NotifyLongTerminalCommands = value;
        Persist(value
            ? "時間のかかったコマンドが見ていない間に終わったら知らせます"
            : "時間のかかったコマンドの終わりを知らせません");
    }

    partial void OnPersistentTerminalSessionsChanged(bool value)
    {
        if (_settings.PersistentTerminalSessions == value) return;
        _settings.PersistentTerminalSessions = value;
        Persist(value
            ? "ターミナルを閉じても残すようにしました（次に開くタブから）"
            : "ターミナルを Loomo と一緒に終わらせるようにしました（次に開くタブから）");
    }

    /// <summary>フォントサイズ入力を検証して設定へ反映する。空なら既定(0)へ、数値なら適用、
    /// 不正値は直前値へ戻す（<see cref="OnAccentColorChanged"/> と同じ戻し方）。</summary>
    private void ApplyFontSize(
        string value, Action<double> set, Func<double> get,
        Func<string> getField, Action<string> setField, string propertyName, string message)
    {
        var trimmed = value?.Trim() ?? "";
        if (trimmed.Length == 0)
        {
            set(0);
            PersistAppearance("フォントサイズを既定に戻しました");
            return;
        }
        if (!double.TryParse(trimmed, out var size) || size < 4 || size > 96)
        {
            Status = "無効なフォントサイズです（4〜96）";
            setField(get() > 0 ? get().ToString("0.#") : "");
            OnPropertyChanged(propertyName);
            return;
        }
        set(size);
        PersistAppearance(message);
    }

    /// <summary>
    /// 設定オーバーレイ<b>の外</b>で変えた外観設定を保存する（EditorSupport ヘッダーのアウトライン／
    /// 発表モードのトグル）。これが無いと値は共有シングルトンの中だけに残り、次に誰かが別の外観設定を
    /// 保存したときに<b>ついでに</b>書かれる——つまり「再起動で戻ることもあるし残ることもある」になる。
    /// 状態メッセージは出さない（オーバーレイを開いていないので誰も読まない）。
    /// </summary>
    public void SaveOutsideOverlay()
    {
        try { _store.Save(_settings); } catch { /* 保存失敗でも in-memory は反映済み */ }
    }

    /// <summary>外観（エディタ/プレビュー/ターミナル）の変更を保存し、ホストへ即時反映を促す。</summary>
    private void PersistAppearance(string message)
    {
        Persist(message);
        AppearanceChanged?.Invoke();
    }

    private void Persist(string message)
    {
        try
        {
            _store.Save(_settings);
            Status = message;
        }
        catch (Exception ex)
        {
            Status = $"保存に失敗しました: {ex.Message}";
        }
    }

    /// <summary>配色プリセット1つ。コンボボックスの色チップ用の代表色（背景／アクセント／文字）を持つ。
    /// アプリ全体テーマ・エディタ・ターミナル・プレビューで共通。<see cref="Key"/> は永続化値／照合キー。</summary>
    public sealed class PresetSwatch
    {
        public string Key { get; }
        public string Name { get; }
        public string Bg { get; }
        public string Accent { get; }
        public string Fg { get; }

        /// <summary>明色か（背景の明るさ。自分のテーマも同じ物差しで分ける）。</summary>
        public bool IsLight => CustomThemeFormat.IsLightBackground(CustomThemeFormat.Parse(Bg));

        public PresetSwatch(string key, string name, string bg, string accent, string fg)
        {
            Key = key; Name = name; Bg = bg; Accent = accent; Fg = fg;
        }
    }

    /// <summary>アプリ UI の基準フォントサイズの選択肢1つ（コンボボックス用）。<see cref="Size"/> が永続化値（本文の px）。</summary>
    public sealed class FontSizeChoice
    {
        public double Size { get; }
        public string Name { get; }

        public FontSizeChoice(double size, string name) { Size = size; Name = name; }
    }

    /// <summary>ペイン前面表示の配置の振る舞いの選択肢1つ（コンボボックス用）。<see cref="Value"/> が永続化値。</summary>
    public sealed class PaneOpenBehaviorChoice
    {
        public PaneOpenBehavior Value { get; }
        public string Name { get; }

        public PaneOpenBehaviorChoice(PaneOpenBehavior value, string name) { Value = value; Name = name; }
    }

    /// <summary>サブペインの位置（並べ方）の選択肢1つ（コンボボックス用）。<see cref="Value"/> が永続化値。</summary>
    public sealed class PaneSubDirectionChoice
    {
        public PaneSubDirection Value { get; }
        public string Name { get; }

        public PaneSubDirectionChoice(PaneSubDirection value, string name) { Value = value; Name = name; }
    }

    /// <summary>袖の列数の選択肢1つ（コンボボックス用）。<see cref="Value"/> が永続化値（列数）。</summary>
    public sealed class WingColumnsChoice
    {
        public int Value { get; }
        public string Name { get; }

        public WingColumnsChoice(int value, string name) { Value = value; Name = name; }
    }

    /// <summary>アクセントのプリセット1つ。Hex が空文字なら「テーマ既定」。</summary>
    public sealed class AccentSwatch
    {
        public string Name { get; }
        public string Hex { get; }

        public AccentSwatch(string name, string hex) { Name = name; Hex = hex; }
    }
}
