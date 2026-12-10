using System.Text.RegularExpressions;

namespace QuietReader;

public class Chapter
{
    public string Title { get; set; } = "";
    public long Offset { get; set; }
}

public class SearchResult
{
    public long Offset { get; set; }
    public string Context { get; set; } = "";
}

public static class ChapterParser
{
    // 前导空白只吃空格/制表符/全角空格：用 \s* 会把上一行的换行一起吃掉，
    // 导致章节偏移比真实标题位置靠前、跳转时多露出上一段。
    private static readonly Regex ChapterRegex = new(
        @"^[ \t\u3000]*(?:第[一-龥a-zA-Z0-9]{1,7}[章节回卷集部篇][^\n]{0,35}|chapter[ \t]+\d+[^\n]{0,35}|(?:序章|楔子|引子|尾声|番外|后记|前言|附录)[^\n]{0,35})",
        RegexOptions.IgnoreCase | RegexOptions.Multiline);

    public static List<Chapter> ParseChapters(string text)
    {
        var chapters = new List<Chapter>();
        if (string.IsNullOrEmpty(text)) return chapters;

        foreach (Match m in ChapterRegex.Matches(text))
        {
            var title = m.Value.Trim();
            if (title.Length == 0) continue;

            // 偏移指向标题正文，而不是前面的空格
            int leading = m.Value.Length - m.Value.TrimStart(' ', '\t', '\u3000').Length;
            chapters.Add(new Chapter
            {
                Title = title,
                Offset = m.Index + leading
            });
        }
        return chapters;
    }

    public static List<SearchResult> Search(string text, string keyword, bool caseSensitive, long maxResults = 1000)
    {
        var results = new List<SearchResult>();
        if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(keyword)) return results;

        var comparison = caseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        int pos = 0;
        const int contextLen = 30;

        while (pos <= text.Length - keyword.Length)
        {
            int idx = text.IndexOf(keyword, pos, comparison);
            if (idx == -1) break;

            int ctxStart = Math.Max(0, idx - contextLen);
            int ctxEnd = Math.Min(text.Length, idx + keyword.Length + contextLen);

            // 列表是单行的，换行符会撑坏布局，统一压成空格
            var context = text[ctxStart..ctxEnd].Replace('\n', ' ').Replace('\t', ' ').Trim();
            results.Add(new SearchResult
            {
                Offset = idx,
                Context = (ctxStart > 0 ? "…" : "") + context + (ctxEnd < text.Length ? "…" : "")
            });

            if (results.Count >= maxResults) break;
            pos = idx + keyword.Length;
        }
        return results;
    }
}
