using System.Text.RegularExpressions;

namespace TSKHook.Workbench;

// The equipment search often lists the following chapters before the map is
// available. Use their actual stage IDs and names. A chapter number alone is
// not a translation, and a renamed map must go back to review.
internal sealed class MainQuestNames
{
    private const string List = "MainStageList:$.result.contents_list[].quest_list[]";
    private const string Stage = List + ".stage_list[]";
    private const string Drop = ":$.result.drop_stage_list[].stage_list[].stage_name";
    private static readonly Regex Title = new(
        @"\A(裏・)?第([1-9][0-9]{0,3})任務 ([^\d<>{}\s]{1,60})([Ａ-Ｊ])\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    private sealed class Place
    {
        internal string? Name;
        internal bool Conflict;
        internal readonly HashSet<string> Stages = new(StringComparer.Ordinal);
    }
    private readonly Dictionary<(string Id,string Title),Place> places = new();
    private readonly Dictionary<string,string?> stageNames = new(StringComparer.Ordinal);

    private static bool Valid(TranslationEntry row) => TranslationGroups.IsReady(row) &&
        ValidationRules.Check(row).Count == 0;
    private static string Quest(Match match) => (10000 + int.Parse(match.Groups[2].Value)).ToString();
    private static char Letter(Match match) => (char)('A' + match.Groups[4].Value[0] - 'Ａ');
    private static bool StageId(string? id, Match match) => id == Quest(match) +
        (match.Groups[1].Success ? "2" : "1") + (Letter(match) - 'A' + 1).ToString("D2");
    private static string Prefix(Match match) =>
        (match.Groups[1].Success ? "困难·" : "") + "第" + match.Groups[2].Value + "号任务 ";

    internal MainQuestNames(IEnumerable<TranslationEntry> rows, IReadOnlySet<string>? changedKeys = null)
    {
        foreach (var row in rows)
        {
            if (row.Category != "misc" || row.Field != "stage_name" || row.Status == "new" ||
                !row.Origins.Any(x => x is Stage + ".stage_name" or "EquipDropStageSearch" + Drop or "EquipDetail" + Drop))
                continue;
            var match = Title.Match(row.Source);
            if (!match.Success) continue;
            var key = (Quest(match),match.Groups[3].Value);
            if (!places.TryGetValue(key,out var place)) places.Add(key,place = new());
            var id = row.Identity.GetValueOrDefault("stage_id");
            var prefix = Prefix(match);
            var suffix = " " + Letter(match);
            if (changedKeys?.Contains(row.Key) == true || !Valid(row) ||
                row.Identity.GetValueOrDefault("quest_id") != key.Item1 ||
                !StageId(id,match) || !row.Translation.StartsWith(prefix,StringComparison.Ordinal) ||
                !row.Translation.EndsWith(suffix,StringComparison.Ordinal) ||
                row.Translation.Length <= prefix.Length + suffix.Length)
            {
                place.Conflict = true;
                stageNames[row.Source] = null;
                continue;
            }
            var name = row.Translation[prefix.Length..^suffix.Length];
            if (name != name.Trim() || place.Name != null && place.Name != name) place.Conflict = true;
            place.Name = name;
            place.Stages.Add(id!);
            if (!stageNames.TryAdd(row.Source,row.Translation) && stageNames[row.Source] != row.Translation)
                stageNames[row.Source] = null;
        }
    }

    internal static bool Applies(TranslationEntry row) =>
        row.Category == "misc" && !row.Protected &&
        (row.Field is "quest_name" or "unlock_condition" || row.Field == "stage_name" && Title.IsMatch(row.Source)) &&
        row.Origins.Length == 1 && row.Origins[0] == (row.Field=="quest_name" ? List : Stage) + "." + row.Field;

    private string? PlaceName(string quest,string source) =>
        places.TryGetValue((quest,source),out var place) && !place.Conflict && place.Stages.Count >= 2
            ? place.Name : null;

    private string? Condition(string quest,string source)
    {
        // Require complete stage labels. Never replace fragments in a sentence.
        bool unlock = source.StartsWith(" 裏・第",StringComparison.Ordinal) && source.EndsWith("を解放",StringComparison.Ordinal);
        if (!unlock && !source.EndsWith(" をクリア",StringComparison.Ordinal)) return null;
        var rows = (unlock ? source[1..^3] : source[..^5]).Split('\n');
        if (rows.Length > (unlock ? 1 : 2)) return null;
        for (int i=0; i<rows.Length; i++)
        {
            var match = Title.Match(rows[i]);
            if (!match.Success || int.Parse(Quest(match)) != int.Parse(quest)-i ||
                PlaceName(Quest(match),match.Groups[3].Value) == null ||
                !stageNames.TryGetValue(rows[i],out var name) || name == null) return null;
            rows[i] = (unlock ? " 解锁" : "通关") + name;
        }
        return string.Join("\n",rows);
    }

    internal bool TryReuse(TranslationEntry row)
    {
        if (row.Status != "new" || !Applies(row) || row.Translation.Length != 0 ||
            row.Identity.GetValueOrDefault("quest_id") is not {Length:5} quest || !quest.All(char.IsAsciiDigit))
            return false;
        var stage = row.Identity.GetValueOrDefault("stage_id");
        string? text = null;
        if (row.Field=="quest_name" && stage==null) text = PlaceName(quest,row.Source);
        if (row.Field=="stage_name")
        {
            var match = Title.Match(row.Source);
            if (match.Success && quest == Quest(match) && StageId(stage,match) &&
                PlaceName(quest,match.Groups[3].Value) is { } name)
                text = Prefix(match) + name + " " + Letter(match);
        }
        if (row.Field=="unlock_condition" && stage is { Length:8 } && stage.All(char.IsAsciiDigit) &&
            (stage == "10000299" || stage.StartsWith(quest,StringComparison.Ordinal) && stage[5] is '1' or '2' &&
                int.Parse(stage[6..]) is >= 1 and <= 10))
            text = Condition(quest,row.Source);
        if (text == null) return false;
        row.Translation = text;
        if (ValidationRules.Check(row).Count==0) return true;
        row.Translation = "";
        return false;
    }
}
