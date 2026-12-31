using CommunityToolkit.Mvvm.ComponentModel;
using sk0ya.Loomo.App.Services;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>列設定を表示・編集する行。</summary>
public sealed partial class FilesColumnSetting : ObservableObject
{
    public FilesColumnSetting(FilesColumnKey key, string label, double defaultWidth, bool canHide)
    {
        Key = key;
        Label = label;
        DefaultWidth = defaultWidth;
        CanHide = canHide;
        _width = defaultWidth;
    }

    public FilesColumnKey Key { get; }
    public string Label { get; }
    public double DefaultWidth { get; }
    public bool CanHide { get; }

    [ObservableProperty] private bool _isVisible = true;
    [ObservableProperty] private double _width;
}

/// <summary>ファイル一覧の1行。ツリー（<see cref="FileNodeViewModel"/>）と違い子を持たず、
/// 一覧・並べ替えのための素の値（サイズ・更新日時・種類）を持つ。アイコンはツリーと同じ
/// <see cref="FileIcons"/> から引く（種別ごとの共有インスタンスなので都度引いても配列参照ぶん）。</summary>
public sealed partial class FileEntryViewModel : ObservableObject, IFileItem
{
    private readonly int _iconIndex;

    public FileEntryViewModel(string fullPath, bool isDirectory, long size, DateTime modified, bool isHidden = false)
    {
        FullPath = fullPath;
        IsDirectory = isDirectory;
        var name = Path.GetFileName(fullPath.TrimEnd('\\', '/'));
        Name = string.IsNullOrEmpty(name) ? fullPath : name;
        IsHidden = isHidden;
        _size = size;
        _modified = modified;
        _iconIndex = FileIcons.IndexFor(fullPath, isDirectory);
    }

    public string FullPath { get; }
    public string Name { get; }
    public bool IsDirectory { get; }

    /// <summary>リポジトリの根のフォルダー行なら、その印（§40.8.2）。</summary>
    [ObservableProperty] private RepositoryChipViewModel? _repository;

    /// <summary>Git作業ツリー上の状態。リポジトリ外・未読込・クリーンは None。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GitStatusBadge))]
    [NotifyPropertyChangedFor(nameof(GitStatusTooltip))]
    private GitChangeKind _gitStatus;

    public string GitStatusBadge => GitStatus switch
    {
        GitChangeKind.Modified => "M",
        GitChangeKind.Untracked => "U",
        GitChangeKind.Conflicted => "C",
        GitChangeKind.Staged => "S",
        GitChangeKind.Ignored => "I",
        GitChangeKind.Added => "A",
        GitChangeKind.Deleted => "D",
        GitChangeKind.Renamed => "R",
        GitChangeKind.DirectoryChanged => "●",
        _ => "",
    };

    public string GitStatusTooltip => GitStatus switch
    {
        GitChangeKind.Modified => "変更",
        GitChangeKind.Untracked => "未追跡",
        GitChangeKind.Conflicted => "競合",
        GitChangeKind.Staged => "ステージ済み",
        GitChangeKind.Ignored => "無視対象",
        GitChangeKind.Added => "追加",
        GitChangeKind.Deleted => "削除",
        GitChangeKind.Renamed => "名前変更",
        GitChangeKind.DirectoryChanged => "配下に変更あり",
        _ => "クリーン／Git対象外",
    };

    /// <summary>隠し属性（またはシステム属性）が付いているか。<c>.git</c> のような作業に無関係な
    /// フォルダーは既定で伏せる（「隠しファイルを表示」で戻る）。</summary>
    public bool IsHidden { get; }

    /// <summary>バイト数（フォルダーは 0）。監視更新で既存インスタンスを再利用するため可変。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IconImage))]
    [NotifyPropertyChangedFor(nameof(LargeIconImage))]
    private ImageSource? _thumbnailImage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SizeText))]
    private long _size;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ModifiedText))]
    private DateTime _modified;

    /// <summary>サムネイルがまだ無い間も必ず通常アイコンを返す。これにより非同期取得中、
    /// 非対応形式、壊れたファイル、Shell 拡張の無い環境で表示が空白にならない。</summary>
    public ImageSource IconImage => ThumbnailImage ?? (IsDirectory
        ? ShellIcons.Folder ?? FileIcons.FolderImage(open: false)
        : ShellIcons.ForFile(Name) ?? FileIcons.ImageFor(_iconIndex));

    /// <summary>中・大アイコンの表示用。</summary>
    public ImageSource LargeIconImage => ThumbnailImage ?? (IsDirectory ? ShellIcons.LargeFolder : ShellIcons.LargeForFile(Name)) ?? IconImage;

    /// <summary>テーマの明暗が変わってアイコンの配色が入れ替わったとき、引き直させる。</summary>
    public void RefreshIcon() => OnPropertyChanged(nameof(IconImage));

    public string SizeText => IsDirectory ? "" : FormatSize(Size);

    public string ModifiedText => Modified == default ? "" : Modified.ToString("yyyy/MM/dd HH:mm");

    /// <summary>「種類」列。エクスプローラーと同じ種類名（<c>Markdown ソース ファイル</c> など）を
    /// シェルから引く。シェルが答えない環境では拡張子を大文字にしたものへ落ち、拡張子の無い
    /// ファイルは空欄にせず <c>ファイル</c> と書く（空欄は読み手には欠測に見える）。</summary>
    public string TypeText => ShellTypeNames.Describe(Name, IsDirectory);

    /// <summary>種類での並べ替えキー（表示と違い、比較が安定するよう小文字のまま）。</summary>
    public string TypeKey => IsDirectory ? "" : Path.GetExtension(Name).ToLowerInvariant();

    /// <summary>現在のグループ化方法に応じた、表示名と並び順を持つグループ値。</summary>
    public FilesGroupValue GroupValue(FilesGroupBy groupBy) => FilesListing.GroupValue(this, groupBy);

    private static string FormatSize(long bytes)
    {
        if (bytes < 1024)
            return $"{bytes} B";
        double value = bytes;
        foreach (var unit in new[] { "KB", "MB", "GB", "TB" })
        {
            value /= 1024;
            if (value < 1024)
                return value < 10 ? $"{value:0.0} {unit}" : $"{value:0} {unit}";
        }
        return $"{value:0} TB";
    }
}

/// <summary>パンくずの1区切り。クリックすると、その階層のフォルダー候補を開く。</summary>
/// <param name="Repository">この区切りがリポジトリの根なら、その印（§40.8.2）。</param>
public sealed record FilesBreadcrumb(string Name, string FullPath, bool IsLast, RepositoryChipViewModel? Repository = null);

/// <summary>「場所」候補の出どころ。表示の並び順もこの順（近いものから遠いものへ）。</summary>
public enum FilesPlaceKind
{
    /// <summary>ピン留め。ツリーと共有する（<see cref="IFolderPinStore"/>）。</summary>
    Pinned,
    /// <summary>Windows エクスプローラーのクイックアクセス。</summary>
    QuickAccess,
    /// <summary>ドライブのルート。</summary>
    Drive,
    /// <summary>ワークスペース（開いているもの・開いていないもの）。</summary>
    Workspace,
}

/// <summary>「場所」ポップアップの1項目。</summary>
public sealed record FilesPlace(string Name, string FullPath, FilesPlaceKind Kind)
{
    /// <summary>操作しているカラムに出ているワークスペースか。</summary>
    public bool IsCurrent { get; init; }

    /// <summary>タブとして開いているか（ワークスペースだけ）。</summary>
    public bool IsOpen { get; init; }

    /// <summary>フォルダーが見つからない。</summary>
    public bool IsMissing { get; init; }

    public string ToolTip => IsMissing ? $"{FullPath}\nフォルダーが見つかりません。" : FullPath;

    /// <summary>その場所だけのアイコン（ダウンロード・ドライブなど）。無ければふつうのフォルダー。</summary>
    public ImageSource? Icon { get; init; }

    public ImageSource IconImage => Icon ?? ShellIcons.Folder ?? FileIcons.FolderImage(open: false);

    /// <summary>同じ見出しの中に同じ名前があるときの補足（親フォルダー名）。</summary>
    public string Detail { get; init; } = "";
}

/// <summary>「場所」パネルの1グループ（見出し＋項目）。見出しを押すと畳める——クイックアクセスや
/// 開いていないワークスペースは長くなり、下の PC まで届かなくなるので。</summary>
public sealed partial class FilesPlaceGroup(string name, IReadOnlyList<FilesPlace> items) : ObservableObject
{
    public string Name { get; } = name;

    [ObservableProperty] private IReadOnlyList<FilesPlace> _items = items;
    [ObservableProperty] private bool _isExpanded = true;
}
