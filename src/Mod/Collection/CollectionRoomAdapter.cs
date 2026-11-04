using System;
using System.Globalization;
using System.Linq;
using PCExpansion.Logic.Collection;
using PCExpansion.Logic.Workroom;

namespace PCExpansion;

internal sealed class CollectionRoomAdapter : ICollectionRoomAdapter
{
    private readonly WorkroomDriver driver;
    private WorkroomStorageState State => driver.Storage.State;
    internal CollectionRoomAdapter(WorkroomDriver driver) { this.driver = driver; }
    public bool RecoverOthers() => driver.Placement.RecoverPending() && driver.CashRepair.RecoverPending() &&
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
        ReferenceEquals(WorkroomDriver.Current, driver) && driver.Enabled &&
        ReferenceEquals(NativeGameAccess.ExistingStore, context.Owner) && context.Owner is PlayerStore owner &&
        owner.runID == context.Run && owner.saveSlotId == context.Slot &&
        driver.Storage.SessionMatches(owner) && State.Epoch == context.Epoch;
    public bool IsCurrent(CollectionRoomContext context) => SessionCurrent(context) && State.Ready &&
        State.Revision == context.Revision && driver.CollectionEffects.Current.Ready &&
        driver.CollectionEffects.Current.BenefitsRevision == context.BenefitsRevision &&
        driver.CollectionEffects.Current.PresentationRevision == context.PresentationRevision &&
        LanguageText.LocaleCode == context.Locale && !driver.Storage.CandidateCleanupPending;

    private sealed class Facts : ICollectionRoomFacts
    {
        public CollectionRoomContext Context { get; }
        public CollectionRoomInput Input { get; }
        internal readonly WorkroomStorageState.Record? Source;
        internal Facts(CollectionRoomContext context, CollectionRoomInput input, WorkroomStorageState.Record? source)
        { Context = context; Input = input; Source = source; }
    }
    public ICollectionRoomFacts? Capture(CollectionRoomContext context)
    {
        if (!IsCurrent(context)) return null;
        var entry = State.Collection.Entries.SingleOrDefault(value => value.TypeId == context.TypeId &&
            value.InstanceId == context.InstanceId);
        var record = entry == null ? null : State.Find(entry.RecordId);
        var input = Input(context.TypeId, entry, record,
            CollectionServerFacts.ReadTransferFacts(context.TypeId, false));
        return IsCurrent(context) ? new Facts(context, input, record) : null;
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
            var next = adapter.State.Items.ToList();
            var replacement = WorkroomStorageState.Copy(source,
                action == CollectionRoomAction.Display ? CollectionCustodyRules.DisplayPlace : "box",
                action == CollectionRoomAction.Display ? CollectionCatalog.Find(facts.Context.TypeId)!.SlotIndex.ToString(CultureInfo.InvariantCulture) : "");
            replacement.X = replacement.Y = 0;
            next[next.FindIndex(record => record.Id == source.Id)] = replacement;
            proof = adapter.driver.Storage.PrepareExternalReplacement(next, facts.Context.Epoch, facts.Context.Revision);
            if (!Current()) return false;
            adapter.driver.Storage.ApplyExternalPublication(proof);
            BusinessRuntime.Wake();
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
