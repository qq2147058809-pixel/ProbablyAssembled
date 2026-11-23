using System;
using System.Collections.Generic;
using System.Linq;

namespace PCExpansion;

// Only definitions that opt in register candidates. Ownership is always read
// from the native object and its current inventory, never from a saved flag here.
internal sealed class OwnedShopItemAttachment : ItemAttachment
{
    private readonly string identifier;
    private readonly List<WeakReference<GameItem>> candidates = new();

    internal OwnedShopItemAttachment(string identifier) => this.identifier = identifier;

    internal override void Attach(GameItem item, bool rehydrating)
    {
        for (var index = candidates.Count - 1; index >= 0; index--)
        {
            if (!candidates[index].TryGetTarget(out var existing) || Destroyed(existing))
                candidates.RemoveAt(index);
            else if (ReferenceEquals(existing, item))
                return;
        }
        candidates.Add(new WeakReference<GameItem>(item));
    }

    internal bool HasOwnedItem()
    {
        for (var index = candidates.Count - 1; index >= 0; index--)
        {
            if (!candidates[index].TryGetTarget(out var item) || Destroyed(item))
            {
                candidates.RemoveAt(index);
                continue;
            }
            if (item.identifier != identifier || !GeneralHelper.IsItemOwned(item)) continue;
            var inventory = item.parentInventory;
            while (inventory?.GetParentItem() is { } container)
            {
                if (Destroyed(container) || !GeneralHelper.IsItemOwned(container))
                {
                    inventory = null;
                    break;
                }
                inventory = container.parentInventory;
            }
            if (inventory != null && NativeInventoryAccess.SceneInventoryRoots().Any(root =>
                root.Key is not ("sold" or "trash") && ReferenceEquals(root.Grid, inventory)))
                return true;
        }
        return false;
    }

    private static bool Destroyed(GameItem item) => item is GameItemElement element && element.IsDestroyed();
}
