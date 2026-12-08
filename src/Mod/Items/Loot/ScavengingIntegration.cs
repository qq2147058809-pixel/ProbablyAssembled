using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
namespace PCExpansion;

/// <summary>把破损电脑物品接入原版街区拾荒掉落。</summary>
internal static class ScavengingIntegration
{
    private const string ModId = "pcrepairmod";
    private const string DumpingGroundGroupId = "dumpingGroundTG";
    private const string JunkTableId = "junkTable";
    private const string BrokenComputerTableId = "pcrepairmod.broken_computer_parts";
    private const float JunkWeightReduction = 0.10f;
    private enum LootAdmission { Blocked, NativeOnly, Registered }
    private static bool lootPoolRegistered;
    private static bool catalogWithdrawn;
    private static bool registrationInProgress;
    private static bool journalWriteAttempted;
    private static bool initialReplayFaulted;
    private static bool actionInProgress;
    private static float originalJunkTableWeight = float.NaN;
#if FORMAL_DIAGNOSTICS
    private static int scavengingActions;
    private static int scavengingRolls;
    private static int computerRolls;
#endif
    // The native registry journal outlives factory-directory changes in the same session.
    // A published pool must switch its rows and weights with the active model catalog.
    internal static void CatalogChanged()
    {
        if (!lootPoolRegistered) return;
        lootPoolRegistered = false;
        RegisterBrokenComputerLoot();
    }
    internal static void CatalogReleased()
    {
        if (!journalWriteAttempted) return;
        catalogWithdrawn = true;
        lootPoolRegistered = false;
        // The public API retains table shells. Remove our selectable rows and group link.
        foreach (var row in LootRegistry.GetTableEntries(BrokenComputerTableId))
            if (row.sourceModId == ModId) LootRegistry.RemoveEntry(ModId, BrokenComputerTableId, row.id);
        var reducedWeight = originalJunkTableWeight - originalJunkTableWeight * JunkWeightReduction;
        foreach (var row in LootRegistry.GetGroupEntries(DumpingGroundGroupId))
        {
            if (row.id == BrokenComputerTableId && row.sourceModId == ModId)
                LootRegistry.RemoveGroupEntry(ModId, DumpingGroundGroupId, BrokenComputerTableId);
            if (row.id == JunkTableId && row.modifiedByModId == ModId && row.weight == reducedWeight)
                LootRegistry.SetGroupWeight(ModId, DumpingGroundGroupId, JunkTableId, originalJunkTableWeight);
        }
        NativeLootRegistry.Rebuild();
        journalWriteAttempted = initialReplayFaulted = false;
        originalJunkTableWeight = float.NaN;
    }

    internal static void CatalogRegistered()
    {
        if (!catalogWithdrawn) return;
        catalogWithdrawn = false;
        RegisterBrokenComputerLoot();
    }

    private static LootAdmission RegisterBrokenComputerLoot()
    {
        if (catalogWithdrawn) return LootAdmission.NativeOnly;
        if (registrationInProgress) return LootAdmission.Blocked;
        if (lootPoolRegistered) return LootAdmission.Registered;

        var stage = "重建登记前的原版拾荒表";
        var initialPoolRebuilt = false;
        var nativePoolComplete = false;
        registrationInProgress = true;
        try
        {
            NativeLootRegistry.Rebuild();
            initialPoolRebuilt = true;
            stage = "等待原版拾荒组";
            // Wait until the native dumping-ground group exists. The action hook
            // retries later if vanilla initializes its tables after this callback.
            if (!NativeLootRegistry.Groups.TryGetValue(DumpingGroundGroupId, out var initialGroup) || initialGroup == null)
            {
#if FORMAL_DIAGNOSTICS
                Core.Debug("原版拾荒组尚未加载，等玩家触发拾荒时重试注册。");
#endif
                return LootAdmission.Blocked;
            }

            if (!initialReplayFaulted && !journalWriteAttempted)
            {
                stage = "核对登记前的原版拾荒表";
                nativePoolComplete = HasCompleteNativePool(initialGroup, NativeLootRegistry.Tables);
            }

            stage = "读取原版垃圾表权重";
            var junk = initialGroup.Find(row => row?.id == JunkTableId);
            if (junk == null || !float.IsFinite(junk.weight) || junk.weight < 0 ||
                float.IsNaN(originalJunkTableWeight) && junk.weight == 0)
                throw new InvalidOperationException("原版垃圾表 junkTable 不存在或权重无效。");
            if (float.IsNaN(originalJunkTableWeight)) originalJunkTableWeight = junk.weight;
            var link = initialGroup.Find(row => row?.id == BrokenComputerTableId);
            var computerGroupWeight = link?.weight ?? originalJunkTableWeight * JunkWeightReduction;
            var reduceJunk = link == null && junk.weight == originalJunkTableWeight;
            var reducedJunkWeight = reduceJunk ? originalJunkTableWeight - computerGroupWeight : junk.weight;

            var entries = new System.Collections.Generic.List<LootEntry>();
            var expectedWeights = new Dictionary<string, float>(StringComparer.Ordinal);
            foreach (var item in ComponentCatalog.AllItems())
            {
                if (!item.Broken || (item.Owner.IsCase ? item.Tier != 1 : item.Tier > 2)) continue;

                // 损坏机箱只进 T1；T1 配件比 T2 常见，降低高阶掉落权重。
                var weight = item.Owner.IsCase ? 0.2f : item.Tier == 1 ? 1f : 0.5f;
                var models = ComponentCatalog.ModelsFor(item.Owner, item.Tier);
                weight *= (float)item.Model.SupplyWeight / models.Sum(model => model.SupplyWeight);
                entries.Add(new LootEntry(item.Id, weight, ModId));
                if (!expectedWeights.TryAdd(item.Id, weight)) throw new InvalidOperationException("电脑拾荒目录含重复物品：" + item.Id);
            }

            if (expectedWeights.Count == 0)
                throw new InvalidOperationException("破损电脑目录没有可登记的拾荒条目。");
            if (journalWriteAttempted && RegistrationProblem(expectedWeights, reducedJunkWeight, computerGroupWeight, out _) == null)
            {
                lootPoolRegistered = true;
                return LootAdmission.Registered;
            }
            stage = "注册自定义物品表";
            journalWriteAttempted = true;
            var preserved = new HashSet<string>(StringComparer.Ordinal);
            if (LootRegistry.HasTable(BrokenComputerTableId))
            {
                foreach (var row in LootRegistry.GetTableEntries(BrokenComputerTableId))
                {
                    if (row.sourceModId != ModId || expectedWeights.ContainsKey(row.id) &&
                        !string.IsNullOrEmpty(row.modifiedByModId) && row.modifiedByModId != ModId)
                        preserved.Add(row.id);
                    else LootRegistry.RemoveEntry(ModId, BrokenComputerTableId, row.id);
                }
            }
            else LootRegistry.RegisterTable(ModId, BrokenComputerTableId, (IEnumerable<LootEntry>)entries);
            // Explicit adds also survive replay if vanilla supplies a table with the same name later.
            foreach (var entry in entries)
                if (!preserved.Contains(entry.id)) LootRegistry.AddEntry(ModId, BrokenComputerTableId, entry.id, entry.weight);
            stage = "注册拾荒组引用";
            if (reduceJunk) LootRegistry.SetGroupWeight(ModId, DumpingGroundGroupId, JunkTableId, reducedJunkWeight);
            if (link == null) LootRegistry.AddGroupEntry(ModId, DumpingGroundGroupId, BrokenComputerTableId, computerGroupWeight);
            stage = "重建有效拾荒表";
            NativeLootRegistry.Rebuild();
            stage = "校验有效拾荒表和拾荒组";
            var problem = RegistrationProblem(expectedWeights, reducedJunkWeight, computerGroupWeight, out var totalWeight);
            if (problem != null) throw new InvalidOperationException(problem);
            lootPoolRegistered = true;
#if FORMAL_DIAGNOSTICS
            Core.Debug("[深空装机] 已接入原版拾荒池：" + entries.Count +
                          " 种破损电脑物品（T1/T2 配件、仅 T1 机箱），有效电脑池抽中概率=" +
                          (computerGroupWeight / totalWeight * 100).ToString("F1") + "%；垃圾表权重已降低 10%，腾出权重全部转入电脑物品表。");
#endif
            return LootAdmission.Registered;
        }
        catch (Exception ex)
        {
            lootPoolRegistered = false;
            // Native replay clears its dirty flag before applying the journal.
            // A later no-op rebuild is not proof that a failed replay recovered.
            initialReplayFaulted |= !initialPoolRebuilt;
            var nativeOnly = nativePoolComplete && !journalWriteAttempted;
            var disposition = nativeOnly ? "原池完整，可按原版及收藏准入继续" : "本次拾荒不开始";
            Core.Log?.Error("接入原版拾荒掉落池失败（" + stage + "，" + disposition + "）：" + ex);
            return nativeOnly ? LootAdmission.NativeOnly : LootAdmission.Blocked;
        }
        finally { registrationInProgress = false; }
    }

    private static string? RegistrationProblem(Dictionary<string, float> expected, float junkWeight, float computerWeight, out double totalWeight)
    {
        totalWeight = 0;
        var found = 0;
        if (NativeLootRegistry.Tables.TryGetValue(BrokenComputerTableId, out var parts))
            foreach (var row in parts)
            {
                if (row == null) return "电脑拾荒表含空条目。";
                if (expected.TryGetValue(row.id, out var weight))
                {
                    if (row.sourceModId == ModId && string.IsNullOrEmpty(row.modifiedByModId) && row.weight != weight)
                        return "电脑拾荒表物品或权重不符：" + row.id;
                    found++;
                }
                else if (row.sourceModId == ModId) return "电脑拾荒表仍包含已撤回的物品：" + row.id;
            }
        if (found != expected.Count) return "电脑拾荒表条目数不符；预期=" + expected.Count + "，实际=" + found + "。";
        if (!NativeLootRegistry.Groups.TryGetValue(DumpingGroundGroupId, out var group) || group == null)
            return "原版拾荒组尚未加载。";
        var junk = 0;
        var computer = 0;
        foreach (var entry in group)
        {
            if (entry == null) continue;
            if (entry.id == JunkTableId)
            {
                if (entry.weight != junkWeight) return "原版垃圾表权重调整校验失败。";
                junk++;
            }
            if (entry.id == BrokenComputerTableId)
            {
                if (entry.weight != computerWeight) return "电脑物品权重与垃圾表腾出权重不一致。";
                computer++;
            }
            if (entry.weight > 0) totalWeight += entry.weight;
        }
        return junk == 1 && computer == 1 && totalWeight > 0 ? null : "原版拾荒组缺少唯一的垃圾表或电脑表引用。";
    }

    private static bool HasCompleteNativePool(List<LootEntry> group, Dictionary<string, List<LootEntry>> tables)
    {
        foreach (var entry in group)
        {
            if (entry == null || !float.IsFinite(entry.weight) || entry.id == BrokenComputerTableId) return false;
            if (entry.weight <= 0) continue;
            if (string.IsNullOrEmpty(entry.id) || !tables.TryGetValue(entry.id, out var table) || table == null) return false;
            foreach (var item in table)
                if (item == null || !float.IsFinite(item.weight)) return false;
        }
        // Empty tables and nonpositive weights are valid native empty rolls.
        return true;
    }

    // Register when the vanilla tables are ready; retry before the player invokes
    // the actual dumping-ground scavenging action if initialization was delayed.
    [HarmonyPatch(typeof(LootRegistry), "OnVanillaLoaded", new Type[] { })]
    internal static class ScavengingTableReadyPatch
    {
        private static void Postfix()
        {
            lootPoolRegistered = false;
            initialReplayFaulted = false;
            if (!actionInProgress) RegisterBrokenComputerLoot();
        }
    }

    [HarmonyPatch(typeof(ScavHelper), nameof(ScavHelper.ScavengeDumpingGrounds), new Type[] { })]
    internal static class ScavengingActionPatch
    {
        private struct TimingState
        {
            internal bool OwnsAction;
            internal CollectionBusinessRuntime.ScavengeScope? Receipt;
            internal PerformanceTrace.Scope Whole, Native;
        }
        private static bool Prefix(out TimingState __state)
        {
            __state = new TimingState { Whole = PerformanceTrace.Begin(PerformanceTrace.Part.Scavenge, true) };
            using var before = PerformanceTrace.Begin(PerformanceTrace.Part.ScavengeBefore);
            if (actionInProgress || registrationInProgress) return false;
            __state.OwnsAction = actionInProgress = true;
            if (RegisterBrokenComputerLoot() == LootAdmission.Blocked) return false;
            var business = WorkroomDriver.Current?.CollectionBusiness;
            if (business != null)
            {
                __state.Receipt = business.BeginScavenge();
                if (__state.Receipt == null) return false;
            }
#if FORMAL_DIAGNOSTICS
            scavengingActions++;
            Core.Debug("[拾荒入口] 原版街区拾荒已触发，第 " + scavengingActions + " 次；电脑掉落表已注册=" + lootPoolRegistered + "。");
#endif
            __state.Native = PerformanceTrace.Begin(PerformanceTrace.Part.ScavengeNative);
            return true;
        }
        private static Exception? Finalizer(Exception? __exception, TimingState __state)
        {
            __state.Native.Dispose();
            try
            {
                using var after = PerformanceTrace.Begin(PerformanceTrace.Part.ScavengeAfter);
                if (__state.Receipt is { } receipt) receipt.Runtime.EndScavenge(receipt, __exception);
                return __exception;
            }
            finally
            {
                if (__state.OwnsAction) actionInProgress = false;
                __state.Whole.Dispose();
            }
        }
    }

#if FORMAL_DIAGNOSTICS
    // Both native paths converge here: the one-argument wrapper delegates to
    // this overload, while event-weighted scavenging calls it directly.
    [HarmonyPatch(typeof(LootRegistry), nameof(LootRegistry.RollGroup), new[] { typeof(string), typeof(Func<string, float>) })]
    internal static class ScavengingRollPatch
    {
        private static void Postfix(string __0, string __result)
        {
            if (Core.Clean(__0) != DumpingGroundGroupId) return;
            scavengingRolls++;
            var spec = ComponentCatalog.Find(Core.Clean(__result));
            if (spec != null) computerRolls++;
            if (scavengingRolls <= 12 || spec != null)
                Core.Debug("[拾荒抽取] " + Core.Clean(__result) + "，累计抽取=" + scavengingRolls +
                              "，电脑物品=" + computerRolls);
        }
    }

#endif

    [HarmonyPatch(typeof(ModHook), "FireOnLootRolled", new[] { typeof(LootRollContext) })]
    internal static class MerchantJunkRollPatch
    {
        private static readonly string[] materials = ComponentRepair.GetRepairMaterialIds();
        private static readonly Func<int, int, int> draw = UnityEngine.Random.Range;

        private static void Prefix(LootRollContext __0) => Apply(__0, draw);

        internal static void Apply(LootRollContext roll, Func<int, int, int> range)
        {
            if (!lootPoolRegistered || roll.groupId != DumpingGroundGroupId || roll.tableId != JunkTableId) return;
            var store = NativeGameAccess.ExistingStore;
            if (store == null || !StartingMerchant.IsSelected(store)) return;

            // The native group already applied the event multiplier to the remaining 0.90 J.
            // One ticket per material diverts 1/18 of that source, i.e. 0.05 J before scaling.
            var ticket = range(0, 18 * materials.Length);
            if (ticket < materials.Length) roll.itemId = materials[ticket];
        }
    }

    [HarmonyPatch(typeof(ItemSpawner), nameof(ItemSpawner.SpawnFromTableGroup), new[] { typeof(System.String) })]
    internal static class ScavengingSpawnPatch
    {
        private static void Prefix(string __0)
        {
            // The action already selected the pool. A native-only draw must
            // not retry registration while it is consuming that pool.
            if (!actionInProgress && Core.Clean(__0) == DumpingGroundGroupId) RegisterBrokenComputerLoot();
        }

        private static void Postfix(string __0, GameItem __result)
        {
            if (Core.Clean(__0) == DumpingGroundGroupId && __result == null)
                Core.Log?.Warning("[拾荒抽取] 原版拾荒组没有生成物品，请核对抽取日志和物品目录。");
        }
    }

}
