using System;
using System.Windows.Controls;
using System.Windows.Input;
using sk0ya.Loomo.App.ViewModels;

namespace sk0ya.Loomo.App.Services;

/// <summary>アドレス入力、候補一覧、候補の選択操作をまとめて扱う。</summary>
internal sealed class BrowserAddressSuggestionController
{
    private readonly BrowserViewModel _viewModel;
    // アドレス欄と候補の一覧はペインの上の帯にあり、帯はペインが見えたときに作る（Attach）。
    // それまでに来た SetText（起動の部屋の復元）は覚えておき、作ったときに入れる。
    private TextBox? _addressBox;
    private ListBox? _suggestions;
    private string? _pendingText;
    private readonly Func<string?> _currentAddress;
    private readonly Action<string> _navigate;
    private bool _suppressSuggestions;

    internal BrowserAddressSuggestionController(
        BrowserViewModel viewModel,
        Func<string?> currentAddress,
        Action<string> navigate)
    {
        _viewModel = viewModel;
        _currentAddress = currentAddress;
        _navigate = navigate;
    }

    /// <summary>帯ができた。覚えていた欄の中身を入れる。</summary>
    internal void Attach(TextBox addressBox, ListBox suggestions)
    {
        _addressBox = addressBox;
        _suggestions = suggestions;
        if (_pendingText is { } pending)
        {
            _pendingText = null;
            SetText(pending);
        }
    }

    /// <summary>アドレス欄に入力の焦点があるか（帯がまだ無ければ無い）。</summary>
    internal bool IsEditing => _addressBox?.IsKeyboardFocusWithin == true;

    internal void SetText(string text)
    {
        if (_addressBox is null)
        {
            _pendingText = text;
            _viewModel.IsSuggestionsOpen = false;
            return;
        }
        _suppressSuggestions = true;
        // 空白のページ（about:blank）はアドレス欄を空にして、欄の案内（「URL か検索語を入力」）を見せる。
        try { _addressBox.Text = string.Equals(text, "about:blank", StringComparison.OrdinalIgnoreCase) ? "" : text; }
        finally { _suppressSuggestions = false; }
        CloseSuggestions();
    }

    internal void OnTextChanged()
    {
        if (!_suppressSuggestions && _addressBox is not null)
            _viewModel.UpdateSuggestions(_addressBox.Text);
    }

    internal void OnLostFocus()
    {
        if (_suggestions is null || (!_suggestions.IsKeyboardFocusWithin && !_suggestions.IsMouseOver))
            CloseSuggestions();
    }

    internal void CloseSuggestions()
    {
        _viewModel.IsSuggestionsOpen = false;
        if (_suggestions is not null)
            _suggestions.SelectedIndex = -1;
    }

    internal void HandleKey(KeyEventArgs e)
    {
        if (_addressBox is null || _suggestions is null)
            return;
        switch (BrowserChromePolicy.ResolveAddressAction(e.Key, _viewModel.IsSuggestionsOpen))
        {
            case BrowserAddressKeyAction.Commit:
                var address = BrowserChromePolicy.AddressToCommit(
                    _viewModel.IsSuggestionsOpen,
                    (_suggestions.SelectedItem as BrowserLinkViewModel)?.Url,
                    _addressBox.Text);
                CloseSuggestions();
                _navigate(address);
                break;
            case BrowserAddressKeyAction.MoveDown:
                MoveSuggestion(1);
                break;
            case BrowserAddressKeyAction.MoveUp:
                MoveSuggestion(-1);
                break;
            case BrowserAddressKeyAction.DismissSuggestions:
                CloseSuggestions();
                break;
            case BrowserAddressKeyAction.RestoreCurrentAddress:
                SetText(_currentAddress() ?? string.Empty);
                break;
            case null:
                return;
        }
        e.Handled = true;
    }

    private void MoveSuggestion(int delta)
    {
        if (_suggestions is null)
            return;
        var next = BrowserChromePolicy.NextSuggestionIndex(
            _suggestions.SelectedIndex, _suggestions.Items.Count, delta);
        if (next < 0) return;
        _suggestions.SelectedIndex = next;
        _suggestions.ScrollIntoView(_suggestions.SelectedItem);
    }
}
