using System;
using System.Collections.Generic;
using System.Linq;

namespace PCExpansion;

/// <summary>物资箱的一次性掉落和锁定；开封仅在工作间容量规划成功后提交。</summary>
internal static class CaseUnboxing
{
    private const string SpawnedTag = "PCREPAIR_SPAWNED";
    private const string LockedTag = "PCREPAIR_LOCKED";
    internal const string SpawnedTagName = SpawnedTag;
    internal const string LockedTagName = LockedTag;
    private static readonly Random Rng = new();
    private static CrateLootPlanner? planner;
    internal static CrateLootPlanner Planner => planner ??= CreatePlanner();
    internal static void SetPlanner(CrateLootPlanner? value) => planner = value;

    internal static CrateLootPlanner CreatePlanner()
    {
        var slots = new List<IEnumerable<CrateLootPlanner.Model>>();
        foreach (var tag in CaseContents.SlotTags)
        {
            var type = Array.Find(ComponentCatalog.All, candidate => candidate.Tag == tag)
                ?? throw new InvalidOperationException("物资箱配件类别不存在。");
            var models = new List<CrateLootPlanner.Model>();
            for (var tier = 1; tier <= ComponentCatalog.TierCount; tier++)
            {
                var candidates = ComponentCatalog.ModelsFor(type, tier);
                var total = candidates.Sum(model => model.SupplyWeight);
                foreach (var model in candidates)
                {
                    var share = (double)model.SupplyWeight / total;
                    models.Add(new CrateLootPlanner.Model(model.IntactId, tier, false, checked((int)model.Value(false)), share));
                    models.Add(new CrateLootPlanner.Model(model.Identifier(true), tier, true, checked((int)model.Value(true)), share));
                }
            }
            slots.Add(models);
        }
        var prices = new List<int>();
        for (var tier = 1; tier <= ComponentCatalog.TierCount; tier++) prices.Add(checked((int)HardwareEconomyPrices.UnopenedCrate(tier)));
        return new CrateLootPlanner(slots, prices);
    }

    /// <summary>生成时调用：首次创建的损坏机箱随机装填配件并上锁（读档重建时跳过）。</summary>
    internal static void EnsureLootAndLock(GameItem caseItem, int tier)
    {
        if (caseItem.IsTag(WorkroomMachineAssembly.Tag)) return;
        if (ItemSetup.Restoring) return;
        if (caseItem.IsTag(SpawnedTag)) return;

        RollLoot(caseItem, tier);
        caseItem.EnableTag(SpawnedTag, false);
        caseItem.EnableTag(LockedTag, false);

        // Locking changes native inventory permissions and child visibility.
        // Failure rejects this fresh instance through ItemSetup's existing owner.
        LockHelper.LockUpContainer(caseItem);
        Core.Debug("[深空装机] 物资箱已生成：T" + tier + "，配件已随机装填并上锁。");
    }

    /// <summary>仅用于工作间隔离候选，成功提交前不改变库存中的原机箱。</summary>
    internal static void ReleaseWorkroomLock(GameItem item)
    {
        LockHelper.UnlockContainer(item, true);
        LockHelper.DisableChildBehindLock(item);
        item.DisableTag(LockedTag, false);
        item.modifiedState?.dict?.Remove(LockedTag);
    }

    internal static int TierOf(GameItem caseItem) => ComponentCatalog.Find(caseItem.identifier)?.Tier ?? 1;

    private static void RollLoot(GameItem caseItem, int tier)
    {
        var plan = Planner.Roll(tier, Rng);
        // Finish every random choice before calling factories. Each temporary
        // entity has a cleanup custodian; no partial usable envelope is published.
        var contents = new List<WorkroomItemCodec.Snapshot>();
        long actualValue = 0;
        foreach (var model in plan.Models)
        {
            contents.Add(WorkroomComponentParts.CaptureFactory(() => ItemSetup.CreateNew(model)));
            actualValue = checked(actualValue + contents[contents.Count - 1].Value);
        }
        if (actualValue != plan.TotalValue)
            throw new InvalidOperationException("物资箱实际内容价值与固定出货计划不一致。");
        WorkroomCrateContents.Write(caseItem, contents);
        Core.Debug("[深空装机] 物资箱完整记录已固定：" + contents.Count + " 件，基础价值 " +
            plan.TotalValue + "/" + CaseEconomy.CratePrice(tier) + "（仅基础估值）。");
    }

    internal static void Notify(string message) => OperationNotices.Show(message);
}
