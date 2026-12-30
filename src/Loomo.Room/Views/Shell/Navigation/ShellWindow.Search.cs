namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: 検索の画面（§21.6.4）。箱の虫眼鏡・検索のキー・「このフォルダーで検索」・:grep から、部屋の上に重ねて出す。</summary>
public partial class ShellWindow {
    private SearchOverlay? _search;
    private SearchOverlay SearchScreen => _search ??= CreateSearchOverlay();

    private SearchOverlay CreateSearchOverlay() {
        var view = PaneContent<SearchPanelView>(SearchPaneHost);
        var screen = new SearchOverlay(SearchScreenArea, SearchPane, view.FocusQuery, view.FocusResults,
            () => { if (_focusedRegion?.Pane is { } pane) FocusPane(pane); });
        view.CloseRequested += () => screen.Close(refocusPane: true);
        // 結果を開いたら、開いた物が隠れないよう閉じる（語と結果は残る）。
        view.Opening += () => screen.Close(refocusPane: false);
        return screen;
    }

    private bool IsSearchOpen => _search is { IsOpen: true };

    /// <summary>検索を開く。対象を明示したコマンドでは、その対象へ切り替えてから検索欄へフォーカスする。</summary>
    private void OpenSearch(SearchScope? scope = null) {
        if (scope is { } value)
            _vm.SearchPanel.Scope = value;
        // 検索を開く＝これから打つ。残したタブを見ていたら現在の検索（入力欄）へ戻す。
        _vm.SearchPanel.ShowLive();
        SearchScreen.Show();
    }

    /// <summary>検索のキー。閉じていれば開き（探す場所は箱の検索欄に合わせる）、開いていれば入力を保ったまま検索対象を巡回する。</summary>
    private void OpenOrCycleSearch() {
        if (IsSearchOpen) {
            CycleSearchScope(+1);
            return;
        }
        OpenSearch();
        _boxed?.Command(BoxCommand.SearchPlace);
    }

    private void CycleSearchScope(int direction) {
        if (!IsSearchOpen) {
            OpenSearch();
            return;
        }
        _vm.SearchPanel.CycleScope(direction);
        SearchScreen.Show();
    }

    private void SearchInFolder(string path) {
        _vm.SearchPanel.SetSearchRoot(path);
        OpenSearch();
    }

    /// <summary>選んだ結果を開いた後の焦点。:grep は結果を出したまま最初の一致を後ろに見せるので、結果に置く。</summary>
    private void FocusAfterSearchHit(string path) {
        if (IsSearchOpen)
            SearchScreen.FocusResults();
        else
            FocusPane(SearchPdf.IsPdf(path) ? PaneKind.EditorSupport : PaneKind.Editor);
    }


    void IBoxedRoomView.Search(RoomSearch search) {
        if (search.Text.Length > 0) {
            _vm.SearchPanel.SearchText(search.Text, search.Place);
            OpenSearch(SearchScope.Text);
            return;
        }
        if (search.Ask == RoomSearchAsk.Toggle) {
            if (IsSearchOpen) {
                SearchScreen.Close(refocusPane: true);
                return;
            }
            OpenSearch();
        }
        if (IsSearchOpen)
            _vm.SearchPanel.MoveTo(search.Place);
    }

    private void OnSearchScreenSizeChanged(object sender, SizeChangedEventArgs e) => _search?.UpdateSize(e.NewSize.Width, e.NewSize.Height);
    private void OnSearchScreenOutsideMouseDown(object sender, MouseButtonEventArgs e) {
        SearchScreen.Close(refocusPane: true);
        e.Handled = true;
    }
    private void OnSearchScreenMouseDown(object sender, MouseButtonEventArgs e) => e.Handled = true;
    private void OnSearchScreenKeyDown(object sender, KeyEventArgs e) {
        if (e.Key != Key.Escape)
            return;
        SearchScreen.Close(refocusPane: true);
        e.Handled = true;
    }
}
