using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using sk0ya.Loomo.App.DependencyInjection;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.App.Views;
using sk0ya.Loomo.Core.Settings;
using sk0ya.Loomo.Services;

namespace sk0ya.Loomo.App;

/// <summary>箱のアプリ。全体の系統（設定・ワークスペースの一覧）だけを組み、部屋は <see cref="BoxController"/> が別のプロセスで起こす。</summary>
internal sealed partial class BoxApp : Application
{
    private readonly BoxController _box;
    private ServiceProvider? _services;
    private CrashReporter? _crashes;

    public BoxApp(BoxController box)
    {
        _box = box;
        ShutdownMode = ShutdownMode.OnMainWindowClose;
        InitializeComponent();
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        _crashes = new CrashReporter(this);
        base.OnStartup(e);
        Dialogs.Use(LoomoMessageBox.Show, InputDialog.Prompt);

        var services = new ServiceCollection().AddLoomoShared();
        LoomoServiceCollectionExtensions.AddLoomoLsp(services);
        LoomoServiceCollectionExtensions.AddLoomoFormatting(services);
        services.AddSingleton<WorkspaceRoomStore>();
        services.AddSingleton<WorkspaceListViewModel>();
        services.AddSingleton<Func<string, string?, Task<InstanceRelay.Reply?>>>(
            (op, payload) => _box.Active?.AskAsync(op, payload) ?? Task.FromResult<InstanceRelay.Reply?>(null));
        services.AddSingleton<BoxSettingsViewModel>();
        services.AddSingleton<TitleBarViewModel>();
        services.AddSingleton<WorkItemsViewModel>();
        services.AddSingleton(_ => new FilesBoardStore(FilesBoardStore.DefaultPath()));
        services.AddSingleton<IFileMoveParticipant>(sp => new BoxFileMoveParticipant(_box.MoverFor, sp.GetRequiredService<LoomoSettings>().Lsp));
        services.AddSingleton(sp => new FileOperationHistory(sp.GetRequiredService<IFileMoveParticipant>()));
        services.AddSingleton(sp => new FilesBoardViewModel(sp.GetRequiredService<FilesBoardStore>(), _box, new FilesBoardServices(
            sp.GetRequiredService<IFilePlacesProvider>(),
            sp.GetRequiredService<FileOperationHistory>(), sp.GetRequiredService<IFileMoveParticipant>(),
            sp.GetRequiredService<IFileThumbnailService>(), sp.GetRequiredService<IShellFileOperations>(),
            sp.GetRequiredService<IQuickAccessService>(), sp.GetRequiredService<GitAskPassServer>()))
        {
            Inherited = folder => sp.GetRequiredService<WorkspaceListViewModel>().Workspaces
                .FirstOrDefault(w => string.Equals(w.RootPath, folder, StringComparison.OrdinalIgnoreCase)) is { } workspace
                ? sp.GetRequiredService<WorkspaceRoomStore>().LoadWorkspace(workspace.Id)?.Files?.Migrate().Columns.FirstOrDefault()
                : null,
        });
        services.AddSingleton(_ => new GrabbleFeature());   // 終わるときに、積んである保存を書き終える
        _services = services.BuildServiceProvider();
        _services.GetRequiredService<AppBootstrapper>().Initialize();

        // 設定画面から出た知らせは、いま見ている部屋の知らせとして出す（箱は知らせの置き場を持たない）。
        NotificationService.Posted += (_, posted) => _box.Active?.Tell(BoxOps.Notify, BoxOps.Write(
            new RoomNotice(posted.Notification.Message, posted.Notification.Kind, posted.Notification.Source)));

        var window = new BoxWindow(_box, _services.GetRequiredService<WorkspaceListViewModel>(),
            new Lazy<BoxSettingsViewModel>(() => _services.GetRequiredService<BoxSettingsViewModel>()),
            _services.GetRequiredService<TaskbarWorkspaceRecentService>(), _services.GetRequiredService<TitleBarViewModel>(),
            _services.GetRequiredService<WorkItemsViewModel>(),
            new Lazy<FilesBoardViewModel>(() => _services.GetRequiredService<FilesBoardViewModel>()),
            new Lazy<GrabbleFeature>(() => _services.GetRequiredService<GrabbleFeature>()));
        MainWindow = window;
        SessionEnding += (_, _) => window.IsSessionEnding = true;   // サインアウト：部屋には Windows がそれぞれ知らせる
        window.ContentRendered += (_, _) =>
        {
            _crashes.Ready = true;
            var sync = _services.GetRequiredService<SettingsSync>();
            sync.Changed += changed => window.TakeInSettings(changed);
            sync.Start();
        };
        _box.FirstUp.ContinueWith(_ => ExternalOpenStartup.ReleaseElection(),   // ここからは後から来た起動が箱へ渡せる
            CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.FromCurrentSynchronizationContext());
        window.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _box.Dispose();
        _services?.Dispose();
        _crashes?.Flush();
        base.OnExit(e);
    }
}
