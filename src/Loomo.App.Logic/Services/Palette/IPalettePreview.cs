namespace sk0ya.Loomo.App.Services;

/// <summary>コマンドパレットの右の詳細欄（実体は Views.PalettePreviewView）。
/// 何を出すかは ShellWindow と <see cref="CommandPaletteViewController"/> が決め、欄は描くだけ。</summary>
internal interface IPalettePreview
{
    void Show(PalettePreviewContent content);

    void ShowMessage(string header, string message);

    void ShowDetail(PalettePreviewContent content);

    void Clear();
}
