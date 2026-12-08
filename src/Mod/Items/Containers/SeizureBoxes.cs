using System;
using System.Collections.Generic;
using System.Linq;
using PCExpansion.Logic.Items;

namespace PCExpansion;

/// <summary>Native seizure-box contents are fixed once before stock submission and saved by the original item graph.</summary>
internal static class SeizureBoxes
{
    internal const string LargeId = "pcrepair.security_seizure_large";
    internal const string SmallId = "pcrepair.security_seizure_small";
    internal const string LargeSpriteKey = "pcrepair.security_seizure_large_sprite";
    internal const string SmallSpriteKey = "pcrepair.security_seizure_small_sprite";
    internal const string SealedTag = "PCREPAIR_SECURITY_SEALED";
    internal const string FilledTag = "PCREPAIR_SECURITY_FILLED";
    internal const int LargePrice = SeizureBoxRules.LargePrice;
    internal const int SmallPrice = SeizureBoxRules.SmallPrice;
    private const int RandomPlanAttempts = 3;
    private static SeizureBoxRules.Catalog? catalog;
    internal static SeizureBoxRules.Catalog Catalog => catalog ??= CreateCatalog();
    internal static void SetCatalog(SeizureBoxRules.Catalog? value) => catalog = value;

    private sealed class NativePlacementException : InvalidOperationException
    {
        internal NativePlacementException() : base("江白箱子计划中的物品未能装入原生库存。") { }
    }

    private sealed class StockExhaustedException : InvalidOperationException
    {
        internal StockExhaustedException(Exception? inner) : base("江白箱子三次装箱均未完成，本次不予上柜。", inner) { }
    }

    internal static bool IsStockExhausted(Exception error)
    {
        for (Exception? current = error; current != null; current = current.InnerException)
            if (current is StockExhaustedException) return true;
        return false;
    }

    internal static bool IsBox(GameItem? item) => item != null &&
        Core.Clean(item.identifier) is LargeId or SmallId;

    private static GameInventory GetInventory(GameItem item)
    {
        var children = item.contentWindow?.As<GraphNodeStorage>()?.children;
        if (children != null)
            foreach (var child in children)
            {
                var inventory = child?.As<GameInventory>();
                if (inventory != null) return inventory;
            }
        throw new InvalidOperationException("收缴盒内容库存不存在。");
    }

    private static void Populate(GameItem item)
    {
        var inventory = GetInventory(item);
        if (inventory.childItems.Count != 0)
            throw new InvalidOperationException("收缴盒装填前库存非空，禁止覆盖原有物品。");
        var contents = Fill(inventory, Core.Clean(item.identifier) == LargeId);
        try
        {
            item.EnableTag(FilledTag, false);
            item.EnableTag(SealedTag, false);
        }
        catch
        {
            foreach (var child in contents)
                try { inventory.Expel(child); child.Destroy(); }
                catch (Exception ex) { Core.Log?.Warning("回滚收缴盒内部物品失败：" + ex.Message); }
            throw;
        }
    }

    internal static void PrepareStock(GameItem item)
    {
        if (!IsBox(item) || ItemSetup.Restoring)
            throw new InvalidOperationException("收缴盒装填时机无效。");
        if (item.IsTag(FilledTag))
            throw new InvalidOperationException("收缴盒重复装填。");
        Populate(item);
    }

    private static Random SeededRandom(bool large)
    {
        var store = PlayerStore.Instance;
        if (store == null || string.IsNullOrEmpty(store.runID))
            throw new InvalidOperationException("收缴盒生成时存档身份不可读。");
        return SeizureBoxRules.CreateRandom(store.runID, store.saveSlotId, StoreStation.GetDayCounter(), large);
    }

    internal static SeizureBoxRules.Catalog CreateCatalog()
    {
        var whole = ComponentCatalog.All.Where(type =>
            type.Tag != ComponentCatalog.CaseTag && type.Tag != ComponentCatalog.MotherboardTag)
            .Select(type => new SeizureBoxRules.WholeType(type.Stem, type.Width, type.Height,
                Enumerable.Range(1, ComponentCatalog.TierCount)
                    .SelectMany(tier =>
                    {
                        var candidates = ComponentCatalog.ModelsFor(type, tier);
                        var total = candidates.Sum(model => model.SupplyWeight);
                        return candidates.Select(model => new SeizureBoxRules.WholeModel(model.IntactId,
                            tier, checked((int)model.Value(false)), (double)model.SupplyWeight / total));
                    }).ToArray())).ToArray();
        return new SeizureBoxRules.Catalog(whole, BuildLeafChoices(true), BuildLeafChoices(false));
    }

    private static SeizureBoxRules.LeafChoice[] BuildLeafChoices(bool large)
    {
        var families = WorkroomComponentTemplates.All;
        var choices = new List<SeizureBoxRules.LeafChoice>();
        foreach (var family in families)
        {
            var kinds = family.Kinds.Where(kind => kind != "body").ToArray();
            foreach (var kind in kinds)
                for (var tier = 1; tier <= ComponentCatalog.TierCount; tier++)
                {
                    var tierWeight = SeizureBoxRules.TierWeight(large, tier);
                    if (tierWeight == 0) continue;
                    var weight = tierWeight / (100.0 * families.Count * kinds.Length * 2);
                    if (family.Key == "gpu" && kind == "core")
                    {
                        var type = ComponentCatalog.All.Single(owner => owner.Tag == ComponentCatalog.GpuTag);
                        var candidates = ComponentCatalog.ModelsFor(type, tier);
                        var total = candidates.Sum(model => model.SupplyWeight);
                        foreach (var model in candidates)
                        {
                            var gpu = model.Gpu!;
                            AddPair(gpu.CoreId, checked((int)gpu.CoreValue), weight * model.SupplyWeight / total);
                        }
                        continue;
                    }
                    var definition = WorkroomComponentTemplates.DefaultPart(family, kind, tier);
                    var intactId = WorkroomComponentTemplates.ItemId(definition, false);
                    // The damaged variant adds "_broken" to the same mapped ID.
                    if (intactId.EndsWith("_t1", StringComparison.Ordinal) ||
                        intactId.EndsWith("_t2", StringComparison.Ordinal)) continue;
                    var intact = checked((int)(definition.FixedValue ??
                        throw new InvalidOperationException("拆机子件缺少固定价值。")));
                    AddPair(intactId, intact, weight);
                }
        }
        void AddPair(string id, int value, double weight)
        {
            choices.Add(new SeizureBoxRules.LeafChoice(id, false, value, weight));
            choices.Add(new SeizureBoxRules.LeafChoice(id + "_broken", true,
                checked((int)WorkroomComponentParts.BrokenValue(value)), weight));
        }
        var totalWeight = choices.Sum(choice => choice.Weight);
        return choices.Select(choice => choice with { Weight = choice.Weight / totalWeight }).ToArray();
    }

    private static void Place(GameInventory inventory, GameItem part, List<GameItem> placed,
        Random rng, long expectedValue)
    {
        var retained = false;
        try
        {
            var marker = inventory.TryFindOneValidInventorySlot(part);
            if (marker == null || !marker.IsValid() || marker.targetItem != null ||
                marker.TryAcceptOnce(-1) != 1)
                throw new NativePlacementException();
            retained = true;
            placed.Add(part);
            if (!WorkroomStorage.Contains(inventory, part))
                throw new InvalidOperationException("江白箱子物品未留在盒内。");
            StolenHelper.InitStolenItem(part, rng.Next(10, 51));
            if (part.unitValue != expectedValue)
                throw new InvalidOperationException("江白箱子物品实际价值与装填计划不一致。");
        }
        finally { if (!retained) part.Destroy(); }
    }

    private static List<GameItem> Fill(GameInventory inventory, bool large)
    {
        var rng = SeededRandom(large);
        Exception? lastFailure = null;
        for (var attempt = 0; attempt < RandomPlanAttempts; attempt++)
        {
            var plan = SeizureBoxRules.PlanBox(rng, large, Catalog);
            if (plan == null)
            {
                lastFailure = new InvalidOperationException("江白箱子随机计划未形成合规内容。");
                Core.Log?.Warning(lastFailure.Message);
                continue;
            }
            var placed = new List<GameItem>();
            try
            {
                foreach (var whole in plan.Whole)
                {
                    Place(inventory, ItemSetup.CreateNew(whole.Model.Identifier), placed, rng, whole.Model.Value);
                }
                foreach (var leaf in plan.Leaves)
                    Place(inventory, ItemSetup.CreateNew(leaf.Identifier),
                        placed, rng, leaf.Value);
                if (placed.Sum(part => (long)part.unitValue) != plan.Value)
                    throw new InvalidOperationException("江白箱子实际价值与装填计划不一致。");
                var occupied = plan.Whole.Sum(whole => whole.Type.Width * whole.Type.Height) + plan.Leaves.Count;
                Core.Debug("[治安收缴] " + (large ? "大" : "小") + "盒已固定内容：" +
                    placed.Count + " 件，占 " + occupied + "/" + (large ? 30 : 15) +
                    " 格，基础价值 " + plan.Value + "，箱价 " + (large ? LargePrice : SmallPrice) + "。");
                return placed;
            }
            catch (Exception ex)
            {
                var cleanupFailed = false;
                foreach (var part in placed)
                    try { inventory.Expel(part); part.Destroy(); }
                    catch (Exception cleanup)
                    {
                        cleanupFailed = true;
                        Core.Log?.Warning("清理收缴盒半成品失败：" + cleanup.Message);
                    }
                if (cleanupFailed)
                    throw new InvalidOperationException("江白箱子半成品清理失败，停止重抽。", ex);
                if (ex is not NativePlacementException) throw;
                lastFailure = ex;
                Core.Log?.Warning("江白箱子原生寻位与计划不一致，重新规划：" + ex.Message);
            }
        }
        throw new StockExhaustedException(lastFailure);
    }
}
