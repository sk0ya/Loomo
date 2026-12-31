namespace sk0ya.Loomo.App.Services;

/// <summary>箱のファイル一覧（§26.10）と部屋のあいだ。</summary>
internal sealed partial class BoxController : IFilesRooms
{
    /// <summary>開いているワークスペース（タブの左から）。</summary>
    public IReadOnlyList<FilesTab> FilesTabs()
        => [.. _layout.Rooms.Where(r => r is { Folder: not null, Closing: false })
            .Select(r => new FilesTab(r.Folder!, r.Label, r.Report.Folders is { Length: > 0 } folders ? folders : [r.Folder!], r == Active))];

    /// <summary>開いていないワークスペース（ピン留め、最近使った順）。</summary>
    public IReadOnlyList<FilesTab> ClosedFilesTabs()
        => [.. (_workspaces?.Workspaces ?? [])
            .Where(w => !string.IsNullOrWhiteSpace(w.RootPath) && !_layout.Rooms.Any(r => !r.Closing && FilePathRelations.AreEqual(r.Folder, w.RootPath)))
            .OrderByDescending(w => w.IsPinned).ThenByDescending(w => w.LastUsedUtc)
            .Select(w => new FilesTab(w.RootPath, w.Label, [.. w.Folders.Select(f => f.Path)], IsActive: false, IsOpen: false))];

    public void OpenWorkspace(string folder) => _ = OpenInAsync(folder, new ExternalOpenRequest(folder, [], []));

    private BoxRoom? RoomIn(string folder) => _layout.Rooms.FirstOrDefault(r => !r.HasEnded && FilePathRelations.AreEqual(r.Folder, folder));

    public Task<FilesFacts?> FactsAsync(string folder) => AskFactsAsync(folder, BoxOps.FilesFacts, null);
    public Task<FilesFacts?> PinAsync(string folder, FilesPin pin) => AskFactsAsync(folder, BoxOps.FilesPin, BoxOps.Write(pin));

    private async Task<FilesFacts?> AskFactsAsync(string folder, string op, string? payload)
        => RoomIn(folder) is { IsUp: true } room && await room.AskAsync(op, payload) is { Ok: true } reply ? BoxOps.Read<FilesFacts>(reply.Payload) : null;

    public void OpenFile(string folder, string path) => _ = OpenInAsync(folder, new ExternalOpenRequest(folder, [path], []));

    public async void Do(string folder, FilesOrder order)
    {
        var text = BoxOps.Write(order);
        if (order.Kind is FilesOrderKind.Moved or FilesOrderKind.Deleted)
        {
            // ワークスペースをまたいで動かすし、ほかの部屋がそのファイルを開いていることもある。
            foreach (var each in _layout.Rooms.Where(r => r.IsUp))
                each.Tell(BoxOps.FilesDo, text);
            return;
        }
        if (RoomIn(folder) is not { } room)
            return;
        if (!order.ShowsInRoom)
        {
            room.Tell(BoxOps.FilesDo, text);
            return;
        }
        Select(room);
        await WaitUpAsync(room);
        if (await room.AskAsync(BoxOps.FilesDo, text) is not { Ok: true })
            _view?.ShowError($"「{room.Label}」が応答しないため、続けられませんでした。少し待ってからもう一度お試しください。");
    }

    /// <summary>そのファイルを持つワークスペースの部屋へ、参照の更新を頼む。持つ部屋が無ければ null。</summary>
    internal Func<FileMoveOrder, TimeSpan, Task<InstanceRelay.Reply?>>? MoverFor(string path)
        => _layout.Rooms.FirstOrDefault(r => r.IsUp && r.Report.Folders.Any(f => Core.Files.WorkspacePaths.IsWithin(f, path))) is { } room
            ? (order, wait) => room.AskAsync(BoxOps.FileMove, BoxOps.Write(order), wait)
            : null;
}

/// <summary>箱のファイル一覧で名前を変えた・移したときも、import などの参照を直す（言語サーバーとエディタは部屋のものを借りる）。
/// 移動の前に答えが要るので、返事を待つ間だけ箱が止まる。部屋の側は待たずに答えるので、互いを待って固まることは無い。</summary>
internal sealed class BoxFileMoveParticipant(
    Func<string, Func<FileMoveOrder, TimeSpan, Task<InstanceRelay.Reply?>>?> roomFor,
    LspSettings settings,
    Func<FileMoveReferencePrompt, FileMoveReferenceAnswer>? confirm = null) : IFileMoveParticipant
{
    private bool _applied;

    public void BeforeMove(string source, string destination, bool isDirectory)
    {
        _applied = false;
        if (settings.UpdateReferencesOnFileMove == FileMoveReferenceUpdate.Never || roomFor(source) is not { } room)
            return;
        var order = new FileMoveOrder(FileMoveOrder.Ask, Path.GetFullPath(source), Path.GetFullPath(destination), isDirectory);
        var answer = Wait(room, order);
        if (answer is not { Ok: true })
        {
            ToastService.Warning(answer?.Payload is { } reason
                ? $"参照を更新できませんでした（{reason}）。参照は更新せずに移動します。"
                : "ワークスペースの応答が間に合わなかったため、参照は更新せずに移動しました。");
            return;
        }
        if (!int.TryParse(answer.Payload, out var files) || files == 0)
            return;
        if (settings.UpdateReferencesOnFileMove == FileMoveReferenceUpdate.Prompt
            && (confirm ?? LspFileMoveParticipant.ConfirmWithMessageBox)(new FileMoveReferencePrompt(Path.GetFileName(Path.TrimEndingDirectorySeparator(source)), files))
                is FileMoveReferenceAnswer.Skip or FileMoveReferenceAnswer.Never)
            return;
        answer = Wait(room, order with { Stage = FileMoveOrder.Apply });
        _applied = answer is { Ok: true };
        if (!_applied)
            ToastService.Warning($"参照を更新できませんでした: {answer?.Payload ?? "ワークスペースが応答しません"}");
    }

    public void AfterMove(string source, string destination, bool isDirectory) => End(FileMoveOrder.Done, source, destination, isDirectory);

    public void MoveFailed(string source, string destination, bool isDirectory)
    {
        if (_applied)
            End(FileMoveOrder.Failed, source, destination, isDirectory);
    }

    private void End(string stage, string source, string destination, bool isDirectory)
    {
        _applied = false;
        _ = roomFor(source)?.Invoke(new FileMoveOrder(stage, Path.GetFullPath(source), Path.GetFullPath(destination), isDirectory), LspFileMoveParticipant.ResponseTimeout);
    }

    private static InstanceRelay.Reply? Wait(Func<FileMoveOrder, TimeSpan, Task<InstanceRelay.Reply?>> room, FileMoveOrder order)
        => Task.Run(() => room(order, LspFileMoveParticipant.ResponseTimeout)).GetAwaiter().GetResult();
}
