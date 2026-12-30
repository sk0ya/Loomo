using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using System.Text.Json;

namespace sk0ya.Loomo.Services;

/// <summary>見出しと中身の組（値のあるものだけを並べる）。</summary>
public sealed record WorkItemFact(string Name, string Value);

/// <summary>一覧で選んだ課題・PR を読むための中身：短い値（状態・期限…）と、長い文（説明・コメント…）。</summary>
public sealed record AzureDevOpsItemDetail(IReadOnlyList<WorkItemFact> Facts, IReadOnlyList<WorkItemFact> Sections);

/// <summary>課題・PR の応答から、読むのに役立つ項目だけを取り出す（純粋）。空の項目は入れない。</summary>
public static class AzureDevOpsItemDetailReader
{
    public const string Comments = "コメント";
    public const string PullRequests = "プルリクエスト";

    public static AzureDevOpsItemDetail WorkItem(JsonElement item, IReadOnlyList<AzureDevOpsComment> comments)
    {
        var fields = item.TryGetProperty("fields", out var f) && f.ValueKind == JsonValueKind.Object ? f : default;
        var formats = item.TryGetProperty("multilineFieldsFormat", out var m) && m.ValueKind == JsonValueKind.Object ? m : default;
        var facts = new List<WorkItemFact>();
        var sections = new List<WorkItemFact>();

        Fact("状態", Text("System.State"));
        Fact("担当", Text("System.AssignedTo"));
        Fact("優先度", Text("Microsoft.VSTS.Common.Priority"));
        Fact("重大度", Text("Microsoft.VSTS.Common.Severity"));
        Fact("期限", Day("Microsoft.VSTS.Scheduling.DueDate") is { Length: > 0 } due ? due : Day("Microsoft.VSTS.Scheduling.TargetDate"));
        Fact("ポイント", FirstText("Microsoft.VSTS.Scheduling.StoryPoints", "Microsoft.VSTS.Scheduling.Effort", "Microsoft.VSTS.Scheduling.Size"));
        Fact("時間", string.Join(" ・ ", new[]
        {
            Hours("見積もり", "Microsoft.VSTS.Scheduling.OriginalEstimate"),
            Hours("残り", "Microsoft.VSTS.Scheduling.RemainingWork"),
            Hours("実績", "Microsoft.VSTS.Scheduling.CompletedWork"),
        }.Where(part => part.Length > 0)));
        // 一番上の段はプロジェクトそのもの。スプリントを決めていない課題では、それだけが入っている。
        Fact("スプリント", Text("System.IterationPath") is var path && path.IndexOf('\\') is var slash and >= 0 ? path[(slash + 1)..] : "");
        Fact("タグ", Text("System.Tags").Replace("; ", "、"));

        Section("説明", "System.Description");
        Section("再現手順", "Microsoft.VSTS.TCM.ReproSteps");
        Section("受け入れ条件", "Microsoft.VSTS.Common.AcceptanceCriteria");
        Section("システム情報", "Microsoft.VSTS.TCM.SystemInfo");
        AddComments(sections, comments);
        return new AzureDevOpsItemDetail(facts, sections);

        void Fact(string name, string value)
        {
            if (value.Length > 0)
                facts.Add(new WorkItemFact(name, value));
        }

        void Section(string name, string field)
        {
            var text = Readable(Text(field), AsText(formats, field).Equals("markdown", StringComparison.OrdinalIgnoreCase));
            if (text.Length > 0)
                sections.Add(new WorkItemFact(name, text));
        }

        string Text(string field) => AsText(fields, field);
        string FirstText(params string[] names) => names.Select(Text).FirstOrDefault(text => text.Length > 0) ?? "";
        string Day(string field) => DateTimeOffset.TryParse(Text(field), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date)
            ? date.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "";
        string Hours(string name, string field) => Text(field) is { Length: > 0 } hours ? $"{name} {hours} h" : "";
    }

    /// <summary>コメントの応答（新しい順）。</summary>
    public static IReadOnlyList<AzureDevOpsComment> ReadComments(JsonElement root)
    {
        var result = new List<AzureDevOpsComment>();
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("comments", out var list) || list.ValueKind != JsonValueKind.Array)
            return result;
        foreach (var comment in list.EnumerateArray())
        {
            if (comment.TryGetProperty("isDeleted", out var deleted) && deleted.ValueKind == JsonValueKind.True)
                continue;
            var text = Readable(AsText(comment, "text"), AsText(comment, "format").Equals("markdown", StringComparison.OrdinalIgnoreCase));
            if (text.Length > 0)
                result.Add(new AzureDevOpsComment(AsText(comment, "createdBy"), text,
                    DateTimeOffset.TryParse(AsText(comment, "createdDate"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) ? at : null));
        }
        return result;
    }

    public static AzureDevOpsItemDetail PullRequest(AzureDevOpsPullRequestDetail detail)
    {
        var pull = detail.Summary;
        var facts = new List<WorkItemFact> { new("状態", AzureDevOpsPullRequestJson.StatusLabel(detail.Status, pull.IsDraft)) };
        if (AzureDevOpsPullRequestJson.MergeLabel(detail.MergeStatus) is { } merge)
            facts.Add(new("マージ", merge));
        facts.Add(new("ブランチ", $"{pull.SourceBranch} → {pull.TargetBranch}"));
        if (detail.Reviewers.Count > 0)
            facts.Add(new("レビュアー", string.Join("\n", detail.Reviewers.OrderByDescending(r => r.IsRequired)
                .Select(r => $"{r.Name}：{AzureDevOpsPullRequestJson.VoteLabel(r.Vote)}"))));

        var sections = new List<WorkItemFact>();
        if (HtmlPlainText.Tidy(detail.Description) is { Length: > 0 } description)
            sections.Add(new("説明", description));
        // 片付いた会話は出さない：いま読む必要があるのは、返事を待っているもの。
        AddComments(sections, detail.Threads.Where(t => t.IsOpen).SelectMany(t => t.Comments.Select(c => t.FilePath is { } file
                ? c with { Content = $"{file.TrimStart('/')}{(t.Line is { } line ? $":{line}" : "")}\n{c.Content}" } : c))
            .OrderByDescending(c => c.PublishedAt ?? DateTimeOffset.MinValue).Take(AzureDevOpsWorkItemClient.CommentLimit).ToList(), "未解決のコメント");
        return new AzureDevOpsItemDetail(facts, sections);
    }

    private static void AddComments(List<WorkItemFact> sections, IReadOnlyList<AzureDevOpsComment> comments, string name = Comments)
    {
        if (comments.Count > 0)
            sections.Add(new(name, string.Join("\n\n", comments.Select(c =>
                $"{c.Author}{(c.PublishedAt is { } at ? $"  {at.ToLocalTime():yyyy-MM-dd HH:mm}" : "")}\n{c.Content.Trim()}"))));
    }

    private static string Readable(string text, bool markdown) => markdown ? HtmlPlainText.Tidy(text) : HtmlPlainText.From(text);

    private static string AsText(JsonElement parent, string name)
    {
        if (parent.ValueKind != JsonValueKind.Object || !parent.TryGetProperty(name, out var value))
            return "";
        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString() ?? "",
            JsonValueKind.Number => value.GetDouble().ToString("0.##", CultureInfo.InvariantCulture),
            JsonValueKind.Object => AsText(value, "displayName"),   // 人
            _ => "",
        };
    }
}
