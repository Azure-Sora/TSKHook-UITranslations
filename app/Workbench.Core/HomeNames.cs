namespace TSKHook.Workbench;

// HomeData omits the unit ID. Only these two roster fields may reuse a
// character or card name, and only if all the known variants agree.
internal sealed class HomeNames
{
    private readonly Dictionary<(string Field,string Source),string?> names = new();
    internal HomeNames(IEnumerable<TranslationEntry> entries, IReadOnlySet<string>? changedKeys = null)
    {
        foreach (var row in entries)
        {
            if (row.Category!="unit" || row.Field is not ("character_name" or "unit_name") ||
                row.Identity.GetValueOrDefault("unit_id") is not {Length:7} id || !id.All(char.IsAsciiDigit)) continue;
            var key = (row.Field,row.Source);
            if (changedKeys?.Contains(row.Key)==true || !TranslationGroups.IsReady(row) ||
                ValidationRules.Check(row).Count!=0 || names.TryGetValue(key,out var previous) && previous!=row.Translation)
                names[key] = null;
            else names[key] = row.Translation;
        }
    }

    internal static bool Applies(TranslationEntry row) =>
        row.Category=="misc" && row.Field is "unit_name" or "character_name" &&
        row.Origins.Length==1 && row.Origins[0]=="HomeData:$.result.home_unit_list[]."+row.Field;

    internal bool TryReuse(TranslationEntry row)
    {
        if (!Applies(row) || row.Status!="new" || row.Protected || row.Translation.Length!=0 ||
            !names.TryGetValue((row.Field,row.Source),out var name) || name==null) return false;
        row.Translation = name;
        if (ValidationRules.Check(row).Count==0) return true;
        row.Translation = "";
        return false;
    }
}
