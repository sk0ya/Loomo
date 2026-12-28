namespace sk0ya.Loomo.App.Detach;

/// <summary>別ウィンドウへ切り離した項目の種別。Editor/EditorSupport は「複製＋同期」、
/// Browser は「新規スピンオフ」（同期なしの独立インスタンス）、Terminal は「移動」（同じシェルをそのまま運ぶ）。</summary>
internal enum DetachKind
{
    /// <summary>メインの Editor タブと同一ファイルを開き、テキストを双方向同期する複製。</summary>
    EditorMirror,
    /// <summary>追従元エディタから再描画する EditorSupport の複製。</summary>
    EditorSupportMirror,
    /// <summary>旧：同じ cwd で起動する独立ターミナル。今は作らない（保存済みの窓を読むためだけに残す。名前で保存している）。</summary>
    TerminalSpinoff,
    /// <summary>開いていた URL を初回だけ開く独立ブラウザ（同期なし）。</summary>
    BrowserSpinoff,
    /// <summary>メインの Editor タブをそのまま別ウィンドウへ移動した実コントロール（複製なし）。</summary>
    EditorMove,
    /// <summary>メインの Terminal タブ（生セッション）をそのまま別ウィンドウへ移動した実コントロール（複製なし）。</summary>
    TerminalMove,
    /// <summary>差分ひとつを見せる独立 Diff（同期なし）。コミット詳細のダブルクリックも、Diff ペインが
    /// 隠れているときの差分の行き先もこれで、どちらも送るたびに1枚増える。DIFF ペインとは
    /// 別の VM を持つので、ペイン側の表示対象を奪わない。<b>復元しない</b>——見比べのために
    /// その場で開く一時的な窓で、スナップショットには何が写っていたかを持たせていない。</summary>
    DiffSpinoff,
    /// <summary>Viewer ペインのタブ（§44.2）をそのまま別ウィンドウへ移したもの。戻すと Viewer ペインの並びへ戻る。</summary>
    ViewerMove
}
