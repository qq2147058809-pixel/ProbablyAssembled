using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace PCExpansion;

/// <summary>Shared result contract for physical NPC stock candidates; callers retain their own plans.</summary>
internal static class NpcStockCandidateCleanup
{
    internal static bool IsDestroyed(GameItemElement? element) => element != null
        ? element.IsDestroyed() : throw new InvalidOperationException("NPC候选缺少实体销毁凭据，保留保管引用。");

    // The lease is deliberately narrower than an NPC callback: one verified
    // unplaced physical item, in the same save, for this Destroy call only.
    internal static void DestroyUnplaced(GameItem item, GameItemElement? element,
        Func<bool> sameOwner, Func<bool> placed)
    {
        if (!sameOwner()) throw new InvalidOperationException("NPC候选会话已变化，禁止清理。");
        if (IsDestroyed(element)) return;
        // A failed inventory scan must throw; it is never proof of absence.
        if (placed() || item.parentInventory != null)
            throw new InvalidOperationException("NPC候选仍有库存归属，禁止清理。");
        if (!sameOwner()) throw new InvalidOperationException("NPC候选清理前会话已变化。");
        using (CollectionProtection.AllowCandidateDestroy(item)) item.Destroy();
        // A void return (including a skipped Harmony original) proves nothing.
        if (!IsDestroyed(element)) throw new InvalidOperationException("NPC候选实体尚未销毁，保留保管引用。");
    }
}

