using sk0ya.Loomo.Core.Files;
using sk0ya.Loomo.Core.Markdown;
namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: エディタとターミナルの右クリックの組み立て（どの機能の項目をどの束に入れるか）。項目と実行は <see cref="SelectionActions"/>、
/// 表の編集ダイアログなど部屋に頼むことは下の <see cref="ISelectionActionsView"/> の実装。</summary>
public partial class ShellWindow : ISelectionActionsView {
    private SelectionActions? _selectionActionsFeature;
    private SelectionActions SelectionActions => _selectionActionsFeature ??= new SelectionActions(this, BrowserRoom, BrowserSupport, _tabs, _vm, _workspace, ClaudeInput, Provenance, SemanticSelection, _terminalSupport, this, this, this, this, this);

    /// <summary>ターミナル／エディタの選択テキストに対する右クリックアクション （「AIへ送る」＝AIバーへ即送信、「ブラウザへ送る」＝内蔵ブラウザでBing検索）。 素材を別のペインへ渡す操作はすべて「〜へ送る」で揃える（設計書 §23.3 の共通語彙）。 メニュー項目はライブラリ側の ContextMenuBuilding フックで各コントロールのネイティブメニュー末尾へ 追加する（選択があるときだけ。スタイルはライブラリが自前のメニュー様式に合わせる）。
    /// <para><b>並びは4つの束</b>——①別のペインへ送る ②コードを操作する ③このファイルを扱う ④版と実行——で、
    /// 束ごとに区切り線を<b>1本だけ</b>置く（<see cref="AddMenuGroup"/>）。以前は寄稿する
    /// <c>Add*</c> がそれぞれ区切り線を足していたため、.cs を右クリックすると区切り線7本・
    /// トップレベル19項目がネイティブ項目20項目の下に続き、1画面に収まらなかった。
    /// 3項目以上になる系統（Git・デバッグ・C#）はサブメニューへ畳む。</para></summary>
    private void OnEditorContextMenuBuilding(object? sender, EditorContextMenuBuildingEventArgs e) {
        var control = sender as VimEditorControl ?? _activeEditorTab?.Control;
        if (e.BlameLine is { } blame && control is not null) {
            SelectionActions.AddBlameCommitMenuItems(e.Menu, control, blame);
            return;
        }
        // ⓪ ネイティブ項目の取捨。右クリック位置（＝キャレット位置）は、説明ポップアップを
        //    そこへ出すためにこの時点で読む——項目を押す頃にはマウスはメニューの上にいる。
        AdjustNativeEditorMenuItems(
            e.Menu, control, control is not null ? Mouse.GetPosition(control) : new Point());
        // ① 素材を別のペインへ送る（§23.3 の「〜へ送る」）
        SelectionActions.AddMenuGroup(e.Menu, menu => SelectionActions.AddEditorSelectionSendItems(menu, control, e));
        // 「どこかへ行く」操作はコントロール側の「移動」サブメニューへ入れる。
        // Loomo の定義 Peek だけ別の場所に出ていると、移動の入口が2つに割れる。
        AddCSharpPeekMenuItem(e.NavigateMenu, control);
        // ② コードを選ぶ・書き換える
        SelectionActions.AddMenuGroup(e.Menu, menu => {
            SemanticSelection.AddSemanticSelectionMenuItems(menu, control);
            EmmetEditing.AddEmmetMenuItem(menu, control);
            AddRefactorMenuItems(menu, control);
            AddCSharpMenuItems(menu, control);
        });
        // ③ このファイルそのものを扱う
        SelectionActions.AddMenuGroup(e.Menu, menu => {
            ExcerptTabs.AddExcerptMenuItems(menu, control);
            SelectionActions.AddRunScriptMenuItem(menu, control);
            SelectionActions.AddMarkdownTableMenuItem(menu, control);
            SelectionActions.AddOpenLinkInWindowMenuItem(menu, control);
            SelectionActions.AddMarkdownPathRefactorMenuItem(menu, control);
            SelectionActions.AddCopyLocationLinkMenuItem(menu, control);
        });
        // ④ 版（Git）と実行（デバッグ）
        SelectionActions.AddMenuGroup(e.Menu, menu => {
            SelectionActions.AddGitMenuItems(menu, control);
            SelectionActions.AddDebugMenuItems(menu, control);
        });
    }
    private void OnTerminalContextMenuBuilding(object? sender, TerminalContextMenuBuildingEventArgs e) {
        // ターミナル側はエディタと違いホスト項目の区切り線を整理しないので、ここも束として足す
        // （中身が入ったときだけ、ネイティブ項目との間に区切り線が1本入る）。
        SelectionActions.AddTerminalSelectionMenuItems(sender, e);
    }

    IReadOnlyList<IReadOnlyList<string>>? ISelectionActionsView.EditMarkdownTable(MarkdownTableRegion region)
        => MarkdownTableGridWindow.Edit(this, region, ThemeManager.IsLightActive);
    IReadOnlyList<IReadOnlyList<string>>? ISelectionActionsView.InsertMarkdownTable()
        => MarkdownTableGridWindow.Insert(this, ThemeManager.IsLightActive);
    void ISelectionActionsView.OpenPathInViewer(string path) => OpenPathInViewer(path);
    void ISelectionActionsView.OpenLinkInDetachedWindow(LinkOpenTarget target) => OpenLinkTargetInDetachedWindow(target);
    DebugManagerViewModelBase ISelectionActionsView.DebugManagerFor(string? path) => ManagerForPath(path);
}
