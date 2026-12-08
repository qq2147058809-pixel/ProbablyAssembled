using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace PCExpansion;

internal sealed class PortableLaptop : ItemAttachment
{
    internal const string Id = "pcrepair.server_laptop";
    internal static readonly OwnedShopItemAttachment Ownership = new(Id);
    internal static ItemDefinition Definition() => new(Id, "common_electronic", (item, _) =>
    {
        item.identifier = Id;
        item.unitCount = 1;
        item.SetValue(559);
        item.RemoveAllGameItemType();
        item.SetGameItemType(ComponentNative.SuppliesType);
        item.SetShape(new GridShapeBuilder(3, 3).SetDataFill(1).Build());
    }, new ItemAttachment[] { new PassiveMaterialAttachment(), new PortableLaptop(), Ownership });

    internal override void Attach(GameItem item, bool rehydrating)
    {
        item.identifierName = LanguageText.Get("laptop.name");
        item.SetName(item.identifierName);
        item.shortDescription = item.longDescription = LanguageText.Get("laptop.description");
        item.flavorText = "";
        item.spriteAtlasPath = "";
        item.spritePath = Id;
        item.SetSpriteQuick("", Id);
        item.mayActivateSlotItemFunc = static (device, _, _) => ContextMenu.MayActivate(device);
        item.canActivateSlotItemFunc = static (device, _, _) => ContextMenu.CanActivate(device);
        item.onActivateSlotItemFunc = static (device, _, _) => Open(device);
    }

    private static bool CanUse(GameItem item)
    {
        if (item?.identifier != Id || WorkroomDriver.Current?.Enabled != true ||
            item.parentInventory == null || !GeneralHelper.IsItemOwned(item)) return false;
        var scene = EmporiumEntry.Instance;
        if (scene == null) return false;
        for (var inventory = item.parentInventory; inventory != null;)
        {
            if (ReferenceEquals(inventory, scene.soldElement) || ReferenceEquals(inventory, scene.trashInvElement) ||
                ReferenceEquals(inventory, scene.trashcanInvElement)) return false;
            var container = inventory.GetParentItem();
            if (container == null) break;
            if (!GeneralHelper.IsItemOwned(container)) return false;
            inventory = container.parentInventory;
        }
        return true;
    }

    private static void Open(GameItem item)
    {
        if (CanUse(item)) WorkroomDriver.Current?.RequestLaptop();
    }

    [HarmonyPatch(typeof(ItemContextHandler), "UpdateConditions")]
    private static class ContextMenu
    {
        // UpdateConditions asks both activation callbacks before deciding which buttons to enable.
        [System.ThreadStatic]
        private static (GameItem? Item, bool Usable, bool CanOpen) current;

        private static void Prefix(GameItem ___currentItem, out (GameItem?, bool, bool) __state)
        {
            __state = current;
            current = default;
            if (___currentItem?.identifier != Id) return;
            var usable = CanUse(___currentItem);
            current = (___currentItem, usable, usable && WorkroomDriver.Current?.CanOpenLaptop == true);
        }

        internal static bool MayActivate(GameItem item) =>
            ReferenceEquals(item, current.Item) ? current.Usable : CanUse(item);

        internal static bool CanActivate(GameItem item) =>
            ReferenceEquals(item, current.Item) ? current.CanOpen : CanUse(item) && WorkroomDriver.Current?.CanOpenLaptop == true;

        private static void Postfix(GameItem ___currentItem, ref bool ___canOpen)
        {
            if (___currentItem?.identifier == Id) ___canOpen = CanActivate(___currentItem);
        }

        // Restore the enclosing evaluation on both normal and exceptional returns.
        private static void Finalizer((GameItem?, bool, bool) __state) => current = __state;
    }

    [HarmonyPatch]
    private static class NativeOpen
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            var signature = new[] { typeof(GameItem), typeof(Vector2) };
            yield return AccessTools.DeclaredMethod(typeof(ItemMouseDoubleClickHandler), "DoubleClickAction", signature);
            yield return AccessTools.DeclaredMethod(typeof(ItemMouseDoubleClickHandler), "OpenContentAction", signature);
        }
        private static bool Prefix(GameItem __0)
        {
            if (!CanUse(__0)) return true;
            WorkroomDriver.Current?.RequestLaptop();
            return false;
        }
    }
}
