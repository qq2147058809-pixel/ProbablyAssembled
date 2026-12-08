using System;
using System.Collections.Generic;

namespace PCExpansion;

internal static class ItemSetup
{
    private static Dictionary<string, ItemDefinition>? builtInDefinitions;
    internal static Dictionary<string, ItemDefinition>? PlatformDefinitions { private get; set; }
    [ThreadStatic] private static int restoring;
    internal static bool Restoring => restoring != 0 || SaveManager.IsDecoding;
    internal static IReadOnlyDictionary<string, ItemDefinition> Definitions =>
        PlatformDefinitions ?? (builtInDefinitions ??= BuildDefinitions());

    internal static Dictionary<string, ItemDefinition> BuildDefinitions()
    {
        var result = new Dictionary<string, ItemDefinition>(StringComparer.Ordinal);
        void Add(IEnumerable<ItemDefinition> group) { foreach (var definition in group) result.Add(definition.Id, definition); }
        Add(ComponentItemDefinitions.All()); Add(HardwareItemDefinitions.All()); Add(BatchServiceMachine.Definitions());
        Add(ProductionSupplyItems.Definitions()); Add(ProductionCycleMachine.Definitions());
        Add(CollectionItemDefinitions.All()); Add(GalleryItemDefinitions.All()); Add(NpcItemDefinitions.All());
        result.Add(PortableLaptop.Id, PortableLaptop.Definition());
        return result;
    }
    internal static GameItem CreateNew(string id, PartValues? values = null)
    {
        if (Restoring) throw new InvalidOperationException("物品恢复期间不能创建新的业务物品。");
        return Create(Require(id), values, true);
    }
    internal static GameItem CreateRegistered(ItemDefinition definition) => Create(definition, null, !Restoring);
    private static ItemDefinition Require(string id) => Definitions.TryGetValue(id, out var definition) ? definition :
        throw new InvalidOperationException("物品定义未登记：" + id);
    private static GameItem Create(ItemDefinition definition, PartValues? values, bool newItem)
    {
        if (values != null && !definition.IsPart) throw new InvalidOperationException("实例部件价格仅适用于叶子部件。");
        var item = ItemFactory.Create(definition, values);
        try
        {
            foreach (var attachment in definition.Attachments) attachment.Attach(item, false);
            item.onLoaded = Rehydrate;
            if (newItem) definition.InitializeNew?.Invoke(item);
            return item;
        }
        catch (Exception failure) { ItemFactory.Reject(item, failure); throw; }
    }
    internal static void Rehydrate(GameItem item)
    {
        // Resolve the restored identity. Never capture the factory's old broken/tier variant.
        var definition = Require(Core.Clean(item.identifier));
        foreach (var attachment in definition.Attachments) attachment.Attach(item, true);
    }
    internal static IDisposable EnterRehydration() { restoring++; return new RestoreScope(); }
    private sealed class RestoreScope : IDisposable
    {
        private bool disposed;
        public void Dispose() { if (!disposed) { disposed = true; restoring--; } }
    }
}
