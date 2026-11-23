using System;

namespace PCExpansion;

// Each Driver owns its observation state. Job callbacks retain the exact native/session
// owners from the request, and each original observer keeps its own exception policy.
internal sealed partial class WorkroomDriver
{
    private bool npcStepping;
    private bool npcObserversStopped = true;

    internal void StartNpcObservers() => npcObserversStopped = false;

    internal void StopNpcObservers()
    {
        // Late jobs must stop doing work even if stopping their coroutine throws.
        npcObserversStopped = true;
        // Global job keys may already hold this Driver's successor's callbacks.
        if (!ReferenceEquals(Current, this)) return;
        var cleanup = new OwnedUiCleanup();
        foreach (var key in new[] { "npc.commerce", "npc.stories", "npc.luoxi", "npc.jiangbai", "npc.contact", "npc.collection-phone", "npc.collection-business" })
            cleanup.Run(key, () => BusinessWork.Cancel(key));
        cleanup.ThrowIfFailed();
    }

    internal void ResumeNpcObservers()
    {
        if (npcStepping) return;
        var store = NativeGameAccess.ExistingStore;
        if (store != null) WakeNpcObservers(store);
    }

    internal void WakeNpcObservers(PlayerStore store)
    {
        if (npcObserversStopped || !ReferenceEquals(Current, this) || !PlayerStore.IsInstanceExist() || PlayerStore.Instance?.ReferenceKey() != store.ReferenceKey()) return;
        var pointer = store.ReferenceKey(); var run = store.runID; var slot = store.saveSlotId;
        // Observe once after the actual event, outside ownership/dialogue callbacks.
        // Unfinished side effects recover at the next event or synchronously before saving.
        var commerce = NpcCommerce;
        if (commerce != null)
        {
            // One observation after this actual event, never a stock-refill loop.
            BusinessWork.Schedule("npc.commerce", () =>
            {
                if (npcObserversStopped || !ReferenceEquals(Current, this) || !ReferenceEquals(NpcCommerce, commerce) ||
                    !PlayerStore.IsInstanceExist() || PlayerStore.Instance?.ReferenceKey() != pointer ||
                    store.runID != run || store.saveSlotId != slot) return false;
                npcStepping = true;
                try { commerce.WorldChanged(store); }
                catch (Exception error) { Core.Log?.Error("NPC原货单恢复未完成：" + error); }
                finally { npcStepping = false; }
                return false;
            }, delayMs: 50, intervalMs: 50);
        }
        var stories=NpcStories;
        if (stories != null) BusinessWork.Schedule("npc.stories", () =>
        {
            if (npcObserversStopped || !ReferenceEquals(Current, this) || !ReferenceEquals(NpcStories,stories) ||
                !PlayerStore.IsInstanceExist() || PlayerStore.Instance?.ReferenceKey() != pointer ||
                store.runID != run || store.saveSlotId != slot) return false;
            npcStepping=true;
            try { stories.WorldChanged(store); }
            finally { npcStepping=false; }
            return false;
        },delayMs:50,intervalMs:50);
        var luoxi=LuoxiStory;
        if (luoxi != null) BusinessWork.Schedule("npc.luoxi", () =>
        {
            if (npcObserversStopped || !ReferenceEquals(Current, this) || !ReferenceEquals(LuoxiStory,luoxi) ||
                !PlayerStore.IsInstanceExist() || PlayerStore.Instance?.ReferenceKey() != pointer ||
                store.runID != run || store.saveSlotId != slot) return false;
            npcStepping=true;
            try { luoxi.WorldChanged(store); }
            finally { npcStepping=false; }
            return false;
        },delayMs:50,intervalMs:50);
        var jiangbai=JiangbaiStory;
        if (jiangbai != null) BusinessWork.Schedule("npc.jiangbai", () =>
        {
            if (npcObserversStopped || !ReferenceEquals(Current, this) || !ReferenceEquals(JiangbaiStory,jiangbai) ||
                !PlayerStore.IsInstanceExist() || PlayerStore.Instance?.ReferenceKey() != pointer ||
                store.runID != run || store.saveSlotId != slot) return false;
            npcStepping=true;
            try { jiangbai.WorldChanged(store); }
            finally { npcStepping=false; }
            return false;
        },delayMs:50,intervalMs:50);
        var contact=MysteriousContact;
        if (contact != null) BusinessWork.Schedule("npc.contact", () =>
        {
            if (npcObserversStopped || !ReferenceEquals(Current, this) || !ReferenceEquals(MysteriousContact,contact) ||
                !PlayerStore.IsInstanceExist() || PlayerStore.Instance?.ReferenceKey() != pointer ||
                store.runID != run || store.saveSlotId != slot) return false;
            npcStepping=true;
            try { contact.WorldChanged(store); }
            finally { npcStepping=false; }
            return false;
        },delayMs:50,intervalMs:50);
        var phoneEffects = CollectionEffects;
        if (phoneEffects != null) BusinessWork.Schedule("npc.collection-phone", () =>
        {
            if (npcObserversStopped || !ReferenceEquals(Current, this) || !ReferenceEquals(CollectionEffects, phoneEffects) ||
                !PlayerStore.IsInstanceExist() || PlayerStore.Instance?.ReferenceKey() != pointer ||
                store.runID != run || store.saveSlotId != slot || !ReferenceEquals(phoneEffects.Owner, store)) return false;
            // A real world event retries registration independently of projection
            // revisions. No call cleanup, cooldown publication or polling occurs.
            npcStepping=true;
            try { phoneEffects.Phone.Register(store.PhoneClientDict); }
            finally { npcStepping=false; }
            return false;
        },delayMs:50,intervalMs:50);
        var business = CollectionBusiness;
        if (business != null)
        {
            // Observe once after this event, outside the native callback.
            // Failed source work resumes at a later real event or save boundary.
            // Returning false stops polling; the scheduler preserves a new
            // event received during this step through its Requested flag.
            BusinessWork.Schedule("npc.collection-business", () =>
            {
                if (npcObserversStopped || !ReferenceEquals(Current, this) || !ReferenceEquals(CollectionBusiness, business) ||
                    !PlayerStore.IsInstanceExist() || PlayerStore.Instance?.ReferenceKey() != pointer ||
                    store.runID != run || store.saveSlotId != slot) return false;
                npcStepping = true;
                try { business.WorldChanged(); }
                catch (Exception error) { business.Report("world-event", error); }
                finally { npcStepping = false; }
                return false;
            }, delayMs: 50, intervalMs: 50);
        }
    }

}
