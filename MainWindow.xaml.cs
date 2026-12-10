using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace QuietReader;

public partial class MainWindow : Window
{
    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    private const int WM_HOTKEY = 0x0312;
    private const int HOTKEY_PREV = 1, HOTKEY_NEXT = 2, HOTKEY_HIDE = 3;

    [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr hmodWinEventProc, WinEventDelegate lpfnWinEventProc, uint idProcess, uint idThread, uint dwFlags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hWinEventHook);
    private delegate void WinEventDelegate(IntPtr hWinEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime);
    private const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
    private const uint WINEVENT_OUTOFCONTEXT = 0x0000;
    private const uint WINEVENT_SKIPOWNPROCESS = 0x0002;
    private IntPtr _winEventHook;
    private WinEventDelegate? _winEventDelegate;
    private bool _topmostPending;

    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    /// <summary>点自己不抢焦点：阅读条是常驻浮层，抢走焦点会打断正在打字/放映的用户</summary>
    private const int WS_EX_NOACTIVATE = 0x08000000;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left; public int Top; public int Right; public int Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);
    private const uint MONITOR_DEFAULTTONEAREST = 0x00000002;

    // 资源管理器拖文件有两条通道：WPF 的 AllowDrop 走 OLE，另外这条是 shell 的 WM_DROPFILES。
    // 分层窗口（AllowsTransparency）上 OLE 命中测试偶尔不灵，多留一条通道兜底。
    [DllImport("shell32.dll")] private static extern void DragAcceptFiles(IntPtr hWnd, bool fAccept);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint DragQueryFile(IntPtr hDrop, uint iFile, StringBuilder lpszFile, uint cch);
    [DllImport("shell32.dll")] private static extern void DragFinish(IntPtr hDrop);
    private const int WM_DROPFILES = 0x0233;

    // ContentText 的 Padding 是 10,6
    private const double ContentPaddingH = 20;
    private const double ContentPaddingV = 12;
    private const string BookEndHint = "（已到末尾，右键可重新打开文件）";
    private const string EncodingAuto = "自动";
    private const string IdleHint = "右键打开文件开始阅读（也可以直接把 txt 拖进来）";

    private Settings _settings = null!;
    /// <summary>设置对话框预览期间指向编辑中的副本，其它时候为 null</summary>
    private Settings? _previewSettings;
    private string _bookContent = "";
    private long _totalChars;
    private readonly Stack<long> _pageHistory = new();
    private readonly StringBuilder _pageBuilder = new();
    private DateTime _lastPositionSave = DateTime.MinValue;
    private DateTime _lastProgressSave = DateTime.MinValue;
    private List<string> _pendingHotkeyFailures = new();
    private bool _hotkeyWarningShown;
    private TrayIcon? _tray;

    /// <summary>
    /// 没有正文时显示什么。窗口尺寸一变就会重排，如果这里不留文案，
    /// 启动时“右键打开文件”的提示会被一次重排清成空白。
    /// </summary>
    private string _emptyText = IdleHint;

    /// <summary>当前书的章节表，LoadBook 时解析一次，进度和目录都复用</summary>
    private List<Chapter> _chapters = new();

    /// <summary>滚轮累计量：一次滚一格是 120，触控板会给出零碎的中间值</summary>
    private int _wheelDelta;

    /// <summary>是不是因为前台全屏才自动藏起来的（是的话离开全屏要自动恢复）</summary>
    private bool _autoHidden;

    /// <summary>拖拽日志只打一次，避免 DragOver 刷屏</summary>
    private bool _dragLogged;

    public MainWindow()
    {
        InitializeComponent();

        _settings = Settings.Load();
        ApplySettings(_settings);
        CreateTrayIcon();
        Loaded += (_, _) => ShowHotkeyWarningIfAny();

        if (!string.IsNullOrEmpty(_settings.BookPath) && File.Exists(_settings.BookPath))
            LoadBook(_settings.BookPath);
        else
            ContentText.Text = _emptyText;
    }

    // ================= 托盘图标 =================

    private void CreateTrayIcon()
    {
        _tray = new TrayIcon(
            isWindowVisible: () => IsVisible,
            toggleWindow: ToggleVisibility,
            openFile: TrayOpenFile,
            openChapters: TrayOpenChapters,
            openSearch: TrayOpenSearch,
            openSettings: TrayOpenSettings,
            exit: TrayExit);
    }

    private void TrayOpenFile()
    {
        BringToFront();
        OpenFile_Click(this, new RoutedEventArgs());
    }

    private void TrayOpenChapters()
    {
        BringToFront();
        ChapterBtn_Click(this, new RoutedEventArgs());
    }

    private void TrayOpenSearch()
    {
        BringToFront();
        SearchBtn_Click(this, new RoutedEventArgs());
    }

    private void TrayOpenSettings()
    {
        BringToFront();
        Settings_Click(this, new RoutedEventArgs());
    }

    private void TrayExit()
    {
        PersistPosition();
        _settings.Save();
        Application.Current.Shutdown();
    }

    private void UpdateTrayTooltip(double percent)
    {
        if (_tray == null) return;

        string name = string.IsNullOrEmpty(_settings.BookPath)
            ? "QuietReader"
            : Path.GetFileNameWithoutExtension(_settings.BookPath);

        _tray.SetTooltip(string.IsNullOrEmpty(_bookContent) ? name : $"{name} · {percent:F1}%");
    }

    // ================= 布局与度量 =================

    private void ApplySettings(Settings s)
    {
        ContentText.Foreground = s.TextColorBrush;
        ContentText.FontSize = s.FontSize;
        MainGrid.Background = s.BgColorBrush;
        ProgressText.Foreground = s.TextColorBrush;
        ChapterIcon.Foreground = s.TextColorBrush;
        SearchIcon.Foreground = s.TextColorBrush;
        CloseIcon.Foreground = s.TextColorBrush;

        double charW = MeasureCharWidth(s.FontSize);
        double lineH = MeasureLineHeight(s.FontSize);

        // 显式锁定行高，确保 TextBlock 渲染和窗口计算用同一个值
        ContentText.LineHeight = lineH;
        ContentText.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        ContentText.Width = charW * s.WordsPerPage + ContentPaddingH;

        // 宽度按右侧进度+图标的实际尺寸算，不再用固定 +100 的猜法（那样文字会被图标压住）
        Width = ContentText.Width + MeasureChromeWidth();
        Height = lineH * s.LinesPerPage + ContentPaddingV;
    }

    /// <summary>设置窗口的实时预览：只改外观，不改真实配置</summary>
    public void PreviewSettings(Settings s)
    {
        _previewSettings = s;
        ApplySettings(s);
        ShowPage(s);
    }

    /// <summary>
    /// 测量元素宽度。内边距由调用方传入：图标是 Border 包着 TextBlock，
    /// 内边距在 Border 上，TextBlock 自己是 0。
    /// </summary>
    private static double MeasureElementWidth(TextBlock tb, string sample, Thickness padding)
    {
        var tf = new Typeface(tb.FontFamily, tb.FontStyle, tb.FontWeight, tb.FontStretch);
        var ft = new FormattedText(sample, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            tf, tb.FontSize, Brushes.Black, 1.0);
        return ft.WidthIncludingTrailingWhitespace + padding.Left + padding.Right;
    }

    /// <summary>右侧进度文字 + 三个图标的实际宽度</summary>
    private double MeasureChromeWidth()
    {
        // 进度文字的样本按“章数位数”估：几百章的书显示“第999章 · 100.0%”时不能把文字挤掉
        string sample = _chapters.Count > 0
            ? $"第{new string('9', Math.Max(2, _chapters.Count.ToString().Length))}章 · 100.0%"
            : "100.0%";

        double progress = MeasureElementWidth(ProgressText, sample, ProgressText.Padding)
                          + ProgressText.Margin.Left + ProgressText.Margin.Right;
        double icons = MeasureElementWidth(ChapterIcon, "\uE14C", ChapterButton.Padding)
                       + MeasureElementWidth(SearchIcon, "\uE11A", SearchButton.Padding)
                       + MeasureElementWidth(CloseIcon, "\uE106", CloseButton.Padding);
        return Math.Ceiling(progress + icons) + 8; // 8 为安全余量
    }

    /// <summary>用 FormattedText 测量当前字号下单个中文字符的实际渲染宽度</summary>
    private double MeasureCharWidth(double fontSize)
    {
        var tf = new Typeface(ContentText.FontFamily, ContentText.FontStyle,
                              ContentText.FontWeight, ContentText.FontStretch);
        var ft = new FormattedText("中", CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            tf, fontSize, Brushes.Black, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        return ft.Width;
    }

    /// <summary>测量 WPF 实际渲染的行高，用单行和双行的高度差得出精确值</summary>
    private double MeasureLineHeight(double fontSize)
    {
        var tf = new Typeface(ContentText.FontFamily, ContentText.FontStyle,
                              ContentText.FontWeight, ContentText.FontStretch);
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var ft1 = new FormattedText("中", CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            tf, fontSize, Brushes.Black, dpi);
        var ft2 = new FormattedText("中\n中", CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            tf, fontSize, Brushes.Black, dpi);

        double lineHeight = ft2.Height - ft1.Height;
        return lineHeight > 0 ? lineHeight : Math.Ceiling(fontSize * 1.35);
    }

    // ================= 分页 =================

    /// <summary>
    /// 唯一的排版入口：从 start 开始拼满 maxLines 行，返回显示文本和实际消耗的字符数。
    /// 显示和翻页都走这里，避免两套逻辑算出不同的页边界。
    /// </summary>
    private (string Text, int Consumed) BuildPage(int start, Settings s)
    {
        _pageBuilder.Clear();

        int cpl = Math.Max(1, s.WordsPerPage);
        int maxLines = Math.Max(1, s.LinesPerPage);
        int pos = Math.Clamp(start, 0, _bookContent.Length);
        int lines = 0;

        while (pos < _bookContent.Length && lines < maxLines)
        {
            int eol = _bookContent.IndexOf('\n', pos);
            if (eol < 0) eol = _bookContent.Length;

            // 空行不占显示行（否则整页会被空行吃掉）
            if (eol == pos) { pos++; continue; }

            int take = Math.Min(cpl, eol - pos);
            if (take < eol - pos) take = AdjustBreak(pos, take);

            _pageBuilder.Append(_bookContent, pos, take).Append('\n');
            pos += take;
            lines++;
        }

        return (_pageBuilder.ToString().TrimEnd('\n'), Math.Max(0, pos - start));
    }

    /// <summary>把切点挪到更自然的位置：不切开代理对（emoji/生僻字），不切碎英文单词</summary>
    private int AdjustBreak(int start, int take)
    {
        while (take > 1 && char.IsLowSurrogate(_bookContent[start + take])) take--;

        int cut = start + take;
        if (cut < _bookContent.Length && IsLatinWordChar(_bookContent[cut]) && IsLatinWordChar(_bookContent[cut - 1]))
        {
            // 1) 优先退到最近的空格
            for (int i = take - 1; i >= 1 && take - i <= 16; i--)
            {
                if (_bookContent[start + i - 1] is ' ' or '\t')
                    return i >= take / 2 ? i : take;
            }

            // 2) 中英混排没有空格时，退到这个英文单词的开头
            int wordStart = take;
            while (wordStart > 1 && IsLatinWordChar(_bookContent[start + wordStart - 1]))
                wordStart--;

            // 断点太靠前（比如段落开头就是个超长单词）就宁可硬切，别浪费整行
            if (wordStart >= take / 2) return wordStart;
        }
        return Math.Max(1, take);
    }

    private static bool IsLatinWordChar(char c) =>
        c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '\'' or '-';

    private int ClampOffset(long offset) => (int)Math.Clamp(offset, 0, _totalChars);

    private void ShowPage() => ShowPage(_previewSettings ?? _settings);

    private void ShowPage(Settings s)
    {
        if (string.IsNullOrEmpty(_bookContent))
        {
            ContentText.Text = _emptyText;
            ProgressText.Text = "";
            UpdateTrayTooltip(0);
            return;
        }

        int start = ClampOffset(s.CharOffset);
        if (start >= _totalChars)
        {
            // 以前这里直接显示空白，用户只看到一条空横条，完全不知道发生了什么
            ContentText.Text = BookEndHint;
            SetProgress(_totalChars, 100);
            UpdateTrayTooltip(100);
            return;
        }

        var (text, consumed) = BuildPage(start, s);
        ContentText.Text = text;

        double progress = _totalChars > 0 ? (double)(start + consumed) / _totalChars * 100 : 0;
        double shown = Math.Min(progress, 100);
        SetProgress(start + consumed, shown);
        UpdateTrayTooltip(shown);
    }

    /// <summary>进度文字：能定位到章节就带上“第几章”，比一串百分比更容易判断读到哪了</summary>
    private void SetProgress(long endOffset, double percent)
    {
        int index = FindChapterIndex(endOffset);
        ProgressText.Text = index < 0 ? $"{percent:F1}%" : $"第{index + 1}章 · {percent:F1}%";
    }

    /// <summary>二分找 offset 落在第几章，返回 -1 表示还在第一章之前（书名、简介那段）</summary>
    private int FindChapterIndex(long offset)
    {
        int lo = 0, hi = _chapters.Count - 1, result = -1;
        while (lo <= hi)
        {
            int mid = lo + (hi - lo) / 2;
            if (_chapters[mid].Offset <= offset)
            {
                result = mid;
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }
        return result;
    }

    private void TurnPage(bool next)
    {
        if (string.IsNullOrEmpty(_bookContent)) return;

        int start = ClampOffset(_settings.CharOffset);

        if (next)
        {
            var (_, consumed) = BuildPage(start, _settings);
            if (consumed <= 0) return;
            _pageHistory.Push(start);
            _settings.CharOffset = start + consumed;
        }
        else
        {
            _settings.CharOffset = _pageHistory.Count > 0 ? _pageHistory.Pop() : SnapBackOnePage(start);
        }

        ShowPage();
        SaveProgress();
    }

    /// <summary>
    /// 进度落盘。滚轮连续翻页时会一秒钟触发十几次，没必要每次都写 JSON，
    /// 这里限流到 500ms 一次；退出/隐藏时另有强制保存。
    /// </summary>
    private void SaveProgress()
    {
        var now = DateTime.UtcNow;
        if ((now - _lastProgressSave).TotalMilliseconds < 500) return;
        _lastProgressSave = now;
        _settings.Save();
    }

    /// <summary>没有翻页历史（比如刚启动）时往前退一屏，并对齐到段落开头</summary>
    private int SnapBackOnePage(int start)
    {
        if (start <= 0) return 0;

        int step = Math.Max(1, _settings.WordsPerPage * _settings.LinesPerPage);
        int target = Math.Max(0, start - step);
        if (target == 0) return 0;

        int eol = _bookContent.LastIndexOf('\n', target - 1);
        return eol >= 0 ? eol + 1 : target;
    }

    private void JumpTo(long offset)
    {
        _settings.CharOffset = Math.Clamp(offset, 0, _totalChars);
        _pageHistory.Clear();
        ShowPage();
        _settings.Save();
    }

    /// <summary>
    /// 打开一本书。默认接着上次读到的地方继续（进度存在书架里，每本书各一份）；
    /// fromStart 为 true 时从第一页开始。
    /// </summary>
    private void LoadBook(string path, bool fromStart = false)
    {
        try
        {
            // 用户手动指定过编码就以它为准，否则自动探测
            var encoding = _settings.GetBookEncoding(path);
            _bookContent = FileReader.NormalizeNewlines(FileReader.ReadAllText(path, encoding));
            _totalChars = _bookContent.Length;

            _settings.BookPath = path;
            _settings.CharOffset = fromStart ? 0 : _settings.GetBookOffset(path);

            // 章节表只解析一次：进度条上的“第 N 章”和目录窗口都复用这份
            _chapters = ChapterParser.ParseChapters(_bookContent);

            // 章节数会影响进度文字的宽度预算，换了书要重新量一次窗口宽度
            ApplySettings(_settings);

            if (_totalChars == 0)
            {
                _settings.CharOffset = 0;
                _pageHistory.Clear();
                _settings.Save();
                _emptyText = "（这个文件是空的）";
                ContentText.Text = _emptyText;
                ProgressText.Text = "";
                return;
            }

            _emptyText = IdleHint;

            // 位置正好等于文件长度是合法的（读到末尾），只有超出才算失效。
            // 换过编码后字符数会变，旧进度也可能失效，一起在这里兜住。
            if (_settings.CharOffset < 0 || _settings.CharOffset > _totalChars)
            {
                if (_settings.CharOffset != 0)
                    App.Log($"[LoadBook] 记录的位置 {_settings.CharOffset} 超出文件长度 {_totalChars}，从头开始");
                _settings.CharOffset = 0;
            }

            _pageHistory.Clear();
            _settings.Save();
            ShowPage();

            App.Log($"[LoadBook] {Path.GetFileName(path)} 编码={encoding ?? EncodingAuto} " +
                    $"字符={_totalChars} 章节={_chapters.Count} 起点={_settings.CharOffset}");
        }
        catch (Exception ex)
        {
            App.Log($"[LoadBook] 读取失败: {ex}");
            _bookContent = "";
            _totalChars = 0;
            _chapters = new List<Chapter>();
            _emptyText = $"读取失败: {ex.Message}";
            ContentText.Text = _emptyText;
            ProgressText.Text = "";
        }
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        if (_settings != null) ShowPage();
    }

    // ================= 窗口置顶 / 位置 =================

    private void SetupAlwaysOnTop()
    {
        var handle = new WindowInteropHelper(this).Handle;

        // TOOLWINDOW：从 Alt+Tab 列表里隐藏
        // NOACTIVATE：点阅读条不抢焦点，正在打字或放映的窗口不会被打断
        int exStyle = GetWindowLong(handle, GWL_EXSTYLE);
        SetWindowLong(handle, GWL_EXSTYLE, exStyle | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);

        // shell 拖放的兜底通道（和 WPF 的 AllowDrop 并存，谁先到就用谁）
        DragAcceptFiles(handle, true);

        // 其它窗口成为前台后重新压回最上层
        _winEventDelegate = WinEventProc;
        _winEventHook = SetWinEventHook(
            EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND,
            IntPtr.Zero, _winEventDelegate,
            0, 0,
            WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);

        RegisterAllHotkeys();
        RestoreWindowPosition();

        LocationChanged += (_, _) => SaveWindowPosition();
    }

    private void WinEventProc(IntPtr hWinEventHook, uint eventType, IntPtr hwnd,
        int idObject, int idChild, uint dwEventThread, uint dwmsEventTime)
    {
        // 这个回调会在每次切换前台窗口时触发，必须足够轻：
        // 不打日志、不直接改窗口状态，而是合并成一次延迟调用。
        if (eventType != EVENT_SYSTEM_FOREGROUND || _topmostPending) return;

        try
        {
            _topmostPending = true;
            Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
            {
                _topmostPending = false;
                try
                {
                    OnForegroundChanged();
                }
                catch (Exception ex)
                {
                    App.Log($"[OnForegroundChanged] {ex.Message}");
                }
            });
        }
        catch
        {
            // 原生回调里绝不能抛异常
        }
    }

    private void OnForegroundChanged()
    {
        var fg = GetForegroundWindow();
        if (fg == new WindowInteropHelper(this).Handle) return;

        // 前台是全屏应用（放映、游戏、投屏）时自动让位，否则阅读条会糊在人家的画面上
        if (_settings.AutoHideOnFullscreen && IsFullscreenApp(fg))
        {
            if (IsVisible)
            {
                App.Log("[全屏] 前台是全屏应用，自动隐藏阅读条");
                _autoHidden = true;
                Hide();
            }
            return;
        }

        if (_autoHidden)
        {
            // 全屏应用退出/最小化后自动回来，用户不用再去点托盘
            App.Log("[全屏] 全屏应用已退出，恢复显示");
            _autoHidden = false;
            Show();
        }

        if (IsVisible) Topmost = true;
    }

    /// <summary>前台窗口是不是“占满整个显示器”的应用（排除桌面/shell 本身的窗口）</summary>
    private static bool IsFullscreenApp(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return false;
        if (!GetWindowRect(hwnd, out var wr)) return false;

        var monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
        if (monitor == IntPtr.Zero) return false;

        var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monitor, ref mi)) return false;

        // 点桌面 / Win+D 时前台是 Progman，它的矩形也占满屏幕，但那不是“全屏应用”
        var sb = new StringBuilder(64);
        GetClassName(hwnd, sb, sb.Capacity);
        if (sb.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")
            return false;

        // 2px 容差：无边框最大化窗口经常会差一两个像素
        const int tolerance = 2;
        var m = mi.rcMonitor;
        return wr.Left <= m.Left + tolerance
            && wr.Top <= m.Top + tolerance
            && wr.Right >= m.Right - tolerance
            && wr.Bottom >= m.Bottom - tolerance;
    }

    private void RestoreWindowPosition()
    {
        double left = _settings.WindowLeft;
        double top = _settings.WindowTop;

        double vLeft = SystemParameters.VirtualScreenLeft;
        double vTop = SystemParameters.VirtualScreenTop;
        double vRight = vLeft + SystemParameters.VirtualScreenWidth;
        double vBottom = vTop + SystemParameters.VirtualScreenHeight;

        double w = Width > 0 ? Width : ActualWidth;
        double h = Height > 0 ? Height : ActualHeight;

        // 只在窗口已经完全跑到所有屏幕之外（换过显示器/拔掉副屏）时才纠偏。
        // 以前用主屏 WorkArea 硬夹，导致每次启动都把贴着屏幕底部的窗口往上顶一截。
        bool outside = left + w <= vLeft || left >= vRight || top + h <= vTop || top >= vBottom;
        if (outside)
        {
            left = Math.Clamp(left, vLeft, Math.Max(vLeft, vRight - w));
            top = Math.Clamp(top, vTop, Math.Max(vTop, vBottom - h));
            App.Log($"[RestoreWindowPosition] 原位置在屏幕外，已纠偏为 Left={left:F0}, Top={top:F0}");
        }

        Left = left;
        Top = top;
    }

    private void PersistPosition()
    {
        if (double.IsNaN(Left) || double.IsNaN(Top)) return;
        _settings.WindowLeft = Left;
        _settings.WindowTop = Top;
    }

    private void SaveWindowPosition()
    {
        if (!IsVisible) return;

        // 节流：拖动时最多每 800ms 写一次盘
        var now = DateTime.UtcNow;
        if ((now - _lastPositionSave).TotalMilliseconds < 800) return;
        _lastPositionSave = now;

        PersistPosition();
        _settings.Save();
    }

    // ================= 全局快捷键 =================

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook(WndProc);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY)
        {
            int id = wParam.ToInt32();
            if (id == HOTKEY_PREV) TurnPage(false);
            else if (id == HOTKEY_NEXT) TurnPage(true);
            else if (id == HOTKEY_HIDE) ToggleVisibility();
            handled = true;
        }
        else if (msg == WM_DROPFILES)
        {
            try
            {
                var sb = new StringBuilder(1024);
                if (DragQueryFile(wParam, 0, sb, (uint)sb.Capacity) > 0)
                    OpenDroppedFile(sb.ToString());
            }
            catch (Exception ex)
            {
                App.Log($"[拖拽] WM_DROPFILES 处理失败: {ex.Message}");
            }
            finally
            {
                DragFinish(wParam);
            }
            handled = true;
        }
        return IntPtr.Zero;
    }

    private void RegisterAllHotkeys()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero) return;

        UnregisterAllHotkeys();

        var failed = new List<string>();
        TryRegisterHotkey(handle, HOTKEY_PREV, _settings.HotkeyPrev, "上一页", failed);
        TryRegisterHotkey(handle, HOTKEY_NEXT, _settings.HotkeyNext, "下一页", failed);
        TryRegisterHotkey(handle, HOTKEY_HIDE, _settings.HotkeyHide, "隐藏/显示", failed);

        _pendingHotkeyFailures = failed;
        if (failed.Count > 0) App.Log("[Hotkey] 注册失败: " + string.Join(", ", failed));
        if (IsLoaded) ShowHotkeyWarningIfAny();
    }

    private static void TryRegisterHotkey(IntPtr handle, int id, string hotkey, string name, List<string> failed)
    {
        var (mod, vk) = Settings.ParseHotkey(hotkey);
        if (vk == 0) return; // 配置为空
        if (!RegisterHotKey(handle, id, mod, vk)) failed.Add($"{name}：{hotkey}");
    }

    private void ShowHotkeyWarningIfAny()
    {
        if (_hotkeyWarningShown || _pendingHotkeyFailures.Count == 0) return;
        _hotkeyWarningShown = true;

        MessageBox.Show(this,
            "以下快捷键注册失败，可能已被其它程序占用：\n\n"
            + string.Join("\n", _pendingHotkeyFailures)
            + "\n\n请在“设置”里换一个组合键。",
            "快捷键不可用", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private void UnregisterAllHotkeys()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero) return;

        UnregisterHotKey(handle, HOTKEY_PREV);
        UnregisterHotKey(handle, HOTKEY_NEXT);
        UnregisterHotKey(handle, HOTKEY_HIDE);
    }

    // ================= 显示 / 隐藏 =================

    /// <summary>
    /// 弹对话框之前调用：临时允许窗口激活，否则对话框拿不到前台，
    /// 用户点“打开文件”后连文件名都没法打字。
    /// </summary>
    private void BeginDialog()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle != IntPtr.Zero)
        {
            SetWindowLong(handle, GWL_EXSTYLE, GetWindowLong(handle, GWL_EXSTYLE) & ~WS_EX_NOACTIVATE);
            SetForegroundWindow(handle);
        }
        Activate();
    }

    /// <summary>对话框关掉后恢复“点自己不抢焦点”</summary>
    private void EndDialog()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle != IntPtr.Zero)
            SetWindowLong(handle, GWL_EXSTYLE, GetWindowLong(handle, GWL_EXSTYLE) | WS_EX_NOACTIVATE);
    }

    private void ToggleVisibility()
    {
        if (IsVisible) HideWindow();
        else BringToFront();
    }

    private void HideWindow()
    {
        PersistPosition();
        _settings.Save();
        Hide();
    }

    /// <summary>把窗口显示到最前面。用户重复启动 exe 时会调用到这里</summary>
    public void BringToFront()
    {
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;

        Topmost = true;   // 隐藏再显示后层级可能丢，这里重新压回去
        Activate();
    }

    // ================= 事件 =================

    private void Grid_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed) return;

        // 先看是不是点在右侧那三个图标所在的条带上。
        // 这里按坐标分区，不依赖子元素的命中测试：TextBlock 只有文字笔画能命中，
        // 点空一点就会漏到 Grid 上，用户的感觉就是“必须点准笔画”。
        var pt = e.GetPosition(MainGrid);

        if (TryGetChromeAction(pt, out var action))
        {
            e.Handled = true;
            action?.Invoke();
            return;
        }

        // 其它区域拖动窗口。用系统的 DragMove：它跟手，也不会留下卡住的鼠标捕获
        // （自己做捕获拖动时，一旦捕获没释放，后面的点击就全被主 Grid 吃掉了）
        try
        {
            DragMove();
        }
        catch (InvalidOperationException)
        {
            // 极快的点击可能在这一刻已经松开左键了，忽略
        }

        PersistPosition();
        _settings.Save();
    }

    /// <summary>
    /// 判断点是不是落在“目录 / 查找 / 隐藏”三个图标条带里，并给出对应动作。
    /// 用布局后的真实位置分区（而不是各自元素的命中测试），整块区域都能点。
    /// </summary>
    private bool TryGetChromeAction(Point p, out Action? action)
    {
        action = null;
        if (ChapterButton.ActualWidth <= 0) return false;

        double left = ChapterButton.TranslatePoint(new Point(0, 0), MainGrid).X;
        if (p.X < left) return false;   // 进度文字和正文区域留给拖动

        double chapterEnd = left + ChapterButton.ActualWidth;
        double searchEnd = chapterEnd + SearchButton.ActualWidth;

        if (p.X < chapterEnd) action = ShowChapterDialog;
        else if (p.X < searchEnd) action = ShowSearchDialog;
        else action = HideWindow;
        return true;
    }

    /// <summary>滚轮翻页：一格一行太碎，一格一页正好</summary>
    private void Grid_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (string.IsNullOrEmpty(_bookContent)) return;
        e.Handled = true;

        // 触控板/高精度滚轮给的增量不一定是 120 的整数倍，攒够一格才算一次
        _wheelDelta += e.Delta;
        while (_wheelDelta >= 120)
        {
            _wheelDelta -= 120;
            TurnPage(false);
        }
        while (_wheelDelta <= -120)
        {
            _wheelDelta += 120;
            TurnPage(true);
        }
    }

    // ================= 拖拽打开 =================

    private static readonly string[] TextExtensions =
        { ".txt", ".log", ".md", ".text", ".csv", ".ini", ".json" };

    private static string? GetDroppedFile(DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return null;
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files || files.Length == 0) return null;

        // 只认第一个文件，且必须是文本类扩展名——把 exe 拖进来会读出一万个乱码
        var path = files[0];
        var ext = Path.GetExtension(path).ToLowerInvariant();
        return TextExtensions.Contains(ext) ? path : null;
    }

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = GetDroppedFile(e) != null ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;

        // 拖拽过程中这个事件会疯狂触发，只在第一次打日志，出问题时也能看出到底有没有收到拖拽
        if (!_dragLogged)
        {
            _dragLogged = true;
            App.Log($"[拖拽] DragOver 收到拖拽，可接受={e.Effects == DragDropEffects.Copy}");
        }
    }

    private void Window_DragLeave(object sender, DragEventArgs e)
    {
        // 拖着拖着取消了（按 Esc / 移出窗口）时也要复位，否则下一次拖拽就不打日志了
        _dragLogged = false;
        e.Handled = true;
    }

    private void Window_Drop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        _dragLogged = false;

        var path = GetDroppedFile(e);
        if (path == null)
        {
            App.Log("[拖拽] 放下的是非文本文件，已忽略");
            return;
        }
        OpenDroppedFile(path);
    }

    /// <summary>拖进来的文件统一从这里打开（OLE 和 WM_DROPFILES 两条通道共用）</summary>
    private void OpenDroppedFile(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (!TextExtensions.Contains(ext))
        {
            App.Log($"[拖拽] 非文本文件已忽略: {path}");
            return;
        }

        App.Log($"[拖拽] 打开 {path}");
        Show();
        LoadBook(path);
    }

    // ================= 右键菜单（动态部分） =================

    private void MainMenu_Opened(object sender, RoutedEventArgs e)
    {
        // 快捷键用户可以改，菜单上的提示文字要跟着走
        PrevItem.InputGestureText = _settings.HotkeyPrev;
        NextItem.InputGestureText = _settings.HotkeyNext;
        HideItem.InputGestureText = _settings.HotkeyHide;

        BuildRecentMenu();
        BuildEncodingMenu();
    }

    private void BuildRecentMenu()
    {
        RecentMenu.Items.Clear();

        var recent = _settings.GetRecentBooks(5)
                             .Where(b => File.Exists(b.Path))
                             .ToList();

        if (recent.Count == 0)
        {
            RecentMenu.Items.Add(new MenuItem { Header = "（还没有打开过书）", IsEnabled = false });
            RecentMenu.IsEnabled = false;
            return;
        }

        RecentMenu.IsEnabled = true;
        foreach (var book in recent)
        {
            var item = new MenuItem
            {
                Header = Path.GetFileNameWithoutExtension(book.Path),
                ToolTip = book.Path,
                Tag = book.Path,
                IsCheckable = true,
                // 同一个书名可能在不同目录各有一份，把目录名放在右边区分
                InputGestureText = Path.GetFileName(Path.GetDirectoryName(book.Path) ?? ""),
                IsChecked = string.Equals(book.Path, _settings.BookPath, StringComparison.OrdinalIgnoreCase)
            };
            item.Click += RecentBook_Click;
            RecentMenu.Items.Add(item);
        }
    }

    private void RecentBook_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string path }) return;

        if (!File.Exists(path))
        {
            MessageBox.Show(this, $"这个文件找不到了：\n{path}", "打开失败",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            _settings.RemoveBook(path);
            _settings.Save();
            return;
        }
        LoadBook(path);
    }

    private void BuildEncodingMenu()
    {
        EncodingMenu.Items.Clear();

        var current = string.IsNullOrEmpty(_settings.BookPath)
            ? null
            : _settings.GetBookEncoding(_settings.BookPath);

        foreach (var (label, value) in new[]
                 {
                     (EncodingAuto, (string?)null),
                     ("UTF-8", "UTF-8"),
                     ("UTF-16（Unicode）", "UTF-16"),
                     ("GBK / GB18030（简体中文）", "GBK")
                 })
        {
            var item = new MenuItem
            {
                Header = label,
                Tag = value ?? "auto",
                IsCheckable = true,
                IsChecked = string.Equals(current, value, StringComparison.Ordinal)
            };
            item.Click += Encoding_Click;
            EncodingMenu.Items.Add(item);
        }

        // 没打开书的时候换编码没意义
        EncodingMenu.IsEnabled = !string.IsNullOrEmpty(_settings.BookPath) && File.Exists(_settings.BookPath);
    }

    private void Encoding_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string tag }) return;
        if (string.IsNullOrEmpty(_settings.BookPath)) return;

        var value = tag == "auto" ? null : tag;
        if (string.Equals(_settings.GetBookEncoding(_settings.BookPath), value, StringComparison.Ordinal)) return;

        _settings.SetBookEncoding(_settings.BookPath, value);
        // 先存一次把当前进度写进书架，否则重新读取时进度会被上一次保存的值覆盖
        _settings.Save();
        LoadBook(_settings.BookPath);
    }

    private void PrevPage_Click(object sender, RoutedEventArgs e) => TurnPage(false);

    private void NextPage_Click(object sender, RoutedEventArgs e) => TurnPage(true);

    private void CloseBtn_Click(object sender, RoutedEventArgs e)
    {
        // 不设 Handled 的话事件会继续冒泡到 Grid，顺带触发一次 DragMove
        e.Handled = true;
        HideWindow();
    }

    private void ChapterBtn_Click(object sender, RoutedEventArgs e) => ShowChapterDialog();

    private void ShowChapterDialog()
    {
        if (string.IsNullOrEmpty(_bookContent)) { MessageBox.Show(this, "请先打开文件"); return; }

        BeginDialog();
        try
        {
            // 章节在打开书时已经解析好了，这里不再重复扫一遍全书
            if (_chapters.Count == 0) { MessageBox.Show(this, "未检测到章节"); return; }

            var win = new ChapterWindow(_chapters, _settings.CharOffset) { Owner = this };
            if (win.ShowDialog() == true) JumpTo(win.SelectedOffset);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"目录打开失败: {ex.Message}");
        }
        finally
        {
            EndDialog();
        }
    }

    private void SearchBtn_Click(object sender, RoutedEventArgs e) => ShowSearchDialog();

    private void ShowSearchDialog()
    {
        if (string.IsNullOrEmpty(_bookContent)) { MessageBox.Show(this, "请先打开文件"); return; }

        BeginDialog();
        try
        {
            var win = new SearchWindow(_bookContent) { Owner = this };
            if (win.ShowDialog() == true) JumpTo(win.SelectedOffset);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"搜索打开失败: {ex.Message}");
        }
        finally
        {
            EndDialog();
        }
    }

    private void OpenFile_Click(object sender, RoutedEventArgs e)
    {
        BeginDialog();
        try
        {
            var dlg = new OpenFileDialog { Filter = "文本文件|*.txt|所有文件|*.*" };
            if (dlg.ShowDialog(this) == true)
                LoadBook(dlg.FileName);
        }
        finally
        {
            EndDialog();
        }
    }

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        // 对话框改的是副本，点“取消”时才能真正回到原样
        var draft = _settings.Clone();

        UnregisterAllHotkeys();
        BeginDialog();
        try
        {
            var win = new SettingsWindow(draft) { Owner = this };
            if (win.ShowDialog() == true)
            {
                _settings = win.Result;
                _settings.Save();
                _pageHistory.Clear();
            }
        }
        finally
        {
            // 不管确定还是取消，都要结束预览并回到真实设置
            _previewSettings = null;
            ApplySettings(_settings);
            RegisterAllHotkeys();
            EndDialog();
        }
        ShowPage();
    }

    private void Exit_Click(object sender, RoutedEventArgs e) => TrayExit();

    private void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
    {
        PersistPosition();
        _settings.Save();
        UnregisterAllHotkeys();

        // 不释放托盘图标会在通知区留一个“幽灵图标”，直到鼠标划过
        _tray?.Dispose();
        _tray = null;

        if (_winEventHook != IntPtr.Zero)
        {
            UnhookWinEvent(_winEventHook);
            _winEventHook = IntPtr.Zero;
        }
    }

    private void Window_SourceInitialized(object sender, EventArgs e)
    {
        try
        {
            SetupAlwaysOnTop();
        }
        catch (Exception ex)
        {
            App.Log($"[Window_SourceInitialized] 异常: {ex}");
            throw;
        }
    }
}
