using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using sk0ya.Loomo.Core.Settings;

namespace sk0ya.Loomo.App.Services;

/// <summary>Loomo 同梱のひな形と、自分のテンプレート（%APPDATA%\Loomo\templates\）。どちらも書式は {{name}}・{{namespace}}。</summary>
public static class LoomoFileTemplates
{
    public const string EmptyId = "loomo:empty";
    public const string MarkdownId = "loomo:markdown";
    public const string CSharpClassId = "loomo:cs-class";
    public const string FSharpModuleId = "loomo:fs-module";

    /// <summary>自分のテンプレートを置くフォルダー。</summary>
    public static string UserTemplatesDirectory => Path.Combine(LoomoDataPaths.Roaming, "templates");

    public static IReadOnlyList<NewFileTemplate> Builtin { get; } = CreateBuiltin();

    /// <summary>右クリック「新規作成 ▸」に直接並べる、言語ごとの候補（押すと名前だけ聞く）。</summary>
    public static IReadOnlyList<NewFileTemplate> QuickFor(string? language)
        => language switch
        {
            "C#" => Builtin.Where(template => template.Language == "C#").ToList(),
            "F#" => Builtin.Where(template => template.Language == "F#").ToList(),
            _ => [],
        };

    private static IReadOnlyList<NewFileTemplate> CreateBuiltin()
    {
        static string NamespaceLine(string ns) => ns.Length == 0 ? "" : $"namespace {ns};\n\n";

        NewFileTemplate CSharp(string id, string title, string keyword, string body)
            => new()
            {
                Id = id,
                Title = title,
                Group = "C#",
                Source = NewFileTemplateSource.Builtin,
                Language = "C#",
                Description = $"public {keyword}（名前空間はプロジェクトとフォルダーから決めます）",
                Files = [new NewFileTemplateFile("{{name}}.cs", () => "{{namespaceLine}}" + body)],
                Render = (text, values, _) => TemplatePlaceholders.RenderLoomo(
                    text.Replace("{{namespaceLine}}", NamespaceLine(values.Namespace), StringComparison.Ordinal), values),
            };

        static NewFileTemplate Plain(string id, string title, string extension, string content, string description,
            bool acceptsOwnExtension = false)
            => new()
            {
                Id = id,
                Title = title,
                Group = "ファイル",
                Source = NewFileTemplateSource.Builtin,
                Description = description,
                AcceptsOwnExtension = acceptsOwnExtension,
                Files = [new NewFileTemplateFile("{{name}}" + extension, () => content)],
                Render = (text, values, _) => TemplatePlaceholders.RenderLoomo(text, values),
            };

        return
        [
            new NewFileTemplate
            {
                Id = EmptyId,
                Title = "空のファイル",
                Group = "ファイル",
                Source = NewFileTemplateSource.Builtin,
                Description = "名前に拡張子まで書きます（例: notes.txt）",
                AcceptsOwnExtension = true,
                Files = [new NewFileTemplateFile("{{name}}", () => "")],
                Render = (text, values, _) => TemplatePlaceholders.RenderLoomo(text, values),
            },
            Plain(MarkdownId, "Markdown", ".md", "# {{name}}\n",
                "見出しだけのメモ。名前に別の拡張子を書けば、その名前の空のファイルになります", acceptsOwnExtension: true),
            Plain("loomo:pochi", "Pochi キャンバス", ".pochi.json", "", "空の .pochi.json"),
            Plain("loomo:flow", "Flow", ".flow", "", "空の .flow"),
            CSharp(CSharpClassId, "クラス", "class", "public class {{name}}\n{\n}\n"),
            CSharp("loomo:cs-interface", "インターフェース", "interface", "public interface {{name}}\n{\n}\n"),
            CSharp("loomo:cs-record", "レコード", "record", "public record {{name}}();\n"),
            CSharp("loomo:cs-enum", "列挙型", "enum", "public enum {{name}}\n{\n}\n"),
            CSharp("loomo:cs-struct", "構造体", "struct", "public struct {{name}}\n{\n}\n"),
            new NewFileTemplate
            {
                Id = FSharpModuleId,
                Title = "モジュール",
                Group = "F#",
                Source = NewFileTemplateSource.Builtin,
                Language = "F#",
                Description = "module 名前空間.名前（.fsproj のコンパイル順の最後に足します）",
                AddToFSharpCompile = true,
                Files = [new NewFileTemplateFile("{{name}}.fs", () => "module {{qualified}}\n\n")],
                Render = (text, values, _) => TemplatePlaceholders.RenderLoomo(
                    text.Replace("{{qualified}}",
                        values.Namespace.Length == 0 ? values.Name : values.Namespace + "." + values.Name,
                        StringComparison.Ordinal), values),
            },
        ];
    }

    /// <summary>自分のテンプレート。templates\ 直下のファイルは「自分のテンプレート」、下のフォルダーはその名前で分ける。
    /// ファイル名がそのまま出力名の形になる（Controller.cs なら「Controller」を選んで「Foo」と打つと Foo.cs）。</summary>
    public static IReadOnlyList<NewFileTemplate> LoadUser(string? directory = null)
    {
        directory ??= UserTemplatesDirectory;
        var templates = new List<NewFileTemplate>();
        try
        {
            if (!Directory.Exists(directory))
                return templates;
            foreach (var path in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
                         .OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
            {
                var fileName = Path.GetFileName(path);
                if (fileName.StartsWith('.') || fileName.Equals("README.md", StringComparison.OrdinalIgnoreCase))
                    continue;
                var relativeDirectory = Path.GetDirectoryName(Path.GetRelativePath(directory, path)) ?? "";
                var dot = fileName.IndexOf('.');
                var title = dot > 0 ? fileName[..dot] : fileName;
                var extension = dot > 0 ? fileName[dot..] : "";
                var captured = path;
                templates.Add(new NewFileTemplate
                {
                    Id = "user:" + Path.GetRelativePath(directory, path),
                    Title = title,
                    Group = relativeDirectory.Length == 0 ? "自分のテンプレート" : "自分のテンプレート — " + relativeDirectory,
                    Source = NewFileTemplateSource.User,
                    Language = LanguageForExtension(extension),
                    Description = captured,
                    Files = [new NewFileTemplateFile("{{name}}" + extension, () => File.ReadAllText(captured))],
                    Render = (text, values, _) => TemplatePlaceholders.RenderLoomo(text, values),
                    AddToFSharpCompile = extension.Equals(".fs", StringComparison.OrdinalIgnoreCase),
                });
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
        return templates;
    }

    /// <summary>テンプレートのフォルダーを用意する（無ければ作り、書き方の説明を置く）。</summary>
    public static string EnsureUserTemplatesDirectory()
    {
        var directory = UserTemplatesDirectory;
        Directory.CreateDirectory(directory);
        var readme = Path.Combine(directory, "README.md");
        if (!File.Exists(readme))
            File.WriteAllText(readme,
                "# 自分のテンプレート\n\n" +
                "このフォルダーに置いたファイルが、Loomo の「新規ファイル」の一覧に出ます。\n\n" +
                "- ファイル名がそのまま形になります。`Controller.cs` を置くと一覧に「Controller」が出て、「Orders」と打つと `Orders.cs` を作ります。\n" +
                "- 下のフォルダーに置くと、そのフォルダー名で一覧が分かれます。\n" +
                "- 中身の次の書き方は作るときに置き換わります：\n" +
                "  - `{{name}}` 打った名前（拡張子なし）\n" +
                "  - `{{namespace}}` プロジェクトとフォルダーから決めた名前空間\n" +
                "  - `{{project}}` プロジェクト名\n" +
                "  - `{{date}}` 今日の日付（2026-01-31）・`{{year}}` 年\n");
        return directory;
    }

    internal static string? LanguageForExtension(string extension)
        => extension.ToLowerInvariant() switch
        {
            ".cs" => "C#",
            ".fs" or ".fsi" or ".fsx" => "F#",
            ".vb" => "VB",
            _ => null,
        };
}
