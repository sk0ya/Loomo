using sk0ya.Loomo.Core.Diff;
using sk0ya.Loomo.Services;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>
/// 「この差分を見せてほしい」という要求そのもの（<b>何を</b>だけを持ち、<b>どこへ出すか</b>は持たない）。
///
/// <para>出し先（Diff ペイン／別ウィンドウ）を決めるのはホスト（<c>ShellWindow.ShowDiff</c>）の仕事で、
/// 素材を送る側（Git・エディタ・エクスプローラー）はペインの VM を直接書き換えない——書き換えてから
/// 「ペインを出して」と頼む作りだと、ペインが隠れているときの逃げ道（別ウィンドウ）が選べず、
/// 頼む側の数だけ同じ判断が散らばるため（設計書 §23.3 の「渡す側が見せ方を決める」の続きで、
/// 渡す側が決めるのは素材まで）。</para>
///
/// <para>受け手は <see cref="DiffSessionViewModel.ShowAsync"/> ひとつ。ペインの VM でも切り離し
/// ウィンドウの VM でも<b>同じ要求が同じように開く</b>ことが要点で、そうでないと「隠れていたら
/// 別ウィンドウ」が別機能になってしまう。</para>
/// </summary>
public abstract record DiffOpenTarget
{
    private DiffOpenTarget() { }   // 派生はこの中の9つだけ（受け手の振り分けを閉じた集合にする）

    /// <summary>切り離しウィンドウのタブ名。<b>短く</b>——タブは何枚も並ぶので、長いと隣が潰れて
    /// どれがどれだか分からなくなる。ハッシュは7桁、飾りの語（「コミット」「作業ツリー」）は落とし、
    /// それでも長ければ末尾を詰める。</summary>
    public string WindowTitle => TitleFor(IconPath);

    /// <summary>窓の中で見ているファイルが変わったときのタブ名（「次の差分」でファイルを跨いだとき）。
    /// 種別ごとの短い添え字（@ハッシュ 等）は保つ——どの差分の中に居るのかが消えないように。</summary>
    public abstract string TitleFor(string? path);

    /// <summary>窓の中でいま見ているものに合わせたタブ名。コミット（範囲・2点比較）を開いた窓でも、札の × で
    /// 外して作業ツリーを見ている間（<paramref name="gitTargetLabel"/> が空）は作業ツリーと同じくファイル名だけを
    /// 名乗る——開いたときの「@ハッシュ」のままだと、作業ツリーを見ているのにコミットを見ているように読める。</summary>
    public string TitleFor(string? path, string gitTargetLabel)
        => this is (CommitRange or CommitFile or PointsRange) && gitTargetLabel.Length == 0
            ? Trim(FileName(path))
            : TitleFor(path);

    /// <summary>この差分の出どころのファイル（タブのアイコンに使う。無ければ空）。</summary>
    public virtual string IconPath => "";

    /// <summary>この差分を見せた Claude Code が居るターミナルのタブ（札・パレット・<c>show_diff</c> から開いたとき）。
    /// 本文の右クリック「Claude Code に頼む」の宛先になる。Claude と関わりの無い差分では null。</summary>
    public Guid? ClaudeTabId { get; init; }

    /// <summary>Git のコミット範囲（1コミットなら <paramref name="FromHash"/> は null）。</summary>
    public sealed record CommitRange(string? FromHash, string ToHash, string Label) : DiffOpenTarget
    {
        public override string TitleFor(string? path) => Trim(WithFile(path, Range));

        private string Range => FromHash is null
            ? $"@{Short(ToHash)}" : $"@{Short(FromHash)}→{Short(ToHash)}";
    }

    /// <summary>
    /// 2点比較（ブランチ・タグ・ワークツリーの作業中の状態のどれでも）。<see cref="CommitRange"/> と違って
    /// まだハッシュに解決していない——作業ツリーを固めるのは大きなリポジトリでは分単位かかり得るので、
    /// 解決は<b>受け手（Diff ペイン）が進捗と中止付きで</b>行う。頼む側で待たせると、ペインには何も出ないまま
    /// 時間だけが過ぎ、止める手段も無い。<paramref name="FromMergeBase"/> なら左は分岐点に置き換わる
    /// （＝右が分かれてから入れた変更だけ）。
    /// </summary>
    public sealed record PointsRange(
        GitCompareEndpoint From, GitCompareEndpoint To, bool FromMergeBase, string Label) : DiffOpenTarget
    {
        public override string TitleFor(string? path) => Trim(WithFile(path, $" ⇄ {Label}"));
    }

    /// <summary>1コミットの1ファイル。<paramref name="LineInCommit"/> はコミット時点の新側行番号
    /// （1始まり。0なら通常の「最初の変更へ」）。<paramref name="FromHash"/> を渡すと
    /// 範囲（FromHash → Hash。Git ペインで複数コミットを選んだとき）の中の1ファイルになる。</summary>
    public sealed record CommitFile(string Hash, string Label, string? Path, int LineInCommit, string? FromHash = null)
        : DiffOpenTarget
    {
        public override string TitleFor(string? path) => Trim(WithFile(path, FromHash is null
            ? $"@{Short(Hash)}" : $"@{Short(FromHash)}→{Short(Hash)}"));
        public override string IconPath => Path ?? "";
    }

    /// <summary>作業ツリーの1ファイル（ステージ済み／未ステージ）。</summary>
    public sealed record WorkingTreeFile(GitChangeEntry Entry, bool IsStaged) : DiffOpenTarget
    {
        // 作業ツリーは部屋の既定の文脈なので、名乗らずファイル名だけでよい。
        public override string TitleFor(string? path) => Trim(FileName(path) is { Length: > 0 } name
            ? name : FileName(Entry.Path));
        public override string IconPath => Entry.Path;
    }

    /// <summary>
    /// 比較基準（ブランチ・分岐点・ワークツリー・リビジョン）に対する<b>作業ツリー</b>の差分。
    /// コミット範囲と違って右側は作業ツリーそのものなので、そのまま編集できる。基準の選択は
    /// Git パネルと共有の <see cref="GitCompareBaseViewModel"/> に書かれる（ペインでも窓でも同じ基準になる）。
    /// <paramref name="Label"/> はタブ名に添える短い相手の名前（<c>main</c>・<c>feature-x</c>・<c>abc1234</c>）。
    /// </summary>
    public sealed record CompareBase(GitCompareBaseSelection Selection, string Label) : DiffOpenTarget
    {
        public override string TitleFor(string? path) => Trim(WithFile(path, $" ⇄ {Label}"));
    }

    /// <summary>アドホック比較（クリップボード ↔ 選択範囲 など。Git には紐づかない）。</summary>
    public sealed record Comparison(DiffComparison Value) : DiffOpenTarget
    {
        // 「A ↔ B」は両側とも説明的で長くなりがちなので、タブでは左右をそれぞれ詰めて並べる。
        public override string TitleFor(string? path)
            => $"{Trim(Value.LeftTitle, Half)} ↔ {Trim(Value.RightTitle, Half)}";
        public override string IconPath => Value.FilePath;
    }

    /// <summary>まとまった比較（フォルダー同士の比較、§24.5.3）。1ファイル1件の比較を並びのまま積む。</summary>
    public sealed record ComparisonSet(IReadOnlyList<DiffComparison> Values, string LeftTitle, string RightTitle) : DiffOpenTarget
    {
        public override string TitleFor(string? path) => $"{Trim(LeftTitle, Half)} ↔ {Trim(RightTitle, Half)}";
    }

    /// <summary>
    /// 頼みごと単位の差分（§43.6 A3）：Claude Code への 1 つの頼みごとが書き換えたファイルを、頼みごとの前と後で比べる。
    /// 中身は記録から組んだ素材（<see cref="DiffComparison"/>）で Git には紐づかない。<paramref name="Head"/> は頼みごとの 1 行目。
    /// </summary>
    public sealed record Request(IReadOnlyList<DiffComparison> Values, string Head) : DiffOpenTarget
    {
        public override string TitleFor(string? path) => Trim(WithFile(path, $" ← {Head}"));
    }

    /// <summary>
    /// 起点から先の変更（§15.4）：<paramref name="RepositoryRoot"/>（ワークツリーならその根）の <paramref name="FromRef"/>
    /// （含まない）から <paramref name="ToRef"/> まで。<paramref name="ToRef"/> が null なら作業中の状態まで（コミット済みと
    /// 未コミットの両方）。Diff のペインはこの範囲のコミットをコミット一覧に並べ、そこから 1 つ・一部だけに絞れる。
    /// ターミナルの札（Claude がこのセッションでした変更）と MCP の <c>show_diff</c> が使う。<paramref name="Caption"/> はコミット一覧の
    /// 見出しの下に出す「何の範囲か」（null なら起点のハッシュから組む）。
    /// </summary>
    public sealed record CommitScope(string RepositoryRoot, string FromRef, string? ToRef, string Label, string? Caption = null) : DiffOpenTarget
    {
        public override string TitleFor(string? path) => Trim(WithFile(path, $" ⇄ {Label}"));

        /// <summary>同じ会話で触ったほかの場所（自分も含む・§15.4.1）。コミット一覧の見出しで切り替えられる。2 つ以上のときだけ出す。</summary>
        public IReadOnlyList<CommitScope> Places { get; init; } = [];

        /// <summary>この会話で Claude が作ったコミット（完全なハッシュ）。コミット一覧で印を付ける。</summary>
        public IReadOnlyCollection<string> SessionCommits { get; init; } = [];

        /// <summary>場所の切り替えに出す短い名前（リポジトリ・ワークツリーの名前）。</summary>
        public string PlaceName { get; init; } = "";

        /// <summary>この会話のファイル（絶対パス・§15.4）。あれば一覧に「この会話のファイル／すべて」の切り替えを出し、この会話のファイルから見せる。
        /// null は切り替えなし（全部を見せる）。</summary>
        public IReadOnlyCollection<string>? SessionFiles { get; init; }

        /// <summary>Claude Code が付けた読む順（§15.4.4）。あればファイル一覧の代わりに章を並べて開く。</summary>
        public IReadOnlyList<DiffChapter> Chapters { get; init; } = [];

        /// <summary>章を差分に当て終えたとき、食い違いを 1 度だけ返す先（<c>show_diff</c> の返事に使う）。</summary>
        public Action<DiffChapterGaps>? ChaptersApplied { get; init; }

        /// <summary>同じ会話が、同じ場所の同じ範囲を指しているか。</summary>
        public bool IsSameRangeAs(CommitScope other)
            => string.Equals(RepositoryRoot, other.RepositoryRoot, StringComparison.OrdinalIgnoreCase)
               && (FromRef, ToRef, ClaudeTabId) == (other.FromRef, other.ToRef, other.ClaudeTabId);
    }

    /// <summary>タブ名の上限。日本語混じりでも一目で読める程度に詰める。</summary>
    private const int MaxTitle = 28;
    /// <summary>「A ↔ B」の片側ぶん（区切りを入れて全体が <see cref="MaxTitle"/> に収まる長さ）。</summary>
    private const int Half = (MaxTitle - 3) / 2;

    /// <summary>ファイル名＋添え字。ファイルが分からないときは添え字だけ（先頭の <c>@</c> は残す）。</summary>
    private static string WithFile(string? path, string suffix)
        => FileName(path) is { Length: > 0 } name ? name + suffix : suffix;

    private static string FileName(string? path)
        => string.IsNullOrWhiteSpace(path) ? "" : System.IO.Path.GetFileName(path);

    /// <summary>コミットハッシュは7桁に詰める（タブで全長は読めず、7桁で十分に見分けが付く）。</summary>
    internal static string Short(string? hash)
        => hash is { Length: > 7 } long_ ? long_[..7] : hash ?? "";

    /// <summary>長すぎる見出しの末尾を詰める（頭は残す——先頭にファイル名が来るため）。</summary>
    private static string Trim(string text, int max = MaxTitle)
        => text.Length <= max ? text : text[..(max - 1)] + "…";
}
