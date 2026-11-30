namespace sk0ya.Loomo.App.Services;

/// <summary>部屋のペイン（窓口）。実体は ShellWindow。</summary>
internal interface IRoomPanes
{
    /// <summary>そのペインを見えるようにしてキーボードの焦点を移す。</summary>
    void Focus(PaneKind kind);

    /// <summary>機能が自分で焦点を移したとき（エディタの行へ飛んで Focus した等）、部屋の現在地をそのペインにする。焦点そのものは動かさない。</summary>
    void NoteFocus(PaneKind kind);

    /// <summary>キーボードの焦点があるペイン（分からなければ null）。</summary>
    PaneKind? Focused { get; }

    /// <summary>そのペインがいま画面に出ているか（ドック中は出ている面か）。</summary>
    bool IsShown(PaneKind kind);

    /// <summary>そのペインを見えるようにする（隠れていれば左上と入れ替えて出す）。焦点は動かさない。</summary>
    void EnsureVisible(PaneKind kind);

    /// <summary>隠れているペインを配置へ戻して出す（左上とは入れ替えない）。焦点は動かさない。</summary>
    void Show(PaneKind kind);

    /// <summary>そのペインをしまう（最後の 1 枚はしまわない）。</summary>
    void Hide(PaneKind kind);

    /// <summary>焦点のあるペインから、その向きの隣のペインへ焦点を移す（Ctrl+W h/j/k/l と同じ）。</summary>
    void FocusToward(DropZone direction);

    /// <summary><paramref name="act"/> の間にキーボードの焦点が別のペインへ移ったら、元のペインへ戻す
    /// （Claude が部屋に物を置くとき、人の手元から焦点を取らない・§43.6 D）。</summary>
    Task<T> KeepFocusAsync<T>(Func<Task<T>> act);
}
