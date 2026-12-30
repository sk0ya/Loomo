using System.IO;
using Editor.Core.Formatting;
using sk0ya.Loomo.App.Input;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Services.Lsp;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// 設定は全体の情報なのに、それを使う画面（部屋）はプロセスごとに別にある。設定画面を持つ Loomo.App や、並んでいる別の部屋が
/// 変えたら、ファイルを見張って気づき、変わった項目だけをこのプロセスの画面へ当てる。UI スレッドで使う。
/// </summary>
internal sealed class SettingsSync(
    LoomoSettings settings,
    SettingsStore store,
    SettingsViewModel form,
    AppearanceViewModel appearance,
    MouseGestureSettingsViewModel mouseGestures,
    KeybindingService keybindings,
    LspServerTable lspServers,
    FormatterRegistry formatters) : IDisposable
{
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(80);
    private static readonly HashSet<string> OfForm = ["vim", "editor", "gitAutoFetch", "selfUpdateFromSource"];
    private static readonly HashSet<string> OfAppearance =
    [
        "theme", "userTheme", "accentColor", "appearance", "paneOpenBehavior", "paneSubDirection", "persistentTerminalSessions",
        "notifyLongTerminalCommands", "claudeCodeIdeIntegration", "claudeContinueOnBrokenMotion", "claudeReadsTerminalOutput",
    ];

    private readonly List<SingleFileWatcher> _watchers = [];

    /// <summary>外で変わった項目（<c>settings.json</c> のいちばん外の名前）。全体の画面へは当て終わっている。</summary>
    public event Action<IReadOnlySet<string>>? Changed;

    public void Start()
    {
        Watch(store.FilePath, TakeIn);
        Watch(LspServerTable.DefaultStorePath(), lspServers.Reload);
        Watch(FormattersPath, () => TakeInFormatters(FormattersPath));
    }

    private static string FormattersPath => Path.Combine(LoomoDataPaths.Roaming, "formatters.json");

    private void Watch(string path, Action changed)
    {
        var watcher = new SingleFileWatcher(_ => changed(), Settle);
        watcher.Watch(path);
        _watchers.Add(watcher);
    }

    internal void TakeIn()
    {
        var changed = store.Reload(settings);
        if (changed.Count == 0)
            return;   // 自分が書いたぶん
        if (changed.Overlaps(OfForm))
            form.TakeInOutsideChange();
        if (changed.Overlaps(OfAppearance))
            appearance.TakeInOutsideChange();
        if (changed.Contains("keybindings") || changed.Contains("browserScripts"))
            keybindings.Refresh();
        if (changed.Contains("mouseGestures") || changed.Contains("browserScripts") || changed.Contains("browserTabSleepMinutes"))
            mouseGestures.TakeInOutsideChange();
        Changed?.Invoke(changed);
    }

    /// <summary>整形の対応表はエディタの部品の持ち物で読み直す口が無いので、読んだ表との差だけを当てる。</summary>
    internal void TakeInFormatters(string path)
    {
        // 読めない・書きかけの表を「空」と取り違えると、割り当てを全部消して書き戻してしまう。読めたと確かめた中身だけを使う。
        var copy = Path.GetTempFileName();
        try
        {
            var text = File.ReadAllText(path);
            using (System.Text.Json.JsonDocument.Parse(text)) { }
            File.WriteAllText(copy, text);
            ApplyFormatters(copy);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { }
        finally { File.Delete(copy); }
    }

    private void ApplyFormatters(string path)
    {
        var latest = new FormatterRegistry(path).List().ToDictionary(e => e.Extension, e => e.Def, StringComparer.OrdinalIgnoreCase);
        foreach (var entry in formatters.List())
            if (!latest.ContainsKey(entry.Extension))
                formatters.Remove(entry.Extension);
        var mine = formatters.List().ToDictionary(e => e.Extension, e => e.Def, StringComparer.OrdinalIgnoreCase);
        foreach (var (extension, def) in latest)
            if (!mine.TryGetValue(extension, out var had) || had.Executable != def.Executable || !had.Args.SequenceEqual(def.Args))
                formatters.Set(extension, def);
    }

    public void Dispose()
    {
        foreach (var watcher in _watchers)
            watcher.Dispose();
    }
}
