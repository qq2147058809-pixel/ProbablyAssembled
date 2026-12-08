using System;
using System.Collections.Generic;
using UnityEngine;
using PCExpansion.Logic.Npc;

namespace PCExpansion;

internal sealed partial class NpcCommerceRuntime
{
    internal void OnDoctorStock(System.Collections.Generic.List<GameItem> __0)
    {
        if (!driver.Enabled || !ReferenceEquals(WorkroomDriver.Current, driver)) return;
        driver.CollectionBusiness.OnDoctorStock();
    }

    private sealed class Candidate
    {
        internal NpcCommerceRuntime Custodian = null!;
        internal UiReference Owner, ItemReference;
        internal string? Run;
        internal int SaveSlot;
        internal StoreClient Visitor = null!;
        internal string Posted = "";
        internal GameItem Item = null!;
        internal GameItemElement? Element;
        internal UnityEngine.Object? Visual;
        internal bool Submitted, Destroyed, Uncertain, CleanupAttempted;
        internal int DestroyDepth;
        internal bool SameOwner => Custodian.OwnerCurrent && PlayerStore.IsInstanceExist() && PlayerStore.Instance != null &&
            PlayerStore.Instance.ReferenceKey() == Owner && PlayerStore.Instance.runID == Run && PlayerStore.Instance.saveSlotId == SaveSlot;
    }
    private readonly List<Candidate> candidates = new();
    private bool stocking;
    internal bool Pending => stocking || candidates.Count != 0;

    internal NpcStockState Probe(Func<GameItem, bool> match)
    {
        try
        {
            if (!OwnerCurrent) return NpcStockState.Unknown;
            var entry = EmporiumEntry.Instance;
            if (entry?.invElement == null || StoreUIManager.Instance == null) return NpcStockState.Unknown;
            var items = entry.GetAllNonOwnedItem();
            if (items == null) return NpcStockState.Unknown;
            var found = false;
            foreach (var item in items)
            {
                if (item == null) return NpcStockState.Unknown;
                if (match(item)) found = true;
            }
            return found ? NpcStockState.Present : NpcStockState.Empty;
        }
        catch (Exception ex) { Warn(ex); return NpcStockState.Unknown; }
    }

    private static bool Placed(PlayerStore store, Candidate candidate)
    {
        var entry = EmporiumEntry.Instance;
        var inventory = candidate.Item.parentInventory;
        if (inventory != null && entry != null &&
            (ReferenceEquals(inventory, entry.frontInvinvElement) || ReferenceEquals(inventory, entry.backInvinvElement)) &&
            WorkroomStorage.Contains(inventory, candidate.Item)) return true;
        return Placed(store, candidate.ItemReference);
    }

    private static bool Placed(PlayerStore store, UiReference pointer)
    {
        foreach (var source in WorkroomStorage.Sources())
            foreach (var actual in source.childItems)
                if (actual != null && actual.ReferenceKey() == pointer && WorkroomStorage.Contains(source, actual)) return true;
        var items = store.FindAllItem(true) ?? throw new InvalidOperationException("NPC库存归属暂不可读。");
        foreach (var actual in items)
            if (actual != null && actual.ReferenceKey() == pointer && WorkroomStorage.Contains(actual.parentInventory, actual)) return true;
        return false;
    }

    private static bool CounterHasRoom(PlayerStore store, GameItem item)
    {
        var counter = EmporiumEntry.Instance?.frontInvinvElement
            ?? throw new InvalidOperationException("前台柜台暂不可读，停止供货。");
        if (counter.IsInsertLocked()) throw new InvalidOperationException("前台柜台暂时锁定，停止供货。");
        return counter.TryFindOneValidInventorySlot(item, false) != null;
    }

    private void Cleanup()
    {
        var failures = new List<Exception>();
        foreach (var candidate in candidates.ToArray())
        {
            try
            {
                if (!candidate.SameOwner) throw new InvalidOperationException("NPC候选会话已变化，禁止对另一存档销毁物品。");
                if (candidate.Destroyed) { candidates.Remove(candidate); continue; }
                candidate.Element ??= candidate.Item.As<GameItemElement>();
                if (NpcStockCandidateCleanup.IsDestroyed(candidate.Element))
                { candidate.Destroyed = true; candidates.Remove(candidate); continue; }
                if (Placed(PlayerStore.Instance, candidate))
                {
                    if (candidate.Submitted) candidate.Visitor.AddTag(candidate.Posted);
                    candidates.Remove(candidate); continue;
                }
                if (candidate.Uncertain && candidate.CleanupAttempted && candidate.Element != null)
                {
                    candidate.Uncertain = false;
                }
                if (candidate.DestroyDepth != 0 || candidate.Uncertain || candidate.Submitted && ReferenceEquals(candidate.Visual, null))
                    throw new InvalidOperationException("NPC候选销毁/交付结果不明，保留保管引用。");
                if (candidate.Item.parentInventory != null)
                    throw new InvalidOperationException("NPC候选仍有库存归属，禁止清理。");
                candidate.CleanupAttempted = true;
                NpcStockCandidateCleanup.DestroyUnplaced(candidate.Item, candidate.Element,
                    () => candidate.SameOwner, () => Placed(PlayerStore.Instance, candidate));
                candidate.Destroyed = true;
                candidates.Remove(candidate);
            }
            catch (Exception ex) { failures.Add(ex); }
        }
        if (failures.Count != 0) throw new AggregateException("NPC库存候选清理未完成。", failures);
    }

    private static string ReadSingle(StoreClient client, string prefix)
    {
        string? value = null;
        if (client.tag != null)
            foreach (var tag in client.tag)
            {
                var clean = Core.Clean(tag);
                if (!clean.StartsWith(prefix, StringComparison.Ordinal)) continue;
                if (value != null) throw new InvalidOperationException("NPC货单字段重复。");
                value = clean.Substring(prefix.Length);
            }
        return value ?? "";
    }

    private static List<string> Plan(StoreClient client, string prefix, Func<List<string>> create,
        int minimum, int maximum, Func<string, bool> accepts, Action<List<string>>? validate)
    {
        var countText = ReadSingle(client, prefix + "COUNT_");
        var slotCount = 0;
        if (client.tag != null)
            foreach (var tag in client.tag)
                if (Core.Clean(tag).StartsWith(prefix + "ITEM_", StringComparison.Ordinal)) slotCount++;
        List<string> plan;
        if (countText.Length == 0)
        {
            if (slotCount != 0 || client.IsTag(prefix + "READY"))
                throw new InvalidOperationException("NPC货单保存不完整，禁止重新随机。");
            plan = create();
            NpcSupplyPlan.ValidateOffer(plan, minimum, maximum, accepts);
            validate?.Invoke(plan);
            client.AddTag(prefix + "COUNT_" + plan.Count);
            for (var i = 0; i < plan.Count; i++) client.AddTag(prefix + "ITEM_" + i + "_" + plan[i]);
            client.AddTag(prefix + "READY");
        }
        else
        {
            if (!int.TryParse(countText, out var count) || count < minimum || count > maximum || slotCount != count || !client.IsTag(prefix + "READY"))
                throw new InvalidOperationException("NPC货单未完整发布，禁止重新随机。");
            plan = new List<string>();
            for (var i = 0; i < count; i++) plan.Add(ReadSingle(client, prefix + "ITEM_" + i + "_"));
            NpcSupplyPlan.ValidateOffer(plan, minimum, maximum, accepts);
            validate?.Invoke(plan);
        }
        return plan;
    }

    internal void Stock(PlayerStore store, StoreClient client, string stockTag, string group,
        Func<List<string>> create, int minimum, int maximum, Func<string, bool> accepts,
        Action<GameItem>? configure = null, Func<GameItem, bool>? existingFilter = null, Action<List<string>>? validate = null,
        Action<GameItem>? inspectBeforeSubmit = null, Func<bool>? skipOffer = null)
    {
        if (stocking) return;
        RequireOwner(store);
        stocking = true;
        try
        {
            Cleanup();
            if (candidates.Count != 0) throw new InvalidOperationException("NPC库存候选尚未清理，禁止重复生成。");
            var owner = store.ReferenceKey(); var run = store.runID; var slot = store.saveSlotId;
            void RequireCurrent()
            {
                if (!OwnerCurrent || !PlayerStore.IsInstanceExist() || PlayerStore.Instance == null || PlayerStore.Instance.ReferenceKey() != owner ||
                    PlayerStore.Instance.runID != run || PlayerStore.Instance.saveSlotId != slot ||
                    store.currentClientInstance?.GetClientBlueprint()?.ReferenceKey() != client.ReferenceKey())
                    throw new InvalidOperationException("NPC供货期间当前会话或访客变化。");
            }
            RequireCurrent();
            var prefix = "PCREPAIR_NPC_OFFER_" + group + "_";
            if (client.IsTag(prefix + "DONE")) return;
            if (skipOffer?.Invoke() == true)
            {
                RequireCurrent();
                client.AddTag(prefix + "DONE");
                return;
            }
            if (!client.IsTag(prefix + "READY"))
            {
                var existing = Probe(item => item.IsTag(stockTag) && (existingFilter == null || existingFilter(item)));
                if (existing == NpcStockState.Unknown) throw new InvalidOperationException("NPC现有库存未知，停止供货。");
                if (existing == NpcStockState.Present) { client.AddTag(prefix + "DONE"); return; }
            }
            var batch = ReadSingle(client, prefix + "BATCH_");
            if (batch.Length == 0) { batch = Guid.NewGuid().ToString("N"); client.AddTag(prefix + "BATCH_" + batch); }
            else if (!Guid.TryParseExact(batch, "N", out _)) throw new InvalidOperationException("NPC供货批次无效。");
            var plan = Plan(client, prefix, create, minimum, maximum, accepts, validate);
            var pending = new List<Candidate>();
            Exception? failure = null;
            var counterFull = false;
            try
            {
                for (var i = 0; i < plan.Count; i++)
                {
                    RequireCurrent();
                    var posted = prefix + "POSTED_" + batch + "_" + i;
                    if (client.IsTag(posted)) continue;
                    var offered = Probe(item => item.IsTag(stockTag) && item.IsTag(posted));
                    if (offered == NpcStockState.Unknown) throw new InvalidOperationException("NPC货单落位暂不可确认。");
                    if (offered == NpcStockState.Present) { client.AddTag(posted); continue; }
                    var item = DirectoryMaster.Item(plan[i], plan[i] != NpcItemDefinitions.ContactCardId && !HandbookIds.IsNew(plan[i]))
                        ?? throw new InvalidOperationException("NPC库存商品未注册：" + plan[i]);
                    var candidate = new Candidate { Custodian = this, Owner = owner, Run = run, SaveSlot = slot, Visitor = client,
                        ItemReference = item.ReferenceKey(), Item = item, Posted = posted };
                    candidates.Add(candidate); pending.Add(candidate);
                    RequireCurrent();
                    candidate.Element = item.As<GameItemElement>();
                    if (candidate.Element != null)
                    {
                        if (candidate.Element.IsDestroyed()) { candidate.Destroyed = true; throw new InvalidOperationException("NPC工厂返回已销毁商品。"); }
                        candidate.Visual = candidate.Element.rectTransform;
                    }
                    if (!ReferenceEquals(candidate.Visual, null) && !NativeGameAccess.IsAlive(candidate.Visual))
                        throw new InvalidOperationException("NPC商品实体失活。");
                    item.SetUnitCount(1); item.EnableTag(stockTag, false); item.EnableTag(posted, false);
                    configure?.Invoke(item);
                    inspectBeforeSubmit?.Invoke(item);
                }
                foreach (var candidate in pending)
                {
                    RequireCurrent();
                    // 前台柜台没有空位时先不摆货，避免原生把摆不下的货直接销毁并留下待决保管。
                    if (!CounterHasRoom(store, candidate.Item))
                    {
                        counterFull = true;
                        break;
                    }
                    candidate.Submitted = true;
                    store.AddDirectSellingItemToTable(candidate.Item, false, false, false, 0);
                    RequireCurrent();
                    if (candidate.Destroyed || Probe(item => item.IsTag(stockTag) && item.IsTag(candidate.Posted)) != NpcStockState.Present ||
                        !Placed(store, candidate)) throw new InvalidOperationException("NPC库存尚未实际入柜。");
                    client.AddTag(candidate.Posted);
                }
            }
            catch (Exception ex) { failure = ex; }
            try { Cleanup(); } catch (Exception ex) { failure = failure == null ? ex : new AggregateException(failure, ex); }
            if (counterFull && !(GalleryContent.Enabled && (group == "UPPER" || group == GalleryBoxGroup)))
            {
                var full = new NpcStockFullException();
                failure = failure == null ? full : new AggregateException(full, failure);
            }
            if (failure != null) throw new InvalidOperationException("NPC货单未完成；保留计划、交付标记和恢复候选。", failure);
            RequireCurrent();
            if (counterFull)
            {
                waitingGalleryClient = client;
                return;
            }
            for (var i = 0; i < plan.Count; i++)
                if (!client.IsTag(prefix + "POSTED_" + batch + "_" + i)) throw new InvalidOperationException("NPC货单仍有未交付项。");
            client.AddTag(prefix + "DONE");
            Core.Debug("[NPC供货] 本次货单已确认入柜：" + group + "；数量=" + plan.Count);
        }
        finally { stocking = false; BusinessRuntime.Wake(); }
    }

    internal void ObserveDestroy(GameItem item, bool starting, Exception? error = null)
    {
        foreach (var candidate in candidates)
        {
            if (candidate.ItemReference != item.ReferenceKey()) continue;
            try
            {
                if (!candidate.SameOwner) continue;
                if (starting) candidate.DestroyDepth++;
                else if (candidate.DestroyDepth > 0 && --candidate.DestroyDepth == 0)
                {
                    candidate.Destroyed = NpcStockCandidateCleanup.IsDestroyed(candidate.Element);
                    candidate.Uncertain = !candidate.Destroyed && error != null;
                    if (!stocking) BusinessRuntime.Wake();
                }
            }
            catch { candidate.Uncertain = true; }
        }
    }

    private static void Warn(Exception ex) =>
        Core.Log?.Warning("NPC供货暂不可确认，停止生成并保留恢复：" + ex.Message);

}
