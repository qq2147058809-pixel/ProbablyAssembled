using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace PCExpansion;

// Gate the native recipe's already-selected materials, before craftFunc, tool
// energy, or material mutation. Do not rerun arbitrary recipe filters here.
internal static class CollectionCraftingProtection
{
    internal static bool MaterialsAllowed(List<(CraftingFilter, List<GameItem>)> selected)
    {
        var counts = new Dictionary<UiReference, int>();
        foreach (var entry in selected)
        {
            var remaining = entry.Item1.amount;
            // Unlike GraphUtils all-mode, Craft consumes nothing for <= 0.
            if (remaining <= 0) continue;
            foreach (var item in entry.Item2)
            {
                if (remaining <= 0) break;
                if (item == null || CollectionProtection.ProtectedNative(item)) return false;
                var key = item.ReferenceKey();
                var count = counts.TryGetValue(key, out var projected) ? projected : item.unitCount;
                var taken = Math.Min(remaining, count);
                var after = unchecked(count - taken);
                if (!CollectionMaterialCallbacks.MutationAllowed(item, after <= 0)) return false;
                counts[key] = after;
                remaining = unchecked(remaining - taken);
            }
        }
        return true;
    }

    [HarmonyPatch(typeof(CraftingRecipe), "VerifyTools")]
    private static class RecipeTools
    {
        private static void Postfix(List<(CraftingFilter, List<GameItem>)> __0, ref bool __result)
        {
            if (!__result || !(NativeSaveHooks.Active?.Enabled == true)) return;
            foreach (var entry in __0)
            {
                if (entry.Item1.amount < 0) continue;
                var tool = entry.Item2.Find(item => PowerHelper.GetAvailableEnergyFromItem(item, false) >= entry.Item1.amount);
                if (tool != null && !CollectionMaterialCallbacks.MutationAllowed(tool, false, true, true))
                { __result = false; return; }
            }
        }
    }

    [HarmonyPatch(typeof(CraftingRecipe), "VerifyMaterials")]
    private static class RecipeMaterials
    {
        private static void Postfix(List<(CraftingFilter, List<GameItem>)> __0, ref bool __result)
        {
            if (__result && NativeSaveHooks.Active?.Enabled == true)
                __result = MaterialsAllowed(__0);
        }
    }

    private sealed class Attempt
    {
        internal readonly Attempt? Previous;
        internal bool MaterialsVerified;
        internal Attempt(Attempt? previous) { Previous = previous; }
    }
    private sealed class UpgradeCall
    {
        internal readonly CraftingRecipe Recipe;
        internal Attempt? Attempt;
        internal UpgradeCall(CraftingRecipe recipe) { Recipe = recipe; }
    }
    [ThreadStatic] private static Attempt? current;
    [ThreadStatic] private static UpgradeCall? upgrade;

    // This marker is injected at the actual Craft call site, not in CanCraft.
    // Nested previews cannot falsely certify a skipped or rejected operation.
    private static void ObserveMaterials(bool allowed)
    {
        if (current != null) current.MaterialsVerified = allowed;
    }

    [HarmonyPatch(typeof(CraftingRecipe), nameof(CraftingRecipe.Craft), new[] { typeof(List<GameItem>) })]
    private static class RecipeAttempt
    {
        private static void Prefix(CraftingRecipe __instance, out Attempt __state)
        {
            __state = new Attempt(current); current = __state;
            if (upgrade != null && upgrade.Attempt == null && ReferenceEquals(upgrade.Recipe, __instance))
                upgrade.Attempt = __state;
        }
        private static Exception? Finalizer(Attempt? __state, Exception? __exception)
        {
            if (__state != null && ReferenceEquals(current, __state)) current = __state.Previous;
            return __exception; // Never turn a native/third-party failure into success.
        }
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var verify = AccessTools.DeclaredMethod(typeof(CraftingRecipe), "VerifyMaterials");
            var observe = AccessTools.DeclaredMethod(typeof(CollectionCraftingProtection), nameof(ObserveMaterials));
            var sites = 0;
            foreach (var instruction in instructions)
            {
                yield return instruction;
                if (!instruction.Calls(verify)) continue;
                yield return new CodeInstruction(OpCodes.Dup);
                yield return new CodeInstruction(OpCodes.Call, observe);
                sites++;
            }
            if (sites != 1) throw new InvalidOperationException("原生配方材料确认入口变化，停止接入。");
        }
    }

    private static bool TryCraftUpgrade(CraftingRecipe recipe, List<GameItem> items)
    {
        // Preserve original behavior outside the active Mod save session.
        if (!(NativeSaveHooks.Active?.Enabled == true)) { recipe.Craft(items); return true; }
        var previous = upgrade;
        var call = new UpgradeCall(recipe); upgrade = call;
        try
        {
            recipe.Craft(items);
            // A false verification returns before craftFunc or any consumption.
            // In particular, do not increment Base.currentUpgrade on an empty
            // return caused by our protection gate or a changed material plan.
            return call.Attempt?.MaterialsVerified == true;
        }
        finally { upgrade = previous; }
    }

    [HarmonyPatch(typeof(Base), nameof(Base.Upgrade))]
    private static class UpgradeCommit
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
        {
            var code = instructions.ToList();
            var craft = AccessTools.DeclaredMethod(typeof(CraftingRecipe), nameof(CraftingRecipe.Craft), new[] { typeof(List<GameItem>) });
            var replacement = AccessTools.DeclaredMethod(typeof(CollectionCraftingProtection), nameof(TryCraftUpgrade));
            var sites = code.Select((instruction, index) => (instruction, index)).Where(pair => pair.instruction.Calls(craft)).ToArray();
            if (sites.Length != 1 || sites[0].index + 1 >= code.Count || code[sites[0].index + 1].opcode != OpCodes.Pop ||
                code.Count == 0 || code[code.Count - 1].opcode != OpCodes.Ret || code.Any(instruction => instruction.blocks.Count != 0))
                throw new InvalidOperationException("原生基地升级提交结构变化，停止接入。");
            var done = generator.DefineLabel();
            code[code.Count - 1].labels.Add(done);
            var index = sites[0].index;
            code[index].opcode = OpCodes.Call; code[index].operand = replacement;
            code[index + 1].opcode = OpCodes.Brfalse; code[index + 1].operand = done;
            foreach (var instruction in code) yield return instruction;
        }
    }
}
