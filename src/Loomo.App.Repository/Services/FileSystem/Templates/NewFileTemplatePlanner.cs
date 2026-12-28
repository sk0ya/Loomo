using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;


namespace sk0ya.Loomo.App.Services;

/// <summary>新規作成の置き場所（作成先のフォルダーと、それを含むプロジェクト）。</summary>
public sealed record NewFileLocation(string Directory, DotNetProjectInfo? Project)
{
    public string Namespace => DotNetProjectLocator.NamespaceFor(Directory, Project);

    public static NewFileLocation For(string directory, string? workspaceFolder)
        => new(directory, DotNetProjectLocator.FindOwningProject(directory, workspaceFolder));
}

/// <summary>これから書くファイル（絶対パスと中身）。</summary>
/// <param name="Bytes">書くバイト列。null なら <paramref name="Content"/> を UTF-8（BOM なし）で書く。</param>
public sealed record PlannedFile(string FullPath, string Content, byte[]? Bytes = null);

/// <summary>テンプレートと名前から「どこに何を書くか」を決める。書かない（プレビューと作成で同じ答えを使う）。</summary>
public static class NewFileTemplatePlanner
{
    /// <summary>人が打った名前から、テンプレートへ渡す名前（拡張子を除く）を作る。</summary>
    public static NewFileTemplateValues ValuesFor(NewFileTemplate template, string typedName, NewFileLocation location)
    {
        var name = (typedName ?? "").Trim();
        var extension = PrimaryExtension(template);
        if (extension.Length > 0 && name.EndsWith(extension, StringComparison.OrdinalIgnoreCase) && name.Length > extension.Length)
            name = name[..^extension.Length];
        var ns = location.Namespace;
        // VS のテンプレートは namespace を必ず書く形なので、プロジェクトの外ではフォルダー名で埋める（空だと壊れた C# になる）。
        if (ns.Length == 0 && template.Source == NewFileTemplateSource.VisualStudio)
            ns = DotNetProjectLocator.ToIdentifier(Path.GetFileName(Path.TrimEndingDirectorySeparator(location.Directory)));
        return new NewFileTemplateValues(name, ns, location.Project?.Name, location.Project?.RootNamespace);
    }

    /// <summary>書くファイルの一覧。名前が要るのに空・テンプレートが読めない、などは <paramref name="error"/> に理由を返す。</summary>
    public static IReadOnlyList<PlannedFile> Plan(
        NewFileTemplate template, string typedName, NewFileLocation location, out string? error)
    {
        error = template.LoadError;
        if (error is not null)
            return [];
        var typed = (typedName ?? "").Trim();
        if (template.NeedsName && typed.Length == 0)
        {
            error = "名前を入力してください。";
            return [];
        }
        if (typed.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            error = "名前に使えない文字が含まれています。";
            return [];
        }

        // 拡張子付きの名前は、そのまま空のファイルとして作る（空のファイル・Markdown の昔からの動き）。
        if (template.AcceptsOwnExtension && Path.HasExtension(typed)
            && !typed.EndsWith(PrimaryExtension(template), StringComparison.OrdinalIgnoreCase))
            return [new PlannedFile(Path.Combine(location.Directory, typed), "")];

        if (template.IsDotnetNew)
            return [];

        var values = ValuesFor(template, typed, location);
        var planned = new List<PlannedFile>();
        foreach (var file in template.Files)
        {
            string target;
            string content;
            byte[]? bytes = null;
            try
            {
                target = template.Render(file.TargetName, values, "");
                var raw = file.ReadContent();
                content = file.ReplaceParameters ? template.Render(raw, values, target) : raw;
                if (file.Disk is { } disk)
                {
                    bytes = disk.Text is null || content == raw
                        ? disk.Bytes
                        : [.. disk.Text.Preamble, .. disk.Text.Encoding.GetBytes(content)];
                    if (disk.Text is null)
                        content = "（文字のファイルではないので、そのまま写します）";
                }
            }
            catch (EncoderFallbackException)
            {
                error = $"{file.TargetName} の文字コード（{file.Disk?.Text?.Name}）で書けない文字が入っています。";
                return [];
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                error = $"テンプレートを読めませんでした: {ex.Message}";
                return [];
            }
            // 値の中の / や \ で、思わぬフォルダーができないように。
            if (template.Fields.Count > 0 && Separators(target) != Separators(file.TargetName))
            {
                error = $"ファイル名に使えない文字が含まれています: {target}";
                return [];
            }
            target = target.Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
            if (target.Length == 0 || target.Split(Path.DirectorySeparatorChar).Any(part => part is "" or "." or ".."
                    || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0))
            {
                error = $"テンプレートのファイル名が正しくありません: {file.TargetName}";
                return [];
            }
            var fullPath = Path.Combine(location.Directory, target);
            if (planned.Any(other => other.FullPath.Equals(fullPath, StringComparison.OrdinalIgnoreCase)))
            {
                error = $"{target} が 2 つできてしまいます。値を変えてください。";
                return [];
            }
            planned.Add(new PlannedFile(fullPath, content, bytes));
        }
        return planned;
    }

    private static int Separators(string path) => path.Count(c => c is '/' or '\\');

    /// <summary>作ろうとしているうち既にあるもの（作成の前に止めて知らせる）。</summary>
    public static IReadOnlyList<string> Existing(IEnumerable<PlannedFile> planned)
        => planned.Where(file => File.Exists(file.FullPath) || Directory.Exists(file.FullPath))
            .Select(file => file.FullPath).ToList();

    private static string PrimaryExtension(NewFileTemplate template)
    {
        // 出力名は「{{name}}.pochi.json」「$fileinputname$.xaml.cs」のように名前の欄＋拡張子。欄の後ろ全部を拡張子とみなす
        // （二重の拡張子も 1 つとして扱う）。欄で始まらない名前は普通の拡張子。
        var name = Path.GetFileName(template.Files.FirstOrDefault()?.TargetName ?? "");
        var end = name.StartsWith("{{", StringComparison.Ordinal) ? name.IndexOf("}}", StringComparison.Ordinal) + 2
            : name.StartsWith('$') ? name.IndexOf('$', 1) + 1
            : 0;
        var rest = end > 0 ? name[end..] : "";
        return rest.StartsWith('.') && !rest.Contains('$') && !rest.Contains('{')
            ? rest
            : Path.GetExtension(name);
    }
}
