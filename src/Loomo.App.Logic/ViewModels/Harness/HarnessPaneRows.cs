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
/// <param name="Key">更新を跨いで選択を戻すための鍵。</param>
/// <param name="ScopeLabel">見出し：このワークスペース／ユーザー全体（<c>~/.claude</c>）／強制。</param>
/// <param name="OpenPath">開くとエディタで開くファイル。null なら開くものが無い説明の行。</param>
/// <param name="OpenLine">1始まり、0 なら先頭。</param>
public sealed record HarnessConfigRow(string Key, string KindLabel, string Name, string ScopeLabel, string Usage, string PathLabel,
    string? OpenPath, int OpenLine, string Tip);

/// <summary>期間の選択肢。</summary>
public sealed record HarnessPeriodOption(int Days, string Label);
