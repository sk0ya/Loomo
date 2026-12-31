namespace sk0ya.Loomo.App.Services;

/// <summary>箱のファイル一覧（§26.10）から、そのワークスペースの部屋への頼み。</summary>
public enum FilesOrderKind
{
    // ── 部屋で何かを見せる（一覧を閉じて、その部屋へ移る）
    Browser, Terminal, Viewer, Compare, Search, Blame, History, SwitchBranch, OpenChanges, OpenLog,
    // ── 見せずに受け取るだけ
    /// <summary>フォルダーを開いた（よく使うフォルダーに数える）。</summary>
    Visited,
    /// <summary>名前が変わった・移った（<see cref="FilesOrder.Other"/> が新しい場所）。開いているタブを付いて行かせる。</summary>
    Moved,
    Deleted,
}

/// <param name="Other">比べる相手（null ならクリップボード）・移った先。</param>
public sealed record FilesOrder(FilesOrderKind Kind, string Path, bool IsDirectory = false, string? Other = null)
{
    public bool ShowsInRoom => Kind < FilesOrderKind.Visited;
}

/// <summary>「場所」に出す、部屋が持っているもの。</summary>
public sealed record FilesFacts(string[] Pins, RecentUsageItem[] RecentFiles, RecentUsageItem[] FrequentFolders);

/// <summary>ピン留めの付け外しの頼み。</summary>
public sealed record FilesPin(string Path, bool On);

/// <summary>箱のファイル一覧が部屋へ頼む口（実体は箱の <c>BoxController</c>）。部屋はワークスペースのプライマリフォルダーで指す。</summary>
public interface IFilesRooms
{
    /// <summary>部屋が答えなければ null。</summary>
    Task<FilesFacts?> FactsAsync(string folder);
    Task<FilesFacts?> PinAsync(string folder, FilesPin pin);
    /// <summary>そのワークスペースのタブへ移る。開いていなければ開く。</summary>
    void OpenWorkspace(string folder);
    /// <summary>そのワークスペースのエディタで開く。開いていなければワークスペースごと。</summary>
    void OpenFile(string folder, string path);
    void Do(string folder, FilesOrder order);
}

/// <summary>箱のファイル一覧で動かすファイルについて、参照（import など）を直してもらう頼み。</summary>
/// <param name="Stage"><see cref="Ask"/> の答えは直すファイルの数。直すと決めたら <see cref="Apply"/>。</param>
public sealed record FileMoveOrder(string Stage, string Source, string Destination, bool IsDirectory)
{
    public const string Ask = "ask", Apply = "apply", Done = "done", Failed = "failed";
}
