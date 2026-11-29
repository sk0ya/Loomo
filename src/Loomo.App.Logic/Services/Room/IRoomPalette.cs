namespace sk0ya.Loomo.App.Services;

/// <summary>部屋のコマンドパレット（窓口）。機能が「選んでもらう一覧」を出すのに使う。実体は ShellWindow。</summary>
internal interface IRoomPalette
{
    /// <summary>パレットを開いて <paramref name="items"/> だけを並べる（Enter で選んだ項目の Run）。</summary>
    void ShowList(IReadOnlyList<PaletteCommand> items);
}
