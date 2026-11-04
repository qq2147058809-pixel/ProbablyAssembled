using System;
using System.Collections.Generic;
using PCExpansion.Logic.Npc;
using static PCExpansion.NpcSupplyState;
using static PCExpansion.NpcSupplier;
namespace PCExpansion;

internal sealed partial class NpcCommerceRuntime
{
    private List<string> GetOrCreateSupplierPlan(StoreClient client)
    {
        var catalog = Catalog();
        var plan = ReadPlan(client);
        var thief = NpcSupplier.IsThief(client);
        if (plan.Count > 0)
        {
            if (!client.IsTag(PlanReadyTag))
                throw new InvalidOperationException("电脑供应者货单未完整保存，禁止重新随机。");
            NpcSupplyPlan.Validate(thief, plan, catalog);
            return plan;
        }
        if (client.IsTag(PlanReadyTag)) throw new InvalidOperationException("电脑供应者货单缺失。");
        plan = NpcSupplyPlan.Create(thief, catalog, random.Next);
        for (var i = 0; i < plan.Count; i++) client.AddTag(PlanPrefix + i + "_" + plan[i]);
        client.AddTag(PlanReadyTag);
        return plan;
    }
    private static bool HasPostedOffer(string slotTag)
    {
        var items = EmporiumEntry.Instance?.GetAllNonOwnedItem();
        if (items == null) throw new InvalidOperationException("电脑供应者柜台尚未就绪。");
        foreach (var item in items)
            if (item != null && item.IsTag(StockTag) && item.IsTag(slotTag)) return true;
        return false;
    }

    internal void StockSupplier(StoreClient client)
    {
        if (stocking || !NpcSupplier.IsSupplier(client)) return;
        var store = PlayerStore.IsInstanceExist() ? PlayerStore.Instance : null;
        if (store == null) return;
        RequireOwner(store);
        stocking = true;
        try { AddSupplierStockCore(store, client); }
        finally { stocking = false; BusinessRuntime.Wake(); }
    }

    private void AddSupplierStockCore(PlayerStore store, StoreClient client)
    {
        var owner = store.ReferenceKey(); var run = store.runID; var saveSlot = store.saveSlotId;
        void RequireSession()
        {
            if (!OwnerCurrent || !PlayerStore.IsInstanceExist() || PlayerStore.Instance == null || PlayerStore.Instance.ReferenceKey() != owner ||
                PlayerStore.Instance.runID != run || PlayerStore.Instance.saveSlotId != saveSlot ||
                store.currentClientInstance?.GetClientBlueprint()?.ReferenceKey() != client.ReferenceKey())
                throw new InvalidOperationException("电脑材料卖家上柜期间存档已变化。");
        }
        RequireSession();
        Cleanup();
        if (candidates.Count != 0) throw new InvalidOperationException("电脑供应者库存候选仍待核对，暂不重复创建。");
        if (client.IsTag(StockedTag)) return;
        // Introduced old/unknown stock is not a new visit. Only a complete
        // existing READY plan and its batch may resume the POSTED protocol.
        if (client.isIntroduced && !client.IsTag(PlanReadyTag))
            throw new InvalidOperationException("已介绍电脑供应者货单状态未知，禁止重新补货。");
        var batchId = BatchId(client, !client.isIntroduced);
        var plan = GetOrCreateSupplierPlan(client);
        var pending = new List<Candidate>();
        Exception? failure = null;
        try
        {
            // Register each returned item before any further native setter can
            // throw. A later factory failure still cleans all earlier items.
            for (var i = 0; i < plan.Count; i++)
            {
                RequireSession();
                var slotTag = PostedPrefix + batchId + "_" + i;
                if (client.IsTag(slotTag)) continue;
                if (HasPostedOffer(slotTag)) { client.AddTag(slotTag); continue; }
                var item = DirectoryMaster.Item(plan[i], true);
                if (item == null) throw new InvalidOperationException("库存物品未注册：" + plan[i]);
                var candidate = new Candidate { Custodian = this, Owner = owner, Run = run,
                    SaveSlot = saveSlot, Visitor = client, ItemReference = item.ReferenceKey(), Item = item, Posted = slotTag };
                candidates.Add(candidate); pending.Add(candidate);
                RequireSession();
                if (item.As<GameItemElement>() is { } element)
                {
                    candidate.Element = element;
                    if (element.IsDestroyed()) { candidate.Destroyed = true; throw new InvalidOperationException("库存工厂返回已销毁物品。"); }
                    candidate.Visual = element.rectTransform;
                }
                if (!ReferenceEquals(candidate.Visual, null) && !NativeGameAccess.IsAlive(candidate.Visual))
                    throw new InvalidOperationException("库存物品实体已失活，未交给柜台。");
                item.SetUnitCount(1);
                item.EnableTag(StockTag, false);
                item.EnableTag(slotTag, false);
            }
            foreach (var candidate in pending)
            {
                RequireSession();
                candidate.Submitted = true;
                store.AddDirectSellingItemToTable(candidate.Item, false, NpcSupplier.IsThief(client), false, 0);
                RequireSession();
                if (candidate.Destroyed || !HasPostedOffer(candidate.Posted) || !Placed(store, candidate.ItemReference))
                    throw new InvalidOperationException("柜台未能放下电脑材料卖家库存，槽位=" + candidate.Posted);
                client.AddTag(candidate.Posted);
            }
        }
        catch (Exception ex) { failure = ex; }
        try { Cleanup(); }
        catch (Exception ex) { failure = failure == null ? ex : new AggregateException(failure, ex); }
        if (failure != null) throw new InvalidOperationException("电脑材料卖家上柜未完成；已交付标记和未清理候选保留。", failure);
        RequireSession();
        for (var i = 0; i < plan.Count; i++)
            if (!client.IsTag(PostedPrefix + batchId + "_" + i))
                throw new InvalidOperationException("电脑供应者货单尚有未交付商品。");
        client.AddTag(StockedTag);
        Core.Debug(NpcSupplier.IsThief(client) ? "电脑配件小偷库存已上柜：" + plan.Count + " 件 T4/T5 配件，按原版标为赃物。" :
            "电脑材料卖家库存已上柜：" + (plan.Count - 5) + " 件 T1～T3 完好随机配件、额外 1 颗完好 CPU 和 4 件维修材料（含螺丝、电子零件）。");
    }

    private void RestoreSuppliers(PlayerStore store)
    {
        NpcSupplier.EnsureRegistered();
        var stack = store.storeClientManager?.clientStack;
        if (stack != null)
            foreach (var client in stack)
                if (NpcSupplier.IsSupplier(client) && !client.isIntroduced) NpcSupplier.ConfigureDialogue(client);
        var current = store.currentClientInstance?.GetClientBlueprint();
        if (!NpcSupplier.IsSupplier(current)) return;
        current!.AddBasicDialog();
        if (!current.isIntroduced) NpcSupplier.ConfigureDialogue(current);
        if (store.isClientArrived) StockSupplier(current);
    }
}
