using System;
using System.Collections.Generic;
using System.Linq;

namespace sk0ya.Loomo.App.Input;

/// <summary>エディタの操作の分類。キーボード設定・パレットの小分類になる。</summary>
public enum EditorCommandGroup
{
    /// <summary>行の並べ替え・大文字小文字・読み直し。</summary>
    Edit,
    /// <summary>整形・空白・インデント・改行コード・文字コード・コードアクション。</summary>
    Format,
    /// <summary>折り返し・行番号などの見え方（設定画面の「エディタ」と同じ設定を切り替える）。</summary>
    View,
}

/// <summary>その操作に要るもの。満たさないときはパレットに出さず、キーでも何もしない。</summary>
public enum EditorCommandNeeds
{
    /// <summary>何も要らない（表示の設定）。</summary>
    None,
    /// <summary>前に出ているエディタ（無題でもよい）。</summary>
    Editor,
    /// <summary>ファイルを開いているエディタ（整形・改行コード・文字コード・読み直し）。</summary>
    FileEditor,
    /// <summary>エディタで文字を選んでいること。</summary>
    Selection,
}

/// <summary>エディタの操作 1 つ。</summary>
public sealed record EditorCommand(string Id, string Title, EditorCommandGroup Group, EditorCommandNeeds Needs);

/// <summary>
/// エディタが持っている操作（Vim の <c>:sort</c>・<c>:retab</c>・範囲の <c>:Format</c> など）と、設定画面にしか無かった
/// 表示の切り替えに、名前と ID を付けた一覧（§24.2）。<see cref="CommandCatalog"/> に混ざるので、パレットにも
/// キーボード設定にも載り、キーを割り当てられる。言語サーバーの操作（定義・参照・整形・名前の変更）は
/// <see cref="LspEditorCommandCatalog"/> の側。
/// </summary>
public static class EditorCommandCatalog
{
    public const string SortLines = "editor.sortLines";
    public const string SortLinesReverse = "editor.sortLinesReverse";
    public const string SortLinesUnique = "editor.sortLinesUnique";
    public const string SortLinesIgnoreCase = "editor.sortLinesIgnoreCase";
    public const string UpperCase = "editor.upperCase";
    public const string LowerCase = "editor.lowerCase";
    public const string ReloadFromDisk = "editor.reloadFromDisk";
    public const string FormatSelection = "editor.formatSelection";
    public const string TrimTrailingWhitespace = "editor.trimTrailingWhitespace";
    public const string IndentToSpaces = "editor.indentToSpaces";
    public const string IndentToTabs = "editor.indentToTabs";
    public const string CodeActions = "editor.codeActions";
    public const string FixAll = "editor.fixAll";
    public const string ChangeLineEnding = "editor.changeLineEnding";
    public const string ChangeEncoding = "editor.changeEncoding";
    public const string ToggleWordWrap = "editor.view.wordWrap";
    public const string ToggleLineNumbers = "editor.view.lineNumbers";
    public const string ToggleRelativeLineNumbers = "editor.view.relativeLineNumbers";
    public const string ToggleMinimap = "editor.view.minimap";
    public const string ToggleIndentGuides = "editor.view.indentGuides";
    public const string ToggleCurrentLine = "editor.view.currentLine";
    public const string ToggleWhitespace = "editor.view.whitespace";
    public const string ToggleInlayHints = "editor.view.inlayHints";
    public const string ToggleAutoClosePairs = "editor.autoClosePairs";
    public const string ToggleGitBlame = "editor.view.gitBlame";
    public const string ToggleStickyLines = "editor.view.stickyLines";
    public const string ToggleBreadcrumb = "editor.view.breadcrumb";
    public const string ToggleYankHighlight = "editor.view.yankHighlight";
    public const string ToggleRainbowBrackets = "editor.view.rainbowBrackets";
    public const string ToggleSmoothScrolling = "editor.view.smoothScrolling";

    public static IReadOnlyList<EditorCommand> All { get; } =
    [
        new(SortLines, "行を並べ替える（選んだ行・無ければファイル全体）", EditorCommandGroup.Edit, EditorCommandNeeds.Editor),
        new(SortLinesReverse, "行を逆順に並べ替える", EditorCommandGroup.Edit, EditorCommandNeeds.Editor),
        new(SortLinesUnique, "行を並べ替えて重複を除く", EditorCommandGroup.Edit, EditorCommandNeeds.Editor),
        new(SortLinesIgnoreCase, "行を大文字小文字を区別せずに並べ替える", EditorCommandGroup.Edit, EditorCommandNeeds.Editor),
        new(UpperCase, "選んだ文字を大文字にする", EditorCommandGroup.Edit, EditorCommandNeeds.Selection),
        new(LowerCase, "選んだ文字を小文字にする", EditorCommandGroup.Edit, EditorCommandNeeds.Selection),
        new(ReloadFromDisk, "ディスクから読み直す（未保存の変更は「元に戻す」で戻せる）", EditorCommandGroup.Edit, EditorCommandNeeds.FileEditor),
        new(FormatSelection, "選んだ行を整形", EditorCommandGroup.Format, EditorCommandNeeds.Selection),
        new(TrimTrailingWhitespace, "行末の空白を削る（選んだ行・無ければファイル全体）", EditorCommandGroup.Format, EditorCommandNeeds.Editor),
        new(IndentToSpaces, "インデントを空白にそろえる", EditorCommandGroup.Format, EditorCommandNeeds.Editor),
        new(IndentToTabs, "インデントをタブにそろえる", EditorCommandGroup.Format, EditorCommandNeeds.Editor),
        new(CodeActions, "コードアクションを表示", EditorCommandGroup.Format, EditorCommandNeeds.FileEditor),
        new(FixAll, "ファイル全体をまとめて修正（Fix All）", EditorCommandGroup.Format, EditorCommandNeeds.FileEditor),
        new(ChangeLineEnding, "改行コードを変える…", EditorCommandGroup.Format, EditorCommandNeeds.FileEditor),
        new(ChangeEncoding, "保存する文字コードを変える…", EditorCommandGroup.Format, EditorCommandNeeds.FileEditor),
        new(ToggleWordWrap, "長い行の折り返し（オン⇔オフ）", EditorCommandGroup.View, EditorCommandNeeds.None),
        new(ToggleLineNumbers, "行番号の表示（オン⇔オフ）", EditorCommandGroup.View, EditorCommandNeeds.None),
        new(ToggleRelativeLineNumbers, "相対行番号（オン⇔オフ）", EditorCommandGroup.View, EditorCommandNeeds.None),
        new(ToggleMinimap, "ミニマップの表示（オン⇔オフ）", EditorCommandGroup.View, EditorCommandNeeds.None),
        new(ToggleIndentGuides, "インデントガイドの表示（オン⇔オフ）", EditorCommandGroup.View, EditorCommandNeeds.None),
        new(ToggleCurrentLine, "カーソル行の強調（オン⇔オフ）", EditorCommandGroup.View, EditorCommandNeeds.None),
        new(ToggleWhitespace, "全角スペース・行末スペースの強調（オン⇔オフ）", EditorCommandGroup.View, EditorCommandNeeds.None),
        new(ToggleInlayHints, "インレイヒント（引数名・型）の表示（オン⇔オフ）", EditorCommandGroup.View, EditorCommandNeeds.None),
        new(ToggleAutoClosePairs, "括弧・引用符を自動で閉じる（オン⇔オフ）", EditorCommandGroup.View, EditorCommandNeeds.None),
        new(ToggleStickyLines, "スクロールしても関数・クラスの見出し行を上に残す（オン⇔オフ）", EditorCommandGroup.View, EditorCommandNeeds.None),
        new(ToggleBreadcrumb, "パンくず（カーソルのある場所の宣言）の表示（オン⇔オフ）", EditorCommandGroup.View, EditorCommandNeeds.None),
        new(ToggleYankHighlight, "ヤンクした範囲を一瞬光らせる（オン⇔オフ）", EditorCommandGroup.View, EditorCommandNeeds.None),
        new(ToggleRainbowBrackets, "括弧を入れ子の深さで色分けする（オン⇔オフ）", EditorCommandGroup.View, EditorCommandNeeds.None),
        new(ToggleSmoothScrolling, "スクロールを滑らかにする（オン⇔オフ）", EditorCommandGroup.View, EditorCommandNeeds.None),
        new(ToggleGitBlame, "Git blame の列を表示／隠す", EditorCommandGroup.View, EditorCommandNeeds.FileEditor),
    ];

    private static readonly Dictionary<string, EditorCommand> ById = All.ToDictionary(c => c.Id, StringComparer.Ordinal);

    public static EditorCommand? Find(string id) => ById.TryGetValue(id, out var command) ? command : null;

    public static bool Contains(string id) => ById.ContainsKey(id);
}
