using System.Collections.ObjectModel;

namespace sk0ya.Loomo.App.Services;

/// <summary>箱の窓（Loomo.App の BoxWindow が実装する）。</summary>
internal interface IBoxView
{
    IntPtr Handle { get; }
    bool IsMinimized { get; }
    bool IsSpanned { get; }
    /// <summary>メニュー・確認など、箱が自分で前面を使っている（部屋へ渡さない）。</summary>
    bool HoldsForeground { get; }
    /// <summary>設定など、入れ替えで黙って閉じてはいけない窓が開いている。</summary>
    bool HasOpenWindows { get; }
    /// <summary>左から index 番目の区画（物理ピクセル）。まだ並んでいなければ null。</summary>
    ScreenRect? Slot(int index);
    /// <summary>並び・選んでいる部屋・その様子が変わった。</summary>
    void Refresh();
    void RefreshReport(RoomReport report);
    /// <summary>設定の窓を部屋の手前に保つ（Loomo が前面の間だけ）。</summary>
    void KeepToolWindowsInFront(bool on);
    void OpenSettings(string page);
    void OpenNewRoomMenu();
    /// <summary>「動いているもの」の一覧を開く（開いていれば閉じる）。</summary>
    void ToggleRunning();
    /// <summary>自分の Work Items の一覧を開く（開いていれば閉じる）。</summary>
    void ToggleWorkItems();
    /// <summary>ファイル一覧を開く（開いていれば閉じる）。</summary>
    void ToggleFiles();
    /// <summary>ファイル一覧の、そのワークスペースのカラムで場所を出す。</summary>
    void ShowFiles(FilesPlaceOrder order);
    void ShowError(string message);
    void Restore();
    void Minimize();
    void ToggleMaximize();
    void FollowCursor();
    /// <summary>部屋を移す新しい窓の場所。<paramref name="at"/>（タブを離した場所）が無ければ、この窓から少しずらす。</summary>
    ScreenRect? NewWindowBounds((int X, int Y)? at);
    void AddRecent(string folder, string? name);
    bool Confirm(string message, string caption);
    void Close();
}

/// <summary>
/// 箱の働き：部屋（Loomo.Room のプロセス）をいくつも起こし、並びに合わせて窓の区画へ重ね、終わりに付き添う。
/// 外から見た Loomo の受け口（ファイルを開く・乗り換え）もここが 1 つだけ持ち、部屋へ取り次ぐ。UI スレッドで使う。
/// <para>重なりの決まり：<b>箱は前面に居座らない</b>。帯を押し終えたら前面を部屋へ渡し、前面の部屋の「すぐ下」へほかの部屋と箱を
/// 並べる（Windows は前面の窓より上へはよその窓を並べさせないが、下へなら置ける）。部屋を最前面へ上げるのは、箱が前面の間だけ。
/// 部屋の窓を箱の子にも持ち物にもしない——入力の列が繋がり、部屋が 1 つ固まると全部固まる。</para>
/// </summary>
internal sealed partial class BoxController : IDisposable
{
    private static readonly TimeSpan HungWait = TimeSpan.FromSeconds(8);

    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly BoxLayout<BoxRoom> _layout = new();
    private readonly BoxStateStore _store;
    private bool _remembers;
    private readonly InstanceRelayServer _relay;
    private readonly TaskCompletionSource _viewReady = new(), _firstUp = new();
    private readonly BoxNative.WinEventProc _onForeground;
    private IntPtr _hook;
    private IBoxView? _view;
    private WorkspaceListViewModel? _workspaces;
    private BoxRoom? _lead;
    /// <summary>別の窓へ移している最中の部屋の数。最後の 1 つを渡し終えるまで、空になっても窓を閉じない。</summary>
    private int _moving;
    private bool _raised, _giving, _sizing, _closing, _restoring;
    private static readonly TimeSpan HandoffWait = TimeSpan.FromSeconds(30);
    private string? _handoffTo;
    private readonly BoxNative.WinEventProc _onCloak;
    private IntPtr _cloakHook;
    /// <summary>箱がいま見ているのとは別の仮想デスクトップにある。</summary>
    private bool _away;
    /// <summary>別のデスクトップへ移る直前まで、Loomo を使っていた。</summary>
    private bool _leftFromHere;
    /// <summary>最後に前面だったアプリが Loomo（タスクバーやタスクビューは数えない）。</summary>
    private bool _inUse;
    /// <summary>タスクビュー（Alt+Tab）が出ている。</summary>
    private bool _overview;
    private readonly BoxMirror _mirror = new();
    /// <summary>箱が出して、いま最前面に上げてある窓。</summary>
    private readonly HashSet<IntPtr> _ownDialogs = [];

    /// <param name="remembers">閉じたときの部屋と並びを次へ残すか（別の Loomo が先に動いていた窓は残さない）。</param>
    public BoxController(BoxStateStore store, bool remembers)
    {
        (_store, _remembers) = (store, remembers);
        Running = new RunningBoardViewModel(Rooms, Select);
        _onForeground = (_, _, window, _, _, _, _) => OnForeground(window);
        _onCloak = (_, _, window, id, _, _, _) => OnCloak(window, id);
        _relay = new InstanceRelayServer(InstanceRelay.PipeName(Environment.ProcessId), m => OnUi(() => FromOutsideAsync(m)))
        {
            Operations = m => OnUi(() => FromRoomAsync(m)),
        };
        _relay.HandoffRequested += executable => _dispatcher.BeginInvoke(() => Handoff(executable));
    }

    public ObservableCollection<BoxRoom> Rooms { get; } = [];
    /// <summary>開いている部屋ぜんぶで動いているもの。</summary>
    public RunningBoardViewModel Running { get; }
    /// <summary>箱か部屋の窓が前面にある。</summary>
    public bool IsInFront => BoxNative.GetForegroundWindow() is var front && (BoxNative.ProcessOf(front) == Environment.ProcessId || RoomAt(front) is not null);
    /// <summary>何も開いていない：部屋は起こさず、箱が開始画面（ワークスペースの一覧）を出す。</summary>
    public bool AtStart { get; private set; }
    /// <summary>窓を出す場所の指定（別の窓から部屋を移してきたとき）。</summary>
    public ScreenRect? OpenAt { get; init; }
    public BoxRoom? Active => _layout.Active;
    public IReadOnlyList<BoxRoom> Shown => _layout.Shown;
    public double Ratio { get; private set; } = 0.5;
    /// <summary>最初の部屋が使えるようになった（ここからは後から来た起動が箱へ渡せる）。</summary>
    public Task FirstUp => _firstUp.Task;
    /// <summary>乗り換えで閉じた：起こす新しい版。</summary>
    public string? HandoffTo => _layout.Rooms.Count == 0 || _closing ? _handoffTo : null;

    private Task<InstanceRelay.Reply?> OnUi(Func<Task<InstanceRelay.Reply?>> work) => _dispatcher.InvokeAsync(work).Task.Unwrap();

    // ── 始まりと終わり

    /// <summary>部屋を起こし始める（窓の支度と並べるため、窓より先に呼ぶ）。前回の並びへ戻し、頼まれたフォルダーがあればそれを前に出す。</summary>
    public void Start(ExternalOpenRequest request)
    {
        var state = _remembers ? _store.Load() : new BoxState();
        Ratio = state.Ratio;
        _searchIn = state.SearchIn;
        foreach (var folder in state.Rooms)
            Add(folder);
        BoxRoom? Find(string? folder) => folder is null ? null : _layout.Rooms.FirstOrDefault(r => FilePathRelations.AreEqual(r.Folder, folder));
        if (Find(state.Left) is { } left && Find(state.Right) is { } right)
            _layout.RestorePair(left, right);
        if (_layout.Rooms.Count == 0 && request.IsEmpty)
        {
            AtStart = true;
            return;
        }
        var first = request.WorkspaceFolder is { } wanted ? Find(wanted) ?? Add(wanted)
            : Find(state.Active) ?? _layout.Rooms.FirstOrDefault() ?? Add(null);
        _layout.Select(first);
        UpdateRooms();
        _restoring = _layout.Rooms.Count > 1;   // 残りは窓が出てから（Attach）
        Launch(first, request with { WorkspaceFolder = first.Folder });
    }

    /// <summary>残りの部屋は、見えているものから順に 1 つずつ起こす（起動の重い時間を重ねない）。</summary>
    private async Task LaunchOthersAsync()
    {
        foreach (var room in _layout.Rooms.Where(r => r.Process is null && !r.HasEnded).OrderByDescending(r => _layout.Shown.Contains(r)).ToList())
        {
            await WaitUpAsync(_layout.Rooms.FirstOrDefault(r => r.Process is not null && !r.IsUp && !r.HasEnded));
            if (_closing)
                return;
            if (_layout.Rooms.Contains(room) && room.Process is null)
                Launch(room, new ExternalOpenRequest(room.Folder, [], []));
        }
        _restoring = false;
        Save();
    }

    private async Task WaitUpAsync(BoxRoom? room)
    {
        for (var i = 0; i < 200 && room is { IsUp: false, HasEnded: false } && !_closing; i++)
            await Task.Delay(50);
    }

    /// <summary>窓が出来て、区画の場所が決まった。</summary>
    public void Attach(IBoxView view, WorkspaceListViewModel workspaces)
    {
        (_view, _workspaces) = (view, workspaces);
        _hook = BoxNative.HookForeground(_onForeground);
        _cloakHook = BoxNative.HookCloak(_onCloak);
        workspaces.OpenElsewhere = snapshot => Open(snapshot);
        workspaces.RemoveFolderElsewhere = folder =>
        {
            if (RoomOf(folder.Owner.Id) is not { } room)
                return false;
            room.Tell(BoxOps.RemoveFolder, folder.Path);
            return true;
        };
        _viewReady.TrySetResult();
        if (AtStart)
            _firstUp.TrySetResult();
        Changed();
        Place();
        _ = LaunchOthersAsync();
    }

    /// <summary>窓を閉じてよいか。部屋が残っていれば閉じるよう頼み、全部終わってから改めて閉じる。</summary>
    public bool TryClose()
    {
        if (!_closing)
            BeginClosing();
        var alive = _layout.Rooms.Where(r => r.Process is not null && !r.HasEnded).ToList();
        foreach (var room in alive)
            Close(room);
        return alive.Count == 0;
    }

    private void BeginClosing()
    {
        Save();
        _closing = true;
        // 部屋の窓が隠れると DWM が写しの中央にアイコンを描くので、閉じる前に写しを外す。
        _mirror.Clear();
    }

    private void Close(BoxRoom room)
    {
        if (room.Closing)
            return;
        room.Closing = true;
        if (room.Window == IntPtr.Zero)
        {
            _ = CloseWhenUpAsync(room);
            return;
        }
        BoxNative.Close(room.Window);
        _ = WatchHungAsync(room);
    }

    private async Task CloseWhenUpAsync(BoxRoom room)
    {
        for (var i = 0; i < 400 && room.Window == IntPtr.Zero && !room.HasEnded; i++)
            await Task.Delay(50);
        if (room.HasEnded || !_layout.Rooms.Contains(room))
            return;
        if (room.Window != IntPtr.Zero)
            BoxNative.Close(room.Window);
        else
            Kill(room);
    }

    /// <summary>固まった部屋のせいで箱まで閉じられなくならないようにする。</summary>
    private async Task WatchHungAsync(BoxRoom room)
    {
        while (_layout.Rooms.Contains(room) && !room.HasEnded)
        {
            await Task.Delay(HungWait);
            if (!_layout.Rooms.Contains(room) || room.HasEnded || !BoxNative.IsHungAppWindow(room.Window))
                continue;
            if (_view?.Confirm($"「{room.Label}」が応答していません。強制的に終了しますか？\n保存していない編集は失われることがあります。",
                    "応答のないワークスペース") == true)
                Kill(room);
        }
    }

    private static void Kill(BoxRoom room)
    {
        try { room.Process?.Kill(); }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception) { }
    }

    /// <summary>乗り換え：シェルを残して閉じるよう、全部の部屋へ頼む。新しい版は、全部閉じたあとに入口が起こす。</summary>
    private void Handoff(string executable)
    {
        if (_closing)
            return;
        BeginClosing();
        _handoffTo = executable;
        if (_layout.Rooms.All(r => r.Process is null))
        {
            _view?.Close();
            return;
        }
        var folders = _layout.Rooms.Select(r => r.Folder).OfType<string>().ToArray();
        _ = Task.WhenAll(_layout.Rooms.Where(r => r.Process is not null).ToArray().Select(r => HandoffAsync(r, executable)))
            .ContinueWith(_ => _dispatcher.BeginInvoke(() => AbandonHandoff(folders)), TaskScheduler.Default);
    }

    /// <summary>閉じるまで頼み直す。起きている途中の部屋は受け手がまだ居らず断るので、1 回きりだとその部屋だけ残って乗り換えが止まる。</summary>
    private static async Task HandoffAsync(BoxRoom room, string executable)
    {
        room.Closing = true;
        var process = room.Process;
        var pipe = InstanceRelay.PipeName(room.ProcessId);
        var until = DateTime.UtcNow + HandoffWait;
        while (room.Process == process && DateTime.UtcNow < until)
        {
            var reply = await InstanceRelay.SendAsync(pipe, new InstanceRelay.Message("handoff", Executable: executable), TimeSpan.FromSeconds(4));
            // 受け取ったなら、閉じ終わるのを待ってから次を頼む。
            for (var i = 0; i < (reply is { Ok: true } ? 50 : 3) && room.Process == process; i++)
                await Task.Delay(100);
        }
    }

    /// <summary>閉じない部屋が残ったら乗り換えをやめ、先に閉じた部屋を開き直して元に戻す。</summary>
    private void AbandonHandoff(IReadOnlyList<string> folders)
    {
        var left = _layout.Rooms.Where(r => r.Process is not null).ToArray();
        if (left.Length == 0)
            return;   // 全部閉じた。窓は最後の部屋が終わったときに閉じている
        (_closing, _handoffTo) = (false, null);
        foreach (var room in left)
            room.Closing = false;
        Place();
        foreach (var folder in folders.Where(f => _layout.Rooms.All(r => !string.Equals(r.Folder, f, StringComparison.OrdinalIgnoreCase))))
            OpenFolder(folder, new ExternalOpenRequest(folder, [], []));
        AppointLead();
        _view?.ShowError($"「{string.Join("」「", left.Select(r => r.Label))}」が閉じなかったため、新しい版への切り替えをやめました。\nもう一度切り替えるか、Loomo を開き直してください。");
    }

    public void Dispose()
    {
        if (_hook != IntPtr.Zero)
            BoxNative.UnhookWinEvent(_hook);
        if (_cloakHook != IntPtr.Zero)
            BoxNative.UnhookWinEvent(_cloakHook);
        _mirror.Dispose();
        _relay.Dispose();
    }

    // ── 部屋を増やす・減らす

    private BoxRoom Add(string? folder)
    {
        var room = new BoxRoom { Folder = folder, Label = folder is null ? "Loomo" : WorkspaceListViewModel.DisplayName(folder) };
        AtStart = false;
        _layout.Add(room);
        Rooms.Add(room);
        return room;
    }

    private void Launch(BoxRoom room, ExternalOpenRequest request)
    {
        try
        {
            var executable = LoomoExecutables.RoomPath
                ?? throw new FileNotFoundException($"部屋の実行ファイル（{LoomoExecutables.Room}.exe）がありません。");
            var process = Process.Start(RoomProcess.StartInfo(executable, request, Environment.ProcessId))
                ?? throw new InvalidOperationException("部屋を起こせませんでした。");
            (room.Process, room.Window, room.HasEnded, room.Closing, room.Visible, room.Fullscreen, room.Spanned, room.Veiled, room.SentOthers)
                = (process, IntPtr.Zero, false, false, false, false, false, false, []);
            room.Leaving = room.Drawing = false;
            room.Quiet = room != Active;
            if (!room.Quiet)
                BoxNative.AllowSetForegroundWindow(process.Id);
            process.EnableRaisingEvents = true;
            process.Exited += (_, _) => _dispatcher.BeginInvoke(() => OnExited(room, process));
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or Win32Exception)
        {
            room.HasEnded = true;
            _firstUp.TrySetResult();
            _view?.ShowError($"「{room.Label}」を開けませんでした。\n{ex.Message}");
        }
        Changed();
    }

    /// <summary>一覧で選んだワークスペースを新しいタブで開く。もう開いていれば、そのタブを見せる（同じものを 2 つ開かない）。
    /// 選んでいる部屋がまだ何も開いていなければ、空のタブを残さないよう、そこで開く。</summary>
    private bool Open(WorkspaceSnapshot snapshot)
    {
        if (RoomOf(snapshot.Id) is { } open)
            Select(open);
        else if (Active is { IsUp: true, Folder: null } active)
        {
            _workspaces?.Flush();   // いま足したワークスペースなら、部屋が一覧で見つけられるように
            active.Tell(BoxOps.Workspace, snapshot.RootPath);
            GiveForegroundSoon();
        }
        else
            OpenFolder(snapshot.RootPath, new ExternalOpenRequest(snapshot.RootPath, [], []));
        return true;
    }

    private void OpenFolder(string folder, ExternalOpenRequest request)
    {
        _workspaces?.Flush();   // 部屋が読む前に、いま足したワークスペースを書き終える
        var room = Add(folder);
        _layout.Select(room);
        Launch(room, request);
        Place();
    }

    /// <summary>開始画面のところへ、ファイルや URL だけが渡された：ワークスペースの無い部屋で開く。</summary>
    private void OpenLoose(ExternalOpenRequest request)
    {
        _workspaces?.Flush();
        var room = Add(null);
        _layout.Select(room);
        Launch(room, request);
        Place();
    }

    public void Reopen(BoxRoom room)
    {
        if (!room.HasEnded)
            return;
        Launch(room, new ExternalOpenRequest(room.Folder, [], []));
        Select(room);
    }

    /// <summary>その部屋だけを閉じる（タブの中クリック・右クリック・キー）。最後の 1 つなら、ほかに Loomo の窓があるときは窓ごと閉じ、
    /// 無ければ開始画面へ戻す。</summary>
    public void CloseRoom(BoxRoom room)
    {
        if (_layout.Rooms.Count <= 1 && BoxNeighbours.All().Count > 0)
            _view?.Close();
        else
            Leave(room);
    }

    private void Leave(BoxRoom room)
    {
        if (room.Process is not null && !room.HasEnded)
        {
            room.LeavesEmpty = true;
            Close(room);
            return;
        }
        Remove(room);
        if (_layout.Rooms.Count == 0)
            ShowStart();
    }

    /// <summary>部屋が 1 つも無くなった：開始画面を出す。</summary>
    private void ShowStart()
    {
        AtStart = true;
        _workspaces?.ForgetActive();   // 次にファイルだけを渡されて起きる部屋が、閉じたワークスペースを開かないように
        Changed();
        Place();
        _view?.Restore();   // 部屋が居なくなり、前面を渡す先が無い
    }

    private void OnExited(BoxRoom room, Process process)
    {
        if (room.Process != process)
            return;
        var code = process.ExitCode;
        process.Dispose();
        (room.Process, room.Window, room.Visible, room.Fullscreen, room.Running) = (null, IntPtr.Zero, false, false, []);
        _firstUp.TrySetResult();
        if (_lead == room)
            _lead = null;
        if (_closing || room.Closing || code == 0)
            Remove(room);
        else
        {
            room.HasEnded = true;
            Changed();
            GiveForegroundSoon();
        }
        AppointLead();
        if (_layout.Rooms.Count == 0 && room.LeavesEmpty && !_closing)
            ShowStart();
        else if (_layout.Rooms.Count == 0 && _moving == 0 || _closing && _layout.Rooms.All(r => r.Process is null))
            _view?.Close();
    }

    private void Remove(BoxRoom room)
    {
        _layout.Remove(room);
        Rooms.Remove(room);
        Changed();
        Place();
        if (!_closing && Active is not null)
            GiveForegroundSoon();
    }

    /// <summary>一覧からの削除で、そのワークスペースを開いている部屋を先に片付ける。片付いて箱が一覧から消してよければ true。</summary>
    public async Task<bool> ReleaseForRemovalAsync(Guid workspace)
    {
        if (RoomOf(workspace) is not { } room)
            return true;
        Leave(room);
        while (_layout.Rooms.Contains(room))   // 部屋が最後の保存を終えてから（先に消すと、その保存で戻ってくる）
        {
            await Task.Delay(50);
            if (!room.Closing)
                return false;
        }
        return true;
    }

    // ── 並び

    public void Select(BoxRoom room)
    {
        _layout.Select(room);
        room.Quiet = false;
        room.LastActiveUtc = DateTime.UtcNow;
        Changed();
        Place();
        GiveForegroundSoon();
    }

    /// <summary>その部屋を右（左）に並べる。</summary>
    public void Tile(BoxRoom room, bool right)
    {
        if (right ? _layout.TileRight(room) : _layout.TileLeft(room))
            AfterLayout();
    }

    /// <summary>タブの順を変える（運んでいる間に何度も呼ばれるので、並びを残すのは離したとき）。</summary>
    public void MoveTab(BoxRoom room, int index)
    {
        if (_layout.Move(room, index))
            Rooms.Move(Rooms.IndexOf(room), Math.Clamp(index, 0, Rooms.Count - 1));
    }

    /// <summary>タブを 1 つ隣へ。</summary>
    public void MoveTabBy(BoxRoom room, int step)
    {
        MoveTab(room, Rooms.IndexOf(room) + step);
        Changed();
    }

    // ── 別の窓へ移す（部屋はいったん閉じ、移った先が開き直す。シェルは常駐ホストに残るので動いたまま繋ぎ直る・§34.6）

    public bool CanMoveOut(BoxRoom room) => room is { Folder: not null, Closing: false } && !_closing;

    /// <summary>新しい窓で開き直す。</summary>
    public async void MoveToNewWindow(BoxRoom room, (int X, int Y)? at = null)
    {
        if (!CanMoveOut(room) || _layout.Rooms.Count < 2 || room.Folder is not { } folder || _view?.NewWindowBounds(at) is not { } bounds
            || !await ReleaseAsync(room))
            return;
        try
        {
            WorkspaceWindowLauncher.Launch(folder, bounds);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or Win32Exception)
        {
            OpenFolder(folder, new ExternalOpenRequest(folder, [], []));
            _view?.ShowError($"「{room.Label}」を新しいウィンドウで開けませんでした。\n{ex.Message}");
        }
    }

    /// <summary>もう開いている別の Loomo の窓へ移す。最後の 1 つなら、渡し終えてからこの窓を閉じる。</summary>
    public async void MoveToBox(BoxRoom room, int box)
    {
        if (!CanMoveOut(room) || room.Folder is not { } folder)
            return;
        _moving++;
        try
        {
            if (!await ReleaseAsync(room))
                return;
            if (!await InstanceRelayClient.OpenAsync(box, new ExternalOpenRequest(folder, [], [])))
            {
                OpenFolder(folder, new ExternalOpenRequest(folder, [], []));
                _view?.ShowError($"「{room.Label}」を移せませんでした。移す先のウィンドウが応答しません。");
            }
        }
        finally
        {
            _moving--;
            if (_layout.Rooms.Count == 0)
            {
                if (_remembers)
                    await InstanceRelay.SendAsync(InstanceRelay.PipeName(box), new InstanceRelay.Message(BoxOps.Inherit), TimeSpan.FromSeconds(2));
                _view?.Close();
            }
        }
    }

    /// <summary>渡してきた窓が終わるのを待って、部屋と並びを覚える役になる。</summary>
    private async Task InheritAsync()
    {
        for (var i = 0; i < 100 && !_remembers && !_closing; i++)
        {
            _remembers = BoxStateStore.TryOwn();
            await Task.Delay(200);
        }
        Save();
    }

    /// <summary>シェルを残して部屋を閉じ、並びから外す。閉じなければ false（部屋は残る）。</summary>
    private async Task<bool> ReleaseAsync(BoxRoom room)
    {
        if (room.Process is null)
            Remove(room);
        else if (LoomoExecutables.AppPath is { } executable)
            await HandoffAsync(room, executable);
        if (!_layout.Rooms.Contains(room))
            return true;
        room.Closing = false;
        _view?.ShowError($"「{room.Label}」が閉じなかったため、移すのをやめました。");
        return false;
    }

    public void Untile()
    {
        _layout.Untile();
        AfterLayout();
    }

    private void AfterLayout()
    {
        Changed();
        Place();
        GiveForegroundSoon();
    }

    /// <summary>境目を動かした。</summary>
    public void SetRatio(double ratio)
    {
        Ratio = Math.Clamp(ratio, 0.1, 0.9);
        Save();
    }

    public void Command(string command)
    {
        switch (command)
        {
            case BoxCommand.Move: _view?.FollowCursor(); break;
            case BoxCommand.ToggleMaximize: _view?.ToggleMaximize(); break;
            case BoxCommand.Minimize: _view?.Minimize(); break;
            case BoxCommand.CloseBox: _view?.Close(); break;
            case BoxCommand.NewRoom: _view?.OpenNewRoomMenu(); break;
            case BoxCommand.ShowRunning: _view?.ToggleRunning(); break;
            case BoxCommand.ShowWorkItems: _view?.ToggleWorkItems(); break;
            case BoxCommand.ShowFiles: _view?.ToggleFiles(); break;
            case BoxCommand.SearchPlace: SendSearchPlace(); break;
            case BoxCommand.SearchHere: SearchIn(null); break;
            case BoxCommand.NextRoom when _layout.Neighbour(1) is { } next: Select(next); break;
            case BoxCommand.PreviousRoom when _layout.Neighbour(-1) is { } previous: Select(previous); break;
            case BoxCommand.TileRoom when _layout.Shown.Count == 2: Untile(); break;
            case BoxCommand.TileRoom when Active is { } active: Tile(active, right: true); break;
            case BoxCommand.MoveRoomLeft when Active is { } active: MoveTabBy(active, -1); break;
            case BoxCommand.MoveRoomRight when Active is { } active: MoveTabBy(active, 1); break;
            case BoxCommand.RoomToNewWindow when Active is { } active: MoveToNewWindow(active); break;
            case BoxCommand.CloseRoom when Active is { } active: CloseRoom(active); break;
            default:
                if (command.StartsWith(BoxedRoomFeature.ShowPrefix, StringComparison.Ordinal)
                    && Guid.TryParse(command[BoxedRoomFeature.ShowPrefix.Length..], out var id) && RoomOf(id) is { } room)
                    Select(room);
                break;
        }
    }

    /// <summary>名前の付け替えなどの後、帯の名前を一覧に合わせる。</summary>
    public void RefreshLabels()
    {
        foreach (var room in Rooms)
        {
            var entry = room.Report.WorkspaceId is { } id ? _workspaces?.Workspaces.FirstOrDefault(w => w.Id == id) : null;
            room.Describe(entry?.Label ?? room.Report.Label
                ?? (room.Folder is { } folder ? WorkspaceListViewModel.DisplayName(folder) : "フォルダーを開く"));
        }
    }

    private void Changed()
    {
        UpdateRooms();
        RefreshLabels();
        Running.Refresh();
        _workspaces?.SetShown(Active?.Report.WorkspaceId);
        SendOthers();
        _view?.Refresh();
        _view?.RefreshReport(Active is { HasEnded: false } active ? active.Report : new RoomReport());
        Save();
    }

    private void UpdateRooms()
    {
        foreach (var room in Rooms)
        {
            room.IsActive = room == Active;
            room.IsPaired = _layout.IsPaired(room);
        }
    }

    private void Save()
    {
        if (!_remembers || _closing || _restoring || _view is null || _layout.Rooms.Count == 0 && !AtStart)
            return;
        var state = new BoxState
        {
            Rooms = _layout.Rooms.Select(r => r.Folder).OfType<string>().ToArray(),
            Active = Active?.Folder, Left = _layout.Pair?.Left.Folder, Right = _layout.Pair?.Right.Folder, Ratio = Ratio,
            SearchIn = _searchIn,
        };
        var text = BoxOps.Write(state);
        if (text == _saved)
            return;
        _saved = text;
        _store.Save(state);
    }

    private string? _saved;

    /// <summary>それぞれの部屋に、ほかの部屋が開いているワークスペースを知らせる。</summary>
    private void SendOthers()
    {
        foreach (var room in _layout.Rooms.Where(r => r.IsUp))
        {
            var others = _layout.Rooms.Where(r => r != room).Select(r => r.Report.WorkspaceId).OfType<Guid>().ToArray();
            if (others.SequenceEqual(room.SentOthers))
                continue;
            room.SentOthers = others;
            room.Tell(BoxOps.Others, BoxOps.Write(others));
        }
    }

    private BoxRoom? RoomOf(Guid workspace) => _layout.Rooms.FirstOrDefault(r => !r.HasEnded && r.Report.WorkspaceId == workspace);

    // ── 頼みを受ける

    private async Task<InstanceRelay.Reply?> FromOutsideAsync(InstanceRelay.Message message)
    {
        if (message.Op == "probe")
            return new InstanceRelay.Reply(true, _layout.Rooms.SelectMany(r => r.Report.Folders).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
                _layout.Rooms.Select(r => r.LastActiveUtc).DefaultIfEmpty().Max());
        var request = InstanceRelayServer.ToRequest(message);
        if (request.IsEmpty)
            return new InstanceRelay.Reply(true);
        await Task.WhenAny(FirstUp, Task.Delay(TimeSpan.FromSeconds(3)));
        if (_closing || _view is null)
            return new InstanceRelay.Reply(false);
        _view.Restore();
        var up = _layout.Rooms.Where(r => r.IsUp).Select(r => new RelayInstance(r.ProcessId, r.Report.Folders, r.LastActiveUtc)).ToList();
        foreach (var (processId, part) in ExternalOpenRouting.Route(request, up))
        {
            if (processId is { } id && _layout.Rooms.First(r => r.ProcessId == id) is { } room)
            {
                Select(room);
                _ = InstanceRelayClient.OpenAsync(id, part);
            }
            else if (part.WorkspaceFolder is { } folder)
                OpenFolder(folder, part);
            else if (AtStart)
                OpenLoose(part);
            else
                return new InstanceRelay.Reply(false);
        }
        return new InstanceRelay.Reply(true);
    }

    private async Task<InstanceRelay.Reply?> FromRoomAsync(InstanceRelay.Message message)
    {
        var text = message.Payload;
        switch (message.Op)
        {
            case BoxOps.Place when int.TryParse(text, out var id):
                await _viewReady.Task;
                return _layout.Rooms.FirstOrDefault(r => r.ProcessId == id) is { } asked && PlaceFor(asked) is { } place
                    ? new InstanceRelay.Reply(true, Payload: BoxOps.Write(place)) : null;
            case BoxOps.Report when BoxOps.Read<RoomReport>(text) is { } report:
                OnReport(report);
                break;
            case BoxOps.Running when BoxOps.Read<RoomRunning>(text) is { } running:
                if (_layout.Rooms.FirstOrDefault(r => r.ProcessId == running.ProcessId) is { } sender)
                {
                    sender.Running = running.Entries;
                    Running.Refresh();
                }
                break;
            case BoxOps.Settings when text is not null:
                _view?.OpenSettings(text);
                break;
            case BoxOps.Command when text is not null:
                Command(text);
                break;
            case BoxOps.Fullscreen when _layout.Rooms.FirstOrDefault(r => text?.StartsWith($"{r.ProcessId}:", StringComparison.Ordinal) == true) is { } full:
                full.Fullscreen = text!.EndsWith(":on", StringComparison.Ordinal);
                Place();
                break;
            case BoxOps.Flash:
                if (_view is { } view && RoomAt(BoxNative.GetForegroundWindow()) is null)
                    BoxNative.Flash(view.Handle, on: true);
                break;
            case BoxOps.Open when BoxOps.Read<ExternalOpenRequest>(text) is { WorkspaceFolder: { } folder } request:
                _ = OpenInAsync(folder, request);
                break;
            case BoxOps.Files when BoxOps.Read<FilesPlaceOrder>(text) is { Folder: not null, Path: not null } files:
                _view?.ShowFiles(files);
                break;
            case BoxOps.Inherit:
                _ = InheritAsync();
                break;
            case BoxOps.Blocker:
                return new InstanceRelay.Reply(true, Payload: await BlockerAsync());
            default:
                return null;
        }
        return new InstanceRelay.Reply(true);
    }

    private async Task<string?> BlockerAsync()
    {
        if (_view?.HasOpenWindows == true || _view?.HoldsForeground == true)
            return "設定やメニューが開いている";
        foreach (var room in _layout.Rooms.Where(r => r.Process is not null).ToList())
        {
            if (await room.AskAsync(BoxOps.RoomBlocker) is not { Ok: true } reply)
                return "応答しないワークスペースがある";
            if (reply.Payload is { } reason)
                return reason;
        }
        return null;
    }

    private RoomPlace? PlaceFor(BoxRoom room)
    {
        var index = _layout.Shown.ToList().IndexOf(room);
        if (_view?.Slot(Math.Max(index, 0)) is not { } slot)
            return null;
        int width = slot.Right - slot.Left, height = slot.Bottom - slot.Top;
        return index >= 0 && !_view.IsMinimized && !_away
            ? new RoomPlace(slot.Left, slot.Top, width, height, room == Active)
            : new RoomPlace((int)SystemParameters.VirtualScreenLeft - width - 200, slot.Top, width, height, false);
    }

    private void OnReport(RoomReport report)
    {
        if (_layout.Rooms.FirstOrDefault(r => r.ProcessId == report.ProcessId) is not { } room || report.Window == 0)
            return;
        var folder = room.Report.Folder;
        var first = room.Window == IntPtr.Zero;
        (room.Report, room.Window) = (report, new IntPtr(report.Window));
        if (report.Folder is { } opened)
        {
            room.Folder = opened;
            if (!FilePathRelations.AreEqual(folder, opened))
                _view?.AddRecent(opened, report.Label);
        }
        if (first)
        {
            room.LastActiveUtc = room == Active ? DateTime.UtcNow : room.LastActiveUtc;
            room.Visible = true;   // 画面の外で支度していた部屋も、いったん出ているものとして隠す
            AppointLead();
            _firstUp.TrySetResult();
            _ = EndQuietAsync(room);
        }
        Changed();
        if (!first)
            return;
        Place();
        Order();
    }

    /// <summary>支度が済んだら、前面に来た部屋はふつうに「選んだ」とみなす。</summary>
    private static async Task EndQuietAsync(BoxRoom room)
    {
        await Task.Delay(TimeSpan.FromSeconds(3));
        room.Quiet = false;
    }

    /// <summary>ソースの更新を見る役を、開いている部屋の 1 つに任せる。</summary>
    private void AppointLead()
    {
        if (_lead is not null || _closing || _layout.Rooms.FirstOrDefault(r => r.IsUp) is not { } room)
            return;
        _lead = room;
        room.Tell(BoxOps.Lead);
    }

    // ── 置き場所と重なり

    /// <summary>見えている部屋を区画へ合わせ、見えない部屋を隠す。</summary>
    public void Place()
    {
        if (_view is not { } view)
            return;
        var shown = view.IsMinimized ? [] : _layout.Shown;
        var mirrored = new List<(IntPtr, ScreenRect)>();
        var entering = new List<BoxRoom>();
        BeginSwap(shown);
        for (var i = 0; i < shown.Count; i++)
        {
            if (shown[i] is not { IsUp: true, Fullscreen: false } room || view.Slot(i) is not { } slot)
                continue;
            mirrored.Add((room.Window, slot));
            BoxNative.Place(room.Window, slot, show: !room.Visible);
            if (!room.Visible)
                entering.Add(room);
            room.Visible = true;
        }
        if (entering.Count > 0)
            _ = SwapAsync(entering);
        HideUnshown(shown);
        Veil();
        if (!_closing && !view.IsMinimized)
            _mirror.Show(view.Handle, mirrored);
        var span = view.IsSpanned && shown.Count == 1;
        foreach (var room in _layout.Rooms.Where(r => r.IsUp))
        {
            var on = span && shown.Contains(room);
            if (on == room.Spanned)
                continue;
            room.Spanned = on;
            room.Tell(BoxOps.Span, on ? "on" : "off");
        }
    }

    private IEnumerable<BoxRoom> Stacked => _layout.Rooms.Where(r => r is { IsUp: true, Visible: true, Fullscreen: false });

    /// <summary>前面の部屋（箱のダイアログが前面ならそれ）のすぐ下へ、ほかの部屋・箱の順に並べる。</summary>
    private void Order()
    {
        if (_view is not { } view || _raised)
            return;
        var front = BoxNative.GetForegroundWindow();
        if (front == view.Handle)
            return;
        var ownDialog = BoxNative.ProcessOf(front) == Environment.ProcessId;
        // 全画面の部屋は最前面にいる。その下へ並べると、箱まで最前面になって居座る。
        if (Active is not { Visible: true, Fullscreen: false } active || !ownDialog && RoomAt(front) is null)
            return;
        // 部屋が忙しいと、最前面から下りるのが遅れる。下りる前にその下へ並べると、箱が最前面になって部屋を覆う。
        if (BoxNative.IsTopmost(active.Window))
        {
            _ = OrderWhenLoweredAsync(active);
            return;
        }
        BoxNative.PutBelow(view.Handle, active.Window);
        foreach (var room in Stacked.Where(r => r != active && !r.Leaving))
            BoxNative.PutBelow(room.Window, active.Window);
    }

    /// <summary>箱が前面の間だけ、部屋を最前面へ上げる（前面になった箱が部屋を覆うため）。</summary>
    public void Raise()
    {
        if (_raised)
            return;
        _raised = true;
        foreach (var room in Stacked.OrderBy(r => r.Leaving).ToList())
            BoxNative.Raise(room.Window);
        _view?.KeepToolWindowsInFront(true);   // 設定の窓は、上げた部屋よりさらに上
    }

    private void Lower()
    {
        if (!_raised)
            return;
        _raised = false;
        var front = BoxNative.GetForegroundWindow();
        var ownDialog = front != _view?.Handle && BoxNative.ProcessOf(front) == Environment.ProcessId && !BoxNative.IsTopmost(front);
        foreach (var room in _layout.Rooms.Where(r => r is { IsUp: true, Fullscreen: false, Leaving: false }))
        {
            if (ownDialog)
                BoxNative.Lower(room.Window, below: front);   // 箱が出した確認を部屋で隠さない（最前面からも外れる）
            else
                BoxNative.Lower(room.Window);
        }
    }

    private BoxRoom? RoomAt(IntPtr window)
    {
        if (window == IntPtr.Zero)
            return null;
        var process = BoxNative.ProcessOf(window);
        return _layout.Rooms.FirstOrDefault(r => r.IsUp && r.ProcessId == process);
    }

    private void OnForeground(IntPtr window)
    {
        if (_view is not { } view || _closing)
            return;
        if (BoxNative.IsTaskView(window) != _overview)
        {
            _overview = !_overview;
            Veil();
        }
        var own = BoxNative.ProcessOf(window) == Environment.ProcessId;
        var room = RoomAt(window);
        if (own || room is not null)
            _inUse = true;
        else if (!_overview && !BoxNative.IsShell(window))
            _inUse = false;
        view.KeepToolWindowsInFront(own || room is not null);
        if (window == view.Handle)
            return;   // 箱そのものは WndProc（OnActivated）が受ける
        if (room is null)
        {
            Lower();   // 箱のダイアログか、よそのアプリ
            if (own)
            {
                Order();
                // 並べ替えで箱と一緒に部屋の後ろへ連れて行かれるので、最後に上げる（フォルダー選択が隠れて操作できなくなった）。
                BoxNative.Raise(window);
                _ownDialogs.Add(window);
            }
            else
            {
                foreach (var dialog in _ownDialogs)
                    BoxNative.PutBelow(dialog, window);   // よそのアプリの上には残らない
                _ownDialogs.Clear();
            }
            return;
        }
        if (room.Leaving || room.Quiet && room != Active && !BoxNative.AnyButtonDown)
        {
            GiveForegroundSoon();
            return;
        }
        room.Quiet = false;
        BoxNative.Flash(view.Handle, on: false);
        room.LastActiveUtc = DateTime.UtcNow;
        if (BoxNative.RootOwner(window) != room.Window && !room.Visible)
            return;   // 隠れている部屋の別窓が前に来ただけ
        if (room != Active)
        {
            _layout.Select(room);
            Changed();
            Place();
        }
        if (_giving || view.HoldsForeground)
            return;
        Lower();
        Order();
    }

    /// <summary>部屋はタスクバーに出さない種類の窓で、Windows はそれをどの仮想デスクトップにも、タスクビューのどのデスクトップの
    /// 見本にも出す。その間は部屋を覆う（<see cref="BoxOps.Veil"/>）。箱の面の写し（<see cref="BoxMirror"/>）は覆っても映るので、
    /// Loomo のあるデスクトップでは見た目が変わらない。</summary>
    private void Veil()
    {
        foreach (var room in _layout.Rooms.Where(r => r is { IsUp: true, Veiling: false }).ToList())
            _ = VeilAsync(room);
    }

    /// <summary>1 つずつ返事を待って頼む（続けて送ると順が入れ替わり、覆ったまま残りうる）。</summary>
    private async Task VeilAsync(BoxRoom room)
    {
        room.Veiling = true;
        while (room.IsUp && (_away || _overview) is var on && room.Veiled != on)
        {
            if (await room.AskAsync(BoxOps.Veil, on ? "on" : "off") is { Ok: true })
                room.Veiled = on;
            else
                await Task.Delay(200);
        }
        room.Veiling = false;
    }

    /// <summary>箱が、見ている仮想デスクトップから外れた・戻った。</summary>
    private void OnCloak(IntPtr window, int id)
    {
        if (id != 0 || _view is not { } view || window != view.Handle || _closing)
            return;
        var away = BoxNative.IsOnOtherDesktop(window);
        if (away == _away)
            return;
        _away = away;
        var front = BoxNative.GetForegroundWindow();
        if (away)
            _leftFromHere = _inUse;
        Veil();
        // Windows は戻ったデスクトップで最後に使っていた窓を前面にするが、部屋はその勘定に入らず、タスクバーが前面になる。
        if (!away && (front == view.Handle || _leftFromHere && BoxNative.IsShell(front)))
            GiveForeground();
    }

    /// <summary>選んでいる部屋で探せるか（ワークスペースを開いて、動いている）。</summary>
    public bool CanSearch => Active is { IsUp: true, Folder: not null };

    public async Task<bool> OpenWorkItemAsync(WorkItemOrder order)
        => Active is { } room && await room.AskAsync(BoxOps.WorkItem, BoxOps.Write(order)) is { Ok: true };

    /// <summary>選んでいる部屋の検索の画面を開いて探す。部屋が受け取れば true。</summary>
    public async Task<bool> SearchAsync(string text)
        => Active is { } room && await room.AskAsync(BoxOps.Search, SearchFor(room, text)) is { Ok: true };

    /// <summary>選んでいる部屋の検索の画面を開く・閉じる。</summary>
    public Task<bool> ToggleSearchAsync() => SearchAsync("");

    /// <summary>打っている途中の語の候補。部屋が答えなければ null。</summary>
    public async Task<IReadOnlyList<SearchSuggestion>?> SuggestAsync(string text)
        => Active is { } room && await room.AskAsync(BoxOps.Suggest, SearchFor(room, text)) is { Ok: true } reply
            ? BoxOps.Read<SearchSuggestion[]>(reply.Payload)
            : null;

    public void StopSuggesting() => Active?.Tell(BoxOps.Suggest, BoxOps.Write(new RoomSearch("", null)));

    /// <summary>候補を開く。ほかのワークスペースのものなら、そのタブへ移る。</summary>
    public Task OpenSuggestionAsync(SearchSuggestion item)
        => (item.Workspace ?? Active?.Folder) is { } folder
            ? OpenInAsync(folder, item.IsFile
                ? new ExternalOpenRequest(folder, [item.Path], [])
                : new ExternalOpenRequest(folder, [], [], [new ExternalOpenLocation(item.Path, item.Line, item.Column)]))
            : Task.CompletedTask;

    private string SearchFor(BoxRoom room, string text, RoomSearchAsk ask = RoomSearchAsk.Toggle)
        => BoxOps.Write(new RoomSearch(text, BoxSearchPlaces.Resolve(_searchIn, room.Folder, SearchTargets()), ask));

    private void SendSearchPlace()
    {
        if (Active is { } room)
            room.Tell(BoxOps.Search, SearchFor(room, "", RoomSearchAsk.Place));
    }

    /// <summary>帯の検索欄で探す場所（<see cref="BoxSearchPlaces"/>）。次に開いたときも同じ。</summary>
    private string? _searchIn;

    public string SearchPlaceLabel => BoxSearchPlaces.Label(_searchIn, SearchTargets());

    /// <summary>選べる場所。開く直前に呼ぶ（ほかの Loomo で増えたワークスペースと、消えたフォルダーを取り込む）。</summary>
    public IReadOnlyList<BoxSearchChoice> SearchChoices()
    {
        _workspaces?.Refresh();
        return BoxSearchPlaces.Choices(_searchIn, SearchTargets());
    }

    public void SearchIn(string? value)
    {
        _searchIn = value;
        Save();
        SendSearchPlace();
        _view?.Refresh();
    }

    /// <summary>探せるワークスペース：選んでいるもの、開いているほかのもの、残りは最近使った順。フォルダーが無くなったものは除く。</summary>
    private List<SearchTarget> SearchTargets()
    {
        var up = _layout.Rooms.Where(r => r is { IsUp: true, Report.WorkspaceId: not null }).ToList();
        BoxRoom? Room(Guid id) => up.FirstOrDefault(r => r.Report.WorkspaceId == id);
        return (_workspaces?.Workspaces ?? [])
            .Where(w => !w.IsMissing && !string.IsNullOrWhiteSpace(w.RootPath))
            .OrderByDescending(w => Room(w.Id) is { } room ? room == Active ? 2 : 1 : 0)
            .ThenByDescending(w => w.LastUsedUtc)
            .Select(w => new SearchTarget(w.Label, w.RootPath,
                Room(w.Id) is { Report.Folders: { Length: > 0 } open } ? open : [.. w.Folders.Select(f => f.Path)]))
            .ToList();
    }

    /// <summary>そのワークスペースのタブへ移って（開いていなければ新しいタブで）、頼まれたものを開く。</summary>
    private async Task OpenInAsync(string folder, ExternalOpenRequest request)
    {
        if (_layout.Rooms.FirstOrDefault(r => !r.HasEnded && FilePathRelations.AreEqual(r.Folder, folder)) is not { } room)
        {
            // ほかの Loomo の窓で開いているなら、2 つ目を開かずそちらへ渡す。
            var elsewhere = (await InstanceRelayClient.ProbeAsync()).FirstOrDefault(i => i.Folders.Any(f => FilePathRelations.AreEqual(f, folder)));
            if (elsewhere is not null && await InstanceRelayClient.OpenAsync(elsewhere.ProcessId, request))
                return;
            if (Directory.Exists(folder))
                OpenFolder(folder, request);
            else
                _view?.ShowError($"フォルダーが見つからないため、開けませんでした。\n{folder}");
            return;
        }
        Select(room);
        await WaitUpAsync(room);   // まだ支度中のタブ
        if (room is { IsUp: true, HasEnded: false })
            _ = InstanceRelayClient.OpenAsync(room.ProcessId, request);
    }

    /// <summary>箱の窓が前面になる・押された。</summary>
    public void OnActivated()
    {
        if (_closing)
            return;
        Raise();
        GiveForegroundSoon();
    }

    public void OnSizing(bool on)
    {
        _sizing = on;
        if (!on)
            GiveForegroundSoon();
    }

    /// <summary>押している間に前面を渡すと、Windows の「窓を動かす」処理が途中で壊れて箱が動かない・前面に居座る（実測）。</summary>
    private async Task WhenReleasedAsync()
    {
        while (_sizing || BoxNative.AnyButtonDown)
            await Task.Delay(15);
        await _dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);   // 帯のボタンが押下を処理し終えてから
    }

    /// <summary>帯を押し終えたら前面を部屋へ渡す。箱がメニューや確認を出している間は渡さない（閉じたらまた呼ばれる）。</summary>
    public async void GiveForegroundSoon()
    {
        if (_giving || _closing)
            return;
        _giving = true;
        await WhenReleasedAsync();
        _giving = false;
        if (_view is not { } view || _closing || view.HoldsForeground)
            return;
        var front = BoxNative.GetForegroundWindow();
        if (front == view.Handle || RoomAt(front) is { } room && room != Active)
            GiveForeground();
        // 渡せなかったら部屋を下ろさない。前面の箱が部屋を覆い、もう前面なので押しても「前面になった」が来ず、直るきっかけが無い。
        if (BoxNative.GetForegroundWindow() == view.Handle)
        {
            if (!view.IsMinimized && Stacked.Any())
                Trace("box-keeps-front");
        }
        else
        {
            Lower();
            Order();
        }
        await Task.Delay(150);   // 出し入れ・重なりは部屋の側で済むので、落ち着いてからもう一度並べる
        if (!_raised && !view.HoldsForeground)
            Order();
    }

    private void GiveForeground()
    {
        // 選んでいる部屋が落ちて窓が無ければ、隣に見えている部屋へ渡す（箱が前面のままだと、その部屋を覆う）。
        if (_away || _view is not { IsMinimized: false }
            || (Active is { Visible: true, IsUp: true } active ? active : Stacked.FirstOrDefault()) is not { } room)
            return;
        BoxNative.SetForegroundWindow(room.Window);
        Order();
    }
}
