namespace sk0ya.Loomo.App.Services;

internal readonly record struct PaneMenuToolTips(string MainAction, string VisibilityAction);
internal readonly record struct PaneMenuState(bool Active, bool Enabled, PaneMenuToolTips ToolTips);

/// <summary>ペイン名とメイン選択メニューに出す説明文。</summary>
internal static class PaneVisibilityPresentation
{
    public static PaneKind? ResolveMainPane(
        bool dockActive, PaneKind? dockPane, PaneKind? topLeftPane)
        => dockActive ? dockPane : topLeftPane;

    public static string Label(PaneKind kind) => kind switch
    {
        PaneKind.Terminal => "ターミナル",
        PaneKind.Editor => "エディタ",
        PaneKind.EditorSupport => "エディタサポート",
        PaneKind.Browser => "ブラウザ",
        PaneKind.Ai => "AI",
        PaneKind.Git => "Git",
        PaneKind.Diff => "Diff",
        PaneKind.Trace => "トレース",
        PaneKind.Debug => "IDE",
        PaneKind.Search => "検索",
        PaneKind.TsIde => "TS IDE",
        PaneKind.Files => "ファイル一覧",
        PaneKind.Harness => "ハーネス",
        PaneKind.TerminalSupport => "ターミナルサポート",
        PaneKind.BrowserSupport => "ブラウザサポート",
        PaneKind.Viewer => "Viewer",
        PaneKind.Grabble => "Grabble",
        _ => kind.ToString(),
    };

    /// <summary>並べ方のボタンの説明。<paramref name="layout"/> は分割で名前を付けた配置を使っているときだけ、その名前。</summary>
    public static string ModeButtonToolTip(string mode, string? layout)
        => layout is null ? $"画面の並べ方（{mode}）" : $"画面の並べ方（{mode}・{layout}）";

    public static PaneMenuToolTips MenuToolTips(
        PaneKind kind, bool docked, bool enabled, DockRegion region)
    {
        var name = Label(kind);
        var regionLabel = region switch
        {
            DockRegion.Right => "右の領域",
            DockRegion.Bottom => "下の領域",
            _ => "中央",
        };
        var mainAction = docked
            ? $"{name} を{regionLabel}に出す（右クリックで場所を変更）"
            : $"{name} をメインにする";
        var visibilityAction = docked
            ? enabled ? $"{name} を畳む" : $"{name} を{regionLabel}に出す"
            : enabled ? $"{name} を部屋からしまう" : $"{name} を部屋に出す";
        return new PaneMenuToolTips(mainAction, visibilityAction);
    }

    public static PaneMenuState MenuState(
        PaneKind kind, PaneKind? main, bool docked, bool dockOpen, bool sessionEnabled, DockRegion region)
    {
        var enabled = docked ? dockOpen : sessionEnabled;
        var active = docked ? dockOpen : main == kind;
        return new PaneMenuState(active, enabled, MenuToolTips(kind, docked, enabled, region));
    }
}
