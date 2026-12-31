using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using sk0ya.Loomo.Services.Lsp;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>
/// 設定オーバーレイ「言語サーバー (LSP)」セクションの ViewModel。エディタの拡張子→サーバー対応表
/// （<c>LspServerTable</c>）を一覧化し、各サーバーの導入状況（PATH 検出）を見せ、見えるターミナルでの
/// インストール・追加・削除・既定復帰を提供する。サーバー対応そのものの永続化はエディタ側が担うため、
/// ここは表示と操作の橋渡しに徹する。
/// </summary>
public sealed partial class LspSettingsViewModel : ToolSettingsViewModel
{
    private readonly LspManagementService _service;
    private readonly ILspServerRuntime? _workspace;
    private readonly LoomoSettings? _settings;
    private readonly SettingsStore? _store;
    private readonly Dispatcher _dispatcher;

    public RowCollection<LspServerRowViewModel> Servers { get; } = new();

    /// <summary>エクスプローラでの移動・改名に合わせて参照（import 等）を更新するかの選択肢。</summary>
    public IReadOnlyList<FileMoveReferenceUpdateChoice> FileMoveReferenceUpdates { get; } =
    [
        new(FileMoveReferenceUpdate.Prompt, "確認する（既定）"),
        new(FileMoveReferenceUpdate.Always, "常に更新する"),
        new(FileMoveReferenceUpdate.Never, "更新しない"),
    ];

    [ObservableProperty] private FileMoveReferenceUpdateChoice? _selectedFileMoveReferenceUpdate;

    public LspSettingsViewModel(
        LspManagementService service,
        ILspServerRuntime? workspace = null,
        LoomoSettings? settings = null,
        SettingsStore? store = null)
    {
        _service = service;
        _workspace = workspace;
        _settings = settings;
        _store = store;
        _selectedFileMoveReferenceUpdate = FileMoveReferenceUpdates.FirstOrDefault(c =>
            c.Value == (settings?.Lsp.UpdateReferencesOnFileMove ?? FileMoveReferenceUpdate.Prompt));
        _dispatcher = Dispatcher.CurrentDispatcher;
        if (_workspace is not null)
            _workspace.ServerStateChanged += OnServerStateChanged;
    }

    /// <summary>直近に取り直した一覧（導入状況込み）。サーバーの状態変化ではこれを使い回す。</summary>
    private IReadOnlyList<LspServerRow>? _rows;

    public override void Refresh()
    {
        SyncFileMoveReferenceUpdate();
        _rows = _service.GetRows();
        RebuildRows(_rows);
    }

    private void RebuildRows(IReadOnlyList<LspServerRow> rows)
    {
        var runtime = _workspace?.ServerStatuses
            .GroupBy(s => s.Executable, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.State).First(), StringComparer.OrdinalIgnoreCase);
        Servers.ReplaceAll(rows.Select(row => new LspServerRowViewModel(this, row, _service, runtime?.GetValueOrDefault(row.Executable), _workspace)));
    }

    /// <summary>移動時の参照更新の扱い：即時反映して settings.json へ書き戻す。</summary>
    partial void OnSelectedFileMoveReferenceUpdateChanged(FileMoveReferenceUpdateChoice? value)
    {
        if (value is null || _settings is null || _settings.Lsp.UpdateReferencesOnFileMove == value.Value) return;
        _settings.Lsp.UpdateReferencesOnFileMove = value.Value;
        try { _store?.Save(_settings); }
        catch (Exception ex) { Status = $"設定を保存できませんでした: {ex.Message}"; return; }
        Status = $"ファイル移動時の参照の更新を「{value.Name}」にしました。";
    }

    /// <summary>設定画面を開き直したとき、確認ダイアログ側で「常に／しない」が選ばれていれば追従させる。</summary>
    public void SyncFileMoveReferenceUpdate()
    {
        if (_settings is null) return;
        var current = FileMoveReferenceUpdates.FirstOrDefault(c => c.Value == _settings.Lsp.UpdateReferencesOnFileMove);
        // 生成プロパティを通してよい：変更時の処理は「設定と同じ値なら何もしない」ので、外で変わった値へ
        // 表示を合わせるだけなら保存も「…にしました」の表示も走らない。
        if (!ReferenceEquals(current, SelectedFileMoveReferenceUpdate))
            SelectedFileMoveReferenceUpdate = current;
    }
    /// <summary>
    /// サーバーの起動・初期化・停止のたびに来る。変わったのは実行状態だけなので、導入状況（PATH 検出）は
    /// 取り直さず、前回の一覧に状態を当て直す。取り直すと拡張子の行ごとに PATH の全フォルダを stat するので、
    /// 起動直後の状態の連打だけで UI スレッドが 1 回 100ms 以上止まっていた。設定画面をまだ開いていなければ
    /// 一覧も無いので何もしない（開いたときの <see cref="Refresh"/> が組む）。
    /// </summary>
    private void OnServerStateChanged()
    {
        if (_dispatcher.HasShutdownStarted || _dispatcher.HasShutdownFinished) return;
        _ = _dispatcher.InvokeAsync(() =>
        {
            if (_rows is { } rows) RebuildRows(rows);
        });
    }

    protected override string Example => ".zig / zls";

    protected override string AddOrUpdate(string extension, string executable, string[] args)
    {
        _service.AddOrUpdate(extension, executable, args);
        return $"{LspExtensions.NormalizeExt(extension)} → {executable} を追加しました。";
    }
}

/// <summary>ファイル移動時の参照更新の選択肢1件（コンボボックスの行）。</summary>
public sealed record FileMoveReferenceUpdateChoice(FileMoveReferenceUpdate Value, string Name);

/// <summary>LSP 設定一覧の1行。サーバーの表示と、インストール／削除／既定復帰／手順を開く操作を持つ。</summary>
public sealed partial class LspServerRowViewModel(LspSettingsViewModel owner, LspServerRow row, LspManagementService service,
    LspServerRuntimeStatus? runtime = null, ILspServerRuntime? workspace = null)
    : ToolRowViewModel(owner, row.DisplayName, row.Executable, row.Args, row.Installed, row.InstallCommand, row.DocsUrl, service.RunInstall)
{
    public string Extension => row.Extension;
    public bool IsRemoved => row.Origin == LspServerOrigin.Removed;
    public bool IsCustom => row.Origin == LspServerOrigin.Custom;
    public LspServerRuntimeStatus? Runtime => runtime;
    public bool CanRetry => Runtime is not null;

    /// <summary>状況バッジ文言。</summary>
    public string StatusBadge => IsRemoved ? "未構成" : !Installed ? "未導入" : Runtime?.State switch
    {
        LspServerRuntimeState.Starting => "起動中",
        LspServerRuntimeState.Initializing => "初期化中",
        LspServerRuntimeState.ProjectLoading => "プロジェクト読込中",
        LspServerRuntimeState.Ready => "ready",
        LspServerRuntimeState.Reconnecting => "再接続中",
        LspServerRuntimeState.Stopped => "停止",
        LspServerRuntimeState.Failed => "失敗",
        _ => "導入済み（停止）",
    };

    public string RuntimeDetail => Runtime is null ? "" :
        $"root: {Runtime.Root}" +
        (Runtime.ReconnectAttempt > 0 ? $" / 再試行 {Runtime.ReconnectAttempt}" : "") +
        (string.IsNullOrWhiteSpace(Runtime.LastError) ? "" : $" / {Runtime.LastError}");

    /// <summary>由来ラベル（組み込み/カスタム）。</summary>
    public string OriginLabel => row.Origin switch
    {
        LspServerOrigin.Custom => "カスタム",
        LspServerOrigin.Removed => "無効化",
        _ => "組み込み",
    };

    /// <summary>無効にした行には出さない。</summary>
    public override bool CanInstall => base.CanInstall && !IsRemoved;

    /// <summary>削除/無効化ボタンを出すか（無効化済みの行には出さない）。</summary>
    public bool CanRemove => !IsRemoved;

    /// <summary>既定復帰/有効化ボタンを出すか（カスタム上書き or 無効化済みのとき）。</summary>
    public bool CanReset => IsCustom || IsRemoved;

    /// <summary>削除ボタンの文言（カスタムは削除・組み込みは無効化）。</summary>
    public string RemoveLabel => IsCustom ? "削除" : "無効化";

    /// <summary>復帰ボタンの文言（無効化を戻すなら有効化・上書きを戻すなら既定）。</summary>
    public string ResetLabel => IsRemoved ? "有効化" : "既定に戻す";

    /// <summary>カスタムは削除、組み込みは無効化。</summary>
    [RelayCommand]
    private void Remove()
    {
        if (service.Remove(row.Extension))
            Done($"{row.Extension} を{(IsCustom ? "削除" : "無効化")}しました。");
    }

    /// <summary>無効化／上書きを取り消して組み込み既定へ戻す。</summary>
    [RelayCommand]
    private void Reset()
    {
        if (service.Reset(row.Extension))
            Done($"{row.Extension} を組み込み既定に戻しました。");
    }

    [RelayCommand]
    private void Retry()
    {
        if (workspace?.RestartServer(Executable) == true)
            Done($"{DisplayName} を再起動しています。開いている文書は自動的に再送されます。");
        else
            Say($"{DisplayName} は停止中です。対象ファイルを開くと起動します。");
    }
}
