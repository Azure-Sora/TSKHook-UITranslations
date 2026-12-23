using TSKHook;

namespace TSKHook.Workbench;

/// <summary>Locally authored Chinese readings of the game's embedded help
/// articles. The article title alone is not unique across sections.</summary>
public static class HandbookCatalog
{
    public const string RelativePath = "translations/ui/handbook-articles.json";
    private sealed record Catalog(int SchemaVersion,Topic[] Articles);
    internal sealed record Topic(string Section,string Title,string SourceHash,string[] Paragraphs);

    public static RuntimeRow[] Read(string root,IReadOnlyList<StaticUiEntry> labels) =>
        Articles(root,labels).Select(topic => new RuntimeRow {
            Key = UiTranslationIndex.HandbookPrefix + topic.SourceHash,
            SourceHash = topic.SourceHash, Translation = string.Join('\n', topic.Paragraphs),
            RenderedOnly = true
        }).ToArray();

    internal static Topic[] Articles(string root,IReadOnlyList<StaticUiEntry> labels)
    {
        var file = Path.Combine(root, RelativePath);
        if (!File.Exists(file)) return [];
        var input = JsonData.Read<Catalog>(File.ReadAllText(file));
        if (input.SchemaVersion != 1 || input.Articles == null || input.Articles.Length > UiHandbook.MaxEntries)
            throw new InvalidDataException("帮助手册的版本或文章数量无效。");
        var known = labels.Where(x=>x.Handbook).Select(x=>x.Source).ToHashSet(StringComparer.Ordinal);
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var topic in input.Articles)
        {
            if (topic==null || !known.Contains(topic.Section) || !known.Contains(topic.Title))
                throw new InvalidDataException($"请先补全帮助目录中的分类和标题，文章为 {topic?.Title}。");
            var source = UiHandbook.ArticleSource(topic.Section,topic.Title);
            var hash = UiJsonTranslator.Sha256(source);
            if (hash != topic.SourceHash || !used.Add(hash))
                throw new InvalidDataException($"帮助手册的文章标识错误或重复，文章为 {topic.Title}。");
            if (topic.Paragraphs is not { Length: > 0 } || topic.Paragraphs.Any(p =>
                    string.IsNullOrWhiteSpace(p) || p.Any(c=>char.IsControl(c) || c is '<' or '>' or '\u2028' or '\u2029')))
                throw new InvalidDataException($"帮助手册仅支持纯文本段落，文章为 {topic.Title}。");
            var translation = string.Join('\n',topic.Paragraphs);
            if (translation.Length > UiHandbook.MaxBody)
                throw new InvalidDataException($"帮助文章 {topic.Title} 超过 {UiHandbook.MaxBody} 字。");
        }
        return input.Articles;
    }
}
