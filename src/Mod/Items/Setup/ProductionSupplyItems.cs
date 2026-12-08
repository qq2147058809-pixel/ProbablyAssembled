using System;
using System.Collections.Generic;

namespace PCExpansion;

internal static class ProductionSupplyItems
{
    private static readonly ItemAttachment[] attachments = {
        new PassiveMaterialAttachment(), new SavedSpriteAttachment(), new DieStackAttachment()
    };

    private sealed class DieStackAttachment : ItemAttachment
    {
        internal override void Attach(GameItem item, bool rehydrating)
        {
            // Otherwise the native inventory defaults to one unit per slot
            // and splits the staged stack before its identity can be confirmed.
            item.maxSlotAmountItemFunc = static (stack, _, _) => stack.unitCount;
        }
    }

    internal static IEnumerable<ItemDefinition> Definitions()
    {
        yield return new ItemDefinition(ProductionMaterialCrate.Id, "common_electronic",
            (item, _) => ProductionMaterialCrate.Initialize(item), new ItemAttachment[] {
                new PassiveMaterialAttachment(), new SavedSpriteAttachment(), new ProductionMaterialCrate.ContentsAttachment() });
        foreach (var supply in ProductionCatalog.Supplies)
            if (supply.Channel == ProductionSupplyChannel.Dies)
                yield return new ItemDefinition(supply.ItemId, "common_electronic",
                    (item, _) => Initialize(item, supply), attachments);
    }

    internal static string Name(string id)
    {
        switch (id)
        {
            case ProductionCatalog.GpuDie: return LanguageText.Get("production.supply.gpu_die");
            case ProductionCatalog.SsdControllerDie: return LanguageText.Get("production.supply.ssd_die");
            case ProductionCatalog.MemoryDie: return LanguageText.Get("production.supply.memory_die");
        }
        if (ProductionCatalog.CpuForDie(id) is { } cpu)
            return LanguageText.Get("production.supply.cpu", cpu.Name);
        throw new ArgumentOutOfRangeException(nameof(id), id, "Unknown semiconductor supply");
    }

    internal static string Purpose(string id) => id switch
    {
        ProductionCatalog.GpuDie => LanguageText.Get("production.supply.gpu_desc"),
        ProductionCatalog.SsdControllerDie => LanguageText.Get("production.supply.ssd_desc"),
        ProductionCatalog.MemoryDie => LanguageText.Get("production.supply.memory_desc"),
        _ => LanguageText.Get("production.supply.cpu_desc")
    };

    private static void Initialize(GameItem item, ProductionSupply supply)
    {
        var id = supply.ItemId;
        item.identifier = id;
        item.identifierName = Name(id);
        item.SetName(item.identifierName);
        item.shortDescription = item.longDescription = SpecialHardwareText.SupplyDescription(id);
        item.flavorText = "";
        item.unitCount = 1;
        item.SetValue(supply.UnitPrice);
        item.RemoveAllGameItemType();
        item.SetGameItemType("MATERIAL");
        item.SetGameItemType(ComponentNative.SuppliesType);
        var size = supply.Cpu != null ? 2 : 1;
        item.SetShape(new GridShapeBuilder(size, size).SetDataFill(1).Build());
        item.SetSpriteQuick("", id);
    }
}
