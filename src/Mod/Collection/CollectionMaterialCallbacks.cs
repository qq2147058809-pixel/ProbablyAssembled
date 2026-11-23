using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace PCExpansion;

// Native recipes have no prepare/commit API. Preserve their normal callbacks,
// but refuse explicitly installed foreign delegates before the first mutation.
// Native provenance is not an atomicity certificate: native callbacks can still
// call replaceable factories or methods patched by other Mods.
internal static class CollectionMaterialCallbacks
{
    private static readonly Assembly native = typeof(GameItem).Assembly;
    private static readonly FieldInfo customFilter = AccessTools.Field(typeof(CraftingCustomFilter), "funcFilter");
    [ThreadStatic] private static Scope? active;

    internal static bool NativeDelegate(Delegate? callback)
    {
        if (callback == null) return true;
        foreach (var part in callback.GetInvocationList())
            if (part.Method.Module.Assembly != native) return false;
        return true;
    }

    internal static bool RecipeAllowed(CraftingRecipe recipe)
    {
        if (!NativeDelegate(recipe.craftFunc)) return false;
        foreach (var group in new[] { recipe.requiredTools, recipe.requiredMaterials })
        {
            if (group == null) continue; // Invalid native inputs retain their native failure.
            foreach (var filter in group)
            {
                if (filter == null) continue;
                if (filter.GetType().Assembly != native || filter is CraftingCustomFilter &&
                    !NativeDelegate((Delegate?)customFilter.GetValue(filter))) return false;
            }
        }
        return true;
    }

    internal static bool MutationAllowed(GameItem item, bool destroy, bool validate = true, bool shapeChange = false)
    {
        if (item.GetType().Assembly != native) return false;
        if (destroy && !NativeDelegate(item.onSlotRemoveItemFunc)) return false;
        var inventory = item.parentInventory;
        if (inventory != null && (inventory.GetType().Assembly != native || destroy &&
            (!NativeDelegate(inventory.onSlotRemoveItemFunc) || !NativeDelegate(inventory.onSlotRemoveItemEndFunc) ||
             !NativeDelegate(inventory.onSlotRemoveItemLateFunc)))) return false;

        // SetAmount invokes Validate. Expel also validates containing items and
        // their shape/state; inspect the affected ancestor subtrees, not the
        // player's unrelated inventories. Do not invoke any of these delegates.
        var pending = new Stack<(GraphNodeStorage Node, bool Remove, bool Shape)>();
        var ancestors = new Stack<GraphNodeStorage>();
        var seen = new HashSet<UiReference>();
        if (validate || destroy && item.contentWindow != null) pending.Push((item, destroy, shapeChange));
        if (inventory != null && (destroy || shapeChange || item.parentItemSpriteModifierForItemFunc != null ||
            inventory.parentItemSpriteModifierForItemFunc != null)) ancestors.Push(inventory);
        while (ancestors.Count != 0)
        {
            var parent = ancestors.Pop();
            if (!seen.Add(parent.ReferenceKey())) continue;
            if (parent.GetType().Assembly != native) return false;
            if (parent is GameItem owner) pending.Push((owner, false, true));
            var parents = parent.parents;
            if (parents != null) foreach (var next in parents) if (next != null) ancestors.Push(next);
        }
        var inspected = new HashSet<(UiReference, bool, bool)>();
        while (pending.Count != 0)
        {
            var (node, remove, shape) = pending.Pop();
            if (!inspected.Add((node.ReferenceKey(), remove, shape))) continue;
            if (node.GetType().Assembly != native) return false;
            if (node is GameItem current &&
                (!NativeDelegate(current.getItemSpriteModifierForItemFunc) ||
                 !NativeDelegate(current.parentItemSpriteModifierForItemFunc) ||
                 shape && (!NativeDelegate(current.parentItemShapeModifierForItemFunc) ||
                           !NativeDelegate(current.parentItemStateModifierForItemFunc)) ||
                 remove && (!NativeDelegate(current.onSlotRemoveItemFunc) || current.parentInventory != null &&
                    (!NativeDelegate(current.parentInventory.onSlotRemoveItemFunc) ||
                     !NativeDelegate(current.parentInventory.onSlotRemoveItemEndFunc) ||
                     !NativeDelegate(current.parentInventory.onSlotRemoveItemLateFunc))))) return false;
            if (node is GameInventory slot &&
                (!NativeDelegate(slot.parentItemSpriteModifierForItemFunc) ||
                 shape && (!NativeDelegate(slot.parentItemShapeModifierForItemFunc) ||
                           !NativeDelegate(slot.parentItemStateModifierForItemFunc)) || remove &&
                 (!NativeDelegate(slot.onSlotRemoveItemFunc) || !NativeDelegate(slot.onSlotRemoveItemEndFunc) ||
                  !NativeDelegate(slot.onSlotRemoveItemLateFunc)))) return false;
            var children = node.children;
            if (children != null) foreach (var child in children) if (child != null) pending.Push((child, remove, shape));
        }
        return true;
    }

    private sealed class Scope : IDisposable
    {
        internal Scope() { active = this; }
        public void Dispose() { if (ReferenceEquals(active, this)) active = null; }
    }

    [HarmonyPatch(typeof(GraphUtils), nameof(GraphUtils.TryDestroyAll), new[] { typeof(List<GameItem>), typeof(int) })]
    private static class GraphScope
    {
        [HarmonyPriority(Priority.First + 1)]
        private static bool Prefix(int __1, ref int __result, out Scope? __state)
        {
            __state = null;
            if (!(NativeSaveHooks.Active?.Enabled == true)) return true;
            if (active != null) { __result = __1 > 0 ? __1 : 1; return false; }
            __state = new Scope(); return true;
        }
        private static Exception? Finalizer(Scope? __state, Exception? __exception)
        { __state?.Dispose(); return __exception; }
    }

    [HarmonyPatch(typeof(CraftingRecipe), nameof(CraftingRecipe.Craft), new[] { typeof(List<GameItem>) })]
    private static class RecipeScope
    {
        [HarmonyPriority(Priority.First + 1)]
        private static bool Prefix(CraftingRecipe __instance, ref List<GameItem> __result, out Scope? __state)
        {
            __state = null;
            if (!(NativeSaveHooks.Active?.Enabled == true)) return true;
            if (active != null || !RecipeAllowed(__instance)) { __result = new List<GameItem>(); return false; }
            __state = new Scope(); return true;
        }
        private static Exception? Finalizer(Scope? __state, Exception? __exception)
        { __state?.Dispose(); return __exception; }
    }

    [HarmonyPatch(typeof(CraftingRecipe), nameof(CraftingRecipe.CanCraft), new[] { typeof(List<GameItem>) })]
    private static class RecipePreview
    {
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(CraftingRecipe __instance, ref bool __result)
        {
            if (!(NativeSaveHooks.Active?.Enabled == true) || RecipeAllowed(__instance)) return true;
            __result = false; return false;
        }
    }
}
