using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using sk0ya.Loomo.App.Services;

namespace sk0ya.Loomo.App.Views;

/// <summary>箱の検索欄の下に出す候補（§21.6.4）。何を探すか・いつ出すかは箱の窓が決める。</summary>
public partial class SearchSuggestionsView : UserControl
{
    public static readonly DependencyProperty QueryProperty =
        DependencyProperty.Register(nameof(Query), typeof(string), typeof(SearchSuggestionsView), new PropertyMetadata(""));

    private IReadOnlyList<SearchSuggestionRow> _rows = [];

    public SearchSuggestionsView() => InitializeComponent();

    /// <summary>候補の中で強調する語。</summary>
    public string Query
    {
        get => (string)GetValue(QueryProperty);
        set => SetValue(QueryProperty, value);
    }

    /// <summary>行を押した。</summary>
    public event Action<SearchSuggestionRow>? Chosen;

    /// <summary>↑↓ で選んでいる行。選んでいなければ null。</summary>
    public SearchSuggestionRow? Selected => Rows.SelectedItem as SearchSuggestionRow;

    public void Show(string query, IReadOnlyList<SearchSuggestion> found)
    {
        Query = query;
        Rows.ItemsSource = _rows = SearchSuggestionRows.Build(found);
    }

    public void Move(int delta)
    {
        Rows.SelectedIndex = SearchSuggestionRows.Move(_rows, Rows.SelectedIndex, delta);
        if (Rows.SelectedItem is { } item)
            Rows.ScrollIntoView(item);
    }

    private void OnRowClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is ListBoxItem { DataContext: SearchSuggestionRow { CanChoose: true } row })
            Chosen?.Invoke(row);
    }
}
