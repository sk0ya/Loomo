using System.Text;
using System.Xml.Linq;

namespace sk0ya.Loomo.CSharp.Projects;

/// <summary>フォルダーを含む .NET プロジェクト（.csproj／.fsproj／.vbproj）。</summary>
/// <param name="ProjectPath">プロジェクトファイルの絶対パス。</param>
/// <param name="Language">"C#"／"F#"／"VB"。</param>
/// <param name="RootNamespace">RootNamespace（無ければプロジェクト名から作る）。</param>
public sealed record DotNetProjectInfo(string ProjectPath, string Language, string RootNamespace)
{
    public string ProjectDirectory => Path.GetDirectoryName(ProjectPath)!;
    public string Name => Path.GetFileNameWithoutExtension(ProjectPath);
}

/// <summary>新規ファイルの置き場所から、持ち主のプロジェクトと名前空間を決める（VS の「新しい項目の追加」と同じ規則：
/// RootNamespace ＋ プロジェクトから見たフォルダー）。ファイルを書かず、読むのはプロジェクトファイルだけ。</summary>
public static class DotNetProjectLocator
{
    private static readonly (string Pattern, string Language)[] Kinds =
    [
        ("*.csproj", "C#"),
        ("*.fsproj", "F#"),
        ("*.vbproj", "VB"),
    ];

    /// <summary><paramref name="directory"/> から上へ辿って最初に見つかるプロジェクト。<paramref name="stopAt"/>
    /// （ワークスペースのフォルダー）より上は見ない。見つからなければ null。</summary>
    public static DotNetProjectInfo? FindOwningProject(string directory, string? stopAt)
    {
        try
        {
            var current = new DirectoryInfo(Path.GetFullPath(directory));
            var limit = stopAt is { Length: > 0 } ? Path.GetFullPath(stopAt).TrimEnd('\\', '/') : null;
            for (var depth = 0; current is not null && depth < 32; depth++)
            {
                foreach (var (pattern, language) in Kinds)
                {
                    var project = current.EnumerateFiles(pattern, SearchOption.TopDirectoryOnly)
                        .OrderBy(file => file.Name, StringComparer.OrdinalIgnoreCase)
                        .FirstOrDefault();
                    if (project is not null)
                        return new DotNetProjectInfo(project.FullName, language, ReadRootNamespace(project.FullName));
                }
                if (limit is not null && string.Equals(current.FullName.TrimEnd('\\', '/'), limit, StringComparison.OrdinalIgnoreCase))
                    return null;
                current = current.Parent;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException)
        {
        }
        return null;
    }

    /// <summary><paramref name="directory"/> に置くファイルの名前空間。RootNamespace ＋ プロジェクトから見たフォルダー
    /// （各段を識別子にならす）。プロジェクトの外なら空文字。</summary>
    public static string NamespaceFor(string directory, DotNetProjectInfo? project)
    {
        if (project is null)
            return "";
        var segments = new List<string>();
        if (project.RootNamespace.Length > 0)
            segments.Add(project.RootNamespace);
        var relative = Path.GetRelativePath(project.ProjectDirectory, Path.GetFullPath(directory));
        if (relative != "." && !relative.StartsWith("..", StringComparison.Ordinal) && !Path.IsPathRooted(relative))
            segments.AddRange(relative.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries).Select(ToIdentifier));
        return string.Join(".", segments.Where(segment => segment.Length > 0));
    }

    /// <summary>ファイル名やフォルダー名を、型名・名前空間の 1 段に使える識別子へならす（VS の $safeitemrootname$ と同じ考え方）。</summary>
    public static string ToIdentifier(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var ch in text.Trim())
            builder.Append(char.IsLetterOrDigit(ch) || ch == '_' ? ch : '_');
        if (builder.Length > 0 && char.IsDigit(builder[0]))
            builder.Insert(0, '_');
        return builder.ToString();
    }

    private static string ReadRootNamespace(string projectPath)
    {
        try
        {
            var document = XDocument.Load(projectPath);
            var value = document.Descendants()
                .Where(element => element.Name.LocalName == "RootNamespace")
                .Select(element => element.Value.Trim())
                .LastOrDefault(text => text.Length > 0 && !text.Contains("$("));
            if (value is not null)
                return value;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException)
        {
        }
        // 既定の RootNamespace はプロジェクト名（MSBuild は記号を _ に置き換える）。
        return string.Join(".", Path.GetFileNameWithoutExtension(projectPath)
            .Split('.', StringSplitOptions.RemoveEmptyEntries).Select(ToIdentifier));
    }
}
