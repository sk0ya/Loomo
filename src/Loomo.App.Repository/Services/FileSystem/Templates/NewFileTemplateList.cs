namespace sk0ya.Loomo.App.Services;

/// <summary>新規ファイルの窓のテンプレートの一覧：並べ方・絞り込み・「編集」で開けるファイル。</summary>
public static class NewFileTemplateList
{
    /// <summary>並びは「その場所の言語に合うもの → ファイル → 自分の → dotnet new → Rider → VS」。</summary>
    public static IReadOnlyList<NewFileTemplate> Order(IEnumerable<NewFileTemplate> templates, string? language)
    {
        int Rank(NewFileTemplate template)
        {
            var languageMatch = language is not null && template.Language == language;
            return (template.Source, languageMatch) switch
            {
                (NewFileTemplateSource.Builtin, true) => 0,
                (NewFileTemplateSource.Builtin, false) when template.Language is null => 1,
                (NewFileTemplateSource.User, _) => 2,
                (NewFileTemplateSource.DotnetNew, _) => 3,
                (NewFileTemplateSource.Rider, _) => 4,
                (NewFileTemplateSource.VisualStudio, true) => 5,
                (NewFileTemplateSource.Builtin, false) => 6, // ほかの言語の同梱分
                _ => 7,
            };
        }

        return templates
            .Select((template, index) => (template, index))
            .OrderBy(pair => Rank(pair.template))
            .ThenBy(pair => pair.template.Group, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(pair => pair.index)
            .Select(pair => pair.template)
            .ToList();
    }

    public static bool Matches(NewFileTemplate template, string filter)
    {
        var words = filter.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return words.All(word =>
            template.Title.Contains(word, StringComparison.CurrentCultureIgnoreCase)
            || template.Group.Contains(word, StringComparison.CurrentCultureIgnoreCase)
            || (template.DotnetShortName?.Contains(word, StringComparison.OrdinalIgnoreCase) ?? false)
            || (template.Description?.Contains(word, StringComparison.CurrentCultureIgnoreCase) ?? false));
    }

    /// <summary>「編集」で開けるファイル（フォルダーのテンプレートなら中のファイル全部）。自分のテンプレートでなければ空。</summary>
    public static IReadOnlyList<string> EditableFiles(NewFileTemplate template)
    {
        if (template.UserPath is not { } path)
            return [];
        try
        {
            return Directory.Exists(path)
                ? Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories)
                    .OrderBy(file => file, StringComparer.CurrentCultureIgnoreCase).ToList()
                : File.Exists(path) ? [path] : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
