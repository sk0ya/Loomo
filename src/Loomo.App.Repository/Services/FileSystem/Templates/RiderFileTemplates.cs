using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace sk0ya.Loomo.App.Services;

/// <summary>Rider（ReSharper）の設定ファイル（.DotSettings）に自分で定義したファイルテンプレートを読む。
/// 組み込みのファイルテンプレートは Rider の DLL の中にあり版ごとに形が変わるので読まない（クラス等は同梱のひな形と
/// dotnet new で足りる）。読む場所は Rider のグローバル設定と、ソリューションの .sln.DotSettings。</summary>
public static class RiderFileTemplates
{
    private const string TemplatePrefix = "/Default/PatternsAndTemplates/LiveTemplates/Template/=";

    public static IReadOnlyList<NewFileTemplate> Load(IEnumerable<string>? extraSettingsFiles = null)
        => LoadFrom(DefaultSettingsFiles().Concat(extraSettingsFiles ?? []));

    public static IReadOnlyList<NewFileTemplate> LoadFrom(IEnumerable<string> settingsFiles)
    {
        var templates = new Dictionary<string, NewFileTemplate>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in settingsFiles.Distinct(StringComparer.OrdinalIgnoreCase))
            foreach (var template in ReadFile(file))
                templates[template.Id] = template; // 後に読んだ設定（ソリューション）が勝つ
        return templates.Values
            .OrderBy(template => template.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>いちばん新しい Rider のグローバル設定と、版をまたいで共有する設定。</summary>
    public static IReadOnlyList<string> DefaultSettingsFiles()
    {
        var files = new List<string>();
        var jetBrains = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "JetBrains");
        try
        {
            if (!Directory.Exists(jetBrains))
                return files;
            var shared = Path.Combine(jetBrains, "Shared", "vAny", "GlobalSettingsStorage.DotSettings");
            if (File.Exists(shared))
                files.Add(shared);
            var latest = Directory.EnumerateDirectories(jetBrains, "Rider*")
                .Select(path => Path.Combine(path, "resharper-host", "GlobalSettingsStorage.DotSettings"))
                .Where(File.Exists)
                .OrderBy(path => VersionOf(path))
                .LastOrDefault();
            if (latest is not null)
                files.Add(latest);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
        return files;
    }

    /// <summary>作成先から上へ（8 段まで）辿って見つかるソリューションの設定（.sln.DotSettings と、その .user）。
    /// 近いソリューションの設定ほど後ろ（＝後で読んで勝つ）。</summary>
    public static IReadOnlyList<string> SolutionSettingsFiles(string startDirectory)
    {
        var found = new List<string>();
        try
        {
            var current = new DirectoryInfo(startDirectory);
            for (var depth = 0; current is not null && depth < 8; depth++, current = current.Parent)
            {
                var here = current.EnumerateFiles("*.sln.DotSettings")
                    .Concat(current.EnumerateFiles("*.sln.DotSettings.user"))
                    .Concat(current.EnumerateFiles("*.slnx.DotSettings"))
                    .Concat(current.EnumerateFiles("*.slnx.DotSettings.user"))
                    .Select(file => file.FullName)
                    .OrderBy(path => path.EndsWith(".user", StringComparison.OrdinalIgnoreCase) ? 1 : 0);
                found.InsertRange(0, here);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
        }
        return found;
    }

    internal static IEnumerable<NewFileTemplate> ReadFile(string path)
    {
        XDocument document;
        try
        {
            document = XDocument.Load(path, LoadOptions.PreserveWhitespace);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException)
        {
            return [];
        }
        return Parse(document, path);
    }

    internal static IEnumerable<NewFileTemplate> Parse(XDocument document, string sourcePath)
    {
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        var entries = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var element in document.Root?.Elements() ?? [])
        {
            var key = (string?)element.Attribute(xaml + "Key");
            if (key is null || !key.StartsWith(TemplatePrefix, StringComparison.Ordinal))
                continue;
            var rest = key[TemplatePrefix.Length..];
            var slash = rest.IndexOf('/');
            if (slash <= 0)
                continue;
            var id = rest[..slash];
            if (!entries.TryGetValue(id, out var properties))
                entries[id] = properties = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            properties[rest[(slash + 1)..]] = element.Value;
        }

        foreach (var (id, properties) in entries)
        {
            // ファイルテンプレートだけ（ライブテンプレート・サラウンドテンプレートは対象外）。
            if (!IsTrue(properties, "Applicability/=File/@EntryIndexedValue"))
                continue;
            if (!properties.TryGetValue("Text/@EntryValue", out var text))
                continue;
            if (properties.TryGetValue("@KeyIndexDefined", out var defined) && !IsTrueValue(defined))
                continue;

            var extension = properties.GetValueOrDefault("CustomProperties/=Extension/@EntryIndexedValue", "").Trim().TrimStart('.');
            var description = properties.GetValueOrDefault("Description/@EntryValue", "").Trim();
            var shortcut = properties.GetValueOrDefault("Shortcut/@EntryValue", "").Trim();
            var fields = properties
                .Where(pair => pair.Key.StartsWith("Field/=", StringComparison.Ordinal)
                               && pair.Key.EndsWith("/Expression/@EntryValue", StringComparison.Ordinal))
                .ToDictionary(
                    pair => pair.Key["Field/=".Length..pair.Key.IndexOf('/', "Field/=".Length)],
                    pair => pair.Value,
                    StringComparer.OrdinalIgnoreCase);

            var title = description.Length > 0 ? description : shortcut.Length > 0 ? shortcut : id;
            var dotExtension = extension.Length > 0 ? "." + extension : "";
            var captured = text;
            yield return new NewFileTemplate
            {
                Id = "rider:" + id,
                Title = title,
                Group = "Rider",
                Source = NewFileTemplateSource.Rider,
                Language = LoomoFileTemplates.LanguageForExtension(dotExtension),
                Description = sourcePath,
                Files = [new NewFileTemplateFile("{{name}}" + dotExtension, () => captured)],
                // 出力名（itemName が空で呼ばれる）は Loomo の書式、本文は Rider の書式。
                Render = (body, values, itemName) => itemName.Length == 0
                    ? TemplatePlaceholders.RenderLoomo(body, values)
                    : TemplatePlaceholders.RenderRider(body, values, fields),
                AddToFSharpCompile = dotExtension.Equals(".fs", StringComparison.OrdinalIgnoreCase),
            };
        }
    }

    private static bool IsTrue(Dictionary<string, string> properties, string key)
        => properties.TryGetValue(key, out var value) && IsTrueValue(value);

    private static bool IsTrueValue(string value)
        => string.Equals(value.Trim(), "True", StringComparison.OrdinalIgnoreCase);

    private static Version VersionOf(string settingsPath)
    {
        // ...\JetBrains\Rider2025.1\resharper-host\... の "2025.1"
        var folder = Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(settingsPath)) ?? "");
        return Version.TryParse(folder["Rider".Length..], out var version) ? version : new Version(0, 0);
    }
}
