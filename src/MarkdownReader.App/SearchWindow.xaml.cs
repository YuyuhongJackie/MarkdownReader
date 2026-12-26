using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using MarkdownReader.Core.Models;
using MarkdownReader.Core.Services;

namespace MarkdownReader.App;

public partial class SearchWindow : Window
{
    private readonly SearchService _searchService;
    private readonly string _root;
    private readonly ObservableCollection<SearchMatch> _matches = [];
    private CancellationTokenSource? _cancellation;

    public SearchWindow(SearchService searchService, string root)
    {
        InitializeComponent();
        _searchService = searchService;
        _root = root;
        ResultsList.ItemsSource = _matches;
        ScopeText.Text = root;
        StatusText.Text = "Ready";
    }

    public SearchMatch? SelectedMatch { get; private set; }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        QueryBox.Focus();
    }

    private async void Search_Click(object sender, RoutedEventArgs e)
    {
        await RunSearchAsync();
    }

    private async Task RunSearchAsync()
    {
        var query = QueryBox.Text.Trim();
        if (query.Length == 0)
        {
            return;
        }

        _cancellation?.Cancel();
        _cancellation = new CancellationTokenSource();
        StatusText.Text = "Searching...";
        _matches.Clear();

        try
        {
            var results = await _searchService.SearchAsync(_root, query, cancellationToken: _cancellation.Token);
            foreach (var result in results)
            {
                _matches.Add(result);
            }

            StatusText.Text = $"{results.Count} matches";
            if (_matches.Count > 0)
            {
                ResultsList.SelectedIndex = 0;
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void QueryBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            _ = RunSearchAsync();
            e.Handled = true;
        }
        else if (e.Key == Key.Down && _matches.Count > 0)
        {
            ResultsList.Focus();
            ResultsList.SelectedIndex = Math.Min(_matches.Count - 1, ResultsList.SelectedIndex + 1);
            e.Handled = true;
        }
    }

    private void ResultsList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        OpenSelected();
    }

    private void OpenSelected_Click(object sender, RoutedEventArgs e)
    {
        OpenSelected();
    }

    private void OpenSelected()
    {
        if (ResultsList.SelectedItem is not SearchMatch match)
        {
            return;
        }

        SelectedMatch = match;
        DialogResult = true;
    }
}
