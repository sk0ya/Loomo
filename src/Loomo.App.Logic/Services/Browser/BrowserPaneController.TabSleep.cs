namespace sk0ya.Loomo.App.Services;

/// <summary>見ていないタブを休ませる（<see cref="BrowserTabSleepPolicy"/>）。1 分ごとに見回り、裏に回ってから設定の長さが
/// たったタブのページを閉じる。タブ（名前・アイコン・URL・並び・ピン留め）は残し、行き先を <see cref="BrowserTab.PendingUrl"/>
/// に預けて「復元したまま開いていない」タブと同じ姿へ戻す——次に前へ出したときの実体化がそのまま読み直しになる。</summary>
internal sealed partial class BrowserPaneController
{
    private System.Windows.Threading.DispatcherTimer? _sleepTimer;

    /// <summary>見回りを始める（何度呼んでもよい）。ページを 1 枚でも開いたときに呼ぶ——開いていなければ休ませるものも無い。</summary>
    private void StartSleepWatch()
    {
        if (_sleepTimer is not null)
            return;
        _sleepTimer = new System.Windows.Threading.DispatcherTimer(DispatcherPriority.Background, Dispatcher)
        {
            Interval = TimeSpan.FromMinutes(1),
        };
        _sleepTimer.Tick += (_, _) => SleepIdleTabs(DateTime.UtcNow);
        _sleepTimer.Start();
    }

    /// <summary>休ませてよいタブを休ませる。設定は毎回引く（変えたら次の見回りから効く）。</summary>
    internal void SleepIdleTabs(DateTime nowUtc)
    {
        if (_activeBrowserTab is { } active)
            active.LastShownUtc = nowUtc;
        var minutes = _settings.BrowserTabSleepMinutes;
        if (minutes <= 0)
            return;
        var downloads = _vm.Browser.ActiveDownloadCount > 0;
        foreach (var tab in AllBrowserTabs().ToList()) {
            bool playing;
            try { playing = tab.View.TryCore()?.IsDocumentPlayingAudio == true; }
            catch { playing = false; }
            var facts = new BrowserTabSleepFacts(
                IsRealized: tab.View.TryCore() is not null,
                IsSleeping: tab.IsSleeping,
                IsActive: ReferenceEquals(tab, _activeBrowserTab),
                IsPinned: tab.IsPinned,
                IsLoading: tab.IsLoading,
                IsPlayingAudio: playing,
                DownloadsActive: downloads,
                LastShownUtc: tab.LastShownUtc);
            if (BrowserTabSleepPolicy.ShouldSleep(facts, nowUtc, minutes))
                SleepBrowserTab(tab);
        }
    }

    /// <summary>いまのワークスペースと、裏のワークスペースのタブ全部（同じタブは 1 回だけ）。</summary>
    private IEnumerable<BrowserTab> AllBrowserTabs()
        => _browserTabs.Concat(_browserWorkspaces.Values.SelectMany(w => w.Tabs)).Distinct();

    /// <summary>タブのページを閉じ、行き先だけ預けた新しいコントロールに差し替える。いまのワークスペースのタブなら器の同じ位置へ戻す
    /// （裏のワークスペースのタブは切り替えたときに <c>AttachBrowserTabsAsync</c> が載せる）。</summary>
    private void SleepBrowserTab(BrowserTab tab)
    {
        var url = BrowserDisplayMapper.CurrentUrl(tab.View.TryUrl(), tab.PendingUrl);
        if (string.IsNullOrWhiteSpace(url))
            return;   // 行き先の分からないタブは閉じると戻せない
        var old = tab.View;
        tab.Title = tab.CurrentTitle;   // 閉じたあとは覚えている題で出す
        double zoom;
        try { zoom = old.ZoomFactor; }
        catch { zoom = 1.0; }
        if (old.TryCore() is { } core)
            core.FaviconChanged -= OnBrowserFaviconChanged;
        old.NavigationCompleted -= OnBrowserNavigationCompleted;
        var index = BrowserContentHost.Children.IndexOf(old);
        if (index >= 0)
            BrowserContentHost.Children.Remove(old);
        try { old.Dispose(); } catch { }
        var replacement = CreateBrowserView();
        if (Math.Abs(zoom - 1.0) > 0.001)
            replacement.ZoomFactor = zoom;   // 拡大はタブごと。読み直しても同じ大きさで出す
        tab.View = replacement;
        tab.PendingUrl = url;
        tab.RealizationStarted = false;
        tab.IsLoading = false;
        tab.IsSleeping = true;
        AttachBrowserView(tab, replacement);
        if (index >= 0)
            BrowserContentHost.Children.Insert(index, replacement);
        _vm.Tabs.SetBrowserTabSleeping(tab.Id, true);
    }

    /// <summary>前に出した・実体化した：見た時刻を進め、休んでいた印を下ろす。</summary>
    private void MarkBrowserTabShown(BrowserTab tab)
    {
        tab.LastShownUtc = DateTime.UtcNow;
        if (!tab.IsSleeping)
            return;
        tab.IsSleeping = false;
        _vm.Tabs.SetBrowserTabSleeping(tab.Id, false);
    }
}
