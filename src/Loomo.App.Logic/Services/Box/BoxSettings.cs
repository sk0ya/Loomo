using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Editor.Core.Formatting;
using sk0ya.Loomo.Core.Files;
using sk0ya.Loomo.Services.Formatting;
using sk0ya.Loomo.Services.Lsp;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>
/// 箱（Loomo.App）が 1 つだけ持つ設定画面の中身。画面（SettingsView）は部屋が単独で開くときと同じもので、結ぶ名前も
/// <see cref="ShellViewModel"/> と同じにしてある。値は全体の設定ファイルへ書き、部屋は見張って取り込む（<see cref="SettingsSync"/>）。
/// 部屋でしかできないこと——導入コマンドの実行・言語サーバーの様子——は、いま選んでいる部屋へ頼む。
/// </summary>
internal sealed partial class BoxSettingsViewModel : ObservableObject, IUserThemeOwner
{
    private readonly RemoteLspRuntime _lspRuntime;

    /// <summary>設定画面で選んでいるカテゴリ（左ナビ）。</summary>
    [ObservableProperty] private SettingsCategory _settingsCategory = SettingsCategory.Appearance;

    public BoxSettingsViewModel(SettingsViewModel settings, AppearanceViewModel appearance, MouseGestureSettingsViewModel mouseGestures,
        Lazy<KeybindingsViewModel> keyboard, LoomoSettings all, SettingsStore store, LspServerTable servers, FormatterRegistry formatters,
        Func<string, string?, Task<InstanceRelay.Reply?>> askRoom)
    {
        (Settings, Appearance, MouseGestures, _keyboard) = (settings, appearance, mouseGestures, keyboard);
        var terminal = new RemoteTerminal(askRoom);
        _lspRuntime = new RemoteLspRuntime(askRoom);
        Lsp = new LspSettingsViewModel(new LspManagementService(terminal, servers), _lspRuntime, all, store);
        Formatter = new FormatterSettingsViewModel(new FormatterManagementService(terminal, formatters));
        FolderTree = new FileNestingSettingsViewModel(all, store);
        Trail = new TrailSettingsViewModel(all, store);
    }

    /// <summary>キーボードショートカットの窓を開く（箱の窓が入れる）。</summary>
    public Action? OpenKeyboard { get; set; }

    [RelayCommand]
    private void ShowKeyboardSettings() => OpenKeyboard?.Invoke();

    private readonly Lazy<KeybindingsViewModel> _keyboard;

    public SettingsViewModel Settings { get; }
    public AppearanceViewModel Appearance { get; }
    public MouseGestureSettingsViewModel MouseGestures { get; }
    public KeybindingsViewModel Keyboard => _keyboard.Value;
    public LspSettingsViewModel Lsp { get; }
    public FormatterSettingsViewModel Formatter { get; }
    public DefaultAppSettingsViewModel DefaultApps { get; } = new();
    public FileNestingSettingsViewModel FolderTree { get; }
    public TrailSettingsViewModel Trail { get; }

    /// <summary>そのカテゴリで開く。</summary>
    public void Show(SettingsCategory category)
    {
        SettingsCategory = category;
        RefreshCategory();
    }

    partial void OnSettingsCategoryChanged(SettingsCategory value) => RefreshCategory();

    private void RefreshCategory()
    {
        switch (SettingsCategory)
        {
            case SettingsCategory.Lsp:
                Lsp.Refresh();
                _ = _lspRuntime.RefreshAsync();
                break;
            case SettingsCategory.Formatter:
                Formatter.Refresh();
                break;
            case SettingsCategory.DefaultApps:
                DefaultApps.Refresh();
                break;
        }
    }

    /// <summary>言語サーバーの画面を見ている間、部屋の様子を聞き直す（窓が開いている間だけ呼ぶ）。</summary>
    public void Poll()
    {
        if (SettingsCategory == SettingsCategory.Lsp)
            _ = _lspRuntime.RefreshAsync();
    }

    /// <summary>設定が外（部屋のパレットなど）で変わった。</summary>
    public void TakeInSettings(IReadOnlySet<string> changed)
    {
        FolderTree.TakeIn();
        Trail.TakeIn();
        if (changed.Contains("lsp"))
            Lsp.SyncFileMoveReferenceUpdate();
    }

    /// <summary>見えるターミナルは部屋にある。導入コマンドをそこで走らせてもらう。</summary>
    private sealed class RemoteTerminal(Func<string, string?, Task<InstanceRelay.Reply?>> askRoom) : ITerminalService
    {
        public bool TryRunInVisibleTerminal(string command)
            => Task.Run(() => askRoom(BoxOps.Install, command)).GetAwaiter().GetResult() is { Ok: true };

        public Task<CommandResult> RunCommandAsync(string command, CancellationToken ct) => throw new NotSupportedException();
        public void SetWorkingDirectory(string path) { }
        public string CurrentDirectory => "";
        public bool IsExecuting => false;
        public event EventHandler<CommandResult>? CommandExecuted { add { } remove { } }
    }

    private sealed class RemoteLspRuntime(Func<string, string?, Task<InstanceRelay.Reply?>> askRoom) : ILspServerRuntime
    {
        public IReadOnlyList<LspServerRuntimeStatus> ServerStatuses { get; private set; } = [];
        public event Action? ServerStateChanged;

        public bool RestartServer(string executable)
            => Task.Run(() => askRoom(BoxOps.LspRestart, executable)).GetAwaiter().GetResult() is { Ok: true };

        public async Task RefreshAsync()
        {
            var latest = BoxOps.Read<LspServerRuntimeStatus[]>((await askRoom(BoxOps.LspStatus, null))?.Payload) ?? [];
            if (latest.SequenceEqual(ServerStatuses))
                return;
            ServerStatuses = latest;
            ServerStateChanged?.Invoke();
        }
    }
}

/// <summary>「自分で作る…」（自分のテーマの編集画面）を開ける設定画面の中身。</summary>
public interface IUserThemeOwner
{
    AppearanceViewModel Appearance { get; }
}

/// <summary>関連ファイルをまとめて表示する設定（<see cref="FolderTreeViewModel"/> の同じ名前のプロパティの、ツリーを持たない版）。</summary>
internal sealed partial class FileNestingSettingsViewModel(LoomoSettings settings, SettingsStore store) : ObservableObject
{
    public bool FileNestingEnabled
    {
        get => settings.Explorer.FileNestingEnabled;
        set
        {
            if (settings.Explorer.FileNestingEnabled == value)
                return;
            settings.Explorer.FileNestingEnabled = value;
            Save();
        }
    }

    public string FileNestingPatternsText
    {
        get => FileNesting.FormatText(settings.Explorer.FileNestingPatterns);
        set
        {
            var parsed = FileNesting.ParseText(value);
            if (!parsed.SequenceEqual(settings.Explorer.FileNestingPatterns))
            {
                settings.Explorer.FileNestingPatterns.Clear();
                settings.Explorer.FileNestingPatterns.AddRange(parsed);
                Save();
            }
            OnPropertyChanged();   // 書き損じ・表記ゆれは、読めた形で表示し直す
        }
    }

    [RelayCommand]
    private void ResetFileNestingPatterns() => FileNestingPatternsText = FileNesting.FormatText(FileNesting.DefaultPatterns);

    public void TakeIn()
    {
        OnPropertyChanged(nameof(FileNestingEnabled));
        OnPropertyChanged(nameof(FileNestingPatternsText));
    }

    private void Save()
    {
        store.Save(settings);
        TakeIn();
    }
}

/// <summary>軌跡の帯を出すか。</summary>
internal sealed class TrailSettingsViewModel(LoomoSettings settings, SettingsStore store) : ObservableObject
{
    public bool Visible
    {
        get => settings.TrailVisible;
        set
        {
            if (settings.TrailVisible == value)
                return;
            settings.TrailVisible = value;
            store.Save(settings);
            OnPropertyChanged();
        }
    }

    public void TakeIn() => OnPropertyChanged(nameof(Visible));
}
