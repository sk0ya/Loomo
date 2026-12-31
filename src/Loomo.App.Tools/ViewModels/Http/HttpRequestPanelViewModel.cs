using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using sk0ya.Loomo.Core.Http;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>.http パネルのリクエスト1行（§24.30）。</summary>
public sealed partial class HttpRequestRowViewModel : ObservableObject
{
    public HttpRequestRowViewModel(HttpRequestBlock block, string key)
    {
        _block = block;
        Key = key;
    }

    public string Key { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Method), nameof(Url), nameof(Label))]
    private HttpRequestBlock _block;

    public string Method => Block.Method;

    /// <summary>書かれたままの URL（<c>{{host}}</c> を残す——ファイルと見比べるための表示）。</summary>
    public string Url => Block.Url;

    /// <summary>名前か見出し（無ければ空）。</summary>
    public string Label => Block.Name is { } name ? "@" + name : Block.Title ?? "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusBadge), nameof(IsFailure), nameof(HasResult))]
    private HttpExchangeResult? _result;

    [ObservableProperty] private bool _isRunning;

    public bool HasResult => Result is not null;
    public bool IsFailure => Result is { } r && !r.IsSuccess;

    /// <summary>行の右端に出す最後の結果（「200」「×」）。</summary>
    public string StatusBadge => Result switch
    {
        null => "",
        { StatusCode: { } code } => code.ToString(),
        _ => "×",
    };
}

/// <summary>
/// .http パネル（§24.30）。リクエストの一覧と、選んだリクエストの最後の応答。送受信と応答の保持は
/// <see cref="HttpEditorSupport"/>（工場）が持ち、ここはそれを1表示面ぶんに映すだけ。
/// </summary>
public sealed partial class HttpRequestPanelViewModel : ObservableObject
{
    private readonly HttpEditorSupport _owner;
    private HttpRequestDocument _document = new(new Dictionary<string, string>(), []);

    public HttpRequestPanelViewModel(HttpEditorSupport owner) => _owner = owner;

    public RowCollection<HttpRequestRowViewModel> Requests { get; } = new();

    [ObservableProperty] private string? _filePath;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    [NotifyCanExecuteChangedFor(nameof(SendSelectedCommand))]
    private HttpRequestRowViewModel? _selected;

    partial void OnSelectedChanged(HttpRequestRowViewModel? value) => RaiseResultChanged();

    /// <summary>応答の欄でヘッダーを見せるか（既定は本文）。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ResultText))]
    private bool _showHeaders;

    public bool HasResult => Result is not null;
    public bool IsResultFailure => Result is { } r && !r.IsSuccess;

    /// <summary>送れなかった（応答が無い）。欄には理由の文が出る。</summary>
    public bool IsResultError => Result?.Error is not null;

    /// <summary>応答の1行目（「200 OK」）。</summary>
    public string ResultStatus => Result?.StatusLine ?? "";

    /// <summary>応答の添え書き（「123 ms · 4.2 KB · HTTP/1.1 · 14:03:21」）。</summary>
    public string ResultMeta => Result is { } r ? HttpResponseText.Meta(r) : "";

    /// <summary>欄の中身（本文かヘッダー。送れなかったときはその理由）。</summary>
    public string ResultText => Result switch
    {
        null => "",
        { Error: { } error } => error,
        { } r when ShowHeaders => HttpResponseText.HeadersText(r),
        { IsTruncated: true } r => r.DisplayBody + "\n\n…（大きいので途中までです。全文は「エディタで開く」）",
        { } r => r.DisplayBody,
    };

    /// <summary>送る前に解決できなかった変数（送った URL・ヘッダーに <c>{{…}}</c> が残っている）。</summary>
    public string? ResultWarning => Result?.Request.Unresolved is { Count: > 0 } names
        ? $"未定義の変数: {string.Join(", ", names)}"
        : null;

    /// <summary>送った先（変数を解決した URL）。</summary>
    public string ResultRequestLine => Result is { } r ? $"{r.Request.Method} {r.Request.Url}" : "";

    private static readonly string[] ResultProperties =
        [nameof(Result), nameof(HasResult), nameof(IsResultFailure), nameof(IsResultError), nameof(ResultStatus), nameof(ResultMeta),
            nameof(ResultText), nameof(ResultWarning), nameof(ResultRequestLine), nameof(HasPrevious)];

    private void RaiseResultChanged()
    {
        foreach (var name in ResultProperties) OnPropertyChanged(name);
    }

    public bool HasSelection => Selected is not null;
    public bool IsEmpty => Requests.Count == 0;

    /// <summary>選んだリクエストの最後の応答。</summary>
    public HttpExchangeResult? Result => Selected?.Result;

    /// <summary>エディタの本文が変わった（PrepareAsync の反映）。行は鍵で突き合わせて使い回し、選択と応答を保つ。</summary>
    public void Update(string filePath, HttpRequestDocument document)
    {
        var fileChanged = !string.Equals(FilePath, filePath, StringComparison.OrdinalIgnoreCase);
        _document = document;
        FilePath = filePath;
        var selectedKey = fileChanged ? null : Selected?.Key;
        var existing = fileChanged
            ? new Dictionary<string, HttpRequestRowViewModel>()
            : Requests.GroupBy(r => r.Key).ToDictionary(g => g.Key, g => g.First());

        var rows = new List<HttpRequestRowViewModel>(document.Requests.Count);
        foreach (var block in document.Requests)
        {
            var key = HttpEditorSupport.KeyOf(document, block);
            if (existing.Remove(key, out var row))
                row.Block = block;
            else
                row = new HttpRequestRowViewModel(block, key);
            TakeState(row, filePath);
            rows.Add(row);
        }
        Requests.ReplaceIfChanged(rows);   // 同じ並びなら触らない（ListBox の選択とスクロールを揺らさない）
        Selected = rows.FirstOrDefault(r => r.Key == selectedKey) ?? (Selected is { } s && rows.Contains(s) ? s : rows.FirstOrDefault());
        OnPropertyChanged(nameof(IsEmpty));
        RaiseResultChanged();
    }

    /// <summary>工場から「状態が変わった」。自分のファイルの行だけ引き直す。</summary>
    public void Refresh(HttpRequestStateChanged change)
    {
        foreach (var row in RowsOf(change))
            TakeState(row, FilePath!);
        if (RowsOf(change).Contains(Selected))
            RaiseResultChanged();
    }

    private void TakeState(HttpRequestRowViewModel row, string filePath)
    {
        row.Result = _owner.LastResult(filePath, row.Key);
        row.IsRunning = _owner.IsRunning(filePath, row.Key);
    }

    /// <summary>知らせが自分のファイルのものなら、その行。</summary>
    private IEnumerable<HttpRequestRowViewModel> RowsOf(HttpRequestStateChanged change)
        => FilePath is not null && HttpEditorSupport.Normalize(FilePath) == change.File ? Requests.Where(r => r.Key == change.Key) : [];

    /// <summary>キャレットから送った行を選んで見せる。</summary>
    public void Select(HttpRequestStateChanged change)
    {
        if (RowsOf(change).FirstOrDefault() is { } row)
            Selected = row;
    }

    // 走っている間も押せること——同じボタンが ■（取り消し）になり、他の行も送れる。
    // 既定の AsyncRelayCommand は実行中 CanExecute=false になり、■ が押せず全行が 100 秒待ちになる。
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task Send(HttpRequestRowViewModel? row)
    {
        if (row is null || FilePath is null)
            return;
        Selected = row;
        if (_owner.IsRunning(FilePath, row.Key))
        {
            _owner.Cancel(FilePath, row.Key);
            row.IsRunning = false;
            return;
        }
        await _owner.SendAsync(FilePath, _document, row.Block);
    }

    [RelayCommand(CanExecute = nameof(HasSelection), AllowConcurrentExecutions = true)]
    private Task SendSelected() => Send(Selected);

    [RelayCommand]
    private void OpenInEditor()
    {
        if (Result is { } result)
            _owner.RequestOpenInEditor(new HttpResponseMaterial(HttpResponseText.MaterialTitle(result), HttpResponseText.Formatted(result), result));
    }

    /// <summary>応答の中の URL をブラウザペインで開く（Ctrl+クリック・右クリック、§24.30.1）。</summary>
    public void OpenUrl(string url) => _owner.RequestOpenUrl(url);

    /// <summary>応答の中の URL を、いま選んでいるリクエストの後ろへ GET として書き足す（§24.30.1）。</summary>
    public void AppendUrlAsRequest(string url)
    {
        if (FilePath is { } path && Selected is { } row)
            _owner.RequestAppend(new HttpAppendRequest(path, row.Key, row.Block, url));
    }

    /// <summary>選んだリクエストに、最後の応答の 1 つ前の応答があるか（「前の応答と比べる」を出すか・§24.30.3）。</summary>
    public bool HasPrevious => FilePath is { } path && Selected is { } row && _owner.PreviousResult(path, row.Key) is not null;

    /// <summary>最後の応答を、その前の応答と Diff ペインで並べる（左＝前、右＝最後）。本文は整形して、先頭に状態の行を置く。</summary>
    [RelayCommand]
    private void CompareWithPrevious()
    {
        if (FilePath is not { } path || Selected is not { } row || Result is not { } latest
            || _owner.PreviousResult(path, row.Key) is not { } previous)
            return;
        _owner.RequestCompare(new HttpResponseComparison(HttpResponseText.Comparison(previous, latest)));
    }

    [RelayCommand]
    private void CopyBody()
    {
        if (Result is not { } result)
            return;
        try { Clipboard.SetText(ShowHeaders ? HttpResponseText.HeadersText(result) : HttpResponseText.Formatted(result)); }
        catch { /* クリップボード占有中は無視 */ }
    }
}
