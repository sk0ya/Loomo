using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace sk0ya.Loomo.App.Services;

/// <summary>テンプレートの置き換え。書式は出どころごとに違うので 3 通り持つ。</summary>
internal static partial class TemplatePlaceholders
{
    // ===== Loomo（同梱・自分のテンプレート）：{{name}} {{namespace}} {{project}} {{date}} {{year}} =====

    public static string RenderLoomo(string text, NewFileTemplateValues values)
    {
        var now = DateTime.Now;
        return LoomoPattern().Replace(text, match => match.Groups[1].Value.ToLowerInvariant() switch
        {
            "name" => values.Name,
            "namespace" => values.Namespace,
            "project" => values.ProjectName ?? "",
            "date" => now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            "year" => now.Year.ToString(CultureInfo.InvariantCulture),
            _ => match.Value,
        });
    }

    [GeneratedRegex(@"\{\{\s*([A-Za-z]+)\s*\}\}")]
    private static partial Regex LoomoPattern();

    // ===== Visual Studio：$safeitemrootname$ $rootnamespace$ … と $if$ ($targetframeworkversion$ >= 4.5) … $endif$ =====

    /// <summary>VS の項目テンプレートの置き換え。<paramref name="fileInputName"/> は人が打った名前、
    /// <paramref name="itemName"/> はそのファイルの出力名（拡張子付き）。</summary>
    public static string RenderVisualStudio(string text, NewFileTemplateValues values, string itemName)
    {
        var parameters = VisualStudioParameters(values, itemName);
        text = ResolveVisualStudioConditions(text, parameters);
        return VisualStudioPattern().Replace(text, match =>
            parameters.TryGetValue(match.Groups[1].Value, out var value) ? value : match.Value);
    }

    internal static Dictionary<string, string> VisualStudioParameters(NewFileTemplateValues values, string itemName)
    {
        var now = DateTime.Now;
        var safeName = sk0ya.Loomo.CSharp.Projects.DotNetProjectLocator.ToIdentifier(values.Name);
        var itemRoot = System.IO.Path.GetFileNameWithoutExtension(itemName);
        var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            // VS は $itemname$・$safeitemname$ も「人が打った名前」から作る（Badge.xaml.cs の中でも Badge）。
            ["itemname"] = values.Name,
            ["safeitemname"] = safeName,
            ["safeitemrootname"] = safeName,
            ["fileinputname"] = values.Name,
            ["fileinputextension"] = System.IO.Path.GetExtension(itemName),
            ["rootname"] = itemRoot,
            ["rootnamespace"] = values.Namespace,
            ["defaultnamespace"] = values.Namespace,
            ["safeprojectname"] = values.ProjectName ?? "",
            ["projectname"] = values.ProjectName ?? "",
            ["year"] = now.Year.ToString(CultureInfo.InvariantCulture),
            ["time"] = now.ToString(CultureInfo.CurrentCulture),
            ["username"] = Environment.UserName,
            ["machinename"] = Environment.MachineName,
            ["userdomain"] = Environment.UserDomainName,
            ["registeredorganization"] = "",
            ["clrversion"] = Environment.Version.ToString(),
            ["targetframeworkversion"] = "4.8",
            ["wizarddata"] = "",
            ["nullable"] = "enable",
        };
        for (var i = 1; i <= 10; i++)
            parameters[$"guid{i}"] = Guid.NewGuid().ToString("D");
        return parameters;
    }

    [GeneratedRegex(@"\$([A-Za-z0-9_]+)\$")]
    private static partial Regex VisualStudioPattern();

    /// <summary>$if$ (条件)…$else$…$endif$ を解く。条件は「$名前$ 演算子 値」の比較だけ（VS の書式もそれだけ）。
    /// 解けない条件は偽として扱う（中身を出さない方が、壊れた using が残るより安全）。</summary>
    internal static string ResolveVisualStudioConditions(string text, IReadOnlyDictionary<string, string> parameters)
    {
        for (var guard = 0; guard < 200; guard++)
        {
            var match = VisualStudioIf().Match(text);
            if (!match.Success)
                break;
            var holds = EvaluateCondition(match.Groups["cond"].Value, parameters);
            var body = match.Groups["body"].Value;
            var parts = body.Split("$else$", 2, StringSplitOptions.None);
            var chosen = holds ? parts[0] : parts.Length > 1 ? parts[1] : "";
            text = text[..match.Index] + chosen + text[(match.Index + match.Length)..];
        }
        return text;
    }

    // 入れ子にしない最も内側の $if$ から解く（本文に $if$ を含まない最短一致）。
    [GeneratedRegex(@"\$if\$\s*\((?<cond>[^)]*)\)(?<body>(?:(?!\$if\$)[\s\S])*?)\$endif\$")]
    private static partial Regex VisualStudioIf();

    private static bool EvaluateCondition(string condition, IReadOnlyDictionary<string, string> parameters)
    {
        var match = ConditionPattern().Match(condition);
        if (!match.Success)
            return false;
        var left = parameters.TryGetValue(match.Groups["name"].Value, out var value) ? value : "";
        var right = match.Groups["value"].Value.Trim().Trim('"');
        var op = match.Groups["op"].Value;
        if (decimal.TryParse(left, NumberStyles.Number, CultureInfo.InvariantCulture, out var l)
            && decimal.TryParse(right, NumberStyles.Number, CultureInfo.InvariantCulture, out var r))
            return op switch
            {
                ">=" => l >= r, "<=" => l <= r, ">" => l > r, "<" => l < r,
                "==" => l == r, "!=" => l != r, _ => false,
            };
        var equal = string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
        return op switch { "==" => equal, "!=" => !equal, _ => false };
    }

    [GeneratedRegex(@"^\s*\$(?<name>[A-Za-z0-9_]+)\$\s*(?<op>>=|<=|==|!=|>|<)\s*(?<value>.+?)\s*$")]
    private static partial Regex ConditionPattern();

    // ===== Rider：$NAME$ はテンプレートの欄（Field）の式で決まる。$END$・$SELECTION$ は消す =====

    /// <summary>Rider のファイルテンプレートの置き換え。<paramref name="fieldExpressions"/> は欄の名前→式
    /// （getFileNameWithoutExtension() など）。知らない式の欄は空にする。</summary>
    public static string RenderRider(
        string text, NewFileTemplateValues values, IReadOnlyDictionary<string, string> fieldExpressions)
    {
        var builder = new StringBuilder(text.Length);
        var last = 0;
        foreach (Match match in RiderPattern().Matches(text))
        {
            builder.Append(text, last, match.Index - last);
            last = match.Index + match.Length;
            var name = match.Groups[1].Value;
            if (name.Length == 0)
            {
                builder.Append('$'); // $$ は $ そのもの
                continue;
            }
            builder.Append(RiderValue(name, values, fieldExpressions));
        }
        builder.Append(text, last, text.Length - last);
        return builder.ToString();
    }

    private static string RiderValue(string name, NewFileTemplateValues values, IReadOnlyDictionary<string, string> fields)
    {
        switch (name.ToUpperInvariant())
        {
            case "END":
            case "SELECTION":
            case "HEADER":
                return "";
        }
        var expression = fields.TryGetValue(name, out var found) ? found : "";
        var call = expression.Split('(', 2)[0].Trim();
        return call switch
        {
            "getFileNameWithoutExtension" or "getFileName" => values.Name,
            "fileDefaultNamespace" or "getDefaultNamespace" => values.Namespace,
            "getCurrentNamespace" => values.Namespace,
            "getProjectName" or "getCurrentProjectName" => values.ProjectName ?? "",
            "getCurrentDate" => DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            "getCurrentTime" => DateTime.Now.ToString("HH:mm", CultureInfo.InvariantCulture),
            "getUserName" or "getFullUserName" => Environment.UserName,
            // 欄に式が無いとき、よくある名前は中身から推す（Rider の既定のファイルテンプレートと同じ名前付け）。
            "" when name.Equals("NAMESPACE", StringComparison.OrdinalIgnoreCase) => values.Namespace,
            "" when name.Equals("CLASS", StringComparison.OrdinalIgnoreCase)
                    || name.Equals("NAME", StringComparison.OrdinalIgnoreCase)
                    || name.Equals("TYPE", StringComparison.OrdinalIgnoreCase) => values.Name,
            _ => "",
        };
    }

    [GeneratedRegex(@"\$([A-Za-z0-9_]*)\$")]
    private static partial Regex RiderPattern();
}
