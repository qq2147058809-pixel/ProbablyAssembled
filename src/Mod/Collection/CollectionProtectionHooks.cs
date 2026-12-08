using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace PCExpansion;

// Native destructive entry points share collection policy and exact candidate exemptions.
internal static class CollectionProtectionHooks
{
    private static bool Protected(GameItem? root) =>
        NativeSaveHooks.Active?.Enabled == true && root != null && CollectionProtection.ProtectedNative(root);

    private static bool HasReservedContents(GameItem? root) =>
        NativeSaveHooks.Active?.Enabled == true && root != null && CollectionProtection.ProtectedDisposition(root);

    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.SellItem), new[] { typeof(GameItem) })]
    private static class SaleCommit
    { [HarmonyPriority(Priority.First)] private static bool Prefix(GameItem __0) => !HasReservedContents(__0); }
    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.CanSellThisItem), new[] { typeof(GameItem), typeof(bool) })]
    private static class SaleEligibility
    { private static bool Prefix(GameItem __0, ref bool __result) { if (!HasReservedContents(__0)) return true; __result = false; return false; } }
    [HarmonyPatch(typeof(VendingMachineHelper), nameof(VendingMachineHelper.CheckEligibleItem), new[] { typeof(GameItem), typeof(List<GameItem>) })]
    private static class VendingEligibility
    {
        private static void Postfix(List<GameItem> __result)
        {
            if (NativeSaveHooks.Active?.Enabled == true)
                __result.RemoveAll(CollectionProtection.ProtectedDisposition);
        }
    }
    [HarmonyPatch(typeof(StoreRequest), nameof(StoreRequest.CanThisItemFillRequest), new[] { typeof(GameItem) })]
    private static class RequestCommit
    { private static bool Prefix(GameItem __0, ref bool __result) { if (!HasReservedContents(__0)) return true; __result = false; return false; } }
    // A click receives only the decision of its own direct AcceptBarter call.
    // Consume the observer at entry, before any other native callbacks can re-enter.
    [ThreadStatic] private static Action<bool>? barterDecision;
    internal static bool AcceptBarterForClick(PlayerStore store)
    {
        var previous = barterDecision;
        var allowed = true;
        barterDecision = result => allowed = result;
        try { store.AcceptBarter(); return allowed; }
        finally { barterDecision = previous; }
    }

    [HarmonyPatch(typeof(NegociationUIManager), nameof(NegociationUIManager.OnOfferAcceptClick))]
    private static class BarterFeedback
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
        {
            var accept = AccessTools.DeclaredMethod(typeof(PlayerStore), nameof(PlayerStore.AcceptBarter), Type.EmptyTypes);
            foreach (var instruction in instructions)
            {
                if (!instruction.Calls(accept)) { yield return instruction; continue; }
                var proceed = generator.DefineLabel();
                yield return CodeInstruction.Call(typeof(CollectionProtectionHooks), nameof(AcceptBarterForClick))
                    .MoveLabelsFrom(instruction).MoveBlocksFrom(instruction);
                yield return new CodeInstruction(OpCodes.Brtrue, proceed);
                yield return new CodeInstruction(OpCodes.Ret);
                yield return new CodeInstruction(OpCodes.Nop).WithLabels(proceed);
            }
        }
    }
    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.AcceptBarter))]
    private static class BarterCommit
    {
        [HarmonyPriority(Priority.First)]
        private static bool Prefix()
        {
            var report = barterDecision;
            barterDecision = null;
            var allowed = true;
            if (NativeSaveHooks.Active?.Enabled == true)
            {
                var entry = EmporiumEntry.Instance;
                allowed = entry != null && !Any(entry.frontInvinvElement) && !Any(entry.backInvinvElement);
            }
            report?.Invoke(allowed);
            return allowed;
        }
        private static bool Any(GameInventory inventory) => inventory != null && inventory.childItems.Any(item => GeneralHelper.IsItemOwned(item) && HasReservedContents(item));
    }
    [HarmonyPatch]
    private static class NativeRepairEligibility
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.DeclaredMethod(typeof(GameItem), nameof(GameItem.MayTarget), new[] { typeof(GameItem) });
            yield return AccessTools.DeclaredMethod(typeof(GameItem), nameof(GameItem.CanTarget), new[] { typeof(GameItem) });
        }
        // Native rejection needs no custody traversal. Actual Target/Behaviour
        // commits below still recheck before an item can be consumed.
        [HarmonyPriority(Priority.Last)]
        private static void Postfix(GameItem __instance, GameItem __0, ref bool __result)
        { if (__result && (Protected(__instance) || Protected(__0))) __result = false; }
    }
    [HarmonyPatch(typeof(GameItem), nameof(GameItem.Target), new[] { typeof(GameItem) })]
    private static class NativeTargetCommit
    { [HarmonyPriority(Priority.First)] private static bool Prefix(GameItem __instance, GameItem __0) => !Protected(__instance) && !Protected(__0); }
    [HarmonyPatch(typeof(ItemBehaviourManager), nameof(ItemBehaviourManager.Target), new[] { typeof(GameItem), typeof(GameItem) })]
    private static class NativeBehaviourCommit
    { [HarmonyPriority(Priority.First)] private static bool Prefix(GameItem __0, GameItem __1) => !Protected(__0) && !Protected(__1); }
    [HarmonyPatch(typeof(GraphUtils), nameof(GraphUtils.TryDestroyAll), new[] { typeof(List<GameItem>), typeof(int) })]
    private static class MaterialCommit
    {
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(List<GameItem> __0, int __1, ref int __result)
        {
            if (!(NativeSaveHooks.Active?.Enabled == true) || __0 == null) return true;
            var remaining = __1;
            // GraphUtils.TryDestroyAll visits the original list in order. A zero
            // stack is still visited/destroyed; the positive request stops only
            // after subtracting that stack. Never inspect an unvisited tail or
            // select a different, unprotected material in its place.
            foreach (var item in __0)
            {
                if (item == null || Protected(item))
                {
                    // The native return value is the unconsumed request. For
                    // all-mode there is no positive request, so use a nonzero
                    // refusal sentinel without summing possibly invalid stacks.
                    __result = __1 > 0 ? __1 : 1;
                    return false;
                }
                if (__1 <= 0) continue; // Native all-mode destroys every entry.
                remaining = unchecked(remaining - Math.Min(remaining, item.unitCount));
                if (remaining <= 0) break;
            }
            return true;
        }
    }
    private static GalleryCustody.TrashArea Area(GameInventory? inventory) =>
        NativeSaveHooks.Active?.Enabled == true ? GalleryCustody.Area(inventory) : GalleryCustody.TrashArea.Outside;

    private static bool BayContentsProtected(GameItem item)
    {
        if (GalleryCustody.NestedBay) return false;
        var children = GraphUtils.FindChildrenType<GameItem>(item);
        return item.identifier == GalleryCustody.SmugglerBay ? children.Any(BayContentsProtected) :
            children.Any(CollectionProtection.ProtectedDisposition);
    }

    private static bool Refuses(GalleryCustody.TrashArea area, GameItem item, bool preview = false) =>
        area == GalleryCustody.TrashArea.Discard && CollectionProtection.ProtectedTrash(item, preview: preview) ||
        area == GalleryCustody.TrashArea.Bay && BayContentsProtected(item);
    // Only the two native save-graph insertions can replay a saved position.
    // Consume the exact pair at entry so nested admission callbacks still use normal policy.
    [ThreadStatic] private static GameInventory? replayInventory;
    [ThreadStatic] private static GameItem? replayItem;

    private static bool AcceptSavedItem(GameInventory inventory, GameItem item)
    {
        var previousInventory = replayInventory;
        var previousItem = replayItem;
        replayInventory = inventory;
        replayItem = item;
        try { return inventory.UncheckedAccept(item); }
        finally { replayInventory = previousInventory; replayItem = previousItem; }
    }

    [HarmonyPatch]
    private static class SavedPlacement
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.DeclaredMethod(typeof(SaveManager), "DecodeNodesInternal", new[] { typeof(List<SaveItemNode>) });
        }
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
            Transpilers.MethodReplacer(instructions,
                AccessTools.DeclaredMethod(typeof(GameInventory), nameof(GameInventory.UncheckedAccept), new[] { typeof(GameItem) }),
                AccessTools.DeclaredMethod(typeof(CollectionProtectionHooks), nameof(AcceptSavedItem)));
    }

    // DecodeNodesInternal gets both operands from serialized links. DecodeSaveItem instead
    // enumerates a mutable inventory after onLoaded, so it needs its own per-invocation proof.
    private sealed class SavedTrash
    {
        private readonly GameInventory target;
        private readonly object session;
        private readonly HashSet<UiReference> roots = new();
        private readonly Dictionary<UiReference, (GameInventory? Parent, int Id)> decoded = new();

        internal SavedTrash(List<SaveItemNode> nodes, GameItem wrapper, GameInventory target, object session)
        {
            this.target = target;
            this.session = session;
            var staged = wrapper.contentWindow?.child as GameInventory;
            if (staged == null || nodes.Count == 0 || !ReferenceEquals(nodes[0].tempLink, wrapper)) return;
            var savedChildren = nodes[0].childItems.ToHashSet();
            foreach (var node in nodes)
            {
                var item = node.tempLink;
                if (item == null || item.identifier != node.identifier || item.uniqueId != node.uniqueId) continue;
                decoded[item.ReferenceKey()] = (item.parentInventory, item.uniqueId);
                if (savedChildren.Contains(node.uuid) && WorkroomStorage.Contains(staged, item)) roots.Add(item.ReferenceKey());
            }
        }

        internal bool Take(GameInventory destination, GameItem item)
        {
            if (!ReferenceEquals(destination, target) || !ReferenceEquals(target, EmporiumEntry.Instance?.trashcan?.contentWindow?.child) ||
                !ReferenceEquals(session, NativeSaveHooks.Active?.SessionToken) || !roots.Remove(item.ReferenceKey()) ||
                item.parentInventory != null || decoded[item.ReferenceKey()].Id != item.uniqueId) return false;
            // A saved container can itself acquire foreign contents in an onLoaded callback.
            return !GraphUtils.FindAllChildrenType<GameItem>(item, child =>
                !decoded.TryGetValue(child.ReferenceKey(), out var saved) || saved.Id != child.uniqueId ||
                !ReferenceEquals(saved.Parent, child.parentInventory)).Any();
        }
    }

    private static GameItem DecodeForPlacement(List<SaveItemNode> nodes, GameInventory target, out SavedTrash? saved)
    {
        var installed = EmporiumEntry.Instance?.trashcan;
        var session = NativeSaveHooks.Active?.SessionToken;
        var eligible = session != null && target != null && ReferenceEquals(target, installed?.contentWindow?.child);
        var wrapper = SaveManager.DecodeNodes(nodes);
        saved = eligible && wrapper != null && wrapper.identifier == installed!.identifier &&
            ReferenceEquals(installed, EmporiumEntry.Instance?.trashcan) && ReferenceEquals(session, NativeSaveHooks.Active?.SessionToken)
            ? new SavedTrash(nodes, wrapper, target!, session!) : null;
        return wrapper!;
    }

    private static bool PlaceDecoded(GameInventory target, GameItem item, SavedTrash? saved) =>
        saved?.Take(target, item) == true ? AcceptSavedItem(target, item) : target.UncheckedAccept(item);

    [HarmonyPatch]
    private static class StorePlacement
    {
        private static readonly MethodInfo store = AccessTools.DeclaredMethod(typeof(PlayerStore), nameof(PlayerStore.DecodeSaveItem),
            new[] { typeof(string), typeof(GameInventory) });
        private static readonly MethodInfo accept = AccessTools.DeclaredMethod(typeof(GameInventory), nameof(GameInventory.UncheckedAccept), new[] { typeof(GameItem) });
        private static readonly MethodInfo? guard = typeof(PlayerStore).GetMethod("GuardedItemLoadStep", BindingFlags.NonPublic | BindingFlags.Static,
            null, new[] { typeof(GameItem), typeof(string), typeof(Action) }, null);
        private static readonly Action<GameItem, string, Action>? nativeGuard =
            (Action<GameItem, string, Action>?)guard?.CreateDelegate(typeof(Action<GameItem, string, Action>));
        private static readonly MethodInfo? placement = guard == null ? null : PatchProcessor.GetOriginalInstructions(store)
            .Where(i => i.opcode == OpCodes.Ldftn).Select(i => i.operand).OfType<MethodInfo>()
            .Single(m => m.DeclaringType?.DeclaringType == typeof(PlayerStore) &&
                PatchProcessor.GetOriginalInstructions(m).Any(i => i.Calls(accept)));

        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return store;
            if (placement != null) yield return placement;
        }

        // REV16 expels and admits the child inside a guarded Action. Bind its receiver
        // only during the native synchronous dispatch, including nested loads and exceptions.
        [ThreadStatic] private static (object? Receiver, SavedTrash? Proof) active;
        private static void RunPlacement(GameItem item, string step, Action action, SavedTrash? saved)
        {
            var previous = active;
            active = (action.Target, saved);
            try { nativeGuard!(item, step, action); }
            finally { active = previous; }
        }

        private static bool PlaceGuarded(GameInventory target, GameItem item, object receiver) =>
            PlaceDecoded(target, item, ReferenceEquals(receiver, active.Receiver) ? active.Proof : null);

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, ILGenerator generator, MethodBase original)
        {
            var source = instructions.ToList();
            var result = new List<CodeInstruction>();
            if (original == placement)
            {
                foreach (var instruction in source.Select(op => new CodeInstruction(op)))
                {
                    if (!instruction.Calls(accept)) { result.Add(instruction); continue; }
                    result.Add(new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(instruction).MoveBlocksFrom(instruction));
                    result.Add(CodeInstruction.Call(typeof(StorePlacement), nameof(PlaceGuarded)));
                }
                return result;
            }
            var saved = generator.DeclareLocal(typeof(SavedTrash));
            var decode = AccessTools.DeclaredMethod(typeof(SaveManager), nameof(SaveManager.DecodeNodes), new[] { typeof(List<SaveItemNode>) });
            var code = source.Select(op => new CodeInstruction(op)).ToList();
            var placements = 0;
            for (var index = 0; index < code.Count; index++)
            {
                var instruction = code[index];
                if (instruction.Calls(decode))
                {
                    result.Add(new CodeInstruction(OpCodes.Ldarg_2).MoveLabelsFrom(instruction).MoveBlocksFrom(instruction));
                    result.Add(new CodeInstruction(OpCodes.Ldloca, saved));
                    result.Add(CodeInstruction.Call(typeof(CollectionProtectionHooks), nameof(DecodeForPlacement)));
                }
                else if (instruction.Calls(accept))
                {
                    placements++;
                    result.Add(new CodeInstruction(OpCodes.Ldloc, saved).MoveLabelsFrom(instruction).MoveBlocksFrom(instruction));
                    result.Add(CodeInstruction.Call(typeof(CollectionProtectionHooks), nameof(PlaceDecoded)));
                }
                else if (placement != null && instruction.Calls(guard!) && index >= 2 &&
                    code[index - 1].opcode == OpCodes.Newobj && code[index - 1].operand is ConstructorInfo ctor && ctor.DeclaringType == typeof(Action) &&
                    code[index - 2].opcode == OpCodes.Ldftn && Equals(code[index - 2].operand, placement))
                {
                    placements++;
                    result.Add(new CodeInstruction(OpCodes.Ldloc, saved).MoveLabelsFrom(instruction).MoveBlocksFrom(instruction));
                    result.Add(CodeInstruction.Call(typeof(StorePlacement), nameof(RunPlacement)));
                }
                else result.Add(instruction);
            }
            if (placements != 1) return PatchCompatibility.Keep(source, "saved trash placement");
            return result;
        }
    }
    [HarmonyPatch]
    private static class TrashAdmission
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.DeclaredMethod(typeof(GameGridInventory), nameof(GameGridInventory.UncheckedAccept), new[] { typeof(GameItem) });
            yield return AccessTools.DeclaredMethod(typeof(GameSlotInventory), nameof(GameSlotInventory.UncheckedAccept), new[] { typeof(GameItem) });
        }
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(GameInventory __instance, GameItem __0, ref bool __result)
        {
            if (ReferenceEquals(replayItem, __0) && ReferenceEquals(replayInventory, __instance))
            {
                replayItem = null;
                replayInventory = null;
                return true;
            }
            if (__0 == null || !Refuses(Area(__instance), __0)) return true;
            __result = false;
            return false;
        }
    }
    // This native path expels the whole selection before admitting any of it. Every survivor
    // must therefore be outside the moving group before the native loop takes custody.
    [HarmonyPatch(typeof(ItemMultiSelectHandler), "CommitPrecisePlacement", new[] { typeof(GameInventory), typeof(int), typeof(int) })]
    private static class PreciseTrashTransfer
    {
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(ItemMultiSelectHandler __instance, GameInventory __0) =>
            CanPlaceTrashGroup(__0, __instance.Native().selectedItems, preview: false);
    }

    internal static bool CanPlaceTrashGroup(GameInventory? target, IEnumerable<GameItemElement> selection, bool preview = true)
    {
        var area = Area(target);
        if (area == GalleryCustody.TrashArea.Outside) return true;
        var group = selection.Where(item => item != null && !item.IsDestroyed());
        return area == GalleryCustody.TrashArea.Bay ? !group.Any(BayContentsProtected) :
            CollectionProtection.CanDiscardGroup(group.ToArray(), preview);
    }

    // Drag, container-hover and rotation refresh read the native transfer count
    // to paint their ghost. Keep the slot and its real transfer count intact.
    internal static int PreviewTransferCount(SlotMarker marker) =>
        marker.numTransfer > 0 && marker.item != null && Refuses(Area(marker.inventory), marker.item, preview: true)
            ? 0 : marker.numTransfer;

    [HarmonyPatch]
    private static class SingleTrashPreview
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.DeclaredMethod(typeof(ItemMouseDragHandler), "Drag", new[] { typeof(UnityEngine.Vector3) });
            yield return AccessTools.DeclaredMethod(typeof(ItemMouseDragHandler), "RefreshDragHighlight", Type.EmptyTypes);
        }
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var count = AccessTools.Field(typeof(SlotMarker), nameof(SlotMarker.numTransfer));
            foreach (var instruction in instructions)
                yield return instruction.opcode == OpCodes.Ldfld && Equals(instruction.operand, count)
                    ? CodeInstruction.Call(typeof(CollectionProtectionHooks), nameof(PreviewTransferCount))
                        .MoveLabelsFrom(instruction).MoveBlocksFrom(instruction)
                    : instruction;
        }
    }

    [HarmonyPatch]
    private static class PreviewInventoryChange
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            // Both native grid and slot transfers link/unlink GameItem. Relinking
            // a container window or inventory can also expose a whole new subtree.
            yield return AccessTools.DeclaredMethod(typeof(GameItem), "AddParent", new[] { typeof(GraphNodeStorage) });
            yield return AccessTools.DeclaredMethod(typeof(GameItem), "RemoveParent", new[] { typeof(GraphNodeStorage) });
            yield return AccessTools.DeclaredMethod(typeof(GameGridInventory), "AddParent", new[] { typeof(GraphNodeStorage) });
            yield return AccessTools.DeclaredMethod(typeof(GameGridInventory), "RemoveParent", new[] { typeof(GraphNodeStorage) });
            yield return AccessTools.DeclaredMethod(typeof(GameSlotInventory), "AddParent", new[] { typeof(GraphNodeStorage) });
            yield return AccessTools.DeclaredMethod(typeof(GameSlotInventory), "RemoveParent", new[] { typeof(GraphNodeStorage) });
            yield return AccessTools.DeclaredMethod(typeof(PixelWindow), "AddParent", new[] { typeof(GraphNodeStorage) });
            yield return AccessTools.DeclaredMethod(typeof(PixelWindow), "RemoveParent", new[] { typeof(GraphNodeStorage) });
            yield return AccessTools.PropertySetter(typeof(GameItem), nameof(GameItem.identifier));
            yield return AccessTools.DeclaredMethod(typeof(GeneralHelper), nameof(GeneralHelper.SetItemOwned),
                new[] { typeof(GameItem), typeof(bool) });
            // A cancelled or completed drag releases references even if no item moved.
            yield return AccessTools.DeclaredMethod(typeof(ItemMouseDragHandler), "AbortDrag", Type.EmptyTypes);
            yield return AccessTools.DeclaredMethod(typeof(ItemMouseDragHandler), "EndDrag", new[] { typeof(bool) });
            yield return AccessTools.DeclaredMethod(typeof(ItemMultiSelectHandler), "EndGroupDrag", Type.EmptyTypes);
            yield return AccessTools.DeclaredMethod(typeof(ItemMultiSelectHandler), "ClearSelection", Type.EmptyTypes);
        }
        private static void Prefix() => GalleryCustody.InvalidatePreview();
        private static void Postfix() => GalleryCustody.InvalidatePreview();
    }

    [HarmonyPatch(typeof(SlotMarker), nameof(SlotMarker.TryAcceptOnce), new[] { typeof(int) })]
    private static class TrashTransfer
    {
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(SlotMarker __instance, ref int __result)
        { if (__instance.item == null || !Refuses(Area(__instance.inventory), __instance.item)) return true; __result = 0; return false; }
    }
    [HarmonyPatch(typeof(GameItemElement), nameof(GameItemElement.Destroy), new Type[] { })]
    private static class DestroyCommit
    {
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(GameItemElement __instance) => NativeItemCodec.CandidateDestroyAllowed(__instance) ||
            CollectionProtection.CandidateDestroyAllowed(__instance) ||
            NativeSaveHooks.Active?.Enabled != true || !CollectionProtection.ProtectedDestruction(__instance) || AyeShopStock.IsUnownedHatOffer(__instance) ||
            CollectionBusinessRuntime.IsUnownedDoctorStock(__instance);
    }
}
