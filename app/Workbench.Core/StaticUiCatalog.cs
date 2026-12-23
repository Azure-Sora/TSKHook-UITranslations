using TSKHook;

namespace TSKHook.Workbench;

/// <summary>Small hand-maintained UI literals. Kept separate from network capture and workbench queues.</summary>
public static class StaticUiCatalog
{
    public const string RelativePath = "translations/ui/static-ui.jsonl";
    public const string HandbookPath = "translations/ui/handbook.jsonl";

    // Preserve the original review rows, including their component paths. A scanned
    // sample can be a layout placeholder, a proper noun, or already valid Chinese.
    public static IEnumerable<string> MissingCandidates(UiTranslationIndex index, IEnumerable<string> lines)
    {
        foreach (var line in lines)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            var row = JsonData.Read<StaticUiEntry>(line);
            if (row.SchemaVersion != 1 || row.Status != "needs_review" || string.IsNullOrWhiteSpace(row.Source)
                || row.SourceHash != UiJsonTranslator.Sha256(row.Source))
                throw new InvalidDataException("界面扫描候选格式或原文哈希无效。");
            if (!TranslationProtection.IsProtectedSource(row.Source.Trim()) &&
                !index.TryGetRenderedText(row.Source, out _)) yield return line;
        }
    }

    // An exact translation wins at runtime. If it differs from a template,
    // a newly added floor or countdown may silently change terminology.
    public static IEnumerable<ValidationIssue> CheckCoverage(IReadOnlyList<StaticUiEntry> rows,
        IEnumerable<TranslationEntry> eligible, UiTranslationIndex runtime)
    {
        var patterns = rows.Where(x => x.Template)
            .Select(x => new UiTextFormatPattern(x.Source,x.Translation)).ToArray();
        foreach (var entry in rows)
        {
            var source = entry.Source;
            var expected = entry.Translation;
            if (entry.Handbook)
            {
                if (!runtime.TryGetHandbookText(source,out var help) || help != expected)
                    yield return new(entry.Key,"handbook","帮助文档匹配失败",true);
                continue;
            }
            if (entry.Template)
                for (int i=0; i<4; i++)
                {
                    var token = "{" + i + "}";
                    source = source.Replace(token,(37+i).ToString());
                    expected = expected.Replace(token,(37+i).ToString());
                }
            if (!UiRenderedTextTranslator.TryTranslate(source,runtime,out var actual) || actual != expected)
                yield return new(entry.Key, "render", $"静态 UI 实际显示与预期不符（{entry.Source}）", false);
        }
        if (patterns.Length == 0) yield break;
        foreach (var row in eligible.DistinctBy(x => (x.SourceHash,x.Translation)))
        {
            if (!row.Source.Any(char.IsDigit)) continue;
            foreach (var pattern in patterns)
                if (pattern.TryTranslate(row.Source,out var calculated) && calculated != row.Translation)
                {
                    yield return new(row.Key, "template", $"模板译文与已有条目不一致（{row.Source}）", false);
                    break;
                }
        }
    }

    public static IReadOnlyList<StaticUiEntry> Read(string root) =>
        ReadSet(Path.Combine(root,RelativePath),false).Concat(ReadSet(Path.Combine(root,HandbookPath),true)).ToArray();

    private static IReadOnlyList<StaticUiEntry> ReadSet(string path,bool handbook)
    {
        if (!File.Exists(path)) return [];
        var rows = new List<StaticUiEntry>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var lineNumber = 0;
        foreach (var line in File.ReadLines(path))
        {
            lineNumber++;
            if (string.IsNullOrWhiteSpace(line)) continue;
            var row = JsonData.Read<StaticUiEntry>(line);
            row.Handbook = handbook;
            if (row.SchemaVersion != 1 || string.IsNullOrWhiteSpace(row.Source) ||
                row.SourceHash != UiJsonTranslator.Sha256(row.Source) ||
                row.Status is not ("translated" or "needs_review" or "excluded") || !seen.Add(row.SourceHash))
                throw new InvalidDataException($"{Path.GetFileName(path)} 记录或原文哈希无效/重复，第 {lineNumber} 行。");
            if (row.Status != "translated") continue;
            if (string.IsNullOrWhiteSpace(row.Translation)) throw new InvalidDataException($"静态 UI 译文为空，第 {lineNumber} 行。");
            if (handbook && (row.Template || !UiHandbook.ValidTitle(row.Source) || !UiHandbook.ValidTitle(row.Translation)
                || rows.Count >= UiHandbook.MaxEntries))
                throw new InvalidDataException($"帮助目录仅支持纯文本标题。请检查第 {lineNumber} 行。");
            if (row.Template) _ = new UiTextFormatPattern(row.Source, row.Translation);
            rows.Add(row);
        }
        if (rows.Count(x => x.Template) > UiTranslationIndex.MaximumTemplateCount)
            throw new InvalidDataException($"静态 UI 模板不能超过 {UiTranslationIndex.MaximumTemplateCount} 条。");
        return rows;
    }
}

public sealed class StaticUiEntry
{
    public int SchemaVersion { get; set; }
    public string Source { get; set; } = "";
    public string SourceHash { get; set; } = "";
    public string Translation { get; set; } = "";
    public string Status { get; set; } = "";
    public bool Template { get; set; }
    public string[] Origins { get; set; } = [];
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Handbook { get; internal set; }
    public string Key => Handbook ? UiTranslationIndex.HandbookPrefix + SourceHash :
        "static-ui:" + (Template ? "template:" : "text:") + SourceHash;
    public TranslationEntry ForValidation() => new()
    {
        Key = Key, Category = "staticui", Field = "text", Source = Source, SourceHash = SourceHash,
        Translation = Translation, Status = Status, Origins = Origins
    };
    public RuntimeRow Runtime() => new()
    {
        Key = Key, SourceHash = SourceHash, Translation = Translation, RenderedOnly = true,
        SourceTemplate = Template ? Source : null
    };
}
