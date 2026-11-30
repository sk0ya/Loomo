namespace sk0ya.Loomo.App.Services;

/// <summary>部屋の EditorSupport ペイン（窓口）。実体は ShellWindow。</summary>
internal interface IRoomEditorSupport
{
    /// <summary>そのタブの EditorSupport を出す（いま出ていなければ・描けない状態なら出し直す）。</summary>
    void ShowFor(EditorTab tab);

    /// <summary>いま追従しているタブ（無ければ null）。</summary>
    EditorTab? Source { get; }

    /// <summary>そのタブを追従元にしていれば描き直す（中身が変わった）。</summary>
    void Refresh(EditorTab tab);

    /// <summary>ページの本文のリンク（ファイル・URL）を開く。振り分けは EditorSupport のプレビューと同じ口。
    /// 相対パスは <paramref name="sourcePath"/>（無ければ追従元のファイル）から解く。</summary>
    Task OpenLinkAsync(string href, string? sourcePath = null);
}