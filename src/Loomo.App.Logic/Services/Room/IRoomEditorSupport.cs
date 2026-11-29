namespace sk0ya.Loomo.App.Services;

/// <summary>部屋の EditorSupport ペイン（窓口）。実体は ShellWindow。</summary>
internal interface IRoomEditorSupport
{
    /// <summary>そのタブの EditorSupport を出す（いま出ていなければ・描けない状態なら出し直す）。</summary>
    void ShowFor(EditorTab tab);
}