using sk0ya.Loomo.Services;

namespace sk0ya.Loomo.App.ViewModels;

/// <param name="Staged">変更行（Added/Removed）がステージ済みか（作業ツリーの差分だけが持つ）。</param>
/// <param name="Owner">通しで読む（§24.50）ときの、その行のファイル。1 ファイルの表示では null（＝選択中のファイル）。</param>
public sealed record DiffRowVm(string Kind, string Text, bool Staged = false, DiffFileItem? Owner = null)
{
    /// <summary>行がパッチの 1 文字（<c>+</c>／<c>-</c>／空白）を頭に持つか（git の差分）。アドホック比較の行は本文そのもので false。
    /// 本文だけを比べる判定（移動したブロック・§24.70）が剥がすかどうかを決める。</summary>
    public bool Prefixed { get; init; }
}

/// <param name="LeftStaged">左の削除行がステージ済みか（作業ツリーの差分だけが持つ）。</param>
/// <param name="RightStaged">右の追加行がステージ済みか（同上）。</param>
public sealed record DiffSideRowVm(
    string LeftKind, string LeftText, string RightKind, string RightText,
    string LeftLine, string RightLine, bool LeftStaged = false, bool RightStaged = false);

/// <summary>作業ツリーの1ファイルの変更が、どこまでステージされているか。</summary>
public enum DiffStageState
{
    /// <summary>何もステージしていない（未追跡・コンフリクトもここ）。</summary>
    None,
    /// <summary>一部だけステージ済み。</summary>
    Partial,
    /// <summary>変更をすべてステージ済み。</summary>
    All,
}

/// <summary>Diff ペインが今どこから差分を取っているか。</summary>
public enum DiffSource
{
    /// <summary>Git（作業ツリー／コミット範囲）。</summary>
    Git,
    /// <summary>アドホック比較（<see cref="DiffComparison"/>）。ファイルにも Git にも依らない素材2つ。</summary>
    Compare,
}

/// <summary>
/// アドホック比較の素材：左＝旧、右＝新の任意テキスト2つ。エディタの選択・ターミナルの選択・
/// クリップボード・ディスク上のファイルなど、部屋の中の素材ならどれでも左右に置ける（設計書 §23.3）。
/// <paramref name="FilePath"/> は「この比較の出どころのファイル」（あれば）。エディタで開く・行へ飛ぶの宛先に使う。
/// <paramref name="FileIsLeft"/> は、そのファイルの中身が**左右どちらの側**かを表す（既定は右＝新側。
/// git 差分と同じ向き）。「ファイル ↔ クリップボード」のようにファイルが左のときは true にする。
/// これを取り違えると「この行をエディタで開く」が反対側の行番号へ飛ぶ。
/// </summary>
public sealed record DiffComparison(
    string LeftTitle, string LeftText, string RightTitle, string RightText, string FilePath = "",
    bool FileIsLeft = false)
{
    /// <summary>一覧に出す見出しを左右の題の代わりに使うとき（フォルダー比較の相対パス、§24.5.3）。</summary>
    public string? Label { get; init; }

    /// <summary>一覧の行の印（フォルダー比較の「追加」「削除」）。空なら差分の有無から決める。</summary>
    public string Badge { get; init; } = "";

    /// <summary>あらかじめ数えた追加・削除の行数。まとめて積む比較（フォルダー比較）は裏で数えておき、
    /// 一覧を組み直すたびに UI スレッドで全件の差分を取り直さないようにする。null なら一覧を作るときに数える。</summary>
    public (int Added, int Removed)? Stat { get; init; }

    /// <summary>「見た」印（§24.107）を覚える見方。素材がファイルの決まった版同士（頼みごとの前と後＝§43.6 A3）で、
    /// 開き直しても同じ比較になるものだけが名乗る。null（既定）は印を付けない——クリップボードや選択との比較は一度きり。</summary>
    public string? ViewedScope { get; init; }

    public DiffComparison Swapped()
        => new(RightTitle, RightText, LeftTitle, LeftText, FilePath, !FileIsLeft)
        {
            Label = Label,
            Badge = Badge switch { "追加" => "削除", "削除" => "追加", _ => Badge },
            Stat = Stat is { } stat ? (stat.Removed, stat.Added) : null,
        };

    /// <summary>右側だけ別の素材へ差し替える。右がそのファイルだった比較（<see cref="FileIsLeft"/> が false）では
    /// 出どころのファイルも一緒に手放す——残すと「右はもう別物なのに、行はそのファイルの行番号として開く」
    /// 取り違えになるため。</summary>
    public DiffComparison WithRight(string title, string text)
        => this with { RightTitle = title, RightText = text, FilePath = FileIsLeft ? FilePath : "", Badge = "", Stat = null, ViewedScope = null };

    /// <summary>ファイル一覧に出す見出し（どちらとどちらを比べているか）。</summary>
    public string DisplayPath => Label ?? $"{LeftTitle} ↔ {RightTitle}";

    /// <summary>差分本体の上に出す帯（どちらが左でどちらが右か）。</summary>
    public string Caption => $"◀ 左: {LeftTitle}　　右: {RightTitle} ▶";
}

public sealed class DiffFileItem
{
    /// <summary>作業ツリーの変更の項目が属するリポジトリの根（§40.8.5）。差分・ステージ・破棄・競合の操作はこのリポジトリの
    /// 窓口へ回す（<see cref="Services.DiffRepositoryRouting.ForItem"/>）。null は「選んでいるリポジトリ」（比較基準・コミット範囲の項目）。</summary>
    public string? RepositoryRoot { get; init; }

    public required string FullPath { get; init; }
    public required string DisplayPath { get; init; }
    public required string Badge { get; init; }
    /// <summary>印の色分けに使う変更の種類（Modified / Added / Deleted。どれでもなければ空）。ステージの進み具合が付いた印でも種類だけを見る。</summary>
    public string ChangeKind => Badge switch
    {
        "追加" or ['A' or 'C' or '?', ..] => "Added",
        "削除" or ['D' or 'U', ..] => "Deleted",
        ['M', ..] => "Modified",
        _ => "",
    };
    public string Stats { get; init; } = "";
    public string FileName => Path.GetFileName(FullPath);
    /// <summary>アドホック比較の項目なら、その素材そのもの（ストックに入っている実体を指す）。
    /// 一覧は更新のたびに作り直されるので、「どの比較か」は表示名やパスではなくこの参照で追う
    /// ——比較はパスを持たないことがあり、同じファイルの比較を複数ストックすることもあるため。</summary>
    public DiffComparison? Comparison { get; init; }
    /// <summary>アドホック比較（<see cref="DiffComparison"/>）の項目。Git には紐づかない。</summary>
    public bool IsCompare => Comparison is not null;
    /// <summary><see cref="FullPath"/> のファイルの中身が左側にあるか（既定は右＝新側。git 差分と同じ向き）。
    /// 差分の行から実ファイルの行番号を引くとき、どちら側の行番号を読むかを決める。</summary>
    public bool FileIsLeft { get; init; }
    public string? OldContent { get; init; }
    public string? NewContent { get; init; }
    public GitChangeEntry? Entry { get; init; }
    /// <summary>作業ツリーの変更として破棄できる項目か（Git の作業ツリー項目だけが持つ）。</summary>
    public bool CanDiscard => Entry is not null;
    /// <summary>ファイルとして Claude Code へ渡せるか（§24.112）。アドホック比較はクリップボードなどの素材で、渡す場所が無い。</summary>
    public bool CanHandToClaude => !IsCompare && FullPath.Length > 0;
    /// <summary>作業ツリーの項目のステージの進み具合（一覧の印）。差分本体は常に HEAD↔作業ツリーの1枚で、
    /// ステージしても行は消えず、行ごとの印（<see cref="DiffRowVm.Staged"/> など）が変わる。</summary>
    public DiffStageState Stage { get; init; }
    public GitCommitFileChange? CommitFile { get; init; }

    /// <summary>比較基準（ブランチ／分岐点）に対する変更なら、その変更と基準 ref。
    /// 差分本体は<b>この ref</b> で引く——基準を切り替えた直後に古い ref で引く取り違えを型で防ぐ。
    /// 作業ツリー項目（<see cref="Entry"/>）とは排他で、こちらが非 null の項目には
    /// ステージ／破棄／行単位の適用は存在しない（<see cref="CanDiscard"/> が false のまま）。</summary>
    public GitCompareFile? CompareBaseFile { get; init; }

    /// <summary>渡されたファイル（<see cref="NormalizePath"/> した絶対パス）のどれかか。名前を変えたものは元の名前でも当てる。</summary>
    internal bool IsAnyOf(IReadOnlySet<string> paths, string root)
        => (FullPath.Length > 0 && paths.Contains(NormalizePath(FullPath)))
           || (CommitFile?.OrigPath is { Length: > 0 } orig && paths.Contains(NormalizePath(Path.Combine(RepositoryRoot ?? root, orig))));

    /// <summary>比べるためのパスの形（区切りを \ に揃えた絶対パス）。</summary>
    internal static string NormalizePath(string path)
    {
        try { return Path.GetFullPath(path).TrimEnd('\\', '/'); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return path; }
    }
}
