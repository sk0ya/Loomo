namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: Terminal ペインの右側に出すターミナルサポート（§39.6）を組み立てる。「会話・出力」は
/// <see cref="TerminalSupportFeature"/>、「分析」「構成」はハーネス（§37）、開閉と幅は <see cref="TerminalSideLayout"/>。</summary>
public partial class ShellWindow {
    private readonly TerminalSupportViewModel _terminalSupport = new();
    private TerminalSupportFeature? _terminalSupportFeature;
    private TerminalSupportFeature TerminalSupport => _terminalSupportFeature ??= new TerminalSupportFeature(
        _terminalSupport, TerminalSide.SupportHost, EditorSupportPreviewFolder, _workspace, _paneActivity, TerminalStatus,
        TerminalOutputs, ClaudeInput, Provenance, this, this, this, this);

    private TerminalSideViewModel? _terminalSideModel;
    private TerminalSideViewModel TerminalSideModel => _terminalSideModel ??= new TerminalSideViewModel(_vm.Harness);

    /// <summary>焦点の位置としての右側。ペインは Terminal のまま、ビューポートの ID だけで見分ける。</summary>
    private static readonly PaneFocusTarget TerminalSideFocus = PaneFocusTarget.Viewport(
        PaneKind.Terminal, new Guid("5d1f6a52-7c0e-4c1b-9d57-2f0c6f1f3a90"));

    private void InitializeTerminalSupport() {
        TerminalSide.DataContext = TerminalSideModel;
        TerminalSideToggle.DataContext = TerminalSideModel;
        TerminalSide.SupportHost.DataContext = _terminalSupport;
        TerminalSide.HarnessHost.DataContext = _vm.Harness;
        _ = new TerminalSideLayout(TerminalSideModel, TerminalSideGrid, TerminalSideSplitter, TerminalSide);
        TerminalSideModel.StateChanged += (_, _) => SaveActiveWorkspaceSnapshot();
        TerminalSideToggle.Click += (_, _) => {
            // 右側に居たまま閉じたら、打鍵の行き先をターミナルへ戻す。
            if (!TerminalSideModel.IsOpen && _focusedRegion == TerminalSideFocus)
                FocusPane(PaneKind.Terminal);
        };
        TerminalSupport.Start();
    }

    /// <summary>Terminal ペインを出し、その右側に会話・出力かハーネスを見せて、焦点を移す。</summary>
    private void ShowTerminalSide(bool harness) {
        EnsurePaneVisibleOrSwapTopLeft(PaneKind.Terminal);
        TerminalSideModel.Open(harness);
        FocusTerminalSide();
    }

    /// <summary>中身は初めて見えたときに作るので、並べ終わってから焦点を移す。</summary>
    private void FocusTerminalSide() => Dispatcher.BeginInvoke(DispatcherPriority.Input, () => {
        if (!TerminalSide.IsVisible)
            return;
        if (TerminalSideModel.ShowsHarness)
            PaneContent<HarnessPaneView>(TerminalSide.HarnessHost).FocusList();
        else
            PaneFocusElementResolver.FocusFirstFocusable(TerminalSide);
    });

    /// <summary>焦点が右側にあれば閉じて、ターミナルへ戻る（ペインを閉じるキー）。</summary>
    private bool CloseFocusedTerminalSide() {
        if (_focusedRegion != TerminalSideFocus || !TerminalSideModel.IsOpen)
            return false;
        TerminalSideModel.IsOpen = false;
        FocusPane(PaneKind.Terminal);
        return true;
    }

    private void RequestTerminalSupportRefresh() => _terminalSupportFeature?.RequestRefresh();
}
