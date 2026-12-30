namespace sk0ya.Loomo.App.Services;

/// <summary>部屋の検索の画面（窓口・§21.6.4）。ペインではなく、部屋の上に重ねて出す。実体は ShellWindow。</summary>
internal interface IRoomSearch
{
    /// <summary>検索の画面を出す（出ていればそのまま）。</summary>
    void Show();

    /// <summary>検索の画面を閉じる。語と結果は残る。</summary>
    void Hide();
}
