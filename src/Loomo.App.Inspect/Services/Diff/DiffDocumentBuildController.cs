using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows.Controls;
using System.Windows.Threading;
using sk0ya.Loomo.App.ViewModels;

namespace sk0ya.Loomo.App.Services;

/// <summary>統合表示の差分 FlowDocument の再構築を分割し、UI入力へ処理時間を返す
/// （左右並びはエディタ2つで出すので、ここでは組み立てない＝<see cref="DiffSideEditorPresenter"/>）。</summary>
internal sealed class DiffDocumentBuildController : IDisposable
{
    // 最初の 1 回は 1 画面ぶんを一度に出す（開いた直後に上が空いて見えないように）。
    private const int FirstChunkRows = 60;
    // あとは行数ではなく時間で区切る。表示中の RichTextBox に段落を足すのは 1 行 0.2ms ほど、その後のレイアウトも
    // ほぼ同じだけかかる。100 行ずつだと 1 回で 50ms 前後 UI が止まり、長い差分を開くと数秒カクついた。
    // 足す側を 6ms で切れば、レイアウトと合わせても 1 フレームに収まり、合間にキー入力・スクロールが通る。
    private const int SliceRows = 10;
    private static readonly TimeSpan StepBudget = TimeSpan.FromMilliseconds(6);

    private readonly Dispatcher _dispatcher;
    private readonly Func<DiffSessionViewModel?> _viewModel;
    private readonly DiffFlowDocumentRenderer _renderer;
    private readonly RichTextBox _unifiedBox;
    private readonly Action _beforeRebuild;
    private bool _unifiedDirty;
    private ChunkedAppendState? _unifiedBuild;

    internal DiffDocumentBuildController(
        Dispatcher dispatcher,
        Func<DiffSessionViewModel?> viewModel,
        DiffFlowDocumentRenderer renderer,
        RichTextBox unifiedBox,
        Action beforeRebuild)
    {
        _dispatcher = dispatcher;
        _viewModel = viewModel;
        _renderer = renderer;
        _unifiedBox = unifiedBox;
        _beforeRebuild = beforeRebuild;
    }

    internal bool HasPendingBuild => _unifiedDirty || _unifiedBuild is { IsRunning: true };

    internal void ScheduleUnified()
    {
        if (_unifiedDirty) return;
        _unifiedDirty = true;
        _dispatcher.BeginInvoke(new Action(() =>
        {
            _unifiedDirty = false;
            RebuildUnified();
        }), DispatcherPriority.Background);
    }

    /// <summary>行番号を添字で指定する操作の直前に、分割中の文書を組み切る。</summary>
    internal void Flush() => _unifiedBuild?.Finish();

    public void Dispose() => _unifiedBuild?.Cancel();

    private void RebuildUnified()
    {
        _unifiedBuild?.Cancel();
        _beforeRebuild();
        var viewModel = _viewModel();
        var rows = viewModel?.DiffRows.ToList() ?? [];
        var syntax = viewModel?.UnifiedSyntax ?? DiffSyntaxHighlighter.None;
        var inline = viewModel?.UnifiedInline ?? DiffInlineHighlighter.None;
        var moves = viewModel?.UnifiedMoves ?? DiffMoveHighlighter.None;
        var document = _renderer.BuildUnified(rows, syntax, inline, moves);
        _unifiedBox.Document = document.Document;
        _unifiedBuild = document.Build;
        _unifiedBuild.Step(FirstChunkRows);
        Pump(_unifiedBuild);
    }

    private void Pump(ChunkedAppendState build)
    {
        if (!build.IsRunning) return;
        _dispatcher.BeginInvoke(new Action(() =>
        {
            var started = Stopwatch.GetTimestamp();
            do build.Step(SliceRows);
            while (build.IsRunning && Stopwatch.GetElapsedTime(started) < StepBudget);
            Pump(build);
        }), DispatcherPriority.Background);
    }
}
