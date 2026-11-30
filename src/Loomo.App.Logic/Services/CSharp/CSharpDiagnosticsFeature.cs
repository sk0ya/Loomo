using Editor.Controls;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.CSharp.Configuration;
using sk0ya.Loomo.CSharp.Projects;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// C# の手元の診断（StyleCop・コンパイラのフォールバック）をエディタの行と「問題」へ出す。
/// </summary>
internal sealed partial class CSharpDiagnosticsFeature
{
    private readonly RoomTabs _tabs;
    private readonly ShellViewModel _vm;
    private readonly sk0ya.Loomo.CSharp.Projects.ISolutionModelService? _solutionModel;
    private readonly IRoomWindow window;

    private readonly sk0ya.Loomo.CSharp.Configuration.StyleCopDiagnosticService _styleCopDiagnostics;
    private readonly sk0ya.Loomo.CSharp.Configuration.CSharpCompilerDiagnosticService _compilerDiagnostics;
    private readonly sk0ya.Loomo.CSharp.Configuration.StyleCopCodeFixService _styleCopCodeFix;

    public CSharpDiagnosticsFeature(sk0ya.Loomo.CSharp.Configuration.StyleCopDiagnosticService styleCopDiagnostics, sk0ya.Loomo.CSharp.Configuration.CSharpCompilerDiagnosticService compilerDiagnostics, sk0ya.Loomo.CSharp.Configuration.StyleCopCodeFixService styleCopCodeFix, RoomTabs tabs, ShellViewModel vm, sk0ya.Loomo.CSharp.Projects.ISolutionModelService? solutionmodel, IRoomWindow window)
    {
        _styleCopDiagnostics = styleCopDiagnostics;
        _compilerDiagnostics = compilerDiagnostics;
        _styleCopCodeFix = styleCopCodeFix;
        _tabs = tabs;
        _vm = vm;
        _solutionModel = solutionmodel;
        this.window = window;
    }

    private System.Windows.Threading.Dispatcher Dispatcher => window.Window.Dispatcher;
    private List<EditorTab> _editorTabs => _tabs.Editors;
    private IReadOnlyDictionary<string, string> FindOpenCSharpEditorTexts() => _tabs.OpenCSharpTexts();

    /// <summary>Loomo.CSharpのStyleCopフォールバックを各C#バッファへ同期する。</summary>
    private readonly Dictionary<VimEditorControl, EditorDiagnosticSession> _diagnosticSessions = [];

    /// <summary>エディタごとの診断のまとまり（開いているエディタだけ）。</summary>
    public IReadOnlyDictionary<VimEditorControl, EditorDiagnosticSession> Sessions => _diagnosticSessions;
    private CSharpDiagnosticAnalysisController? _diagnosticAnalysis;
    private CSharpDiagnosticPresentationController? _diagnosticPresentation;

    private CSharpDiagnosticAnalysisController DiagnosticAnalysis
        => _diagnosticAnalysis ??= new CSharpDiagnosticAnalysisController(
            Dispatcher, _styleCopDiagnostics, _compilerDiagnostics,
            GetDiagnosticSession, RefreshStyleCopPresentation,
            path => _solutionModel?.ProjectForFile(path),
            () => _solutionModel?.Current, FindOpenCSharpEditorTexts);

    private CSharpDiagnosticPresentationController DiagnosticPresentation
        => _diagnosticPresentation ??= new CSharpDiagnosticPresentationController(
            _diagnosticSessions, _vm.Debug.Problems, _vm.TsIde.Problems,
            control => DiagnosticAnalysis.Cancel(control));
    private CSharpEditorQuickFixCoordinator? _quickFixCoordinator;

    public CSharpEditorQuickFixCoordinator QuickFixCoordinator
        => _quickFixCoordinator ??= new CSharpEditorQuickFixCoordinator(
            () => _solutionModel?.Current, _styleCopCodeFix,
            EnsureCSharpDiagnosticAnalysisScheduled, FindOpenCSharpEditorTexts);

    public void InitializeCSharpDiagnosticsWiring()
    {
        if (_solutionModel is not null)
            _solutionModel.Changed += OnCSharpSolutionChanged;
    }

    private void OnCSharpSolutionChanged(object? sender, SolutionModel model)
    {
        foreach (var tab in _editorTabs.Where(tab => tab.IsRealized))
            ScheduleStyleCopAnalysis(tab.Control);
    }

    public void OnStyleCopLspDiagnosticsChanged(object? sender, EventArgs e)
    {
        if (sender is not VimEditorControl control || control.FilePath is not { Length: > 0 } path)
            return;

        if (!string.Equals(Path.GetExtension(path), ".cs", StringComparison.OrdinalIgnoreCase))
        {
            RefreshStyleCopPresentation(control);
            return;
        }

        var fullPath = Path.GetFullPath(path);
        // ここで版を「本文に合わせるだけ」にしてはいけない。解析を一つも待たない版は<b>診断0件のまま確定</b>し、
        // 走っている解析の結果まで版違いで捨ててしまう。ずれていたら解析ごと開始し直すのが正しい。
        var session = EnsureCSharpDiagnosticAnalysisScheduled(control, fullPath, control.Text);
        if (!DiagnosticAnalysis.TryPublishLanguageServerDiagnostics(control, session))
            return;
    }

    public void ScheduleStyleCopAnalysis(VimEditorControl control)
        => DiagnosticAnalysis.Schedule(control, ClearStyleCopPresentation);

    public void RefreshStyleCopPresentation(VimEditorControl control)
        => DiagnosticPresentation.Refresh(control);

    public void ClearStyleCopPresentation(VimEditorControl control)
        => DiagnosticPresentation.Clear(control);

    public EditorDiagnosticSession GetDiagnosticSession(VimEditorControl control)
        => DiagnosticPresentation.GetSession(control);

    public EditorDiagnosticSession EnsureCSharpDiagnosticAnalysisScheduled(
        VimEditorControl control, string filePath, string text)
        => DiagnosticAnalysis.EnsureScheduled(control, filePath, text, ScheduleStyleCopAnalysis);

    public void DisposeCSharpDiagnosticsWiring()
    {
        if (_solutionModel is not null)
            _solutionModel.Changed -= OnCSharpSolutionChanged;
        DiagnosticAnalysis.CancelAll();
        DiagnosticPresentation.ClearAll();
    }
}
