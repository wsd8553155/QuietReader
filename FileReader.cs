using System.IO;
using System.Text;

namespace QuietReader;

public static class FileReader
{
    /// <summary>
    /// 读取文本文件。encodingName 为 null 时自动探测编码，否则按用户指定的编码解码
    /// （探测不可能百分之百准，猜错时要给用户一个手动纠正的机会）。
    /// 返回的文本已去掉 BOM，换行符保持原始状态（由调用方决定是否统一换行符）。
    /// </summary>
    public static string ReadAllText(string path, string? encodingName = null)
    {
        var bytes = File.ReadAllBytes(path);
        var encoding = string.IsNullOrWhiteSpace(encodingName)
            ? DetectEncoding(bytes)
            : ResolveEncoding(encodingName);
        var text = encoding.GetString(bytes);
        return text.Length > 0 && text[0] == '\uFEFF' ? text[1..] : text;
    }

    /// <summary>用户手动指定的编码名 → Encoding</summary>
    private static Encoding ResolveEncoding(string name)
    {
        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return name switch
            {
                "UTF-8" => new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
                "UTF-16" => Encoding.Unicode,
                // GB18030 是 GBK 的超集，用它读 GBK 文件不会出错，还能多认几个生僻字
                "GBK" => Encoding.GetEncoding("GB18030"),
                _ => Encoding.GetEncoding(name)
            };
        }
        catch (Exception ex)
        {
            App.Log($"[FileReader] 编码 {name} 不可用，退回 UTF-8: {ex.Message}");
            return new UTF8Encoding(false);
        }
    }

    /// <summary>
    /// 把 CRLF / CR 统一成 LF。不统一的话每个段落末尾的 \r 会被当成正文，
    /// 每个段落多渲染一个空行（每页实际只显示一半行数）。
    /// </summary>
    public static string NormalizeNewlines(string text) =>
        text.Contains('\r') ? text.Replace("\r\n", "\n").Replace('\r', '\n') : text;

    private static Encoding DetectEncoding(byte[] bytes)
    {
        // 1) BOM
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return Encoding.UTF8;
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            return Encoding.Unicode;
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            return Encoding.BigEndianUnicode;

        // 2) UTF-8：能原样往返（且没有 NUL 字符）才当 UTF-8
        var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false);
        if (IsValidUtf8(bytes, utf8))
            return utf8;

        // 3) 无 BOM 的 UTF-16：按“解码结果是否像正常文本”判断
        if (TryDetectUtf16WithoutBom(bytes, out var utf16))
            return utf16!;

        // 4) 回退 GB18030（GBK 的超集，能覆盖更多生僻字）
        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding("GB18030");
        }
        catch
        {
            // .NET 8 里 Encoding.Default 已经是 UTF-8，不是系统 ANSI 代码页，只能当最后兜底
            return Encoding.UTF8;
        }
    }

    private static bool IsValidUtf8(byte[] bytes, Encoding utf8)
    {
        try
        {
            var decoded = utf8.GetString(bytes);
            if (decoded.Contains('\0')) return false; // 真正的文本文件不会有大把 NUL
            var reencoded = utf8.GetBytes(decoded);
            return reencoded.Length == bytes.Length && reencoded.AsSpan().SequenceEqual(bytes);
        }
        catch
        {
            return false;
        }
    }

    private static bool TryDetectUtf16WithoutBom(byte[] bytes, out Encoding? encoding)
    {
        encoding = null;
        if (bytes.Length < 32 || (bytes.Length & 1) != 0) return false;

        int length = Math.Min(bytes.Length, 8192) & ~1;
        foreach (var candidate in new[] { Encoding.Unicode, Encoding.BigEndianUnicode })
        {
            if (IsPlausibleText(candidate.GetString(bytes, 0, length)))
            {
                encoding = candidate;
                return true;
            }
        }
        return false;
    }

    /// <summary>解码结果里 98% 以上是正常字符（ASCII / 汉字 / 中文标点）才算“像文本”</summary>
    private static bool IsPlausibleText(string sample)
    {
        if (sample.Length == 0) return false;

        int ok = 0;
        foreach (var c in sample)
        {
            if (c is '\r' or '\n' or '\t'
                or (>= '\u0020' and <= '\u007E')      // ASCII 可打印
                or (>= '\u2010' and <= '\u2027')      // 引号、破折号、省略号
                or (>= '\u3000' and <= '\u303F')      // 中文标点
                or (>= '\u4E00' and <= '\u9FFF')      // 常用汉字
                or (>= '\uFF00' and <= '\uFF65'))     // 全角符号
            {
                ok++;
            }
        }
        return ok >= sample.Length * 0.98;
    }
}
