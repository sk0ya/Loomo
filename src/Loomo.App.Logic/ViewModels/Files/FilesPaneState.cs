namespace sk0ya.Loomo.App.ViewModels;

// ファイル一覧の表示の保存値（ワークスペースの状態に書かれるので部屋の土台に置く）。

/// <summary>ファイル一覧の表示形式。数値で保存されるため末尾追加のみ可。</summary>
public enum FilesDisplayMode
{
    /// <summary>名前・サイズ・更新日時・種類を列で表示する。</summary>
    Details,
    /// <summary>小さいアイコンと名前を1行に表示する。</summary>
    List,
    /// <summary>大きいアイコンをグリッド表示する。</summary>
    LargeIcons,
    /// <summary>中くらいのアイコンをグリッド表示する。</summary>
    MediumIcons,
    /// <summary>小さいアイコンをグリッド表示する。</summary>
    SmallIcons,
    /// <summary>アイコンと属性を横に並べる。</summary>
    Tiles,
}

/// <summary>表示形式選択コンボボックスの項目。</summary>
public sealed record FilesDisplayModeOption(FilesDisplayMode Value, string Label);

public static class FilesDisplayModes
{
    public static IReadOnlyList<FilesDisplayModeOption> Options { get; } =
    [
        new(FilesDisplayMode.Details, "詳細"),
        new(FilesDisplayMode.List, "一覧"),
        new(FilesDisplayMode.LargeIcons, "大アイコン"),
        new(FilesDisplayMode.MediumIcons, "中アイコン"),
        new(FilesDisplayMode.SmallIcons, "小アイコン"),
        new(FilesDisplayMode.Tiles, "タイル"),
    ];

    /// <summary>保存値や外部からの設定値を、実際に選択できる表示形式へ丸める。</summary>
    public static FilesDisplayMode Normalize(FilesDisplayMode value)
        => Options.Any(option => option.Value == value) ? value : FilesDisplayMode.Details;
}

/// <summary>ファイル一覧のグループ化方法。数値で保存されるため末尾追加のみ可。</summary>
public enum FilesGroupBy
{
    None,
    Type,
    Modified,
    Size,
}

/// <summary>グループ化選択コンボボックスの項目。</summary>
public sealed record FilesGroupByOption(FilesGroupBy Value, string Label);

public static class FilesGrouping
{
    public static IReadOnlyList<FilesGroupByOption> Options { get; } =
    [
        new(FilesGroupBy.None, "グループ化なし"),
        new(FilesGroupBy.Type, "種類／拡張子"),
        new(FilesGroupBy.Modified, "更新日"),
        new(FilesGroupBy.Size, "サイズ"),
    ];

    public static FilesGroupBy Normalize(FilesGroupBy value)
        => Options.Any(option => option.Value == value) ? value : FilesGroupBy.None;
}

/// <summary>詳細表示で使う列。数値で保存されるため末尾追加のみ可。</summary>
public enum FilesColumnKey
{
    Name,
    Size,
    Modified,
    Type,
}

/// <summary>列設定の保存値。未知の列、重複、極端な幅は復元時に無視・正規化する。</summary>
public sealed class FilesColumnSettingSnapshot
{
    public FilesColumnKey Key { get; set; }
    public bool IsVisible { get; set; } = true;
    public double Width { get; set; }
}

/// <summary>フォルダーごとの詳細列レイアウト。</summary>
public sealed class FilesColumnLayoutSnapshot
{
    public List<FilesColumnSettingSnapshot> Columns { get; set; } = new();
}
