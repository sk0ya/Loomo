using System.Collections.ObjectModel;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>ワークスペースフォルダー1件ぶんの表示状態（表示中サブフォルダー・ピン留め・Git状態・監視・進行中の読込）。
/// フォルダーが1つだけのときも同じものを1件持つ。</summary>
internal sealed class FolderTreeRootState : IDisposable
{
    public FolderTreeRootState(string folderPath, IEnumerable<string>? pins = null)
    {
        FolderPath = DisplayedPath = folderPath;
        // ごみ箱・ネットワーク・ライブラリ等の仮想ルートは候補に並べない（頼んでいないものがピン欄に
        // 混ざるだけ）。アドレス欄に「ごみ箱」等と打てば開けるし、保存済みの TreeRootPath も復元される。
        RootOptions = [SelectedRootOption = new FolderRootOption(folderPath, Label(folderPath), isPinned: false)];
        AddPins(pins ?? []);
    }

    /// <summary>このワークスペースフォルダーの固定ルート（ノードの RootKey と同じ値）。</summary>
    public string FolderPath { get; }

    /// <summary>ツリーに表示中のフォルダー（ピン切替で FolderPath 以外になり得る）。</summary>
    public string DisplayedPath { get; set; }

    /// <summary>ピン切替候補（先頭が FolderPath 自身、以降がピン留めフォルダー）。</summary>
    public ObservableCollection<FolderRootOption> RootOptions { get; }

    /// <summary>表示中の候補。候補に無い場所（Shell の仮想フォルダー）を表示しているときは null。</summary>
    public FolderRootOption? SelectedRootOption { get; set; }

    public GitTreeState GitState { get; set; } = GitTreeState.Empty;

    public DebouncedFolderWatcher? Watcher { get; set; }

    public LatestRun Load { get; } = new();

    /// <summary>直近の読込（読込→ツリー反映まで）。テストが反映完了を待つための継ぎ目。</summary>
    public Task LoadTask { get; set; } = Task.CompletedTask;

    /// <summary>ツリーに表示している見出しノード本体（フォルダーが1つのときは見出しが無いので null）。</summary>
    public FileNodeViewModel? HeaderNode { get; set; }

    /// <summary>ピン留めしたフォルダー（正規化済みフルパス）。</summary>
    public IEnumerable<string> Pins => RootOptions.Where(o => o.IsPinned).Select(o => o.FullPath);

    /// <summary>フォルダー自身以外を表示しているときだけ、その場所（保存用）。</summary>
    public string? DisplayOverride => FolderTreeViewModel.PathsEqual(DisplayedPath, FolderPath) ? null : DisplayedPath;

    public FolderRootOption? FindOption(string path)
        => RootOptions.FirstOrDefault(o => FolderTreeViewModel.PathsEqual(o.FullPath, path));

    /// <summary>ピン留めを候補へ足す（空・フォルダー自身・既にあるものは飛ばす）。ブランチ切替などで一時的に
    /// 消えたピンも保持する。存在状態は <see cref="FolderRootOption"/> が表示する。</summary>
    public void AddPins(IEnumerable<string> pins)
    {
        foreach (var pin in pins.Where(p => !string.IsNullOrWhiteSpace(p)).Select(Path.GetFullPath))
            if (FindOption(pin) is null)
                RootOptions.Add(new FolderRootOption(pin, Label(pin), isPinned: true));
    }

    public void StopWatching()
    {
        Watcher?.Dispose();
        Watcher = null;
    }

    public void Dispose()
    {
        StopWatching();
        Load.Cancel();
    }

    /// <summary>候補の表示名。フォルダー自身は名前、ピンはそこからの相対パス（同名フォルダの区別がつくように）。
    /// フォルダーの外・ドライブ違いはフルパスのまま。</summary>
    private string Label(string path)
    {
        if (FolderTreeShellNamespaces.IsShellPath(path) || FolderTreeViewModel.PathsEqual(path, FolderPath))
            return NameOf(path);
        var relative = Path.GetRelativePath(FolderPath, path);
        return relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative) ? path : relative;
    }

    public static string NameOf(string path)
        => FolderTreeShellNamespaces.IsShellPath(path) ? FolderTreeShellNamespaces.Name(path) : FilePathRelations.FileNameOrPath(path);
}
