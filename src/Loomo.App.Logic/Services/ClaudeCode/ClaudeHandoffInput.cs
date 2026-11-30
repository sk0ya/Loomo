using System.Linq;
using System.Text;

namespace sk0ya.Loomo.App.Services;

/// <summary>頼み（<see cref="ClaudeHandoffRequest"/>）を、Claude Code の入力欄へ入れる 1 行にする（純ロジック・テスト対象）。</summary>
internal static class ClaudeHandoffInput
{
    /// <summary><c>@参照</c> を空白で並べ、文面があれば続ける。末尾に空白を 1 つ（続けて頼みごとを打てる）。
    /// <paramref name="cwd"/> は Claude が動いているタブの作業場所（その下は相対で書く）。</summary>
    public static string Compose(ClaudeHandoffRequest request, string? cwd)
    {
        var text = new StringBuilder();
        foreach (var location in request.Locations.Distinct())
            text.Append(ClaudeCodeReference.Format(location.FilePath, cwd, location.StartLine0, location.EndLine0));
        if (!string.IsNullOrWhiteSpace(request.Note))
            text.Append(request.Note.Trim()).Append(' ');
        return text.ToString();
    }
}
