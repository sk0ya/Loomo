using sk0ya.Loomo.Services.Formatting;
using sk0ya.Loomo.Services.Lsp;

namespace sk0ya.Loomo.App.Services;

/// <summary>箱の中で開いている部屋の窓（ShellWindow が実装する）。</summary>
internal interface IBoxedRoomView
{
    /// <summary>窓が知っていること（並べ方の見出し・題・進捗）を書き足す。</summary>
    RoomReport Describe(RoomReport report);
    void ApplySpan(bool on);
    /// <summary>窓を画面から見えなくする・戻す（焦点も中身もそのまま）。</summary>
    void ApplyVeil(bool on);
    /// <summary>箱が出した窓が、画面に描き終えるまで待つ。</summary>
    Task<RoomDrawn> WhenDrawnAsync();
    /// <summary>箱の Work Items で選んだ課題・PR を開く。</summary>
    void OpenWorkItem(WorkItemOrder order);
    /// <summary>箱の検索欄からの頼み（<see cref="RoomSearchAsk"/>）。</summary>
    void Search(RoomSearch search);
    /// <summary>箱のファイル一覧からの頼み（エディタ・ターミナルなど、部屋の画面で続ける・開いているタブを合わせる）。</summary>
    void DoFiles(FilesOrder order);
    /// <summary>箱のファイル一覧で動かすファイルの、参照の更新。</summary>
    Task<int> MoveFileAsync(FileMoveOrder order);
}

/// <summary>
/// 部屋が箱（Loomo.App）の中で開いているときの、箱とのやり取りの部屋の側。帯に出すことを知らせ、帯からの頼みを受ける。
/// 箱が落ちたら <see cref="Lost"/> を上げる（部屋だけでは続けない・<see cref="BoxRevival"/>）。
/// </summary>
internal sealed class BoxedRoomFeature : IDisposable
{
    private readonly BoxLink _link;
    private readonly InstanceRelayServer _relay;
    private readonly IBoxedRoomView _view;
    private readonly ShellViewModel _vm;
    private readonly LspWorkspaceService _lsp;
    private readonly ITerminalService _terminal;
    private readonly IWorkspaceService _workspace;
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private HashSet<Guid> _others = [];
    private RoomReport? _sent;
    private IReadOnlyList<RunningEntry> _sentRunning = [];
    private Process? _box;
    private bool _queued, _left;

    public BoxedRoomFeature(BoxLink link, InstanceRelayServer relay, IBoxedRoomView view, ShellViewModel vm,
        LspWorkspaceService lsp, ITerminalService terminal, IWorkspaceService workspace)
    {
        (_link, _relay, _view, _vm, _lsp, _terminal, _workspace) = (link, relay, view, vm, lsp, terminal, workspace);
        relay.Operations = message => _dispatcher.InvokeAsync(() => Handle(message)).Task.Unwrap();
        vm.OpenSettingsInBox = page =>
        {
            BoxNative.AllowSetForegroundWindow(link.ProcessId);
            _link.Tell(BoxOps.Settings, page);
            return true;
        };
        vm.Workspaces.OpenElsewhere = snapshot =>
        {
            if (!_others.Contains(snapshot.Id))
                return false;
            Command(ShowPrefix + snapshot.Id);
            return true;
        };
        vm.SearchPanel.OpenInWorkspaceRequested += (target, hit) =>
        {
            BoxNative.AllowSetForegroundWindow(link.ProcessId);
            _link.Tell(BoxOps.Open, BoxOps.Write(new ExternalOpenRequest(target.RootPath, [], [],
                [new ExternalOpenLocation(hit.FullPath, hit.Line, hit.Column)])));
        };
        vm.SearchPanel.LeftPlace += () => Command(BoxCommand.SearchHere);
        vm.Workspaces.PropertyChanged += OnChanged;
        vm.Running.PropertyChanged += OnRunningChanged;
        workspace.FoldersChanged += (_, _) => QueueReport();
        WatchBox(link.ProcessId);
    }

    /// <summary>箱が居なくなった。箱を起こし直してよければ true（落ちた。ふつうに閉じたのではない）。</summary>
    public event Action<bool>? Lost;

    /// <summary>「ほかの部屋で開いているので、そちらを前に出して」の頼み（続けてワークスペースの ID）。</summary>
    public const string ShowPrefix = "show:";

    /// <summary>入れ替えを止める理由（部屋の側で決める）。</summary>
    public Func<string?> Blocker { get; set; } = () => null;

    /// <summary>箱の「動いているもの」からの頼みを受ける相手。</summary>
    public Func<RunningFeature>? Running { get; set; }

    /// <summary>ソースの更新を見る役を任された。</summary>
    public Action? Lead { get; set; }

    /// <summary>箱の窓への頼み。箱がメニューや設定を前に出せるよう、前面に出る権利も渡す。</summary>
    public void Command(string command)
    {
        BoxNative.AllowSetForegroundWindow(_link.ProcessId);
        _link.Tell(BoxOps.Command, command);
    }

    /// <summary>箱のファイル一覧で、このワークスペースのその場所を出す。</summary>
    public void ShowFiles(string path)
    {
        if (_vm.Workspaces.ActiveEntry?.RootPath is not { Length: > 0 } folder)
            return;
        BoxNative.AllowSetForegroundWindow(_link.ProcessId);
        _link.Tell(BoxOps.Files, BoxOps.Write(new FilesPlaceOrder(folder, path)));
    }

    private FilesFacts Facts() => new([.. ((IFolderPinStore)_vm.FolderTree).AllPins]);

    public void Fullscreen(bool on) => _link.Tell(BoxOps.Fullscreen, $"{Environment.ProcessId}:{(on ? "on" : "off")}");
    public void Flash() => _link.Tell(BoxOps.Flash);

    /// <summary>開いているほかの部屋も含めて、入れ替えを止める理由を聞く。</summary>
    public async Task<string?> AskBlockerAsync() => (await _link.AskAsync(BoxOps.Blocker))?.Payload;

    private void OnChanged(object? sender, PropertyChangedEventArgs e) => QueueReport();

    private void OnRunningChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(RunningViewModel.Entries))
            QueueReport();
    }

    /// <summary>帯に出すことが変わったかもしれない。続けて変わるぶんはまとめ、同じなら送らない。</summary>
    public void QueueReport()
    {
        if (_queued || _left)
            return;
        _queued = true;
        _dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            _queued = false;
            if (_left)
                return;
            if (!ReferenceEquals(_sentRunning, _vm.Running.Entries))
            {
                _sentRunning = _vm.Running.Entries;
                _link.Tell(BoxOps.Running, BoxOps.Write(new RoomRunning(Environment.ProcessId, [.. _sentRunning])));
            }
            var report = Describe();
            if (report.Equals(_sent))
                return;
            _sent = report;
            _link.Tell(BoxOps.Report, BoxOps.Write(report));
        });
    }

    private RoomReport Describe()
    {
        var active = _vm.Workspaces.ActiveEntry;
        return _view.Describe(new RoomReport
        {
            ProcessId = Environment.ProcessId,
            WorkspaceId = active?.Id,
            Folder = active?.RootPath,
            Label = active?.Label,
            Folders = [.. _workspace.Folders],
            Attention = _vm.Running.TabAttentionCount,
            IsWorking = _vm.Running.IsClaudeWorking,
        });
    }

    private async Task<InstanceRelay.Reply?> Handle(InstanceRelay.Message message)
    {
        var text = message.Payload;
        switch (message.Op)
        {
            case BoxOps.Others:
                _others = BoxOps.Read<Guid[]>(text)?.ToHashSet() ?? [];
                break;
            case BoxOps.Workspace when text is not null:
                _vm.Workspaces.ActivateFolder(text);
                break;
            case BoxOps.RemoveFolder when text is not null:
                _vm.FolderTree.RemoveFolderFromWorkspace(text);
                break;
            case BoxOps.Veil:
                _view.ApplyVeil(text == "on");
                break;
            case BoxOps.Drawn:
                return new InstanceRelay.Reply(true, Payload: BoxOps.Write(await _view.WhenDrawnAsync()));
            case BoxOps.Span:
                _view.ApplySpan(text == "on");
                break;
            case BoxOps.Search when BoxOps.Read<RoomSearch>(text) is { Text: not null } search:
                _view.Search(search);
                break;
            case BoxOps.WorkItem when BoxOps.Read<WorkItemOrder>(text) is { } item:
                _view.OpenWorkItem(item);
                break;
            case BoxOps.FilesDo when BoxOps.Read<FilesOrder>(text) is { Path: not null } order:
                _view.DoFiles(order);
                break;
            case BoxOps.FilesFacts:
                return new InstanceRelay.Reply(true, Payload: BoxOps.Write(Facts()));
            case BoxOps.FilesPin when BoxOps.Read<FilesPin>(text) is { Path: not null } pin:
                IFolderPinStore pins = _vm.FolderTree;
                if (pin.On)
                    pins.Pin(pin.Path);
                else
                    pins.Unpin(pin.Path);
                return new InstanceRelay.Reply(true, Payload: BoxOps.Write(Facts()));
            case BoxOps.FileMove when BoxOps.Read<FileMoveOrder>(text) is { Source: not null, Destination: not null } move:
                try
                {
                    return new InstanceRelay.Reply(true, Payload: (await _view.MoveFileAsync(move)).ToString(System.Globalization.CultureInfo.InvariantCulture));
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    return new InstanceRelay.Reply(false, Payload: ex.Message);
                }
            case BoxOps.Suggest when BoxOps.Read<RoomSearch>(text) is { Text: not null } typed:
                return new InstanceRelay.Reply(true, Payload: BoxOps.Write(await _vm.SearchPanel.SuggestAsync(typed.Text, typed.Place)));
            case BoxOps.Install:
                return new InstanceRelay.Reply(IsKnownInstall(text) && _terminal.TryRunInVisibleTerminal(text!));
            case BoxOps.LspStatus:
                return new InstanceRelay.Reply(true, Payload: BoxOps.Write(_lsp.ServerStatuses));
            case BoxOps.RunningDo when BoxOps.Read<RunningOrder>(text) is { } todo:
                Running?.Invoke().Do(todo);
                break;
            case BoxOps.Peek when Guid.TryParse(text, out var tab) && Running is { } running:
                return new InstanceRelay.Reply(true, Payload: await running().PeekAsync(tab));
            // 中継を、よそのプログラムがターミナルへ打ち込む口にはしない：人が箱の入力欄で確定したものだけ。
            case BoxOps.PeekSend when BoxOps.Read<PeekInput>(text) is { } input:
                return new InstanceRelay.Reply(message.Sender == _link.ProcessId && Running?.Invoke().Send(input.Tab, input.Text) == true);
            case BoxOps.LspRestart when text is not null:
                return new InstanceRelay.Reply(_lsp.RestartServer(text));
            case BoxOps.RoomBlocker:
                return new InstanceRelay.Reply(true, Payload: Blocker());
            case BoxOps.Lead:
                Lead?.Invoke();
                break;
            case BoxOps.Notify when BoxOps.Read<RoomNotice>(text) is { } notice:
                NotificationService.Post(notice.Message, notice.Kind, notice.Source);
                break;
            default:
                return await Task.FromResult<InstanceRelay.Reply?>(null);
        }
        return new InstanceRelay.Reply(true);
    }

    /// <summary>ターミナルへ打つのは、Loomo が案内している導入コマンドだけ。中継から任意のコマンドを走らせる口にはしない。</summary>
    internal static bool IsKnownInstall(string? command)
        => !string.IsNullOrWhiteSpace(command)
           && (LspServerCatalog.Servers.Any(s => s.InstallCommand == command) || FormatterCatalog.Formatters.Any(f => f.InstallCommand == command));

    private void WatchBox(int processId)
    {
        try
        {
            _box = Process.GetProcessById(processId);
            _box.EnableRaisingEvents = true;
            _box.Exited += (_, _) => _dispatcher.BeginInvoke(Leave);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception)
        {
            _dispatcher.BeginInvoke(Leave);
        }
    }

    private void Leave()
    {
        if (_left)
            return;
        var revive = Died();
        Dispose();
        Lost?.Invoke(revive);
    }

    private bool Died()
    {
        try
        {
            return _box is not { HasExited: true } box || BoxRevival.ShouldRevive(box.ExitCode, box.ExitTime - box.StartTime);
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            return true;   // 終わり方が読めない：落ちたとみなす
        }
    }

    public void Dispose()
    {
        _left = true;
        _relay.Operations = null;
        _vm.OpenSettingsInBox = null;
        _vm.Workspaces.OpenElsewhere = null;
        _vm.Workspaces.PropertyChanged -= OnChanged;
        _vm.Running.PropertyChanged -= OnRunningChanged;
        _box?.Dispose();
        _box = null;
    }
}

/// <summary>箱の設定画面から出た知らせ。</summary>
internal sealed record RoomNotice(string Message, NotificationKind Kind, string? Source);
