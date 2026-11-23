using System;
using System.Collections.Generic;
using System.Linq;
using PCExpansion.Logic.Collection;
using PCExpansion.Logic.Workroom;

namespace PCExpansion;

// One synchronous reward attempt owns its candidate. Failed attempts end here;
// healthy scavenging exposures are settled once when the player leaves.
internal sealed partial class CollectionRewardRuntime
{
    private enum Phase { Reserve, Build, SnapshotCleanup, Attach, Deliver, Receive, External, Box, Exposure, CleanupOnly, Finished }
    private sealed class Work
    {
        internal readonly CollectionRewardContext Context;
        internal readonly string Type, Source;
        internal readonly bool Broken;
        internal readonly RewardChannel Channel;
        internal Phase Phase, AfterPhase;
        internal FormalStoragePublication? Proof;
        internal WorkroomStorageState.Record? Record;
        internal WorkroomItemCodec.Candidate? Candidate;
        internal GameGridInventory? Target;
        internal bool ExpelAttempted;
        internal string SafetyDiagnostic = "";
        internal Exposure? Exposure;
        internal Work(CollectionRewardContext context, string type, string source, bool broken, Phase phase)
        {
            Context = context; Type = type; Source = source; Broken = broken; Phase = phase;
            Channel = source.StartsWith("scavenge:", StringComparison.Ordinal) ? RewardChannel.Scavenging :
                source.StartsWith("box:", StringComparison.Ordinal) ? RewardChannel.Storage :
                (source.StartsWith("quest:", StringComparison.Ordinal) || source == CollectionBusinessRuntime.FishGiftSource)
                    ? RewardChannel.QuestDesk : RewardChannel.Counter;
        }
    }
    private sealed class Exposure
    {
        internal readonly CollectionRewardContext Context;
        internal readonly string Type, Source, Record;
        internal readonly WorkroomItemCodec.Candidate Candidate;
        internal readonly GameGridInventory Ground;
        internal Exposure(Work work)
        {
            Context = work.Context; Type = work.Type; Source = work.Source; Record = work.Record!.Id;
            Candidate = work.Candidate!; Ground = work.Target!;
        }
    }

    private readonly CollectionRewardAdapter adapter;
    private readonly Dictionary<string, Exposure> exposures = new(StringComparer.Ordinal);
    private readonly HashSet<string> noSpaceNotices = new(StringComparer.Ordinal);
    private bool executing;
    private object? operation;
    private Work? active;
    internal CollectionRewardRuntime(CollectionRewardAdapter adapter) { this.adapter = adapter; }
    internal bool Pending => executing || active != null;
    internal int ExposureCount => exposures.Count;
    internal bool OwnsOperation(object lease) => executing && ReferenceEquals(operation, lease);
    internal bool RecoveringCleanup => false;
    internal bool IsExposed(string recordId) => exposures.ContainsKey(recordId);
    internal bool IsUnclaimed(int nativeId, UiReference custodian) => exposures.Values.Any(exposure =>
        adapter.IsCurrent(exposure.Context) && !exposure.Candidate.Cleaned && exposure.Candidate.SameOwner &&
        exposure.Candidate.Root.uniqueId == nativeId && exposure.Candidate.Root.ReferenceKey() == custodian);

    // Source completion is distinct from acquisition. A failed factory or
    // delivery is no longer claimable; normal pending capacity is still open.
    internal bool SourceFinished(string typeId)
    {
        var type = CollectionProgress.Type(typeId);
        var ledger = adapter.State.Collection;
        var entry = ledger.Entries.Find(value => value.TypeId == type);
        return entry != null && (entry.EverObtained ||
            ledger.Progress.Data.TryGetValue(CollectionRewardAdapter.AttemptKey(type), out var phase) &&
            (phase == "true" || phase == "\"build\"" && entry.Status == "reserved"));
    }

    internal RewardOutcome Request(string typeId, string sourceId, bool broken = false)
    {
        return RequestCore(typeId, sourceId, broken);
    }
    internal RewardOutcome Claim(string typeId, string sourceId) => RequestCore(typeId, sourceId, null);
    // Joint task rewards plan real frozen snapshots before either item is placed.
    // Preparation never accepts an item or falls back to box.
    internal bool TryPrepareQuestReward(string typeId, string sourceId, out WorkroomItemCodec.Snapshot? snapshot)
    {
        snapshot = null;
        if (Pending || !sourceId.StartsWith("quest:", StringComparison.Ordinal)) return false;
        var result = RequestCore(typeId, sourceId, false, prepareOnly: true);
        if (result == RewardOutcome.Delivered) return true;
        if (result != RewardOutcome.Waiting || Pending) return false;
        var context = adapter.ReadContext();
        if (context == null) return false;
        var entry = adapter.Entry(CollectionProgress.Type(typeId));
        if (entry == null || entry.SourceId != sourceId || entry.Status != "pending") return false;
        snapshot = adapter.Record(entry.RecordId)?.Item;
        adapter.RequireCurrent(context);
        return snapshot != null;
    }
    private RewardOutcome RequestCore(string typeId, string sourceId, bool? requestedBroken, bool prepareOnly = false)
    {
        if (executing) return RewardOutcome.Refused;
        var definition = CollectionCatalog.Find(CollectionProgress.Type(typeId));
        if (definition == null || string.IsNullOrWhiteSpace(sourceId) || requestedBroken == true && definition.BrokenId == null) return RewardOutcome.Refused;
        var type = definition.TypeId;
        if (active != null && (active.Type != type || active.Source != sourceId || requestedBroken.HasValue && active.Broken != requestedBroken.Value)) return RewardOutcome.Refused;
        return Run(() =>
        {
            var work = active;
            if (work == null)
            {
                if (adapter.CleanupPending) return RewardOutcome.Waiting;
                var context = adapter.ReadContext();
                if (context == null) return RewardOutcome.Refused;
                var entry = adapter.Entry(type);
                var broken = requestedBroken ?? (entry?.SourceCondition == "broken");
                if (requestedBroken == null && (entry == null || entry.SourceId != sourceId)) return RewardOutcome.Refused;
                var prepare = CollectionReward.Prepare(entry != null,
                    entry?.SourceId == sourceId, entry?.SourceCondition == (broken ? "broken" : "intact"),
                    entry?.Status ?? "", entry?.EverObtained == true);
                if (prepare == RewardPreparation.Refused) return RewardOutcome.Refused;
                if (prepare == RewardPreparation.Delivered) return RewardOutcome.Delivered;
                if (entry != null && IsExposed(entry.RecordId)) return RewardOutcome.Exposed;
                // The existing durable reservation records the sole factory attempt.
                // Pending snapshots waiting for normal capacity can still be delivered.
                if (entry?.Status == "reserved" && adapter.FactoryAttempted(type) || adapter.Attempted(type)) return RewardOutcome.Refused;
                work = new Work(context, type, sourceId, broken,
                    prepare == RewardPreparation.Reserve ? Phase.Reserve :
                    prepare == RewardPreparation.CreateSnapshot ? Phase.Build : Phase.Deliver);
                active = work;
            }
            return Advance(work, explicitRequest: true, prepareOnly: prepareOnly);
        });
    }

    private bool OwnerCurrent()
    {
        if (active != null) return adapter.IsCurrent(active.Context);
        foreach (var exposure in exposures.Values) return adapter.IsCurrent(exposure.Context);
        return true;
    }

    internal bool RecoveringOriginal { get; private set; }
    private RewardOutcome RunOriginal(Func<RewardOutcome> action)
    {
        if (active == null && exposures.Count == 0) return RewardOutcome.Refused;
        var previous = RecoveringOriginal;
        RecoveringOriginal = true;
        try { return Run(action); }
        finally { RecoveringOriginal = previous; }
    }
    private RewardOutcome Run(Func<RewardOutcome> action)
    {
        if (executing) return RewardOutcome.Refused;
        executing = true; operation = new object();
        var result = RewardOutcome.Refused;
        try
        {
            if (!OwnerCurrent())
            {
                if (active != null) ReportUnresolved(active, "session-mismatch");
                return RewardOutcome.Unknown;
            }
            adapter.TryRun(operation, () => result = action());
        }
        catch (Exception error)
        {
            Report("operation-ended", error);
            if (result != RewardOutcome.Delivered && result != RewardOutcome.Exposed)
                result = RewardOutcome.Failed;
        }
        finally
        {
            active = null; operation = null; executing = false;
        }
        return result;
    }

    private RewardOutcome Advance(Work work, bool explicitRequest, bool prepareOnly = false)
    {
        adapter.RequireCurrent(work.Context);
        while (true)
        {
            adapter.RequireCurrent(work.Context);
            switch (work.Phase)
            {
                case Phase.Reserve:
                    if (!Publish(work, adapter.Reserve(work.Context, work.Type, work.Source, work.Broken), Phase.Build)) return PublicationOutcome(work);
                    break;
                case Phase.Build:
                    if (!explicitRequest && work.Candidate == null)
                    { active = null; return RewardOutcome.Waiting; }
                    if (!adapter.FactoryAttempted(work.Type) &&
                        !Publish(work, adapter.Attempt(work.Context, work.Type, delivery: false), Phase.Build)) return PublicationOutcome(work);
                    if (work.Candidate == null)
                    {
                        var definition = CollectionCatalog.Find(work.Type)!;
                        work.Candidate = adapter.CreateNew(work.Broken ? definition.BrokenId! : definition.IntactId);
                        adapter.RequireCurrent(work.Context);
                    }
                    var snapshot = adapter.Capture(work.Candidate);
                    // Keep the captured identity before cleanup or any later callback.
                    work.Record = new WorkroomStorageState.Record { Place = CollectionCustodyRules.PendingPlace,
                        Slot = CollectionCatalog.Find(work.Type)!.SlotIndex.ToString(System.Globalization.CultureInfo.InvariantCulture), Item = snapshot };
                    work.Phase = Phase.SnapshotCleanup;
                    adapter.RequireCurrent(work.Context);
                    break;
                case Phase.SnapshotCleanup:
                    adapter.Destroy(work.Candidate!);
                    adapter.RequireCurrent(work.Context);
                    work.Candidate = null; work.Phase = Phase.Attach;
                    break;
                case Phase.Attach:
                    if (!Publish(work, adapter.Attach(work.Context, work.Type, work.Source, work.Record!), Phase.Deliver)) return PublicationOutcome(work);
                    break;
                case Phase.Deliver:
                    var entry = adapter.Entry(work.Type) ?? throw new InvalidOperationException("收藏预约记录缺失。");
                    if (entry.SourceId != work.Source) throw new InvalidOperationException("收藏奖励来源变化。");
                    if (entry.EverObtained) return Finish(work, RewardOutcome.Delivered);
                    work.Record = adapter.Record(entry.RecordId) ?? throw new InvalidOperationException("收藏待领取快照缺失。");
                    if (entry.Status != "pending" || work.Record.Place != CollectionCustodyRules.PendingPlace)
                        throw new InvalidOperationException("收藏待领取归属改变。");
                    if (!explicitRequest || prepareOnly)
                    {
                        // No native candidate has been acquired: the durable pending
                        // record may wait without blocking unrelated earned rewards.
                        active = null; return RewardOutcome.Waiting;
                    }
                    if (work.Channel == RewardChannel.Storage)
                    {
                        if (!Publish(work, adapter.Attempt(work.Context, work.Type), Phase.Box)) return PublicationOutcome(work);
                        break;
                    }
                    work.Target = work.Channel == RewardChannel.Scavenging ? adapter.ScavengingInventory() :
                        work.Channel == RewardChannel.QuestDesk ? adapter.QuestDesk() : adapter.Counter();
                    var ready = work.Channel == RewardChannel.Scavenging ? work.Target != null : adapter.CounterReady();
                    var canInsert = ready && work.Target != null && adapter.CanInsert(work.Target);
                    var fits = canInsert && adapter.Fits(work.Target!, work.Record.Item);
                    adapter.RequireCurrent(work.Context);
                    var destination = CollectionReward.Destination(work.Channel, ready, canInsert, fits);
                    if (destination == RewardDestination.Wait)
                    {
                        active = null;
                        if (work.Channel == RewardChannel.QuestDesk) Present(adapter.QuestDeskUnavailable);
                        if (work.Channel == RewardChannel.Scavenging && ready && canInsert && !fits && noSpaceNotices.Add(entry.InstanceId))
                            Present(() => adapter.NoSpace(work.Type));
                        return RewardOutcome.Waiting;
                    }
                    var deliveryPhase = destination == RewardDestination.Box ? Phase.Box : Phase.Receive;
                    if (!Publish(work, adapter.Attempt(work.Context, work.Type), deliveryPhase)) return PublicationOutcome(work);
                    break;
                case Phase.Receive:
                    if (work.Candidate == null)
                    {
                        if (!explicitRequest) { active = null; return RewardOutcome.Waiting; }
                        adapter.RequireCurrent(work.Context);
                        work.Candidate = adapter.Restore(work.Record!.Item);
                        adapter.RequireCurrent(work.Context);
                    }
                    var presence = ObserveNative(work, work.Candidate, work.Target);
                    adapter.RequireCurrent(work.Context);
                    if (presence == RewardNativePresence.Placed)
                    {
                        if (work.Channel == RewardChannel.Scavenging)
                        {
                            var exposure = new Exposure(work);
                            if (exposures.TryGetValue(exposure.Record, out var old) && !ReferenceEquals(old.Candidate, exposure.Candidate))
                                throw new InvalidOperationException("同一拾荒快照已有另一曝光原物。");
                            exposures[exposure.Record] = exposure;
                            return Finish(work, RewardOutcome.Exposed);
                        }
                        work.Phase = Phase.External; break;
                    }
                    if (presence == RewardNativePresence.Unknown) return RewardOutcome.Unknown;
                    if (!explicitRequest) return PauseDetachedDelivery(work);
                    // The durable attempt was written before this single native action.
                    if (work.Channel == RewardChannel.QuestDesk)
                    {
                        adapter.OwnQuestReward(work.Candidate);
                        adapter.RequireCurrent(work.Context);
                    }
                    var marker = adapter.Marker(work.Target!, work.Candidate, work.Record!.Item, work.Channel == RewardChannel.QuestDesk);
                    adapter.RequireCurrent(work.Context);
                    if (marker == null) return PauseDetachedDelivery(work);
                    try
                    {
                        adapter.Accept(marker);
                    }
                    catch (Exception error) { Report("native-accept", error); }
                    adapter.RequireCurrent(work.Context);
                    presence = ObserveNative(work, work.Candidate, work.Target);
                    adapter.RequireCurrent(work.Context);
                    if (presence != RewardNativePresence.Placed)
                        return presence == RewardNativePresence.Unknown ? RewardOutcome.Unknown : PauseDetachedDelivery(work);
                    // A new observation phase, never a second Accept in recovery.
                    explicitRequest = false;
                    break;
                case Phase.External:
                    var proof = adapter.Transferred(work.Context, work.Record!.Id, work.Candidate!.Root);
                    adapter.RequireCurrent(work.Context);
                    if (!Publish(work, proof, Phase.Finished)) return PublicationOutcome(work);
                    break;
                case Phase.Box:
                    adapter.RequireCurrent(work.Context);
                    if (!Publish(work, adapter.Box(work.Context, work.Type, work.Source, work.Record!), Phase.Finished)) return PublicationOutcome(work);
                    break;
                case Phase.Exposure:
                    return AdvanceExposure(work, explicitRequest);
                case Phase.CleanupOnly:
                    adapter.Destroy(work.Candidate!);
                    adapter.RequireCurrent(work.Context);
                    if (work.Exposure != null)
                    {
                        // A healthy unclaimed exposure keeps its frozen pending
                        // snapshot. Only proven detach and destruction reopen
                        // presentation; failed or unknown cleanup stays attempted.
                        if (!Publish(work, adapter.Attempt(work.Context, work.Type, delivery: false), Phase.CleanupOnly))
                            return PublicationOutcome(work);
                        exposures.Remove(work.Exposure.Record);
                    }
                    work.Candidate = null;
                    active = null; return RewardOutcome.Waiting;
                case Phase.Finished:
                    if (work.Exposure != null) exposures.Remove(work.Exposure.Record);
                    return Finish(work, RewardOutcome.Delivered);
                default: throw new InvalidOperationException("收藏奖励阶段无效。");
            }
        }
    }

    private RewardNativePresence ObserveNative(Work work, WorkroomItemCodec.Candidate candidate, GameGridInventory? target)
    {
        RewardNativePresence presence;
        try { presence = adapter.Observe(candidate, target); }
        catch (Exception error)
        {
            ReportUnresolved(work, adapter.ObservationReason, error);
            throw;
        }
        if (presence == RewardNativePresence.Unknown) ReportUnresolved(work, adapter.ObservationReason);
        else work.SafetyDiagnostic = "";
        return presence;
    }
    private void ReportUnresolved(Work work, string reason, Exception? error = null)
    {
        var key = work.Phase + "/" + reason;
        if (work.SafetyDiagnostic == key) return;
        work.SafetyDiagnostic = key;
        Report("operation-ended", new InvalidOperationException("reward-ended; phase=" + work.Phase +
            "; reason=" + reason + "; type=" + work.Type + "; source=" + work.Source, error));
    }

    private RewardOutcome PauseDetachedDelivery(Work work)
    {
        // A proven detached shell can be cleaned once. The attempted source is
        // retained in the ledger, so neither save nor another click restores it.
        adapter.Destroy(work.Candidate!);
        active = null;
        if (work.Channel == RewardChannel.QuestDesk) Present(adapter.QuestDeskUnavailable);
        return RewardOutcome.Failed;
    }
    private bool Publish(Work work, FormalStoragePublication proof, Phase after)
    {
        adapter.RequireCurrent(work.Context);
        work.Proof = proof; work.AfterPhase = after;
        try { adapter.Apply(proof); }
        catch (Exception error) { Report("publication", error); }
        return ObservePublication(work) is RewardOutcome.Delivered or RewardOutcome.Waiting;
    }
    private RewardOutcome ObservePublication(Work work)
    {
        if (work.Proof == null) return RewardOutcome.Failed;
        CashRepairOutcome outcome;
        try { outcome = adapter.Inspect(work.Context, work.Proof); }
        catch (Exception error)
        {
            ReportUnresolved(work, "publication-inspection-failed", error);
            return RewardOutcome.Unknown;
        }
        if (outcome == CashRepairOutcome.Unknown)
        {
            ReportUnresolved(work, adapter.IsCurrent(work.Context)
                ? "publication-image-unconfirmed" : "publication-session-mismatch");
            return RewardOutcome.Unknown;
        }
        work.SafetyDiagnostic = "";
        work.Proof = null;
        if (outcome == CashRepairOutcome.NotCommitted)
        {
            return RewardOutcome.Failed;
        }
        work.Phase = work.AfterPhase;
        // Refresh only this same successful publication, never on a later save.
        adapter.Refresh(work.Context);
        return work.Phase == Phase.Finished ? RewardOutcome.Delivered : RewardOutcome.Waiting;
    }
    private static RewardOutcome PublicationOutcome(Work work) => work.Proof != null ? RewardOutcome.Unknown : RewardOutcome.Failed;
    private RewardOutcome Finish(Work work, RewardOutcome outcome)
    {
        adapter.RequireCurrent(work.Context);
        if (!ReferenceEquals(active, work)) throw new InvalidOperationException("收藏奖励原履约者已改变。");
        active = null;
        if (work.Exposure == null)
            Present(() => adapter.Notify(work.Type, work.Channel, work.Phase == Phase.Finished && work.Candidate == null));
        Present(BusinessRuntime.Wake);
        return outcome;
    }

    internal bool RecoverPending() => !executing;
    private bool PrepareReturnAssets() => !executing;
    internal void SessionReady()
    {
        if (active != null || executing) throw new InvalidOperationException("旧收藏交接尚未结束。");
        SessionLeaving();
    }
    internal void SessionLeaving()
    {
        // Retirement drops old-scene observations, never operates on its native
        // objects or lets their context hold a newly admitted session hostage.
        active = null;
        exposures.Clear(); noSpaceNotices.Clear();
    }
    internal bool BeforeSave()
    {
        return !executing;
    }
    internal bool BeforeSessionChange()
    {
        if (executing) return false;
        return PrepareReturnAssets() && SettleExposures();
    }
    internal void OnSceneChanged()
    {
        // Scene/UI lifetime never owns or clears a candidate, exposure or proof.
        // A new presentation may show a no-space notice again.
        noSpaceNotices.Clear();
    }

    private bool SettleExposures()
    {
        if (executing) return false;
        foreach (var exposure in exposures.Values.ToArray())
        {
            RunOriginal(() =>
            {
                adapter.RequireCurrent(exposure.Context);
                var entry = adapter.Entry(exposure.Type) ?? throw new InvalidOperationException("拾荒曝光预约缺失。");
                var work = new Work(exposure.Context, exposure.Type, exposure.Source, entry.SourceCondition == "broken", Phase.Exposure)
                { Record = adapter.Record(exposure.Record), Candidate = exposure.Candidate, Target = exposure.Ground, Exposure = exposure };
                active = work;
                return Advance(work, explicitRequest: true);
            });
            exposures.Remove(exposure.Record);
        }
        return true;
    }
    private RewardOutcome AdvanceExposure(Work work, bool explicitRequest)
    {
        var exposure = work.Exposure!;
        var candidate = exposure.Candidate;
        if (candidate.Cleaned)
        { exposures.Remove(exposure.Record); active = null; return RewardOutcome.Waiting; }
        var presence = ObserveNative(work, candidate, exposure.Ground);
        adapter.RequireCurrent(work.Context);
        if (presence == RewardNativePresence.Unknown) return RewardOutcome.Unknown;
        if (presence == RewardNativePresence.Detached)
        {
            if (!work.ExpelAttempted) return RewardOutcome.Unknown;
            work.Phase = Phase.CleanupOnly;
            return Advance(work, explicitRequest: false);
        }
        if (!adapter.OnGround(candidate.Root, exposure.Ground))
        {
            work.Phase = Phase.External;
            return Advance(work, explicitRequest: false);
        }
        if (!explicitRequest) return RewardOutcome.Waiting;
        var source = candidate.Root.parentInventory!;
        work.ExpelAttempted = true;
        try { adapter.Expel(source, candidate.Root); }
        catch (Exception error) { Report("ground-detach", error); }
        adapter.RequireCurrent(work.Context);
        presence = ObserveNative(work, candidate, exposure.Ground);
        adapter.RequireCurrent(work.Context);
        if (presence != RewardNativePresence.Detached)
            return presence == RewardNativePresence.Unknown ? RewardOutcome.Unknown : RewardOutcome.Waiting;
        work.Phase = Phase.CleanupOnly;
        return Advance(work, explicitRequest: false);
    }

    internal void AdvanceEarned()
    {
        if (Pending || !OwnerCurrent() || !adapter.State.Ready) return;
        foreach (var entry in adapter.State.Collection.Entries.Where(value => !value.EverObtained).ToArray())
        {
            if (IsExposed(entry.RecordId) || adapter.Attempted(entry.TypeId)) continue;
            if (entry.SourceId.StartsWith("box:", StringComparison.Ordinal))
            {
                if (!int.TryParse(entry.SourceId.Substring(4), out var id) ||
                    !adapter.State.Collection.Progress.Boxes.TryGetValue(id, out var box) || !box.Opened) continue;
            }
            else if (!entry.SourceId.StartsWith("scavenge:", StringComparison.Ordinal)) continue;
            Request(entry.TypeId, entry.SourceId, entry.SourceCondition == "broken");
            if (Pending) break;
        }
    }
    private void Present(Action effect)
    { try { effect(); } catch (Exception error) { Report("feedback", error); } }
    internal void Report(string phase, Exception error) => adapter.Report(phase, error);
}
