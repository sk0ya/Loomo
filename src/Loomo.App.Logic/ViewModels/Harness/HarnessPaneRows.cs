using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using sk0ya.Loomo.Core.Harness;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>ハーネスペインの表示用の短い書式（数字の出し方を1か所にまとめる）。</summary>
internal static class HarnessFormat
{
    public static string Date(DateTimeOffset at) => at.ToLocalTime().ToString("MM/dd", CultureInfo.InvariantCulture);

    public static string Time(DateTimeOffset? at) => at is { } t ? t.ToLocalTime().ToString("MM/dd HH:mm", CultureInfo.InvariantCulture) : "—";

    public static string Kind(HarnessComponentKind kind) => kind switch
    {
        HarnessComponentKind.Instructions => "指示",
        HarnessComponentKind.Skill => "Skill",
        HarnessComponentKind.Agent => "エージェント",
        HarnessComponentKind.Command => "コマンド",
        HarnessComponentKind.Hook => "Hook",
        HarnessComponentKind.Workflow => "ワークフロー",
        HarnessComponentKind.Rule => "ルール",
        HarnessComponentKind.Evaluation => "評価",
        HarnessComponentKind.Settings => "設定",
        _ => kind.ToString(),
    };
}

/// <summary>
/// 構成タブの1行（設定されているもの＋観測された使用）。構成要素の行と、強制（フック・禁止・確認、§37.12）の行がある。
/// 強制の行は効く範囲ではなく「強制」の見出しの下にまとめる（守らせる仕組みを1か所で見られるように）。
/// </summary>
public sealed class HarnessConfigRow
{
    /// <summary>強制の行の見出し。一覧の先頭に出る。</summary>
    public const string EnforcementGroup = "強制（フック・禁止・確認）— 文章の指示ではなく Claude Code が守らせるもの";

    public HarnessConfigRow(HarnessComponent component, string usage, string displayPath)
    {
        Key = component.Id;
        KindLabel = HarnessFormat.Kind(component.Kind);
        Name = component.Name;
        ScopeLabel = component.UserScope ? "ユーザー全体（~/.claude）— どのワークスペースにも効く" : "このワークスペース";
        Usage = usage;
        PathLabel = displayPath;
        OpenPath = component.Path;
        Tip = component.Path;
    }

    /// <summary>強制の行（<paramref name="openPath"/> が null なら開くものが無い説明の行）。</summary>
    public HarnessConfigRow(string key, string kindLabel, string name, string usage, string pathLabel, string? openPath, int line, string tip)
    {
        Key = key;
        KindLabel = kindLabel;
        Name = name;
        ScopeLabel = EnforcementGroup;
        Usage = usage;
        PathLabel = pathLabel;
        OpenPath = openPath;
        OpenLine = line;
        Tip = tip;
    }

    /// <summary>更新を跨いで選択を戻すための鍵。</summary>
    public string Key { get; }
    public string KindLabel { get; }
    public string Name { get; }
    /// <summary>見出し：このワークスペース／ユーザー全体（<c>~/.claude</c>）／強制。</summary>
    public string ScopeLabel { get; }
    public string Usage { get; }
    public string PathLabel { get; }
    /// <summary>開くとエディタで開くファイルと行（1始まり、0 なら先頭）。</summary>
    public string? OpenPath { get; }
    public int OpenLine { get; }
    public string Tip { get; }
}

/// <summary>期間の選択肢。</summary>
public sealed record HarnessPeriodOption(int Days, string Label);
