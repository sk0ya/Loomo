using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Xml.Linq;
using sk0ya.Loomo.Core.Settings;

namespace sk0ya.Loomo.App.Services;

/// <summary>Visual Studio の項目テンプレート（.vstemplate）を読む。VS 本体の ItemTemplates と、
/// ドキュメントの「Visual Studio 20xx\Templates\ItemTemplates」（zip を含む自作分）。
/// 作るときに VS の画面を動かすもの（WizardExtension）と隠し項目は外す——Loomo には動かせないため。
/// 全部を読むと数秒〜十数秒かかるので、読んだ結果（どのファイルをどう作るか）をディスクに覚え、次からはすぐ出す。</summary>
public static class VisualStudioItemTemplates
{
    private static readonly XNamespace Ns = "http://schemas.microsoft.com/developer/vstemplate/2005";
    private static readonly object RefreshLock = new();
    private static Task<IReadOnlyList<NewFileTemplate>>? _refresh;

    private static string CachePath => Path.Combine(LoomoDataPaths.Local, "templates", "visual-studio-items.json");

    /// <summary>覚えている一覧（無ければ null）。すぐ返る。</summary>
    public static IReadOnlyList<NewFileTemplate>? Cached()
    {
        try
        {
            if (!File.Exists(CachePath))
                return null;
            var descriptors = JsonSerializer.Deserialize<List<VsTemplateDescriptor>>(File.ReadAllText(CachePath));
            return descriptors?.Select(ToTemplate).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>この PC の VS を読み直して覚え直す（この process で 1 回だけ）。</summary>
    public static Task<IReadOnlyList<NewFileTemplate>> RefreshAsync()
    {
        lock (RefreshLock)
            return _refresh ??= Task.Run(() =>
            {
                var descriptors = Scan(DefaultRoots());
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(CachePath)!);
                    File.WriteAllText(CachePath, JsonSerializer.Serialize(descriptors));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
                return (IReadOnlyList<NewFileTemplate>)descriptors.Select(ToTemplate).ToList();
            });
    }

    /// <summary>指定の置き場を読む（覚えない）。</summary>
    public static IReadOnlyList<NewFileTemplate> Load(IEnumerable<string> roots)
        => Scan(roots).Select(ToTemplate).ToList();

    internal static List<VsTemplateDescriptor> Scan(IEnumerable<string> roots)
    {
        var preferredLcid = CultureInfo.CurrentUICulture.LCID.ToString(CultureInfo.InvariantCulture);
        var candidates = new List<(VsTemplateDescriptor Descriptor, int Rank)>();
        foreach (var root in roots)
        {
            if (!Directory.Exists(root))
                continue;
            List<string> files;
            try
            {
                files = Directory.EnumerateFiles(root, "*.vstemplate", SearchOption.AllDirectories)
                    .Concat(Directory.EnumerateFiles(root, "*.zip", SearchOption.AllDirectories))
                    .ToList();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }
            foreach (var file in files)
            {
                if (Read(file, root) is not { } descriptor)
                    continue;
                // 同じテンプレートが言語別（1033＝英語・1041＝日本語…）や VS の版ごとに入っている。表示言語のものを残す。
                var locale = LocaleOf(file, root);
                var rank = locale == preferredLcid ? 0 : locale == "1033" ? 1 : locale is null ? 2 : 3;
                candidates.Add((descriptor, rank));
            }
        }
        var unique = candidates
            .GroupBy(candidate => candidate.Descriptor.Id, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.OrderBy(candidate => candidate.Rank).First().Descriptor)
            .ToList();

        // 名前が重なるもの（VS の名前は DLL の中なので、ひな形のファイル名から作っている）は TemplateID の末尾を添える。
        foreach (var clash in unique.GroupBy(d => (d.Group, d.Title)).Where(g => g.Count() > 1))
            foreach (var descriptor in clash)
                descriptor.Title += $"（{ShortId(descriptor.Id)}）";

        return unique
            .OrderBy(d => d.Group, StringComparer.OrdinalIgnoreCase)
            .ThenBy(d => d.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>VS 本体（2017 以降の既定の場所）と、ドキュメントの自作テンプレートの置き場。</summary>
    public static IReadOnlyList<string> DefaultRoots()
    {
        var roots = new List<string>();
        foreach (var programFiles in new[]
                 {
                     Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                     Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                 }.Where(path => path.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var vs = Path.Combine(programFiles, "Microsoft Visual Studio");
            try
            {
                if (!Directory.Exists(vs)) continue;
                // 新しい版を先に。
                foreach (var year in Directory.EnumerateDirectories(vs).OrderByDescending(path => path, StringComparer.OrdinalIgnoreCase))
                    foreach (var edition in Directory.EnumerateDirectories(year))
                        roots.Add(Path.Combine(edition, "Common7", "IDE", "ItemTemplates"));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        try
        {
            if (documents.Length > 0 && Directory.Exists(documents))
                foreach (var vs in Directory.EnumerateDirectories(documents, "Visual Studio *")
                             .OrderByDescending(path => path, StringComparer.OrdinalIgnoreCase))
                    roots.Add(Path.Combine(vs, "Templates", "ItemTemplates"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
        return roots.Where(Directory.Exists).ToList();
    }

    internal static VsTemplateDescriptor? Read(string path, string root)
    {
        try
        {
            if (path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                using var archive = ZipFile.OpenRead(path);
                var entry = archive.Entries.FirstOrDefault(e => e.FullName.EndsWith(".vstemplate", StringComparison.OrdinalIgnoreCase));
                if (entry is null)
                    return null;
                XDocument zipped;
                using (var stream = entry.Open())
                    zipped = XDocument.Load(stream);
                var baseDirectory = Path.GetDirectoryName(entry.FullName)?.Replace('\\', '/') ?? "";
                var names = archive.Entries.Select(e => e.FullName.Replace('\\', '/')).ToHashSet(StringComparer.OrdinalIgnoreCase);
                string EntryName(string relative)
                    => (baseDirectory.Length == 0 ? relative : baseDirectory + "/" + relative).Replace('\\', '/');
                return Parse(zipped, path, root, relative => names.Contains(EntryName(relative)) ? EntryName(relative) : null, zip: path);
            }

            var document = XDocument.Load(path);
            var directory = Path.GetDirectoryName(path)!;
            return Parse(document, path, root,
                relative => File.Exists(Path.Combine(directory, relative)) ? Path.Combine(directory, relative) : null, zip: null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or System.Xml.XmlException)
        {
            return null;
        }
    }

    /// <summary>.vstemplate の中身から一覧の 1 行の元を作る。項目テンプレートでない・VS の画面が要る・隠し・
    /// 中身のファイルが見つからない、のどれかなら null。<paramref name="locate"/> は中身の相対パス→読む場所（無ければ null）。</summary>
    internal static VsTemplateDescriptor? Parse(
        XDocument document, string sourcePath, string root, Func<string, string?> locate, string? zip)
    {
        var vsTemplate = document.Root;
        if (vsTemplate is null || vsTemplate.Name != Ns + "VSTemplate"
            || !string.Equals((string?)vsTemplate.Attribute("Type"), "Item", StringComparison.OrdinalIgnoreCase))
            return null;
        if (vsTemplate.Element(Ns + "WizardExtension") is not null)
            return null;
        var data = vsTemplate.Element(Ns + "TemplateData");
        var content = vsTemplate.Element(Ns + "TemplateContent");
        if (data is null || content is null)
            return null;
        if (string.Equals(data.Element(Ns + "Hidden")?.Value.Trim(), "true", StringComparison.OrdinalIgnoreCase))
            return null;

        var defaultName = data.Element(Ns + "DefaultName")?.Value.Trim() ?? "";
        var templateId = data.Element(Ns + "TemplateID")?.Value.Trim();
        var projectType = data.Element(Ns + "ProjectType")?.Value.Trim() ?? "";
        var subType = data.Element(Ns + "ProjectSubType")?.Value.Trim() ?? "";

        var items = new List<(string Relative, string? TargetFileName, bool Replace)>();
        CollectItems(content, "", items);
        if (items.Count == 0)
            return null;
        var located = items.Select(item => locate(item.Relative)).ToList();
        if (located.Any(location => location is null))
            return null;

        // VS の名前・説明はたいてい DLL のリソース（Package＋ID）を指していて読めない。そのときは拡張子付きの既定の
        // ファイル名（App.config・App.xaml）で見分ける。
        var title = LiteralText(data.Element(Ns + "Name"))
            ?? (defaultName.Length > 0 ? defaultName : null)
            ?? templateId?.Split('.').Last()
            ?? Path.GetFileNameWithoutExtension(sourcePath);
        var description = LiteralText(data.Element(Ns + "Description"));
        var defaultExtension = Path.GetExtension(defaultName.Length > 0 ? defaultName : items[0].Relative);

        var files = new List<VsTemplateFile>();
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            string target;
            if (item.TargetFileName is { Length: > 0 } explicitName)
                target = explicitName;
            else if (items.Count == 1)
                target = "$fileinputname$" + defaultExtension; // 1 ファイルのテンプレートは、人が打った名前で作る（VS と同じ）
            else
                target = item.Relative;
            files.Add(new VsTemplateFile(target, located[i]!, item.Replace));
        }

        return new VsTemplateDescriptor
        {
            // TemplateID が無いものは、言語のフォルダー（1033 等）を除いたパスで同じものを束ねる。
            Id = "vs:" + (templateId ?? string.Join('/', Path.GetRelativePath(root, sourcePath)
                .Split(Path.DirectorySeparatorChar)
                .Where(segment => !(segment.Length == 4 && segment.All(char.IsDigit))))),
            Title = title,
            Group = "Visual Studio — " + GroupName(projectType, subType),
            Language = LanguageOf(projectType, subType),
            Description = (description is null ? "" : description + " — ") + sourcePath,
            Zip = zip,
            Files = files,
        };
    }

    private static NewFileTemplate ToTemplate(VsTemplateDescriptor descriptor)
        => new()
        {
            Id = descriptor.Id,
            Title = descriptor.Title,
            Group = descriptor.Group,
            Source = NewFileTemplateSource.VisualStudio,
            Language = descriptor.Language,
            Description = descriptor.Description,
            Files = descriptor.Files
                .Select(file => new NewFileTemplateFile(file.Target, Reader(descriptor.Zip, file.Source), file.Replace))
                .ToList(),
            Render = (text, values, itemName) => TemplatePlaceholders.RenderVisualStudio(text, values, itemName),
        };

    private static Func<string> Reader(string? zip, string source)
        => zip is null
            ? () => File.ReadAllText(source)
            : () =>
            {
                using var archive = ZipFile.OpenRead(zip);
                var entry = archive.Entries.First(e =>
                    string.Equals(e.FullName.Replace('\\', '/'), source, StringComparison.OrdinalIgnoreCase));
                using var reader = new StreamReader(entry.Open());
                return reader.ReadToEnd();
            };

    private static void CollectItems(XElement parent, string folder, List<(string, string?, bool)> items)
    {
        foreach (var element in parent.Elements())
        {
            if (element.Name == Ns + "ProjectItem")
            {
                var relative = element.Value.Trim();
                if (relative.Length == 0) continue;
                var target = (string?)element.Attribute("TargetFileName");
                if (folder.Length > 0)
                {
                    relative = folder + "/" + relative;
                    target = target is null ? null : folder + "/" + target;
                }
                var replace = string.Equals((string?)element.Attribute("ReplaceParameters"), "true", StringComparison.OrdinalIgnoreCase);
                items.Add((relative, target, replace));
            }
            else if (element.Name == Ns + "Folder")
            {
                var name = (string?)element.Attribute("Name") ?? "";
                CollectItems(element, folder.Length == 0 ? name : folder + "/" + name, items);
            }
        }
    }

    private static string? LiteralText(XElement? element)
    {
        if (element is null || element.Attribute("Package") is not null || element.Attribute("ID") is not null)
            return null;
        var text = element.Value.Trim();
        return text.Length == 0 ? null : text;
    }

    private static string? LanguageOf(string projectType, string subType)
    {
        var key = projectType.Equals("Web", StringComparison.OrdinalIgnoreCase) ? subType : projectType;
        return key.ToLowerInvariant() switch
        {
            "csharp" => "C#",
            "visualbasic" or "vb" => "VB",
            "fsharp" => "F#",
            _ => null,
        };
    }

    private static string GroupName(string projectType, string subType)
    {
        static string Pretty(string type) => type.ToLowerInvariant() switch
        {
            "csharp" => "C#",
            "visualbasic" or "vb" => "Visual Basic",
            "fsharp" => "F#",
            "visualc" or "vc" => "C++",
            "" => "その他",
            _ => type,
        };
        return projectType.Equals("Web", StringComparison.OrdinalIgnoreCase) && subType.Length > 0
            ? "Web（" + Pretty(subType) + "）"
            : Pretty(projectType);
    }

    private static string ShortId(string id)
    {
        var bare = id.StartsWith("vs:", StringComparison.Ordinal) ? id[3..] : id;
        var parts = bare.Split(['.', '/'], StringSplitOptions.RemoveEmptyEntries);
        return string.Join(".", parts.TakeLast(Math.Min(2, parts.Length)));
    }

    /// <summary>パスの途中の 4 桁の数字のフォルダー（1033・1041 …）＝そのテンプレートの言語。</summary>
    private static string? LocaleOf(string path, string root)
    {
        foreach (var segment in Path.GetRelativePath(root, path).Split(Path.DirectorySeparatorChar))
            if (segment.Length == 4 && segment.All(char.IsDigit))
                return segment;
        return null;
    }
}

/// <summary>VS のテンプレートの読み取り結果（ディスクに覚える形）。</summary>
internal sealed class VsTemplateDescriptor
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Group { get; set; } = "";
    public string? Language { get; set; }
    public string? Description { get; set; }
    /// <summary>zip のテンプレートなら zip のパス（<see cref="VsTemplateFile.Source"/> はその中の名前）。</summary>
    public string? Zip { get; set; }
    public List<VsTemplateFile> Files { get; set; } = [];
}

/// <summary>作る 1 ファイル：出力名（VS の書式）・読む場所・置き換えるか。</summary>
internal sealed record VsTemplateFile(string Target, string Source, bool Replace);
