namespace sk0ya.Loomo.App.Services;

/// <summary>部屋のペイン（窓口）。実体は ShellWindow。</summary>
internal interface IRoomPanes
{
    /// <summary>そのペインを見えるようにしてキーボードの焦点を移す。</summary>
    void Focus(PaneKind kind);
}
