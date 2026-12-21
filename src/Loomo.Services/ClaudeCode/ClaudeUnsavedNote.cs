using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using sk0ya.Loomo.Core.Diff;
using sk0ya.Loomo.Core.Safety;

namespace sk0ya.Loomo.Services.ClaudeCode;

/// <summary>
/// Claude がファイルを読む・書く前（PreToolUse）に、そのファイルを人が Loomo で開いていて<b>まだ保存していない</b>なら、
/// そのことを Claude に知らせる（純粋・テスト対象・§45.5）。
/// <para>Claude Code 2.1.349／2.1.353 の VS Code 拡張は、読む前に保存し、保存できなければ未保存だと伝える。Loomo には自動保存が無く、
/// 人の書きかけを勝手に保存しない——知らせるほうだけを取る。Claude はディスクの古い中身を読んで直し、あとで人が §24.57 の
/// 「未保存ならバーで尋ねる」でどちらを残すか選ぶ羽目になっていた。</para>
/// <para>知らせは <c>hookSpecificOutput.additionalContext</c>（道具の結果と一緒に Claude に渡る）。<c>permissionDecision</c> は
/// 返さない——許可の判断には触らない。</para>
/// </summary>
public static class ClaudeUnsavedNote
{
    /// <summary>聞くフック。ファイルの中身を読む・書く道具だけ（シェルの <c>cat</c> などは見ない——毎回 Loomo に問い合わせるほど重くしない）。</summary>
    public const string Matcher = "Read|Edit|MultiEdit|Write|NotebookEdit";

    /// <summary>知らせに添える差分の行数の上限（これより多ければ数だけ）。</summary>
    public const int MaxDiffLines = 60;

    /// <summary>フックの入力から、道具が触るファイルのパスを取る。無ければ null。</summary>
    public static string? TargetPath(JsonObject hookEvent)
        => hookEvent["tool_input"] is JsonObject input
            ? (string?)input["file_path"] ?? (string?)input["notebook_path"]
            : null;

    /// <summary>知らせの本文。<paramref name="diskText"/> が読めなかったときは null を渡す（差分は付けない）。</summary>
    public static string Format(string path, string toolName, string? diskText, string bufferText)
    {
        var sb = new StringBuilder();
        sb.Append("Loomo（この部屋）からの知らせです：人がこのファイル（").Append(path)
          .AppendLine("）を Loomo のエディタで開いていて、まだ保存していない変更があります。");
        sb.AppendLine(toolName == "Read"
            ? "いま読んだのはディスクの中身で、人が画面で見ているものとは違います。"
            : "ディスクの中身を書き換えると、人の書きかけと食い違います（人は保存するときに、どちらを残すか選ぶことになります）。");
        if (diskText is not null)
        {
            var diff = DiffUtil.Compute(diskText, bufferText, context: 1);
            var changed = diff.Count(l => l.Kind is DiffLineKind.Added or DiffLineKind.Removed);
            if (changed == 0)
            {
                sb.AppendLine("（中身はディスクと同じで、保存の印だけが残っています。）");
            }
            else if (diff.Count <= MaxDiffLines)
            {
                sb.AppendLine("保存していない変更（- がディスク、+ が人の画面）：");
                sb.AppendLine("```diff");
                sb.AppendLine(SecretRedactor.Redact(DiffUtil.ToUnifiedText(diff)));
                sb.AppendLine("```");
            }
            else
            {
                sb.Append("保存していない変更は ").Append(changed).AppendLine(" 行あります（多いので差分は添えません）。");
            }
        }
        sb.Append("人の書きかけに関わるなら、先に人に保存してもらうか、どう扱うかを聞いてください。");
        return sb.ToString();
    }

    /// <summary>フックの答え（PreToolUse の <c>additionalContext</c> だけ）。</summary>
    public static JsonObject Output(string context)
        => new()
        {
            ["hookSpecificOutput"] = new JsonObject
            {
                ["hookEventName"] = "PreToolUse",
                ["additionalContext"] = context,
            },
        };
}
