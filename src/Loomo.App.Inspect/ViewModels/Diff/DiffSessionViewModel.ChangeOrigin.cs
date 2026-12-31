using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.Services;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>
/// コミット範囲を見ているとき、本文でいま選んでいる変更（∧∨ で飛んだ先）を入れたコミットを、帯の点に輪で示す（§15.4）。
/// 何コミットぶんもまとめた差分では「この行はどのコミットで入ったか」が本文からは分からないので、帯とつなぐ。
/// 引くのは追加の行がある変更だけ（消しただけの変更は、消したコミットを blame では引けない）で、左右並びのときだけ
/// （統合表示の行は新しい側の行番号を持たない）。作業中まで含む見方では、まだコミットしていない行は「作業中」の点に付く。
/// </summary>
public sealed partial class DiffSessionViewModel
{
    private readonly LatestRun _originRun = new();

    /// <summary>git blame がまだコミットしていない行に返すハッシュ（ゼロ）。</summary>
    private const string UncommittedHash = "0000000000000000000000000000000000000000";

    partial void OnCurrentChangeAnchorChanged(int value) => _ = UpdateChangeOriginAsync(value);

    /// <summary>帯の点を並べ直した・足したあとに、いま選んでいる変更の輪を付け直す。</summary>
    private void RefreshChangeOrigin()
    {
        if (CurrentChangeAnchor >= 0) _ = UpdateChangeOriginAsync(CurrentChangeAnchor);
    }

    private async Task UpdateChangeOriginAsync(int anchor)
    {
        var generation = _originRun.Next();
        var source = anchor >= 0 && IsSideBySide && CommitRows.Count > 0 ? OriginSource(SideRowsItem) : null;
        var newLine = source is not null ? FirstAddedLine(anchor) : null;
        if (source is not { } origin || newLine is null)
        {
            MarkChangeOrigin(null);
            return;
        }
        string? hash;
        try
        {
            hash = await origin.Git.History.GetLineOriginAsync(origin.Revision, origin.Path, newLine.Value);
            // 作業ツリーで引いて失敗した＝git がまだ知らない（未追跡の）ファイル。行はどれもまだコミットしていない。
            if (hash is null && origin.Revision is null && origin.Git.RootPath is { } root
                && File.Exists(Path.Combine(root, origin.Path)))
                hash = UncommittedHash;
        }
        catch (Exception)
        {
            hash = null;   // 輪は添え物。引けなければ付けないだけ
        }
        if (generation.IsCancellationRequested) return;   // 待つあいだに別の変更へ移った
        MarkChangeOrigin(hash);
    }

    /// <summary>
    /// 右（新しい側）の版をどこで blame するか。範囲の終わりが帯のコミットならそのコミット。作業中まで含む範囲の終わりは
    /// 作業ツリーを固めたツリーで blame できないので、その場所の作業ツリーそのもの（<c>Revision</c> が null）で引く
    /// （まだコミットしていない行はゼロのハッシュ＝作業中の点）。それ以外（作業ツリーだけの差分・比較）は引かない。
    /// </summary>
    private (GitService Git, string? Revision, string Path)? OriginSource(DiffFileItem? item)
    {
        if (item is not { CommitFile: { } file } || _commitRange is not { } range) return null;
        var toIsCommit = CommitRows.Any(row => string.Equals(row.Hash, range.To, StringComparison.OrdinalIgnoreCase));
        if (!toIsCommit && !CommitRows.Any(row => row.IsWorking)) return null;
        return (_git.ForItem(item), toIsCommit ? range.To : null, file.Path);
    }

    /// <summary>変更ブロックの中で最初の追加の行の、新しい側の行番号（1 始まり）。追加が無ければ null。</summary>
    private int? FirstAddedLine(int anchor)
    {
        var end = ChangeBlockEnd(anchor);
        for (var i = anchor; i <= end && i < SideRows.Count; i++)
            if (SideRows[i] is { RightKind: "Added" } row && int.TryParse(row.RightLine, out var line))
                return line;
        return null;
    }

    private void MarkChangeOrigin(string? hash)
    {
        // 作業ツリーを blame すると、まだコミットしていない行はゼロのハッシュで返る → 「作業中」の点。
        var uncommitted = hash is not null && hash.All(c => c == '0');
        foreach (var row in CommitRows)
            row.IsOriginOfCurrentChange = hash is not null && (uncommitted
                ? row.IsWorking
                : row.IsCommitKind && string.Equals(row.Hash, hash, StringComparison.OrdinalIgnoreCase));
    }
}
