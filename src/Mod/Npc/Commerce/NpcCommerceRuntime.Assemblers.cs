using System;
using System.Collections.Generic;
using System.Linq;
using PCExpansion.Logic.Npc;

namespace PCExpansion;

internal sealed partial class NpcCommerceRuntime
{
    internal void RestoreAssemblers(PlayerStore store)
    {
        RequireOwner(store);
        var failures = new List<Exception>();
        try
        {
            AssemblerClients.EnsurePhoneContact(store.PhoneClientDict);
            var client = store.currentClientInstance?.GetClientBlueprint();
            if (store.isClientArrived && AssemblerClients.IsPhoneAssembler(client)) StockAssembler(store, client!);
        }
        catch (Exception ex) { failures.Add(ex); }
        try
        {
            RequireOwner(store);
            if (store.isClientArrived) RecordLowerAssemblerArrival(store);
            if (store.storeClientManager != null)
                MergeAssemblerVisits(store, store.storeClientManager, StoreStation.GetDayCounter());
        }
        catch (Exception ex) { failures.Add(ex); }
        try
        {
            var client = store.currentClientInstance?.GetClientBlueprint();
            if (store.isClientArrived && AssemblerClients.IsLowerAssembler(client)) StockAssembler(store, client!);
        }
        catch (Exception ex) { failures.Add(ex); }
        if (failures.Count != 0) throw new AggregateException("装机佬读档恢复未完成。", failures);
    }

    internal void StockAssembler(PlayerStore store, StoreClient client)
    {
        RequireOwner(store);
        if (store.currentClientInstance?.GetClientBlueprint()?.ReferenceKey() != client.ReferenceKey()) return;
        if (AssemblerClients.IsPhoneAssembler(client)) StockPhoneAssembler(store, client);
        else if (AssemblerClients.IsLowerAssembler(client)) StockLowerAssembler(store, client);
    }

    private List<string> CreateLowerStockPlan()
    {
        var stems = ComponentCatalog.All.Where(type => !type.IsCase && type.Tag != ComponentCatalog.CpuTag)
            .Select(type => type.Stem).ToList();
        var plan = AssemblerCommerceRules.LowerStock(random, stems);
        for (var slot = 2; slot < plan.Count; slot++)
        {
            var part = ComponentCatalog.Find(plan[slot])!;
            plan[slot] = ComponentCatalog.PickModel(part.Owner, part.Tier, random.Next).Identifier(true);
        }
        return plan;
    }

    private void StockLowerAssembler(PlayerStore store, StoreClient client)
    {
        RequireOwner(store);
        // 当前访客读档后也重新配置，避免存档实例保留模板清单或旧交易对白。
        AssemblerTrading.ConfigurePurchaseRules(client);
        AssemblerTrading.ConfigureTradeDialogue(client);
        // The factory initializes a new visit; a loaded visitor keeps its remaining budget.
        var failures = new List<Exception>();
        foreach (var id in HandbookIds.NewEditions)
        {
            try { EnsureManualOffer(store, client!, id); } catch (Exception error) { failures.Add(error); }
        }
        try { EnsureContactOffer(store, client!); } catch (Exception error) { failures.Add(error); }
        try
        {
            Stock(store, client!, AssemblerClients.LowerStockTag, "LOWER", CreateLowerStockPlan, 5, 6,
                id => ComponentCatalog.Find(id) is { } spec && spec.Tier <= 3 && (spec.Owner.IsCase || spec.Broken),
                existingFilter: item => !HandbookIds.IsNew(Core.Clean(item.identifier)) && Core.Clean(item.identifier) != NpcItemDefinitions.ContactCardId,
                validate: plan =>
                {
                    if (!ComponentCatalog.Find(plan[0])!.Owner.IsCase || !ComponentCatalog.Find(plan[0])!.Broken ||
                        !ComponentCatalog.Find(plan[1])!.Owner.IsCase || ComponentCatalog.Find(plan[1])!.Broken)
                        throw new InvalidOperationException("下层供货机箱货单无效。");
                    var kinds = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var id in plan.Skip(2))
                    {
                        var spec = ComponentCatalog.Find(id)!;
                        if (spec.Owner.IsCase || !spec.Broken || !kinds.Add(spec.Owner.Stem))
                            throw new InvalidOperationException("下层供货坏配件种类货单无效。");
                    }
                });
        }
        catch (Exception error) { failures.Add(error); }
        if (failures.Count != 0) throw new AggregateException("下层装机佬供货未完成。", failures);
    }

    private void EnsureManualOffer(PlayerStore store, StoreClient client, string id)
    {
        var group = "LOWER_MANUAL_" + id.Substring("pcrepair.".Length).ToUpperInvariant();
        var attemptedTag = "PCREPAIR_" + group + "_ATTEMPTED";
        if (client.IsTag(attemptedTag)) return;
        if (store.IsPlayerOwnThisItem(id) ||
            driver.Storage.State.HasStoredItem(store, id))
        {
            client.AddTag(attemptedTag);
            return;
        }
        var existing = Probe(item => Core.Clean(item.identifier) == id);
        if (existing == NpcStockState.Unknown) throw new InvalidOperationException("NPC现有库存未知，停止供货。");
        client.AddTag(attemptedTag);
        if (existing == NpcStockState.Present) return;
        TryOptionalOffer(store, client, group, id);
    }

    private const string ContactAttemptedTag = "PCREPAIR_ASSEMBLER_CONTACT_ATTEMPTED";
    private void EnsureContactOffer(PlayerStore store, StoreClient client)
    {
        if (client.IsTag(ContactAttemptedTag) || HasAssemblerContact(store)) return;
        var existing = Probe(item => Core.Clean(item.identifier) == NpcItemDefinitions.ContactCardId);
        if (existing == NpcStockState.Unknown) throw new InvalidOperationException("NPC现有库存未知，停止供货。");
        // A failed/partial native offer must not create another card on reentry.
        // Keep this per-visit decision independent of component stock creation.
        client.AddTag(ContactAttemptedTag);
        if (existing == NpcStockState.Present) return;
        TryOptionalOffer(store, client, "LOWER_CONTACT", NpcItemDefinitions.ContactCardId);
    }

    private void TryOptionalOffer(PlayerStore store, StoreClient client, string group, string id)
    {
        Stock(store, client, AssemblerClients.LowerStockTag, group, () => new List<string> { id },
            1, 1, candidate => candidate == id, existingFilter: item => Core.Clean(item.identifier) == id);
    }

    private void StockPhoneAssembler(PlayerStore store, StoreClient client)
    {
        RequireOwner(store);

        // Custody visits carry no ordinary sale stock. Their task items are
        // granted only by the explicit, all-or-nothing dialogue command.
        if (LuoxiStoryRuntime.IsStory(client)) { driver.LuoxiStory.OnArrival(store, client!); return; }
        if (driver.LuoxiMining.PrepareVisitor(store, client)) return;

        AssemblerTrading.ConfigurePurchaseRules(client!);
        AssemblerTrading.ConfigureTradeDialogue(client!);
        driver.LuoxiStory.ApplyDiscount(client!);
        if (ServerOrdersRuntime.IsDelivery(client))
        {
            AssemblerClients.ApplyDeliveryBudget(client);
            driver.ServerOrders.Stock(store, client!);
            return;
        }
        // Ordinary loaded visits retain the budget restored by the native save.
        Stock(store, client!, AssemblerClients.PhoneStockTag, "PHONE",
            () => AssemblerCommerceRules.PhoneStock(random, ComponentCatalog.TierCount), 3, 3, id => ComponentCatalog.Find(id) is { } spec && spec.Owner.IsCase && (!spec.Broken || spec.Tier <= 3),
            item =>
            {
                if (item.FindItemFeatureByCategory("retailMarkUp") == null)
                    item.AddItemFeature(ItemFeatureList.RetailMarkUp());
            }, existingFilter: item => ComponentCatalog.Find(Core.Clean(item.identifier)) is { } spec && spec.Owner.IsCase, validate: plan =>
            {
                if (!ComponentCatalog.Find(plan[0])!.Broken || !ComponentCatalog.Find(plan[1])!.Broken || ComponentCatalog.Find(plan[2])!.Broken)
                    throw new InvalidOperationException("电话来客须供应两个低阶坏机箱和一个完好机箱。");
            });
        Stock(store, client, AssemblerClients.PhoneStockTag, "PHONE_SIGN",
            () => new List<string> { NpcItemDefinitions.ComputerSignId }, 1, 1,
            id => id == NpcItemDefinitions.ComputerSignId,
            existingFilter: item => Core.Clean(item.identifier) == NpcItemDefinitions.ComputerSignId,
            skipOffer: () => NpcItemDefinitions.ComputerSignOwnership.HasOwnedItem() ||
                driver.Storage.State.HasStoredItem(store, NpcItemDefinitions.ComputerSignId));
        Stock(store, client, AssemblerClients.PhoneStockTag, "PHONE_LAPTOP",
            () => new List<string> { PortableLaptop.Id }, 1, 1, id => id == PortableLaptop.Id,
            existingFilter: item => item.identifier == PortableLaptop.Id,
            skipOffer: () => PortableLaptop.Ownership.HasOwnedItem() ||
                driver.Storage.State.HasStoredItem(store, PortableLaptop.Id));
    }

}
