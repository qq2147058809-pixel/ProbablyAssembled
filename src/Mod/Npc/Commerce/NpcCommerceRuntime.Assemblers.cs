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
        try
        {
            AssemblerClients.EnsurePhoneContact(store.PhoneClientDict);
            var client = store.currentClientInstance?.GetClientBlueprint();
            if (store.isClientArrived && AssemblerClients.IsPhoneAssembler(client)) StockAssembler(store, client!);
        }
        catch (Exception ex) { Core.Log?.Error("读档后恢复 0504 电话联系人失败：" + ex); }
        try
        {
            RequireOwner(store);
            if (store.isClientArrived) RecordLowerAssemblerArrival(store);
            if (store.storeClientManager != null)
                MergeAssemblerVisits(store, store.storeClientManager, StoreStation.GetDayCounter());
        }
        catch (Exception ex) { Core.Log?.Warning("恢复装机佬当天来访失败：" + ex.Message); }
        try
        {
            var client = store.currentClientInstance?.GetClientBlueprint();
            if (store.isClientArrived && AssemblerClients.IsLowerAssembler(client)) StockAssembler(store, client!);
        }
        catch (Exception ex) { Core.Log?.Warning("恢复电脑手册报价失败：" + ex.Message); }
    }

    internal void StockAssembler(PlayerStore store, StoreClient client)
    {
        RequireOwner(store);
        if (store.currentClientInstance?.GetClientBlueprint()?.ReferenceKey() != client.ReferenceKey()) return;
        if (AssemblerClients.IsPhoneAssembler(client)) StockPhoneAssembler(store, client);
        else if (AssemblerClients.IsLowerAssembler(client)) StockLowerAssembler(store, client);
    }

    private List<string> CreateLowerStockPlan() => AssemblerCommerceRules.LowerStock(random,
        ComponentCatalog.All.Where(type => !type.IsCase && type.Tag != ComponentCatalog.CpuTag).Select(type => type.Stem).ToList());

    private void StockLowerAssembler(PlayerStore store, StoreClient client)
    {
        try
        {
            RequireOwner(store);
            // 当前访客读档后也重新配置，避免存档实例保留模板清单或旧交易对白。
            AssemblerTrading.ConfigurePurchaseRules(client);
            AssemblerTrading.ConfigureTradeDialogue(client);
            // The factory initializes a new visit; a loaded visitor keeps its remaining budget.
            EnsureManualOffer(store, client!);
            EnsureContactOffer(store, client!);
            Stock(store, client!, AssemblerClients.LowerStockTag, "LOWER", CreateLowerStockPlan, 5, 6,
                id => ComponentCatalog.Find(id) is { } spec && spec.Tier <= 3 && (spec.Owner.IsCase || spec.Broken),
                existingFilter: item => Core.Clean(item.identifier) != ComputerManual.Id && Core.Clean(item.identifier) != NpcItemDefinitions.ContactCardId,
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
        catch (Exception ex)
        {
            if (IsCounterFull(ex))
                Core.Log?.Warning("[下层装机佬] 前台柜台已满，本次不摆货，下次到访再试。");
            else
                Core.Log?.Error("[下层装机佬] 下层装机佬上柜失败：" + ex);
        }
    }

    private static bool IsCounterFull(Exception ex)
    {
        for (var e = ex; e != null; e = e.InnerException)
            if (e is NpcStockFullException) return true;
        return false;
    }

    private const string ManualAttemptedTag = "PCREPAIR_ASSEMBLER_MANUAL_ATTEMPTED";
    private void EnsureManualOffer(PlayerStore store, StoreClient client)
    {
        if (client.IsTag(ManualAttemptedTag)) return;
        try
        {
            if (store.IsPlayerOwnThisItem(ComputerManual.Id) ||
                driver.Storage.State.HasStoredItem(store, ComputerManual.Id))
            {
                client.AddTag(ManualAttemptedTag);
                return;
            }
        }
        catch (Exception ex)
        {
            // Unreadable custody is not evidence of absence; mechanical stock
            // must still be offered independently of this optional handbook.
            Core.Log?.Warning("手册持有状态暂不可确认，跳过本次补售检查：" + ex.Message);
            return;
        }
        var existing = Probe(item => Core.Clean(item.identifier) == ComputerManual.Id);
        if (existing == NpcStockState.Unknown) return;
        client.AddTag(ManualAttemptedTag);
        if (existing == NpcStockState.Present) return;
        TryOptionalOffer(store, client, "LOWER_MANUAL", ComputerManual.Id);
    }

    private const string ContactAttemptedTag = "PCREPAIR_ASSEMBLER_CONTACT_ATTEMPTED";
    private void EnsureContactOffer(PlayerStore store, StoreClient client)
    {
        if (client.IsTag(ContactAttemptedTag) || HasAssemblerContact(store)) return;
        var existing = Probe(item => Core.Clean(item.identifier) == NpcItemDefinitions.ContactCardId);
        if (existing == NpcStockState.Unknown) return;
        // A failed/partial native offer must not create another card on reentry.
        // Keep this per-visit decision independent of component stock creation.
        client.AddTag(ContactAttemptedTag);
        if (existing == NpcStockState.Present) return;
        TryOptionalOffer(store, client, "LOWER_CONTACT", NpcItemDefinitions.ContactCardId);
    }

    private void TryOptionalOffer(PlayerStore store, StoreClient client, string group, string id)
    {
        try
        {
            Stock(store, client, AssemblerClients.LowerStockTag, group, () => new List<string> { id },
                1, 1, candidate => candidate == id, existingFilter: item => Core.Clean(item.identifier) == id);
        }
        catch (Exception ex)
        {
            // Optional quotes do not cancel mechanical stock; unresolved native
            // candidates still block further creation through the shared custodian.
            Core.Log?.Warning("本次独立报价未完成，保留候选且不重复补售：" + id + "；" + ex.Message);
        }
    }


    private void StockPhoneAssembler(PlayerStore store, StoreClient client)
    {
        try
        {
            RequireOwner(store);

            // Custody visits carry no ordinary sale stock. Their task items are
            // granted only by the explicit, all-or-nothing dialogue command.
            if (LuoxiStoryRuntime.IsStory(client)) { driver.LuoxiStory.OnArrival(store, client!); return; }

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
                }, validate: plan =>
                {
                    if (!ComponentCatalog.Find(plan[0])!.Broken || !ComponentCatalog.Find(plan[1])!.Broken || ComponentCatalog.Find(plan[2])!.Broken)
                        throw new InvalidOperationException("电话来客须供应两个低阶坏机箱和一个完好机箱。");
                });
        }
        catch (Exception ex)
        {
            Core.Log?.Error("[深空装机] 电话装机佬库存上柜失败：" + ex);
        }
    }

}
