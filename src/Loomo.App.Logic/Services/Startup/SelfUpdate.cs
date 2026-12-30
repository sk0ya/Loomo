using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows.Threading;
using sk0ya.Loomo.Core.Processes;

namespace sk0ya.Loomo.App.Services;

/// <summary>版がどのリポジトリのどのコミットから作られたか（§46）。版のフォルダーに <see cref="FileName"/> として置く
/// （<c>Publish-LoomoStable.ps1</c> と、ソースの更新での作り直しが書く）。リポジトリは<b>本体の作業ツリー</b>
/// ——作り直し用のワークツリーから作っても、そのワークツリーではなく元のリポジトリを指す。</summary>
internal sealed record LoomoBuildSource(string Repository, string Commit)
{
    public const string FileName = "build-source.json";

    public static LoomoBuildSource? TryRead(string folder)
    {
        try
        {
            using var stream = File.OpenRead(Path.Combine(folder, FileName));
            using var json = JsonDocument.Parse(stream);
            var root = json.RootElement;
            return root.TryGetProperty("repository", out var repo) && repo.GetString() is { Length: > 0 } repository
                && root.TryGetProperty("commit", out var sha) && sha.GetString() is { Length: > 0 } commit
                ? new LoomoBuildSource(repository, commit)
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    public void Write(string folder)
        => File.WriteAllText(Path.Combine(folder, FileName),
            JsonSerializer.Serialize(new { repository = Repository, commit = Commit }, new JsonSerializerOptions { WriteIndented = true }));
}

/// <summary>reflog の 1 行（<c>旧 新 名前 &lt;メール&gt; 時刻 時差\t操作</c>）。</summary>
internal readonly record struct ReflogEntry(string Old, string New, DateTime? TimeUtc, string Message);

/// <summary>ソースの更新で Loomo を作り直すかの判断（§46）。状態を持たない関数だけ。</summary>
internal static class SelfUpdatePolicy
{
    /// <summary>新しい版ができてから、この間だれも何も触っていなければ入れ替える。</summary>
    public static readonly TimeSpan IdleBeforeSwitch = TimeSpan.FromMinutes(5);

    public static IReadOnlyList<ReflogEntry> ParseReflog(string text)
    {
        var entries = new List<ReflogEntry>();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            var tab = line.IndexOf('\t');
            var header = (tab < 0 ? line : line[..tab]).Split(' ');
            if (header.Length < 2 || header[0].Length < 7 || header[1].Length < 7)
                continue;
            // 名前に空白が入りうるので、時刻は後ろから 2 つ目。
            DateTime? time = header.Length >= 4 && long.TryParse(header[^2], out var unix)
                ? DateTimeOffset.FromUnixTimeSeconds(unix).UtcDateTime
                : null;
            entries.Add(new ReflogEntry(header[0], header[1], time, tab < 0 ? "" : line[(tab + 1)..]));
        }
        return entries;
    }

    /// <summary>外から入ってきた変化か。<c>git pull</c>（<c>--rebase</c> も「pull --rebase (finish)」で始まる）と
    /// <c>git merge</c> だけ。ここでのコミット・チェックアウト・リセットは数えない——手元のコミットのたびに裏で
    /// ビルドを走らせない（手元の変更を試すのは人がビルドするとき）。</summary>
    public static bool IsIncoming(string message)
        => message.StartsWith("pull", StringComparison.Ordinal) || message.StartsWith("merge", StringComparison.Ordinal);

    /// <summary>作り直すコミット（作らないなら null）。先頭（reflog の最後の行の新しい側）が動いていて、
    /// いまの版を作ったあとに外からの変化（<see cref="IsIncoming"/>）が 1 つでもあれば先頭を作る。
    /// 「いまの版を作ったあと」は、版の元のコミットが reflog にあればその行より後、無ければ版を作った時刻より後
    /// （手で <c>dotnet build</c> した <c>bin\Debug</c> は元のコミットを書き残さない）。どちらも分からなければ最後の 1 行。
    /// <paramref name="skip"/>：もう作ったもの・作れなかったもの（同じコミットを作り直し続けない）。</summary>
    public static string? CommitToBuild(IReadOnlyList<ReflogEntry> entries, string? builtCommit, DateTime? builtAtUtc, IEnumerable<string> skip)
    {
        if (entries.Count == 0)
            return null;
        var head = entries[^1].New;
        if (SameCommit(head, builtCommit) || skip.Any(s => SameCommit(s, head)))
            return null;
        var start = -1;
        if (builtCommit is not null)
        {
            for (var i = entries.Count - 1; i >= 0; i--)
            {
                if (SameCommit(entries[i].New, builtCommit))
                {
                    start = i + 1;
                    break;
                }
            }
        }
        if (start < 0 && builtAtUtc is { } builtAt)
        {
            start = entries.Count;
            while (start > 0 && entries[start - 1].TimeUtc is { } time && time > builtAt)
                start--;
        }
        if (start < 0)
            start = entries.Count - 1;
        for (var i = start; i < entries.Count; i++)
            if (IsIncoming(entries[i].Message))
                return head;
        return null;
    }

    public static bool SameCommit(string? a, string? b)
        => !string.IsNullOrEmpty(a) && !string.IsNullOrEmpty(b)
           && (a.Length >= b.Length ? a.StartsWith(b, StringComparison.OrdinalIgnoreCase) : b.StartsWith(a, StringComparison.OrdinalIgnoreCase));

    /// <summary>入れ替えてよいか。止める理由があればそれを返す（null＝入れ替えてよい）。</summary>
    public static string? SwitchBlocker(TimeSpan? idle, string? roomBlocker)
        => idle is not { } since || since < IdleBeforeSwitch ? "操作中"
            : roomBlocker;

    /// <summary>この exe の置き場所から、作り直しの形を決める（どちらでもなければ null）。
    /// <list type="bullet">
    /// <item>普段使いの安定版（<c>%LOCALAPPDATA%\Loomo\stable\app</c>）：元のリポジトリは版の <see cref="LoomoBuildSource"/>。</item>
    /// <item>リポジトリの <c>src\Loomo.App\bin\Debug</c>：元のリポジトリは 4 つ上（<c>.git</c> とソリューションがあること）。</item>
    /// </list></summary>
    public static SelfUpdateKind? KindOf(string installFolder, string stableApp, Func<string, bool> fileExists, Func<string, bool> directoryExists,
        out string? repository)
    {
        repository = null;
        var here = Path.TrimEndingDirectorySeparator(installFolder);
        if (string.Equals(here, Path.TrimEndingDirectorySeparator(stableApp), StringComparison.OrdinalIgnoreCase))
            return SelfUpdateKind.Stable;
        var parts = here.Split(Path.DirectorySeparatorChar);
        if (parts.Length < 5
            || !parts[^4].Equals("src", StringComparison.OrdinalIgnoreCase)
            || !parts[^3].Equals("Loomo.App", StringComparison.OrdinalIgnoreCase)
            || !parts[^2].Equals("bin", StringComparison.OrdinalIgnoreCase)
            || !parts[^1].Equals("Debug", StringComparison.OrdinalIgnoreCase))
            return null;
        var repo = string.Join(Path.DirectorySeparatorChar, parts[..^4]);
        if (!directoryExists(Path.Combine(repo, ".git")) || !fileExists(Path.Combine(repo, "sk0ya.Loomo.sln")))
            return null;
        repository = repo;
        return SelfUpdateKind.Debug;
    }
}

internal enum SelfUpdateKind
{
    /// <summary>普段使いの安定版。そのコミットの <c>Publish-LoomoStable.ps1</c> で Release を作る。</summary>
    Stable,
    /// <summary>リポジトリの <c>bin\Debug</c>。ワークツリーで Debug を作って <c>bin\Debug</c> へ写す。</summary>
    Debug,
}

/// <summary>作り直しの置き場所（§46）。<see cref="Install"/>＝この Loomo が動いているフォルダー（入れ替える先）、
/// <see cref="Work"/>＝作り直し用のワークツリー（<c>src</c>）と置き場（<c>next</c>）を置くフォルダー。</summary>
internal sealed record SelfUpdateLayout(SelfUpdateKind Kind, string Install, string Repository, string Work)
{
    public const string ExecutableName = "sk0ya.Loomo.App.exe";

    public string Next => Path.Combine(Work, "next");
    /// <summary>作り直し用のワークツリー（元のリポジトリの <c>git worktree</c>）。人の作業ツリーと <c>bin</c> に触らずに作るため。</summary>
    public string Source => Path.Combine(Work, "src");
    public string Log => Path.Combine(Work, "update.log");
    /// <summary>作れなかったコミット（次の起動で同じものを作り直し続けない）。</summary>
    public string FailedMarker => Path.Combine(Work, "update-failed.txt");
    public string NextExecutable => Path.Combine(Next, ExecutableName);
    public bool HasPendingVersion
        => File.Exists(Path.Combine(Next, StableInstall.MarkerFileName)) && File.Exists(NextExecutable);

    private static string LocalLoomo => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Loomo");

    /// <summary>この Loomo の置き場所から作る。作り直せない置き場所（発行した単体の exe・テスト等）なら null。</summary>
    public static SelfUpdateLayout? Detect()
    {
        var stableRoot = Path.Combine(LocalLoomo, "stable");
        var install = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
        switch (SelfUpdatePolicy.KindOf(install, Path.Combine(stableRoot, "app"), File.Exists, Directory.Exists, out var repository))
        {
            case SelfUpdateKind.Stable:
                return LoomoBuildSource.TryRead(install) is { } source
                    ? new SelfUpdateLayout(SelfUpdateKind.Stable, install, source.Repository, stableRoot)
                    : null;
            case SelfUpdateKind.Debug:
                // リポジトリごとに分ける（同じ PC に複数の clone があっても混ざらない）。
                var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(repository!.ToUpperInvariant())))[..8];
                return new SelfUpdateLayout(SelfUpdateKind.Debug, install, repository, Path.Combine(LocalLoomo, "self-update", key));
            default:
                return null;
        }
    }

    /// <summary>いま動いている版を作った時刻（Loomo の dll のうち最も新しい書き込み）。手で <c>dotnet build</c> した版の
    /// 「どの pull までを含んでいるか」はこれで見る。</summary>
    public DateTime? BuiltAtUtc()
    {
        try
        {
            return Directory.EnumerateFiles(Install, "sk0ya.Loomo.*.dll")
                .Select(File.GetLastWriteTimeUtc)
                .DefaultIfEmpty()
                .Max() is var latest && latest > DateTime.MinValue ? latest : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>いま動いている版の元のコミット。<see cref="LoomoBuildSource"/> が dll より古ければ（あとで手でビルドした）使わない。</summary>
    public string? BuiltCommit(DateTime? builtAtUtc)
    {
        if (LoomoBuildSource.TryRead(Install) is not { } source)
            return null;
        if (Kind == SelfUpdateKind.Stable || builtAtUtc is not { } builtAt)
            return source.Commit;
        var written = File.GetLastWriteTimeUtc(Path.Combine(Install, LoomoBuildSource.FileName));
        return written >= builtAt - TimeSpan.FromMinutes(2) ? source.Commit : null;
    }

    /// <summary>起動の最初：前回作った新しい版が置き場で待っていれば、そちらを起こしてこのプロセスは終わる（true）。
    /// 置き場から起きた版がこのフォルダーへ写して立ち上がる（<see cref="StableInstall"/>）。ほかに同じフォルダーの
    /// Loomo が動いている（ファイルを開くために起こされた等）なら何もしない。</summary>
    public static bool TryStartPendingVersion(IReadOnlyList<string> args)
    {
        if (Detect() is not { HasPendingVersion: true } layout)
            return false;
        try
        {
            using var self = Process.GetCurrentProcess();
            // 部屋も見る（入口だけが落ちて部屋が残っていることがある）。
            foreach (var other in Process.GetProcessesByName(LoomoExecutables.App).Concat(Process.GetProcessesByName(LoomoExecutables.Room)))
            {
                using (other)
                {
                    if (other.Id == self.Id)
                        continue;
                    string? path;
                    try { path = other.MainModule?.FileName; }
                    catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { continue; }
                    if (path is not null
                        && (path.StartsWith(layout.Install + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                            || path.StartsWith(layout.Next + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
                        return false;
                }
            }
            var start = new ProcessStartInfo(layout.NextExecutable) { UseShellExecute = false, WorkingDirectory = layout.Next };
            foreach (var arg in args)
                start.ArgumentList.Add(arg);
            start.ArgumentList.Add(StartupArguments.HandoffFromOption);
            start.ArgumentList.Add(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            LoomoDataPaths.PassTo(start);
            Process.Start(start)?.Dispose();
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            Debug.WriteLine($"[作り直し] 置き場の新しい版を起こせません: {ex.Message}");
            return false;
        }
    }
}

/// <summary>
/// ソースが <c>git pull</c> されたら Loomo を作り直して、手が空いたときに入れ替える（§46）。
/// <list type="number">
/// <item>見張るのは元のリポジトリの <c>.git\logs\HEAD</c> 1 ファイルだけ（再帰監視はしない・§24.8 と同じ理由）。</item>
/// <item>いまの版のあとに外からの変化（pull・merge）があれば、作り直し用のワークツリーをそのコミットへ合わせて
///   裏でビルドし、置き場（<see cref="SelfUpdateLayout.Next"/>）へ置く。人の作業ツリーと動いている版のフォルダーには触らない。</item>
/// <item>できたら、<see cref="SelfUpdatePolicy.IdleBeforeSwitch"/> 操作が無く、部屋に止める理由が無いときに
///   乗り換え（§34.6 の handoff）を頼む。置き場から起きた版が動いていたフォルダーへ写して起こし直す。
///   ターミナルのシェルは常駐ホストに残る。</item>
/// </list>
/// </summary>
internal sealed class SelfUpdateFeature : IDisposable
{
    private const string Source = "Loomo の更新";
    private static readonly TimeSpan SwitchPoll = TimeSpan.FromSeconds(30);

    private readonly SelfUpdateLayout _layout;
    private readonly LoomoSettings _settings;
    private readonly Func<Task<string?>> _roomBlocker;
    private readonly Action<string> _requestSwitch;
    private readonly HashSet<string> _skip = new(StringComparer.OrdinalIgnoreCase);
    private SingleFileWatcher? _watcher;
    private DispatcherTimer? _switchTimer;
    private bool _building;
    private bool _recheck;
    private bool _switchRequested;
    private string? _prepared;

    private SelfUpdateFeature(SelfUpdateLayout layout, LoomoSettings settings, Func<Task<string?>> roomBlocker, Action<string> requestSwitch)
    {
        (_layout, _settings, _roomBlocker, _requestSwitch) = (layout, settings, roomBlocker, requestSwitch);
        if (TryReadText(layout.FailedMarker) is { Length: > 0 } failed)
            _skip.Add(failed);
    }

    /// <summary>作り直せる置き場所で動いているときだけ作る（でなければ null）。</summary>
    /// <param name="roomBlocker">部屋が入れ替えを止める理由（Claude Code の作業中など）。無ければ null。</param>
    /// <param name="requestSwitch">乗り換えを頼む（引数は新しい版の exe）。</param>
    public static SelfUpdateFeature? TryCreate(LoomoSettings settings, Func<Task<string?>> roomBlocker, Action<string> requestSwitch)
        => SelfUpdateLayout.Detect() is { } layout ? new SelfUpdateFeature(layout, settings, roomBlocker, requestSwitch) : null;

    private string ReflogPath => Path.Combine(_layout.Repository, ".git", "logs", "HEAD");

    public void Start()
    {
        _watcher = new SingleFileWatcher(_ => Check(), TimeSpan.FromSeconds(2));
        _watcher.Watch(ReflogPath);
        _switchTimer = new DispatcherTimer { Interval = SwitchPoll };
        _switchTimer.Tick += (_, _) => TrySwitch();
        _switchTimer.Start();
        Check();   // 閉じている間に pull されたぶん
    }

    public void Dispose()
    {
        _watcher?.Dispose();
        _switchTimer?.Stop();
    }

    /// <summary>reflog を読み直して、作るべきなら作る（UI スレッドから）。</summary>
    private async void Check()
    {
        if (!_settings.SelfUpdateFromSource)
            return;
        if (_building)
        {
            _recheck = true;
            return;
        }
        var layout = _layout;
        var path = ReflogPath;
        var (text, builtAt, builtCommit) = await Task.Run(() =>
        {
            var at = layout.BuiltAtUtc();
            return (TryReadText(path), at, layout.BuiltCommit(at));
        });
        if (text is null || _building)
            return;
        var skip = _prepared is { } prepared ? _skip.Append(prepared) : _skip;
        if (SelfUpdatePolicy.CommitToBuild(SelfUpdatePolicy.ParseReflog(text), builtCommit, builtAt, skip) is not { } commit)
            return;
        await BuildAsync(commit);
    }

    private async Task BuildAsync(string commit)
    {
        _building = true;
        try
        {
            var subject = await ChildProcessIo.RunOffPoolAsync("loomo-self-update", () => Subject(commit));
            var label = $"{commit[..Math.Min(7, commit.Length)]} {subject}".TrimEnd();
            NotificationService.Info($"pull された版を作っています（{label}）。", Source);
            var ok = await ChildProcessIo.RunOffPoolAsync("loomo-self-update", () => BuildCore(commit));
            if (ok)
            {
                _prepared = commit;
                _switchRequested = false;
                TryDelete(_layout.FailedMarker);
                NotificationService.Success(
                    $"新しい版を用意しました（{label}）。{SelfUpdatePolicy.IdleBeforeSwitch.TotalMinutes:0} 分操作が無いときに入れ替えます。",
                    Source, new NotificationAction("今すぐ入れ替える", SwitchNow));
            }
            else
            {
                _skip.Add(commit);
                TryWrite(_layout.FailedMarker, commit);
                NotificationService.Error($"新しい版を作れませんでした（{label}）。いまの版のまま動きます。", Source,
                    new NotificationAction("ログを開く", OpenLog));
            }
        }
        finally
        {
            _building = false;
        }
        if (_recheck)
        {
            _recheck = false;
            Check();
        }
    }

    private async void TrySwitch()
    {
        if (_prepared is null || _switchRequested || _building || !_settings.SelfUpdateFromSource || !_layout.HasPendingVersion)
            return;
        if (SelfUpdatePolicy.SwitchBlocker(LastUserInput.Idle(), await _roomBlocker()) is not null || _switchRequested)
            return;
        SwitchNow();
    }

    private void SwitchNow()
    {
        if (!_layout.HasPendingVersion || _building)
            return;
        _switchRequested = true;
        _requestSwitch(_layout.NextExecutable);
    }

    private void OpenLog()
    {
        try { Process.Start(new ProcessStartInfo(_layout.Log) { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
    }

    // ---- ここから下は専用スレッド（子プロセスを待つだけ） ----

    private string Subject(string commit)
    {
        var output = new StringBuilder();
        return Run("git", ["-C", _layout.Repository, "log", "-1", "--format=%s", commit], _layout.Repository, output, log: null) == 0
            ? output.ToString().Trim()
            : "";
    }

    /// <summary>ワークツリーをそのコミットへ合わせて作り、置き場へ置く。</summary>
    private bool BuildCore(string commit)
    {
        using var log = OpenLogWriter();
        log?.WriteLine($"==== {DateTime.Now:yyyy-MM-dd HH:mm:ss} {commit} を作ります（元：{_layout.Repository}・入れ替える先：{_layout.Install}）");
        if (!PrepareWorktree(commit, log))
            return false;
        var ok = _layout.Kind == SelfUpdateKind.Stable ? PublishStable(log) : BuildDebug(commit, log);
        // 置き場の版が本当にこのコミットか（同時に手で publish された等で食い違っていないか）。
        var made = LoomoBuildSource.TryRead(_layout.Next);
        if (ok && !(made is not null && SelfUpdatePolicy.SameCommit(made.Commit, commit) && _layout.HasPendingVersion))
        {
            log?.WriteLine("置き場の版がこのコミットではありません。");
            ok = false;
        }
        log?.WriteLine(ok ? "できました。" : "作れませんでした。");
        return ok;
    }

    /// <summary>安定版：そのコミットの Publish-LoomoStable.ps1（Release で作って stable\next へ置く）。</summary>
    private bool PublishStable(TextWriter? log)
    {
        var script = Path.Combine(_layout.Source, "tools", "dev", "Publish-LoomoStable.ps1");
        if (!File.Exists(script))
        {
            log?.WriteLine($"{script} がありません。");
            return false;
        }
        var shell = FindOnPath("pwsh.exe") ?? "powershell.exe";
        return Run(shell, ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", script, "-NoShortcut"],
            _layout.Source, output: null, log) == 0;
    }

    /// <summary>bin\Debug：ワークツリーで Debug を作り、出力を置き場へ写して、入れ替える先の目印を置く。</summary>
    private bool BuildDebug(string commit, TextWriter? log)
    {
        var output = Path.Combine(_layout.Source, "src", "Loomo.App", "bin", "Debug");
        try
        {
            // ビルドは古いファイルを消さないので空から作る（外した依存が残って入れ替え先まで運ばれないように）。
            if (Directory.Exists(output))
                Directory.Delete(output, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log?.WriteLine($"{output} を消せません: {ex.Message}");
            return false;
        }
        var project = Path.Combine(_layout.Source, "src", "Loomo.App", "Loomo.App.csproj");
        if (Run("dotnet", ["build", project, "-c", "Debug", "-nologo", "-v:minimal"], _layout.Source, null, log) != 0)
            return false;
        if (!File.Exists(Path.Combine(output, SelfUpdateLayout.ExecutableName)))
        {
            log?.WriteLine($"{output} に {SelfUpdateLayout.ExecutableName} がありません。");
            return false;
        }
        // サブフォルダー（ptyhost\x64\OpenConsole.exe・mcpbridge・runtimes…）ごと写す。
        var code = Run("robocopy.exe", [output, _layout.Next, "/MIR", "/R:3", "/W:1", "/NFL", "/NDL", "/NJH", "/NJS", "/NP"],
            _layout.Source, null, log);
        if (code is < 0 or >= 8)
            return false;
        try
        {
            new LoomoBuildSource(_layout.Repository, commit).Write(_layout.Next);
            File.WriteAllText(Path.Combine(_layout.Next, StableInstall.MarkerFileName), _layout.Install);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log?.WriteLine($"置き場に書けません: {ex.Message}");
            return false;
        }
    }

    private bool PrepareWorktree(string commit, TextWriter? log)
    {
        var repo = _layout.Repository;
        var src = _layout.Source;
        if (File.Exists(Path.Combine(src, ".git"))
            && Run("git", ["-C", src, "checkout", "--detach", "--force", commit], src, null, log) == 0
            && Run("git", ["-C", src, "clean", "-fd"], src, null, log) == 0)
            return true;
        // 無い・壊れている：作り直す。
        try
        {
            if (Directory.Exists(src))
                Directory.Delete(src, recursive: true);
            Directory.CreateDirectory(_layout.Work);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log?.WriteLine($"{src} を消せません: {ex.Message}");
            return false;
        }
        Run("git", ["-C", repo, "worktree", "prune"], repo, null, log);
        return Run("git", ["-C", repo, "worktree", "add", "--detach", "--force", src, commit], repo, null, log) == 0;
    }

    private static int Run(string file, IReadOnlyList<string> args, string workingDirectory, StringBuilder? output, TextWriter? log)
    {
        var start = new ProcessStartInfo(file)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var arg in args)
            start.ArgumentList.Add(arg);
        // MSBuild の常駐ノードがパイプを握って終わらないのを避ける。
        start.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";
        log?.WriteLine($"> {file} {string.Join(' ', args)}");
        try
        {
            using var process = Process.Start(start);
            if (process is null)
                return -1;
            ChildProcessIo.TrySetBackgroundPriority(process);
            var gate = new object();
            void Line(string line)
            {
                lock (gate)
                {
                    output?.AppendLine(line);
                    log?.WriteLine(line);
                }
            }
            var stdout = ChildProcessIo.PumpLinesAsync(process.StandardOutput, Line, "loomo-self-update-out");
            var stderr = ChildProcessIo.PumpLinesAsync(process.StandardError, Line, "loomo-self-update-err");
            process.WaitForExit();
            Task.WaitAll(stdout, stderr);
            return process.ExitCode;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            log?.WriteLine($"{file} を起こせません: {ex.Message}");
            return -1;
        }
    }

    private StreamWriter? OpenLogWriter()
    {
        try
        {
            Directory.CreateDirectory(_layout.Work);
            // 前回のぶんは捨てる（1 回ぶんだけ残す）。
            return new StreamWriter(_layout.Log, append: false, new UTF8Encoding(false)) { AutoFlush = true };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string? FindOnPath(string file)
        => (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(dir => Path.Combine(dir, file))
            .FirstOrDefault(File.Exists);

    private static string? TryReadText(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd().Trim();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static void TryWrite(string path, string text)
    {
        try { File.WriteAllText(path, text); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
