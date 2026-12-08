using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Events;

namespace PCExpansion;

internal static class PatchCompatibility
{
    private static readonly HashSet<string> reported = new();

    internal static List<CodeInstruction> Keep(List<CodeInstruction> instructions, string feature)
    {
        lock (reported)
        {
            if (reported.Add(feature))
                Console.WriteLine("[PCExpansion] Using existing method body: " + feature);
        }
        return instructions;
    }
}

// Reference identity is retained, including for ordinary managed inventory and
// player objects. Hash codes are only dictionary buckets, never identity proofs.
internal readonly struct UiReference : IEquatable<UiReference>
{
    private readonly object? value;
    internal UiReference(object? value) { this.value = value; }
    internal static UiReference Zero => default;
    internal object? Value => value;
    public bool Equals(UiReference other) => ReferenceEquals(value, other.value);
    public override bool Equals(object? other) => other is UiReference key && Equals(key);
    public override int GetHashCode() => value == null ? 0 : RuntimeHelpers.GetHashCode(value);
    public static bool operator ==(UiReference left, UiReference right) => left.Equals(right);
    public static bool operator !=(UiReference left, UiReference right) => !left.Equals(right);
}

internal static class NativeGameAccess
{
    internal static UiReference ReferenceKey(this object? value) => new UiReference(value);
    internal static T? As<T>(this object? value) where T : class => value as T;
    internal static long Clock => (long)(Stopwatch.GetTimestamp() * (1000d / Stopwatch.Frequency));
    internal static bool IsAlive(UnityEngine.Object? value) => value != null;
    internal static PlayerStore? ExistingStore => PlayerStore.IsInstanceExist() ? PlayerStore.Instance : null;
    internal static UnityAction Action(System.Action operation) => () => operation();
    internal static UnityAction<T> Action<T>(System.Action<T> operation) => value => operation(value);

    private static readonly AccessTools.FieldRef<UIDragHandler> currentUiDragger =
        AccessTools.StaticFieldRefAccess<UIDragHandler>(RequiredField(AccessTools.DeclaredField(typeof(UIDragHandler), "currentDragger"), "currentDragger"));
    private static readonly FieldInfo hoverColor = RequiredField(AccessTools.DeclaredField(typeof(Interactable), "HOVER_COLOR"), "HOVER_COLOR");
    static NativeGameAccess()
    {
        if (!hoverColor.IsStatic || hoverColor.FieldType != typeof(Color))
            throw new InvalidOperationException("正式工作间字段签名变化：Interactable.HOVER_COLOR");
    }
    internal static UIDragHandler CurrentUiDragger => currentUiDragger();
    internal static Color HoverColor => (Color)hoverColor.GetValue(null)!;

    internal static void ValidateBindings()
    {
        foreach (var type in typeof(NativeGameAccess).GetNestedTypes(BindingFlags.NonPublic))
            if (type.Name.EndsWith("Access", StringComparison.Ordinal))
                RuntimeHelpers.RunClassConstructor(type.TypeHandle);
    }

    private static FieldInfo RequiredField(FieldInfo? field, string name) =>
        field ?? throw new MissingFieldException(name);
    private static AccessTools.FieldRef<T, TValue> Field<T, TValue>(FieldInfo? binding, string name) where T : class
    {
        var field = RequiredField(binding, name);
        if (field.IsStatic || field.FieldType != typeof(TValue))
            throw new InvalidOperationException("正式工作间字段签名变化：" + typeof(T).FullName + "." + name);
        return AccessTools.FieldRefAccess<T, TValue>(field);
    }

    internal static PlayerStoreAccess Native(this PlayerStore value) => new PlayerStoreAccess(value);
    internal readonly struct PlayerStoreAccess
    {
        private readonly PlayerStore owner;
        internal PlayerStoreAccess(PlayerStore value) { owner = value; }
        private static readonly AccessTools.FieldRef<PlayerStore, GameGridInventory> gridInvField = Field<PlayerStore, GameGridInventory>(AccessTools.DeclaredField(typeof(PlayerStore), "gridInv"), "gridInv");
        internal ref GameGridInventory gridInv => ref gridInvField(owner);
    }
    internal static MapUIManagerAccess Native(this MapUIManager value) => new MapUIManagerAccess(value);
    internal readonly struct MapUIManagerAccess
    {
        private readonly MapUIManager owner;
        internal MapUIManagerAccess(MapUIManager value) { owner = value; }
        private static readonly AccessTools.FieldRef<MapUIManager, System.Boolean> inTransitField = Field<MapUIManager, System.Boolean>(AccessTools.DeclaredField(typeof(MapUIManager), "inTransit"), "inTransit");
        internal ref System.Boolean inTransit => ref inTransitField(owner);
    }
    internal static InteractableAccess Native(this Interactable value) => new InteractableAccess(value);
    internal readonly struct InteractableAccess
    {
        private readonly Interactable owner;
        internal InteractableAccess(Interactable value) { owner = value; }
        private static readonly AccessTools.FieldRef<Interactable, EPOOutline.Outlinable> outlinableField = Field<Interactable, EPOOutline.Outlinable>(AccessTools.DeclaredField(typeof(Interactable), "outlinable"), "outlinable");
        internal ref EPOOutline.Outlinable outlinable => ref outlinableField(owner);
        private static readonly AccessTools.FieldRef<Interactable, System.Boolean> isPointerOverField = Field<Interactable, System.Boolean>(AccessTools.DeclaredField(typeof(Interactable), "isPointerOver"), "isPointerOver");
        internal ref System.Boolean isPointerOver => ref isPointerOverField(owner);
    }
    internal static GameGridInventoryAccess Native(this GameGridInventory value) => new GameGridInventoryAccess(value);
    internal readonly struct GameGridInventoryAccess
    {
        private readonly GameGridInventory owner;
        internal GameGridInventoryAccess(GameGridInventory value) { owner = value; }
        private static readonly AccessTools.FieldRef<GameGridInventory, TreeNodeRender> backgroundField = Field<GameGridInventory, TreeNodeRender>(AccessTools.DeclaredField(typeof(GameGridInventory), "background"), "background");
        internal ref TreeNodeRender background => ref backgroundField(owner);
        private static readonly AccessTools.FieldRef<GameGridInventory, System.Collections.Generic.List<TreeNodeRender>> highlightSquaresField = Field<GameGridInventory, System.Collections.Generic.List<TreeNodeRender>>(AccessTools.DeclaredField(typeof(GameGridInventory), "highlightSquares"), "highlightSquares");
        internal ref System.Collections.Generic.List<TreeNodeRender> highlightSquares => ref highlightSquaresField(owner);
    }
    internal static GameGridScrollableInventoryAccess Native(this GameGridScrollableInventory value) => new GameGridScrollableInventoryAccess(value);
    internal readonly struct GameGridScrollableInventoryAccess
    {
        private readonly GameGridScrollableInventory owner;
        internal GameGridScrollableInventoryAccess(GameGridScrollableInventory value) { owner = value; }
        private static readonly AccessTools.FieldRef<GameGridScrollableInventory, TreeNodeRender> backgroundField = Field<GameGridScrollableInventory, TreeNodeRender>(AccessTools.DeclaredField(typeof(GameGridScrollableInventory), "background"), "background");
        internal ref TreeNodeRender background => ref backgroundField(owner);
        private static readonly AccessTools.FieldRef<GameGridScrollableInventory, System.Collections.Generic.List<TreeNodeRender>> highlightSquaresField = Field<GameGridScrollableInventory, System.Collections.Generic.List<TreeNodeRender>>(AccessTools.DeclaredField(typeof(GameGridScrollableInventory), "highlightSquares"), "highlightSquares");
        internal ref System.Collections.Generic.List<TreeNodeRender> highlightSquares => ref highlightSquaresField(owner);
    }
    internal static InputActionManagerAccess Native(this InputActionManager value) => new InputActionManagerAccess(value);
    internal readonly struct InputActionManagerAccess
    {
        private readonly InputActionManager owner;
        internal InputActionManagerAccess(InputActionManager value) { owner = value; }
        private static readonly AccessTools.FieldRef<InputActionManager, System.Collections.Generic.ISet<UnityEngine.KeyCode>> tempKeysPressedField = Field<InputActionManager, System.Collections.Generic.ISet<UnityEngine.KeyCode>>(AccessTools.DeclaredField(typeof(InputActionManager), "tempKeysPressed"), "tempKeysPressed");
        internal ref System.Collections.Generic.ISet<UnityEngine.KeyCode> tempKeysPressed => ref tempKeysPressedField(owner);
    }
    internal static PixelWindowAccess Native(this PixelWindow value) => new PixelWindowAccess(value);
    internal readonly struct PixelWindowAccess
    {
        private readonly PixelWindow owner;
        internal PixelWindowAccess(PixelWindow value) { owner = value; }
        private static readonly AccessTools.FieldRef<PixelWindow, TreeNodeRender> backgroundField = Field<PixelWindow, TreeNodeRender>(AccessTools.DeclaredField(typeof(PixelWindow), "background"), "background");
        internal ref TreeNodeRender background => ref backgroundField(owner);
    }
    internal static ItemMouseDragHandlerAccess Native(this ItemMouseDragHandler value) => new ItemMouseDragHandlerAccess(value);
    internal readonly struct ItemMouseDragHandlerAccess
    {
        private readonly ItemMouseDragHandler owner;
        internal ItemMouseDragHandlerAccess(ItemMouseDragHandler value) { owner = value; }
        private static readonly AccessTools.FieldRef<ItemMouseDragHandler, GameItemElement> currentItemField = Field<ItemMouseDragHandler, GameItemElement>(AccessTools.DeclaredField(typeof(ItemMouseDragHandler), "currentItem"), "currentItem");
        internal ref GameItemElement currentItem => ref currentItemField(owner);
        private static readonly AccessTools.FieldRef<ItemMouseDragHandler, UnityEngine.KeyCode> lastMouseClickedKeyField = Field<ItemMouseDragHandler, UnityEngine.KeyCode>(AccessTools.DeclaredField(typeof(ItemMouseDragHandler), "lastMouseClickedKey"), "lastMouseClickedKey");
        internal ref UnityEngine.KeyCode lastMouseClickedKey => ref lastMouseClickedKeyField(owner);
        private static readonly AccessTools.FieldRef<ItemMouseDragHandler, System.Boolean> isDraggingField = Field<ItemMouseDragHandler, System.Boolean>(AccessTools.DeclaredField(typeof(ItemMouseDragHandler), "isDragging"), "isDragging");
        internal ref System.Boolean isDragging => ref isDraggingField(owner);
        private static readonly AccessTools.FieldRef<ItemMouseDragHandler, GameItem> lastItemField = Field<ItemMouseDragHandler, GameItem>(AccessTools.DeclaredField(typeof(ItemMouseDragHandler), "lastItem"), "lastItem");
        internal ref GameItem lastItem => ref lastItemField(owner);
        private static readonly AccessTools.FieldRef<ItemMouseDragHandler, GameInventory> lastInventoryField = Field<ItemMouseDragHandler, GameInventory>(AccessTools.DeclaredField(typeof(ItemMouseDragHandler), "lastInventory"), "lastInventory");
        internal ref GameInventory lastInventory => ref lastInventoryField(owner);
        private static readonly AccessTools.FieldRef<ItemMouseDragHandler, SlotMarker> lastSlotField = Field<ItemMouseDragHandler, SlotMarker>(AccessTools.DeclaredField(typeof(ItemMouseDragHandler), "lastSlot"), "lastSlot");
        internal ref SlotMarker lastSlot => ref lastSlotField(owner);
        private static readonly AccessTools.FieldRef<ItemMouseDragHandler, HighlightManager> highlightManagerField = Field<ItemMouseDragHandler, HighlightManager>(AccessTools.DeclaredField(typeof(ItemMouseDragHandler), "highlightManager"), "highlightManager");
        internal ref HighlightManager highlightManager => ref highlightManagerField(owner);
        private static readonly System.Action<ItemMouseDragHandler> OnEventResetCall = (System.Action<ItemMouseDragHandler>)(AccessTools.DeclaredMethod(typeof(ItemMouseDragHandler), "OnEventReset", Type.EmptyTypes) ?? throw new MissingMethodException("ItemMouseDragHandler.OnEventReset")).CreateDelegate(typeof(System.Action<ItemMouseDragHandler>));
        internal void OnEventReset() => OnEventResetCall(owner);
        private static readonly System.Action<ItemMouseDragHandler> AbortDragCall = (System.Action<ItemMouseDragHandler>)(AccessTools.DeclaredMethod(typeof(ItemMouseDragHandler), "AbortDrag", Type.EmptyTypes) ?? throw new MissingMethodException("ItemMouseDragHandler.AbortDrag")).CreateDelegate(typeof(System.Action<ItemMouseDragHandler>));
        internal void AbortDrag() => AbortDragCall(owner);
    }
    internal static ItemMultiSelectHandlerAccess Native(this ItemMultiSelectHandler value) => new ItemMultiSelectHandlerAccess(value);
    internal readonly struct ItemMultiSelectHandlerAccess
    {
        private readonly ItemMultiSelectHandler owner;
        internal ItemMultiSelectHandlerAccess(ItemMultiSelectHandler value) { owner = value; }
        private static readonly FieldInfo stateField = RequiredField(AccessTools.DeclaredField(typeof(ItemMultiSelectHandler), "state"), "state");
        internal int state => Convert.ToInt32(stateField.GetValue(owner));
        private static readonly Func<ItemMultiSelectHandler, bool> bandReset = BindBandReset();
        internal bool BandReset => bandReset(owner);
        private static Func<ItemMultiSelectHandler, bool> BindBandReset()
        {
            var type = typeof(ItemMultiSelectHandler);
            if (AccessTools.DeclaredField(type, "bandInventories") is FieldInfo inventoriesField)
            {
                var inventories = Field<ItemMultiSelectHandler, List<GameInventory>>(inventoriesField, "bandInventories");
                var visibility = Field<ItemMultiSelectHandler, Dictionary<GameItemElement, (Vector2, bool)>>(
                    AccessTools.DeclaredField(type, "bandVisibility"), "bandVisibility");
                return handler => inventories(handler) is { Count: 0 } && visibility(handler) is { Count: 0 };
            }

            var inventory = Field<ItemMultiSelectHandler, GameInventory>(AccessTools.DeclaredField(type, "bandInventory"), "bandInventory");
            if (AccessTools.DeclaredField(type, "bandLocksOnTouch") is FieldInfo touch)
            {
                var locked = Field<ItemMultiSelectHandler, bool>(touch, "bandLocksOnTouch");
                return handler => !locked(handler) && inventory(handler) == null;
            }
            // REV13 resets a window reference instead of the touch lock.
            var window = Field<ItemMultiSelectHandler, PixelWindow>(AccessTools.DeclaredField(type, "bandWindow"), "bandWindow");
            return handler => window(handler) == null && inventory(handler) == null;
        }
        private static readonly AccessTools.FieldRef<ItemMultiSelectHandler, System.Collections.Generic.List<GameItemElement>> selectedItemsField = Field<ItemMultiSelectHandler, System.Collections.Generic.List<GameItemElement>>(AccessTools.DeclaredField(typeof(ItemMultiSelectHandler), "selectedItems"), "selectedItems");
        internal ref System.Collections.Generic.List<GameItemElement> selectedItems => ref selectedItemsField(owner);
        private static readonly AccessTools.FieldRef<ItemMultiSelectHandler, System.Collections.Generic.Dictionary<GameItemElement,UnityEngine.Vector2>> dragOffsetsField = Field<ItemMultiSelectHandler, System.Collections.Generic.Dictionary<GameItemElement,UnityEngine.Vector2>>(AccessTools.DeclaredField(typeof(ItemMultiSelectHandler), "dragOffsets"), "dragOffsets");
        internal ref System.Collections.Generic.Dictionary<GameItemElement,UnityEngine.Vector2> dragOffsets => ref dragOffsetsField(owner);
        private static readonly AccessTools.FieldRef<ItemMultiSelectHandler, System.Collections.Generic.Dictionary<GameItemElement,GameInventory>> selectedHomesField = Field<ItemMultiSelectHandler, System.Collections.Generic.Dictionary<GameItemElement,GameInventory>>(AccessTools.DeclaredField(typeof(ItemMultiSelectHandler), "selectedHomes"), "selectedHomes");
        internal ref System.Collections.Generic.Dictionary<GameItemElement,GameInventory> selectedHomes => ref selectedHomesField(owner);
        private static readonly AccessTools.FieldRef<ItemMultiSelectHandler, System.Collections.Generic.List<TreeNodeRender>> selectionHighlightsField = Field<ItemMultiSelectHandler, System.Collections.Generic.List<TreeNodeRender>>(AccessTools.DeclaredField(typeof(ItemMultiSelectHandler), "selectionHighlights"), "selectionHighlights");
        internal ref System.Collections.Generic.List<TreeNodeRender> selectionHighlights => ref selectionHighlightsField(owner);
        private static readonly AccessTools.FieldRef<ItemMultiSelectHandler, GameInventory> hoverInventoryField = Field<ItemMultiSelectHandler, GameInventory>(AccessTools.DeclaredField(typeof(ItemMultiSelectHandler), "hoverInventory"), "hoverInventory");
        internal ref GameInventory hoverInventory => ref hoverInventoryField(owner);
        private static readonly AccessTools.FieldRef<ItemMultiSelectHandler, GameItem> hoverItemField = Field<ItemMultiSelectHandler, GameItem>(AccessTools.DeclaredField(typeof(ItemMultiSelectHandler), "hoverItem"), "hoverItem");
        internal ref GameItem hoverItem => ref hoverItemField(owner);
        private static readonly AccessTools.FieldRef<ItemMultiSelectHandler, System.Collections.Generic.List<TreeNodeRender>> hoverInventoryNodesField = Field<ItemMultiSelectHandler, System.Collections.Generic.List<TreeNodeRender>>(AccessTools.DeclaredField(typeof(ItemMultiSelectHandler), "hoverInventoryNodes"), "hoverInventoryNodes");
        internal ref System.Collections.Generic.List<TreeNodeRender> hoverInventoryNodes => ref hoverInventoryNodesField(owner);
        private static readonly AccessTools.FieldRef<ItemMultiSelectHandler, System.Collections.Generic.List<TreeNodeRender>> hoverHighlightNodesField = Field<ItemMultiSelectHandler, System.Collections.Generic.List<TreeNodeRender>>(AccessTools.DeclaredField(typeof(ItemMultiSelectHandler), "hoverHighlightNodes"), "hoverHighlightNodes");
        internal ref System.Collections.Generic.List<TreeNodeRender> hoverHighlightNodes => ref hoverHighlightNodesField(owner);
        private static readonly AccessTools.FieldRef<ItemMultiSelectHandler, System.Boolean> precisePlacementActiveField = Field<ItemMultiSelectHandler, System.Boolean>(AccessTools.DeclaredField(typeof(ItemMultiSelectHandler), "precisePlacementActive"), "precisePlacementActive");
        internal ref System.Boolean precisePlacementActive => ref precisePlacementActiveField(owner);
        private static readonly AccessTools.FieldRef<ItemMultiSelectHandler, System.Collections.Generic.List<TreeNodeRender>> precisePreviewNodesField = Field<ItemMultiSelectHandler, System.Collections.Generic.List<TreeNodeRender>>(AccessTools.DeclaredField(typeof(ItemMultiSelectHandler), "precisePreviewNodes"), "precisePreviewNodes");
        internal ref System.Collections.Generic.List<TreeNodeRender> precisePreviewNodes => ref precisePreviewNodesField(owner);
        private static readonly System.Action<ItemMultiSelectHandler> OnEventResetCall = (System.Action<ItemMultiSelectHandler>)(AccessTools.DeclaredMethod(typeof(ItemMultiSelectHandler), "OnEventReset", Type.EmptyTypes) ?? throw new MissingMethodException("ItemMultiSelectHandler.OnEventReset")).CreateDelegate(typeof(System.Action<ItemMultiSelectHandler>));
        internal void OnEventReset() => OnEventResetCall(owner);
    }
    internal static ItemQuickTransferAltHandlerAccess Native(this ItemQuickTransferAltHandler value) => new ItemQuickTransferAltHandlerAccess(value);
    internal readonly struct ItemQuickTransferAltHandlerAccess
    {
        private readonly ItemQuickTransferAltHandler owner;
        internal ItemQuickTransferAltHandlerAccess(ItemQuickTransferAltHandler value) { owner = value; }
        private static readonly AccessTools.FieldRef<ItemQuickTransferAltHandler, GameItem> currentItemField = Field<ItemQuickTransferAltHandler, GameItem>(AccessTools.DeclaredField(typeof(ItemQuickTransferAltHandler), "currentItem"), "currentItem");
        internal ref GameItem currentItem => ref currentItemField(owner);
        private static readonly AccessTools.FieldRef<ItemQuickTransferAltHandler, System.Boolean> isQuickTransferField = Field<ItemQuickTransferAltHandler, System.Boolean>(AccessTools.DeclaredField(typeof(ItemQuickTransferAltHandler), "isQuickTransfer"), "isQuickTransfer");
        internal ref System.Boolean isQuickTransfer => ref isQuickTransferField(owner);
        private static readonly System.Action<ItemQuickTransferAltHandler> OnEventResetCall = (System.Action<ItemQuickTransferAltHandler>)(AccessTools.DeclaredMethod(typeof(ItemQuickTransferAltHandler), "OnEventReset", Type.EmptyTypes) ?? throw new MissingMethodException("ItemQuickTransferAltHandler.OnEventReset")).CreateDelegate(typeof(System.Action<ItemQuickTransferAltHandler>));
        internal void OnEventReset() => OnEventResetCall(owner);
    }
    internal static ItemQuickTransferAltHandler1Access Native(this ItemQuickTransferAltHandler1 value) => new ItemQuickTransferAltHandler1Access(value);
    internal readonly struct ItemQuickTransferAltHandler1Access
    {
        private readonly ItemQuickTransferAltHandler1 owner;
        internal ItemQuickTransferAltHandler1Access(ItemQuickTransferAltHandler1 value) { owner = value; }
        private static readonly AccessTools.FieldRef<ItemQuickTransferAltHandler1, GameItem> currentItemField = Field<ItemQuickTransferAltHandler1, GameItem>(AccessTools.DeclaredField(typeof(ItemQuickTransferAltHandler1), "currentItem"), "currentItem");
        internal ref GameItem currentItem => ref currentItemField(owner);
        private static readonly AccessTools.FieldRef<ItemQuickTransferAltHandler1, System.Boolean> isQuickTransferField = Field<ItemQuickTransferAltHandler1, System.Boolean>(AccessTools.DeclaredField(typeof(ItemQuickTransferAltHandler1), "isQuickTransfer"), "isQuickTransfer");
        internal ref System.Boolean isQuickTransfer => ref isQuickTransferField(owner);
        private static readonly System.Action<ItemQuickTransferAltHandler1> OnEventResetCall = (System.Action<ItemQuickTransferAltHandler1>)(AccessTools.DeclaredMethod(typeof(ItemQuickTransferAltHandler1), "OnEventReset", Type.EmptyTypes) ?? throw new MissingMethodException("ItemQuickTransferAltHandler1.OnEventReset")).CreateDelegate(typeof(System.Action<ItemQuickTransferAltHandler1>));
        internal void OnEventReset() => OnEventResetCall(owner);
    }
    internal static ItemQuickTransferHandlerAccess Native(this ItemQuickTransferHandler value) => new ItemQuickTransferHandlerAccess(value);
    internal readonly struct ItemQuickTransferHandlerAccess
    {
        private readonly ItemQuickTransferHandler owner;
        internal ItemQuickTransferHandlerAccess(ItemQuickTransferHandler value) { owner = value; }
        private static readonly AccessTools.FieldRef<ItemQuickTransferHandler, GameItem> currentItemField = Field<ItemQuickTransferHandler, GameItem>(AccessTools.DeclaredField(typeof(ItemQuickTransferHandler), "currentItem"), "currentItem");
        internal ref GameItem currentItem => ref currentItemField(owner);
        private static readonly AccessTools.FieldRef<ItemQuickTransferHandler, System.Boolean> isQuickTransferField = Field<ItemQuickTransferHandler, System.Boolean>(AccessTools.DeclaredField(typeof(ItemQuickTransferHandler), "isQuickTransfer"), "isQuickTransfer");
        internal ref System.Boolean isQuickTransfer => ref isQuickTransferField(owner);
        private static readonly System.Action<ItemQuickTransferHandler> OnEventResetCall = (System.Action<ItemQuickTransferHandler>)(AccessTools.DeclaredMethod(typeof(ItemQuickTransferHandler), "OnEventReset", Type.EmptyTypes) ?? throw new MissingMethodException("ItemQuickTransferHandler.OnEventReset")).CreateDelegate(typeof(System.Action<ItemQuickTransferHandler>));
        internal void OnEventReset() => OnEventResetCall(owner);
    }
    internal static ItemSelectHandlerAccess Native(this ItemSelectHandler value) => new ItemSelectHandlerAccess(value);
    internal readonly struct ItemSelectHandlerAccess
    {
        private readonly ItemSelectHandler owner;
        internal ItemSelectHandlerAccess(ItemSelectHandler value) { owner = value; }
        private static readonly AccessTools.FieldRef<ItemSelectHandler, GameItem> currentItemField = Field<ItemSelectHandler, GameItem>(AccessTools.DeclaredField(typeof(ItemSelectHandler), "currentItem"), "currentItem");
        internal ref GameItem currentItem => ref currentItemField(owner);
        private static readonly AccessTools.FieldRef<ItemSelectHandler, HighlightManager> highlightManagerField = Field<ItemSelectHandler, HighlightManager>(AccessTools.DeclaredField(typeof(ItemSelectHandler), "highlightManager"), "highlightManager");
        internal ref HighlightManager highlightManager => ref highlightManagerField(owner);
        private static readonly AccessTools.FieldRef<ItemSelectHandler, System.Boolean> isEquippedField = Field<ItemSelectHandler, System.Boolean>(AccessTools.DeclaredField(typeof(ItemSelectHandler), "isEquipped"), "isEquipped");
        internal ref System.Boolean isEquipped => ref isEquippedField(owner);
        private static readonly AccessTools.FieldRef<ItemSelectHandler, GameItem> lastItemField = Field<ItemSelectHandler, GameItem>(AccessTools.DeclaredField(typeof(ItemSelectHandler), "lastItem"), "lastItem");
        internal ref GameItem lastItem => ref lastItemField(owner);
        private static readonly System.Action<ItemSelectHandler> OnEventResetCall = (System.Action<ItemSelectHandler>)(AccessTools.DeclaredMethod(typeof(ItemSelectHandler), "OnEventReset", Type.EmptyTypes) ?? throw new MissingMethodException("ItemSelectHandler.OnEventReset")).CreateDelegate(typeof(System.Action<ItemSelectHandler>));
        internal void OnEventReset() => OnEventResetCall(owner);
    }
    internal static LetterboxManagerAccess Native(this LetterboxManager value) => new LetterboxManagerAccess(value);
    internal readonly struct LetterboxManagerAccess
    {
        private readonly LetterboxManager owner;
        internal LetterboxManagerAccess(LetterboxManager value) { owner = value; }
        private static readonly AccessTools.FieldRef<LetterboxManager, System.Collections.Generic.List<UnityEngine.Canvas>> convertedCanvasesField = Field<LetterboxManager, System.Collections.Generic.List<UnityEngine.Canvas>>(AccessTools.DeclaredField(typeof(LetterboxManager), "convertedCanvases"), "convertedCanvases");
        internal ref System.Collections.Generic.List<UnityEngine.Canvas> convertedCanvases => ref convertedCanvasesField(owner);
    }
    internal static TooltipContainerAccess Native(this TooltipContainer value) => new TooltipContainerAccess(value);
    internal readonly struct TooltipContainerAccess
    {
        private readonly TooltipContainer owner;
        internal TooltipContainerAccess(TooltipContainer value) { owner = value; }
        private static readonly AccessTools.FieldRef<TooltipContainer, Interactable> interactableField = Field<TooltipContainer, Interactable>(AccessTools.DeclaredField(typeof(TooltipContainer), "interactable"), "interactable");
        internal ref Interactable interactable => ref interactableField(owner);
    }
    internal static TooltipManagerAccess Native(this TooltipManager value) => new TooltipManagerAccess(value);
    internal readonly struct TooltipManagerAccess
    {
        private readonly TooltipManager owner;
        internal TooltipManagerAccess(TooltipManager value) { owner = value; }
        private static readonly AccessTools.FieldRef<TooltipManager, UnityEngine.Component> tooltipOwnerField = Field<TooltipManager, UnityEngine.Component>(AccessTools.DeclaredField(typeof(TooltipManager), "tooltipOwner"), "tooltipOwner");
        internal ref UnityEngine.Component tooltipOwner => ref tooltipOwnerField(owner);
    }


    internal static StoreClientMonoAccess NpcNative(this StoreClientMono value) => new(value);
    internal readonly struct StoreClientMonoAccess
    {
        private readonly StoreClientMono owner;
        internal StoreClientMonoAccess(StoreClientMono value) { owner = value; }
        private static readonly AccessTools.FieldRef<StoreClientMono, IdleAnimator> idle = Field<StoreClientMono, IdleAnimator>(AccessTools.DeclaredField(typeof(StoreClientMono), "idleAnimator"), "idleAnimator");
        internal IdleAnimator idleAnimator => idle(owner);
        private static readonly AccessTools.FieldRef<StoreClientMono, StoreClient> decision = Field<StoreClientMono, StoreClient>(AccessTools.DeclaredField(typeof(StoreClientMono), "idleDecisionClient"), "idleDecisionClient");
        private static readonly AccessTools.FieldRef<StoreClientMono, bool> suppressed = Field<StoreClientMono, bool>(AccessTools.DeclaredField(typeof(StoreClientMono), "idleSuppressed"), "idleSuppressed");
        private static readonly AccessTools.FieldRef<StoreClientMono, bool> shake = Field<StoreClientMono, bool>(AccessTools.DeclaredField(typeof(StoreClientMono), "idleShakeHorizontal"), "idleShakeHorizontal");
        private static readonly AccessTools.FieldRef<StoreClientMono, bool> walking = Field<StoreClientMono, bool>(AccessTools.DeclaredField(typeof(StoreClientMono), "walkingIn"), "walkingIn");
        private static readonly FieldInfo fade = AccessTools.DeclaredField(typeof(StoreClientMono), "fadeMode")
            ?? throw new MissingFieldException(typeof(StoreClientMono).FullName, "fadeMode");
        internal ref StoreClient idleDecisionClient => ref decision(owner);
        internal ref bool idleSuppressed => ref suppressed(owner);
        internal ref bool idleShakeHorizontal => ref shake(owner);
        internal bool walkingIn => walking(owner);
        internal int fadeMode => Convert.ToInt32(fade.GetValue(owner));
    }
    internal static DialogAccess NpcNative(this DialogUIManager value) => new(value);
    internal readonly struct DialogAccess
    {
        private readonly DialogUIManager owner;
        internal DialogAccess(DialogUIManager value) { owner = value; }
        private static readonly AccessTools.FieldRef<DialogUIManager, int> epoch = Field<DialogUIManager, int>(AccessTools.DeclaredField(typeof(DialogUIManager), "conversationEpoch"), "conversationEpoch");
        internal int conversationEpoch => epoch(owner);
    }
    internal static PhoneDialogAccess NpcNative(this DialoguePhoneUIManager value) => new(value);
    internal readonly struct PhoneDialogAccess
    {
        private readonly DialoguePhoneUIManager owner;
        internal PhoneDialogAccess(DialoguePhoneUIManager value) { owner = value; }
        private static readonly AccessTools.FieldRef<DialoguePhoneUIManager, int> epoch = Field<DialoguePhoneUIManager, int>(AccessTools.DeclaredField(typeof(DialoguePhoneUIManager), "conversationEpoch"), "conversationEpoch");
        internal int conversationEpoch => epoch(owner);
    }
    internal static PhoneAccess NpcNative(this PhoneUIManager value) => new(value);
    internal readonly struct PhoneAccess
    {
        private readonly PhoneUIManager owner;
        internal PhoneAccess(PhoneUIManager value) { owner = value; }
        private static readonly AccessTools.FieldRef<PhoneUIManager, long> number = Field<PhoneUIManager, long>(AccessTools.DeclaredField(typeof(PhoneUIManager), "currentNumber"), "currentNumber");
        private static readonly AccessTools.FieldRef<PhoneUIManager, bool> talking = Field<PhoneUIManager, bool>(AccessTools.DeclaredField(typeof(PhoneUIManager), "isTalking"), "isTalking");
        internal long currentNumber => number(owner);
        internal bool isTalking => talking(owner);
    }
}
