using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace QuietReader;

public partial class App : Application
{
    private const string InstanceMutexName = @"Local\QuietReader.SingleInstance";
    private const string ShowEventName = @"Local\QuietReader.ShowWindow";
    private static Mutex? _singleInstanceMutex;

    // 第二个实例靠这个命名事件把第一个实例的窗口叫出来。
    // 用窗口消息广播（HWND_BROADCAST + WM_APP）在隐藏窗口上并不可靠，事件更稳。
    private EventWaitHandle? _showEvent;
    private Thread? _showListener;

    /// <summary>配置与日志目录。放在 %APPDATA% 下，避免安装目录只读时静默写失败</summary>
    public static string DataDir { get; } = ResolveDataDir();

    public static string LogPath => Path.Combine(DataDir, "log.txt");

    private static string ResolveDataDir()
    {
        try
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "QuietReader");
            Directory.CreateDirectory(dir);
            return dir;
        }
        catch
        {
            return AppContext.BaseDirectory;
        }
    }

    public static void Log(string msg)
    {
        try
        {
            var fi = new FileInfo(LogPath);
            if (fi.Exists && fi.Length > 1024 * 1024)
                fi.MoveTo(Path.Combine(DataDir, "log.old.txt"), overwrite: true);

            File.AppendAllText(LogPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {msg}\n");
        }
        catch
        {
            // 写日志失败不影响主流程
        }
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += App_UnhandledException;
        AppDomain.CurrentDomain.UnhandledException += Domain_UnhandledException;

        // 单实例：多开会抢同一个 settings.json，导致阅读进度、窗口位置互相覆盖
        _singleInstanceMutex = new Mutex(initiallyOwned: true, InstanceMutexName, out bool isFirst);
        if (!isFirst)
        {
            // 把可能已经藏起来的窗口叫出来，然后自己退出
            Log("[单实例] 已有实例在运行，已请求唤起窗口，本次启动退出");
            SignalExistingInstance();
            Shutdown();
            return;
        }

        Log($"=== 启动 === 数据目录: {DataDir}");
        StartShowListener();

        var window = new MainWindow();
        MainWindow = window;
        window.Show();
    }

    private void StartShowListener()
    {
        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        _showListener = new Thread(() =>
        {
            while (true)
            {
                try
                {
                    if (!_showEvent.WaitOne()) return;
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (MainWindow is MainWindow w) w.BringToFront();
                    }));
                }
                catch
                {
                    return; // 事件被释放或 App 正在退出
                }
            }
        })
        { IsBackground = true, Name = "QuietReader.ShowListener" };
        _showListener.Start();
    }

    private static void SignalExistingInstance()
    {
        try
        {
            EventWaitHandle.OpenExisting(ShowEventName).Set();
        }
        catch
        {
            // 拿不到就安静退出，至少不会变成第二个实例
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_singleInstanceMutex != null)
        {
            try { _singleInstanceMutex.ReleaseMutex(); } catch { }
            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;
        }

        _showEvent?.Dispose();
        _showEvent = null;

        base.OnExit(e);
    }

    private void App_UnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log($"[UI异常] {e.Exception}");

        // 有可见的 owner 就挂上去，否则弹窗会被置顶的阅读条压在下面
        if (MainWindow is { IsVisible: true } owner)
            MessageBox.Show(owner, $"UI异常: {e.Exception.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        else
            MessageBox.Show($"UI异常: {e.Exception.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);

        e.Handled = true;
    }

    private void Domain_UnhandledException(object sender, System.UnhandledExceptionEventArgs e)
    {
        Log($"[域异常] {e.ExceptionObject}");
    }
}
