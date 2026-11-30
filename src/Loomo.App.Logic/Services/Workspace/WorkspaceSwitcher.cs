namespace sk0ya.Loomo.App.Services;

/// <summary>ワークスペース切替の画面の側（実体は ShellWindow）。切替の手順（<see cref="WorkspaceSwitcher"/>）が段ごとに頼むことだけ。</summary>
internal interface IWorkspaceRoomView
{
    /// <summary>いまの部屋の状態を間引かずに書き切る。</summary>
    void SaveNow();
    /// <summary>軌跡（§27）の記録を止める・再開する。</summary>
    bool TrailSuppressed { get; set; }
    /// <summary>軌跡を行き先の部屋へ切り替える（記録の読み込み・重複判定の仕切り直し）。</summary>
    Task SwitchTrailAsync(WorkspaceSnapshot workspace);
    /// <summary>前の部屋のタブ・切り離した窓・検索語を外し、行き先を「いまの部屋」にする。</summary>
    void LeaveCurrent(WorkspaceSnapshot next);
    /// <summary>フォルダーの集合とそれで決まるもの（ツリー・ファイル一覧・Git の比較基準と下書き・ハーネス）を戻す。</summary>
    void RestoreFolders(WorkspaceSnapshot workspace);
    /// <summary>ペインの中身の状態（デバッグ・棚・検索のタブ・保存配置・使えるペイン・有効なペイン・袖・ドックの器）を戻す。</summary>
    void RestorePanels(WorkspaceSnapshot workspace);
    /// <summary>タイルの配置を戻す（横並び最大化の最中なら列へ振り分け直す）。</summary>
    void RestorePaneLayout(WorkspaceSnapshot workspace);
    /// <summary>描画に手を返す（切替の途中でも画面が固まらないように）。</summary>
    Task YieldAsync();
    /// <summary>ターミナルのタブを戻す（常駐ホストに残っているシェルへ繋ぎ直す・§34）。</summary>
    Task RestoreTerminalsAsync(WorkspaceSnapshot workspace);
    /// <summary>エディタのタブを戻す。</summary>
    void RestoreEditors(WorkspaceSnapshot workspace);
    /// <summary>ブラウザのタブを戻す。</summary>
    Task RestoreBrowsersAsync(WorkspaceSnapshot workspace);
    /// <summary>仕上げ：ドックの中身・前に出ていたペイン・切り離した窓・棚の期限切れ。</summary>
    void FinishRestore(WorkspaceSnapshot workspace);
    /// <summary>落ち着いた状態の保存を予約する。</summary>
    void ScheduleSave();
}

/// <summary>
/// ワークスペース（部屋）の切替の手順。段の順番には理由がある（それぞれの段のコメント）——どれかを入れ替えると、前の部屋のタブが
/// 行き先に化ける・保存した Git の枝が既定ブランチにすり替わる・棚が空になる、などが起きる。中身は <see cref="IWorkspaceRoomView"/>。
/// <para>切替は await をまたぐので、その間は <see cref="WorkspaceTransitionGate"/> を閉じる（ファイルを開く要求を前の部屋のタブ集合へ
/// 入れさせない・途中の保存を捨てる）。要求は最新の 1 件に畳んで 1 本だけ走らせる（<see cref="WorkspaceSwitchRequestCoordinator"/>）。</para>
/// </summary>
internal sealed class WorkspaceSwitcher(WorkspaceTransitionGate gate, IWorkspaceRoomView view)
{
    private readonly WorkspaceSwitchRequestCoordinator _requests = new();

    /// <summary>切替を頼む。走っている切替があれば、終わってから最新の 1 件だけを走らせる。</summary>
    /// <param name="captureCurrent">出ていく部屋の状態を先に書き切るか（起動時の最初の部屋は false）。</param>
    public void Request(WorkspaceSnapshot workspace, bool captureCurrent, Func<Task> yieldToUi, Action<Exception> onError)
    {
        if (!_requests.Queue(workspace, captureCurrent))
            return;
        _ = _requests.DrainAsync(yieldToUi, request => SwitchAsync(request.Workspace, request.CaptureCurrent), onError);
    }

    /// <param name="deferHydration">起動の最初の部屋：フォルダーの読み込みを最初の描画の後へ回す。</param>
    public async Task SwitchAsync(WorkspaceSnapshot workspace, bool captureCurrent, bool deferHydration = false)
    {
        using var profile = WorkspaceSwitchProfiler.Begin(workspace.Name);
        // 出ていく部屋は、切替に入る<b>前</b>に捕まえる。切替の間の保存は捨てるので、ここで書いておかないと出ていく部屋の最後の状態が残らない。
        if (captureCurrent)
            view.SaveNow();
        profile?.Lap("save");
        using var transition = gate.Begin();
        var trailSaved = view.TrailSuppressed;
        view.TrailSuppressed = true;
        try
        {
            await view.SwitchTrailAsync(workspace);
            profile?.Lap("trail");
            await RestoreAsync(workspace, deferHydration, profile);
        }
        finally
        {
            view.TrailSuppressed = trailSaved;
        }
    }

    private async Task RestoreAsync(WorkspaceSnapshot workspace, bool deferHydration, WorkspaceSwitchProfiler? profile)
    {
        view.LeaveCurrent(workspace);
        profile?.Lap("detach");
        // フォルダーの集合が決まってから、それで決まるもの（Git の比較基準など）を戻す。先に戻すと Git の対象フォルダーがまだ前の部屋で、
        // 保存した枝が既定ブランチへすり替わる。起動の最初の部屋は、最初の描画を先に出すため後へ回す。
        if (!deferHydration)
            view.RestoreFolders(workspace);
        profile?.Lap("folderTree");
        // ドックの器はタイルの配置より先に用意する（タイルを組むときにドックへ出す面を除くため）。
        view.RestorePanels(workspace);
        profile?.Lap("viewModels");
        view.RestorePaneLayout(workspace);
        profile?.Lap("paneLayout");
        await view.YieldAsync();
        if (deferHydration)
        {
            view.RestoreFolders(workspace);
            profile?.Lap("deferredFolderTree");
        }
        await view.RestoreTerminalsAsync(workspace);
        profile?.Lap("terminal");
        await view.YieldAsync();
        view.RestoreEditors(workspace);
        profile?.Lap("editor");
        await view.YieldAsync();
        await view.RestoreBrowsersAsync(workspace);
        profile?.Lap("browser");
        // 棚の期限切れはタブを戻し終えてから落とす（途中で保存が走ると、空のタブ一覧を書いてしまう・§24.29）。
        view.FinishRestore(workspace);
        profile?.Lap("stage");
        view.ScheduleSave();
        profile?.Lap("scheduleSave");
    }
}
