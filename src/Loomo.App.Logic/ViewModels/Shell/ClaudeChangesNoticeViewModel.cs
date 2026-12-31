using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using sk0ya.Loomo.Services.ClaudeCode;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>1 つの場所の変わったファイルの数（§15.4）：<see cref="Session"/> はこの会話のファイル（<see cref="ClaudeWorkScope.SessionFiles"/>）、
/// 残り（<see cref="Other"/>）は同じリポジトリのほかの変更（ほかのタブの Claude・人の手・コマンド）。</summary>
public readonly record struct ClaudeFileCounts(int Session, int Total)
{
    public int Other => Math.Max(0, Total - Session);

    /// <summary>「ほかの変更」の説明（札の数にマウスを載せたとき）。</summary>
    public const string OtherExplanation =
        "ほかの変更：同じリポジトリにある、この会話が書いていない作業中の変更（ほかのタブの Claude・手での編集）。"
        + "この会話のコマンドを動かしていた間に変わったファイルは、この会話のファイルに入ります。";
}

/// <summary>札の 1 行（§15.4.1）：会話で触った場所の 1 つ（リポジトリ・ワークツリー）か、git の外に書いたファイルのまとまり。</summary>
public sealed partial class ClaudeChangesPlace : ObservableObject
{
    public required string Name { get; init; }
    public required string Detail { get; init; }
    /// <summary>リポジトリなら範囲。git の外のまとまりなら null（<see cref="OutsideGitFiles"/> を見る）。</summary>
    public ClaudeWorkScope? Scope { get; init; }
    public IReadOnlyList<string> OutsideGitFiles { get; init; } = [];
    /// <summary>見せられるか。まだコミットが無いリポジトリは押せない行にする（見つからない場所は行にしない）。</summary>
    public bool CanShow { get; init; } = true;
    public string ToolTip { get; init; } = "";

    /// <summary>Git ペインで見られるか：リポジトリの行で、コミットが 1 つ以上あるもの（git の外のまとまり・まだコミットが無いリポジトリは押せない）。</summary>
    public bool CanShowInGit => Scope is { Missing: false };

    /// <summary>「Git」のツールチップ（押せないときは理由）。</summary>
    public string GitToolTip => Scope is null ? "git の外に書いたファイルなので、Git ペインには出せません"
        : !CanShowInGit ? "まだ 1 つもコミットが無いので、Git ペインの履歴に出せるものがありません"
        : Scope.SessionCommits.Count > 0 ? "この場所のリポジトリを Git ペインに出し、この会話で Claude が作ったコミットを履歴で選ぶ"
        : "この場所のリポジトリを Git ペインに出す（この会話のコミットはまだ無く、作業中の変更だけ）";

    /// <summary>この札から一度見た（続けてほかの行も見るので、どれを見たかを残す）。</summary>
    [ObservableProperty] private bool _viewed;
}

/// <summary>
/// ターミナルの札（§15.4）：そのタブの Claude の会話で変えたもの（会話全体）があれば、書いた時点とターンの終わりにターミナルの右上に出す。
/// 触った場所が 1 つなら「Claude が N ファイルを変更しました・コミット M（場所）… 差分」の 1 行、2 つ以上（別のリポジトリ・ワークツリー・
/// git の外）なら場所ごとの行を並べ、行ごとに差分を見られる（Diff は 1 つの場所ずつ・§15.4.1）。
/// 札はタブごとに 1 枚（読み直すたびに置き換わる）で、前に出ているタブの札だけを見せる。
/// 閉じるで隠れる（次の頼みごとでは消さない——中身は会話全体なので古くならない）。1 つだけの札は差分を見ても隠れる。
/// 隠した札はペインヘッダーの「差分」（<see cref="ToggleCommand"/>）で出し直せる。人が隠した（×・ヘッダー）タブでは、出し直すまで新しい札も出さない。札が消えるのはタブを閉じたときと、見せるものが無くなったときだけ。
/// フォーカスは取らない。UI スレッド専用。
/// </summary>
public sealed partial class ClaudeChangesNoticeViewModel : ObservableObject
{
    private sealed record Notice(string Message, string? MessageToolTip, IReadOnlyList<ClaudeChangesPlace> Places);

    private readonly Dictionary<Guid, Notice> _byTab = new();
    /// <summary>札はあるが隠しているタブ（閉じた・1 つだけの札で差分を見た）。</summary>
    private readonly HashSet<Guid> _hidden = new();
    /// <summary>人が札を隠した（×・ヘッダーの「差分」）タブ。出し直すまで、Claude が続けて変えても札は出さない（中身は更新する）。
    /// 札の「差分」で隠れただけのタブは入れない。</summary>
    private readonly HashSet<Guid> _closedByUser = new();
    private Guid? _activeTab;

    [ObservableProperty] private bool _isVisible;
    [ObservableProperty] private string _message = "";
    /// <summary>1 行の札の説明（ほかの変更があるときだけ。無ければ null で、ツールチップを出さない）。</summary>
    [ObservableProperty] private string? _messageToolTip;
    [ObservableProperty] private bool _isSingle;
    /// <summary>前に出ているタブに札がある（出ていても隠していても）。ペインヘッダーの「差分」を出す。</summary>
    [ObservableProperty] private bool _hasNotice;

    /// <summary>場所ごとの行（2 つ以上のとき）。</summary>
    public RowCollection<ClaudeChangesPlace> Places { get; } = new();

    /// <summary>「差分」：この場所を Diff に出してほしい（2 つ目の引数は同じ会話のほかの場所）。</summary>
    public event Action<ClaudeChangesPlace, IReadOnlyList<ClaudeChangesPlace>>? ShowRequested;

    /// <summary>「Git」：この場所のリポジトリを Git ペインに出し、この会話のコミットを選んでほしい。</summary>
    public event Action<ClaudeChangesPlace>? GitRequested;

    /// <summary>1 つだけの札の「Git」のツールチップ（場所が 1 つでないときは空）。</summary>
    [ObservableProperty] private string _singleGitToolTip = "";

    /// <summary>タブの札を置く（同じタブの前の札は置き換わる）。<paramref name="fileCounts"/> はリポジトリの根 → 変わったファイルの数
    /// （この会話のもの・全体）。見せるものが無ければ置かない。</summary>
    public void Post(Guid tab, ClaudeWorkPlaces places, IReadOnlyDictionary<string, ClaudeFileCounts> fileCounts)
    {
        var rows = ClaudeChangesPlaces.BuildPlaces(places, fileCounts);
        if (rows.Count == 0)
        {
            Remove(tab);   // 隠した選択は残す（また変えたときに勝手に出さない）
            return;
        }
        var (message, toolTip) = IsSinglePlace(rows) ? ClaudeChangesPlaces.Headline(rows[0], fileCounts) : ("", null);
        _byTab[tab] = new Notice(message, toolTip, rows);
        if (!_closedByUser.Contains(tab))
            _hidden.Remove(tab);   // 新しい札は出す（人が隠したタブでは出し直すまで出さない）
        else
            _hidden.Add(tab);
        Refresh();
    }

    /// <summary>1 行の札（「差分」1 つ）にするか：見せられるリポジトリが 1 つだけ。見せられない 1 か所・git 管理外は行の形で出す。</summary>
    private static bool IsSinglePlace(IReadOnlyList<ClaudeChangesPlace> rows)
        => rows is [{ Scope: not null, CanShow: true }];

    /// <summary>タブを閉じた：札も、人が隠したことも忘れる。</summary>
    public void Dismiss(Guid tab)
    {
        _closedByUser.Remove(tab);
        Remove(tab);
    }

    /// <summary>そのタブの札を消す。出し直しもできなくなる。</summary>
    private void Remove(Guid tab)
    {
        _hidden.Remove(tab);
        if (_byTab.Remove(tab))
            Refresh();
    }

    /// <summary>前に出ているタブが替わった。</summary>
    public void ShowFor(Guid? tab)
    {
        _activeTab = tab;
        Refresh();
    }

    /// <summary>1 つだけの札の「差分」。見せたら札は役目を終える。</summary>
    [RelayCommand]
    private void ShowChanges()
    {
        if (Current is not ({ } tab, { } notice) || !IsSinglePlace(notice.Places))
            return;
        _hidden.Add(tab);
        Refresh();
        ShowRequested?.Invoke(notice.Places[0], notice.Places);
    }

    /// <summary>場所ごとの行の「差分」。札は残し（続けてほかの場所も見る）、見た印を付ける。</summary>
    [RelayCommand]
    private void ShowPlace(ClaudeChangesPlace? place)
    {
        if (place is not { CanShow: true } || Current is not (_, { } notice))
            return;
        place.Viewed = true;
        ShowRequested?.Invoke(place, notice.Places);
    }

    /// <summary>1 つだけの札の「Git」。札は隠さない（続けて「差分」も押せるように）。</summary>
    [RelayCommand]
    private void ShowSingleInGit()
    {
        if (Current is (_, { } notice) && IsSinglePlace(notice.Places) && notice.Places[0] is { CanShowInGit: true } place)
            GitRequested?.Invoke(place);
    }

    /// <summary>場所ごとの行の「Git」。札は残し、見た印を付ける。</summary>
    [RelayCommand]
    private void ShowPlaceInGit(ClaudeChangesPlace? place)
    {
        if (place is not { CanShowInGit: true } || Current is null)
            return;
        place.Viewed = true;
        GitRequested?.Invoke(place);
    }

    /// <summary>×：札を隠す。ペインヘッダーの「差分」で出し直すまで、このタブでは出さない。</summary>
    [RelayCommand]
    private void Close()
    {
        if (Current is not ({ } tab, _) || !_hidden.Add(tab))
            return;
        _closedByUser.Add(tab);
        Refresh();
    }

    /// <summary>ペインヘッダーの「差分」：札を出す／隠す。</summary>
    [RelayCommand]
    private void Toggle()
    {
        if (Current is not ({ } tab, _))
            return;
        if (_hidden.Remove(tab))
            _closedByUser.Remove(tab);
        else
        {
            _hidden.Add(tab);
            _closedByUser.Add(tab);
        }
        Refresh();
    }

    /// <summary>前に出ているタブとその札。</summary>
    private (Guid Tab, Notice Notice)? Current => _activeTab is { } tab && _byTab.TryGetValue(tab, out var notice) ? (tab, notice) : null;

    private void Refresh()
    {
        HasNotice = Current is not null;
        var notice = Current is ({ } tab, { } found) && !_hidden.Contains(tab) ? found : null;
        Message = notice?.Message ?? "";
        MessageToolTip = notice?.MessageToolTip;
        IsSingle = notice is not null && IsSinglePlace(notice.Places);
        SingleGitToolTip = IsSingle ? notice!.Places[0].GitToolTip : "";
        Places.ReplaceAll(notice is null || IsSingle ? [] : notice.Places);
        IsVisible = notice is not null;
    }
}
