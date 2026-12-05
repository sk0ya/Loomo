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

    /// <summary>括弧付き貼り付け（bracketed paste）の始まりと終わり。中の改行は Claude Code の入力欄で改行のまま残り、送信にならない。</summary>
    internal const string PasteStart = "\u001b[200~";
    internal const string PasteEnd = "\u001b[201~";

    /// <summary>
    /// 頼みごと（§24.114）を Claude Code の入力欄へ打つ文字列。<c>@参照</c> を並べた 1 行（<paramref name="documentPath"/> は
    /// 抜き出しを書いた一時ファイル）に頼みごとを続ける。頼みごとが複数行なら括弧付き貼り付けで包む——生の改行は Enter と同じで、
    /// 1 行目だけが送られてしまう。<c>@参照</c> は包まない（長い貼り付けは「[Pasted text]」に畳まれ、参照が見えなくなる）。
    /// Enter はここに入れない：同じかたまりに入れると貼り付けの一部と見なされ、改行になって送られないことがある。
    /// </summary>
    public static string ComposeInstruction(ClaudeHandoffRequest request, string? documentPath, string? cwd)
    {
        var text = new StringBuilder();
        foreach (var location in request.Locations.Distinct())
            text.Append(ClaudeCodeReference.Format(location.FilePath, cwd, location.StartLine0, location.EndLine0));
        if (documentPath is { Length: > 0 })
            text.Append(ClaudeCodeReference.Format(documentPath, cwd, null, null));
        var note = (request.Note ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Trim();
        text.Append(note.Contains('\n') ? PasteStart + note + PasteEnd : note);
        return text.ToString();
    }
}
