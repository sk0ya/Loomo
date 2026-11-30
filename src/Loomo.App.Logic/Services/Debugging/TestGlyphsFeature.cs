using System.IO;
using sk0ya.Loomo.App.ViewModels;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// エディタの行の左のテストの印（▶・✓・✗）。押せばそのテストを実行・デバッグする。
/// </summary>
internal sealed partial class TestGlyphsFeature
{
    private readonly RoomTabs _tabs;
    private readonly ShellViewModel _vm;
    private readonly IWorkspaceService _workspace;
    private readonly ClaudeInputSender ClaudeInput;
    private readonly IRoomDiff diff;
    private readonly IRoomEditors editors;
    private readonly IRoomWindow window;

    private readonly Func<string?, DebugManagerViewModelBase> ManagerForPath;

    /// <param name="managerForPath">そのファイルのテスト・デバッグを受け持つペインの管理（.ts/.js 系→TS IDE、それ以外→IDE）。</param>
    public TestGlyphsFeature(Func<string?, DebugManagerViewModelBase> managerForPath, RoomTabs tabs, ShellViewModel vm, IWorkspaceService workspace, ClaudeInputSender claudeInput, IRoomDiff diff, IRoomEditors editors, IRoomWindow window)
    {
        ManagerForPath = managerForPath;
        _tabs = tabs;
        _vm = vm;
        _workspace = workspace;
        ClaudeInput = claudeInput;
        this.diff = diff;
        this.editors = editors;
        this.window = window;
    }

    private System.Windows.Threading.Dispatcher Dispatcher => window.Window.Dispatcher;
    private List<EditorTab> _editorTabs => _tabs.Editors;
    private EditorTab? _activeEditorTab => _tabs.ActiveEditor;
    private void ShowDiff(DiffOpenTarget target, bool takeFocus = true) => diff.Show(target, takeFocus);
    private VimEditorControl? FocusedEditorControl() => editors.FocusedControl;

    /// <summary>エディタのガターに出す「テスト実行 ▶ ／結果」グリフの配線（ブレークポイント列と同じ流儀）。 テストの正本はテストエクスプローラの VM（dotnet=<see cref="ViewModels.DebugTestsViewModel"/> / TypeScript・Python=<see cref="ViewModels.ScriptTestsViewModel"/>）が持ち、エディタは表示して押されたことを伝えるだけ。 ファイルの管轄は <see cref="ManagerForPath"/> と同じ拡張子で振り分ける。
    /// <para><b>再送の契機は 3 つ。</b>(1) テスト一覧・状態が変わったとき（<c>TestsChanged</c>＝走査の再収集・実行の開始と完了）、 (2) 本文が変わったとき（<c>BufferChanged</c>＝編集。Background 優先度で1フレームぶんにまとめる）、 (3) <b>ファイルを読み込んだとき</b>（<see cref="LoadEditorFile"/>／セッション復元）。
    /// (3) が要るのは、<c>VimEditorControl.LoadFile</c> がグリフを捨てるのに <c>BufferChanged</c> を<b>発火しない</b>ため。 これを落とすと、開いた直後や外部変更の読み直し（ブランチ切替・一括置換・外での書き換え）でガターが空のまま残る。<b>読み込みの後始末は <c>AfterEditorFileLoaded</c> が Loomo 側の唯一の漏斗</b>なので、 <c>control.LoadFile</c> を直に呼ぶ経路を増やさないこと（増やすならそこでも再送する）。 内容が同じなら Editor 側が no-op にするので、送りすぎる分には害がない。</para>
    /// <para><b>列の出し入れ。</b>テストソースでないファイルではガター列を無効化する（列幅 0＝本文左端を動かさない）。 いったんテストが見つかったファイルでは 0 件になっても畳まない——編集途中でパーサが拾えなくなるたびに 列が開閉して本文が左右に動くため（<see cref="EditorTestGlyphColumns"/>）。</para>
    /// <para><b>切り離しウィンドウ。</b>複製エディタも <c>BuildEditorControl</c> を通るので同じ配線が乗り、 <see cref="LoadEditorFile"/> 経由で初回のグリフも出る。ただしメインのタブ一覧（<c>_editorTabs</c>）には 居ないため、配線したコントロールを弱参照で控えて一斉再送の宛先にする。</para></summary>
    /// <summary>テストグリフを配線済みのエディタ（切り離し窓の複製も含む）。参照は弱く持ち、
    /// 死んだものは再送のたびに掃除する——閉じた窓のコントロールを掴んで生かし続けないため。
    /// <para>ブレークポイント側の <see cref="RealizedEditorControls"/>（<c>_editorTabs</c> 由来）とは
    /// <b>母集団が違う</b>（あちらは切り離し窓を含まない）。1 本に寄せるとブレークポイントの挙動まで
    /// 変わるので、統合は別の変更に分けている。</para></summary>
    private EditorTestGlyphController _testGlyphController = null!;
    public void Start() {
        _testGlyphController = new EditorTestGlyphController(
            _workspace, TestExplorerForPath,
            path => EditorCoverageMarkerMapper.ForPath(path, _vm.Debug.Tests.CoverageFiles),
            Dispatcher, ToastService.Info, ToastService.Error);
        _vm.Debug.Tests.TestsChanged += _testGlyphController.SyncAll;
        _vm.Debug.Tests.CoverageChanged += _testGlyphController.SyncAll;
        _vm.TsIde.Tests.TestsChanged += _testGlyphController.SyncAll;
        _vm.Debug.PyTests.TestsChanged += _testGlyphController.SyncAll;
        // ワークスペースが変われば「どのファイルがテストソースか」の記憶も捨てる。
        _workspace.FoldersChanged += (_, _) => _testGlyphController.ResetColumns();
        // 問題・失敗したテスト・Git・Diff の一覧から Claude Code へ（§24.112）。別窓の一覧からもここで受ける。
        ClaudeHandoff.Instance.Requested += ClaudeInput.OnHandoffRequested;
        window.Window.Closed += (_, _) => ClaudeHandoff.Instance.Requested -= ClaudeInput.OnHandoffRequested;
    }
    /// <summary>失敗したテストの期待値と実際を Diff ペインへ（§24.110）。どのテスト一覧（別窓も）からでもここで受ける。</summary>
    public void OnTestAssertionCompareRequested(DiffComparison comparison)
        => ShowDiff(new DiffOpenTarget.Comparison(comparison));
    /// <summary>そのファイルのテストを持つエクスプローラ（.ts/.js 系→TS IDE、.py→IDE ペインの pytest 枠、それ以外→dotnet）。
    /// ペインの振り分けはデバッグ（<see cref="ManagerForPath"/>）と同じ表を使う——同じファイルが両方に属することはない。</summary>
    private ITestExplorer TestExplorerForPath(string? path)
        => ReferenceEquals(ManagerForPath(path), _vm.TsIde) ? _vm.TsIde.Tests
            : path is not null && path.EndsWith(".py", StringComparison.OrdinalIgnoreCase) ? _vm.Debug.PyTests
            : _vm.Debug.Tests;
    public void WireEditorForTestGlyphs(VimEditorControl control) {
        _testGlyphController.WireEditor(control);
    }
    public void SyncEditorTestGlyphs(VimEditorControl control) => _testGlyphController.SyncEditor(control);
    /// <summary>キャレット行のテストを実行する（ショートカット／コマンドパレットの実体）。
    /// ▶ はマウス専用なので、キーボード・支援技術からの実行経路はこちらが受け持つ。</summary>
    public void RunTestAtCaret() {
        _testGlyphController.RunTestAtCaret(ActiveTestEditor());
    }
    /// <summary>キャレット行のテストをデバッガの下で実行する（Rider の「Debug Unit Tests」）。</summary>
    public void DebugTestAtCaret() {
        _testGlyphController.DebugTestAtCaret(ActiveTestEditor());
    }
    /// <summary>キャレット行のテスト（コマンドパレットの出し分け用。無ければ null＝項目を出さない）。
    /// 対象エディタの決め方は意味的な選択（§24.9）と同じ <see cref="SemanticSelection.FocusedEditorControl"/> に揃える
    /// ——分割・切り離しでも「いま打っているエディタ」に効かせるため。</summary>
    private VimEditorControl? ActiveTestEditor()
        => FocusedEditorControl() ?? (_activeEditorTab is { IsRealized: true } tab ? tab.Control : null);

    public (ITestExplorer Explorer, TestItemViewModel Test)? ActiveEditorTestAtCaret()
        => _testGlyphController.TestAtCaret(ActiveTestEditor());
}
