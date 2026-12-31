using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Services.ClaudeCode;

namespace sk0ya.Loomo.App.Services;

/// <summary>ターミナルの札（§15.4）に並べる場所と、その文を組む（純関数）。</summary>
public static class ClaudeChangesPlaces
{
    /// <summary>場所が 1 つの札の 1 行。数は場所ごとの行と同じ「N ファイル・コミット M」の形で、この会話のファイルだけ。
    /// 同じリポジトリのほかの変更（ほかのタブの Claude・人の手）は「ほかの変更 N」と分けて添える。</summary>
    internal static (string Message, string? ToolTip) Headline(ClaudeChangesPlace place, IReadOnlyDictionary<string, ClaudeFileCounts> fileCounts)
    {
        var scope = place.Scope!;
        var counts = fileCounts.GetValueOrDefault(scope.RepositoryRoot);
        var commits = scope.SessionCommits.Count > 0 ? $"・コミット {scope.SessionCommits.Count}" : "";
        var message = counts.Session > 0 ? $"Claude が {counts.Session} ファイルを変更しました{commits}（{place.Name}）"
            : commits.Length > 0 ? $"Claude が変更しました{commits}（{place.Name}）"
            : $"この会話のファイルに変更はありません（{place.Name}）";
        return counts.Other > 0 ? ($"{message}・ほかの変更 {counts.Other}", ClaudeFileCounts.OtherExplanation) : (message, null);
    }

    /// <summary>行を組む：変わったもの・コミットがあるリポジトリと、git の外のまとまり。見つからない場所は出さない。</summary>
    internal static List<ClaudeChangesPlace> BuildPlaces(ClaudeWorkPlaces places, IReadOnlyDictionary<string, ClaudeFileCounts> fileCounts)
    {
        var rows = new List<ClaudeChangesPlace>();
        foreach (var scope in places.Repositories)
        {
            if (scope.Unborn)
            {
                rows.Add(new ClaudeChangesPlace
                {
                    Name = PlaceName(scope), Detail = "コミットがまだありません", Scope = scope, CanShow = false,
                    ToolTip = $"{scope.RepositoryRoot}{Environment.NewLine}まだ 1 つもコミットが無いので、比べる元がありません。最初のコミットのあとで見られます",
                });
                continue;
            }
            if (scope.Missing)
                continue;   // 無い・git として読めない場所（消したワークツリー・誤って拾ったフォルダー）は並べない——押せない行は見る人の手を止めるだけ
            var counts = fileCounts.GetValueOrDefault(scope.RepositoryRoot);
            if (counts.Total == 0 && scope.CommitCount == 0)
                continue;   // 書いて元に戻した・何も残っていない
            var detail = $"{counts.Session} ファイル";
            if (scope.SessionCommits.Count > 0)
                detail += $"・コミット {scope.SessionCommits.Count}";
            if (counts.Other > 0)
                detail += $"・ほか {counts.Other}";
            rows.Add(new ClaudeChangesPlace
            {
                Name = PlaceName(scope), Detail = detail, Scope = scope,
                ToolTip = $"{PlaceName(scope)}{Environment.NewLine}{scope.RepositoryRoot}"
                          + (counts.Other > 0 ? Environment.NewLine + ClaudeFileCounts.OtherExplanation : ""),
            });
        }
        if (places.OutsideGitFiles.Count > 0)
        {
            rows.Add(new ClaudeChangesPlace
            {
                Name = "git 管理外", Detail = $"{places.OutsideGitFiles.Count} ファイル", OutsideGitFiles = places.OutsideGitFiles,
                ToolTip = string.Join("\n", places.OutsideGitFiles.Take(12)) + (places.OutsideGitFiles.Count > 12 ? "\n…" : ""),
            });
        }
        return rows;
    }

    /// <summary>場所の呼び名：「名前・ブランチ」。ワークツリーなら頭に「ワークツリー 」を置く（名前だけではどのブランチの変更か分からない。
    /// 札の 1 行は呼び名を括弧に入れるので、括弧を重ねない）。ブランチが無い（HEAD を切り離している）ときは名前だけ。</summary>
    public static string PlaceName(ClaudeWorkScope scope)
    {
        var name = scope.Branch is { Length: > 0 } branch ? $"{scope.Label}・{branch}" : scope.Label;
        return scope.IsWorktree ? $"ワークツリー {name}" : name;
    }
}
