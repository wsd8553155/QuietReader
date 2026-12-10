using System.Windows;
using System.Windows.Input;

namespace QuietReader;

public partial class SearchWindow : Window
{
    public long SelectedOffset { get; private set; }
    private readonly string _text;
    private List<SearchResult> _results = new();

    public SearchWindow(string text)
    {
        InitializeComponent();
        _text = text;
        SearchBox.Focus();
    }

    private void DoSearch()
    {
        var keyword = SearchBox.Text.Trim();
        if (string.IsNullOrEmpty(keyword)) return;

        _results = ChapterParser.Search(_text, keyword, CaseSensitive.IsChecked == true);
        ResultList.Items.Clear();
        foreach (var r in _results)
            ResultList.Items.Add(r.Context);

        ResultCount.Text = _results.Count > 0 ? $"{_results.Count} 个结果" : "未找到";

        if (_results.Count > 0)
        {
            ResultList.SelectedIndex = 0;
            SelectedOffset = _results[0].Offset;
        }
    }

    private void Search_Click(object sender, RoutedEventArgs e) => DoSearch();

    private void SearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) DoSearch();
    }

    private void Prev_Click(object sender, RoutedEventArgs e)
    {
        if (_results.Count == 0) return;
        int idx = (ResultList.SelectedIndex - 1 + _results.Count) % _results.Count;
        ResultList.SelectedIndex = idx;
        SelectedOffset = _results[idx].Offset;
    }

    private void Next_Click(object sender, RoutedEventArgs e)
    {
        if (_results.Count == 0) return;
        int idx = (ResultList.SelectedIndex + 1) % _results.Count;
        ResultList.SelectedIndex = idx;
        SelectedOffset = _results[idx].Offset;
    }

    private void ResultList_DoubleClick(object sender, RoutedEventArgs e)
    {
        if (ResultList.SelectedIndex >= 0)
        {
            SelectedOffset = _results[ResultList.SelectedIndex].Offset;
            DialogResult = true;
        }
    }
}
