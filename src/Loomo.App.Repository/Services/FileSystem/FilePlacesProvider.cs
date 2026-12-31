using System.Runtime.InteropServices;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Core.Files;

namespace sk0ya.Loomo.App.Services;

/// <summary>ファイル一覧の「場所」候補のうち、<b>ワークスペースの外</b>にあるもの
/// （Windows のクイックアクセス・ドライブ）を供給する。ワークスペースフォルダーとピン留めは
/// アプリ側が持っているので、ここでは扱わない。</summary>
public interface IFilePlacesProvider
{
    /// <summary>エクスプローラーの「クイックアクセス」（ピン留め＋よく使うフォルダー）。
    /// 取得できない環境では空を返す（機能が消えるだけで、他の候補は出る）。</summary>
    IReadOnlyList<FilesPlace> QuickAccess();

    /// <summary>使用可能なドライブのルート。</summary>
    IReadOnlyList<FilesPlace> Drives();
}

/// <summary>クイックアクセスを変更した直後に、場所ポップアップの短期キャッシュを捨てるための
/// optional adapter。既存のテスト用／外部 provider はこの interface を実装しなくてもよい。</summary>
public interface IQuickAccessCacheInvalidator
{
    void InvalidateQuickAccessCache();
}

/// <summary>Windows シェル（`Shell.Application` COM）からクイックアクセスを読む実装。
///
/// <para>クイックアクセスの実体は <c>%APPDATA%\Microsoft\Windows\Recent\AutomaticDestinations</c> の
/// バイナリ（Jump List）で、直接読むのは現実的ではない。シェル名前空間 GUID を
/// <c>Shell.Application</c> で開くのが唯一まともな入口なので、遅延バインド（dynamic）で呼ぶ。
/// COM は STA が要るので UI スレッドから呼ぶ前提。ポップアップを開いた時だけ引き、
/// 結果は短い間キャッシュする（毎回シェルを叩くと開くたびに一拍止まる）。</para></summary>
public sealed class WindowsFilePlacesProvider : IFilePlacesProvider, IQuickAccessCacheInvalidator
{
    // シェル名前空間の「クイックアクセス」。
    private const string QuickAccessNamespace = "shell:::{679F85CB-0220-4080-B29B-5540CC05AAB6}";
    private static readonly TimeSpan CacheLifetime = TimeSpan.FromSeconds(30);

    private IReadOnlyList<FilesPlace>? _quickAccess;
    private DateTime _quickAccessAt;

    public void InvalidateQuickAccessCache()
    {
        _quickAccess = null;
        _quickAccessAt = default;
    }

    public IReadOnlyList<FilesPlace> QuickAccess()
    {
        if (_quickAccess is { } cached && DateTime.UtcNow - _quickAccessAt < CacheLifetime)
            return cached;

        var places = new List<FilesPlace>();
        try
        {
            var shellType = Type.GetTypeFromProgID("Shell.Application");
            object? instance = null;
            try
            {
                if (shellType is not null && (instance = Activator.CreateInstance(shellType)) is not null)
                {
                    dynamic shell = instance;
                    dynamic? folder = shell.NameSpace(QuickAccessNamespace);
                    if (folder is not null)
                    {
                        foreach (dynamic item in folder.Items())
                        {
                            try
                            {
                                // 「PC」のような非ファイルシステム項目も混ざるので、実在フォルダーだけ拾う。
                                string path = item.Path as string ?? "";
                                if (path.Length == 0 || !Directory.Exists(path))
                                    continue;
                                var fullPath = Path.GetFullPath(path);
                                var name = item.Name as string;
                                places.Add(new FilesPlace(
                                    string.IsNullOrEmpty(name) ? Path.GetFileName(fullPath.TrimEnd('\\', '/')) : name,
                                    fullPath, FilesPlaceKind.QuickAccess));
                            }
                            catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException
                                or UnauthorizedAccessException or System.Security.SecurityException)
                            {
                                // 1件の壊れた／アクセス不能なShell項目で、他の場所まで失わない。
                            }
                        }
                    }
                }
            }
            finally
            {
                if (instance is not null && Marshal.IsComObject(instance))
                    Marshal.FinalReleaseComObject(instance);
            }
        }
        catch
        {
            // シェルが応えない／COM が使えない環境ではクイックアクセスだけ諦める。
        }

        _quickAccess = places;
        _quickAccessAt = DateTime.UtcNow;
        return places;
    }

    public IReadOnlyList<FilesPlace> Drives()
    {
        var places = new List<FilesPlace>();
        try
        {
            foreach (var drive in DriveInfo.GetDrives())
            {
                if (!drive.IsReady)
                    continue;
                var label = string.IsNullOrWhiteSpace(drive.VolumeLabel)
                    ? drive.Name.TrimEnd('\\')
                    : $"{drive.VolumeLabel} ({drive.Name.TrimEnd('\\')})";
                places.Add(new FilesPlace(label, drive.RootDirectory.FullName, FilesPlaceKind.Drive));
            }
        }
        catch (IOException)
        {
            // ドライブ一覧の取得に失敗しても他の候補は出す。
        }
        return places;
    }
}

/// <summary>「場所」パネルの一覧の組み立て。</summary>
public static class FilesPlaces
{
    /// <summary>ワークスペースフォルダー・ピン留め（ツリーと共有）・最近と頻繁・Windows のクイックアクセス・ドライブを、
    /// 近いものから順に並べる。<paramref name="repositories"/> は作り済みの一覧だけを受ける（UI スレッドで組むため）。</summary>
    public static List<FilesPlaceGroup> Build(IReadOnlyList<string> folders, IReadOnlyList<GitRepositoryInfo> repositories,
        GitRepositoryChips? chips, IEnumerable<string> pins, RecentItemsViewModel? recent, IFilePlacesProvider outside)
    {
        var groups = new List<FilesPlaceGroup>();
        void Add(string name, IEnumerable<FilesPlace> items)
        {
            if (items.ToList() is { Count: > 0 } list)
                groups.Add(new FilesPlaceGroup(name, list));
        }

        Add("ワークスペース", WorkspacePlaces(folders, repositories, chips));
        Add("ピン留め", pins.Where(Directory.Exists)
            .Select(path => new FilesPlace(LabelForPin(folders, path), path, FilesPlaceKind.Pinned)));
        Add("最近使ったファイル", (recent?.RecentFiles ?? []).Where(item => File.Exists(item.FullPath))
            .Select(item => new FilesPlace(item.Name, item.FullPath, FilesPlaceKind.RecentFile)));
        Add("よく使うフォルダー", (recent?.FrequentFolders ?? []).Where(item => Directory.Exists(item.FullPath))
            .Select(item => new FilesPlace(item.Name, item.FullPath, FilesPlaceKind.FrequentFolder)));
        Add("クイックアクセス", outside.QuickAccess());
        Add("PC", outside.Drives());
        return groups;
    }

    /// <summary>フォルダーと、その下で見つけた入れ子のリポジトリ（字下げ）。末尾に「リポジトリ一覧」（§40.8.2）。</summary>
    private static IEnumerable<FilesPlace> WorkspacePlaces(IReadOnlyList<string> folders,
        IReadOnlyList<GitRepositoryInfo> repositories, GitRepositoryChips? chips)
    {
        foreach (var folder in folders.Where(Directory.Exists))
        {
            var enclosing = repositories.Where(r => WorkspacePaths.IsWithin(r.Root, folder)).MaxBy(r => r.Root.Length);
            yield return new FilesPlace(FilePathRelations.FileNameOrPath(folder), folder, FilesPlaceKind.WorkspaceFolder)
            {
                Repository = enclosing is null ? null : chips?.For(enclosing.Root),
            };
            foreach (var nested in repositories.Where(r => FilePathRelations.IsAncestorOf(folder, r.Root)))
                yield return new FilesPlace(Path.GetRelativePath(folder, nested.Root).Replace('\\', '/'),
                    nested.Root, FilesPlaceKind.Repository)
                {
                    Repository = chips?.For(nested.Root),
                    Indent = 1,
                };
        }
        if (chips is not null && repositories.Count > 0)
            yield return new FilesPlace("リポジトリ一覧", "", FilesPlaceKind.RepositoryOverview);
    }

    /// <summary>ピンの表示名。所属ワークスペースフォルダーからの相対パスで、同名フォルダーを区別する。</summary>
    private static string LabelForPin(IReadOnlyList<string> folders, string path)
    {
        if (WorkspacePaths.FolderFor(folders, path) is not { } owner)
            return path;
        var relative = Path.GetRelativePath(owner, path).Replace('\\', '/');
        return folders.Count > 1 ? $"{FilePathRelations.FileNameOrPath(owner)}/{relative}" : relative;
    }
}
