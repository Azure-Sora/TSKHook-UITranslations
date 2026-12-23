using System.Net;
using System.Text;

namespace TSKHook.Workbench;

/// <summary>Export from the same checked data as the in-game reader. Keep all
/// article content in the document so printing and script-free reading work.</summary>
public static class HandbookExporter
{
    public static int Export(string root, string file)
    {
        if (!string.Equals(Path.GetExtension(file),".html",StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("手册输出路径应以 .html 结尾。");

        var labels = StaticUiCatalog.Read(root);
        var topics = HandbookCatalog.Articles(root, labels);
        if (topics.Length == 0) throw new InvalidDataException("工作目录中没有可导出的帮助文章。");
        var headings = labels.Where(x => x.Handbook).ToDictionary(x => x.Source, x => x.Translation);
        using var stream = typeof(HandbookExporter).Assembly.GetManifestResourceStream("TSKHook.Workbench.Handbook.html")
            ?? throw new InvalidOperationException("缺少手册模板。");
        using var reader = new StreamReader(stream);
        var template = reader.ReadToEnd();
        var html = new StringBuilder();
        static string H(string text) => WebUtility.HtmlEncode(text);

        // No article data in scripts, styles, URLs or event handlers. Stable
        // link IDs use the validated section + title hash, never list indices.
        int groupNumber = 0;
        foreach (var group in topics.GroupBy(t => t.Section))
        {
            string section = H(headings[group.Key]);
            html.AppendLine($"<section data-number=\"{++groupNumber:00}\"><h2>{section}</h2>");
            foreach (var topic in group)
            {
                var id = "a-" + topic.SourceHash;
                html.AppendLine($"<article id=\"{id}\"><header><div class=\"category\">{section}</div>");
                html.AppendLine($"<h1>{H(headings[topic.Title])}</h1><div lang=\"ja\">{H(topic.Section)}　/　{H(topic.Title)}</div></header>");
                html.AppendLine("<div class=\"copy\">");
                var number = 0;
                foreach (var raw in topic.Paragraphs)
                {
                    string line = H(raw);
                    if (line.StartsWith("■ ", StringComparison.Ordinal))
                        html.AppendLine($"<h3 id=\"{id}-{++number}\">{line[2..]}</h3>");
                    else if (line.StartsWith("◆ ", StringComparison.Ordinal))
                    {
                        var split = line.IndexOf('　',2);
                        if (split > 2) html.AppendLine($"<p class=\"term\"><strong>{line[2..split]}</strong>{line[split..]}</p>");
                        else html.AppendLine($"<h4>{line[2..]}</h4>");
                    }
                    else if (line.StartsWith('※')) html.AppendLine($"<p class=\"note\">{line}</p>");
                    else html.AppendLine($"<p>{line}</p>");
                }
                html.AppendLine("</div></article>");
            }
            html.AppendLine("</section>");
        }
        AtomicData.Write(file,template.Replace("<!--ARTICLES-->",html.ToString(),StringComparison.Ordinal));
        return topics.Length;
    }
}
