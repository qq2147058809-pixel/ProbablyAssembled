namespace PCExpansion;

/// <summary>The single, ordinary 1×2 document handed out by Jiangbai.</summary>
internal static class MysteriousContactCard
{
    internal const string Id = "pcrepair.contact_card_27571";
    internal const string SpriteKey = "pcrepair.contact_card_27571_sprite";
    internal static bool IsCard(GameItem? item) =>
        item != null && Core.Clean(item.identifier) == Id;

}
