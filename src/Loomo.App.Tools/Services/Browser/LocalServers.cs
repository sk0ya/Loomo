using System.IO;
using sk0ya.Loomo.Services.ClaudeCode;

namespace sk0ya.Loomo.App.Services;

/// <summary>新しいタブに並べる、動いているローカルのサーバー 1 つ。</summary>
/// <param name="Url">開く先。</param>
/// <param name="Address">行に出す宛先（<c>localhost:5173</c>）。</param>
/// <param name="Detail">動かしているターミナルとコマンド、または前に開いたページの題。</param>
public sealed record LocalServer(string Url, string Address, string Detail);

/// <summary>待ち受けの持ち主を探すためのターミナルのタブ。</summary>
internal sealed record LocalServerTerminal(int Shell, string Title, string? Command);

/// <summary>待ち受けているポートのうち、人が開きたいもの（§41.15）を選ぶ決まり。全部を出すと、常駐ソフトのポートで埋まる。</summary>
internal static class LocalServers
{
    /// <summary>ここから上は OS がその都度割り当てる番号（道具どうしの通信用）。前に開いたものだけ出す。</summary>
    internal const int FirstEphemeralPort = 49152;

    /// <param name="history">見たページ（新しい順でなくてよい）。</param>
    public static IReadOnlyList<LocalServer> Choose(
        IEnumerable<(int Port, int Pid)> listening,
        IReadOnlyDictionary<int, (int Parent, string Name)> processes,
        IReadOnlyList<LocalServerTerminal> terminals,
        IEnumerable<BrowserHistoryEntry> history)
    {
        var visited = new Dictionary<int, (Uri Uri, BrowserHistoryEntry Entry)>();
        foreach (var entry in history.OrderByDescending(h => h.LastVisitedUtc))
            if (LocalUri(entry.Url) is { } uri)
                visited.TryAdd(uri.Port, (uri, entry));

        var fromTerminals = new List<LocalServer>();
        var fromHistory = new List<(DateTime Visited, LocalServer Server)>();
        foreach (var port in listening.GroupBy(l => l.Port).OrderBy(g => g.Key))
        {
            var known = visited.TryGetValue(port.Key, out var page);
            var address = $"localhost:{port.Key}";
            var url = $"{(known ? page.Uri.Scheme : "http")}://{address}/";
            if ((known || port.Key < FirstEphemeralPort)
                && port.Select(l => DetailOf(l.Pid, processes, terminals)).FirstOrDefault(d => d is not null) is { } detail)
                fromTerminals.Add(new(url, address, detail));
            else if (known)
                fromHistory.Add((page.Entry.LastVisitedUtc, new(url, address,
                    string.IsNullOrWhiteSpace(page.Entry.Title) ? "前に開いたページ" : page.Entry.Title.Trim())));
        }
        return [.. fromTerminals, .. fromHistory.OrderByDescending(h => h.Visited).Select(h => h.Server)];
    }

    /// <summary>自分のパソコンのサーバーの URL なら、それ。</summary>
    internal static Uri? LocalUri(string? url)
        => Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && uri is { IsLoopback: true } ? uri : null;

    private static string? DetailOf(int pid, IReadOnlyDictionary<int, (int Parent, string Name)> processes,
        IReadOnlyList<LocalServerTerminal> terminals)
    {
        var name = processes.TryGetValue(pid, out var process) ? Path.GetFileNameWithoutExtension(process.Name) : null;
        foreach (var terminal in terminals)
            if (terminal.Shell == pid || ClaudeLiveSessions.IsDescendantOf(pid, terminal.Shell, processes))
                return Join(terminal.Title, string.IsNullOrWhiteSpace(terminal.Command) ? name : terminal.Command.Trim());
        // ほかのワークスペースのターミナル（部屋はプロセスが別なので、タブの名前までは分からない）。
        return ClaudeLiveSessions.IsInsideLoomoTerminal(pid, processes, loomoPid: -1) ? Join("ほかのターミナル", name) : null;
    }

    private static string Join(string title, string? command)
        => string.IsNullOrEmpty(command) || command == title ? title : $"{title}  ·  {command}";
}
