namespace sk0ya.Loomo.App.Services;

/// <summary>クエリモードを検索処理と一覧・状態表示へつなぐ。</summary>
internal sealed class CommandPaletteSearchPresenter(
    PaletteSearchCoordinator search,
    CommandPaletteViewController view,
    TextBlock status,
    Func<bool> isOpen,
    Func<PaletteTarget, Action> jump)
{
    public async Task RefilterAsync(
        string input,
        IReadOnlyList<PaletteCommand> commands,
        Action<PaletteMode> setHint,
        string? activeFilePath,
        Func<string, string> toDisplayPath,
        Func<IReadOnlyList<PaletteCommand>> terminalCommands,
        Func<string, string?>? folderFor = null)
    {
        var query = PaletteQuery.Parse(input);
        setHint(query.Mode);
        search.CancelSearch();
        view.SetNavigation(query.IsNavigation);
        switch (query.Mode)
        {
            case PaletteMode.All:
                await ShowSearchOutcomeAsync(
                    search.SearchAllAsync(query, commands, jump, message => status.Text = message), query);
                break;
            case PaletteMode.Command:
                status.Text = "";
                ShowItems(PaletteFilter.Filter(commands, query.Text), query.Text);
                break;
            case PaletteMode.Terminal:
                status.Text = "";
                ShowItems(PaletteFilter.Filter(terminalCommands(), query.Text), query.Text);
                break;
            case PaletteMode.Line:
                var result = PaletteLineNavigationPolicy.Resolve(
                    activeFilePath, query.LineNumber, toDisplayPath, jump);
                ShowItems(result.Items, "");
                status.Text = result.Status;
                break;
            case PaletteMode.File when folderFor is not null
                                       && PaletteFileScope.Resolve(query.Text, activeFilePath, folderFor) is { } scope:
                // ./・../ で始まれば、見ているファイルのフォルダーの下だけを探す（PaletteFileScope）。
                await ShowSearchOutcomeAsync(
                    search.SearchAsync(query, jump, message => status.Text = message,
                        scope, scope.Root is { } root ? toDisplayPath(root) : null), query);
                break;
            default:
                await ShowSearchOutcomeAsync(
                    search.SearchAsync(query, jump, message => status.Text = message), query);
                break;
        }
    }

    private async Task ShowSearchOutcomeAsync(Task<PaletteSearchOutcome?> pending, PaletteQuery query)
    {
        var outcome = await pending;
        if (outcome is null || !isOpen())
            return;
        ShowItems(outcome.Items, query.Text);
        status.Text = outcome.Status;
    }

    private void ShowItems(IReadOnlyList<PaletteCommand> items, string query)
    {
        var hasNoResults = items.Count == 0;
        if (hasNoResults)
            search.CancelPreview();

        view.ShowItems(items, query);
        if (hasNoResults)
            view.ShowPreviewMessage("", "候補がありません");
    }
}
