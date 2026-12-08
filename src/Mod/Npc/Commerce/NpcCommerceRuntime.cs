using System;
using System.Collections.Generic;

namespace PCExpansion;

internal enum NpcStockState { Unknown, Empty, Present }
internal sealed class NpcStockFullException : InvalidOperationException
{
    internal NpcStockFullException() : base("前台柜台已满，本次货单暂不摆出。") { }
}

/// <summary>One Driver owns supplier visits and every unconfirmed physical NPC stock candidate.</summary>
internal sealed partial class NpcCommerceRuntime
{
    private readonly WorkroomDriver driver;
    private readonly Random random = new();
    private PlayerStore? owner;
    private string run = "";
    private int slot;
    private bool arranging;
    internal NpcCommerceRuntime(WorkroomDriver driver) { this.driver = driver; }
    internal bool InProgress => stocking || arranging;
    private bool OwnerCurrent => ReferenceEquals(WorkroomDriver.Current, driver) && owner != null && ReferenceEquals(NativeGameAccess.ExistingStore, owner) &&
        owner.runID == run && owner.saveSlotId == slot && driver.SaveSession.Current(owner);
    private void RequireOwner(PlayerStore store)
    {
        if (!driver.Enabled || !ReferenceEquals(owner, store) || !OwnerCurrent)
            throw new InvalidOperationException("NPC供货不属于当前原会话。");
    }
    internal void SessionReady(PlayerStore store)
    {
        if (!driver.Storage.SessionMatches(store)) throw new InvalidOperationException("NPC供货须等待库存原会话接入。");
        if (owner != null && (!ReferenceEquals(owner, store) || run != store.runID || slot != store.saveSlotId))
            throw new InvalidOperationException("旧NPC供货会话尚未退役。");
        owner = store; run = store.runID; slot = store.saveSlotId;
        RestoreSuppliers(store);
        RepairVisitorClients.Restore(this, store);
        BenchmarkVisitorClients.Restore(store);
    }
    internal void WorldChanged(PlayerStore store)
    {
        if (!ReferenceEquals(owner, store) || !OwnerCurrent) return;
        BeforeSave(); // Observe/clean only; a purchase never starts another factory or stock plan.
    }
    internal bool BeforeSave()
    {
        if (stocking || arranging) return false;
        if (owner == null) return candidates.Count == 0;
        if (!OwnerCurrent) return false;
        stocking = true;
        try { Cleanup(); return candidates.Count == 0; }
        catch (Exception error) { Warn(error); return false; }
        finally { stocking = false; }
    }
    internal bool BeforeSessionChange() => BeforeSave();
    internal void PrepareRelease()
    { if (!BeforeSessionChange()) throw new InvalidOperationException("NPC供货原候选未决，不能退役。"); }
    internal void SessionLeaving()
    {
        candidates.Clear();
        waitingGalleryClient = null;
        InvalidateIntroductions();
        owner = null; run = ""; slot = 0;
    }
    internal void Release() => SessionLeaving();
}
