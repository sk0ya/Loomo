using Microsoft.Extensions.DependencyInjection;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.App.Views;
using sk0ya.Loomo.Core.Abstractions;
using sk0ya.Loomo.Services;
using sk0ya.Loomo.Services.Search;
using sk0ya.Loomo.Core.Settings;

namespace sk0ya.Loomo.App.DependencyInjection;

/// <summary>
/// 本番の配線。処理は 2 系統に分ける：
/// <list type="bullet">
/// <item><b>全体</b>（<see cref="AddLoomoShared"/>・Singleton）：設定・ワークスペースの一覧・人のもの。どのワークスペースを
/// 開いていても同じ 1 つ。ファイルに書くものは、同時に動く別の Loomo とも同じファイルを使う（<c>ExclusiveFile</c>）。</item>
/// <item><b>ワークスペース個別</b>（<see cref="AddLoomoRoom"/>・Scoped）：フォルダー・タブ・端末・エディタ・git・画面。
/// スコープ 1 つが部屋 1 つ。</item>
/// </list>
/// 個別は全体を使ってよいが、全体は個別を使えない（起動時の検証とテストで落ちる）。どちらへ置くかは
/// 「ワークスペースを 2 つ開いたら 2 つ要るか」で決める。
/// </summary>
internal static class LoomoServiceCollectionExtensions
{
    /// <summary>全体（すべてのワークスペースで 1 つ）。</summary>
    public static IServiceCollection AddLoomoShared(this IServiceCollection services)
    {
        // ── 設定・見た目・キー
        // 実行中に変更される設定はアプリ全体で同じ状態を共有する。
        services.AddSingleton<LoomoSettings>();
        services.AddSingleton<SettingsStore>();
        services.AddSingleton<SettingsPersistenceHandler>();
        services.AddSingleton<SettingsSync>();   // 別のプロセス（設定画面・別の部屋）が変えた設定を取り込む
        // WPF 画面と ViewModel はウィンドウ存続期間と一致し、選択状態を共有するため部屋に 1 つ。
        services.AddSingleton<ThemeManager>();
        services.AddSingleton<UiFontManager>();
        services.AddSingleton<AppBootstrapper>();
        services.AddSingleton<Input.KeybindingService>();
        services.AddSingleton<SettingsViewModel>();
        services.AddSingleton<AppearanceViewModel>();
        services.AddSingleton<MouseGestureSettingsViewModel>();
        services.AddSingleton<KeybindingsViewModel>();
        // キーバインド一覧（全コマンドの行＋グルーピング付き CollectionView の構築で実測 ~51ms）は
        // 設定画面を開くまで誰も見ない。ShellViewModel には Lazy で渡し、起動経路から外す。
        services.AddSingleton(sp => new Lazy<KeybindingsViewModel>(sp.GetRequiredService<KeybindingsViewModel>));
        services.AddSingleton<sk0ya.Loomo.Services.Formatting.EditorConfigService>();

        // ── 一覧
        services.AddSingleton<WorkspaceCatalogStore>();
        services.AddSingleton<TaskbarWorkspaceRecentService>();

        // ── 人のもの（ブックマーク・履歴・軌跡・「見た」印・利用枠・ピン留め）
        // ブックマーク・履歴はワークスペースをまたぐ資産なので、アプリ単位の1ファイルに持つ。
        services.AddSingleton<BrowserLibraryStore>();
        services.AddSingleton<TrailStore>();
        // 差分の「見た」印の置き場（§24.107）。ペインと切り離し窓の VM が同じ表を見る。
        services.AddSingleton(_ => new DiffViewedStore(DiffViewedStore.DefaultPath()));
        services.AddSingleton(_ => new ClaudeUsageSource(new ClaudeUsageClient(), ClaudeUsageSource.DefaultStatePath()));
        services.AddSingleton<ClaudeUsageViewModel>();
        services.AddSingleton<IQuickAccessService, WindowsQuickAccessService>();
        services.AddSingleton<IFilePlacesProvider, WindowsFilePlacesProvider>();

        // ── サインイン
        // git・ssh の資格情報の問いを部屋の入力欄で受ける（§24.101）。exe は本体の出力に同梱される。
        services.AddSingleton<sk0ya.Loomo.Core.Git.IGitCredentialPrompter>(_ => new GitCredentialPrompter(GitCredentialDialog.Show));
        // 「次から聞かれないようにする」の行き先：HTTPS は Git Credential Manager、SSH の合言葉は Windows の ssh-agent。
        services.AddSingleton<ISshAgentService, WindowsSshAgentService>();
        services.AddSingleton<IGitCredentialRegistrar>(sp => new GitCredentialRegistrar(sp.GetRequiredService<ISshAgentService>()));
        services.AddSingleton(sp => new GitAskPassServer(
            sp.GetRequiredService<sk0ya.Loomo.Core.Git.IGitCredentialPrompter>(),
            System.IO.Path.Combine(AppContext.BaseDirectory, sk0ya.Loomo.Core.Git.GitAskPass.ExecutableName),
            registrar: sp.GetRequiredService<IGitCredentialRegistrar>()));
        // Azure DevOps の Work Items（サイドバーの面・ActivityBar の 📋）。職場のアカウントでサインイン（AzureDevOpsSignIn）、していなければ PAT を TaskAzure と同じ場所から読む。
        services.AddSingleton<AzureDevOpsPatStore>();
        services.AddSingleton(_ => new AzureDevOpsSignIn());
        services.AddSingleton(_ => new AzureDevOpsWorkItemClient());

        // ── 常駐・使い回し
        services.AddSingleton<sk0ya.Loomo.Services.Terminal.PtyHostClient>();
        services.AddSingleton<TabIconService>();
        // ブックマーク・履歴の行に出すサイトのアイコン（§21.5.1）。タブの favicon（TabIconService）と
        // 置き場を分けず、開いたページのぶんはここへ写して使い回す。
        services.AddSingleton<FaviconService>();
        services.AddSingleton<IFileThumbnailService, FileThumbnailService>();
        services.AddSingleton<IShellFileOperations, ShellFileOperations>();
        // プロバイダは不変の対応情報を持ち、Registry/Resolver と同じインスタンスを再利用する。
        services.AddSingleton<JsonSchemaValidator>();

        return services;
    }

    /// <summary>ワークスペース個別（スコープ 1 つが部屋 1 つ）。</summary>
    public static IServiceCollection AddLoomoRoom(this IServiceCollection services)
        => services.AddLoomoCore().AddLoomoGit().AddLoomoEditorSupport().AddLoomoPresentation();

    internal static IServiceCollection AddLoomoCore(this IServiceCollection services)
    {

        AddAliasedScoped<WorkspaceService, IWorkspaceService>(services);
        AddAliasedScoped<WorkspaceSearchService, IWorkspaceSearchService>(services);
        AddAliasedScoped<TerminalService, ITerminalService>(services);
        AddAliasedScoped<EditorService, IEditorService>(services);
        AddAliasedScoped<BrowserService, IBrowserService>(services);

        AddLoomoLsp(services);
        AddLoomoFormatting(services);

        return services;
    }

    internal static IServiceCollection AddLoomoGit(this IServiceCollection services)
    {
        // git CLI の監視状態と各画面の選択状態を共有するため、Git 機能は部屋に 1 つで構成する。
        // ワークスペースの全リポジトリの一覧（§40.4）。「このパスはどのリポジトリか」の唯一の問い合わせ先。
        services.AddScoped<GitRepositoryCatalog>();
        services.AddScoped<GitService>();
        // 全リポジトリの「いまの様子」の共有（§40.6）。エクスプローラー・ファイル一覧はここから受け取る。
        services.AddScoped<GitWorkspaceStatus>();
        // リポジトリの印（§40.7）：押したときの動作の唯一の受け口と、リポジトリごとに1つの印。
        services.AddScoped<RepositoryActions>();
        services.AddScoped<GitRepositoryChips>();
        // Git パネル・Git ペイン・ブランチ切替が共有するリポジトリの帯（§40.8.3）。どこで選んでも全部に反映される。
        services.AddScoped<GitRepositoryStripViewModel>();
        // 比較基準は Git パネルと Diff ペインで共有する一つの状態なので部屋に 1 つ。
        services.AddScoped<GitCompareBaseViewModel>();
        // エディタのガターも同じ基準で比べる（§24.11.1）。
        services.AddScoped<EditorGutterBaseTracker>();
        services.AddScoped<GitPanelViewModel>();
        // 裏での取得（§24.92）。Git パネルの実行中は譲るので、同じパネルの VM を見る。
        services.AddScoped<GitAutoFetchScheduler>();
        services.AddScoped<GitSessionQuery>();
        services.AddScoped<GitSessionCommandHandler>();
        services.AddScoped<GitHistoryViewModel>();
        services.AddScoped<GitSessionViewModel>();
        services.AddScoped<DiffFileGateway>();
        services.AddScoped<DiffSessionQuery>();
        services.AddScoped<DiffSessionCommandHandler>();
        services.AddScoped<DiffSessionViewModel>();
        // 切り離しウィンドウ用にもう1つ立てるための生成器（ペインの VM を奪わないため）。
        services.AddScoped<DiffSessionFactory>();

        return services;
    }

    internal static IServiceCollection AddLoomoEditorSupport(this IServiceCollection services)
    {
        services.AddScoped<IEditorSupportProvider, MarkdownEditorSupport>();
        services.AddScoped<IEditorSupportProvider, JsonEditorSupport>();
        services.AddScoped<IEditorSupportProvider, NdjsonEditorSupport>();
        services.AddScoped<IEditorSupportProvider, XmlEditorSupport>();
        services.AddScoped<IEditorSupportProvider, MermaidEditorSupport>();
        services.AddScoped<IEditorSupportProvider, PochiEditorSupport>();
        services.AddScoped<IEditorSupportProvider, ImageEditorSupport>();
        services.AddScoped<IEditorSupportProvider, VGridEditorSupport>();
        services.AddScoped<IEditorSupportProvider, SqliteEditorSupport>();
        services.AddScoped<IEditorSupportProvider, BrowserEditorSupport>();
        services.AddScoped<IEditorSupportProvider, MediaEditorSupport>();
        services.AddScoped<IEditorSupportProvider, FontEditorSupport>();
        services.AddScoped<IEditorSupportProvider, LogEditorSupport>();
        services.AddScoped<IEditorSupportProvider, PatchEditorSupport>();
        // .http は送受信と応答を工場が持つ（§24.30）。具象でも引けるよう同じ実体を2つの名前で登録する。
        services.AddScoped(_ => new HttpEditorSupport(vm => new HttpRequestView { DataContext = vm }));
        services.AddScoped<IEditorSupportProvider>(sp => sp.GetRequiredService<HttpEditorSupport>());
        services.AddScoped<EditorSupportRegistry>();
        services.AddScoped<EditorSupportResolver>();
        services.AddScoped<IEditorSupportViewFactory, EditorSupportViewFactory>();
        services.AddScoped<HexEditorSupport>();
        services.AddScoped<CodeEditorSupport>();

        return services;
    }

    internal static IServiceCollection AddLoomoPresentation(this IServiceCollection services)
    {
        services.AddScoped<WorkspaceRoomStore>();
        services.AddScoped<RecentUsageService>();
        services.AddScoped<RecentItemsViewModel>();
        // ファイル操作の Undo／Redo 履歴。ツリーとファイル一覧ペインで 1 本を共有する
        // （部屋の中のファイル操作は、どのペインから行っても同じ履歴に積む）。
        // 移動・改名の Undo／Redo もファイルを動かすので、参照の追従（下の participant）を通す。
        services.AddScoped(sp => new FileOperationHistory(sp.GetRequiredService<IFileMoveParticipant>()));
        // 移動・改名に合わせて言語サーバーに import 等を直させる（willRenameFiles）。ツリーとファイル一覧の
        // 両方のハンドラーと、その Undo／Redo を持つ履歴へ同じものを渡す——移動の経路はすべてこの 3 つを通る。
        services.AddScoped(sp => new LspFileMoveParticipant(
            sp.GetRequiredService<sk0ya.Loomo.Services.Lsp.LspWorkspaceService>(),
            sp.GetRequiredService<LoomoSettings>(),
            settings => sp.GetRequiredService<SettingsStore>().Save(settings)));
        services.AddScoped<IFileMoveParticipant>(sp => sp.GetRequiredService<LspFileMoveParticipant>());
        services.AddScoped<FolderTreeCommandHandler>();
        services.AddScoped(sp => new FolderTreeQuery(gitStatus: sp.GetRequiredService<GitWorkspaceStatus>()));
        services.AddScoped<WorkspaceListViewModel>();
        services.AddScoped<FolderTreeViewModel>();
        // ピン留めの持ち主はツリー1つ。ファイル一覧ペインは interface 越しに同じインスタンスを見る
        // （具象＋interface の二重登録・§26.10）。
        services.AddScoped<IFolderPinStore>(sp => sp.GetRequiredService<FolderTreeViewModel>());
        // ファイル一覧ペイン。操作の実体はツリーと同じ FolderTreeCommandHandler だが、
        // こちらは「ワークスペース外でも操作できる版」を渡す——外のフォルダーも開けるファイラなので、
        // ワークスペース内への限定を被せない。
        // ハーネスペイン（§37）。解析結果のキャッシュは HarnessAnalyzer が持つので、両方とも1つきり。
        services.AddScoped(sp => new HarnessAnalyzer(sp.GetRequiredService<IWorkspaceService>()));
        services.AddScoped<HarnessPaneViewModel>();
        services.AddScoped(sp => new FilesPaneViewModel(
            sp.GetRequiredService<IWorkspaceService>(),
            FolderTreeCommandHandler.Unconfined(sp.GetRequiredService<IWorkspaceService>(),
                sp.GetRequiredService<FileOperationHistory>(),
                sp.GetRequiredService<IFileMoveParticipant>()),
            sp.GetRequiredService<IFolderPinStore>(),
            sp.GetRequiredService<IFilePlacesProvider>(),
            sp.GetRequiredService<FolderTreeViewModel>(),
            sp.GetRequiredService<IFileThumbnailService>(),
            sp.GetRequiredService<RecentItemsViewModel>(),
            sp.GetRequiredService<GitWorkspaceStatus>(),
            sp.GetRequiredService<GitRepositoryChips>()));
        // タブ一覧。見出しの設定ビューで選んだ「出す種別」を settings.json へ書き戻すので設定と保存先を渡す。
        services.AddScoped(sp => new TabsViewModel(
            sp.GetRequiredService<TabIconService>(),
            sp.GetRequiredService<LoomoSettings>(),
            sp.GetRequiredService<SettingsStore>(),
            sp.GetRequiredService<IWorkspaceService>()));
        // ActivityBar（左端の縦帯）の項目配置。並べ替えを settings.json へ書き戻すので設定と保存先を渡す。
        services.AddScoped(sp => new ActivityBarViewModel(
            sp.GetRequiredService<LoomoSettings>(),
            sp.GetRequiredService<SettingsStore>()));
        services.AddScoped<WorkItemsViewModel>();
        services.AddScoped<LspSettingsViewModel>();
        services.AddScoped<LspPromptViewModel>();
        services.AddScoped<FormatterSettingsViewModel>();
        services.AddScoped<BrowserViewModel>();
        services.AddScoped<SearchResultTreeMapper>();
        services.AddScoped<SearchPanelQuery>();
        services.AddScoped<SearchPanelViewModel>();
        services.AddScoped<ITodoSearchService, TodoSearchQuery>();
        services.AddScoped<TodoTreeViewModel>();
        services.AddScoped(sp => new ProblemsViewModel(sp.GetRequiredService<IWorkspaceService>()));
        services.AddScoped<TrailViewModel>();
        services.AddScoped<ShellViewModel>();
        services.AddScoped<ShellWindow>();

        return services;
    }

    /// <summary>
    /// LSP の本番配線（設計書 §30）。セッションは部屋に1つ、
    /// 拡張子→サーバーの対応表は**アプリ全体で1インスタンス**。設定画面（<c>LspManagementService</c>）・
    /// エディタの <c>:Lsp*</c>（<c>ILspServerAdmin</c>）・サーバー解決（<c>LspWorkspaceService</c>）が
    /// 別々の表を見ていたのが以前の分裂の原因なので、ここで同一インスタンスに束ねる。
    ///
    /// <para>テストからも呼べるよう切り出してある — 「テストは表を注入するので本番の配線だけが
    /// 検証対象外」という穴を塞ぐため（§30.7）。</para>
    /// </summary>
    internal static void AddLoomoLsp(IServiceCollection services, string? serverTableStorePath = null)
    {
        services.AddSingleton(_ => new sk0ya.Loomo.Services.Lsp.LspServerTable(
            serverTableStorePath ?? sk0ya.Loomo.Services.Lsp.LspServerTable.DefaultStorePath()));
        services.AddSingleton<Editor.Core.Lsp.ILspServerAdmin>(sp =>
            sp.GetRequiredService<sk0ya.Loomo.Services.Lsp.LspServerTable>());
        AddAliasedScoped<sk0ya.Loomo.Services.Lsp.LspWorkspaceService, Editor.Core.Lsp.ILspWorkspace>(services);
        services.AddScoped<sk0ya.Loomo.Services.Lsp.ILspServerRuntime>(sp =>
            sp.GetRequiredService<sk0ya.Loomo.Services.Lsp.LspWorkspaceService>());
        services.AddScoped<sk0ya.Loomo.Services.Lsp.LspManagementService>();
    }

    /// <summary>
    /// 整形レジストリの本番配線。Loomo が <see cref="Editor.Core.Engine.VimEngineServices"/> を所有し、
    /// 設定画面と全エディタタブへ同じ <see cref="Editor.Core.Formatting.FormatterRegistry"/> を渡す。
    /// </summary>
    internal static void AddLoomoFormatting(IServiceCollection services, string? formatterStorePath = null)
    {
        services.AddSingleton(_ =>
        {
            var engineServices = Editor.Core.Engine.VimEngineServices.CreateApplication(
                formatterStorePath ?? System.IO.Path.Combine(
                    LoomoDataPaths.Roaming, "formatters.json"));
            sk0ya.Loomo.Services.Languages.DotNetSyntaxLanguages.Configure(engineServices.SyntaxLanguages);
            return engineServices;
        });
        services.AddSingleton(sp =>
            sp.GetRequiredService<Editor.Core.Engine.VimEngineServices>().Formatters);
        services.AddScoped<sk0ya.Loomo.Services.Formatting.FormatterManagementService>();
    }

    private static void AddAliasedScoped<TImplementation, TService>(IServiceCollection services)
        where TImplementation : class, TService
        where TService : class
    {
        services.AddScoped<TImplementation>();
        services.AddScoped<TService>(sp => sp.GetRequiredService<TImplementation>());
    }
}
