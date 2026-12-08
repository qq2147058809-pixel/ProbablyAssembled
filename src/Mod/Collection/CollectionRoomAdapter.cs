using System;
using System.Globalization;
using System.Linq;
using PCExpansion.Logic.Collection;
using PCExpansion.Logic.Workroom;

namespace PCExpansion;

internal sealed class CollectionRoomAdapter : ICollectionRoomAdapter
{
    internal const string GalleryDisplayPlace = GalleryCustody.DisplayPlace;
    private readonly WorkroomDriver driver;
    private WorkroomStorageState State => driver.Storage.State;
    internal CollectionRoomAdapter(WorkroomDriver driver) { this.driver = driver; }
    public bool RecoverOthers() => driver.Placement.RecoverPending() &&
        driver.PartProcessing.RecoverPending() && driver.Recycling.RecoverPending() &&
        driver.ComponentAssembly.RecoverPending() && driver.MachineAssembly.RecoverPending() &&
        WorkroomDriver.RecoverRepairPublication();
    public bool TryRunCommand(object lease, Action action) =>
        driver.Storage.TryRunCollectionRoomCommand(driver.CollectionRoom, lease, action);
    public CollectionRoomContext? ReadContext(string typeId, string instanceId, long epoch)
    {
        var owner = NativeGameAccess.ExistingStore;
        if (!ReferenceEquals(WorkroomDriver.Current, driver) || !driver.Enabled || owner == null ||
            !driver.Storage.SessionMatches(owner) || !State.Ready || State.Epoch != epoch ||
            !driver.CollectionEffects.Current.Ready || driver.Storage.CandidateCleanupPending) return null;
        return new CollectionRoomContext(owner, owner.runID, owner.saveSlotId, epoch, State.Revision,
            driver.CollectionEffects.Current.BenefitsRevision, driver.CollectionEffects.Current.PresentationRevision, typeId, instanceId, LanguageText.LocaleCode);
    }
    private bool SessionCurrent(CollectionRoomContext context) =>
        ReferenceEquals(WorkroomDriver.Current, driver) &&
        ReferenceEquals(NativeGameAccess.ExistingStore, context.Owner) && context.Owner is PlayerStore owner &&
        owner.runID == context.Run && owner.saveSlotId == context.Slot &&
        driver.Storage.SessionMatches(owner) && State.Epoch == context.Epoch;
    public bool IsCurrent(CollectionRoomContext context) => driver.Enabled && SessionCurrent(context) && State.Ready &&
        State.Revision == context.Revision && driver.CollectionEffects.Current.Ready &&
        driver.CollectionEffects.Current.BenefitsRevision == context.BenefitsRevision &&
        driver.CollectionEffects.Current.PresentationRevision == context.PresentationRevision &&
        LanguageText.LocaleCode == context.Locale && !driver.Storage.CandidateCleanupPending;

    private sealed class Facts : ICollectionRoomFacts
    {
        public CollectionRoomContext Context { get; }
        public CollectionRoomPlan Plan { get; }
        internal readonly WorkroomStorageState.Record? Source;
        internal Facts(CollectionRoomContext context, CollectionRoomPlan plan, WorkroomStorageState.Record? source)
        { Context = context; Plan = plan; Source = source; }
    }
    public ICollectionRoomFacts? Capture(CollectionRoomContext context)
    {
        if (!IsCurrent(context)) return null;
        if (GalleryCatalog.Find(context.TypeId) is { } model)
        {
            if (!GalleryContent.Enabled) return null;
            var source = State.Find(context.InstanceId);
            if (source == null || source.Item.Identifier != model.Id) return null;
            return new Facts(context, GalleryPlan(model, source), source);
        }
        var entry = State.Collection.Entries.SingleOrDefault(value => value.TypeId == context.TypeId &&
            value.InstanceId == context.InstanceId);
        var record = entry == null ? null : State.Find(entry.RecordId);
        var input = Input(context.TypeId, entry, record,
            CollectionServerFacts.ReadTransferFacts(context.TypeId, false));
        return IsCurrent(context) ? new Facts(context, CollectionRoom.Quote(input), record) : null;
    }
    private CollectionRoomInput Input(string typeId, CollectionLedger.Entry? entry,
        WorkroomStorageState.Record? record, CollectionTransferFacts transfer)
    {
        var definition = CollectionCatalog.Find(typeId);
        var root = record != null && definition?.TypeId == typeId &&
            record.Item.Identifier == (entry?.Condition == "broken" ? definition.BrokenId : definition.IntactId);
        var place = record?.Place switch { "room" => CollectionRoomPlace.Room, "box" => CollectionRoomPlace.Box,
            CollectionCustodyRules.DisplayPlace => CollectionRoomPlace.Display, _ => CollectionRoomPlace.Other };
        return new CollectionRoomInput(typeId, entry?.Status == "owned", root, place, transfer);
    }
    private CollectionRoomPlan GalleryPlan(GalleryCatalog.Definition model, WorkroomStorageState.Record record)
    {
        var slot = model.Index.ToString(CultureInfo.InvariantCulture);
        var place = record.Place switch
        {
            "room" => CollectionRoomPlace.Room,
            "box" => CollectionRoomPlace.Box,
            GalleryDisplayPlace when record.Slot == slot => CollectionRoomPlace.Display,
            _ => CollectionRoomPlace.Other
        };
        var occupied = place != CollectionRoomPlace.Display &&
            State.Items.Any(value => value.Place == GalleryDisplayPlace && value.Slot == slot);
        return CollectionRoom.QuoteGallery(place, occupied);
    }

    public ICollectionRoomCommand CreateCommand(ICollectionRoomFacts facts, CollectionRoomAction action, Func<bool> active) =>
        new Command(this, (Facts)facts, action, active);

    private sealed class Command : ICollectionRoomCommand
    {
        private readonly CollectionRoomAdapter adapter;
        private readonly Facts facts;
        private readonly CollectionRoomAction action;
        private readonly Func<bool> active;
        private FormalStoragePublication? proof;
        private bool attempted;
        public string Refusal { get; private set; } = "unavailable";
        internal Command(CollectionRoomAdapter adapter, Facts facts, CollectionRoomAction action, Func<bool> active)
        { this.adapter = adapter; this.facts = facts; this.action = action; this.active = active; }
        private bool Current() => active() && adapter.IsCurrent(facts.Context) && facts.Source != null &&
            ReferenceEquals(adapter.State.Find(facts.Source.Id), facts.Source);
        public bool Commit()
        {
            if (attempted) throw new InvalidOperationException("收藏室命令不能重放。");
            attempted = true;
            if (!Current()) return false;
            if (GalleryCatalog.Find(facts.Context.TypeId) is { } gallery)
            {
                if (!GalleryContent.Enabled) return false;
                Refusal = adapter.GalleryPlan(gallery, facts.Source!).Refusal(action);
                return Refusal.Length == 0 && Publish(GalleryDisplayPlace, gallery.Index);
            }
            // E5/Doctor withdrawal performs the real server Update. Native/event
            // callbacks may replace this session or revoke its displayed ticket.
            var transfer = CollectionServerFacts.ReadTransferFacts(facts.Context.TypeId, action == CollectionRoomAction.Withdraw);
            if (!Current()) return false;
            var ledger = adapter.State.Collection;
            var entry = ledger.Entries.SingleOrDefault(value => value.TypeId == facts.Context.TypeId &&
                value.InstanceId == facts.Context.InstanceId);
            var source = facts.Source!;
            var fresh = CollectionRoom.Quote(adapter.Input(facts.Context.TypeId, entry, source, transfer));
            Refusal = fresh.Refusal(action);
            if (Refusal.Length != 0) return false;
            return Publish(CollectionCustodyRules.DisplayPlace, CollectionCatalog.Find(facts.Context.TypeId)!.SlotIndex);
        }

        private bool Publish(string displayPlace, int slot)
        {
            var source = facts.Source!;
            var next = adapter.State.Items.ToList();
            var replacement = WorkroomStorageState.Copy(source,
                action == CollectionRoomAction.Display ? displayPlace : "box",
                action == CollectionRoomAction.Display ? slot.ToString(CultureInfo.InvariantCulture) : "");
            replacement.X = replacement.Y = 0;
            next[next.FindIndex(record => record.Id == source.Id)] = replacement;
            proof = adapter.driver.Storage.PrepareExternalReplacement(next, facts.Context.Epoch, facts.Context.Revision);
            if (!Current()) return false;
            adapter.driver.Storage.ApplyExternalPublication(proof);
            if (displayPlace != GalleryDisplayPlace) BusinessRuntime.Wake();
            return true;
        }
        public RepairPublicationState Inspect()
        {
            if (proof == null) return RepairPublicationState.NotCommitted;
            if (!adapter.SessionCurrent(facts.Context)) return RepairPublicationState.Unknown;
            var state = adapter.driver.Storage.InspectForwardPublication(proof);
            if (!adapter.SessionCurrent(facts.Context)) return RepairPublicationState.Unknown;
            return state == CashRepairOutcome.Committed ? RepairPublicationState.Committed :
                state == CashRepairOutcome.NotCommitted ? RepairPublicationState.NotCommitted : RepairPublicationState.Unknown;
        }
    }

    public string Text(string reason) => reason is "contracts" or "capacity" ?
        LanguageText.Get("collection.lock." + reason) : LanguageText.Get("collection.ui.unavailable");
    public void Report(string phase, Exception error) => Core.Log?.Warning("收藏室处理 " + phase + "：" + error);
}
