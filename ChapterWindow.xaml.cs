using System.Windows;
using System.Windows.Controls;

namespace QuietReader;

public partial class ChapterWindow : Window
{
    public long SelectedOffset { get; private set; }
    private readonly List<Chapter> _chapters;

    public ChapterWindow(List<Chapter> chapters, long currentOffset)
    {
        InitializeComponent();
        _chapters = chapters;

        int activeIdx = 0;
        for (int i = 0; i < chapters.Count; i++)
        {
            ChapterList.Items.Add(chapters[i].Title);
            if (chapters[i].Offset <= currentOffset) activeIdx = i;
        }
        ChapterList.SelectedIndex = activeIdx;
        Loaded += (_, _) => ChapterList.ScrollIntoView(ChapterList.SelectedItem);
    }

    private void ChapterList_DoubleClick(object sender, RoutedEventArgs e)
    {
        if (ChapterList.SelectedIndex >= 0)
        {
            SelectedOffset = _chapters[ChapterList.SelectedIndex].Offset;
            DialogResult = true;
        }
    }
}
