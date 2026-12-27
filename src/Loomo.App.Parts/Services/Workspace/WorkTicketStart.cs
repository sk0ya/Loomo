using System.Text;

namespace sk0ya.Loomo.App.Services;

/// <summary>課題の出所。</summary>
public enum WorkTicketSource { AzureBoards, GitHub }

/// <summary>作業を始める課題 1 つ（Azure Boards の Work Item か GitHub の Issue）。</summary>
public sealed record WorkTicket(WorkTicketSource Source, int Number, string Title, string Url);

/// <summary>
/// 課題から作業を始める（§24.56）ときの名前と言葉（純ロジック・テスト対象）。
/// <para>GitKraken Desktop 12.4 の「Issue からエージェントのセッションを始める」と同じ流れ——ブランチ → ワークツリー → 部屋 →
/// （望めば）Claude Code。ブランチ名に課題の番号を、Claude への頼みごとに <c>AB#番号 タイトル</c> を入れる。</para>
/// </summary>
public static class WorkTicketStart
{
    /// <summary>Azure Boards の Work Item を名指す書き方の頭（<c>AB#1234</c>）。</summary>
    public const string AzureBoardsPrefix = "AB#";

    /// <summary>ブランチ名に入れるタイトル由来の部分の長さの上限。</summary>
    public const int MaxSlugChars = 40;

    /// <summary>指示や一覧で課題を名指す形：<c>AB#1234 タイトル</c>／<c>#12 タイトル</c>。</summary>
    public static string Mention(WorkTicket ticket)
        => ticket.Source == WorkTicketSource.AzureBoards
            ? $"{AzureBoardsPrefix}{ticket.Number} {ticket.Title.Trim()}"
            : $"#{ticket.Number} {ticket.Title.Trim()}";

    /// <summary>ブランチ名の初期値：<c>ab1234-fix-login</c>／<c>issue-12-fix-login</c>。タイトルに英数字が無ければ番号だけ。</summary>
    public static string BranchName(WorkTicket ticket)
    {
        var head = ticket.Source == WorkTicketSource.AzureBoards ? $"ab{ticket.Number}" : $"issue-{ticket.Number}";
        var slug = Slug(ticket.Title);
        return slug.Length == 0 ? head : $"{head}-{slug}";
    }

    /// <summary>タイトルから ASCII の英数字の語だけを拾い、小文字のハイフン区切りにする（日本語は捨てる——
    /// ブランチ名とフォルダー名に使うので、どのシェルでも引用なしで打てる形に留める）。</summary>
    public static string Slug(string? title)
    {
        var builder = new StringBuilder();
        var pendingDash = false;
        foreach (var c in title ?? "")
        {
            if (c is >= 'a' and <= 'z' or >= '0' and <= '9' or >= 'A' and <= 'Z')
            {
                if (pendingDash && builder.Length > 0)
                {
                    if (builder.Length + 1 >= MaxSlugChars) break;
                    builder.Append('-');
                }
                pendingDash = false;
                if (builder.Length >= MaxSlugChars) break;
                builder.Append(char.ToLowerInvariant(c));
            }
            else
            {
                pendingDash = true;
            }
        }
        return builder.ToString().Trim('-');
    }

    /// <summary>Claude Code への最初の頼みごと（1 行。プロンプトの改行は pwsh の引数で崩れるので入れない）。</summary>
    public static string ClaudePrompt(WorkTicket ticket)
        => string.IsNullOrWhiteSpace(ticket.Url)
            ? $"{Mention(ticket)} に取り組んでください。"
            : $"{Mention(ticket)} に取り組んでください。課題: {ticket.Url}";

    /// <summary>
    /// 可視ターミナル（pwsh）へ打つ 1 行。単一引用符で囲み、中の引用符は重ねる。
    /// PowerShell は <c>‘ ’ ‚ ‛</c> も単一引用符として扱うので、<c>'</c> だけ重ねると Issue の題（他人が書ける）
    /// の <c>’</c> で文字列が閉じ、残りがコマンドとして走る。<c>"</c> は Windows PowerShell 5.1 が外部 exe へ
    /// 渡すとき引数を割るので、見た目の近い <c>”</c> に置き換える。
    /// </summary>
    public static string PowerShellClaudeCommand(string prompt)
    {
        var builder = new StringBuilder("claude '");
        foreach (var c in prompt)
        {
            switch (c)
            {
                case '\r' or '\n':
                    builder.Append(' ');
                    break;
                case '\'' or '‘' or '’' or '‚' or '‛':
                    builder.Append(c).Append(c);
                    break;
                case '"':
                    builder.Append('”');
                    break;
                default:
                    builder.Append(c);
                    break;
            }
        }
        return builder.Append('\'').ToString();
    }

    /// <summary>pwsh の 1 引数として囲む（フォルダーのパス用。中身は変えず、引用符だけ重ねる）。</summary>
    public static string PowerShellQuote(string value)
        => "'" + string.Concat(value.Select(c => c is '\'' or '‘' or '’' or '‚' or '‛' ? $"{c}{c}" : c.ToString())) + "'";
}
