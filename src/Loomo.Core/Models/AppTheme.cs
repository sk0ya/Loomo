namespace sk0ya.Loomo.Core.Models;

/// <summary>UIのカラーテーマ。各値は Themes/Palette.&lt;name&gt;.xaml に対応する。</summary>
public enum AppTheme
{
    // 暗色系
    Dark,
    SolarizedDark,
    Nord,
    Dracula,
    TokyoNight,
    OneDark,
    Monokai,
    GruvboxDark,
    CatppuccinMocha,
    Kanagawa,
    RosePine,
    EverforestDark,
    NightOwl,
    AyuDark,
    GitHubDark,
    CatppuccinFrappe,
    CatppuccinMacchiato,
    KanagawaDragon,
    Palenight,
    Oxocarbon,
    Poimandres,
    Vesper,
    TokyoNightStorm,
    TokyoNightMoon,
    RosePineMoon,
    AyuMirage,
    GitHubDarkDimmed,
    GruvboxMaterial,
    Nightfox,
    Carbonfox,
    Duskfox,
    Terafox,
    IcebergDark,
    FlexokiDark,
    Zenburn,
    Melange,
    ModusVivendi,
    Synthwave84,
    Cobalt2,
    Horizon,
    MaterialOcean,
    Andromeda,
    Sonokai,
    TomorrowNight,
    HighContrast,
    // 明色系（IsLight() に必ず追加すること）
    Light,
    SolarizedLight,
    CatppuccinLatte,
    RosePineDawn,
    GruvboxLight,
    OneLight,
    GitHubLight,
    TokyoNightDay,
    EverforestLight,
    AyuLight,
    KanagawaLotus,
    Dayfox,
    IcebergLight,
    FlexokiLight,
    ModusOperandi,
    Tomorrow,
    NightOwlLight,
    PaperColorLight
}

/// <summary><see cref="AppTheme"/> の補助。</summary>
public static class AppThemeExtensions
{
    /// <summary>明色（背景が明るい）テーマかどうか。テーマ切替に追随しない外部コントロール
    /// （TSV グリッド等）へ明暗どちらの配色を渡すかの判定に使う。</summary>
    public static bool IsLight(this AppTheme theme) =>
        theme is AppTheme.Light or AppTheme.SolarizedLight or AppTheme.CatppuccinLatte
            or AppTheme.RosePineDawn or AppTheme.GruvboxLight or AppTheme.OneLight
            or AppTheme.GitHubLight or AppTheme.TokyoNightDay or AppTheme.EverforestLight
            or AppTheme.AyuLight or AppTheme.KanagawaLotus
            or AppTheme.Dayfox
            or AppTheme.IcebergLight
            or AppTheme.FlexokiLight
            or AppTheme.ModusOperandi
            or AppTheme.Tomorrow
            or AppTheme.NightOwlLight
            or AppTheme.PaperColorLight;
}
