using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.App.Views;
using sk0ya.Loomo.Services.ClaudeCode;

namespace sk0ya.Loomo.App.Services;

/// <summary>新しいタブ（空白のページ）に、動いているローカルのサーバーを並べる（§41.15）。見えている間だけ調べ直す。</summary>
internal sealed class BrowserStartPage
{
    private readonly BrowserViewModel _browser;
    private readonly TerminalStatusBoard _status;
    private readonly IRoomTerminals _terminals;
    private readonly FrameworkElement _pane;
    private readonly Func<BrowserTab?> _activeTab;
    private readonly Func<bool> _isTiled;
    private readonly DispatcherTimer _timer;
    private bool _scanning;

    /// <param name="pane">ブラウザのペイン（隠れている間は調べない）。</param>
    /// <param name="isTiled">タブを並べて映しているか（1 枚のタブの上だけに重ねられないので、出さない）。</param>
    public BrowserStartPage(BrowserViewModel browser, TerminalStatusBoard status, IRoomTerminals terminals, FrameworkElement pane,
        Func<BrowserTab?> activeTab, Func<bool> isTiled)
    {
        _browser = browser;
        _status = status;
        _terminals = terminals;
        _pane = pane;
        _activeTab = activeTab;
        _isTiled = isTiled;
        _timer = new DispatcherTimer(DispatcherPriority.Background, pane.Dispatcher) { Interval = TimeSpan.FromSeconds(2) };
        _timer.Tick += (_, _) => Update();
        pane.IsVisibleChanged += (_, _) => Update();
    }

    public LocalServerListViewModel Model { get; } = new();

    /// <summary>「＋」の行き先を決めるために、その場で調べる（数ミリ秒。待ちを挟むと、その間にワークスペースが替わりうる）。</summary>
    public bool HasServers() => Find(Terminals(), _browser.LocalHistory()).Count > 0;

    /// <summary>見ているタブ・そのページ・ペインの出し入れが変わったら呼ぶ。</summary>
    public void Update()
    {
        if (!Applies())
        {
            _timer.Stop();
            Model.IsShown = false;
            Model.ClearSelection();
            return;
        }
        _timer.Start();
        _ = ScanAsync();
    }

    private bool Applies()
        => _pane.IsVisible && !_isTiled() && _activeTab() is { IsStartPage: true } tab
           && BrowserDisplayMapper.CurrentUrl(tab.View.TryUrl(), tab.PendingUrl) == BrowserPaneController.StartPageUrl;

    private async Task ScanAsync()
    {
        if (_scanning)
            return;
        _scanning = true;
        try
        {
            var terminals = Terminals();
            var history = _browser.LocalHistory();
            var servers = await Task.Run(() => Find(terminals, history));
            if (!Applies())
                return;
            Model.Apply(servers);
            Model.IsShown = servers.Count > 0;
        }
        finally
        {
            _scanning = false;
        }
    }

    private List<LocalServerTerminal> Terminals()
        => _terminals.AllTabs
            .Select(tab => (Shell: _terminals.ShellProcessId(tab.Id), Title: _status.Title(tab.Id) ?? "Terminal", _status.StatusOf(tab.Id).RunningCommand))
            .Where(t => t.Shell is > 0)
            .Select(t => new LocalServerTerminal(t.Shell!.Value, t.Title, t.RunningCommand))
            .ToList();

    private static IReadOnlyList<LocalServer> Find(IReadOnlyList<LocalServerTerminal> terminals, IReadOnlyList<BrowserHistoryEntry> history)
    {
        try
        {
            return LocalServers.Choose(ListeningPorts.ReachableFromLocalhost(), ClaudeLiveSessions.SnapshotParents(), terminals, history);
        }
        catch (Win32Exception)
        {
            return [];   // プロセスの一覧が取れなかった。次の見回りで取り直す
        }
    }

    /// <summary>アドレス欄が空のときの ↓↑・Enter・Esc を一覧へ回す。扱ったら true。</summary>
    public bool HandleAddressKey(Key key)
    {
        if (!Model.IsShown)
            return false;
        switch (key)
        {
            case Key.Down:
                Model.Move(1);
                return true;
            case Key.Up:
                Model.Move(-1);
                return true;
            case Key.Enter when Model.Selected is { } row:
                Model.OpenCommand.Execute(row);
                return true;
            case Key.Escape when Model.Selected is not null:
                Model.ClearSelection();
                return true;
            default:
                return false;
        }
    }
}
