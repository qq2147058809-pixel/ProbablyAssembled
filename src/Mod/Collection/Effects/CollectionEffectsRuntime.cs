using System;
using PCExpansion.Presentation.Workroom;
using System.Linq;
using PCExpansion.FormalR02;

namespace PCExpansion;

// One Driver owns subscriptions, detached projection, native sale scopes and the
// 0512 session. The storage writer remains the only authority for collection data.
internal sealed class CollectionEffectsRuntime
{
    internal sealed class Projection
    {
        internal readonly bool Ready;
        internal readonly long Epoch, StorageRevision, BenefitsRevision, PresentationRevision;
        internal readonly CollectionBenefits.Snapshot Benefits;
        internal readonly CollectionPresentation.Snapshot Presentation;
        internal Projection(bool ready, long epoch, long storageRevision, long benefitsRevision, long presentationRevision,
            CollectionBenefits.Snapshot benefits, CollectionPresentation.Snapshot presentation)
        {
            Ready = ready; Epoch = epoch; StorageRevision = storageRevision; BenefitsRevision = benefitsRevision;
            PresentationRevision = presentationRevision; Benefits = benefits; Presentation = presentation;
        }
    }

    private readonly WorkroomDriver driver;
    private PlayerStore? owner;
    private FormalStorage? writer;
    private string run = "";
    private int slot;
    private long epoch = -1, collectionRevision = -1;
    private bool attached;
    private CollectionEffectsFacts.Captured? facts;
    private Projection current = new(false, -1, -1, 0, 0, CollectionBenefits.Empty,
        CollectionPresentation.Build(CollectionEffectsFacts.Missing));
    internal Projection Current => current;
    internal CollectionPhoneSession Phone { get; }
    internal CollectionCrimeEffects.SaleScope? Sale;
    internal event Action? Changed;
    internal event Action? BenefitsChanged;

    internal CollectionEffectsRuntime(WorkroomDriver driver)
    { this.driver = driver; Phone = new CollectionPhoneSession(this); }

    internal bool IsCurrent => ReferenceEquals(WorkroomDriver.Current, driver) && driver.Enabled &&
        owner != null && ReferenceEquals(NativeGameAccess.ExistingStore, owner) &&
        owner.runID == run && owner.saveSlotId == slot && driver.Storage.State.Epoch == epoch &&
        ReferenceEquals(driver.Storage.Writer, writer) && driver.Storage.SessionMatches(owner);
    internal PlayerStore? Owner => IsCurrent ? owner : null;

    internal void Attach()
    {
        if (attached) return;
        attached = true;
        driver.Storage.State.Changed += StorageChanged;
        driver.Storage.State.CollectionChanged += StorageChanged;
        driver.ServerRoom.Changed += ServerChanged;
        CollectionIntegration.Bind(this);
    }

    internal void SessionReady(PlayerStore store)
    {
        if (!driver.Enabled || !driver.Storage.SessionMatches(store) || !driver.Storage.State.Ready)
            throw new InvalidOperationException("收藏权益必须等待正式保管会话就绪。");
        owner = store; run = store.runID; slot = store.saveSlotId;
        writer = driver.Storage.Writer; epoch = driver.Storage.State.Epoch;
        facts = null; collectionRevision = -1;
        Refresh();
    }

    internal void Refresh() => RefreshCore(false);
    private void StorageChanged() => RefreshCore(false);
    private void ServerChanged() => RefreshCore(true);

    private void RefreshCore(bool serverChanged)
    {
        if (!attached || !IsCurrent) return;
        var state = driver.Storage.State;
        try
        {
            if (!state.Ready) { Unavailable(); return; }
            var stamp = state.CollectionRevision;
            var storageRevision = state.Revision;
            var remap = facts == null || collectionRevision != stamp;
            if (!remap && !serverChanged && current.Ready && current.StorageRevision == storageRevision) return;
            var captured = remap ? CollectionEffectsFacts.FromValidated(state.Collection, state.Items) : facts!;
            var benefits = captured.Benefits;
            var presentation = remap || serverChanged || !current.Ready
                ? CollectionPresentation.Build(captured.Slots, CollectionServerFacts.Locks(captured.Ledger, benefits,
                    driver.ServerRoom.Current, driver.ServerRoom.Ready))
                : current.Presentation;
            var before = current;
            var benefitChange = before.Epoch != epoch || !before.Benefits.Equals(benefits);
            var displayChange = before.Epoch != epoch || !before.Presentation.Equals(presentation);
            facts = captured; collectionRevision = stamp;
            Publish(new Projection(true, epoch, storageRevision,
                before.BenefitsRevision + (benefitChange ? 1 : 0),
                before.PresentationRevision + (displayChange ? 1 : 0), benefits, presentation), benefitChange);
        }
        catch (Exception error)
        {
            Unavailable();
            Report("projection", error);
        }
    }

    private void Publish(Projection next, bool benefitChange)
    {
        current = next;
        // Reentrant listeners may publish a newer projection. Nothing below
        // assigns current or derived facts back to this older value.
        CollectionIntegration.Publish(this, next);
        if (!ReferenceEquals(current, next)) return;
        Phone.Refresh(next);
        if (!ReferenceEquals(current, next)) return;
        if (benefitChange) Notify(BenefitsChanged);
        Notify(Changed);
    }

    private void Unavailable()
    {
        var before = current;
        var empty = CollectionPresentation.Build(CollectionEffectsFacts.Missing);
        var benefitChange = !before.Benefits.Equals(CollectionBenefits.Empty);
        Publish(new Projection(false, before.Epoch, before.StorageRevision,
            before.BenefitsRevision + (benefitChange ? 1 : 0),
            before.PresentationRevision + (before.Presentation.Equals(empty) ? 0 : 1),
            CollectionBenefits.Empty, empty), benefitChange);
    }

    internal void SceneChanged() { if (attached) Phone.CancelSceneCall(); }
    internal void SessionLeaving()
    {
        owner = null; writer = null; run = ""; slot = 0; epoch = -1;
        facts = null; collectionRevision = -1; Sale = null;
        // Publish unavailable before optional native call cleanup. A failing
        // StopCall leaves its exact phone/graph references inside Phone.
        Unavailable();
        Phone.ResetSession();
    }
    internal void Release()
    {
        if (attached)
        {
            attached = false;
            driver.Storage.State.Changed -= StorageChanged;
            driver.Storage.State.CollectionChanged -= StorageChanged;
            driver.ServerRoom.Changed -= ServerChanged;
        }
        try { SessionLeaving(); }
        finally { CollectionIntegration.Unbind(this); }
    }

    internal void OnArrival(WorkroomTransition.Region source, WorkroomTransition.Region target)
    {
        if (source != WorkroomTransition.Region.Shop || target != WorkroomTransition.Region.Workroom || !current.Ready) return;
        try
        {
            var names = current.Presentation.Slots.Where(value => value.EverObtained && value.CanDisplay &&
                !value.IsBroken && !value.IsDisplayed && !value.IsInstalled && value.NameKey != null)
                .Select(value => LanguageText.Get(value.NameKey!)).ToArray();
            if (names.Length != 0) OperationNotices.Show(LanguageText.Get("collection.ui.idle_notice", string.Join("、", names)),
                allowNativeFallback: false);
        }
        catch (Exception error) { Report("idle-notice", error); }
    }

    private void Notify(Action? listeners)
    {
        if (listeners == null) return;
        foreach (Action listener in listeners.GetInvocationList())
            try { listener(); } catch (Exception error) { Report("subscriber", error); }
    }
    internal void Report(string phase, Exception error)
    { try { Core.Log?.Warning("收藏权益 " + phase + "：" + error.Message); } catch { } }
}
