namespace sk0ya.Loomo.App.Views;

/// <summary>
/// ShellWindow: Grabble のペイン（思いついたことを1行ずつ入力すると、Claude が話題ごとに整理する道具）。
/// ページの頼みに答えるのは <see cref="GrabbleFeature"/>、ペインの中身は <see cref="GrabblePaneView"/>。ここは結線だけ：
/// 中身は見えてから作り、前に出ている部屋が変わったらその部屋のメモへ切り替え、閉じるときに積んである保存を書き終える。
/// </summary>
public partial class ShellWindow {
    private GrabbleFeature? _grabble;
    private GrabbleFeature Grabble => _grabble ??= new GrabbleFeature();

    private void InitializeGrabble() {
        DeferPaneContent(GrabblePaneHost, () => {
            var view = new GrabblePaneView(Grabble);
            view.SetWorkspace(_vm.Workspaces.ActiveWorkspace?.Id);
            return view;
        });
        _vm.Workspaces.WorkspaceActivated += (_, workspace) => RealizedGrabblePane()?.SetWorkspace(workspace.Id);
        Closed += (_, _) => _grabble?.Flush();
    }

    /// <summary>作ってあれば中身（作っていなければ null——部屋を切り替えただけで作らない）。</summary>
    private GrabblePaneView? RealizedGrabblePane() => GrabblePaneHost.Content as GrabblePaneView;

    /// <summary>人間が Grabble を開く（パレット・キー）。ペインを出して前へ。</summary>
    private void OpenGrabble() {
        EnsurePaneVisibleOrSwapTopLeft(PaneKind.Grabble);
        FocusShownPane(PaneKind.Grabble);
    }

    private void OnReloadGrabble(object sender, RoutedEventArgs e) => PaneContent<GrabblePaneView>(GrabblePaneHost).Reload();
}
