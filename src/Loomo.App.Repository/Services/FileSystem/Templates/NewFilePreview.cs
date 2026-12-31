namespace sk0ya.Loomo.App.Services;

/// <summary>新規ファイルの窓に出す、作られるパス（複数なら 1 行 1 件）と中身の先頭。作れないときは <paramref name="Error"/>。</summary>
public sealed record NewFilePreview(string Paths = "", string Content = "", string Error = "")
{
    private const int ShownFiles = 10;
    private const int ShownLines = 40;

    /// <param name="template">欄を埋めたあとのテンプレート。</param>
    public static NewFilePreview For(NewFileTemplate template, string typed, NewFileLocation location, string displayDirectory)
    {
        if (template.IsDotnetNew)
        {
            var name = NewFileTemplatePlanner.ValuesFor(template, typed, location).Name;
            return new($"dotnet new {template.DotnetShortName}" + (template.NeedsName && name.Length > 0 ? $" -n {name}" : "")
                + $" -o {displayDirectory}", "中身とファイル名は dotnet new が決めます。");
        }
        string Display(PlannedFile file) => DisplayPath(file.FullPath, location.Directory, displayDirectory);
        if (template.NeedsName && typed.Length == 0)
        {
            // 名前が無いうちは、形が分かるよう仮の名前で見せる。
            var sample = NewFileTemplatePlanner.Plan(template, "Name", location, out _);
            return new(string.Join(Environment.NewLine, sample.Select(file => "例: " + Display(file))), Head(sample.FirstOrDefault()?.Content));
        }
        var planned = NewFileTemplatePlanner.Plan(template, typed, location, out var error);
        if (error is not null)
            return new(Error: error);
        var existing = NewFileTemplatePlanner.Existing(planned);
        return new(
            string.Join(Environment.NewLine, planned.Take(ShownFiles).Select(Display))
                + (planned.Count > ShownFiles ? $"{Environment.NewLine}…ほか {planned.Count - ShownFiles} 個" : ""),
            // 1 つならその中身、いくつかあるならファイル名を頭に付けて並べる。
            planned.Count <= 1 ? Head(planned.FirstOrDefault()?.Content)
                : string.Join(Environment.NewLine + Environment.NewLine, planned.Take(ShownFiles)
                    .Select(file => $"── {Path.GetFileName(file.FullPath)} ──{Environment.NewLine}{Head(file.Content)}")),
            existing.Count == 0 ? "" : $"{string.Join("、", existing.Select(Path.GetFileName))} はもうあります。別の名前にしてください。");
    }

    /// <summary>作成先の見え方（ワークスペースからの表示は / 区切り）に区切りを揃える。</summary>
    private static string DisplayPath(string fullPath, string directory, string displayDirectory)
    {
        const char Back = '\\';
        var separator = displayDirectory.Contains('/') && !displayDirectory.Contains(Back) ? '/' : Back;
        return displayDirectory.TrimEnd('/', Back) + separator
            + Path.GetRelativePath(directory, fullPath).Replace(Back, separator).Replace('/', separator);
    }

    private static string Head(string? content)
    {
        if (string.IsNullOrEmpty(content))
            return "（空のファイル）";
        var lines = content.Replace("\r", "").Split('\n');
        return string.Join(Environment.NewLine, lines.Take(ShownLines)) + (lines.Length > ShownLines ? Environment.NewLine + "…" : "");
    }
}
