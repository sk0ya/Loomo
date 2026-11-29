namespace sk0ya.Loomo.App.Services;

/// <summary>部屋のコマンドパレット（窓口）。機能が「選んでもらう一覧」を出すのに使う。実体は ShellWindow。</summary>
internal interface IRoomPalette
{
    /// <summary>パレットを開いて <paramref name="items"/> だけを並べる（Enter で選んだ項目の Run）。</summary>
    void ShowList(IReadOnlyList<PaletteCommand> items);

    /// <summary>選んでもらう一覧を出す。選ばずに閉じたら（Escape・外側のクリック）<paramref name="onDismissed"/> を呼ぶ。</summary>
    void ShowChoice(IReadOnlyList<PaletteCommand> items, Action onDismissed);

    /// <summary>パレットが開いていて、いま並んでいるのが <paramref name="items"/>（同じ一覧のインスタンス）か。
    /// 読み込み中の一覧を結果へ差し替える前に、人が閉じた・別の一覧へ移っていないかを確かめる。</summary>
    bool IsShowing(IReadOnlyList<PaletteCommand> items);
}
