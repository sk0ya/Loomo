using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using sk0ya.Loomo.Core.Pty;
using Terminal.Sessions;

namespace sk0ya.Loomo.Services.Terminal;

/// <summary>
/// 端末の常駐ホスト（<c>sk0ya.Loomo.Pty.Host</c>）の窓口（設計 §34）。必要になったときにホストを起こし、
/// セッションの作成・再接続・一覧・削除をパイプ越しに頼む。
///
/// <para>ホストは本体の <c>bin\ptyhost\</c> から直接は起こさない。常駐して DLL を掴み続けるので、
/// 以後のビルドが全部落ちる。<c>%LOCALAPPDATA%\Loomo\ptyhost\&lt;内容ハッシュ&gt;\</c> へ写してから起こす
/// （§34.5）。版の違うホストがセッションを抱えて生きていても、パイプ名の版が同じならそちらに繋ぐ。</para>
/// </summary>
public sealed class PtyHostClient
{
    private const string HostExecutableName = "sk0ya.Loomo.Pty.Host.exe";
    private static readonly TimeSpan OpenTimeout = TimeSpan.FromSeconds(10);

    private readonly string _pipeName;
    private readonly string _bundledDirectory;
    private readonly string _installRoot;
    private readonly object _launchGate = new();

    public PtyHostClient()
        : this(
            PtyProtocol.PipeName(),
            Path.Combine(AppContext.BaseDirectory, "ptyhost"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Loomo", "ptyhost"))
    {
    }

    internal PtyHostClient(string pipeName, string bundledDirectory, string installRoot)
    {
        _pipeName = pipeName;
        _bundledDirectory = bundledDirectory;
        _installRoot = installRoot;
    }

    /// <summary>ホスト一式が同梱されているか（無ければ常駐はせず、ビューは自前の ConPTY を使う）。</summary>
    public bool IsAvailable => File.Exists(Path.Combine(_bundledDirectory, HostExecutableName));

    /// <summary>
    /// <paramref name="sessionId"/> のシェルに繋ぐ。ホストに生きていればそれに、無ければ作って繋ぐ。
    /// 端末ビューのバックグラウンドスレッドから呼ばれる（<c>TerminalTabView.SessionFactory</c>）。
    /// </summary>
    public RemotePtySession OpenSession(Guid sessionId, Guid? workspaceId, TerminalSessionRequest request)
    {
        var pipe = Connect(launchIfMissing: true, OpenTimeout)
            ?? throw new InvalidOperationException("端末の常駐ホストに接続できませんでした。");
        try
        {
            var environment = request.EnvironmentVariables.ToDictionary(
                pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);
            PtyProtocol.WriteJson(pipe, PtyProtocol.FrameType.Request, new PtyProtocol.Request(
                PtyProtocol.Operation.Open, sessionId, workspaceId, request.LaunchCommandLine,
                request.WorkingDirectory, request.Columns, request.Rows, request.ScrollbackLimit, environment,
                Environment.ProcessId));
            var response = ReadResponse(pipe);
            if (response.InUse)
                throw new PtySessionInUseException(sessionId);
            var trace = TerminalTraceLog.Current;
            trace?.Tab(sessionId, response.Created ? "shell-new" : "shell-kept");
            return new RemotePtySession(pipe, response.Created, response.ShellProcessId,
                trace is null ? null : new TerminalInputTrace(sessionId, trace));
        }
        catch
        {
            pipe.Dispose();
            throw;
        }
    }

    /// <summary>ホストが抱えているセッション。ホストが起きていなければ空（一覧のためだけに起こさない）。</summary>
    public Task<IReadOnlyList<PtyProtocol.SessionInfo>> ListAsync() => Task.Run<IReadOnlyList<PtyProtocol.SessionInfo>>(() =>
        Ask(new PtyProtocol.Request(PtyProtocol.Operation.List))?.Sessions ?? new List<PtyProtocol.SessionInfo>());

    /// <summary>
    /// ホストが抱えているセッション。ホストが動いていなければ空、動いているのに答えなければ null（分からない）。
    /// 復元できるタブを決めるのに使う——「分からない」を「無い」と取り違えるとタブを全部消してしまう。
    /// </summary>
    public Task<IReadOnlyList<PtyProtocol.SessionInfo>?> TryListAsync() => Task.Run<IReadOnlyList<PtyProtocol.SessionInfo>?>(() =>
    {
        if (!IsHostRunning())
            return new List<PtyProtocol.SessionInfo>();
        return Ask(new PtyProtocol.Request(PtyProtocol.Operation.List))?.Sessions;
    });

    /// <summary>
    /// この Loomo が正常に終わることをホストへ伝える。ほかに生きている Loomo がいなければ、ホストはシェルを全部殺して
    /// 終わる（落ちたときは伝わらないので、シェルは残って次の起動で戻る）。終了処理から呼ぶので同期で、長く待たない。
    /// </summary>
    public void Leave()
    {
        if (!IsHostRunning())
            return;

        // ホストの PID は先に聞いておく（Leave の後は、ホストが終わればもう繋げない）。
        int? hostProcessId = HostProcessId();
        // 届かないと、ホストは画面を残さないまま下で止められる（§34.13）。混んでいるときに取りこぼさないよう、繋がるまで長めに待つ。
        Ask(new PtyProtocol.Request(PtyProtocol.Operation.Leave), TimeSpan.FromSeconds(3), connectTimeout: TimeSpan.FromSeconds(3));

        // 「最後の Loomo の正常終了でホストが終わる」はホストの判断だけに任せない。ホストが「ほかの Loomo が生きている」と
        // 取り違えて残ると（落ちた Loomo の PID を別のプロセスが再利用していた——実際に4日間居座った、2026-11-06）、
        // 誰も止められず古い版のホストが使われ続ける。この Loomo が最後なら、終わらないホストはこちらで止める
        // （シェルは ConPTY の kill-on-close で一緒に終わる）。既に動いている古い版のホストにも効くのはこちら側だけ。
        if (hostProcessId is { } hostId && hostId != Environment.ProcessId && !OtherLoomoAlive())
            StopHostIfStillRunning(hostId, TimeSpan.FromSeconds(2));
    }

    /// <summary>パイプの向こうのホストのプロセス ID。繋げなければ null。</summary>
    private int? HostProcessId()
    {
        try
        {
            using var pipe = Connect(launchIfMissing: false, TimeSpan.FromMilliseconds(500));
            if (pipe is null)
                return null;
            return GetNamedPipeServerProcessId(pipe.SafePipeHandle, out uint id) ? (int)id : null;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>同じ Windows セッションに、この Loomo と同じ実行ファイル名のプロセスがほかにいるか（ホストの判定と同じ物差し）。</summary>
    private static bool OtherLoomoAlive()
    {
        using var self = System.Diagnostics.Process.GetCurrentProcess();
        var others = System.Diagnostics.Process.GetProcessesByName(self.ProcessName);
        try
        {
            return others.Any(p => p.Id != self.Id && p.SessionId == self.SessionId);
        }
        finally
        {
            foreach (var p in others)
                p.Dispose();
        }
    }

    private static void StopHostIfStillRunning(int hostProcessId, TimeSpan grace)
    {
        try
        {
            using var host = System.Diagnostics.Process.GetProcessById(hostProcessId);
            // PID の取り違えを避ける：ホストの実行ファイルであることを確かめてから止める。
            if (!string.Equals(host.ProcessName + ".exe", HostExecutableName, StringComparison.OrdinalIgnoreCase))
                return;
            if (host.WaitForExit(grace))
                return;
            host.Kill();
            host.WaitForExit(grace);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception)
        {
            // もういない・止められない。終了処理なので何もしない。
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeServerProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe, out uint serverProcessId);

    /// <summary>ホストが握っているミューテックスで在否を見る。パイプへの接続と違って待たない。</summary>
    private bool IsHostRunning()
    {
        if (!Mutex.TryOpenExisting(PtyProtocol.HostMutexName(_pipeName), out var mutex))
            return false;
        mutex.Dispose();
        return true;
    }

    /// <summary>
    /// ホストに頼んで、セッションの画面を語で探す（§24.67・まだ表示していないタブ用）。ホストが動いていない・古くて知らない・
    /// 答えが遅いときは空——検索の添え物なので、待たせない（2 秒で切る）。
    /// </summary>
    public Task<IReadOnlyList<PtyProtocol.SearchMatch>> SearchAsync(string query, IReadOnlyList<Guid> sessionIds) =>
        Task.Run<IReadOnlyList<PtyProtocol.SearchMatch>>(() =>
        {
            if (sessionIds.Count == 0 || string.IsNullOrWhiteSpace(query) || !IsHostRunning())
                return Array.Empty<PtyProtocol.SearchMatch>();
            return Ask(new PtyProtocol.Request(PtyProtocol.Operation.Search, Query: query, SessionIds: sessionIds.ToList()),
                TimeSpan.FromSeconds(2))?.Matches ?? new List<PtyProtocol.SearchMatch>();
        });

    /// <summary>
    /// ホストに頼んで、セッションの画面の末尾 <paramref name="lines"/> 行を文字で受け取る（§24.108・タブを切り替えずに覗く）。
    /// ホストが動いていない・古くて知らない・答えが遅い（2 秒）・セッションが無いときは null。
    /// </summary>
    public Task<string?> TailAsync(Guid sessionId, int lines) =>
        Task.Run(() =>
        {
            if (!IsHostRunning())
                return null;
            return Ask(new PtyProtocol.Request(PtyProtocol.Operation.Tail, sessionId, LineCount: lines),
                TimeSpan.FromSeconds(2))?.ScreenText;
        });

    public Task KillAsync(Guid sessionId) =>
        Task.Run(() => Ask(new PtyProtocol.Request(PtyProtocol.Operation.Kill, sessionId)));

    /// <summary>ワークスペースを消したら、そこのシェルも残さない。</summary>
    public Task KillWorkspaceAsync(Guid workspaceId) =>
        Task.Run(() => Ask(new PtyProtocol.Request(PtyProtocol.Operation.KillWorkspace, WorkspaceId: workspaceId)));

    private PtyProtocol.Response? Ask(PtyProtocol.Request request, TimeSpan? responseTimeout = null, TimeSpan? connectTimeout = null)
    {
        try
        {
            using var pipe = Connect(launchIfMissing: false, connectTimeout ?? TimeSpan.FromMilliseconds(500));
            if (pipe is null)
                return null;
            PtyProtocol.WriteJson(pipe, PtyProtocol.FrameType.Request, request with { ClientProcessId = Environment.ProcessId });
            if (responseTimeout is not { } timeout)
                return ReadResponse(pipe);
            var read = Task.Run(() => ReadResponse(pipe));
            return read.Wait(timeout) ? read.Result : null;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or InvalidDataException or TimeoutException)
        {
            return null;
        }
        catch (AggregateException ex) when (ex.InnerException is IOException or InvalidOperationException or InvalidDataException)
        {
            return null;
        }
    }

    private static PtyProtocol.Response ReadResponse(Stream pipe)
    {
        var frame = PtyProtocol.ReadFrame(pipe)
            ?? throw new IOException("端末の常駐ホストが応答せずに切断しました。");
        return frame.Type switch
        {
            PtyProtocol.FrameType.Response => PtyProtocol.ReadJson<PtyProtocol.Response>(frame.Payload),
            PtyProtocol.FrameType.Error => throw new InvalidOperationException(Encoding.UTF8.GetString(frame.Payload)),
            _ => throw new InvalidDataException($"想定外の応答です: {frame.Type}"),
        };
    }

    /// <summary>
    /// ホストが動いていなければ、いま起こしておく（繋ぎはしない）。Loomo の起動時に裏で呼ぶ——ホストの起動
    /// （.NET のプロセス 1 本ぶん）を WPF の初期化と並べ、最初のターミナルがそれを待たないようにする。
    /// 同梱されていない・起こせないときは何もしない（タブを開いたときに改めて起こそうとする）。
    /// </summary>
    public void EnsureHostStarted()
    {
        if (!IsAvailable || IsHostRunning())
            return;
        try
        {
            lock (_launchGate)
            {
                if (!IsHostRunning())
                    LaunchHost();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception)
        {
            System.Diagnostics.Trace.WriteLine($"端末の常駐ホストを先に起こせませんでした: {ex.Message}");
        }
    }

    private NamedPipeClientStream? Connect(bool launchIfMissing, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        // ホストが居ないと分かっているなら、パイプへの接続は試さない。パイプが無いと Connect は待ち時間いっぱい
        // 粘るので、居ないホストに 0.3 秒＋0.1 秒を捨ててから起こしていた。居るか（起動の途中か）はミューテックスで分かる。
        if (IsHostRunning() && TryConnect(TimeSpan.FromMilliseconds(300)) is { } first)
            return first;
        if (!launchIfMissing)
        {
            // 居るのに繋がらないのは、前の接続を受けた直後で次の受け口がまだ無いとき。待ち時間いっぱいまで試す。
            while (DateTime.UtcNow < deadline && IsHostRunning())
            {
                if (TryConnect(TimeSpan.FromMilliseconds(100)) is { } late)
                    return late;
                Thread.Sleep(20);
            }
            return null;
        }

        lock (_launchGate)
        {
            // 待っている間に別のタブ（か起動時の先起こし）が起こしているかもしれない。起動の途中でまだパイプが
            // 無いなら、もう一つ起こしても先のミューテックスに負けて終わるだけなので、下で出来上がりを待つ。
            if (IsHostRunning())
            {
                if (TryConnect(TimeSpan.FromMilliseconds(100)) is { } raced)
                    return raced;
            }
            else
            {
                LaunchHost();
            }
        }

        while (DateTime.UtcNow < deadline)
        {
            if (TryConnect(TimeSpan.FromMilliseconds(250)) is { } pipe)
                return pipe;
            Thread.Sleep(50);
        }

        return null;
    }

    private NamedPipeClientStream? TryConnect(TimeSpan timeout)
    {
        // Asynchronous（overlapped）は必須：同期ハンドルは読みと書きを直列にするので、読み取りスレッドが
        // 待っている間は入力もリサイズも送れなくなる（ホスト側と同じ理由）。
        var pipe = new NamedPipeClientStream(
            ".", _pipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        try
        {
            pipe.Connect((int)timeout.TotalMilliseconds);
            return pipe;
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException)
        {
            pipe.Dispose();
            return null;
        }
    }

    private void LaunchHost()
    {
        var installed = Install();
        StartDetached(Path.Combine(installed, HostExecutableName), _installRoot);
        RemoveStaleInstalls(installed);
    }

    /// <summary>同梱のホスト一式を内容ハッシュのフォルダーへ写す。既にあれば写さない。
    /// サブフォルダーも運ぶ——同梱の ConPTY は <c>conpty.dll</c> の隣の <c>x64\OpenConsole.exe</c> を起こすので、
    /// 直下だけ写すと新しい ConPTY が揃わず、ホストの端末だけ受信箱の ConPTY に戻ってしまう（§24.61）。</summary>
    internal string Install()
    {
        var files = Directory.GetFiles(_bundledDirectory, "*", SearchOption.AllDirectories)
            .Where(f => !f.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase))
            .Select(f => Path.GetRelativePath(_bundledDirectory, f))
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var file in files)
        {
            hash.AppendData(Encoding.UTF8.GetBytes(file.Replace('\\', '/').ToLowerInvariant()));
            hash.AppendData(File.ReadAllBytes(Path.Combine(_bundledDirectory, file)));
        }

        var target = Path.Combine(_installRoot, Convert.ToHexString(hash.GetHashAndReset(), 0, 8).ToLowerInvariant());
        if (File.Exists(Path.Combine(target, HostExecutableName)))
            return target;

        // exe の無い同名フォルダーは片付けの途中で残った半端もの。置き換えの邪魔になるので先に消す。
        if (Directory.Exists(target))
            Directory.Delete(target, recursive: true);

        // 途中で落ちても半端なフォルダーを「入っている」と見なさないよう、別名で揃えてから名前を変える。
        var staging = target + ".tmp-" + Environment.ProcessId;
        Directory.CreateDirectory(staging);
        foreach (var file in files)
        {
            var destination = Path.Combine(staging, file);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(Path.Combine(_bundledDirectory, file), destination, overwrite: true);
        }
        try
        {
            Directory.Move(staging, target);
        }
        catch (IOException) when (File.Exists(Path.Combine(target, HostExecutableName)))
        {
            // 別の Loomo が先に入れた。
            Directory.Delete(staging, recursive: true);
        }

        return target;
    }

    /// <summary>
    /// 古い版の一式を片付ける。動いているホストの一式は exe が掴まれていて消せないので、先に exe だけを
    /// 消してみて、消せたものだけをフォルダーごと消す——いきなりフォルダーを消すと、掴まれていない
    /// dll や設定だけが消えた半端な一式が残り、同じ版の次の起動がそれを「入っている」と見て使ってしまう。
    /// 別の Loomo が入れている途中の作業フォルダー（.tmp-）には触らない。
    /// </summary>
    private void RemoveStaleInstalls(string current)
    {
        try
        {
            foreach (var directory in Directory.GetDirectories(_installRoot))
            {
                if (string.Equals(directory, current, StringComparison.OrdinalIgnoreCase) ||
                    Path.GetFileName(directory).Contains(".tmp-", StringComparison.Ordinal))
                    continue;
                try
                {
                    var executable = Path.Combine(directory, HostExecutableName);
                    if (File.Exists(executable))
                        File.Delete(executable);
                    Directory.Delete(directory, recursive: true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>
    /// Loomo と縁を切って起こす：ハンドルを継承させず（継承すると Loomo の子プロセスのパイプを掴み続ける）、
    /// Loomo がジョブの中にいても抜ける（抜けられなければそのまま起こす。その場合はジョブと一緒に消える）。
    /// </summary>
    private static void StartDetached(string executable, string workingDirectory)
    {
        const uint CreateBreakawayFromJob = 0x01000000;
        const uint CreateNewProcessGroup = 0x00000200;
        const uint CreateNoWindow = 0x08000000;
        const int ErrorAccessDenied = 5;

        Directory.CreateDirectory(workingDirectory);
        if (TryCreateProcess(executable, workingDirectory, CreateBreakawayFromJob | CreateNewProcessGroup | CreateNoWindow, out int error))
            return;
        if (error == ErrorAccessDenied &&
            TryCreateProcess(executable, workingDirectory, CreateNewProcessGroup | CreateNoWindow, out error))
            return;
        throw new Win32Exception(error, $"端末の常駐ホストを起動できませんでした: {executable}");
    }

    private static bool TryCreateProcess(string executable, string workingDirectory, uint flags, out int error)
    {
        var startup = new StartupInfo { cb = Marshal.SizeOf<StartupInfo>() };
        var commandLine = new StringBuilder($"\"{executable}\"");
        if (CreateProcessW(null, commandLine, IntPtr.Zero, IntPtr.Zero, false, flags, IntPtr.Zero,
                workingDirectory, ref startup, out var info))
        {
            CloseHandle(info.hProcess);
            CloseHandle(info.hThread);
            error = 0;
            return true;
        }

        error = Marshal.GetLastWin32Error();
        return false;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        public int cb;
        public string? lpReserved;
        public string? lpDesktop;
        public string? lpTitle;
        public int dwX;
        public int dwY;
        public int dwXSize;
        public int dwYSize;
        public int dwXCountChars;
        public int dwYCountChars;
        public int dwFillAttribute;
        public int dwFlags;
        public short wShowWindow;
        public short cbReserved2;
        public IntPtr lpReserved2;
        public IntPtr hStdInput;
        public IntPtr hStdOutput;
        public IntPtr hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public IntPtr hProcess;
        public IntPtr hThread;
        public int dwProcessId;
        public int dwThreadId;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcessW(
        string? lpApplicationName, StringBuilder lpCommandLine, IntPtr lpProcessAttributes, IntPtr lpThreadAttributes,
        bool bInheritHandles, uint dwCreationFlags, IntPtr lpEnvironment, string lpCurrentDirectory,
        ref StartupInfo lpStartupInfo, out ProcessInformation lpProcessInformation);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);
}

/// <summary>
/// 開こうとしたシェルは別の Loomo が繋いでいる。同じシェルは先勝ちで、後から来た方には渡さない（§34.5）。
/// </summary>
public sealed class PtySessionInUseException(Guid sessionId)
    : InvalidOperationException($"端末セッション {sessionId:N} は別の接続が使用中です。")
{
    public Guid SessionId { get; } = sessionId;
}
