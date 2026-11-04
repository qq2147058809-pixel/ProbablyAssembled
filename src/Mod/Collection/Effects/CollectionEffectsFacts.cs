using System;
using System.Collections.Generic;
using System.Linq;

namespace PCExpansion;

// Both callers already own validated data: the committed State projection, or
// ServerRoom's detached candidate after CollectionStateCodec.Rebind validated it.
// Mapping borrows snapshots and emits scalars; it does not validate the graph again.
internal static class CollectionEffectsFacts
{
    internal sealed class Captured
    {
        internal readonly CollectionLedger.Document Ledger;
        internal readonly CollectionBenefits.Snapshot Benefits;
        internal readonly IReadOnlyList<CollectionPresentation.SlotFacts> Slots;
        internal Captured(CollectionLedger.Document ledger, CollectionBenefits.Snapshot benefits,
            IReadOnlyList<CollectionPresentation.SlotFacts> slots)
        { Ledger = ledger; Benefits = benefits; Slots = slots; }
    }

    internal static Captured FromValidated(CollectionLedger.Document ledger, IReadOnlyList<WorkroomStorageState.Record> records)
    {
        var byId = records.ToDictionary(record => record.Id, StringComparer.Ordinal);
        return new Captured(ledger, Benefits(ledger, byId), Slots(ledger, byId));
    }

    internal static CollectionBenefits.Snapshot BenefitsFromValidated(CollectionLedger.Document ledger,
        IReadOnlyList<WorkroomStorageState.Record> records) => Benefits(ledger,
            records.ToDictionary(record => record.Id, StringComparer.Ordinal));

    private static CollectionBenefits.Snapshot Benefits(CollectionLedger.Document ledger,
        IReadOnlyDictionary<string, WorkroomStorageState.Record> records) =>
        CollectionBenefits.Build(CollectionCatalog.All.Select(definition =>
        {
            var entry = ledger.Entries.Find(value => value.TypeId == definition.TypeId);
            var record = entry != null && entry.RecordId.Length != 0 ? records[entry.RecordId] : null;
            return new CollectionBenefits.Input(definition.TypeId, entry?.Status == "owned",
                entry?.EverObtained == true, entry?.Condition == "intact" && record?.Item.Broken == false,
                record?.Place == CollectionCustodyRules.DisplayPlace,
                record?.Item.Identifier == definition.IntactId);
        }));

    private static IReadOnlyList<CollectionPresentation.SlotFacts> Slots(CollectionLedger.Document ledger,
        IReadOnlyDictionary<string, WorkroomStorageState.Record> records) =>
        Array.AsReadOnly(CollectionCatalog.All.Select(definition =>
        {
            var entry = ledger.Entries.Find(value => value.TypeId == definition.TypeId);
            var record = entry != null && entry.RecordId.Length != 0 ? records[entry.RecordId] : null;
            return new CollectionPresentation.SlotFacts(definition.TypeId, definition.SlotIndex,
                entry?.InstanceId ?? "", entry?.SourceId ?? "", entry?.RecordId ?? "", entry?.Status ?? "",
                entry?.Condition ?? "", entry?.EverObtained == true, entry?.EverIntact == true, record?.Place ?? "",
                record != null, record != null && CollectionCatalog.Find(record.Item.Identifier)?.TypeId == definition.TypeId,
                record?.Place == CollectionCustodyRules.DisplayPlace, record?.Place == CollectionCustodyRules.PendingPlace);
        }).ToArray());

    internal static IReadOnlyList<CollectionPresentation.SlotFacts> Missing { get; } =
        Slots(new CollectionLedger.Document(), new Dictionary<string, WorkroomStorageState.Record>(StringComparer.Ordinal));
}
