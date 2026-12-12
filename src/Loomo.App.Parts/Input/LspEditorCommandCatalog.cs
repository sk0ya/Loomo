using System;
using System.Collections.Generic;
using System.Linq;

namespace sk0ya.Loomo.App.Input;

/// <summary>言語サーバーの汎用操作の分類。キーボード設定・パレットで「エディタ」の中をさらに分けて見せる。</summary>
public enum LspEditorCommandGroup
{
    /// <summary>定義・実装・参照への移動。</summary>
    Navigation,
    /// <summary>整形・Quick Fix。</summary>
    Formatting,
    /// <summary>名前の変更。</summary>
    Refactor,
}

/// <summary>エディタの言語サーバー操作 1 つ。</summary>
public sealed record LspEditorCommand(
    string Id, string Title, LspEditorCommandGroup Group, string? DefaultBinding = null);

/// <summary>
/// 言語サーバーの付いたエディタならどの言語でも同じキーで動く操作（定義・参照・名前の変更・整形・Quick Fix、§36）。
/// 右クリック・コマンドパレット・キーボードが同じ ID を使う。
/// <para>ID が <c>editor.csharp.*</c> なのは、C# の IDE（2026-12-12 撤去）の一覧から生まれた名残。
/// 利用者のキーの上書きが ID で保存されているので変えない。</para>
/// </summary>
public static class LspEditorCommandCatalog
{
    public const string Rename = "editor.csharp.rename";
    public const string GoToDefinition = "editor.csharp.goToDefinition";
    public const string PeekDefinition = "editor.csharp.peekDefinition";
    public const string GoToImplementation = "editor.csharp.goToImplementation";
    public const string GoToTypeDefinition = "editor.csharp.goToTypeDefinition";
    public const string GoToDeclaration = "editor.csharp.goToDeclaration";
    public const string FindReferences = "editor.csharp.findReferences";
    public const string Format = "editor.csharp.format";
    public const string QuickFix = "editor.csharp.quickFix";

    public static IReadOnlyList<LspEditorCommand> All { get; } =
    [
        new(Rename, "名前を変更", LspEditorCommandGroup.Refactor, "Shift+F6"),
        new(GoToDefinition, "定義へ移動", LspEditorCommandGroup.Navigation, "F12"),
        new(PeekDefinition, "定義をPeek表示", LspEditorCommandGroup.Navigation, "Ctrl+Shift+I"),
        new(GoToImplementation, "実装へ移動", LspEditorCommandGroup.Navigation, "Ctrl+Alt+B"),
        new(GoToTypeDefinition, "型定義へ移動", LspEditorCommandGroup.Navigation, "Ctrl+Shift+B"),
        new(GoToDeclaration, "宣言へ移動", LspEditorCommandGroup.Navigation, "Ctrl+B"),
        new(FindReferences, "参照を検索", LspEditorCommandGroup.Navigation, "Alt+F7"),
        new(Format, "ドキュメントを整形", LspEditorCommandGroup.Formatting, "Ctrl+Alt+L"),
        new(QuickFix, "Quick Fixを表示", LspEditorCommandGroup.Formatting, "Alt+Enter"),
    ];

    public static bool Contains(string id)
        => All.Any(command => string.Equals(command.Id, id, StringComparison.Ordinal));

    /// <summary>エディタのフォーカス中に受けてよいか。<paramref name="vimEnabled"/> のとき、
    /// 宣言へ移動（既定 Ctrl+B）は Vim のページ送りへ譲る。</summary>
    public static bool AcceptsInEditor(string commandId, bool vimEnabled)
        => Contains(commandId) && !(vimEnabled && commandId == GoToDeclaration);

    /// <summary>エディタ自身が持つコマンド名に対応する操作か。</summary>
    public static string? NativeEditorCommandFor(string commandId)
        => commandId switch
        {
            Rename => "Rename",
            Format => "Format",
            QuickFix => "QuickFix",
            _ => null,
        };
}
