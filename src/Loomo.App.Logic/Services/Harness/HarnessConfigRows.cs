using System.IO;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Core.Harness;

namespace sk0ya.Loomo.App.Services;

/// <summary>構成タブの行を組む（純関数・§37）。</summary>
internal static class HarnessConfigRows
{
    /// <summary>強制の行の見出し。一覧の先頭に出る。</summary>
    private const string EnforcementGroup = "強制（フック・禁止・確認）— 文章の指示ではなく Claude Code が守らせるもの";

    public static IReadOnlyList<HarnessConfigRow> Build(HarnessSnapshot snapshot, Func<string, string> displayPath)
    {
        // 強制の段を先頭に（見出しは最初に現れた順に並ぶ）。
        var rows = EnforcementRows(snapshot, displayPath).ToList();
        // 開きに来ることが多いもの（指示・設定）を先に、ワークスペースのものをユーザー全体のものより先に並べる。
        // Hook は設定ファイルの中身なので行を分けず、その設定ファイルの行に「hooks: …」として添える（同じファイルが3行並ばない）。
        var hooksByFile = snapshot.Definition.Components.Where(c => c.Kind == HarnessComponentKind.Hook)
            .GroupBy(c => c.Path, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Select(c => HookEvent(c.Name)).ToList(), StringComparer.OrdinalIgnoreCase);
        foreach (var component in snapshot.Definition.Components
                     .Where(c => c.Kind != HarnessComponentKind.Hook)
                     .OrderBy(c => c.UserScope).ThenBy(c => ConfigRank(c.Kind)))
        {
            var usage = component.Kind == HarnessComponentKind.Settings && hooksByFile.TryGetValue(component.Path, out var hooks)
                ? "hooks: " + string.Join(", ", hooks)
                : UsageOf(component, snapshot.Runs);
            rows.Add(new HarnessConfigRow(component.Id, HarnessFormat.Kind(component.Kind), component.Name,
                component.UserScope ? "ユーザー全体（~/.claude）— どのワークスペースにも効く" : "このワークスペース",
                usage, displayPath(component.Path), component.Path, 0, component.Path));
        }
        return rows;
    }

    private static HarnessConfigRow Enforcement(string key, string kindLabel, string name, string usage, string pathLabel, string? openPath, int line, string tip)
        => new(key, kindLabel, name, EnforcementGroup, usage, pathLabel, openPath, line, tip);

    /// <summary>強制の段（§37.12）：設定された hooks・deny・ask と、記録の跡との突き合わせ。決まらない跡は1行にまとめる。</summary>
    private static IEnumerable<HarnessConfigRow> EnforcementRows(HarnessSnapshot snapshot, Func<string, string> displayPath)
    {
        var enforcements = snapshot.Definition.Enforcements;
        var usage = HarnessEnforcementMatch.Count(enforcements, snapshot.Runs);
        if (enforcements.Count == 0)
            yield return Enforcement("enforcement:none", "", "設定ファイルに hooks・deny・ask は無い", "", "", null, 0,
                "守らせたいこと（してはいけない操作・編集後の検証）は .claude/settings.json の hooks か permissions.deny に書ける");
        foreach (var e in enforcements)
        {
            var place = displayPath(e.SettingsPath) + (e.Line is { } line ? $":{line}" : "");
            yield return Enforcement(e.Id, HarnessEnforcementText.KindLabel(e.Kind), HarnessEnforcementText.Name(e),
                HarnessEnforcementText.Usage(e, usage.For(e)),
                e.Kind == HarnessEnforcementKind.Hook ? $"{e.Rule} — {place}" : place,
                e.SettingsPath, e.Line ?? 0,
                e.Kind == HarnessEnforcementKind.Hook ? $"{e.Rule}\n{e.SettingsPath}" : e.SettingsPath);
        }
        if (usage.Unattributed.Count > 0)
        {
            var first = usage.Unattributed[0];
            yield return Enforcement("enforcement:unattributed", "フック", "どの設定か特定できない跡",
                string.Join("・", usage.Unattributed.GroupBy(o => o.KindLabel).Select(g => $"{g.Key} {g.Count()}")),
                "プラグインのフック・同じ呼び出しに掛かる複数のフック（開くと最初の跡の記録）",
                first.TranscriptPath, first.LineNumber,
                string.Join("\n", usage.Unattributed.GroupBy(o => (o.SourceLabel, o.KindLabel)).OrderByDescending(g => g.Count())
                    .Take(10).Select(g => $"{g.Key.SourceLabel}が{g.Key.KindLabel} {g.Count()} 回")));
        }
    }

    /// <summary>Hook の構成要素名「Notification（settings.json）」からイベント名だけを取る。</summary>
    private static string HookEvent(string name) => name.IndexOf('（') is var i and > 0 ? name[..i] : name;

    private static int ConfigRank(HarnessComponentKind kind) => kind switch
    {
        HarnessComponentKind.Instructions => 0,
        HarnessComponentKind.Settings => 1,
        HarnessComponentKind.Hook => 2,
        _ => 3,
    };

    /// <summary>構成要素の使用（観測）。Skill／サブエージェントだけは呼ばれた回数が記録に残る。</summary>
    private static string UsageOf(HarnessComponent component, IReadOnlyList<HarnessRun> runs) => component.Kind switch
    {
        HarnessComponentKind.Skill => CountLabel(runs.Sum(r => r.SkillsUsed.Count(s => s.Equals(component.Name, StringComparison.OrdinalIgnoreCase)))),
        HarnessComponentKind.Agent when component.Path.Contains(Path.DirectorySeparatorChar + ".claude" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            => CountLabel(runs.Sum(r => r.AgentsUsed.Count(a => a.Equals(component.Name, StringComparison.OrdinalIgnoreCase)))),
        HarnessComponentKind.Instructions => string.Join("・", new[]
            {
                component.AlwaysLoaded ? "毎回読まれる" : null,
                component.Lines is { } lines ? $"{lines} 行" : null,
            }.Where(p => p is not null)),
        _ => "",
    };

    private static string CountLabel(int count) => count == 0 ? "観測なし" : $"{count}回";
}
