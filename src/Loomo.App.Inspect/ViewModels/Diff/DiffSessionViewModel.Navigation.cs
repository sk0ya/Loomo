using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using sk0ya.Loomo.Core.Abstractions;
using sk0ya.Loomo.Core.Diff;
using sk0ya.Loomo.Services;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>DiffSessionViewModel の差分ナビゲーションパート：次/前の変更へのジャンプ、
/// ファイル跨ぎ、自動ジャンプ、変更ブロックのアンカー算出。</summary>
public sealed partial class DiffSessionViewModel
{
    // ===== 差分ナビゲーション（次/前の変更へジャンプ） =====

    /// <summary>差分本体の指定行（変更ブロックの先頭）までスクロールしてほしいことを View へ伝える。</summary>
    public event Action<int>? ScrollToRowRequested;

    /// <summary>ファイルを開いた／表示形式を切り替えたことを View へ伝える。View は差分の組み立てが
    /// 整ってから <see cref="JumpToFirstChange"/> を呼んで最初の変更へ自動ジャンプする。</summary>
    public event Action? AutoJumpRequested;

    /// <summary>「次/前の変更」の現在位置（<see cref="ChangeAnchors"/> の並びでのインデックス）。
    /// 書き換えは <see cref="SetChangeCursor"/> / <see cref="ResetChangeCursor"/> だけ（表示用の2つを一緒に動かす）。</summary>
    private int _changeCursor = -1;

    /// <summary>いま ↑↓ で選んでいる変更ブロックの先頭（<see cref="ChangeAnchors"/> と同じ単位。無ければ -1）。
    /// キャレットを置くだけでは、読み取り専用の左やフォーカスの無いエディタでは見えず「どれに飛んだのか」が
    /// 分からなかったので、View はこれでブロックごと枠を引く。</summary>
    [ObservableProperty] private int _currentChangeAnchor = -1;

    /// <summary>ヘッダーの ∧∨ の横に出す現在位置（「2 / 7」）。何番目のファイルかは一覧の見出し（<see cref="FileListHeader"/>）。
    /// まだ飛んでいなければ空。</summary>
    [ObservableProperty] private string _changePositionLabel = "";

    private void SetChangeCursor(int cursor, IReadOnlyList<int> anchors)
    {
        _changeCursor = cursor;
        var valid = cursor >= 0 && cursor < anchors.Count;
        CurrentChangeAnchor = valid ? anchors[cursor] : -1;
        ChangePositionLabel = valid ? PositionLabel(cursor, anchors.Count) : "";
    }

    private static string PositionLabel(int cursor, int count) => $"{cursor + 1} / {count}";

    private void ResetChangeCursor()
    {
        _changeCursor = -1;
        CurrentChangeAnchor = -1;
        ChangePositionLabel = "";
    }

    /// <summary>
    /// 変更ブロックの先頭 <paramref name="anchor"/> から、そのブロックの最後の行まで（<see cref="ChangeAnchors"/> と
    /// 同じ「変更行」の数え方）。レンダリング表示・範囲外では <paramref name="anchor"/> そのもの。
    /// </summary>
    public int ChangeBlockEnd(int anchor)
    {
        if (IsMarkdownRenderActive || anchor < 0) return anchor;
        var end = anchor;
        while (IsChangeRow(end + 1)) end++;
        return end;
    }

    /// <summary>いま出している形式の <paramref name="index"/> 行目が変更の行か（範囲の外は false）。</summary>
    private bool IsChangeRow(int index) => IsSideBySide
        ? index < SideRows.Count && IsSideChangeRow(SideRows[index])
        : index < DiffRows.Count && DiffRows[index].Kind is ("Added" or "Removed");

    private static bool IsSideChangeRow(DiffSideRowVm row)
        => row.LeftKind is "Removed" or "Empty" || row.RightKind is "Added" or "Empty";

    /// <summary>ファイル跨ぎで前のファイルへ移ったとき、自動ジャンプ先を「最後の変更」にするフラグ。</summary>
    private bool _pendingJumpToLast;

    /// <summary>blame クリック等からの「このファイルの新側この行へ」の保留ジャンプ（1始まり・-1 は無し）。
    /// 対象ファイル（<see cref="_pendingJumpFile"/>）の差分が組み上がった自動ジャンプ時に消費する。</summary>
    private int _pendingJumpNewLine = -1;
    private DiffFileItem? _pendingJumpFile;

    [RelayCommand]
    private void JumpToNextChange() => JumpChange(forward: true);

    [RelayCommand]
    private void JumpToPrevChange() => JumpChange(forward: false);

    /// <summary>
    /// ファイルを開いた／表示形式を切り替えた直後の自動ジャンプ先へ飛ぶ。通常は最初の変更、
    /// ファイル跨ぎで前のファイルへ移った直後（<see cref="_pendingJumpToLast"/>）だけ最後の変更。
    /// </summary>
    public void JumpToAutoTarget()
    {
        // 章で読んでいるときは章の頭から（∧ で前の章へ戻ったときだけ最後の変更から）。
        if (IsChapterView && !_pendingJumpToLast)
        {
            ScrollToRowRequested?.Invoke(0);
            return;
        }
        // 通しで読んでいるときは、選んでいるファイルの見出しから見せる（§24.50）。
        if (IsContinuous && !IsChapterView && TryScrollToContinuousFile(SelectedFile))
            return;
        // blame からのピンポイントジャンプ：対象ファイルが選択されたままなら該当行へ。
        // 行が見つからないとき（コンテキスト外など）は消費せず通常の自動ジャンプへ落とす
        // （別ファイル読込の古い通知で走った場合も、対象ファイルの読込完了時にやり直せる）。
        if (_pendingJumpNewLine > 0 && ReferenceEquals(SelectedFile, _pendingJumpFile)
            && JumpToNewSideLine(_pendingJumpNewLine))
        {
            _pendingJumpNewLine = -1;
            _pendingJumpFile = null;
            return;
        }

        if (_pendingJumpToLast)
        {
            _pendingJumpToLast = false;
            JumpToLastChange();
        }
        else
        {
            JumpToFirstChange();
        }
    }

    /// <summary>最初の変更ブロックへジャンプする（ファイル跨ぎはしない）。</summary>
    public void JumpToFirstChange() => JumpToChange(0, ChangeAnchors());

    /// <summary>最後の変更ブロックへジャンプする（前のファイルへ跨いだ直後用。ファイル跨ぎはしない）。</summary>
    private void JumpToLastChange()
    {
        var anchors = ChangeAnchors();
        JumpToChange(anchors.Count - 1, anchors);
    }

    private void JumpToChange(int cursor, IReadOnlyList<int> anchors)
    {
        if (anchors.Count == 0) { ResetChangeCursor(); return; }
        SetChangeCursor(cursor, anchors);
        ScrollToRowRequested?.Invoke(anchors[cursor]);
    }

    /// <summary>
    /// 次/前の変更へジャンプする。現在ファイルの端を越えるときは隣のファイルへ移り、
    /// 次方向なら次ファイルの最初の変更、前方向なら前ファイルの最後の変更へ飛ぶ。
    /// </summary>
    private void JumpChange(bool forward)
    {
        var anchors = ChangeAnchors();
        var next = _changeCursor + (forward ? 1 : -1);
        if (next >= 0 && next < anchors.Count)
            JumpToChange(next, anchors);
        else
            MoveToAdjacentFile(forward);
    }

    /// <summary>隣のファイルを選択し、その差分の最初／最後の変更へ自動ジャンプさせる（端なら何もしない）。</summary>
    private void MoveToAdjacentFile(bool forward)
    {
        if (IsChapterView)
        {
            MoveToAdjacentChapter(forward);
            return;
        }
        // 通しで読んでいる間は全ファイルが 1 本に並んでいるので、端はほんとうの端（隣へ移らない）。
        if (SelectedFile is null || IsContinuous) return;
        var idx = Files.IndexOf(SelectedFile);
        var nextIdx = forward ? idx + 1 : idx - 1;
        if (idx < 0 || nextIdx < 0 || nextIdx >= Files.Count) return;
        _pendingJumpToLast = !forward; // 前方向は移動先の「最後の変更」から見せる
        SelectedFile = Files[nextIdx]; // 選択変更→差分読込→自動ジャンプ（JumpToAutoTarget）
    }

    /// <summary>
    /// 差分本体の「新側の行番号」が <paramref name="newLine"/> の行までスクロールする。
    /// 完全一致が無ければ手前で最も近い行へ。新側に一度も現れない（統合表示のコンテキスト外など）
    /// ときは false を返す。
    /// </summary>
    private bool JumpToNewSideLine(int newLine)
    {
        // レンダリング表示にはテキスト行が無い（組み立てていない行を当てると、隠れた古い行へ飛んだことにされる）。
        if (IsMarkdownRenderActive) return false;
        var (best, bestLine) = (-1, int.MinValue);
        foreach (var (row, line) in NewSideLines())
            if (line <= newLine && line > bestLine)
                (best, bestLine) = (row, line);
        if (best < 0) return false;
        ResetChangeCursor(); // 次/前の変更ジャンプは先頭からやり直す
        ScrollToRowRequested?.Invoke(best);
        return true;
    }

    /// <summary>変更ブロック（連続する追加/削除/空セルのかたまり）の先頭行インデックス一覧。
    /// レンダリング表示中は行ではなく<b>ページ内の変更グループ番号</b>（0..n-1）で、ビューはそれをページのスクロールに読み替える。</summary>
    private List<int> ChangeAnchors()
    {
        // レンダリング表示中はテキスト行を組み立てていない（DiffRows/SideRows は前の表示の残りか空）。
        // それを数えると、隠れた行へ「飛んだ」ことになって画面は動かないか、いきなり次のファイルへ移る。
        if (IsMarkdownRenderActive)
            return Enumerable.Range(0, MarkdownRenderChangeCount).ToList();
        var rows = IsSideBySide ? SideRows.Count : DiffRows.Count;
        return Enumerable.Range(0, rows).Where(i => IsChangeRow(i) && (i == 0 || !IsChangeRow(i - 1))).ToList();
    }

    /// <summary>新側の行番号を持つ行（行の添字と番号）。左右表示は行が番号を直接持ち、統合表示は @@ の見出しから数える
    /// （Added/Context が新側の 1 行を消費する）。</summary>
    private IEnumerable<(int Row, int Line)> NewSideLines()
    {
        var next = -1;
        for (var i = 0; i < (IsSideBySide ? SideRows.Count : DiffRows.Count); i++)
        {
            if (IsSideBySide)
            {
                if (int.TryParse(SideRows[i].RightLine, out var line)) yield return (i, line);
            }
            else if (DiffRows[i].Kind == "Gap")
            {
                if (SideBySideDiff.TryParseHunkStarts(DiffRows[i].Text, out _, out var start)) next = start;
            }
            else if (next >= 0 && DiffRows[i].Kind is ("Added" or "Context"))
                yield return (i, next++);
        }
    }
}

