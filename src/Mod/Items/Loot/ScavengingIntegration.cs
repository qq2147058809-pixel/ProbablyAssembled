using System;
using System.Collections.Generic;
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
    private static LootAdmission RegisterBrokenComputerLoot()
    {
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
            if (float.IsNaN(originalJunkTableWeight))
            {
                var baselineJunkWeight = float.NaN;
                foreach (var entry in initialGroup)
                {
                    if (entry != null && Core.Clean(entry.id) == JunkTableId)
                    {
                        baselineJunkWeight = entry.weight;
                        break;
                    }
                }

                if (!float.IsFinite(baselineJunkWeight) || baselineJunkWeight <= 0)
                    throw new InvalidOperationException("原版垃圾表 junkTable 不存在或权重无效。");
                originalJunkTableWeight = baselineJunkWeight;
            }

            var computerGroupWeight = originalJunkTableWeight * JunkWeightReduction;
            var reducedJunkWeight = originalJunkTableWeight - computerGroupWeight;

            var entries = new System.Collections.Generic.List<LootEntry>();
            var expectedIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in ComponentCatalog.AllItems())
            {
                if (!item.Broken || (item.Owner.IsCase ? item.Tier != 1 : item.Tier > 2)) continue;

                // 损坏机箱只进 T1；T1 配件比 T2 常见，降低高阶掉落权重。
                var weight = item.Owner.IsCase ? 0.2f : item.Tier == 1 ? 1f : 0.5f;
                entries.Add(new LootEntry(item.Id, weight, ModId));
                expectedIds.Add(item.Id);
            }

            if (expectedIds.Count == 0)
                throw new InvalidOperationException("破损电脑目录没有可登记的拾荒条目。");
            stage = "注册自定义物品表";
            // The native journal persists across vanilla reloads. Register only
            // creates a missing table; repeated registrations do not replace it.
            // Seed it first, then refill it so every journal replay ends complete.
            // A throwing registration may already have appended to the journal.
            journalWriteAttempted = true;
            LootRegistry.RegisterTable(ModId, BrokenComputerTableId, (IEnumerable<LootEntry>)entries);
            LootRegistry.ClearTable(ModId, BrokenComputerTableId);
            foreach (var entry in entries)
                LootRegistry.AddEntry(ModId, BrokenComputerTableId, entry.id, entry.weight);
            // Make retries idempotent if vanilla loading completed in stages.
            stage = "注册拾荒组引用";
            LootRegistry.SetGroupWeight(ModId, DumpingGroundGroupId, JunkTableId, reducedJunkWeight);
            LootRegistry.RemoveGroupEntry(ModId, DumpingGroundGroupId, BrokenComputerTableId);
            LootRegistry.AddGroupEntry(ModId, DumpingGroundGroupId, BrokenComputerTableId, computerGroupWeight);
            stage = "重建有效拾荒表";
            NativeLootRegistry.Rebuild();
            var tables = NativeLootRegistry.Tables;
            var groups = NativeLootRegistry.Groups;
            stage = "校验有效电脑物品表";
            if (!tables.TryGetValue(BrokenComputerTableId, out var registeredParts) || registeredParts == null)
                throw new InvalidOperationException("电脑拾荒表不存在；预期物品数=" + expectedIds.Count + "。");
            if (registeredParts.Count != expectedIds.Count)
                throw new InvalidOperationException("电脑拾荒表条目数不符；预期=" + expectedIds.Count + "，实际=" + registeredParts.Count + "。");
#if FORMAL_DIAGNOSTICS
            var registeredCount = registeredParts.Count;
#endif
            foreach (var entry in registeredParts)
                if (entry == null || !expectedIds.Remove(Core.Clean(entry.id)))
                    throw new InvalidOperationException("电脑拾荒表含有缺失或重复的物品 ID：" + Core.Clean(entry?.id));
            if (expectedIds.Count != 0)
                throw new InvalidOperationException("电脑拾荒表缺少预期物品，剩余数量=" + expectedIds.Count + "。");
            if (!groups.TryGetValue(DumpingGroundGroupId, out var group) || group == null)
                throw new InvalidOperationException("原版拾荒组尚未加载。");
            var totalWeight = 0.0;
            var computerWeight = 0.0;
            var junkWeight = 0.0;
            var computerGroupEntries = 0;
            var junkGroupEntries = 0;
            foreach (var entry in group)
            {
                if (entry == null || entry.weight <= 0) continue;
                totalWeight += entry.weight;
                var entryId = Core.Clean(entry.id);
                if (entryId == JunkTableId)
                {
                    junkWeight += entry.weight;
                    junkGroupEntries++;
                }
                if (entryId == BrokenComputerTableId)
                {
                    computerWeight += entry.weight;
                    computerGroupEntries++;
                }
            }
            if (computerWeight <= 0 || computerGroupEntries != 1)
                throw new InvalidOperationException("电脑拾荒表未唯一进入原版有效拾荒组（命中条目=" + computerGroupEntries + "）。");
            if (junkGroupEntries != 1 || Math.Abs(junkWeight - reducedJunkWeight) > Math.Max(0.001f, originalJunkTableWeight * 0.001f))
                throw new InvalidOperationException("原版垃圾表权重调整校验失败（预期=" + reducedJunkWeight + "，实际=" + junkWeight + "，命中条目=" + junkGroupEntries + "）。");
            if (Math.Abs(computerWeight - computerGroupWeight) > Math.Max(0.001f, originalJunkTableWeight * 0.001f))
                throw new InvalidOperationException("电脑物品权重与垃圾表腾出权重不一致（预期=" + computerGroupWeight + "，实际=" + computerWeight + "）。");
            if (totalWeight <= 0) throw new InvalidOperationException("原版拾荒组权重无效。");
            lootPoolRegistered = true;
#if FORMAL_DIAGNOSTICS
            Core.Debug("[深空装机] 已接入原版拾荒池：" + registeredCount +
                          " 种破损电脑物品（T1/T2 配件、仅 T1 机箱），有效电脑池抽中概率=" +
                          (computerWeight / totalWeight * 100).ToString("F1") + "%；垃圾表权重已降低 10%，腾出权重全部转入电脑物品表。");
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
