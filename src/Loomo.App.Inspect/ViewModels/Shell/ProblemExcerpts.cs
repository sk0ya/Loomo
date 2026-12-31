namespace sk0ya.Loomo.App.ViewModels;

/// <summary>「問題」一覧から抜粋タブ（§35.3）を開く要求。<see cref="ProblemCount"/> は抜粋に入れた問題の件数
/// （同じ行の問題は抜粋では1か所にまとまるので、抜粋の数とは一致しない）。<see cref="OutsideCount"/> は
/// ワークスペースの外にあるため外した件数（SDK の targets のような、その場で書き換えるべきでないファイル）。</summary>
public sealed record ProblemExcerptPlan(
    string Title, IReadOnlyList<ExcerptRequest> Requests, int ProblemCount, int OutsideCount);

/// <summary>
/// 問題を抜粋タブへ流す形にする（純粋関数）。並びは渡された順のまま——<see cref="ExcerptPlanner"/> はファイルを最初に現れた順に
/// 並べる。ワークスペースの内外の判定は呼び出し側の述語に任せる（<c>IWorkspaceService.Contains</c>）。
/// </summary>
public static class ProblemExcerpts
{
    public static ProblemExcerptPlan Plan(IEnumerable<ProblemItemViewModel> items, Func<string, bool> inWorkspace)
    {
        var requests = new List<ExcerptRequest>();
        var outside = 0;
        foreach (var item in items)
        {
            // 抜粋はファイルの行に結び付くので、絶対パスでないもの（ビルド出力の相対パスの取りこぼし）は外す。
            if (!Path.IsPathFullyQualified(item.FilePath) || !inWorkspace(item.FilePath))
            {
                outside++;
                continue;
            }
            requests.Add(new ExcerptRequest(item.FilePath, Math.Max(0, item.Line1 - 1)));
        }
        return new ProblemExcerptPlan($"問題: 表示中 ({requests.Count})", requests, requests.Count, outside);
    }
}
