using sk0ya.Loomo.App.Services;

namespace sk0ya.Loomo.App.Input;

/// <summary>キーからコマンドを決めるときの部屋の様子（押した瞬間に読む）。</summary>
/// <param name="FocusedTabPane">フォーカスのある、タブを持つペイン（ターミナル／エディタ／ブラウザ）。無ければ null。</param>
/// <param name="ActiveEditorFileVimEnabled">前に出ているエディタのタブがディスクのファイルを開いて実体化していれば、その Vim の有効・無効。無ければ null。</param>
internal readonly record struct KeyboardGateState(
    bool IsPaletteOpen,
    bool IsEditorFocused,
    bool HasBrowserTab,
    PaneKind? FocusedTabPane,
    bool? ActiveEditorFileVimEnabled);

/// <summary>
/// キーからコマンドを実行してよいか（<see cref="KeyboardDispatcher"/> の最後の関門）。false ならキーは<b>消費されず</b>内側のペインへ届く。
/// ウィンドウの PreviewKeyDown から走るので、対象ペイン以外で押されたキーを黙って食べないためにある。
/// <list type="bullet">
/// <item>言語サーバーの操作（定義・参照・名前の変更など）はエディタにフォーカスがあるときだけ。</item>
/// <item>Ctrl+S はエディタにフォーカスがあるときだけ。ターミナル／ブラウザで押した Ctrl+S が、無関係なエディタタブをディスクへ書きつつそのペインにも
/// 届かない、という二重の事故を防ぐ。コマンドパレット経由の保存はこの関門を通らない。</item>
/// </list>
/// </summary>
internal static class KeyboardCommandGate
{
    public static bool CanExecute(string id, in KeyboardGateState s) => id switch
    {
        // パレットの外では「検索対象の切替」に行き先が無い。false を返せばキーは消費されないので、
        // 既定の Tab／Shift+Tab はふつうのフォーカス移動として通る（パレットの中では OnPaneNavKey が TryExecuteScoped で拾う）。
        "palette.nextScope" or "palette.previousScope" => s.IsPaletteOpen,
        "editor.save" => s.IsEditorFocused,
        // エディタの操作（並べ替え・インデント…）は、本文に触るものはエディタにフォーカスがあるときだけ。表示の切り替えはどこからでも。
        _ when EditorCommandCatalog.Find(id) is { } editorCommand
            => editorCommand.Needs == EditorCommandNeeds.None || s.IsEditorFocused,
        // Alt+K（エディタの場所を Claude へ）はエディタにフォーカスがあるときだけ。Loomo がエディタより先に取る。
        // エディタの外（ターミナルなど）では false を返し、キーは素通しになる。
        "claude.sendLocation" => s.IsEditorFocused,
        // クリップボードの履歴（Ctrl+Shift+V）はエディタにフォーカスがあるときだけ。ターミナルの Ctrl+Shift+V（貼り付け）はそのまま通す。
        "editor.pasteFromHistory" => s.IsEditorFocused,
        // ブラウザの画面を Claude へ（§24.110）。ブラウザのタブがあればどこからでも（パレットから呼ぶのが主）。
        "claude.browserScreen" => s.HasBrowserTab,
        // ブラウザのコマンド（§24.105）。写すだけのものはタブがあればどこからでも。ページを動かす・閉じるものは
        // ブラウザにフォーカスがあるときだけ——Alt+← を割り当てても、エディタで押したキーを裏のブラウザが食わないように。
        "browser.copyLink" or "browser.copyUrl" => s.HasBrowserTab,
        _ when id.StartsWith("browser.", StringComparison.Ordinal)
            => s.HasBrowserTab && s.FocusedTabPane == PaneKind.Browser,
        // 番号のタブ（§24.47）はタブを持つペインにフォーカスがあるときだけ。ほかでは Ctrl+数字を内側へ通す。
        _ when id.StartsWith("tab.goto", StringComparison.Ordinal) => s.FocusedTabPane is not null,
        "tab.moveLeft" or "tab.moveRight" => s.FocusedTabPane is not null,
        // 定義・参照・名前変更などの言語サーバーの操作（§36）は、エディタにフォーカスがあるときだけ——
        // ターミナルで押した F12 を裏のエディタのタブが拾わないように。
        _ when LspEditorCommandCatalog.Contains(id)
            => s.IsEditorFocused && s.ActiveEditorFileVimEnabled is { } vim &&
               LspEditorCommandCatalog.AcceptsInEditor(id, vim),
        _ => true,
    };
}
