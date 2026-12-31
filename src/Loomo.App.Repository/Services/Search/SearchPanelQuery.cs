using System.Text.RegularExpressions;
using System.Windows.Input;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Core.Abstractions;
using sk0ya.Loomo.Core.Files;

namespace sk0ya.Loomo.App.Services;

public sealed record SearchPanelResult(IReadOnlyList<object> Roots, string StatusMessage);

/// <summary>検索欄へ表示する一致範囲（文字列内オフセット）。描画方式から独立した検索ポリシー。</summary>
public readonly record struct SearchTextMatch(int Start, int Length);

/// <summary>検索結果ツリーの展開と、次に置換する一致の選択規則。</summary>
internal static class SearchResultTreePolicy
{
    public static bool CanToggleExpansion(object? node) => node switch
    {
        SearchFolderNode => true,
        SearchFileGroup { Count: > 0 } => true,
        _ => false,
    };

    public static void SetExpanded(object node, bool expanded)
    {
        switch (node)
        {
            case SearchFolderNode folder:
                folder.IsExpanded = expanded;
                foreach (var child in folder.Children)
                    SetExpanded(child, expanded);
                break;
            case SearchFileGroup group:
                group.IsExpanded = expanded;
                break;
        }
    }

    public static bool PreviewSelection(object? selected,
        Action<SearchMatchItem> previewMatch, Action<SearchFileGroup> previewFile)
        => DispatchSelection(selected, previewMatch, previewFile);

    public static bool ActivateSelection(object? selected,
        Action<SearchMatchItem> activateMatch, Action<SearchFileGroup> activateFile)
        => DispatchSelection(selected, activateMatch, activateFile);

    private static bool DispatchSelection(object? selected,
        Action<SearchMatchItem> onMatch, Action<SearchFileGroup> onFile)
    {
        switch (selected)
        {
            case SearchMatchItem match:
                onMatch(match);
                return true;
            case SearchFileGroup { Count: 0 } group:
                onFile(group);
                return true;
            default:
                return false;
        }
    }

    public static (SearchMatchItem? Target, SearchMatchItem? Next) NextUnreplaced(
        IEnumerable<SearchFileGroup> groups, SearchMatchItem? current)
    {
        var pending = groups.SelectMany(group => group.Matches).Where(match => !match.IsReplaced).ToList();
        if (pending.Count == 0)
            return (null, null);

        var index = current is not null ? pending.IndexOf(current) : -1;
        var targetIndex = index >= 0 ? index : 0;
        var nextIndex = targetIndex + 1;
        return (pending[targetIndex], nextIndex < pending.Count ? pending[nextIndex] : null);
    }
}

/// <summary>リテラル／正規表現検索で、文字列のどこを強調するかを求める。</summary>
public static class SearchTextMatcher
{
    public static IReadOnlyList<SearchTextMatch> FindMatches(
        string text, string query, bool useRegex, bool caseSensitive)
    {
        if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(query))
            return Array.Empty<SearchTextMatch>();

        if (!useRegex)
        {
            var comparison = caseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            var matches = new List<SearchTextMatch>();
            var index = 0;
            while (index < text.Length)
            {
                var hit = text.IndexOf(query, index, comparison);
                if (hit < 0) break;
                matches.Add(new SearchTextMatch(hit, query.Length));
                index = hit + query.Length;
            }
            return matches;
        }

        Regex regex;
        try
        {
            var options = caseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase;
            regex = new Regex(query, options, TimeSpan.FromMilliseconds(100));
        }
        catch (ArgumentException) { return Array.Empty<SearchTextMatch>(); }

        var results = new List<SearchTextMatch>();
        try
        {
            foreach (Match match in regex.Matches(text))
                if (match.Length > 0)
                    results.Add(new SearchTextMatch(match.Index, match.Length));
        }
        catch (RegexMatchTimeoutException)
        {
            // 取得できた範囲だけを返す。描画側は残りを通常文字として表示する。
        }
        return results;
    }
}

/// <summary>検索ルート入力に対するワークスペースフォルダー候補を作る。</summary>
public static class WorkspaceFolderSuggestions
{
    public const int MaxResults = 20;

    internal static bool ShouldShow(IReadOnlyList<string> matches, string? input)
    {
        if (matches.Count == 0)
            return false;
        var text = (input ?? "").Replace('\\', '/').TrimEnd('/');
        return matches.Count != 1
            || !string.Equals(matches[0], text, StringComparison.OrdinalIgnoreCase);
    }

    internal static int MoveSelectionIndex(int count, int currentIndex, int delta)
        => count <= 0 ? -1 : Math.Clamp(currentIndex + delta, 0, count - 1);

    internal static RootSuggestionKeyAction ResolveKeyAction(
        Key key, ModifierKeys modifiers, bool popupOpen, bool hasSelectedItem)
    {
        if (popupOpen)
        {
            if (key == Key.Down) return RootSuggestionKeyAction.MoveNext;
            if (key == Key.Up) return RootSuggestionKeyAction.MovePrevious;
            if (key == Key.Escape) return RootSuggestionKeyAction.Dismiss;
            if ((key is Key.Enter or Key.Tab) && hasSelectedItem)
                return RootSuggestionKeyAction.Accept;
        }

        if (key == Key.Space && modifiers == ModifierKeys.Control)
            return RootSuggestionKeyAction.Show;
        return key == Key.Enter ? RootSuggestionKeyAction.Commit : RootSuggestionKeyAction.None;
    }

    public static List<string> Compute(IReadOnlyList<string>? folders, string? input)
    {
        var empty = new List<string>();
        if (folders is null || folders.Count == 0)
            return empty;

        var text = (input ?? "").Replace('\\', '/');
        var lastSep = text.LastIndexOf('/');
        var dirPart = lastSep >= 0 ? text[..lastSep] : "";
        var prefix = lastSep >= 0 ? text[(lastSep + 1)..] : text;

        if (folders.Count == 1)
            return SuggestSubfolders(folders[0], dirPart, prefix);

        if (string.IsNullOrEmpty(dirPart))
            return folders.Select(WorkspacePaths.FolderName)
                .Where(name => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .Take(MaxResults)
                .ToList();

        var (folder, rootName, restDir) = SplitRoot(folders, dirPart);
        return folder is null
            ? empty
            : SuggestSubfolders(folder, restDir, prefix).Select(path => rootName + "/" + path).ToList();
    }

    private static (string? Folder, string RootName, string SubPath) SplitRoot(IReadOnlyList<string> folders, string path)
    {
        var parts = path.Split('/', 2);
        return (folders.FirstOrDefault(folder =>
            string.Equals(WorkspacePaths.FolderName(folder), parts[0], StringComparison.OrdinalIgnoreCase)),
            parts[0], parts.ElementAtOrDefault(1) ?? "");
    }

    /// <summary>検索フォルダー欄の入力を、サービスへ渡す検索開始フォルダーにする。空＝全ルート（null）。単一ルートは
    /// そのまま渡す（サービス側でワークスペースルート相対として解決）。マルチルートは先頭の区切りをワークスペース
    /// フォルダーの名前として解決し、絶対パスにする（同名サブフォルダーの取り違えを防ぐ）。名前解決できなければそのまま渡す
    /// （サービス側の「各フォルダーへ順に試す」に任せる）。</summary>
    public static string? Resolve(IReadOnlyList<string> folders, string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
            return null;
        var raw = input.Trim();
        if (folders.Count <= 1 || SplitRoot(folders, raw.Replace('\\', '/')) is not ({ } folder, _, var rest))
            return raw;
        try { return rest.Length == 0 ? folder : Path.GetFullPath(rest, folder); }
        catch { return folder; }
    }

    private static List<string> SuggestSubfolders(string root, string dirPart, string prefix)
    {
        var empty = new List<string>();
        string baseDir;
        try { baseDir = string.IsNullOrEmpty(dirPart) ? root : Path.GetFullPath(dirPart, root); }
        catch { return empty; }
        if (!Directory.Exists(baseDir))
            return empty;

        try
        {
            return Directory.EnumerateDirectories(baseDir)
                .Select(Path.GetFileName)
                .Where(name => !string.IsNullOrEmpty(name)
                    && !name!.StartsWith('.')
                    && name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .Take(MaxResults)
                .Select(name => string.IsNullOrEmpty(dirPart) ? name! : dirPart + "/" + name)
                .ToList();
        }
        catch { return empty; }
    }
}

internal enum RootSuggestionKeyAction
{
    None,
    MoveNext,
    MovePrevious,
    Dismiss,
    Accept,
    Show,
    Commit,
}

/// <summary>ワークスペース検索を実行し、表示可能な結果へ変換する Query。</summary>
public sealed class SearchPanelQuery
{
    private readonly IWorkspaceSearchService _search;
    private readonly SearchResultTreeMapper _mapper;

    public SearchPanelQuery(IWorkspaceSearchService search, SearchResultTreeMapper mapper)
    {
        _search = search;
        _mapper = mapper;
    }

    public async Task<SearchPanelResult> GrepAsync(string query, bool caseSensitive, bool useRegex,
        string? includeGlob, string? excludeGlob, string? searchRoot, CancellationToken cancellationToken)
    {
        var options = new GrepOptions(caseSensitive, useRegex, includeGlob, excludeGlob, 1000);
        var hits = await _search.GrepAsync(query, options, cancellationToken, searchRoot);
        var groups = await Task.Run(() => hits
            .GroupBy(hit => hit.RelativePath, StringComparer.OrdinalIgnoreCase)
            .Select(group => new SearchFileGroup(group.First().FullPath, group.Key,
                group.Select(hit => new SearchMatchItem(hit))))
            .ToList(), cancellationToken);
        var roots = await Task.Run(() => _mapper.Map(groups), cancellationToken);
        var matchCount = groups.Sum(group => group.Count);
        var status = matchCount == 0 ? "一致なし" : $"{matchCount} 件 / {groups.Count} ファイル";
        return new SearchPanelResult(roots, status);
    }

    /// <summary>箱の検索欄の候補（打っている途中の語）。</summary>
    public Task<IReadOnlyList<SearchSuggestion>> SuggestAsync(string text, SearchPlace? place, CancellationToken cancellationToken)
        => Task.Run(() => SearchSuggestions.FindAsync(_search, text, place, cancellationToken), cancellationToken);

    /// <summary>ワークスペースをいくつも探すときの、1 つあたりの上限（1 つだけなら <see cref="GrepAsync"/> と同じ 1000）。</summary>
    public const int MaxPerWorkspace = 300;

    /// <summary>ワークスペースごとに探し、その名前の見出しの下へまとめる。並びは渡された順。一致の無いワークスペースは出さない。</summary>
    public async Task<SearchPanelResult> GrepPlaceAsync(string query, bool caseSensitive, bool useRegex,
        string? includeGlob, string? excludeGlob, SearchPlace place, CancellationToken cancellationToken)
    {
        var max = place.Targets.Count > 1 ? MaxPerWorkspace : 1000;
        var options = new GrepOptions(caseSensitive, useRegex, includeGlob, excludeGlob, max);

        // 同じフォルダーを持つワークスペースが 2 つあっても、同じ一致を 2 度並べない（先のほうに出す）。
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var targets = place.Targets
            .Select(target => (Target: target,
                Folders: target.Folders.Where(folder => seen.Add(folder.Replace('/', '\\').TrimEnd('\\'))).ToList()))
            .Where(item => item.Folders.Count > 0)
            .ToList();

        // rg は 1 つでも CPU をいくつも使う。ワークスペースが多くても、同時に探すのは 2 つまで。
        using var gate = new SemaphoreSlim(2);
        var found = await Task.WhenAll(targets.Select(async item =>
        {
            await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                return await _search.GrepFoldersAsync(query, options, item.Folders, cancellationToken).ConfigureAwait(false);
            }
            finally { gate.Release(); }
        }));

        return await Task.Run(() =>
        {
            var roots = new List<object>();
            var (matches, files, full) = (0, 0, false);
            for (var i = 0; i < targets.Count; i++)
            {
                if (found[i].Count == 0)
                    continue;
                var groups = found[i]
                    .GroupBy(hit => hit.RelativePath, StringComparer.OrdinalIgnoreCase)
                    .Select(group => new SearchFileGroup(group.First().FullPath, group.Key,
                        group.Select(hit => new SearchMatchItem(hit))))
                    .ToList();
                var node = new SearchFolderNode(targets[i].Target.Label, targets[i].Target.RootPath);
                foreach (var child in _mapper.Map(groups))
                    node.Children.Add(child);
                roots.Add(node);
                matches += found[i].Count;
                files += groups.Count;
                full |= found[i].Count >= max;
            }
            var status = matches == 0 ? "一致なし"
                : $"{matches} 件 / {files} ファイル"
                    + (place.Targets.Count > 1 ? $" / {roots.Count} ワークスペース" : "")
                    + (full && place.Targets.Count > 1 ? $"（1 つにつき {max} 件まで）" : "");
            return new SearchPanelResult(roots, status);
        }, cancellationToken);
    }

    public async Task<SearchPanelResult> FindFilesAsync(string query, string? searchRoot,
        CancellationToken cancellationToken)
    {
        var hits = await _search.FindFilesAsync(query, 500, cancellationToken, searchRoot);
        var groups = await Task.Run(() => hits
            .Select(hit => new SearchFileGroup(hit.FullPath, hit.RelativePath, Array.Empty<SearchMatchItem>()))
            .ToList(), cancellationToken);
        var roots = await Task.Run(() => _mapper.Map(groups), cancellationToken);
        var status = groups.Count == 0 ? "一致なし" : $"{groups.Count} ファイル";
        return new SearchPanelResult(roots, status);
    }

    public async Task<SearchPanelResult> AdvancedAsync(AdvancedSearchCriteria criteria, bool caseSensitive, bool useRegex,
        string? searchRoot, CancellationToken cancellationToken)
    {
        var (options, error) = criteria.ToOptions(caseSensitive, useRegex);
        if (options is null)
            return new SearchPanelResult([], error);
        var hits = await _search.SearchFilesAsync(options, cancellationToken, searchRoot);
        var groups = await Task.Run(() => hits.Select(hit => new SearchFileGroup(hit)).ToList(), cancellationToken);
        var roots = await Task.Run(() => _mapper.Map(groups), cancellationToken);
        var matchCount = groups.Sum(group => group.Count);
        var status = groups.Count == 0
            ? "一致なし"
            : options.ContentQuery is { Length: > 0 }
                ? $"{groups.Count} ファイル / {matchCount} 件"
                : $"{groups.Count} ファイル";
        return new SearchPanelResult(roots, status);
    }

    private const string NoLanguageServer = "言語サーバーが未接続です（対象コードのファイルを開いてください）";

    /// <summary>この部屋のターミナルのタブ全部のテキストを検索し、タブごとのグループに一致を並べる（§24.67）。
    /// まだ表示していないタブは <paramref name="host"/>（常駐ホスト）の画面を探してもらい、表示済みのタブの後ろに並べる。</summary>
    public async Task<SearchPanelResult> TerminalAsync(string query,
        Func<string, bool, IReadOnlyList<TerminalSearchHit>>? shown, Func<string, Task<IReadOnlyList<TerminalSearchHit>>>? host)
    {
        if (shown is null)
            return new SearchPanelResult([], "ターミナルがありません");
        // 大小区別はターミナル検索では区別しない（コマンドパレットの $ 検索と揃える）。
        var hits = shown(query, false).ToList();
        if (host is not null)
            hits.AddRange(await host(query));
        if (hits.Count == 0)
            return new SearchPanelResult([], "一致なし");

        const int max = 1000;
        // ターミナルはフォルダー階層を持たないので、タブごとのグループをルート直下に並べる。
        var groups = TerminalGroups(hits.Take(max));
        var tabs = groups.Count > 1 ? $"（{groups.Count} タブ）" : "";
        return new SearchPanelResult(_mapper.Map(groups), (hits.Count > max ? $"{max}+ 件" : $"{hits.Count} 件") + tabs);
    }

    /// <summary>ターミナル検索の一致をタブごとのグループにする。並びは供給口が返した順（前面のタブが先）を保つ——
    /// 木の組み立ては名前で並べ替えるので、見出しの頭に順番を振って押さえる。見出しの「/」はフォルダーの区切りに
    /// 読まれるので全角にする。</summary>
    internal static IReadOnlyList<SearchFileGroup> TerminalGroups(IEnumerable<TerminalSearchHit> hits)
    {
        var byTab = hits.GroupBy(h => h.TabId).ToList();
        return byTab.Select((g, i) =>
        {
            var title = (g.First().TabTitle is { Length: > 0 } t ? $"ターミナル「{t}」" : "ターミナル").Replace('/', '／');
            var label = byTab.Count > 1 ? $"{i + 1}. {title}" : title;
            return new SearchFileGroup("", label, g.Select(SearchMatchItem.ForTerminal));
        }).ToList();
    }

    /// <summary>接続中の言語サーバーへワークスペースシンボル検索を投げ、ファイル別にまとめる。ローカルパスへ
    /// 解決できないシンボルは除く。</summary>
    public async Task<SearchPanelResult> SymbolsAsync(string query, bool isClass,
        Func<string, bool, CancellationToken, Task<SymbolSearchResult>>? provider, IWorkspaceService workspace,
        CancellationToken cancellationToken)
    {
        if (provider is null || await provider(query, isClass, cancellationToken) is not { HasConnection: true, Symbols: var symbols })
            return new SearchPanelResult([], NoLanguageServer);
        if (symbols.Count == 0)
            return new SearchPanelResult([], $"一致なし（{(isClass ? "クラス" : "シンボル")}）");

        const int max = 500;
        var groups = symbols.Take(max)
            .Select(symbol => (Symbol: symbol, Path: LspLocalPath.TryFromUri(symbol.Location?.Uri)))
            .Where(hit => hit.Path is not null)
            .GroupBy(hit => hit.Path!, hit => hit.Symbol, StringComparer.OrdinalIgnoreCase)
            .Select(group =>
            {
                var relative = workspace.ToDisplayPath(group.Key);
                return new SearchFileGroup(group.Key, relative, group.Select(symbol => SearchMatchItem.ForSymbol(
                    group.Key, relative,
                    (symbol.Location?.Range?.Start?.Line ?? 0) + 1, (symbol.Location?.Range?.Start?.Character ?? 0) + 1,
                    string.IsNullOrEmpty(symbol.ContainerName) ? symbol.Name : $"{symbol.Name}  ·  {symbol.ContainerName}")));
            }).ToList();
        return new SearchPanelResult(_mapper.Map(groups), symbols.Count > max ? $"{max}+ 件" : $"{symbols.Count} 件");
    }

    /// <summary>1ファイル内の <paramref name="query"/> の全一致を <paramref name="replacement"/> へ置換して
    /// 書き戻す。ディスク上の現在の内容を読み直してから置換する（検索実行時点の LineText はキャッシュなので、
    /// その後の編集を踏まえて安全に反映するため）。一致が0件ならファイルには触れない。実際に置換した件数を返す。
    /// 不正な正規表現（<paramref name="useRegex"/> 時）は何もせず0を返す。
    /// 読み書きは<b>元の文字コード・BOM のまま</b>（<see cref="TextFileEncoding"/>）。判定できないファイルや、
    /// 置換後の文字がその文字コードで表せない（Shift_JIS に無い文字）ときは書かずに0。</summary>
    public int ReplaceInFile(string fullPath, string query, string replacement, bool caseSensitive, bool useRegex)
    {
        if (TextFileEncoding.ReadFile(fullPath) is not { } decoded) return 0;
        var text = decoded.Text;

        var options = caseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase;
        var pattern = useRegex ? query : Regex.Escape(query);
        Regex regex;
        try { regex = new Regex(pattern, options); }
        catch { return 0; }

        var count = regex.Matches(text).Count;
        if (count == 0) return 0;

        // 正規表現モードは置換文字列の $1 等の後方参照を活かす。リテラルモードは MatchEvaluator を使い、
        // 置換文字列に $ が含まれていても特殊解釈させない（そのまま挿入する）。
        var result = useRegex ? regex.Replace(text, replacement) : regex.Replace(text, _ => replacement);
        return TextFileEncoding.TryWriteFile(fullPath, decoded, result) ? count : 0;
    }

    /// <summary>1件（<paramref name="line"/>・<paramref name="column"/>で指定した一致、ともに1始まり）だけを
    /// 置換して書き戻す。ディスク上の現在の内容を読み直してから、その行の中でその列にある一致を探して
    /// 置換する（検索実行後に内容がずれて見つからなければ何もせず false を返す＝安全側）。
    /// 不正な正規表現（<paramref name="useRegex"/> 時）も false。文字コードの扱いは <see cref="ReplaceInFile"/> と同じ。</summary>
    public bool ReplaceOneInFile(string fullPath, string query, string replacement, bool caseSensitive, bool useRegex,
        int line, int column)
    {
        if (TextFileEncoding.ReadFile(fullPath) is not { } decoded) return false;
        var text = decoded.Text;

        var options = caseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase;
        var pattern = useRegex ? query : Regex.Escape(query);
        Regex regex;
        try { regex = new Regex(pattern, options); }
        catch { return false; }

        var lineInfo = FindLine(text, line);
        if (lineInfo is not { } found) return false;

        // 一致行の検索は grep 実行時と同じく行単位（ContentSearchHit.Column も行内オフセットのため）。
        var match = regex.Matches(found.Text).FirstOrDefault(m => m.Index + 1 == column);
        if (match is null) return false;

        var absoluteIndex = found.Start + match.Index;
        var replacementText = useRegex ? match.Result(replacement) : replacement;
        var result = text.Remove(absoluteIndex, match.Length).Insert(absoluteIndex, replacementText);
        return TextFileEncoding.TryWriteFile(fullPath, decoded, result);
    }

    /// <summary>1始まりの行番号から、その行の開始オフセット（行末の改行文字は含まない範囲のテキスト）を返す。
    /// 行が存在しなければ null。</summary>
    private static (int Start, string Text)? FindLine(string text, int lineNumber)
    {
        var start = 0;
        var current = 1;
        while (true)
        {
            var newlineIndex = text.IndexOf('\n', start);
            var end = newlineIndex < 0 ? text.Length : newlineIndex;
            var trimmedEnd = end > start && text[end - 1] == '\r' ? end - 1 : end;
            if (current == lineNumber)
                return (start, text[start..trimmedEnd]);
            if (newlineIndex < 0)
                return null;
            start = newlineIndex + 1;
            current++;
        }
    }
}
