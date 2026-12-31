using System.Windows.Input;
using System.Windows.Threading;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.App.Views;

namespace sk0ya.Loomo.App.Services;

/// <summary>ファイル操作が使う窓（この層からは見えないので Room が渡す）。</summary>
internal sealed record FileDialogs(
    Func<Window?, NewFileDialogRequest, NewFileCreation?> NewFile,
    Func<Window?, IReadOnlyList<string>, Task> SaveTemplate,
    Func<Window?, FileConflictContext, FileConflictDecision> Conflict);

/// <summary>
/// エクスプローラーとファイル一覧の、人の操作としてのファイル操作：名前や確認を人に聞き、<see cref="FileOperationsViewModel"/>
/// を呼び、失敗をトーストで知らせる。メニュー（<see cref="FileMenu"/>）・キー・ドロップのどれもここを通る。
/// </summary>
/// <param name="reveal">作った・移した項目を画面で示す。</param>
/// <param name="clearSelection">対象が消える前に、複数選択の印を外す。</param>
internal sealed class FileCommands(
    FrameworkElement view, FileDialogs dialogs, Action<string> reveal, Action? clearSelection = null)
{
    private CancellationTokenSource? _compression;

    private FileOperationsViewModel? Vm => view.DataContext as FileOperationsViewModel;
    private Window? Owner => Window.GetWindow(view);

    // ===== 作る =====

    /// <summary>テンプレートを選んで（<paramref name="templateId"/> があれば名前だけ聞いて）作り、主なファイルを開く。</summary>
    public void NewFile(IFileItem? at, string? templateId = null)
    {
        if (Vm is not { } vm || vm.GetTargetDirectory(at) is not { } directory)
            return;
        var location = vm.NewFileLocationFor(directory);
        var creation = dialogs.NewFile(Owner, new NewFileDialogRequest(location, vm.DisplayPathFor(directory),
            (template, name, cancellationToken) => vm.CreateFromTemplateAsync(template, name, location, cancellationToken),
            templateId) { OpenFile = vm.OpenFile });
        if (creation is null)
            return;
        if (creation.Note is { } note)
            ToastService.Info(note);
        if ((creation.Created.FirstOrDefault(File.Exists) ?? creation.Created.FirstOrDefault()) is not { } main)
            return;
        Reveal(main);
        if (File.Exists(main))
            view.Dispatcher.BeginInvoke(DispatcherPriority.Background, () => vm.OpenFile(main));
    }

    public void NewFolder(IFileItem? at)
    {
        if (Vm is { } vm && vm.GetTargetDirectory(at) is { } directory
            && Dialogs.Prompt(Owner, "新規フォルダー", "新規フォルダー名を入力:") is { } name)
            Try(() => Reveal(vm.CreateEntry(directory, name, isDirectory: true)));
    }

    public Task SaveAsTemplateAsync(IReadOnlyList<IFileItem> items)
        => dialogs.SaveTemplate(Owner, Real(items).Select(item => item.FullPath).ToList());

    // ===== 変える・消す =====

    public void Rename(IFileItem? item)
    {
        if (Vm is { } vm && item is not null && Dialogs.Prompt(Owner, "名前の変更", "新しい名前を入力:", item.Name,
                selectNameOnly: !item.IsDirectory) is { } name)
            Try(() => Reveal(vm.RenameEntry(item, name)));
    }

    /// <summary>まとめてゴミ箱へ送る。確認は 1 回だけ。</summary>
    public void Delete(IReadOnlyList<IFileItem> items)
    {
        if (Vm is not { } vm || items.Count == 0 || !ConfirmDelete(Owner, items))
            return;
        clearSelection?.Invoke();
        ForEach(vm, items, item => { vm.DeleteEntry(item); return null; });
    }

    public static bool ConfirmDelete(Window? owner, IReadOnlyList<IFileItem> items)
        => Dialogs.Message(owner, items is [var single]
                ? $"{(single.IsDirectory ? "フォルダー" : "ファイル")}「{single.Name}」をゴミ箱へ移動しますか？"
                : $"選択した {items.Count} 件をゴミ箱へ移動しますか？",
            "削除の確認", MessageBoxButton.OKCancel, MessageBoxImage.Warning) == MessageBoxResult.OK;

    public void Duplicate(IReadOnlyList<IFileItem> items)
    {
        if (Vm is { } vm)
            Reveal(ForEach(vm, items, vm.DuplicateEntry));
    }

    /// <summary>ZIP にまとめる。続けて押しても 1 つずつ、画面を閉じたら取り消す。</summary>
    public async Task CompressAsync(IReadOnlyList<IFileItem> items)
    {
        if (_compression is not null || Vm is not { } vm || items.Count == 0)
            return;
        using var compression = _compression = new CancellationTokenSource();
        try { Reveal(await vm.CompressEntriesAsync(items, compression.Token)); }
        catch (OperationCanceledException) { }
        catch (InvalidOperationException ex) { ToastService.Error(ex.Message); }
        finally { _compression = null; }
    }

    public void CancelPending() => _compression?.Cancel();

    public async Task RunHistoryAsync(bool undo)
    {
        if (Vm is not { } vm || !(undo ? vm.History.CanUndo : vm.History.CanRedo))
            return;
        try
        {
            var result = undo ? vm.UndoFileOperation() : await vm.RedoFileOperationAsync();
            ToastService.Info($"{(undo ? "元に戻しました" : "やり直しました")}: {result.Description}");
            Reveal(result.RevealPath);
        }
        catch (InvalidOperationException ex) { ToastService.Error(ex.Message); }
    }

    public void AddToGitignore(IFileItem item) => Try(() => Vm?.AddToGitignore(item));

    // ===== クリップボードとドロップ =====

    public void Copy(IReadOnlyList<IFileItem> items, bool move)
        => FileClipboard.SetFiles(Real(items).Select(item => item.FullPath), move);

    public void Paste(IFileItem? at)
    {
        if (Vm?.GetTargetDirectory(at) is not { } directory || !FileClipboard.ContainsFiles())
            return;
        var move = FileClipboard.PrefersMove();
        // 切り取りは、全件が取り消されずに終わったときだけクリップボードを空にする。
        if (PasteInto(directory, FileClipboard.GetFiles(), move) && move)
            FileClipboard.Clear();
    }

    /// <summary>まとめて貼り付ける（1 回の「元に戻す」で全部戻る）。最後まで済んだら true。</summary>
    public bool PasteInto(string directory, IEnumerable<string> sources, bool move)
    {
        if (Vm is not { } vm)
            return false;
        var conflicts = new FileConflictBatchResolver(context => dialogs.Conflict(Owner, context));
        string? last = null;
        try
        {
            using (vm.BeginFileOperationBatch())
                foreach (var source in sources)
                {
                    var result = vm.PasteEntry(directory, source, move, conflicts.Resolve);
                    last = result.DestinationPath ?? last;
                    if (result.Cancelled)
                        return false;
                }
            return true;
        }
        catch (InvalidOperationException ex)
        {
            ToastService.Error(ex.Message);
            return false;
        }
        finally { Reveal(last); }
    }

    // ===== Windows =====

    public void RunShell(ShellFileAction action, IReadOnlyList<IFileItem> items)
    {
        var files = items.Where(item => !item.IsDirectory).Select(item => item.FullPath).ToArray();
        if (Vm is not { } vm || files.Length == 0)
            return;
        var result = vm.ShellOperations.Execute(action, files);
        if (!result.IsCancelled && result.FailedPaths.Count > 0)
            ToastService.Error(result.ErrorMessage ?? "Shell 操作を実行できませんでした。");
    }

    /// <summary>Explorer の右クリックメニュー。WPF のメニューが閉じてから出す（開いたままだとフォーカスが戻らず、すぐ閉じる）。
    /// 「名前の変更」「削除」は Explorer のビュー前提なので、こちらの同じ操作（履歴に積まれる）へ振り替える。</summary>
    public void ShowExplorerMenu(IReadOnlyList<IFileItem> items)
    {
        if (items.Count == 0 || Owner is not { } owner)
            return;
        view.Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            var shown = ShellContextMenu.Show(owner, items.Select(item => item.FullPath).ToArray(), (verb, targets) =>
            {
                // 親が揃わず絞られることがあるので、Shell が実際に扱った項目だけを触る。
                var used = items.Where(item => targets.Contains(item.FullPath, StringComparer.OrdinalIgnoreCase)).ToList();
                if (verb == "rename") Rename(used.FirstOrDefault());
                else if (verb == "delete") Delete(used);
                else return false;
                return true;
            });
            if (!shown)
                ToastService.Error("Explorer のメニューを表示できませんでした。");
        });
    }

    /// <summary>Windows のプロパティ（Explorer と同じもの）。</summary>
    public void ShowProperties(IReadOnlyList<IFileItem> items)
    {
        if (items.Count > 0 && Owner is { } owner
            && !ShellContextMenu.InvokeVerb(owner, items.Select(item => item.FullPath).ToArray(), "properties"))
            ToastService.Error("プロパティを表示できませんでした。");
    }

    public async Task SetQuickAccessPinnedAsync(IReadOnlyList<IFileItem> items, bool pin)
    {
        if (Vm is not { } vm)
            return;
        Mouse.OverrideCursor = Cursors.AppStarting;
        try
        {
            if (await vm.SetQuickAccessPinnedAsync(items, pin) is { HasFailures: true } result)
                ToastService.Error(result.ErrorMessage ?? (pin
                    ? "クイックアクセスへのピン留めに失敗しました。" : "クイックアクセスからの解除に失敗しました。"));
        }
        catch (Exception) { /* Explorer に聞けない環境では何もしない */ }
        finally { Mouse.OverrideCursor = null; }
    }

    // ===== キー =====

    /// <summary>ツリーと一覧で同じファイル操作のキー。扱ったら true。</summary>
    public bool HandleKey(Key key, ModifierKeys modifiers, IFileItem? item, Func<IReadOnlyList<IFileItem>> selection)
    {
        if ((modifiers & (ModifierKeys.Alt | ModifierKeys.Windows)) != 0)
            return false;
        var shift = (modifiers & ModifierKeys.Shift) != 0;
        switch (key, (modifiers & ModifierKeys.Control) != 0)
        {
            case (Key.C, true): Copy(selection(), move: false); return true;
            case (Key.X, true): Copy(selection(), move: true); return true;
            case (Key.V, true): Paste(item); return true;
            case (Key.D, true): Duplicate(selection()); return true;
            case (Key.Z, true): _ = RunHistoryAsync(undo: !shift); return true;
            case (Key.Y, true): _ = RunHistoryAsync(undo: false); return true;
            case (Key.F2, false): Rename(item); return true;
            case (Key.Delete, false): Delete(selection()); return true;
            default: return false;
        }
    }

    private static IEnumerable<IFileItem> Real(IEnumerable<IFileItem> items) => items.Where(item => !item.IsShellItem);

    private void Reveal(string? path)
    {
        // 読み直しの直後は行がまだ作られていないので、配置のあとに示す。
        if (path is not null)
            view.Dispatcher.BeginInvoke(DispatcherPriority.Background, () => reveal(path));
    }

    private static void Try(Action run)
    {
        try { run(); }
        catch (InvalidOperationException ex) { ToastService.Error(ex.Message); }
    }

    /// <summary>1 件の失敗で残りを止めず、まとめて 1 手として履歴に積む。</summary>
    private static string? ForEach(FileOperationsViewModel vm, IReadOnlyList<IFileItem> items, Func<IFileItem, string?> run)
    {
        string? last = null;
        using (vm.BeginFileOperationBatch())
            foreach (var item in items)
                Try(() => last = run(item) ?? last);
        return last;
    }
}
