namespace sk0ya.Loomo.App.Services;

/// <summary>軌跡（§27）が部屋に尋ねること・頼むこと（実体は ShellWindow）。点に添える配置と、点から戻るときの配置の復元・行き先の表示。</summary>
internal interface ITrailRoomView
{
    /// <summary>いまの見せ方（ドックかタイルか）。</summary>
    DisplayMode CurrentDisplayMode { get; }
    /// <summary>いまのタイル配置（点に添えて、戻るときにその配置へ戻す）。</summary>
    PaneNodeSnapshot? LayoutSnapshot { get; }
    /// <summary>ドックのいまの並びの鍵（配置が変わったかの判定に使う）。</summary>
    string? CurrentDockKey { get; }
    /// <summary>その種類のペインがこの部屋にあるか。</summary>
    bool HasPane(PaneKind kind);
    /// <summary>点を打ったときのタイル配置へ戻す。</summary>
    void ApplyLayout(PaneNodeSnapshot snapshot);
    /// <summary>抜粋タブ（§35.3）なら、キャレットの下の抜粋の元ファイルの位置。抜粋タブでなければ null。</summary>
    TrailFilePosition? ExcerptSourcePosition(EditorTab tab);
    /// <summary>そのタブのプレビューを EditorSupport に出す。</summary>
    void OpenPreview(EditorTab tab);
    /// <summary>ブラウザでその URL を開く。</summary>
    void NavigateBrowser(string url);
    /// <summary>その日の軌跡のまとめを出す。</summary>
    void ShowTrailDay();
    /// <summary>離席中のまとめをもう一度出す。</summary>
    void ReshowAwaySummary();
}
