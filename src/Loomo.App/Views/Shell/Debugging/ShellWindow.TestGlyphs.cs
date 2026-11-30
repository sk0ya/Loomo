namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: <see cref="TestGlyphsFeature"/> を組み立てる。</summary>
public partial class ShellWindow {
    private TestGlyphsFeature? _testGlyphsFeature;
    private TestGlyphsFeature TestGlyphs => _testGlyphsFeature ??= new TestGlyphsFeature(ManagerForPath, _tabs, _vm, _workspace, ClaudeInput, this, this, this);

    private void InitializeTestGlyphWiring() {
        TestGlyphs.Start();
        DebugTestsView.CompareRequested += TestGlyphs.OnTestAssertionCompareRequested;
        Closed += (_, _) => DebugTestsView.CompareRequested -= TestGlyphs.OnTestAssertionCompareRequested;
    }
}
