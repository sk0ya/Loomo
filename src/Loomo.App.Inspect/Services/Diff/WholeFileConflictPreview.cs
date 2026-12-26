using System;
using System.Collections.Generic;
using sk0ya.Loomo.Core.Diff;

namespace sk0ya.Loomo.App.Services;

/// <summary>マーカーの無い衝突の差分の 1 行。<see cref="Kind"/> は <c>Added</c>／<c>Removed</c>／<c>Context</c>／<c>Gap</c>。</summary>
public sealed record WholeFileDiffRow(string Kind, string Prefix, string Text)
{
    /// <summary>一覧の行の読み上げ（UIA の名前）。型の中身ではなく、行そのものを読む。</summary>
    public override string ToString() => Kind switch
    {
        "Added" => $"追加 {Text}",
        "Removed" => $"削除 {Text}",
        _ => Text,
    };
}

/// <summary>マーカーの無い衝突で、ファイル全体から選ぶ前に見せるもの（§24.124）。</summary>
/// <param name="Summary">どちらが何をしたか（例：Ours は消し、Theirs は直しています）。分からなければ空。</param>
/// <param name="DiffTitle">差分の見出し（何と何を比べているか）。差分を出さないなら空。</param>
/// <param name="Rows">差分の行（前後 3 行の文脈つき）。</param>
/// <param name="Notice">差分を出せない・一部だけのときの理由。無ければ空。</param>
public sealed record WholeFileConflictPreview(string Summary, string DiffTitle, IReadOnlyList<WholeFileDiffRow> Rows, string Notice)
{
    /// <summary>出す行の上限（大きなファイルを丸ごと書き換えた衝突で、画面の要素を作りすぎない）。</summary>
    public const int MaxRows = 3000;

    public static readonly WholeFileConflictPreview Empty = new("", "", Array.Empty<WholeFileDiffRow>(), "");

    public bool HasDiff => DiffTitle.Length > 0;

    /// <summary>
    /// 共通の祖先（stage 1）・Ours（stage 2）・Theirs（stage 3）の中身から組み立てる（純粋）。null はその段が無い＝その側では無いファイル。
    /// <para>Git Extensions 7.3.0（#13345）の「片側が消したときに、元と残っている側の差分を見せる」と同じ考え：消した側と直した側の衝突で、
    /// 消してよいかを決める材料は「直した側が元から何を変えたか」。片方しか無い・祖先が無いときは、ある側どうしを比べる。</para>
    /// </summary>
    public static WholeFileConflictPreview Build(string? @base, string? ours, string? theirs)
    {
        if (ours is null && theirs is null)
            return new("Ours も Theirs もこのファイルを消しています。", "", Array.Empty<WholeFileDiffRow>(), "");

        string summary, title, left, right;
        if (ours is null)
        {
            summary = "Ours はこのファイルを消し、Theirs は残して直しています。";
            if (@base is null)
                return new(summary, "", Array.Empty<WholeFileDiffRow>(), "共通の元の版が無いので、Theirs が何を変えたかは出せません。");
            (title, left, right) = ("元の版 → Theirs で変わったところ", @base, theirs!);
        }
        else if (theirs is null)
        {
            summary = "Theirs はこのファイルを消し、Ours は残して直しています。";
            if (@base is null)
                return new(summary, "", Array.Empty<WholeFileDiffRow>(), "共通の元の版が無いので、Ours が何を変えたかは出せません。");
            (title, left, right) = ("元の版 → Ours で変わったところ", @base, ours);
        }
        else
        {
            summary = @base is null ? "Ours と Theirs がそれぞれ別にこのファイルを作りました。" : "";
            (title, left, right) = ("Ours → Theirs の違い", ours, theirs);
        }

        if (IsBinary(left) || IsBinary(right))
            return new(summary, "", Array.Empty<WholeFileDiffRow>(), "バイナリのファイルなので、差分は出せません。");

        var lines = DiffUtil.Compute(left, right, context: 3);
        var hasChange = false;
        foreach (var line in lines)
        {
            if (line.Kind is DiffLineKind.Added or DiffLineKind.Removed)
            {
                hasChange = true;
                break;
            }
        }
        if (!hasChange)
            return new(summary, title, Array.Empty<WholeFileDiffRow>(), "変わったところはありません。");

        var rows = new List<WholeFileDiffRow>(Math.Min(lines.Count, MaxRows));
        foreach (var line in lines)
        {
            if (rows.Count == MaxRows)
                break;
            rows.Add(line.Kind switch
            {
                DiffLineKind.Added => new WholeFileDiffRow("Added", "+", line.Text),
                DiffLineKind.Removed => new WholeFileDiffRow("Removed", "-", line.Text),
                DiffLineKind.Gap => new WholeFileDiffRow("Gap", " ", line.Text.Trim()),
                _ => new WholeFileDiffRow("Context", " ", line.Text),
            });
        }
        var notice = lines.Count > MaxRows ? $"長いので先頭の {MaxRows} 行だけ出しています（全部で {lines.Count} 行）。" : "";
        return new(summary, title, rows, notice);
    }

    private static bool IsBinary(string text) => text.IndexOf('\0') >= 0;
}
