using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using sk0ya.Loomo.CSharp.Projects;

namespace sk0ya.Loomo.App.Services;

/// <summary>フォルダー（またはプロジェクトファイル自身）に置かれた .NET プロジェクト。</summary>
internal sealed record DotNetProjectEntry(
    string FullPath,
    string Name,
    string LanguageLabel,
    bool IsTestProject);

/// <summary>右クリックされた項目が .NET プロジェクトのフォルダーかを見る。フォルダーは直下だけを見る
/// （メニューを開くたびに呼ぶので、配下まで潜って待たせない）。プロジェクトファイル自身もその1件として扱う。</summary>
internal static class DotNetProjectFolder
{
    private static readonly (string Extension, string Label)[] Kinds =
    [
        (".csproj", "C#"),
        (".fsproj", "F#"),
    ];

    public static IReadOnlyList<DotNetProjectEntry> Find(string path, bool isDirectory)
    {
        try
        {
            if (!isDirectory)
                return LabelFor(path) is { } label && File.Exists(path)
                    ? [Create(path, label)]
                    : [];

            if (!Directory.Exists(path))
                return [];
            return Directory.EnumerateFiles(path, "*.?sproj", SearchOption.TopDirectoryOnly)
                .Select(file => (File: file, Label: LabelFor(file)))
                .Where(pair => pair.Label is not null)
                .OrderBy(pair => Path.GetFileName(pair.File), StringComparer.OrdinalIgnoreCase)
                .Select(pair => Create(pair.File, pair.Label!))
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return [];
        }
    }

    /// <summary>メニューの見出し。中身（言語とプロジェクト名）をそのまま書く。</summary>
    public static string HeaderFor(DotNetProjectEntry project)
        => $"{project.LanguageLabel} プロジェクト（{project.Name}）";

    private static string? LabelFor(string path)
    {
        var extension = Path.GetExtension(path);
        foreach (var (kindExtension, label) in Kinds)
            if (string.Equals(extension, kindExtension, StringComparison.OrdinalIgnoreCase))
                return label;
        return null;
    }

    private static DotNetProjectEntry Create(string path, string label)
        => new(path, Path.GetFileNameWithoutExtension(path), label, CSharpProjectDiscovery.IsTestProject(path));
}
