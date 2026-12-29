using System.Collections.Concurrent;
using sk0ya.Loomo.Core.Pty;
using Terminal.Buffer;
using Terminal.Sessions;

namespace sk0ya.Loomo.Pty.Host;

/// <summary>
/// 生きているシェル1つ：ConPTY と、その出力を食べ続ける画面モデル。
///
/// <para>画面モデル（<see cref="HeadlessTerminal"/>）は WPF の値型を使い、スレッド安全でもないので、
/// 触るのは<b>このセッション専用のスレッド1本だけ</b>にする。出力の取り込み・繋ぎ替え・リサイズを全部
/// そこへ並べるので、「スナップショットを撮る」と「以後の出力を流し始める」の間に出力が割り込まない。</para>
///
/// <para>誰も繋がっていない間の問い合わせ（DSR・DA など）には画面モデルが答える。繋がっている間は
/// 本体の端末が答えるので黙る——二重に答えるとシェルに余計な入力が入る。</para>
/// </summary>
internal sealed class HostSession
{
    private readonly ConPtySession _pty;
    private readonly HeadlessTerminal _screen;
    private readonly BlockingCollection<Action> _work = new();
    private readonly Action<HostSession> _ended;
    private ClientConnection? _client;
    private ClientConnection? _owner;
    private int _exitCode = -1;
    private int _finished;
    private volatile bool _killRequested;
    private volatile bool _keepScreen;
    private readonly string? _archiveDirectory;
    private readonly string? _restoreDirectory;

    private HostSession(PtyProtocol.Request request, Action<HostSession> ended, string? archiveDirectory, string? restoreDirectory)
    {
        _archiveDirectory = archiveDirectory;
        _restoreDirectory = restoreDirectory;
        Id = request.SessionId;
        WorkspaceId = request.WorkspaceId;
        CreatedUtc = DateTime.UtcNow;
        WorkingDirectory = request.WorkingDirectory;
        _ended = ended;
        short columns = Math.Max(request.Columns, (short)20);
        short rows = Math.Max(request.Rows, (short)5);
        _screen = new HeadlessTerminal(columns, rows, request.ScrollbackLimit > 0 ? request.ScrollbackLimit : 10000);
        _screen.ResponseGenerated += OnScreenResponse;
        ReplaySavedScreen();
        _pty = new ConPtySession(columns, rows, request.CommandLine!, request.WorkingDirectory, request.Environment);
        _pty.OutputReceived += (_, text) => Post(() => OnOutput(text));
        _pty.Exited += (_, code) => Post(() => Finish(code));
        new Thread(WorkLoop) { IsBackground = true, Name = $"PtyHostSession {Id:N}" }.Start();
        _pty.Start();
    }

    public Guid Id { get; }
    public Guid? WorkspaceId { get; }
    public DateTime CreatedUtc { get; }
    public volatile string? Title;
    public volatile string? WorkingDirectory;
    public bool Attached => Volatile.Read(ref _owner) is not null;
    /// <summary>ConPTY の上で動いているシェルの PID（起動前・失敗なら 0）。</summary>
    public int ShellProcessId => _pty.ProcessId;
    /// <summary>シェルがこのセッションだけの kill-on-close ジョブに入れたか（ログに残すため）。</summary>
    public bool OwnsProcessTree => _pty.OwnsProcessTree;
    /// <summary>終わった、または殺すよう頼まれた（殺しは画面モデルのスレッドで後から起きるが、同じ ID で
    /// 作り直しに来た Open にはもう渡さない）。</summary>
    public bool HasFinished => _killRequested || Volatile.Read(ref _finished) != 0;

    public static HostSession Start(PtyProtocol.Request request, Action<HostSession> ended, string? archiveDirectory = null,
        string? restoreDirectory = null)
    {
        if (string.IsNullOrWhiteSpace(request.CommandLine))
            throw new ArgumentException("起動コマンド行がありません。");
        return new HostSession(request, ended, archiveDirectory, restoreDirectory);
    }

    /// <summary>
    /// 前回 Loomo が全部終わったときに残したこのタブの画面（§34.13）があれば、シェルを起こす前に画面モデルへ流し、
    /// 区切りの 1 行を足す。付け直しの最初に送る VT の列（<see cref="Attach"/>）がこれを含むので、タブには前回の画面の下に
    /// 新しいシェルが出る。残した列は再生の括弧で始まるので、中のコマンドの区切りの印は「いま起きたこと」として数えない。
    /// 画面モデルのスレッドはまだ動いていない（コンストラクターの中）ので、ここで触ってよい。
    /// </summary>
    private void ReplaySavedScreen()
    {
        if (_restoreDirectory is null)
            return;
        try
        {
            if (TerminalScreenRestore.Take(_restoreDirectory, Id) is not { } saved)
                return;
            _screen.Process(saved.Screen);
            _screen.Process(TerminalScreenRestore.Divider(saved.ClosedUtc));
        }
        catch (Exception ex)
        {
            HostLog.Write($"前回の画面を戻せなかった {Id:N}: {ex.Message}");
        }
    }

    public PtyProtocol.SessionInfo Describe() =>
        new(Id, WorkspaceId, Title, WorkingDirectory, CreatedUtc, Attached, ParkedUntilUtc);

    /// <summary>閉じたタブとして預かっている期限（§24.41）。開き直されたら消える。</summary>
    public DateTime? ParkedUntilUtc
    {
        get { lock (_parkGate) return _parkedUntilUtc; }
        set { lock (_parkGate) _parkedUntilUtc = value; }
    }

    private readonly object _parkGate = new();
    private DateTime? _parkedUntilUtc;

    /// <summary>
    /// このシェルを <paramref name="client"/> の持ち物にする。先勝ち：もう誰かが繋がっていれば false で、
    /// 後から来た方には渡さない（奪うと先の Loomo の画面が黙って止まる）。持ち主の接続が切れれば
    /// <see cref="Detach"/> で空くので、落ちた Loomo の再起動は普通に繋がる。
    /// </summary>
    public bool TryClaim(ClientConnection client) =>
        Interlocked.CompareExchange(ref _owner, client, null) is null;

    /// <summary>
    /// 持ち主（<see cref="TryClaim"/> 済み）を繋ぐ。今の大きさに合わせてから画面を VT 列に組み直して
    /// 最初の出力として渡し、以後の出力をその後ろへ流す。
    /// </summary>
    public void Attach(ClientConnection client, short columns, short rows)
    {
        // Open が見てから TryClaim までの間にシェルが終わっていたら、Attach はもう並ばない。
        // 黙って捨てると本体は応答だけ受けて何も流れてこない空のタブになるので、終わったと伝える。
        if (!Post(() => AttachOnThread(client, columns, rows)))
        {
            client.SendExited(_exitCode);
            client.Close();
        }
    }

    private void AttachOnThread(ClientConnection client, short columns, short rows)
    {
        if (!ReferenceEquals(Volatile.Read(ref _owner), client))
            return;
        _client = client;
        ResizeOnThread(columns, rows);
        client.SendOutput(_screen.CreateVtSnapshot());
        if (Volatile.Read(ref _finished) != 0)
            client.SendExited(_exitCode);
    }

    public void Detach(ClientConnection client)
    {
        // 持ち主の席はすぐ空ける（再起動した Loomo が待たされない）。出力の流し先は画面モデルのスレッドで外す。
        Interlocked.CompareExchange(ref _owner, null, client);
        Post(() =>
        {
            if (ReferenceEquals(_client, client))
                _client = null;
        });
    }

    public void Write(byte[] input)
    {
        try
        {
            _pty.Write(input);
        }
        catch (ObjectDisposedException)
        {
        }
        catch (Exception ex)
        {
            HostLog.Write($"入力に失敗 {Id:N}: {ex.Message}");
        }
    }

    /// <summary>
    /// 大きさを変える。縁を引きずると 1 歩ごとに届くので、画面モデルのスレッドが追いついていない間に次の大きさが来ていたら
    /// 途中の大きさは飛ばす——ConPTY は大きさが変わるたびに画面を描き直して送るので、もう使わない大きさの描き直しが
    /// 本体に溜まり、手を止めた後も遅れて流れ続ける。最後に届いた大きさは必ず適用する。
    /// </summary>
    public void Resize(short columns, short rows)
    {
        int request = Interlocked.Increment(ref _resizeRequest);
        Post(() =>
        {
            if (request == Volatile.Read(ref _resizeRequest))
                ResizeOnThread(columns, rows);
        });
    }

    private int _resizeRequest;

    /// <summary>隠しコンソールウィンドウの持ち主を、Loomo でこのタブを映しているウィンドウにする（端末から出たダイアログを手前に）。
    /// HWND はプロセスをまたいで有効。繋ぎ直し・切り離しのたびに本体が送り直す。</summary>
    public void SetOwnerWindow(IntPtr ownerWindow) => Post(() => _pty.SetOwnerWindow(ownerWindow));

    /// <summary>
    /// 画面（スクロールバック込み）を語で探す（§24.67・大文字小文字は区別しない）。画面モデルはこのセッションのスレッドでしか触れないので、
    /// そこへ頼んで最大 2 秒待つ。終わったセッション・待ち切れなかったときは空。
    /// </summary>
    public IReadOnlyList<PtyProtocol.SearchMatch> Search(string query, int limit)
    {
        var done = new ManualResetEventSlim();
        IReadOnlyList<PtyProtocol.SearchMatch> result = Array.Empty<PtyProtocol.SearchMatch>();
        if (!Post(() =>
            {
                try { result = TerminalScreenSearch.Find(Id, _screen.CreatePlainTextSnapshot(), query, limit); }
                finally { done.Set(); }
            }))
            return result;
        return done.Wait(TimeSpan.FromSeconds(2)) ? result : Array.Empty<PtyProtocol.SearchMatch>();
    }

    /// <summary>
    /// 画面の末尾の <paramref name="lines"/> 行を文字で返す（§24.108・タブを切り替えずに覗く）。<see cref="Search"/> と同じく、
    /// 画面モデルはこのセッションのスレッドでしか触れないので、そこへ頼んで最大 2 秒待つ。終わったセッション・待ち切れなかったときは null。
    /// </summary>
    public string? Tail(int lines)
    {
        var done = new ManualResetEventSlim();
        string? result = null;
        if (!Post(() =>
            {
                try { result = TerminalScreenTail.Last(_screen.CreatePlainTextSnapshot(), lines); }
                finally { done.Set(); }
            }))
            return null;
        return done.Wait(TimeSpan.FromSeconds(2)) ? result : null;
    }

    /// <summary>本体がタブを閉じた・作り直した。シェルごと殺す。<paramref name="keepScreen"/> は最後の Loomo が正常に
    /// 終わって全部殺すとき（§34.13）：次の起動で同じタブに戻せるよう、画面を VT のまま残す。</summary>
    public void Kill(bool keepScreen = false)
    {
        _keepScreen |= keepScreen;
        _killRequested = true;
        Post(() => Finish(-1));
    }

    private void OnOutput(string text)
    {
        _screen.Process(text);
        _client?.SendOutput(text);
        Title = _screen.WindowTitle;
        if (_screen.CurrentDirectory is { } directory)
            WorkingDirectory = directory;
    }

    private void OnScreenResponse(object? sender, string text)
    {
        // 画面モデルのスレッドで呼ばれる（Process の中）。繋がっているなら本体が答える。
        if (_client is null)
            Write(System.Text.Encoding.UTF8.GetBytes(text));
    }

    private void ResizeOnThread(short columns, short rows)
    {
        if (columns <= 0 || rows <= 0 || (columns == _screen.Columns && rows == _screen.Rows))
            return;
        _screen.Resize(columns, rows);
        try
        {
            _pty.Resize(columns, rows);
        }
        catch (Exception ex)
        {
            HostLog.Write($"リサイズに失敗 {Id:N}: {ex.Message}");
        }
    }

    private void Finish(int exitCode)
    {
        if (Interlocked.Exchange(ref _finished, 1) != 0)
            return;
        _exitCode = exitCode;
        Archive();
        if (_keepScreen)
            KeepScreen();
        _client?.SendExited(exitCode);
        _client?.Close();
        _client = null;
        Volatile.Write(ref _owner, null);
        _ended(this);
        _work.CompleteAdding();
        // ConPTY の破棄は出力の読み取り側と待ち合うことがあるので、画面モデルのスレッドを塞がない。
        ThreadPool.UnsafeQueueUserWorkItem(_ =>
        {
            try { _pty.Dispose(); }
            catch (Exception ex) { HostLog.Write($"破棄に失敗 {Id:N}: {ex.Message}"); }
        }, null);
    }

    /// <summary>
    /// 終わるセッションの画面を書庫へ書く（§24.72）。閉じたタブ（Kill）・預かりの期限切れ・Loomo の正常終了（全部殺す）・
    /// シェル自身の終了のどれでも書く——どれも、この画面はもう端末では戻らない。画面モデルを触るのでこのスレッド（Finish の中）でやる。
    /// 書けなくてもセッションの後始末は止めない。
    /// </summary>
    private void Archive()
    {
        if (_archiveDirectory is null)
            return;
        try
        {
            TerminalArchive.Write(_archiveDirectory, Id, WorkspaceId, Title, WorkingDirectory,
                _screen.CreatePlainTextSnapshot(), DateTime.UtcNow);
        }
        catch (Exception ex)
        {
            HostLog.Write($"画面を書庫へ残せなかった {Id:N}: {ex.Message}");
        }
    }

    /// <summary>
    /// 次の起動でこのタブへ戻す画面を残す（§34.13）。撮る前に片付けを流す——代替画面から出て、モード・プログラムの申告・題を戻す
    /// （<see cref="TerminalScreenRestore.CleanupBeforeSnapshot"/>）。シェルはもう終わるので、画面モデルを汚してもかまわない。
    /// </summary>
    private void KeepScreen()
    {
        if (_restoreDirectory is null)
            return;
        try
        {
            _screen.Process(TerminalScreenRestore.CleanupBeforeSnapshot);
            TerminalScreenRestore.Write(_restoreDirectory, Id, WorkspaceId, _screen.CreateVtSnapshot(), DateTime.UtcNow);
        }
        catch (Exception ex)
        {
            HostLog.Write($"画面を次の起動へ残せなかった {Id:N}: {ex.Message}");
        }
    }

    private bool Post(Action action)
    {
        try
        {
            _work.Add(action);
            return true;
        }
        catch (InvalidOperationException)
        {
            // もう終わった。
            return false;
        }
    }

    private void WorkLoop()
    {
        foreach (var action in _work.GetConsumingEnumerable())
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                HostLog.Write($"セッション処理で例外 {Id:N}: {ex}");
            }
        }
    }
}
