using System;
using System.Collections.Generic;

namespace PCExpansion;

// Owns the fresh native instance from allocation until Setup has completed.
internal static class ItemFactory
{
    internal static GameItem Create(ItemDefinition definition, PartValues? values)
    {
        // DirectoryMaster.Item substitutes a dummy for an absent factory. Test existence before calling it.
        if (!DirectoryMaster.Has<GameItem>(definition.NativeTemplate))
            throw new InvalidOperationException("缺少物品原生骨架：" + definition.NativeTemplate);
        var item = DirectoryMaster.Item(definition.NativeTemplate, definition.NativeNew)
            ?? throw new InvalidOperationException("物品原生工厂未返回实例：" + definition.NativeTemplate);
        try { definition.InitializeData(item, values); return item; }
        catch (Exception failure) { Reject(item, failure); throw; }
    }
    internal static void Reject(GameItem item, Exception failure)
    {
        // This is the newly allocated instance, never a registered template or shared sprite.
        try { WorkroomItemCodec.Destroy(new WorkroomItemCodec.Candidate { Root = item, Nodes = new List<GameItem> { item } }); }
        catch (Exception cleanup) { throw new AggregateException("物品装配失败且候选清理未完成，保留原清理凭据。", failure, cleanup); }
    }
}