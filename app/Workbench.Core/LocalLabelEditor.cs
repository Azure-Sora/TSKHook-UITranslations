using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace TSKHook.Workbench;

/// <summary>Edit a single game's optional display layer independently of the translation workspace.</summary>
public sealed class LocalLabelEditor
{
    public string FilePath { get; }
    public UiLocalLabels Labels { get; private set; }
    private byte[]? baseline;

    public LocalLabelEditor(string game)
    {
        if (string.IsNullOrWhiteSpace(game)) throw new InvalidDataException("请先选择游戏目录。");
        var plugins = Path.Combine(Path.GetFullPath(game), "BepInEx", "plugins");
        if (!Directory.Exists(plugins)) throw new DirectoryNotFoundException("游戏目录中没有 BepInEx/plugins。");
        FilePath = Path.Combine(plugins, "TSKHook", UiLocalLabels.FileName);
        baseline = Read();
        Labels = baseline == null ? UiLocalLabels.Empty : UiLocalLabels.Parse(baseline);
    }

    private byte[]? Read()
    {
        try { return UiLocalLabels.ReadBytes(FilePath); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    public int Save(IEnumerable<(string Source, string Target)> rows)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (source, target) in rows)
        {
            if (string.IsNullOrWhiteSpace(source) && string.IsNullOrWhiteSpace(target)) continue;
            if (!map.TryAdd(source.Trim(), target.Trim()))
                throw new InvalidDataException($"第 {map.Count+1} 条与已有原文重复。");
        }
        var text = JsonSerializer.Serialize(map, new JsonSerializerOptions
        {
            WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        }) + Environment.NewLine;
        var data = Encoding.UTF8.GetBytes(text);
        var parsed = UiLocalLabels.Parse(data);
        var now = Read();
        if ((now == null) != (baseline == null) || !now.AsSpan().SequenceEqual(baseline))
            throw new IOException("修词文件已被其他程序修改。请重新打开，避免覆盖外部修改。");
        if (!data.AsSpan().SequenceEqual(now))
            AtomicData.Write(FilePath, text);
        baseline = data;
        Labels = parsed;
        return map.Count;
    }
}
