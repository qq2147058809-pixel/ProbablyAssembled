using System;
using System.Collections.Generic;
using System.Globalization;

namespace PCExpansion;

internal readonly struct CollectionObjectFacts
{
    internal readonly string TypeId;
    internal readonly int NativeId;
    internal readonly bool Broken;
    internal CollectionObjectFacts(string typeId, int nativeId, bool broken)
    { TypeId = typeId; NativeId = nativeId; Broken = broken; }
}

internal readonly struct CollectionRecordFacts
{
    internal readonly string RecordId, Place, Slot, RootTypeId;
    internal readonly int Count;
    internal readonly IReadOnlyList<CollectionObjectFacts> Objects;
    internal CollectionRecordFacts(string recordId, string place, string slot, string rootTypeId, int count,
        IReadOnlyList<CollectionObjectFacts> objects)
    { RecordId = recordId; Place = place; Slot = slot; RootTypeId = rootTypeId; Count = count; Objects = objects; }
}

/// <summary>Identity bindings over collection facts; storage/native graph mapping belongs to Mod.</summary>
internal static class CollectionCustodyRules
{
    internal const string PendingPlace = "collection_source";
    internal const string DisplayPlace = "collection";

    internal static void Validate(CollectionLedger.Document ledger, IReadOnlyList<CollectionRecordFacts> records)
    {
        CollectionLedger.ValidateStructure(ledger);
        var found = new HashSet<string>(StringComparer.Ordinal);
        foreach (var record in records)
        {
            var objects = record.Objects;
            if (record.Place is PendingPlace or DisplayPlace)
            {
                if (objects.Count != 1 || record.RootTypeId != objects[0].TypeId || record.Count != 1 ||
                    record.Slot != CollectionCatalog.Find(objects[0].TypeId)?.SlotIndex.ToString(CultureInfo.InvariantCulture))
                    throw new InvalidOperationException("收藏专用保管位与实物不匹配。");
            }
            foreach (var item in objects)
            {
                var entry = ledger.Entries.Find(value => value.TypeId == item.TypeId);
                if (!found.Add(item.TypeId) || entry == null || entry.NativeId != item.NativeId ||
                    entry.RecordId != record.RecordId || entry.Condition != (item.Broken ? "broken" : "intact") ||
                    entry.Status != (record.Place == PendingPlace ? "pending" : "owned"))
                    throw new InvalidOperationException("收藏实物重复或与唯一保管凭据不符。");
            }
        }
        foreach (var entry in ledger.Entries)
            if ((entry.Status is "pending" or "owned") != found.Contains(entry.TypeId))
                throw new InvalidOperationException("收藏实物与保管记录缺失，禁止覆盖。");
    }

    // Ordinary storage edits can reparent an existing identity, never consume or repair it.
    internal static CollectionLedger.Document Rebind(CollectionLedger.Document previous, IReadOnlyList<CollectionRecordFacts> records)
    {
        var next = CollectionLedger.Clone(previous);
        foreach (var record in records)
            foreach (var item in record.Objects)
            {
                var entry = next.Entries.Find(value => value.TypeId == item.TypeId);
                if (entry == null || entry.NativeId != item.NativeId || entry.Condition != (item.Broken ? "broken" : "intact") ||
                    entry.Status == "reserved") throw new InvalidOperationException("收藏来源或实物身份未经确认。");
                if (entry.Status == "external") entry.Status = "owned";
                entry.RecordId = record.RecordId;
            }
        Validate(next, records);
        return next;
    }

    internal static void ValidateHistory(CollectionLedger.Document previous, CollectionLedger.Document next)
    {
        CollectionLedger.ValidateStructure(next);
        foreach (var old in previous.Entries)
        {
            var entry = next.Entries.Find(value => value.TypeId == old.TypeId);
            if (entry == null || entry.InstanceId != old.InstanceId || entry.SourceId != old.SourceId ||
                entry.SourceCondition != old.SourceCondition || old.NativeId.HasValue && old.NativeId != entry.NativeId ||
                old.EverObtained && !entry.EverObtained || old.EverIntact && !entry.EverIntact ||
                old.Condition == "intact" && entry.Condition != "intact")
                throw new InvalidOperationException("收藏身份或永久历史发生倒退。");
        }
    }
}
