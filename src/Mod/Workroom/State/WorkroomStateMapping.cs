using System;
using System.Collections.Generic;
using System.Linq;
using Document = PCExpansion.WorkroomStorageState.Document;
using Record = PCExpansion.WorkroomStorageState.Record;

namespace PCExpansion;

// Derived indexes borrow the writer's immutable published records and snapshots.
// A candidate is private until every index and occupancy cell has been built.
internal static class WorkroomStateMapping
{
    internal sealed class Projection
    {
        internal readonly Document Document;
        internal readonly long WriterRevision, Revision, CatalogRevision, CollectionRevision;
        internal readonly Dictionary<string, Record> Records = new(StringComparer.Ordinal);
        internal readonly Dictionary<string, Record> Slots = new(StringComparer.Ordinal);
        internal readonly Dictionary<int, Record> Racks = new();
        internal readonly HashSet<int> NativeIdentities = new();
        internal readonly HashSet<string> StoredIdentifiers = new(StringComparer.Ordinal);
        internal readonly List<Record> Room = new(), Pending = new();
        internal readonly bool[] RoomOccupancy = new bool[WorkroomStorageState.Columns * WorkroomStorageState.Rows];
        internal readonly Record[] Catalog, CollectionItems;
        internal readonly HashSet<string> CollectionRecordIds = new(StringComparer.Ordinal);
        internal readonly bool CollectionChanged;

        internal Projection(Document document, long writerRevision, long revision, long catalogRevision, long collectionRevision,
            Record[] catalog, Record[] collectionItems, bool collectionChanged)
        {
            Document = document;
            WriterRevision = writerRevision; Revision = revision; CatalogRevision = catalogRevision; CollectionRevision = collectionRevision;
            Catalog = catalog; CollectionItems = collectionItems; CollectionChanged = collectionChanged;
        }

        internal bool HasCollections(Record record) =>
            Records.TryGetValue(record.Id, out var previous) && ReferenceEquals(record.Item, previous.Item)
                ? CollectionRecordIds.Contains(record.Id)
                : ItemSnapshotFacts.Get(record.Item).Collections.Length != 0;
    }

    internal static Projection Empty(long revision = 0, long catalogRevision = 0, long collectionRevision = 0) =>
        new(new Document(), -1, revision, catalogRevision, collectionRevision, Array.Empty<Record>(), Array.Empty<Record>(), false);

    internal static Projection Build(Document document, long writerRevision, Projection previous)
    {
        var catalog = document.Items.Where(record => record.Place is "box" or "cleanup" or "delivery").ToArray();
        var collectionItems = document.Items.Where(previous.HasCollections).ToArray();
        var collectionChanged = !ReferenceEquals(document.Collection, previous.Document.Collection) ||
            !Enumerable.SequenceEqual(collectionItems, previous.CollectionItems);
        var catalogRevision = previous.CatalogRevision +
            (Enumerable.SequenceEqual(catalog, previous.Catalog) ? 0 : 1);
        // Publish this stamp with the document before Changed can reenter its consumers.
        var candidate = new Projection(document, writerRevision, previous.Revision + 1, catalogRevision,
            previous.CollectionRevision + (collectionChanged ? 1 : 0), catalog, collectionItems, collectionChanged);
        foreach (var record in document.Items)
        {
            candidate.Records.Add(record.Id, record);
            var facts = ItemSnapshotFacts.Get(record.Item);
            candidate.NativeIdentities.UnionWith(facts.Identities);
            candidate.StoredIdentifiers.UnionWith(facts.Identifiers);
            if (record.Place == "slot") candidate.Slots.Add(record.Slot, record);
            if (record.Place == "rack" && WorkroomStorageState.TryRackIndex(record.Slot, out var index))
                candidate.Racks.Add(index, record);
            if (record.Place == "room")
            {
                candidate.Room.Add(record);
                StorageDocumentCodec.Fill(candidate.RoomOccupancy, record.Item.Footprint, record.X, record.Y);
            }
            if (record.Place is "cleanup" or "delivery") candidate.Pending.Add(record);
        }
        foreach (var record in collectionItems) candidate.CollectionRecordIds.Add(record.Id);
        return candidate;
    }
}
