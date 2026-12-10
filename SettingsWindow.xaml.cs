using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace QuietReader;

public partial class SettingsWindow : Window
{
    /// <summary>用户点“确定”后要写回主窗口的设置（是编辑中的副本本身）</summary>
    public Settings Result { get; private set; }

    private readonly Settings _s;          // 编辑中的副本，主窗口的真实设置不受影响

    public SettingsWindow(Settings settings)
    {
        InitializeComponent();

        _s = settings;
        Result = settings;

        FontSlider.Value = settings.FontSize;
        FontLabel.Text = $"{settings.FontSize}";
        FontPreview.FontSize = settings.FontSize;
        WordsSlider.Value = settings.WordsPerPage;
        WordsLabel.Text = settings.WordsPerPage.ToString();
        LinesSlider.Value = settings.LinesPerPage;
        LinesLabel.Text = settings.LinesPerPage.ToString();
        OpacitySlider.Value = settings.BgOpacity * 100;
        OpacityLabel.Text = $"{settings.BgOpacity * 100:F0}%";
        TextColorPreview.Fill = settings.TextColorBrush;
        BgColorPreview.Fill = settings.BgColorBrush;
        HotkeyPrevBox.Text = settings.HotkeyPrev;
        HotkeyNextBox.Text = settings.HotkeyNext;
        HotkeyHideBox.Text = settings.HotkeyHide;
        FullscreenHideCheck.IsChecked = settings.AutoHideOnFullscreen;
    }

    private void FullscreenHide_Changed(object sender, RoutedEventArgs e)
    {
        // 只是一个开关，不涉及预览，改副本即可（取消时副本整个丢弃）
        _s.AutoHideOnFullscreen = FullscreenHideCheck.IsChecked == true;
    }

    // 字体大小实时预览
    private void FontSlider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded) return;
        _s.FontSize = (int)FontSlider.Value;
        FontLabel.Text = $"{_s.FontSize}";
        FontPreview.FontSize = _s.FontSize;
        PreviewOnOwner();
    }

    // 透明度实时预览
    private void OpacitySlider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded) return;
        _s.BgOpacity = OpacitySlider.Value / 100;
        OpacityLabel.Text = $"{OpacitySlider.Value:F0}%";
        PreviewOnOwner();
    }

    // 每行字数实时预览
    private void WordsSlider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded) return;
        _s.WordsPerPage = (int)WordsSlider.Value;
        WordsLabel.Text = _s.WordsPerPage.ToString();
        PreviewOnOwner();
    }

    // 显示行数实时预览
    private void LinesSlider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded) return;
        _s.LinesPerPage = (int)LinesSlider.Value;
        LinesLabel.Text = _s.LinesPerPage.ToString();
        PreviewOnOwner();
    }

    private void PreviewOnOwner()
    {
        if (Owner is MainWindow main)
            main.PreviewSettings(_s);
    }

    private void TextColor_Click(object sender, RoutedEventArgs e)
    {
        var color = PickColor(_s.TextColor);
        if (color != null)
        {
            _s.TextColor = color;
            TextColorPreview.Fill = Settings.ParseColor(color);
            PreviewOnOwner();
        }
    }

    private void BgColor_Click(object sender, RoutedEventArgs e)
    {
        var color = PickColor(_s.BgColor);
        if (color != null)
        {
            _s.BgColor = color;
            BgColorPreview.Fill = Settings.ParseColor(color);
            PreviewOnOwner();
        }
    }

    private string? PickColor(string current)
    {
        var dlg = new Window
        {
            Title = "输入颜色（如 #000000 或 Red）",
            Width = 300,
            Height = 150,
            Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize
        };

        var panel = new System.Windows.Controls.StackPanel { Margin = new Thickness(10) };
        var box = new System.Windows.Controls.TextBox { Text = current, Margin = new Thickness(0, 0, 0, 8) };
        var error = new System.Windows.Controls.TextBlock
        {
            Foreground = Brushes.IndianRed,
            FontSize = 11,
            Margin = new Thickness(0, 0, 0, 8),
            Visibility = Visibility.Collapsed
        };
        var ok = new System.Windows.Controls.Button
        {
            Content = "确定",
            Width = 80,
            HorizontalAlignment = HorizontalAlignment.Right,
            IsDefault = true
        };

        ok.Click += (_, _) =>
        {
            var text = box.Text.Trim();
            if (!IsValidColor(text))
            {
                error.Text = "颜色格式不对，试试 #336699 或 Red";
                error.Visibility = Visibility.Visible;
                return;
            }
            dlg.DialogResult = true;
        };

        panel.Children.Add(box);
        panel.Children.Add(error);
        panel.Children.Add(ok);
        dlg.Content = panel;

        return dlg.ShowDialog() == true ? box.Text.Trim() : null;
    }

    private static bool IsValidColor(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        try
        {
            ColorConverter.ConvertFromString(text);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private void HotkeyBox_KeyDown(object sender, KeyEventArgs e)
    {
        e.Handled = true;

        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.LeftShift or Key.RightShift or Key.LeftCtrl or Key.RightCtrl
            or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin)
            return;

        var parts = new List<string>();
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Windows)) parts.Add("Win");

        // 不带修饰键的单个按键会变成全局劫持（比如按 D 就翻页），不予接受
        if (parts.Count == 0) return;

        parts.Add(key.ToString());
        var hotkey = string.Join("+", parts);

        var box = (System.Windows.Controls.TextBox)sender;
        box.Text = hotkey;

        if (box == HotkeyPrevBox) _s.HotkeyPrev = hotkey;
        else if (box == HotkeyNextBox) _s.HotkeyNext = hotkey;
        else if (box == HotkeyHideBox) _s.HotkeyHide = hotkey;
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        Result = _s;
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
