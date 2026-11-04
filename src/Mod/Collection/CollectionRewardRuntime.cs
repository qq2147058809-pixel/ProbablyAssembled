using System;
using System.Collections.Generic;
using System.Linq;
using PCExpansion.Logic.Collection;
using PCExpansion.Logic.Workroom;

namespace PCExpansion;

// The driver owns durable-reservation coordination, one active native candidate,
// all healthy scavenging exposures, and the original return attempt. A UI never
// owns an asset receipt, and an exposure alone is not a global transaction lock.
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
        internal bool ExpelAttempted, RetryPublication;
        internal Exposure? Exposure;
        internal Work(CollectionRewardContext context, string type, string source, bool broken, Phase phase)
        {
            Context = context; Type = type; Source = source; Broken = broken; Phase = phase;
            Channel = source.StartsWith("scavenge:", StringComparison.Ordinal) ? RewardChannel.Scavenging :
                source.StartsWith("box:", StringComparison.Ordinal) ? RewardChannel.Storage :
                source.StartsWith("quest:", StringComparison.Ordinal) ? RewardChannel.QuestDesk : RewardChannel.Counter;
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
    internal bool Pending => executing || active != null || ReturnPending;
    internal int ExposureCount => exposures.Count;
    internal bool OwnsOperation(object lease) => executing && ReferenceEquals(operation, lease);
    internal bool RecoveringCleanup => active != null &&
        (active.Phase == Phase.SnapshotCleanup || active.Phase == Phase.CleanupOnly || (active.Phase == Phase.Build || active.Phase == Phase.Receive) && active.Candidate == null);
    internal bool IsExposed(string recordId) => exposures.ContainsKey(recordId);
    internal bool IsUnclaimed(int nativeId, UiReference custodian) => exposures.Values.Any(exposure =>
        adapter.IsCurrent(exposure.Context) && !exposure.Candidate.Cleaned && exposure.Candidate.SameOwner &&
        exposure.Candidate.Root.uniqueId == nativeId && exposure.Candidate.Root.ReferenceKey() == custodian);

    internal RewardOutcome Request(string typeId, string sourceId, bool broken = false) => RequestCore(typeId, sourceId, broken);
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
        if (executing || ReturnPending) return RewardOutcome.Refused;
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

    private RewardOutcome Run(Func<RewardOutcome> action)
    {
        if (executing) return RewardOutcome.Refused;
        executing = true; operation = new object();
        var result = RewardOutcome.Refused;
        try
        {
            if (!OwnerCurrent()) return RewardOutcome.Unknown;
            adapter.TryRun(operation, () => result = action());
        }
        catch (Exception error)
        {
            Report("operation", error);
            // A wake/notification can throw after final publication. A completed
            // outcome is already settled; it is never translated into a retry.
            if (result != RewardOutcome.Delivered && result != RewardOutcome.Exposed)
            {
                try
                {
                    result = active?.Proof != null ? ObservePublication(active) : RewardOutcome.Failed;
                    if (active?.Phase == Phase.Finished) result = RewardOutcome.Delivered;
                    else if (active != null && (active.Phase == Phase.Receive || active.Phase == Phase.Exposure || active.Phase == Phase.External))
                        result = RewardOutcome.Unknown;
                }
                catch (Exception inspectionError)
                {
                    Report("recovery-read", inspectionError);
                    result = active?.Phase == Phase.Finished ? RewardOutcome.Delivered : RewardOutcome.Unknown;
                }
            }
        }
        finally { operation = null; executing = false; }
        return result;
    }

    private RewardOutcome Advance(Work work, bool explicitRequest, bool prepareOnly = false)
    {
        adapter.RequireCurrent(work.Context);
        if (work.Proof != null)
        {
            var observed = ObservePublication(work);
            if (observed == RewardOutcome.Unknown) return observed;
            if (work.RetryPublication && !explicitRequest) return observed;
        }
        if (work.RetryPublication)
        {
            if (!explicitRequest) return RewardOutcome.Failed;
            work.RetryPublication = false;
        }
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
                    if (work.Channel == RewardChannel.Storage) { work.Phase = Phase.Box; break; }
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
                    work.Phase = destination == RewardDestination.Box ? Phase.Box : Phase.Receive;
                    break;
                case Phase.Receive:
                    if (work.Candidate == null)
                    {
                        if (!explicitRequest) { active = null; return RewardOutcome.Waiting; }
                        if (adapter.IdentityExists(work.Record!.Item)) throw new InvalidOperationException("收藏原身份已经在原生库存中，禁止重建。");
                        adapter.RequireCurrent(work.Context);
                        work.Candidate = adapter.Restore(work.Record.Item);
                        adapter.RequireCurrent(work.Context);
                    }
                    var presence = adapter.Observe(work.Candidate, work.Target);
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
                    if (!explicitRequest) return RewardOutcome.Waiting;
                    // Only an explicit same-source Claim may start another attempt
                    // after both parent and inventory graph prove no acceptance.
                    if (work.Channel == RewardChannel.QuestDesk)
                    {
                        adapter.OwnQuestReward(work.Candidate);
                        adapter.RequireCurrent(work.Context);
                    }
                    var marker = adapter.Marker(work.Target!, work.Candidate, work.Record!.Item, work.Channel == RewardChannel.QuestDesk);
                    adapter.RequireCurrent(work.Context);
                    if (marker == null) return WaitForExplicitQuestClaim(work);
                    try { adapter.Accept(marker); }
                    catch (Exception error) { Report("native-accept", error); }
                    adapter.RequireCurrent(work.Context);
                    presence = adapter.Observe(work.Candidate, work.Target);
                    adapter.RequireCurrent(work.Context);
                    if (presence != RewardNativePresence.Placed)
                        return presence == RewardNativePresence.Unknown ? RewardOutcome.Unknown : WaitForExplicitQuestClaim(work);
                    // A new observation phase, never a second Accept in recovery.
                    explicitRequest = false;
                    break;
                case Phase.External:
                    var proof = adapter.Transferred(work.Context, work.Record!.Id, work.Candidate!.Root);
                    adapter.RequireCurrent(work.Context);
                    if (!Publish(work, proof, Phase.Finished)) return PublicationOutcome(work);
                    break;
                case Phase.Box:
                    if (adapter.IdentityExists(work.Record!.Item)) throw new InvalidOperationException("收藏快照身份已经在原生库存中，禁止重复放箱。");
                    adapter.RequireCurrent(work.Context);
                    if (!Publish(work, adapter.Box(work.Context, work.Type, work.Source, work.Record), Phase.Finished)) return PublicationOutcome(work);
                    break;
                case Phase.Exposure:
                    return AdvanceExposure(work, explicitRequest);
                case Phase.CleanupOnly:
                    adapter.Destroy(work.Candidate!);
                    adapter.RequireCurrent(work.Context);
                    if (work.Exposure != null) exposures.Remove(work.Exposure.Record);
                    active = null; return RewardOutcome.Waiting;
                case Phase.Finished:
                    if (work.Exposure != null) exposures.Remove(work.Exposure.Record);
                    return Finish(work, RewardOutcome.Delivered);
                default: throw new InvalidOperationException("收藏奖励阶段无效。");
            }
        }
    }

    private RewardOutcome WaitForExplicitQuestClaim(Work work)
    {
        if (work.Channel != RewardChannel.QuestDesk) return RewardOutcome.Waiting;
        // Ownership read-back proved no native transfer. Keep the durable reward,
        // release the detached shell, and let the ordinary Claim button be used.
        work.Phase = Phase.CleanupOnly;
        adapter.Destroy(work.Candidate!);
        adapter.RequireCurrent(work.Context);
        work.Candidate = null;
        active = null;
        Present(adapter.QuestDeskUnavailable);
        return RewardOutcome.Waiting;
    }
    private bool Publish(Work work, FormalStoragePublication proof, Phase after)
    {
        adapter.RequireCurrent(work.Context);
        work.Proof = proof; work.AfterPhase = after;
        try { adapter.Apply(proof); }
        catch (Exception error) { Report("publication", error); }
        return ObservePublication(work) != RewardOutcome.Unknown && !work.RetryPublication;
    }
    private RewardOutcome ObservePublication(Work work)
    {
        if (work.Proof == null) return work.RetryPublication ? RewardOutcome.Failed : RewardOutcome.Waiting;
        CashRepairOutcome outcome;
        try { outcome = adapter.Inspect(work.Context, work.Proof); }
        catch (Exception error) { Report("inspect", error); return RewardOutcome.Unknown; }
        if (outcome == CashRepairOutcome.Unknown) return RewardOutcome.Unknown;
        work.Proof = null;
        if (outcome == CashRepairOutcome.NotCommitted)
        {
            work.RetryPublication = true;
            return RewardOutcome.Failed;
        }
        work.Phase = work.AfterPhase; work.RetryPublication = false;
        // If mapping fails, phase is already advanced. Recovery refreshes the
        // actual writer before reading records; it never repeats a native action.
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

    internal bool RecoverPending()
    {
        if (executing || !OwnerCurrent()) return false;
        if (active != null)
        {
            var work = active;
            Run(() =>
            {
                adapter.RequireCurrent(work.Context);
                if (RecoveringCleanup && adapter.CleanupPending) adapter.RetryCleanup();
                adapter.Refresh(work.Context);
                if (work.Proof != null)
                {
                    var observed = ObservePublication(work);
                    if (observed == RewardOutcome.Unknown) return observed;
                }
                // A proved Before is a new known stage: retry only the original
                // fixed managed candidate. No factory/restore/accept/expel runs.
                work.RetryPublication = false;
                return Advance(work, explicitRequest: false);
            });
        }
        return active == null && !ReturnPending;
    }
    private bool PrepareReturnAssets()
    {
        if (executing || !OwnerCurrent()) return false;
        RecoverPending();
        if (active == null || active.Exposure != null) return true;
        var work = active;
        if (work.Channel != RewardChannel.Scavenging) return false;
        Run(() =>
        {
            adapter.RequireCurrent(work.Context);
            if (work.Proof != null)
            {
                var observed = ObservePublication(work);
                if (observed == RewardOutcome.Unknown) return observed;
            }
            work.RetryPublication = false;
            if (work.Phase == Phase.Build || work.Phase == Phase.Receive)
            {
                if (work.Candidate == null)
                {
                    if (!adapter.CleanupPending) active = null;
                    return RewardOutcome.Waiting;
                }
                var presence = adapter.Observe(work.Candidate, work.Target);
                adapter.RequireCurrent(work.Context);
                if (presence == RewardNativePresence.Unknown) return RewardOutcome.Unknown;
                if (presence == RewardNativePresence.Detached)
                    work.Phase = Phase.CleanupOnly; // Keep reservation/fixed snapshot, not another Accept.
            }
            return Advance(work, explicitRequest: false);
        });
        return active == null || active.Exposure != null;
    }
    internal bool BeforeSave() => RecoverPending();
    internal bool BeforeSessionChange()
    {
        if (executing || ReturnPending) return false;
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
        if (executing || active != null && active.Exposure == null) return false;
        Run(() =>
        {
            if (active != null)
            {
                var existing = Advance(active, explicitRequest: true);
                if (active != null) return existing;
            }
            foreach (var exposure in exposures.Values.ToArray())
            {
                adapter.RequireCurrent(exposure.Context);
                var entry = adapter.Entry(exposure.Type) ?? throw new InvalidOperationException("拾荒曝光预约缺失。");
                var work = new Work(exposure.Context, exposure.Type, exposure.Source, entry.SourceCondition == "broken", Phase.Exposure)
                { Record = adapter.Record(exposure.Record), Candidate = exposure.Candidate, Target = exposure.Ground, Exposure = exposure };
                active = work;
                var outcome = Advance(work, explicitRequest: true);
                if (active != null) return outcome;
            }
            return RewardOutcome.Delivered;
        });
        return active == null && exposures.Count == 0;
    }
    private RewardOutcome AdvanceExposure(Work work, bool explicitRequest)
    {
        var exposure = work.Exposure!;
        var candidate = exposure.Candidate;
        if (candidate.Cleaned)
        { exposures.Remove(exposure.Record); active = null; return RewardOutcome.Waiting; }
        var presence = adapter.Observe(candidate, exposure.Ground);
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
        presence = adapter.Observe(candidate, exposure.Ground);
        adapter.RequireCurrent(work.Context);
        if (presence != RewardNativePresence.Detached)
            return presence == RewardNativePresence.Unknown ? RewardOutcome.Unknown : WaitForExplicitQuestClaim(work);
        work.Phase = Phase.CleanupOnly;
        return Advance(work, explicitRequest: false);
    }

    internal void AdvanceEarned()
    {
        if (Pending || !OwnerCurrent() || !adapter.State.Ready) return;
        foreach (var entry in adapter.State.Collection.Entries.Where(value => !value.EverObtained).ToArray())
        {
            if (IsExposed(entry.RecordId)) continue;
            if (entry.SourceId.StartsWith("box:", StringComparison.Ordinal))
            {
                if (!int.TryParse(entry.SourceId.Substring(4), out var id) ||
                    !adapter.State.Collection.Progress.Boxes.TryGetValue(id, out var box) || !box.Opened) continue;
            }
            else if (!entry.SourceId.StartsWith("scavenge:", StringComparison.Ordinal) &&
                !entry.SourceId.StartsWith("food:", StringComparison.Ordinal)) continue;
            Request(entry.TypeId, entry.SourceId, entry.SourceCondition == "broken");
            if (Pending) break;
        }
    }
    private void Present(Action effect)
    { try { effect(); } catch (Exception error) { Report("feedback", error); } }
    internal void Report(string phase, Exception error) => adapter.Report(phase, error);
}
