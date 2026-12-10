using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Input;
using System.Windows.Media;

namespace QuietReader;

/// <summary>书架里的一本书</summary>
public class BookEntry
{
    public string Path { get; set; } = "";
    public long CharOffset { get; set; }
    public DateTime LastOpened { get; set; } = DateTime.Now;

    /// <summary>用户手动指定的编码（"UTF-8"/"GBK"/"UTF-16"），null 表示自动探测</summary>
    public string? Encoding { get; set; }
}

public class Settings
{
    /// <summary>当前正在读的书</summary>
    public string BookPath { get; set; } = "";
    /// <summary>当前这本书的进度（真正的进度存在 Books 里，这里只是为了读写方便）</summary>
    public long CharOffset { get; set; }

    /// <summary>书架：每本书各自的进度</summary>
    public List<BookEntry> Books { get; set; } = new();

    public int WordsPerPage { get; set; } = 40;
    public int LinesPerPage { get; set; } = 3;
    public string TextColor { get; set; } = "#000000";
    public string BgColor { get; set; } = "#FFFFFF";
    public double BgOpacity { get; set; } = 0.3;
    public int FontSize { get; set; } = 16;
    public string HotkeyPrev { get; set; } = "Alt+Left";
    public string HotkeyNext { get; set; } = "Alt+Right";
    public string HotkeyHide { get; set; } = "Ctrl+Shift+H";
    public double WindowLeft { get; set; } = 300;
    public double WindowTop { get; set; } = 0;

    /// <summary>前台是全屏应用（投屏、放映、游戏）时自动把阅读条藏起来</summary>
    public bool AutoHideOnFullscreen { get; set; } = true;

    public const int MaxBooks = 10;

    private static readonly string ConfigPath = ResolveConfigPath();

    private static string ResolveConfigPath()
    {
        var newPath = Path.Combine(App.DataDir, "settings.json");
        try
        {
            if (File.Exists(newPath)) return newPath;

            // 从旧位置（程序目录）迁移一次，别把用户的阅读进度丢了
            var legacyPath = Path.Combine(AppContext.BaseDirectory, "settings.json");
            if (File.Exists(legacyPath))
            {
                Directory.CreateDirectory(App.DataDir);
                File.Copy(legacyPath, newPath, overwrite: true);
            }
        }
        catch (Exception ex)
        {
            App.Log($"配置迁移失败，退回程序目录: {ex.Message}");
        }
        return newPath;
    }

    public static Settings Load()
    {
        Settings settings;
        try
        {
            if (File.Exists(ConfigPath))
            {
                var json = File.ReadAllText(ConfigPath);
                settings = JsonSerializer.Deserialize<Settings>(json) ?? new Settings();
            }
            else
            {
                settings = new Settings();
            }
        }
        catch (Exception ex)
        {
            App.Log($"配置读取失败，使用默认设置: {ex.Message}");
            settings = new Settings();
        }

        settings.MigrateLibrary();
        return settings;
    }

    /// <summary>老版本只有一个 BookPath + CharOffset，这里把它变成一个书架条目</summary>
    private void MigrateLibrary()
    {
        Books ??= new List<BookEntry>();
        Books.RemoveAll(b => string.IsNullOrWhiteSpace(b.Path));

        if (string.IsNullOrEmpty(BookPath)) return;

        var entry = FindBook(BookPath);
        if (entry == null)
        {
            Books.Add(new BookEntry { Path = BookPath, CharOffset = CharOffset, LastOpened = DateTime.Now });
        }
        else
        {
            CharOffset = entry.CharOffset; // 以书架里的进度为准
        }
    }

    /// <summary>写配置。先写临时文件再替换，避免中途崩溃留下半个 JSON</summary>
    public void Save()
    {
        try
        {
            SyncCurrentBook();

            var dir = Path.GetDirectoryName(ConfigPath)!;
            Directory.CreateDirectory(dir);

            var json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
            var tmp = ConfigPath + ".tmp";
            File.WriteAllText(tmp, json);
            File.Move(tmp, ConfigPath, overwrite: true);
        }
        catch (Exception ex)
        {
            App.Log($"配置保存失败: {ex.Message}");
        }
    }

    /// <summary>把当前进度写回书架条目（Save 会自动调用）</summary>
    public void SyncCurrentBook()
    {
        if (string.IsNullOrWhiteSpace(BookPath)) return;

        var entry = FindBook(BookPath);
        if (entry == null)
        {
            entry = new BookEntry { Path = BookPath };
            Books.Add(entry);
        }

        entry.CharOffset = CharOffset;
        entry.LastOpened = DateTime.Now;

        if (Books.Count > MaxBooks)
        {
            foreach (var expired in Books.OrderByDescending(b => b.LastOpened).Skip(MaxBooks).ToList())
                Books.Remove(expired);
        }
    }

    public BookEntry? FindBook(string path) =>
        Books.FirstOrDefault(b => string.Equals(b.Path, path, StringComparison.OrdinalIgnoreCase));

    public long GetBookOffset(string path) => FindBook(path)?.CharOffset ?? 0;

    public string? GetBookEncoding(string path) => FindBook(path)?.Encoding;

    public void SetBookEncoding(string path, string? encoding)
    {
        var entry = FindBook(path);
        if (entry == null)
        {
            entry = new BookEntry { Path = path };
            Books.Add(entry);
        }
        entry.Encoding = encoding;
    }

    public void RemoveBook(string path) =>
        Books.RemoveAll(b => string.Equals(b.Path, path, StringComparison.OrdinalIgnoreCase));

    public List<BookEntry> GetRecentBooks(int count) =>
        Books.Where(b => !string.IsNullOrWhiteSpace(b.Path))
             .OrderByDescending(b => b.LastOpened)
             .Take(count)
             .ToList();

    /// <summary>浅拷贝。设置对话框改的是副本，点“取消”才能真正还原</summary>
    public Settings Clone()
    {
        var copy = (Settings)MemberwiseClone();
        copy.Books = Books.Select(b => new BookEntry
        {
            Path = b.Path,
            CharOffset = b.CharOffset,
            LastOpened = b.LastOpened,
            Encoding = b.Encoding
        }).ToList();
        return copy;
    }

    // 分层窗口（AllowsTransparency="True"）的通透性是按像素 alpha 判定的，而且判定发生在
    // Win32 一侧：alpha 正好等于 0 的像素，鼠标消息压根不会送进这个窗口，WPF 的命中测试
    // 根本没机会执行。背景调成“全透明”时，整条阅读条就只有文字笔画能点能拖——用户的感觉
    // 就是“必须精确点中像素”。所以这里垫一个极低但非零的透明度：肉眼看不出来，但每一个
    // 像素都能接收鼠标，整条都能拖、图标整块都能点。
    private const double MinHitAlpha = 2.0 / 255.0;

    [JsonIgnore] public SolidColorBrush TextColorBrush => ParseColor(TextColor);
    [JsonIgnore] public SolidColorBrush BgColorBrush => ParseColor(BgColor, Math.Max(BgOpacity, MinHitAlpha));

    // 解析热键字符串如 "Alt+Z" → (MOD_ALT, 0x5A)
    public static (uint modifiers, uint vk) ParseHotkey(string hotkey)
    {
        uint mod = 0;
        uint vk = 0;
        var parts = hotkey.Split('+', StringSplitOptions.TrimEntries);
        foreach (var part in parts)
        {
            switch (part.ToLower())
            {
                case "alt": mod |= 0x0001; break;
                case "ctrl": mod |= 0x0002; break;
                case "shift": mod |= 0x0004; break;
                case "win": mod |= 0x0008; break;
                default:
                    try
                    {
                        var converter = new KeyConverter();
                        if (converter.ConvertFromString(part) is Key key)
                            vk = (uint)KeyInterop.VirtualKeyFromKey(key);
                    }
                    catch { }
                    if (vk == 0 && part.Length == 1)
                        vk = char.ToUpper(part[0]);
                    break;
            }
        }
        return (mod, vk);
    }

    public static SolidColorBrush ParseColor(string hex, double opacity = 1.0)
    {
        Color c;
        try
        {
            c = (Color)ColorConverter.ConvertFromString(hex);
        }
        catch
        {
            // 颜色写错时退回白底，但保留用户设的透明度
            c = Colors.White;
        }

        var brush = new SolidColorBrush(c) { Opacity = Math.Clamp(opacity, 0, 1) };
        brush.Freeze();
        return brush;
    }
}
