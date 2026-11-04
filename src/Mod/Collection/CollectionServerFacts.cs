using System;
using System.Collections.Generic;
using System.Linq;
using PCExpansion.Logic.Collection;

namespace PCExpansion;

/// <summary>Contract obligations are derived from committed leases, never a second mutable lock list.</summary>
internal static class CollectionServerFacts
{
    internal const string E5 = "pcrepair.collection.e5_2666v3";
    internal const string Doctor = "pcrepair.collection.doctor_machine";

    internal static string LeaseSource(CollectionLedger.Document ledger, CollectionBenefits.Snapshot benefits) =>
        benefits.NewContractGrossBonusPercent == 0 ? "" : ledger.Entries.Single(entry => entry.TypeId == E5).InstanceId;

    internal static IReadOnlyList<CollectionPresentation.WithdrawalLock> Locks(CollectionLedger.Document ledger,
        CollectionBenefits.Snapshot benefits, ServerRoomState.Document? module, bool ready)
    {
        var result = new List<CollectionPresentation.WithdrawalLock>();
        var source = ledger.Entries.SingleOrDefault(entry => entry.TypeId == E5)?.InstanceId;
        foreach (var typeId in new[] { E5, Doctor })
        {
            if ((!ready || module == null) && !benefits.IsActive(typeId)) continue;
            var facts = TransferFacts(typeId, ledger, benefits, module, ready, true);
            var reason = CollectionRoom.WithdrawalRefusal(typeId, facts);
            if (reason.Length == 0) continue;
            var contracts = module?.Leases.Where(lease => typeId == Doctor ||
                source != null && lease.CollectionSource == source).ToArray();
            result.Add(new(typeId, "collection.lock." + reason, contracts?.Select(lease => lease.ContractId),
                reason == "contracts" ? contracts?.Max(lease => lease.DueDay) : null));
        }
        return result;
    }

    internal static void Validate(ServerRoomState.Document module, CollectionLedger.Document ledger,
        IReadOnlyList<WorkroomStorageState.Record> records)
    {
        var benefits = CollectionEffectsFacts.BenefitsFromValidated(ledger, records);
        var source = LeaseSource(ledger, benefits);
        if (module.Leases.Any(lease => lease.CollectionSource.Length != 0 && lease.CollectionSource != source))
            throw new InvalidOperationException("受益租约的E5实物未完好陈列，保留记录并停止经营。");
        if (!ServerRoomEconomy.Fits(module, module.Leases.Sum(lease => lease.Watts), benefits))
            throw new InvalidOperationException("已签租约的供电或散热预留不足。");
    }

    // Transfer execution validates the already bound server owner synchronously.
    // Only the session lifecycle can bind a different owner.
    internal static CollectionTransferFacts ReadTransferFacts(string typeId, bool refresh)
    {
        var driver = WorkroomDriver.Current ?? throw new InvalidOperationException("当前工作间会话不可用。");
        var server = driver.ServerRoom;
        var ready = server.Ready;
        if (refresh && typeId is E5 or Doctor) ready = server.ValidateCurrent() && server.Ready;
        if (!ReferenceEquals(WorkroomDriver.Current, driver) || !driver.SessionValid)
            throw new InvalidOperationException("收藏转移期间工作间会话已变化。");
        var state = (WorkroomDriver.Current?.Storage ?? throw new InvalidOperationException("库存拥有者尚未接入。")).State;
        return TransferFacts(typeId, state.Collection, server.Benefits, server.Current,
            ready, server.AllowCommands && !server.AssetPending);
    }

    private static CollectionTransferFacts TransferFacts(string typeId, CollectionLedger.Document ledger,
        CollectionBenefits.Snapshot benefits, ServerRoomState.Document? module, bool ready, bool settlementReady)
    {
        var source = ledger.Entries.SingleOrDefault(entry => entry.TypeId == E5)?.InstanceId;
        return new CollectionTransferFacts(settlementReady, ready && module != null, benefits.IsActive(typeId),
            module?.Leases.Count(lease => source != null && lease.CollectionSource == source) ?? 0,
            module?.Leases.Sum(lease => lease.Watts) ?? 0,
            module == null ? 0 : ServerRoomEconomy.PowerLimit(module),
            module == null ? 0 : ServerRoomEconomy.HeatLimit(module));
    }
}
