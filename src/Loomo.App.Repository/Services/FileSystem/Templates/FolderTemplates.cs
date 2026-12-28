using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace sk0ya.Loomo.App.Services;

/// <summary>フォルダー 1 つで 1 つのテンプレート（§3）。<c>templates\月報セット\template.json</c> と、その隣のファイルで
/// 1 セット。ファイル名と中身の <c>{{年月}}</c> が、使うときに聞く欄になる。
/// <para><c>fields</c> を書いたら<b>書いた名前だけ</b>が欄で、ほかの <c>{{…}}</c> は文字のまま残す（Vue や Jinja のファイルを
/// 壊さない）。書かなければファイル名と中身から拾う。</para></summary>
public static partial class FolderTemplates
{
    public const string ManifestName = "template.json";

    /// <summary>聞かずに Loomo が埋める名前。<c>name</c> はフォルダーのテンプレートでは普通の欄。</summary>
    private static readonly HashSet<string> Automatic =
        new(StringComparer.OrdinalIgnoreCase) { "namespace", "project", "date", "year" };

    public static bool IsFolderTemplate(string directory) => File.Exists(Path.Combine(directory, ManifestName));

    /// <summary>読む。壊れていたら黙って消さず、一覧に出したうえで選んだときに理由を見せる（<see cref="NewFileTemplate.LoadError"/>）。</summary>
    public static NewFileTemplate Load(string directory, string templatesRoot)
    {
        var folderName = Path.GetFileName(directory);
        var title = folderName;
        string? description = null, error = null;
        IReadOnlyList<string> names = [];
        List<NewFileTemplateFile> files = [];
        try
        {
            var (jsonTitle, jsonDescription, fields) = ReadManifest(Path.Combine(directory, ManifestName));
            title = string.IsNullOrWhiteSpace(jsonTitle) ? folderName : jsonTitle.Trim();
            description = string.IsNullOrWhiteSpace(jsonDescription) ? null : jsonDescription.Trim();
            files = Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
                .Select(path => (Path: path, Relative: Path.GetRelativePath(directory, path)))
                .Where(file => !file.Relative.Equals(ManifestName, StringComparison.OrdinalIgnoreCase))
                .OrderBy(file => file.Relative, StringComparer.CurrentCultureIgnoreCase)
                .Select(file => NewFileTemplateFile.FromDisk(file.Relative, file.Path))
                .ToList();
            names = fields ?? files
                .SelectMany(file => FieldsIn(file.TargetName).Concat(FieldsIn(file.ReadContent())))
                .Distinct(StringComparer.Ordinal).ToList();
            if (files.Count == 0)
                error = "このテンプレートのフォルダーにはファイルがありません。";
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException)
        {
            error = $"{ManifestName} を読めません: {ex.Message}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            error = $"テンプレートを読めませんでした: {ex.Message}";
        }

        var group = Path.GetRelativePath(templatesRoot, Path.GetDirectoryName(directory)!);
        return new NewFileTemplate
        {
            Id = "user:" + Path.GetRelativePath(templatesRoot, directory),
            Title = title,
            Group = LoomoFileTemplates.UserGroup(group == "." ? "" : group),
            Source = NewFileTemplateSource.User,
            Description = description,
            NeedsName = false,
            Files = files,
            Fields = names.Where(name => !Automatic.Contains(name)).ToList(),
            LoadError = error,
            UserPath = directory,
            Render = (text, values, _) => Render(text, names, values),
        };
    }

    /// <summary><paramref name="names"/> に挙がった名前だけを置き換える。まだ値の無い欄は <c>{{年月}}</c> のまま見せる。</summary>
    internal static string Render(string text, IReadOnlyList<string> names, NewFileTemplateValues values)
        => names.Count == 0 ? text : FieldPattern().Replace(text, match =>
        {
            var name = match.Groups[1].Value.Trim();
            if (!names.Contains(name))
                return match.Value;
            if (Automatic.Contains(name))
                return TemplatePlaceholders.RenderLoomo("{{" + name + "}}", values);
            return values.Fields is { } typed && typed.TryGetValue(name, out var value) && value.Length > 0
                ? value
                : match.Value;
        });

    internal static IEnumerable<string> FieldsIn(string text)
        => FieldPattern().Matches(text).Select(match => match.Groups[1].Value.Trim()).Where(name => name.Length > 0);

    /// <summary>欄の名前に使えるか（ファイル名にも入るので、ファイル名に使える文字だけ）。</summary>
    public static bool IsValidFieldName(string name)
        => name.Length > 0 && name == name.Trim()
           && FieldPattern().Match("{{" + name + "}}") is { Success: true } match && match.Length == name.Length + 4;

    // ${{ … }}（GitHub Actions）は欄とみなさない。
    [GeneratedRegex(@"(?<!\$)\{\{([^{}\\/:*?""<>|\r\n\t]+)\}\}")]
    private static partial Regex FieldPattern();

    private static (string? Title, string? Description, IReadOnlyList<string>? Fields) ReadManifest(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path),
            new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        if (document.RootElement.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("全体を { } で囲んでください。");
        string? title = null, description = null;
        List<string>? fields = null;
        foreach (var property in document.RootElement.EnumerateObject())
            switch (property.Name.ToLowerInvariant())
            {
                case "title": title = Text(property.Value, "title"); break;
                case "description": description = Text(property.Value, "description"); break;
                case "fields":
                    if (property.Value.ValueKind != JsonValueKind.Array)
                        throw new InvalidDataException("fields は [\"年月\"] のような名前の並びにしてください。");
                    fields = property.Value.EnumerateArray().Select(item => Text(item, "fields の中身")).Distinct().ToList();
                    if (fields.FirstOrDefault(name => !IsValidFieldName(name)) is { } bad)
                        throw new InvalidDataException($"fields の「{bad}」は欄の名前に使えません（中かっこと、ファイル名に使えない文字は不可）。");
                    break;
            }
        return (title, description, fields);

        static string Text(JsonElement value, string what) => value.ValueKind == JsonValueKind.String
            ? value.GetString()!
            : throw new InvalidDataException($"{what} は文字列にしてください。");
    }
}
