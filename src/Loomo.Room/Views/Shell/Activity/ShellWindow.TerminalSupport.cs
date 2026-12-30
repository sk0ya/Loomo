namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: Terminal ペインの右側に出すターミナルサポート（§39.6）を組み立てる。「会話・出力」は
/// <see cref="TerminalSupportFeature"/>、「分析」「構成」はハーネス（§37）、開閉と幅は <see cref="PaneSideLayout"/>。</summary>
public partial class ShellWindow {
    private readonly TerminalSupportViewModel _terminalSupport = new();
    private TerminalSupportFeature? _terminalSupportFeature;
    private TerminalSupportFeature TerminalSupport => _terminalSupportFeature ??= new TerminalSupportFeature(
        _terminalSupport, TerminalSide.SupportHost, EditorSupportPreviewFolder, _workspace, _paneActivity, TerminalStatus,
        TerminalOutputs, ClaudeInput, Provenance, this, this, this, this);

    private TerminalSideViewModel? _terminalSideModel;
    private TerminalSideViewModel TerminalSideModel => _terminalSideModel ??= new TerminalSideViewModel(_vm.Harness);

    private PaneSide CreateTerminalSide() => new(
        PaneFocusTarget.Viewport(PaneKind.Terminal, new Guid("5d1f6a52-7c0e-4c1b-9d57-2f0c6f1f3a90")),
        TerminalSideModel, TerminalContentHost, TerminalSide,
        () => {
            if (TerminalSideModel.ShowsHarness)
                PaneContent<HarnessPaneView>(TerminalSide.HarnessHost).FocusList();
            else
                PaneFocusElementResolver.FocusFirstFocusable(TerminalSide);
        });

    private void InitializeTerminalSupport() {
        TerminalSide.DataContext = TerminalSideModel;
        TerminalSide.SupportHost.DataContext = _terminalSupport;
        TerminalSide.HarnessHost.DataContext = _vm.Harness;
        var side = SideOf(PaneKind.Terminal)!;
        WirePaneSide(side, TerminalSideGrid, TerminalSideSplitter);
        WirePaneSideToggle(side, TerminalSideToggle);
        TerminalSupport.Start();
    }

    /// <summary>Terminal ペインを出し、その右側に会話・出力かハーネスを見せて、焦点を移す。</summary>
    private void ShowTerminalSide(bool harness) {
        TerminalSideModel.ShowsHarness = harness;
        ShowPaneSide(PaneKind.Terminal);
    }

    private void RequestTerminalSupportRefresh() => _terminalSupportFeature?.RequestRefresh();
}
