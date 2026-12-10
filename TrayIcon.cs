using System.Drawing;
using WinForms = System.Windows.Forms;
using Size = System.Drawing.Size;

namespace QuietReader;

/// <summary>
/// 系统托盘图标。窗口隐藏后如果没有任何托盘入口，就只能靠全局快捷键找回窗口；
/// 一旦快捷键被别人占用，程序就等于“丢了”。
/// </summary>
public sealed class TrayIcon : IDisposable
{
    private readonly WinForms.NotifyIcon _notifyIcon;
    private readonly WinForms.ToolStripMenuItem _toggleItem;
    private readonly Func<bool> _isWindowVisible;
    private bool _disposed;

    public TrayIcon(
        Func<bool> isWindowVisible,
        Action toggleWindow,
        Action openFile,
        Action openChapters,
        Action openSearch,
        Action openSettings,
        Action exit)
    {
        _isWindowVisible = isWindowVisible;

        var menu = new WinForms.ContextMenuStrip();
        _toggleItem = new WinForms.ToolStripMenuItem("隐藏阅读条", null, (_, _) => toggleWindow());
        menu.Items.Add(_toggleItem);
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add(new WinForms.ToolStripMenuItem("打开文件...", null, (_, _) => openFile()));
        menu.Items.Add(new WinForms.ToolStripMenuItem("目录", null, (_, _) => openChapters()));
        menu.Items.Add(new WinForms.ToolStripMenuItem("查找", null, (_, _) => openSearch()));
        menu.Items.Add(new WinForms.ToolStripMenuItem("设置", null, (_, _) => openSettings()));
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add(new WinForms.ToolStripMenuItem("退出", null, (_, _) => exit()));

        // 菜单弹出时同步一下“显示/隐藏”的文案
        menu.Opening += (_, _) => _toggleItem.Text = _isWindowVisible() ? "隐藏阅读条" : "显示阅读条";

        _notifyIcon = new WinForms.NotifyIcon
        {
            Text = "QuietReader",
            Icon = LoadIcon(),
            Visible = true,
            ContextMenuStrip = menu
        };
        _notifyIcon.DoubleClick += (_, _) => toggleWindow();
    }

    /// <summary>鼠标悬停提示，用来显示当前书名和进度</summary>
    public void SetTooltip(string text)
    {
        if (_disposed) return;

        // NotifyIcon.Text 超过 63 个字符会抛异常
        if (text.Length > 63) text = text[..60] + "…";
        _notifyIcon.Text = text;
    }

    private static Icon LoadIcon()
    {
        try
        {
            var stream = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/app.ico"))?.Stream;
            if (stream != null)
            {
                using (stream)
                    return new Icon(stream, WinForms.SystemInformation.SmallIconSize);
            }
        }
        catch
        {
            // 资源读不到就用系统默认图标，不能因为图标让程序起不来
        }
        return SystemIcons.Application;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
    }
}
