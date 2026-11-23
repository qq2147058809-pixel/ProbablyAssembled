using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using HarmonyLib;

namespace PCExpansion;

// Only the patch seam is static. Sale state belongs to the Driver instance and
// the finalizer restores that captured instance's exact parent scope.
internal static class CollectionCrimeEffects
{
    internal sealed class SaleScope
    {
        internal readonly PlayerStore Owner;
        internal readonly SecData Data;
        internal readonly string Run;
        internal readonly int Slot;
        internal readonly long Epoch;
        internal SaleScope(PlayerStore owner, SecData data, long epoch)
        { Owner = owner; Data = data; Run = owner.runID; Slot = owner.saveSlotId; Epoch = epoch; }
    }
    private sealed class ScopeState
    {
        internal readonly CollectionEffectsRuntime Runtime;
        internal readonly SaleScope? Parent;
        internal ScopeState(CollectionEffectsRuntime runtime) { Runtime = runtime; Parent = runtime.Sale; }
    }

    private static bool Active(PlayerStore? owner, CollectionEffectsRuntime.Projection projection, SecData data) =>
        owner != null && projection.Ready && ReferenceEquals(owner.secData, data) &&
        projection.Benefits.CrimeEvidenceReductionPercent == 50 && projection.Benefits.CrimeDailyIncrementCap == 10;
    private static int SaleAmount(int amount, SecData data, string crime)
    {
        var runtime = WorkroomDriver.Current?.CollectionEffects;
        if (runtime == null) return amount;
        var owner = runtime.Owner;
        var projection = runtime.Current;
        var value = runtime.Sale;
        return value != null && ReferenceEquals(value.Data, data) && Active(owner, projection, data) &&
            ReferenceEquals(owner, value.Owner) && value.Owner.runID == value.Run &&
            value.Owner.saveSlotId == value.Slot && projection.Epoch == value.Epoch &&
            CollectionCrimeRules.IsSaleCrime(crime) ? CollectionCrimeRules.HalfPositive(amount) : amount;
    }
    private static int DailyGrowth(int amount, SecData data)
    {
        var runtime = WorkroomDriver.Current?.CollectionEffects;
        if (runtime == null) return amount;
        var owner = runtime.Owner;
        var projection = runtime.Current;
        return Active(owner, projection, data) ? CollectionCrimeRules.CapDailyGrowth(amount) : amount;
    }

    [HarmonyPatch(typeof(SecData), nameof(SecData.CheckSoldContraband), new[] { typeof(GameItem), typeof(StoreClient) })]
    internal static class SoldContrabandPatch
    {
        private static void Prefix(SecData __instance, out ScopeState? __state)
        {
            var runtime = WorkroomDriver.Current?.CollectionEffects;
            __state = runtime == null ? null : new ScopeState(runtime);
            if (runtime == null) return;
            runtime.Sale = null;
            var owner = runtime.Owner;
            var projection = runtime.Current;
            if (Active(owner, projection, __instance)) runtime.Sale = new SaleScope(owner!, __instance, projection.Epoch);
        }
        private static Exception? Finalizer(Exception? __exception, ScopeState? __state)
        { if (__state != null) __state.Runtime.Sale = __state.Parent; return __exception; }
    }

    [HarmonyPatch(typeof(SecData), nameof(SecData.CommitCrime), new[] { typeof(string), typeof(int) })]
    internal static class CommitCrimePatch
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var field = AccessTools.Field(typeof(SecData), "crimeTypes");
            var indexOf = AccessTools.Method(typeof(List<string>), nameof(List<string>.IndexOf), new[] { typeof(string) });
            var matches = Enumerable.Range(1, code.Count - 3).Where(i => code[i].LoadsField(field) &&
                code[i - 1].opcode == OpCodes.Ldarg_0 && code[i + 1].opcode == OpCodes.Ldarg_1 && code[i + 2].Calls(indexOf)).ToArray();
            var multiply = AccessTools.Method(typeof(RNG), nameof(RNG.MultiplyAndRound), new[] { typeof(int), typeof(double), typeof(bool) });
            if (matches.Length != 1 || code.Take(matches[0]).Count(value => value.Calls(multiply)) != 2)
                throw new InvalidOperationException("正式犯罪写入的特性调整插入点变化。");
            var index = matches[0] - 1;
            var added = new[] { new CodeInstruction(OpCodes.Ldarg_2), new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Ldarg_1), new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(CollectionCrimeEffects), nameof(SaleAmount))),
                new CodeInstruction(OpCodes.Starg_S, (byte)2) };
            added[0].labels.AddRange(code[index].labels); code[index].labels.Clear();
            added[0].blocks.AddRange(code[index].blocks); code[index].blocks.Clear();
            code.InsertRange(index, added); return code;
        }
    }

    [HarmonyPatch(typeof(SecData), nameof(SecData.OnNewDay), new Type[] { })]
    internal static class NewDayPatch
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var field = AccessTools.Field(typeof(SecData), "evidenceLevel");
            var matches = Enumerable.Range(3, code.Count - 3).Where(i => code[i].opcode == OpCodes.Stfld && Equals(code[i].operand, field) &&
                code[i - 1].opcode == OpCodes.Add && code[i - 2].opcode == OpCodes.Ldloc_1 && code[i - 3].LoadsField(field)).ToArray();
            if (matches.Length != 1) throw new InvalidOperationException("正式每日证据增长插入点变化。");
            code.InsertRange(matches[0] - 1, new[] { new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(CollectionCrimeEffects), nameof(DailyGrowth))) });
            return code;
        }
    }
}

internal static class CollectionFoodBuyer
{
    private const string SampledTag = "PCREPAIR_COLLECTION_FOOD_BUDGET_SAMPLED";
    internal static void Created(StoreClient? client)
    {
        if (client == null || Core.Clean(client.identifier) != "foodBuyer" || client.IsTag(SampledTag)) return;
        // Claim the sample before reading or writing budget so a failed or
        // reentrant accessor cannot reapply an uncertain adjustment.
        client.AddTag(SampledTag);
        var runtime = WorkroomDriver.Current?.CollectionEffects;
        var active = runtime != null && runtime.IsCurrent && runtime.Current.Ready &&
            runtime.Current.Benefits.FoodBuyerBudgetBonusPercent == 50;
        var before = client.GetBudget();
        var target = CollectionFoodRules.Budget(before, active);
        if (target != before) client.OverrideBudget(target);
        if (client.GetBudget() != target) throw new InvalidOperationException("食物买家预算回读不一致。");
    }

    [HarmonyPatch(typeof(StoreClientListEvent), nameof(StoreClientListEvent.CreateFoodBuyerClient), new Type[] { })]
    internal static class FactoryPatch
    {
        [HarmonyPriority(Priority.Last)]
        private static void Postfix(StoreClient __result)
        {
            try { Created(__result); }
            catch (Exception error)
            {
                Core.Log?.Error("食物买家首次预算调整未确认，保留当前预算并继续原版来客流程：" + error);
            }
        }
    }
}
