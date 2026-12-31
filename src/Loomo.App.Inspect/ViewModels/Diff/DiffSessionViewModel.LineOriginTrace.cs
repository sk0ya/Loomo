using System.IO;
using sk0ya.Loomo.Services;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>
/// 差分の消えた行（左＝前の版の行）から、その行を入れたコミットへさかのぼる（lazygit 0.68 の「Show origin of line」）。
/// エディタの blame（§24.42）から 1 コミットの差分へ来たあと、その差分の消えた行でまた同じことをすると、名前を変えただけの
/// コミットなどの向こうへ行ける。着地はエディタの blame クリックと同じ <see cref="ShowCommitFileAsync"/>。さかのぼった道は覚えておき、
/// 同じ右クリックの「さかのぼる前のコミットへ戻る」で一段ずつ戻る（lazygit の Alt+←）。ほかの差分を開いたら道は忘れる。
/// 左右並びのときだけ（統合表示の行は前の版の行番号を持たない）。
/// </summary>
public sealed partial class DiffSessionViewModel
{
    /// <summary>さかのぼる前にいた所（範囲・帯の題・ファイル・その行の新しい側の行番号）。</summary>
    private sealed record TraceStep((string? From, string To) Range, string Label, string FilePath, int NewLine);

    private readonly Stack<TraceStep> _traceSteps = new();
    private bool _tracing;

    /// <summary>さかのぼってきた道があり、戻れるか。</summary>
    public bool CanReturnFromLineOrigin => _traceSteps.Count > 0;

    /// <summary>この VM の外の操作で表示対象が変わったら、さかのぼった道を忘れる（<see cref="SetCommitRange"/> から）。</summary>
    private void ForgetLineOriginTrace()
    {
        if (!_tracing)
            _traceSteps.Clear();
    }

    /// <summary>一段前（さかのぼる前のコミット）へ戻る。</summary>
    public async Task ReturnFromLineOriginAsync()
    {
        if (!_traceSteps.TryPop(out var step))
            return;
        await RunTracingAsync(() => ShowCommitFileAsync(step.Range.To, step.Label, step.FilePath, step.NewLine, step.Range.From));
    }

    private async Task RunTracingAsync(Func<Task> show)
    {
        _tracing = true;
        try { await show(); }
        finally { _tracing = false; }
    }

    /// <summary>左右並びの <paramref name="row"/> 行目の左（前の版）に、さかのぼれる行があるか。コミット範囲を見ているときだけ。</summary>
    public bool CanTraceLeftLineOrigin(int row)
        => LeftLineToTrace(row) is not null;

    private (GitService Git, string Revision, string Path, int Line)? LeftLineToTrace(int row)
    {
        if (!IsSideBySide || row < 0 || row >= SideRows.Count
            || SelectedFile is not { CommitFile: { Status: not 'A' } file } item || _commitRange is not { } range
            || SideRows[row] is not { LeftKind: not "Empty" } side || !int.TryParse(side.LeftLine, out var line) || line <= 0)
            return null;
        return (_git.ForItem(item), range.From ?? range.To + "^", file.OrigPath ?? file.Path, line);
    }

    /// <summary>その行を入れたコミットの差分を開き、同じ行に着地する。引けなければ（最初からある・git が答えない）知らせるだけ。</summary>
    public async Task TraceLeftLineOriginAsync(int row)
    {
        if (LeftLineToTrace(row) is not { } trace)
            return;
        // 待つ間に一覧が読み直されても戻り先がずれないよう、いまの場所は先に取っておく。
        var here = _commitRange is { } range && SelectedFile?.FullPath is { Length: > 0 } herePath
            ? new TraceStep(range, GitTargetLabel, herePath, int.TryParse(SideRows[row].RightLine, out var newLine) ? newLine : 0)
            : null;
        GitLineOrigin? origin;
        try
        {
            origin = await trace.Git.History.GetLineOriginDetailAsync(trace.Revision, trace.Path, trace.Line);
        }
        catch (Exception)
        {
            origin = null;
        }
        if (origin is null || trace.Git.RootPath is not { } root)
        {
            SetStatus("この行を入れたコミットを引けませんでした", isError: true);
            return;
        }
        if (here is not null)
            _traceSteps.Push(here);
        await RunTracingAsync(() => ShowCommitFileAsync(origin.Hash, $"コミット {DiffOpenTarget.Short(origin.Hash)}",
            Path.GetFullPath(Path.Combine(root, origin.Path)), origin.Line));
    }
}
