namespace TSKHook.Workbench;

// Reward previews expose the same equipment and knights under a different
// field. Only the known type/ID pairs are interchangeable. Keep the reward
// record itself, including its original line layout and runtime identity.
internal sealed class RewardNames
{
    private readonly record struct Key(string Type,string Id,string Source);
    private readonly Dictionary<Key,string?> byIdentity = new();

    internal RewardNames(IEnumerable<TranslationEntry> entries)
    {
        foreach (var row in entries)
        {
            var ids = row.Identity;
            var (type,id) = (row.Category,row.Field) switch
            {
                ("equip","equip_name") => ("3",ids.GetValueOrDefault("equip_id")),
                ("shop","product_name") when ids.GetValueOrDefault("shop_id") == "2007" =>
                    ("2",ids.GetValueOrDefault("product_id")),
                ("reward","name") => (ids.GetValueOrDefault("reward_type"),ids.GetValueOrDefault("reward_id")),
                _ => (null,null)
            };
            if (!Supported(type,id)) continue;
            var key = new Key(type!,id!,row.Source);
            var valid = TranslationGroups.IsReady(row) && ValidationRules.Check(row).Count == 0;
            if (!valid || byIdentity.TryGetValue(key,out var old) && old != row.Translation)
                byIdentity[key] = null;
            else byIdentity[key] = row.Translation;
        }
    }

    private static bool Supported(string? type,string? id) =>
        type is "2" or "3" && id is {Length:7} && id.All(char.IsAsciiDigit);

    internal static bool Applies(TranslationEntry row) =>
        row.Category == "reward" && row.Field == "reward_name" &&
        row.Origins.Contains("GetGroupItemDetail:$.result.detail_list[].item_list[].reward_name",StringComparer.Ordinal) &&
        Supported(row.Identity.GetValueOrDefault("reward_type"),row.Identity.GetValueOrDefault("reward_id"));

    internal bool TryReuse(TranslationEntry next)
    {
        if (!Applies(next) || next.Status != "new" || next.Protected) return false;
        var type = next.Identity.GetValueOrDefault("reward_type");
        var id = next.Identity.GetValueOrDefault("reward_id");
        if (!byIdentity.TryGetValue(new(type!,id!,next.Source),out var text) || text == null)
            return false;
        next.Translation = text;
        if (ValidationRules.Check(next).Count == 0) return true;
        next.Translation = "";
        return false;
    }
}
