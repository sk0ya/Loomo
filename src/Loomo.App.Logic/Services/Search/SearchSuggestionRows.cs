namespace sk0ya.Loomo.App.Services;

/// <summary>検索欄の下の 1 行。見出しか、候補か、「すべての結果を見る」。</summary>
public sealed record SearchSuggestionRow(string Text, string Where = "", SearchSuggestion? Item = null, bool ShowsAll = false)
{
    public bool CanChoose => Item is not null || ShowsAll;
}

public static class SearchSuggestionRows
{
    public static IReadOnlyList<SearchSuggestionRow> Build(IReadOnlyList<SearchSuggestion> found)
    {
        if (found.Count == 0)
            return [new("一致なし")];
        List<SearchSuggestionRow> rows = [];
        void Add(string heading, IEnumerable<SearchSuggestion> items)
        {
            var first = true;
            foreach (var item in items)
            {
                if (first)
                    rows.Add(new(heading));
                first = false;
                rows.Add(new(item.Text, item.Where, item));
            }
        }
        Add("ファイル", found.Where(f => f.IsFile));
        Add("ファイルの中身", found.Where(f => !f.IsFile));
        rows.Add(new("すべての結果を見る", "Enter", ShowsAll: true));
        return rows;
    }

    /// <summary>↑↓ の行き先。見出しは飛ばし、先頭より上は「何も選んでいない」（-1）。</summary>
    public static int Move(IReadOnlyList<SearchSuggestionRow> rows, int index, int delta)
    {
        for (var i = index + delta; i >= 0 && i < rows.Count; i += delta)
            if (rows[i].CanChoose)
                return i;
        return delta < 0 ? -1 : index;
    }
}
