namespace sk0ya.Loomo.App.Services;

/// <summary>部屋のペイン（窓口）。実体は ShellWindow。</summary>
internal interface IRoomPanes
{
    /// <summary>そのペインを見えるようにしてキーボードの焦点を移す。</summary>
    void Focus(PaneKind kind);

    /// <summary>そのペインを見えるようにする（隠れていれば左上と入れ替えて出す）。焦点は動かさない。</summary>
    void EnsureVisible(PaneKind kind);
}
