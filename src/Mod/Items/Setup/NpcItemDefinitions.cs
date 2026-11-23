using System.Collections.Generic;

namespace PCExpansion;

internal static class NpcItemDefinitions
{
    internal const string ContactCardId = "pcrepair.contact_card_0504";
    internal const string ContactCardSpriteKey = "pcrepair.contact_card_0504_sprite";
    internal const string ComputerSignId = "pcrepair.sign_computer";
    internal const string ComputerSignSpriteKey = "pcrepair.sign_computer_sprite";
    internal const string ComputerSignShowcaseType = "PCREPAIR_COMPUTER_MATERIAL";
    internal static bool IsContactCard(GameItem? item) =>
        item != null && Core.Clean(item.identifier) == ContactCardId;

    private static readonly ItemAttachment[] documents = { new NpcPresentationAttachment() };
    private static readonly ItemAttachment[] guide = { new GuideAttachment(), new NpcPresentationAttachment() };
    internal static readonly OwnedShopItemAttachment ComputerSignOwnership = new(ComputerSignId);
    private static readonly ItemAttachment[] sign = { new ShowcaseAttachment(), new NpcPresentationAttachment(), ComputerSignOwnership };
    private static readonly ItemAttachment[] box = { new SeizureContainerAttachment(), new NpcPresentationAttachment() };
    internal static IEnumerable<ItemDefinition> All()
    {
        yield return new ItemDefinition(NpcItemDefinitions.ContactCardId, "handnote", (item, _) => InitializeDocument(item, NpcItemDefinitions.ContactCardId, 50, 2, 1), documents);
        yield return new ItemDefinition(MysteriousContactCard.Id, "handnote", (item, _) => InitializeDocument(item, MysteriousContactCard.Id, 50, 1, 2), documents);
        yield return new ItemDefinition(NpcItemDefinitions.ComputerSignId, "sign_food", (item, _) => InitializeSign(item), sign);
        foreach (var id in HandbookIds.NewEditions)
            yield return new ItemDefinition(id, "water_guide", (item, _) => InitializeGuide(item, id), guide, nativeNew: false);
        yield return new ItemDefinition(SeizureBoxes.LargeId, "common_electronic", (item, _) => InitializeBox(item, true), box);
        yield return new ItemDefinition(SeizureBoxes.SmallId, "common_electronic", (item, _) => InitializeBox(item, false), box);
    }
    private static void InitializeDocument(GameItem item, string id, long value, int width, int height)
    {
        item.identifier = id; item.unitCount = 1; item.SetValue(value);
        item.SetShape(new GridShapeBuilder(width, height).SetDataFill(1).Build());
        item.RemoveAllGameItemType(); item.SetGameItemType("DOCUMENT");
        RefreshPresentation(item);
    }
    private static void InitializeGuide(GameItem item, string id)
    {
        InitializeDocument(item, id, 25, 2, 3);
        item.EnableTag("IMPORTANT_TAG", false); item.EnableTag("GUIDE_PAPER_TAG", false);
    }
    private static void InitializeSign(GameItem item)
    {
        item.identifier = NpcItemDefinitions.ComputerSignId; item.unitCount = 1; item.SetValue(100);
        item.SetShape(new GridShapeBuilder(2, 2).SetDataFill(1).Build());
        RefreshPresentation(item);
    }
    private static void InitializeBox(GameItem item, bool large)
    {
        item.identifier = large ? SeizureBoxes.LargeId : SeizureBoxes.SmallId;
        item.unitCount = 1;
        item.SetValue(item.IsTag(SeizureBoxes.SealedTag) || !item.IsTag(SeizureBoxes.FilledTag)
            ? large ? SeizureBoxes.LargePrice : SeizureBoxes.SmallPrice : 0);
        item.SetShape(new GridShapeBuilder(large ? 10 : 5, 3).SetDataFill(1).Build());
        item.RemoveAllGameItemType(); item.SetGameItemType("STORAGE");
        RefreshPresentation(item);
    }
    internal static void RefreshPresentation(GameItem item)
    {
        var id = Core.Clean(item.identifier);
        string name, description, flavor, sprite;
        switch (id)
        {
            case NpcItemDefinitions.ContactCardId:
                name = LanguageText.Get("text.b6755be8ccdb"); description = LanguageText.Get("text.e8ccfb408f51");
                flavor = string.Empty; sprite = NpcItemDefinitions.ContactCardSpriteKey; break;
            case MysteriousContactCard.Id:
                name = LanguageText.Get("jiangbai.contact.card_name"); description = LanguageText.Get("jiangbai.contact.card_usage");
                flavor = LanguageText.Get("jiangbai.contact.card_description"); sprite = MysteriousContactCard.SpriteKey; break;
            case NpcItemDefinitions.ComputerSignId:
                name = LanguageText.Get("text.224f4a634028"); description = LanguageText.Get("text.01fc8dc622e5");
                flavor = LanguageText.Get("text.2fe62616a758"); sprite = NpcItemDefinitions.ComputerSignSpriteKey; break;
            case HandbookIds.Assembly:
                name = LanguageText.Get("handbook.a.name"); description = LanguageText.Get("handbook.a.description");
                flavor = string.Empty; sprite = id; break;
            case HandbookIds.Server:
                name = LanguageText.Get("handbook.b.name"); description = LanguageText.Get("handbook.b.description");
                flavor = string.Empty; sprite = id; break;
            case HandbookIds.Machine:
                name = LanguageText.Get("handbook.c.name"); description = LanguageText.Get("handbook.c.description");
                flavor = string.Empty; sprite = id; break;
            case SeizureBoxes.LargeId:
            case SeizureBoxes.SmallId:
                var large = id == SeizureBoxes.LargeId;
                name = LanguageText.Get(large ? "security.box.large.name" : "security.box.small.name");
                description = LanguageText.Get(large ? "security.box.large.description" : "security.box.small.description");
                flavor = LanguageText.Get(large ? "security.box.large.flavor" : "security.box.small.flavor");
                sprite = large ? SeizureBoxes.LargeSpriteKey : SeizureBoxes.SmallSpriteKey; break;
            default: throw new System.InvalidOperationException("NPC物品显示定义不存在：" + id);
        }
        item.identifierName = name; item.SetName(name);
        item.shortDescription = description; item.longDescription = description; item.flavorText = flavor;
        item.spritePath = sprite; item.spriteAtlasPath = string.Empty;
        item.SetSpriteQuick(item.spriteAtlasPath, item.spritePath);
    }
}
