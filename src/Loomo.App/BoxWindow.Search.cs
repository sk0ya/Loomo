using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using sk0ya.Loomo.App.Services;

namespace sk0ya.Loomo.App.Views;

/// <summary>帯の検索欄の候補と、虫眼鏡（§21.6.4）。打つたびに選んでいる部屋へ聞き、欄の下に出す。</summary>
internal sealed partial class BoxWindow
{
    private readonly DispatcherTimer _suggestDelay = new() { Interval = TimeSpan.FromMilliseconds(160) };
    private int _suggestRound;

    private void InitializeSearch()
    {
        _suggestDelay.Tick += (_, _) => Suggest();
        SearchPopup.CustomPopupPlacementCallback = (popup, target, _) =>
            [new CustomPopupPlacement(new Point(target.Width - popup.Width, target.Height + 4), PopupPrimaryAxis.Horizontal), new CustomPopupPlacement(new Point(0, target.Height + 4), PopupPrimaryAxis.Horizontal)];
        SearchSuggestions.Chosen += row => _ = ChooseAsync(row);
    }

    private void OnSearchTextChanged(object sender, TextChangedEventArgs e) => QueueSuggest();

    /// <summary>続けて打つ間は待ち、前の候補は次が届くまで出しておく。</summary>
    private void QueueSuggest()
    {
        _suggestRound++;
        _suggestDelay.Stop();
        if (_searching && SearchInput.Text.Trim().Length > 0)
            _suggestDelay.Start();
        else
            CloseSuggestions();
    }

    private async void Suggest()
    {
        _suggestDelay.Stop();
        var (round, text) = (_suggestRound, SearchInput.Text.Trim());
        var found = await _box.SuggestAsync(text);
        if (round != _suggestRound || !_searching)
            return;
        if (found is null)
        {
            CloseSuggestions();
            return;
        }
        SearchSuggestions.Show(text, found);
        SearchPopup.IsOpen = true;
    }

    private void CloseSuggestions()
    {
        _suggestRound++;
        _suggestDelay.Stop();
        if (SearchPopup.IsOpen)
            _box.StopSuggesting();
        SearchPopup.IsOpen = false;
    }

    private async Task ChooseAsync(SearchSuggestionRow row)
    {
        if (row.Item is not { } item)
        {
            await SearchAllAsync();
            return;
        }
        FinishSearch();
        await _box.OpenSuggestionAsync(item);
    }

    /// <summary>打った語の結果を全部、部屋の検索の画面に出す。</summary>
    private async Task SearchAllAsync()
    {
        CloseSuggestions();
        if (await _box.SearchAsync(SearchInput.Text.Trim()))
            FinishSearch();
        else
            ((IBoxView)this).ShowError("ワークスペースが応答しないため、検索できませんでした。少し待ってからもう一度お試しください。");
    }

    private void FinishSearch()
    {
        SearchInput.Clear();
        LeaveSearch();
    }

    /// <summary>虫眼鏡：検索の画面を開く・閉じる。欄に語があれば、その語で探す。</summary>
    private async void OnSearchGlyphClick(object sender, RoutedEventArgs e)
    {
        if (SearchInput.Text.Trim().Length > 0)
        {
            await SearchAllAsync();
            return;
        }
        LeaveSearch();
        if (!await _box.ToggleSearchAsync())
            ((IBoxView)this).ShowError("ワークスペースが応答しないため、検索を開けませんでした。少し待ってからもう一度お試しください。");
        _box.GiveForegroundSoon();
    }
}
