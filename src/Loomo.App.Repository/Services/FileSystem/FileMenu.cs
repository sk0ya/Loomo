using sk0ya.Loomo.App.ViewModels;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// エクスプローラーとファイル一覧の右クリックメニュー。項目の名前・出す条件・動きはここに 1 度だけ書き、
/// 並べ方だけを画面ごとに持つ（<see cref="TreeRows"/>・<see cref="TreeBackgroundRows"/>・<see cref="ListRows"/>）。
/// 「次で開く」＝部屋の外（Windows のアプリ）、「ペインへ送る」＝部屋の中の別ペイン（§24.3）。
/// </summary>
/// <param name="item">1 件に効く項目の対象。ツリーは右クリックしたノード、一覧は 1 件だけ選んでいるときのその行。</param>
/// <param name="selection">まとめて効く項目の対象。</param>
internal sealed class FileMenu(
    FileOperationsViewModel vm, FileCommands commands, IFileItem? item, IReadOnlyList<IFileItem> selection)
{
    private readonly IFileItem? _file = item is { IsDirectory: false } ? item : null;
    private readonly IFileItem? _folder = item is { IsDirectory: true } ? item : null;
    private readonly bool _any = selection.Any(entry => !entry.IsShellItem);

    /// <summary>部屋の画面が要る項目。ワークスペースを開いていない間は、理由を添えて選べなくする。</summary>
    private MenuRow InRoom(MenuRow row) => vm.HasRoom ? row : row with { Enabled = false, ToolTip = "ワークスペースを開くと使えます" };

    /// <summary>ツリーの項目。削除は「パスをコピー」の隣で誤って押さないよう、名前の変更と組にして区切る。</summary>
    public IEnumerable<MenuRow?> TreeRows(FolderTreeViewModel tree, FileNodeViewModel node) =>
    [
        OpenWith, MenuRow.Separator,
        MenuRow.Group("新規作成", [NewFile, NewFolder, MenuRow.Separator, .. QuickTemplates()]),
        Duplicate, SaveAsTemplate, Compress, MenuRow.Separator,
        Cut, Copy, Paste, CopyPath, MenuRow.Separator,
        Rename, Delete, MenuRow.Separator,
        Undo, Redo, MenuRow.Separator,
        MenuRow.Group("ペインへ送る", ToTerminal,
            new("ファイル一覧", () => tree.RequestRevealInFilesPane(node))
                { ToolTip = "タイトルバーのファイル一覧でこの場所を開きます（並べ替え・絞り込み・一括操作）" },
            ToViewer),
        Search, Diff, Git, MenuRow.Separator,
        _folder is null ? null : new("配下をすべて展開", () => tree.ExpandSubtree(node)),
        _folder is null ? null : new("配下をすべて折りたたむ", () => tree.CollapseSubtree(node)), MenuRow.Separator,
        MenuRow.Group("ピン留めとワークスペース", [.. Pins(item?.FullPath),
            node.IsWorkspaceFolderRoot ? MenuRow.Group("ピン留めフォルダーへ切替", tree.RootOptionsFor(node)
                .Select(option => new MenuRow(option.Label, () => tree.SwitchRootOption(node, option))
                    { Checked = ReferenceEquals(option, tree.SelectedRootOptionFor(node)) }).ToArray()) : null,
            node.IsWorkspaceFolderRoot ? new("ワークスペースから削除", () => tree.RemoveFromWorkspace(node)) : null]),
        MenuRow.Separator, ExplorerMenu,
    ];

    /// <summary>ツリーの空いた所。対象は表示中のルートで、押す目的はたいてい「ここに作る／貼る」なのでそれを先頭に置く。</summary>
    public IEnumerable<MenuRow?> TreeBackgroundRows(FolderTreeViewModel tree) =>
    [
        NewFile, NewFolder, MenuRow.Separator, Paste, MenuRow.Separator, Undo, Redo, MenuRow.Separator,
        new("すべて展開", () => tree.ExpandAllCommand.Execute(null)),
        new("すべて折りたたむ", () => tree.CollapseAllCommand.Execute(null)),
        new("更新", () => tree.RefreshCommand.Execute(null)), MenuRow.Separator,
        OpenFolderInExplorer(tree.CurrentRoot),
    ];

    /// <summary>ファイル一覧。何も選んでいなければ、表示中のフォルダーそのものが対象。</summary>
    public IEnumerable<MenuRow?> ListRows(FilesColumnViewModel column, FileEntryViewModel? entry) =>
    [
        entry is null ? null : new("開く", () => column.OpenEntry(entry)),
        selection.Count == 0 ? OpenFolderInExplorer(column.CurrentFolder) : null,
        OpenWith, MenuRow.Group("新規作成", NewFile, NewFolder), MenuRow.Separator,
        Cut, Copy, Paste, Duplicate, Rename, Delete, CopyPath, MenuRow.Separator,
        Undo, Redo, MenuRow.Separator,
        MenuRow.Group("ペインへ送る", ToTerminal, ToViewer), Search, Diff, Git, MenuRow.Separator,
        MenuRow.Group("ピン留めとワークスペース", [.. Pins(_folder?.FullPath ?? column.CurrentFolder)]),
        SaveAsTemplate, Compress, MenuRow.Separator, ExplorerMenu,
    ];

    // ===== 開く・送る =====

    private MenuRow? OpenWith => item is null ? null : MenuRow.Group("次で開く",
        new("エクスプローラー", () => FileExplorerLauncher.OpenInExplorer(item.FullPath))
            { ToolTip = "フォルダーは中を、ファイルは親フォルダーを開いて選択します" },
        // ファイルでは上と同じ動きになるので、フォルダーだけに出す。
        _folder is null ? null : new("エクスプローラー（親で選択）", () => FileExplorerLauncher.RevealInExplorer(item.FullPath))
            { ToolTip = "親フォルダーを開いてこのフォルダーを選択します" },
        Path.GetExtension(_file?.FullPath)?.ToLowerInvariant() is ".html" or ".htm"
            ? InRoom(new("ブラウザ", () => vm.RequestOpenInBrowser(item))) : null,
        _file is null ? null : new("既定のアプリ", () => commands.RunShell(ShellFileAction.Open, selection)),
        _file is null ? null : new("アプリを選ぶ…", () => commands.RunShell(ShellFileAction.OpenWith, selection))
            { ToolTip = "Windows の『アプリで開く』画面を表示します" });

    private static MenuRow? OpenFolderInExplorer(string? folder) => string.IsNullOrEmpty(folder) ? null
        : new("エクスプローラーで開く", () => FileExplorerLauncher.OpenInExplorer(folder))
            { ToolTip = "表示中のフォルダーを Explorer で開きます" };

    private MenuRow? ToTerminal => item is null ? null : InRoom(new("ターミナル", () => vm.RequestSetInTerminal(item))
        { ToolTip = "フォルダーは作業場所に設定し、ファイルはパスを入力します" });

    private MenuRow? ToViewer => item is null ? null : InRoom(new("Viewer", () => vm.RequestOpenInViewer(item))
    {
        ToolTip = "Viewer ペインで開きます（HTML は頁、PDF・画像などは EditorSupport と同じ表示、.exe は窓を重ねる、ほかは Claude Code が見せ方を作る）",
    });

    private MenuRow? Search => _folder is null || !vm.CanSearchIn(_folder) ? null
        : InRoom(new("このフォルダーで検索", () => vm.RequestSearchInFolder(_folder)));

    private MenuRow Diff
    {
        get
        {
            var files = selection.Where(entry => !entry.IsDirectory).ToList();
            return MenuRow.Group("Diffへ送る",
                _file is null ? null : InRoom(new("クリップボードと比較", () => vm.RequestCompare(_file, right: null))
                    { ToolTip = "このファイルの内容とクリップボードの内容を Diff ペインで見比べます" }),
                files.Count != 2 ? null : InRoom(new("選択した2つを比較", () => vm.RequestCompare(files[0], files[1]))
                    { ToolTip = "先に選んだ方を左（旧）、後を右（新）として比較します" }),
                selection is [{ IsDirectory: true, IsShellItem: false } left, { IsDirectory: true, IsShellItem: false } right]
                    ? InRoom(new("選択した2つのフォルダーを比較", () => vm.RequestCompare(left, right))
                        { ToolTip = "中身の違うファイルを Diff ペインの比較に並べます（先に選んだ方が左＝旧）" }) : null);
        }
    }

    private MenuRow? Git => item is null || item.IsShellItem || !vm.CanGit(item.FullPath) ? null : MenuRow.Group("Git",
        InRoom(new("履歴を表示", () => vm.RequestGitHistory(item))),
        _file is null ? null : InRoom(new("Git Blame", () => vm.RequestGitBlame(item))), MenuRow.Separator,
        !vm.CanAddToGitignore(item.FullPath) ? null : new(".gitignore に追加", () => commands.AddToGitignore(item)));

    // ===== 作る・変える =====

    private bool CanCreate => vm.GetTargetDirectory(item) is not null;

    private MenuRow? NewFile => !CanCreate ? null : new("新規ファイル…", () => commands.NewFile(item))
        { ToolTip = "テンプレート（空のファイル・C#・dotnet new・Visual Studio・Rider・自分の）を選んで作ります" };

    private MenuRow? NewFolder => !CanCreate ? null : new("新規フォルダー…", () => commands.NewFolder(item));

    /// <summary>作成先の言語に合うひな形（C# クラス…など）。押すと名前だけ聞く。.NET プロジェクトの外では何も無い。</summary>
    private IEnumerable<MenuRow> QuickTemplates()
        => vm.GetTargetDirectory(item) is not { } directory ? []
            : LoomoFileTemplates.QuickFor(vm.NewFileLocationFor(directory).Project?.Language).Select(template =>
                new MenuRow(NewFileDialogViewModel.QuickTitle(template) + "…", () => commands.NewFile(item, template.Id))
                    { ToolTip = template.Description });

    private MenuRow? Duplicate => !selection.Any(FileOperationsViewModel.CanDuplicate) ? null
        : new("複製", () => commands.Duplicate(selection))
            { Gesture = "Ctrl+D", ToolTip = "同じフォルダーに「 - コピー」を付けて複製します" };

    private MenuRow? SaveAsTemplate => !_any ? null
        : new("テンプレートとして保存…", () => commands.SaveAsTemplateAsync(selection))
            { ToolTip = "選んだファイル・フォルダーを写して、「新規ファイル…」の一覧から何度でも作れるようにします" };

    /// <summary>ZIP はフォルダーだけに出す（ファイルの ZIP は Explorer のメニューから）。</summary>
    private MenuRow? Compress => selection.Count == 0
        || !selection.All(entry => entry.IsDirectory && FileOperationsViewModel.CanDuplicate(entry)) ? null
        : new("ZIPに圧縮", () => commands.CompressAsync(selection))
            { ToolTip = "フォルダーを同じ場所の ZIP にまとめます（Ctrl+Z で取り消せます）" };

    private MenuRow? Cut => !_any ? null : new("切り取り", () => commands.Copy(selection, move: true)) { Gesture = "Ctrl+X" };
    private MenuRow? Copy => !_any ? null : new("コピー", () => commands.Copy(selection, move: false)) { Gesture = "Ctrl+C" };
    private MenuRow? Paste => !CanCreate ? null : new("貼り付け", () => commands.Paste(item)) { Gesture = "Ctrl+V" };

    /// <summary>貼る先で欲しい形が変わる：ターミナルにはフルパス、指示やコミット文には相対パス、検索欄には名前。1 行 1 件。</summary>
    private MenuRow? CopyPath => selection.Count == 0 ? null : MenuRow.Group("パスをコピー",
        new("フルパス", () => FileClipboard.CopyLines(selection.Select(entry => entry.FullPath))),
        new("相対パス", () => FileClipboard.CopyLines(selection.Select(vm.RelativePathFor)))
            { ToolTip = "所属するワークスペースフォルダーからの相対パス" },
        new("名前", () => FileClipboard.CopyLines(selection.Select(entry => entry.Name))));

    private MenuRow? Rename => item is null or { IsShellItem: true } ? null
        : new("名前の変更", () => commands.Rename(item)) { Gesture = "F2" };

    private MenuRow? Delete => !_any ? null : new("削除", () => commands.Delete(selection)) { Gesture = "Delete" };

    private MenuRow? Undo => vm.History.UndoDescription is not { } what ? null
        : new($"元に戻す（{what}）", () => commands.RunHistoryAsync(undo: true)) { Gesture = "Ctrl+Z" };

    private MenuRow? Redo => vm.History.RedoDescription is not { } what ? null
        : new($"やり直す（{what}）", () => commands.RunHistoryAsync(undo: false)) { Gesture = "Ctrl+Y" };

    // ===== ピン留め・Windows =====

    private IEnumerable<MenuRow?> Pins(string? folder)
    {
        if (!string.IsNullOrEmpty(folder) && vm.Pins.CanPin(folder))
            yield return new("ルートにピン留め", () => vm.Pins.Pin(folder));
        if (!string.IsNullOrEmpty(folder) && vm.Pins.IsPinned(folder))
            yield return new("ピン留めを解除", () => vm.Pins.Unpin(folder));
        if (!FileOperationsViewModel.QuickAccessTargets(selection).Any() || !vm.QuickAccess.IsAvailable)
            yield break;
        // Explorer への照会は数秒かかることがあるので、まだ手元に無ければメニューを先に出して後から足す。
        if (!vm.QuickAccess.IsSnapshotReady)
            yield return MenuRow.Later(async () =>
            {
                try { return await vm.QuickAccess.RefreshAsync() ? QuickAccess() : []; }
                catch (Exception) { return []; } // 聞けない環境では項目を出さない
            });
        else
            foreach (var row in QuickAccess())
                yield return row;
    }

    private MenuRow?[] QuickAccess() =>
    [
        !vm.CanPinToQuickAccess(selection) ? null
            : new("クイックアクセスにピン留め", () => commands.SetQuickAccessPinnedAsync(selection, pin: true))
                { ToolTip = "Windows Explorer のクイックアクセス（ホーム）へ追加します" },
        !vm.CanUnpinFromQuickAccess(selection) ? null
            : new("クイックアクセスから解除", () => commands.SetQuickAccessPinnedAsync(selection, pin: false))
                { ToolTip = "Windows Explorer のクイックアクセス（ホーム）から解除します" },
    ];

    /// <summary>共有・送る・プロパティ・Shell 拡張は Explorer のメニューに任せる。右クリックした項目を先頭に渡す
    /// （親が揃わず絞られたとき、残るのはこれ）。</summary>
    private MenuRow? ExplorerMenu => selection.Count == 0 ? null : new("Explorer のメニュー…",
        () => commands.ShowExplorerMenu(selection.OrderBy(entry => entry == item ? 0 : 1).ToList()));
}
