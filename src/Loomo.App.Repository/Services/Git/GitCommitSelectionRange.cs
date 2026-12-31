using sk0ya.Loomo.Core.Git;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// 複数選択したコミットを1本の範囲として見るときの両端。起点は<b>最古のコミットの親</b>
/// （＝最古のコミット自身の変更も含める。最古そのものを起点にすると、選んだ3件のうち2件ぶんしか出ない）。
/// 親の無いルートコミットなら空のツリーから。
/// </summary>
public sealed record GitCommitSelectionRange(string FromHash, string ToHash, string Label)
{
    /// <param name="newestFirst">一覧の並び（新しい順）に揃えた、2件以上のコミット。</param>
    public static GitCommitSelectionRange From(IReadOnlyList<GitLogRow> newestFirst)
    {
        var newest = newestFirst[0];
        var oldest = newestFirst[^1];
        var from = oldest.Parents.FirstOrDefault() ?? GitHistoryService.EmptyTreeHash;
        return new GitCommitSelectionRange(from, newest.Hash!,
            $"{newestFirst.Count} コミット {oldest.ShortHash}…{newest.ShortHash}");
    }

    /// <summary>
    /// 詳細のコメント欄に出す見出し。範囲に入るコミット数（<paramref name="rangeCount"/>）が
    /// 選んだ数より多ければ、<b>間の未選択コミットの変更も一覧に混ざる</b>ことを書いておく
    /// （飛び飛びに選んだとき・別の枝のコミットを混ぜたとき）——黙っていると、選んでいない変更を
    /// 選んだコミットのものと読んでしまう。
    /// </summary>
    public static string DescribeHeader(
        GitCommitSelectionRange range, IReadOnlyList<GitLogRow> newestFirst, int? rangeCount)
    {
        var builder = new System.Text.StringBuilder();
        builder.Append(newestFirst.Count).Append(" コミットを選択");
        if (rangeCount is { } count && count > newestFirst.Count)
            builder.Append('\n').Append("※ 変更ファイルは ")
                .Append(newestFirst[^1].ShortHash).Append(" 〜 ").Append(newestFirst[0].ShortHash)
                .Append(" の範囲全体（未選択の ").Append(count - newestFirst.Count).Append(" コミットを含む）");
        builder.Append('\n');
        foreach (var row in newestFirst)
            builder.Append('\n').Append(row.ShortHash).Append("  ").Append(row.Subject)
                .Append("  (").Append(row.Author).Append(')');
        return builder.ToString();
    }
}
