using System.Text;

namespace sk0ya.Loomo.CSharp.Projects;

/// <summary>F# はコンパイル順を .fsproj の &lt;Compile Include&gt; で決めるので、置いただけのファイルはビルドに入らない。
/// 新しいファイルを最後の Compile の後ろへ足す（VS・Rider の「新しい項目」と同じ）。書式を崩さないよう行で差し込む。</summary>
public static class FSharpCompileOrder
{
    /// <summary>足した相対パスを返す（既に載っているものは足さない）。</summary>
    public static IReadOnlyList<string> Append(string fsprojPath, IEnumerable<string> files)
    {
        var projectDirectory = Path.GetDirectoryName(fsprojPath)!;
        var text = File.ReadAllText(fsprojPath);
        var newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var lines = text.Split(newline).ToList();

        var relatives = files
            .Where(file => file.EndsWith(".fs", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".fsi", StringComparison.OrdinalIgnoreCase))
            .Select(file => Path.GetRelativePath(projectDirectory, file).Replace('/', '\\'))
            .Where(relative => !relative.StartsWith("..", StringComparison.Ordinal))
            .Where(relative => !lines.Any(line => line.Contains($"Include=\"{relative}\"", StringComparison.OrdinalIgnoreCase)))
            .ToList();
        if (relatives.Count == 0)
            return relatives;

        var lastCompile = lines.FindLastIndex(line => line.TrimStart().StartsWith("<Compile ", StringComparison.Ordinal));
        if (lastCompile >= 0)
        {
            var indent = lines[lastCompile][..(lines[lastCompile].Length - lines[lastCompile].TrimStart().Length)];
            // 1 行で閉じていない Compile（子要素付き）は、その閉じタグの後ろへ。
            var insertAt = lastCompile + 1;
            if (!lines[lastCompile].TrimEnd().EndsWith("/>", StringComparison.Ordinal))
            {
                var close = lines.FindIndex(lastCompile, line => line.Contains("</Compile>", StringComparison.Ordinal));
                if (close >= 0) insertAt = close + 1;
            }
            lines.InsertRange(insertAt, relatives.Select(relative => $"{indent}<Compile Include=\"{relative}\" />"));
        }
        else
        {
            var end = lines.FindLastIndex(line => line.TrimStart().StartsWith("</Project>", StringComparison.Ordinal));
            if (end < 0)
                throw new InvalidOperationException($"{Path.GetFileName(fsprojPath)} に </Project> が見つかりません。");
            var group = new List<string> { "  <ItemGroup>" };
            group.AddRange(relatives.Select(relative => $"    <Compile Include=\"{relative}\" />"));
            group.Add("  </ItemGroup>");
            group.Add("");
            lines.InsertRange(end, group);
        }

        var bom = HasBom(fsprojPath);
        File.WriteAllText(fsprojPath, string.Join(newline, lines), new UTF8Encoding(bom));
        return relatives;
    }

    private static bool HasBom(string path)
    {
        Span<byte> head = stackalloc byte[3];
        using var stream = File.OpenRead(path);
        return stream.Read(head) == 3 && head[0] == 0xEF && head[1] == 0xBB && head[2] == 0xBF;
    }
}
