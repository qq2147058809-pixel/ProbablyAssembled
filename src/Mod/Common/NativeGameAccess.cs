using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Events;

namespace PCExpansion;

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
        AccessTools.StaticFieldRefAccess<UIDragHandler>(RequiredField(typeof(UIDragHandler), "currentDragger"));
    private static readonly AccessTools.FieldRef<Color> hoverColor =
        AccessTools.StaticFieldRefAccess<Color>(RequiredField(typeof(Interactable), "HOVER_COLOR"));
    internal static UIDragHandler CurrentUiDragger => currentUiDragger();
    internal static Color HoverColor => hoverColor();

    internal static void ValidateBindings()
    {
        foreach (var type in typeof(NativeGameAccess).GetNestedTypes(BindingFlags.NonPublic))
            if (type.Name.EndsWith("Access", StringComparison.Ordinal))
                RuntimeHelpers.RunClassConstructor(type.TypeHandle);
    }

    private static FieldInfo RequiredField(Type owner, string name) =>
        AccessTools.DeclaredField(owner, name) ?? throw new MissingFieldException(owner.FullName, name);
    private static AccessTools.FieldRef<T, TValue> Field<T, TValue>(string name) where T : class
    {
        var field = RequiredField(typeof(T), name);
        if (field.IsStatic || field.FieldType != typeof(TValue))
            throw new InvalidOperationException("正式工作间字段签名变化：" + typeof(T).FullName + "." + name);
        return AccessTools.FieldRefAccess<T, TValue>(field);
    }
    private static MethodInfo RequiredMethod(Type owner, string name, Type[] arguments) =>
        AccessTools.DeclaredMethod(owner, name, arguments) ?? throw new MissingMethodException(owner.FullName, name);

    internal static PlayerStoreAccess Native(this PlayerStore value) => new PlayerStoreAccess(value);
    internal readonly struct PlayerStoreAccess
    {
        private readonly PlayerStore owner;
        internal PlayerStoreAccess(PlayerStore value) { owner = value; }
        private static readonly AccessTools.FieldRef<PlayerStore, GameGridInventory> gridInvField = Field<PlayerStore, GameGridInventory>("gridInv");
        internal ref GameGridInventory gridInv => ref gridInvField(owner);
    }
    internal static MapUIManagerAccess Native(this MapUIManager value) => new MapUIManagerAccess(value);
    internal readonly struct MapUIManagerAccess
    {
        private readonly MapUIManager owner;
        internal MapUIManagerAccess(MapUIManager value) { owner = value; }
        private static readonly AccessTools.FieldRef<MapUIManager, System.Boolean> inTransitField = Field<MapUIManager, System.Boolean>("inTransit");
        internal ref System.Boolean inTransit => ref inTransitField(owner);
    }
    internal static InteractableAccess Native(this Interactable value) => new InteractableAccess(value);
    internal readonly struct InteractableAccess
    {
        private readonly Interactable owner;
        internal InteractableAccess(Interactable value) { owner = value; }
        private static readonly AccessTools.FieldRef<Interactable, EPOOutline.Outlinable> outlinableField = Field<Interactable, EPOOutline.Outlinable>("outlinable");
        internal ref EPOOutline.Outlinable outlinable => ref outlinableField(owner);
        private static readonly AccessTools.FieldRef<Interactable, System.Boolean> isPointerOverField = Field<Interactable, System.Boolean>("isPointerOver");
        internal ref System.Boolean isPointerOver => ref isPointerOverField(owner);
    }
    internal static GameGridInventoryAccess Native(this GameGridInventory value) => new GameGridInventoryAccess(value);
    internal readonly struct GameGridInventoryAccess
    {
        private readonly GameGridInventory owner;
        internal GameGridInventoryAccess(GameGridInventory value) { owner = value; }
        private static readonly AccessTools.FieldRef<GameGridInventory, TreeNodeRender> backgroundField = Field<GameGridInventory, TreeNodeRender>("background");
        internal ref TreeNodeRender background => ref backgroundField(owner);
        private static readonly AccessTools.FieldRef<GameGridInventory, System.Collections.Generic.List<TreeNodeRender>> highlightSquaresField = Field<GameGridInventory, System.Collections.Generic.List<TreeNodeRender>>("highlightSquares");
        internal ref System.Collections.Generic.List<TreeNodeRender> highlightSquares => ref highlightSquaresField(owner);
    }
    internal static GameGridScrollableInventoryAccess Native(this GameGridScrollableInventory value) => new GameGridScrollableInventoryAccess(value);
    internal readonly struct GameGridScrollableInventoryAccess
    {
        private readonly GameGridScrollableInventory owner;
        internal GameGridScrollableInventoryAccess(GameGridScrollableInventory value) { owner = value; }
        private static readonly AccessTools.FieldRef<GameGridScrollableInventory, TreeNodeRender> backgroundField = Field<GameGridScrollableInventory, TreeNodeRender>("background");
        internal ref TreeNodeRender background => ref backgroundField(owner);
        private static readonly AccessTools.FieldRef<GameGridScrollableInventory, System.Collections.Generic.List<TreeNodeRender>> highlightSquaresField = Field<GameGridScrollableInventory, System.Collections.Generic.List<TreeNodeRender>>("highlightSquares");
        internal ref System.Collections.Generic.List<TreeNodeRender> highlightSquares => ref highlightSquaresField(owner);
    }
    internal static InputActionManagerAccess Native(this InputActionManager value) => new InputActionManagerAccess(value);
    internal readonly struct InputActionManagerAccess
    {
        private readonly InputActionManager owner;
        internal InputActionManagerAccess(InputActionManager value) { owner = value; }
        private static readonly AccessTools.FieldRef<InputActionManager, System.Collections.Generic.ISet<UnityEngine.KeyCode>> tempKeysPressedField = Field<InputActionManager, System.Collections.Generic.ISet<UnityEngine.KeyCode>>("tempKeysPressed");
        internal ref System.Collections.Generic.ISet<UnityEngine.KeyCode> tempKeysPressed => ref tempKeysPressedField(owner);
    }
    internal static PixelWindowAccess Native(this PixelWindow value) => new PixelWindowAccess(value);
    internal readonly struct PixelWindowAccess
    {
        private readonly PixelWindow owner;
        internal PixelWindowAccess(PixelWindow value) { owner = value; }
        private static readonly AccessTools.FieldRef<PixelWindow, TreeNodeRender> backgroundField = Field<PixelWindow, TreeNodeRender>("background");
        internal ref TreeNodeRender background => ref backgroundField(owner);
    }
    internal static ItemMouseDragHandlerAccess Native(this ItemMouseDragHandler value) => new ItemMouseDragHandlerAccess(value);
    internal readonly struct ItemMouseDragHandlerAccess
    {
        private readonly ItemMouseDragHandler owner;
        internal ItemMouseDragHandlerAccess(ItemMouseDragHandler value) { owner = value; }
        private static readonly AccessTools.FieldRef<ItemMouseDragHandler, GameItemElement> currentItemField = Field<ItemMouseDragHandler, GameItemElement>("currentItem");
        internal ref GameItemElement currentItem => ref currentItemField(owner);
        private static readonly AccessTools.FieldRef<ItemMouseDragHandler, UnityEngine.KeyCode> lastMouseClickedKeyField = Field<ItemMouseDragHandler, UnityEngine.KeyCode>("lastMouseClickedKey");
        internal ref UnityEngine.KeyCode lastMouseClickedKey => ref lastMouseClickedKeyField(owner);
        private static readonly AccessTools.FieldRef<ItemMouseDragHandler, System.Boolean> isDraggingField = Field<ItemMouseDragHandler, System.Boolean>("isDragging");
        internal ref System.Boolean isDragging => ref isDraggingField(owner);
        private static readonly AccessTools.FieldRef<ItemMouseDragHandler, GameItem> lastItemField = Field<ItemMouseDragHandler, GameItem>("lastItem");
        internal ref GameItem lastItem => ref lastItemField(owner);
        private static readonly AccessTools.FieldRef<ItemMouseDragHandler, GameInventory> lastInventoryField = Field<ItemMouseDragHandler, GameInventory>("lastInventory");
        internal ref GameInventory lastInventory => ref lastInventoryField(owner);
        private static readonly AccessTools.FieldRef<ItemMouseDragHandler, SlotMarker> lastSlotField = Field<ItemMouseDragHandler, SlotMarker>("lastSlot");
        internal ref SlotMarker lastSlot => ref lastSlotField(owner);
        private static readonly AccessTools.FieldRef<ItemMouseDragHandler, HighlightManager> highlightManagerField = Field<ItemMouseDragHandler, HighlightManager>("highlightManager");
        internal ref HighlightManager highlightManager => ref highlightManagerField(owner);
        private static readonly System.Action<ItemMouseDragHandler> OnEventResetCall = AccessTools.MethodDelegate<System.Action<ItemMouseDragHandler>>(RequiredMethod(typeof(ItemMouseDragHandler), "OnEventReset", Type.EmptyTypes));
        internal void OnEventReset() => OnEventResetCall(owner);
        private static readonly System.Action<ItemMouseDragHandler> AbortDragCall = AccessTools.MethodDelegate<System.Action<ItemMouseDragHandler>>(RequiredMethod(typeof(ItemMouseDragHandler), "AbortDrag", Type.EmptyTypes));
        internal void AbortDrag() => AbortDragCall(owner);
    }
    internal static ItemMultiSelectHandlerAccess Native(this ItemMultiSelectHandler value) => new ItemMultiSelectHandlerAccess(value);
    internal readonly struct ItemMultiSelectHandlerAccess
    {
        private readonly ItemMultiSelectHandler owner;
        internal ItemMultiSelectHandlerAccess(ItemMultiSelectHandler value) { owner = value; }
        private static readonly FieldInfo stateField = RequiredField(typeof(ItemMultiSelectHandler), "state");
        internal int state => Convert.ToInt32(stateField.GetValue(owner));
        private static readonly AccessTools.FieldRef<ItemMultiSelectHandler, PixelWindow> bandWindowField = Field<ItemMultiSelectHandler, PixelWindow>("bandWindow");
        internal ref PixelWindow bandWindow => ref bandWindowField(owner);
        private static readonly AccessTools.FieldRef<ItemMultiSelectHandler, GameInventory> bandInventoryField = Field<ItemMultiSelectHandler, GameInventory>("bandInventory");
        internal ref GameInventory bandInventory => ref bandInventoryField(owner);
        private static readonly AccessTools.FieldRef<ItemMultiSelectHandler, System.Collections.Generic.List<GameItemElement>> selectedItemsField = Field<ItemMultiSelectHandler, System.Collections.Generic.List<GameItemElement>>("selectedItems");
        internal ref System.Collections.Generic.List<GameItemElement> selectedItems => ref selectedItemsField(owner);
        private static readonly AccessTools.FieldRef<ItemMultiSelectHandler, System.Collections.Generic.Dictionary<GameItemElement,UnityEngine.Vector2>> dragOffsetsField = Field<ItemMultiSelectHandler, System.Collections.Generic.Dictionary<GameItemElement,UnityEngine.Vector2>>("dragOffsets");
        internal ref System.Collections.Generic.Dictionary<GameItemElement,UnityEngine.Vector2> dragOffsets => ref dragOffsetsField(owner);
        private static readonly AccessTools.FieldRef<ItemMultiSelectHandler, System.Collections.Generic.Dictionary<GameItemElement,GameInventory>> selectedHomesField = Field<ItemMultiSelectHandler, System.Collections.Generic.Dictionary<GameItemElement,GameInventory>>("selectedHomes");
        internal ref System.Collections.Generic.Dictionary<GameItemElement,GameInventory> selectedHomes => ref selectedHomesField(owner);
        private static readonly AccessTools.FieldRef<ItemMultiSelectHandler, System.Collections.Generic.List<TreeNodeRender>> selectionHighlightsField = Field<ItemMultiSelectHandler, System.Collections.Generic.List<TreeNodeRender>>("selectionHighlights");
        internal ref System.Collections.Generic.List<TreeNodeRender> selectionHighlights => ref selectionHighlightsField(owner);
        private static readonly AccessTools.FieldRef<ItemMultiSelectHandler, GameInventory> hoverInventoryField = Field<ItemMultiSelectHandler, GameInventory>("hoverInventory");
        internal ref GameInventory hoverInventory => ref hoverInventoryField(owner);
        private static readonly AccessTools.FieldRef<ItemMultiSelectHandler, GameItem> hoverItemField = Field<ItemMultiSelectHandler, GameItem>("hoverItem");
        internal ref GameItem hoverItem => ref hoverItemField(owner);
        private static readonly AccessTools.FieldRef<ItemMultiSelectHandler, System.Collections.Generic.List<TreeNodeRender>> hoverInventoryNodesField = Field<ItemMultiSelectHandler, System.Collections.Generic.List<TreeNodeRender>>("hoverInventoryNodes");
        internal ref System.Collections.Generic.List<TreeNodeRender> hoverInventoryNodes => ref hoverInventoryNodesField(owner);
        private static readonly AccessTools.FieldRef<ItemMultiSelectHandler, System.Collections.Generic.List<TreeNodeRender>> hoverHighlightNodesField = Field<ItemMultiSelectHandler, System.Collections.Generic.List<TreeNodeRender>>("hoverHighlightNodes");
        internal ref System.Collections.Generic.List<TreeNodeRender> hoverHighlightNodes => ref hoverHighlightNodesField(owner);
        private static readonly AccessTools.FieldRef<ItemMultiSelectHandler, System.Boolean> precisePlacementActiveField = Field<ItemMultiSelectHandler, System.Boolean>("precisePlacementActive");
        internal ref System.Boolean precisePlacementActive => ref precisePlacementActiveField(owner);
        private static readonly AccessTools.FieldRef<ItemMultiSelectHandler, System.Collections.Generic.List<TreeNodeRender>> precisePreviewNodesField = Field<ItemMultiSelectHandler, System.Collections.Generic.List<TreeNodeRender>>("precisePreviewNodes");
        internal ref System.Collections.Generic.List<TreeNodeRender> precisePreviewNodes => ref precisePreviewNodesField(owner);
        private static readonly System.Action<ItemMultiSelectHandler> OnEventResetCall = AccessTools.MethodDelegate<System.Action<ItemMultiSelectHandler>>(RequiredMethod(typeof(ItemMultiSelectHandler), "OnEventReset", Type.EmptyTypes));
        internal void OnEventReset() => OnEventResetCall(owner);
    }
    internal static ItemQuickTransferAltHandlerAccess Native(this ItemQuickTransferAltHandler value) => new ItemQuickTransferAltHandlerAccess(value);
    internal readonly struct ItemQuickTransferAltHandlerAccess
    {
        private readonly ItemQuickTransferAltHandler owner;
        internal ItemQuickTransferAltHandlerAccess(ItemQuickTransferAltHandler value) { owner = value; }
        private static readonly AccessTools.FieldRef<ItemQuickTransferAltHandler, GameItem> currentItemField = Field<ItemQuickTransferAltHandler, GameItem>("currentItem");
        internal ref GameItem currentItem => ref currentItemField(owner);
        private static readonly AccessTools.FieldRef<ItemQuickTransferAltHandler, System.Boolean> isQuickTransferField = Field<ItemQuickTransferAltHandler, System.Boolean>("isQuickTransfer");
        internal ref System.Boolean isQuickTransfer => ref isQuickTransferField(owner);
        private static readonly System.Action<ItemQuickTransferAltHandler> OnEventResetCall = AccessTools.MethodDelegate<System.Action<ItemQuickTransferAltHandler>>(RequiredMethod(typeof(ItemQuickTransferAltHandler), "OnEventReset", Type.EmptyTypes));
        internal void OnEventReset() => OnEventResetCall(owner);
    }
    internal static ItemQuickTransferAltHandler1Access Native(this ItemQuickTransferAltHandler1 value) => new ItemQuickTransferAltHandler1Access(value);
    internal readonly struct ItemQuickTransferAltHandler1Access
    {
        private readonly ItemQuickTransferAltHandler1 owner;
        internal ItemQuickTransferAltHandler1Access(ItemQuickTransferAltHandler1 value) { owner = value; }
        private static readonly AccessTools.FieldRef<ItemQuickTransferAltHandler1, GameItem> currentItemField = Field<ItemQuickTransferAltHandler1, GameItem>("currentItem");
        internal ref GameItem currentItem => ref currentItemField(owner);
        private static readonly AccessTools.FieldRef<ItemQuickTransferAltHandler1, System.Boolean> isQuickTransferField = Field<ItemQuickTransferAltHandler1, System.Boolean>("isQuickTransfer");
        internal ref System.Boolean isQuickTransfer => ref isQuickTransferField(owner);
        private static readonly System.Action<ItemQuickTransferAltHandler1> OnEventResetCall = AccessTools.MethodDelegate<System.Action<ItemQuickTransferAltHandler1>>(RequiredMethod(typeof(ItemQuickTransferAltHandler1), "OnEventReset", Type.EmptyTypes));
        internal void OnEventReset() => OnEventResetCall(owner);
    }
    internal static ItemQuickTransferHandlerAccess Native(this ItemQuickTransferHandler value) => new ItemQuickTransferHandlerAccess(value);
    internal readonly struct ItemQuickTransferHandlerAccess
    {
        private readonly ItemQuickTransferHandler owner;
        internal ItemQuickTransferHandlerAccess(ItemQuickTransferHandler value) { owner = value; }
        private static readonly AccessTools.FieldRef<ItemQuickTransferHandler, GameItem> currentItemField = Field<ItemQuickTransferHandler, GameItem>("currentItem");
        internal ref GameItem currentItem => ref currentItemField(owner);
        private static readonly AccessTools.FieldRef<ItemQuickTransferHandler, System.Boolean> isQuickTransferField = Field<ItemQuickTransferHandler, System.Boolean>("isQuickTransfer");
        internal ref System.Boolean isQuickTransfer => ref isQuickTransferField(owner);
        private static readonly System.Action<ItemQuickTransferHandler> OnEventResetCall = AccessTools.MethodDelegate<System.Action<ItemQuickTransferHandler>>(RequiredMethod(typeof(ItemQuickTransferHandler), "OnEventReset", Type.EmptyTypes));
        internal void OnEventReset() => OnEventResetCall(owner);
    }
    internal static ItemSelectHandlerAccess Native(this ItemSelectHandler value) => new ItemSelectHandlerAccess(value);
    internal readonly struct ItemSelectHandlerAccess
    {
        private readonly ItemSelectHandler owner;
        internal ItemSelectHandlerAccess(ItemSelectHandler value) { owner = value; }
        private static readonly AccessTools.FieldRef<ItemSelectHandler, GameItem> currentItemField = Field<ItemSelectHandler, GameItem>("currentItem");
        internal ref GameItem currentItem => ref currentItemField(owner);
        private static readonly AccessTools.FieldRef<ItemSelectHandler, HighlightManager> highlightManagerField = Field<ItemSelectHandler, HighlightManager>("highlightManager");
        internal ref HighlightManager highlightManager => ref highlightManagerField(owner);
        private static readonly AccessTools.FieldRef<ItemSelectHandler, System.Boolean> isEquippedField = Field<ItemSelectHandler, System.Boolean>("isEquipped");
        internal ref System.Boolean isEquipped => ref isEquippedField(owner);
        private static readonly AccessTools.FieldRef<ItemSelectHandler, GameItem> lastItemField = Field<ItemSelectHandler, GameItem>("lastItem");
        internal ref GameItem lastItem => ref lastItemField(owner);
        private static readonly System.Action<ItemSelectHandler> OnEventResetCall = AccessTools.MethodDelegate<System.Action<ItemSelectHandler>>(RequiredMethod(typeof(ItemSelectHandler), "OnEventReset", Type.EmptyTypes));
        internal void OnEventReset() => OnEventResetCall(owner);
    }
    internal static LetterboxManagerAccess Native(this LetterboxManager value) => new LetterboxManagerAccess(value);
    internal readonly struct LetterboxManagerAccess
    {
        private readonly LetterboxManager owner;
        internal LetterboxManagerAccess(LetterboxManager value) { owner = value; }
        private static readonly AccessTools.FieldRef<LetterboxManager, System.Collections.Generic.List<UnityEngine.Canvas>> convertedCanvasesField = Field<LetterboxManager, System.Collections.Generic.List<UnityEngine.Canvas>>("convertedCanvases");
        internal ref System.Collections.Generic.List<UnityEngine.Canvas> convertedCanvases => ref convertedCanvasesField(owner);
    }
    internal static TooltipContainerAccess Native(this TooltipContainer value) => new TooltipContainerAccess(value);
    internal readonly struct TooltipContainerAccess
    {
        private readonly TooltipContainer owner;
        internal TooltipContainerAccess(TooltipContainer value) { owner = value; }
        private static readonly AccessTools.FieldRef<TooltipContainer, Interactable> interactableField = Field<TooltipContainer, Interactable>("interactable");
        internal ref Interactable interactable => ref interactableField(owner);
    }
    internal static TooltipManagerAccess Native(this TooltipManager value) => new TooltipManagerAccess(value);
    internal readonly struct TooltipManagerAccess
    {
        private readonly TooltipManager owner;
        internal TooltipManagerAccess(TooltipManager value) { owner = value; }
        private static readonly AccessTools.FieldRef<TooltipManager, UnityEngine.Component> tooltipOwnerField = Field<TooltipManager, UnityEngine.Component>("tooltipOwner");
        internal ref UnityEngine.Component tooltipOwner => ref tooltipOwnerField(owner);
    }


    internal static StoreClientMonoAccess NpcNative(this StoreClientMono value) => new(value);
    internal readonly struct StoreClientMonoAccess
    {
        private readonly StoreClientMono owner;
        internal StoreClientMonoAccess(StoreClientMono value) { owner = value; }
        private static readonly AccessTools.FieldRef<StoreClientMono, IdleAnimator> idle = Field<StoreClientMono, IdleAnimator>("idleAnimator");
        internal IdleAnimator idleAnimator => idle(owner);
        private static readonly AccessTools.FieldRef<StoreClientMono, StoreClient> decision = Field<StoreClientMono, StoreClient>("idleDecisionClient");
        private static readonly AccessTools.FieldRef<StoreClientMono, bool> suppressed = Field<StoreClientMono, bool>("idleSuppressed");
        private static readonly AccessTools.FieldRef<StoreClientMono, bool> shake = Field<StoreClientMono, bool>("idleShakeHorizontal");
        private static readonly AccessTools.FieldRef<StoreClientMono, bool> walking = Field<StoreClientMono, bool>("walkingIn");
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
        private static readonly AccessTools.FieldRef<DialogUIManager, int> epoch = Field<DialogUIManager, int>("conversationEpoch");
        internal int conversationEpoch => epoch(owner);
    }
    internal static PhoneDialogAccess NpcNative(this DialoguePhoneUIManager value) => new(value);
    internal readonly struct PhoneDialogAccess
    {
        private readonly DialoguePhoneUIManager owner;
        internal PhoneDialogAccess(DialoguePhoneUIManager value) { owner = value; }
        private static readonly AccessTools.FieldRef<DialoguePhoneUIManager, int> epoch = Field<DialoguePhoneUIManager, int>("conversationEpoch");
        internal int conversationEpoch => epoch(owner);
    }
    internal static PhoneAccess NpcNative(this PhoneUIManager value) => new(value);
    internal readonly struct PhoneAccess
    {
        private readonly PhoneUIManager owner;
        internal PhoneAccess(PhoneUIManager value) { owner = value; }
        private static readonly AccessTools.FieldRef<PhoneUIManager, long> number = Field<PhoneUIManager, long>("currentNumber");
        private static readonly AccessTools.FieldRef<PhoneUIManager, bool> talking = Field<PhoneUIManager, bool>("isTalking");
        internal long currentNumber => number(owner);
        internal bool isTalking => talking(owner);
    }
}
