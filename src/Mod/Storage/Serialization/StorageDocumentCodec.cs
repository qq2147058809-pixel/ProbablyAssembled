// Copyright © 2026 阿铭。复用须先取得作者书面许可，详见项目根目录COPYRIGHT.md。
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using PCExpansion.FormalR02;
using static PCExpansion.WorkroomItemCodec;
using static PCExpansion.ItemSnapshotCodec;
namespace PCExpansion
{
    internal static class StorageDocumentCodec
    {
        private static readonly string[] RecordFields = { "Id", "Place", "Slot", "X", "Y", "Item" };
        private static readonly string[] OriginFields = { "Place", "Inventory", "X", "Y", "Orientation", "Flipped" };
        internal static WorkroomStorageState.Document ReadDocument(string raw, Action<WorkroomStorageState.Document> validate)
            => ReadDocument(StoredJson.ParseObject(raw), validate, out _);
        internal static WorkroomStorageState.Document ReadDocument(JObject raw, Action<WorkroomStorageState.Document> validate, out bool changed)
        {
            using var performance = PerformanceTrace.Begin(PerformanceTrace.Part.JsonRead);
            if (validate == null) throw new ArgumentNullException(nameof(validate));
            var root = Object(raw, "Version", "Items", "Collection");
            if (Int(root, "Version") != 2) throw Error("储物封套版本不支持");
            var result = new WorkroomStorageState.Document
            {
                Version = 2, Collection = (JObject)Object(root["Collection"]).DeepClone(),
                Extra = Extra(root, "Version", "Items", "Collection")
            };
            changed = false;
            foreach (var token in Array(root["Items"]))
            {
                var record = Object(token, RecordFields);
                var itemRaw = Object(record["Item"]);
                var item = ReadStoredSnapshot(itemRaw, out var itemChanged);
                changed |= itemChanged;
                var origin = record["ReturnTo"];
                result.Items.Add(new WorkroomStorageState.Record
                {
                    Id = Text(record, "Id"), Place = Text(record, "Place"), Slot = Text(record, "Slot"),
                    X = Int(record, "X"), Y = Int(record, "Y"), Item = item,
                    ReturnTo = origin == null || origin.Type == JTokenType.Null ? null : OriginFrom(Object(origin)),
                    HasReturnTo = record.Property("ReturnTo", StringComparison.Ordinal) != null,
                    Extra = Extra(record, RecordFields.Concat(new[] { "ReturnTo" }).ToArray())
                });
            }
            ValidateDocument(result);
            // A structurally valid Collection is not proof of real collection facts.
            // The sole host/writer must validate collection, slots and custody here.
            validate(result);
            return result;
        }
        internal static JObject WriteDocument(WorkroomStorageState.Document value, Action<WorkroomStorageState.Document> validate)
        {
            using var performance = PerformanceTrace.Begin(PerformanceTrace.Part.JsonWrite);
            if (validate == null) throw new ArgumentNullException(nameof(validate));
            var raw = DocumentToken(value);
            // This is the save/export boundary. Runtime commits never encode here.
            ValidateDocument(value);
            validate(value);
            return raw;
        }
        internal static void ValidatePlan(WorkroomStorageState.Document value, WorkroomStorageState.Document? previous = null)
        {
            var existing = previous == null ? null : new HashSet<Snapshot>(previous.Items.Select(record => record.Item));
            foreach (var record in value.Items)
                if (existing == null || !existing.Contains(record.Item)) ItemSnapshotFacts.Validate(record.Item);
            ValidateDocument(value);
            WorkroomStorageState.ValidateFormal(value);
        }
        internal static JObject DocumentToken(WorkroomStorageState.Document value) => Merge(value.Extra,
                Pair("Version", value.Version), Pair("Items", new JArray(value.Items.Select(RecordToken))),
                Pair("Collection", Object(value.Collection).DeepClone()));
        internal static WorkroomStorageState.Document Clone(WorkroomStorageState.Document value, Action<WorkroomStorageState.Document> validate)
        {
            if (validate == null) throw new ArgumentNullException(nameof(validate));
            var result = ItemSnapshotData.Copy(value);
            ValidateDocument(result); validate(result); return result;
        }
        private static WorkroomStorageState.Origin OriginFrom(JObject raw)
        {
            Object(raw, OriginFields);
            return new WorkroomStorageState.Origin { Place = Text(raw, "Place"), Inventory = Text(raw, "Inventory"),
                X = Int(raw, "X"), Y = Int(raw, "Y"), Orientation = Int(raw, "Orientation"), Flipped = Bool(raw, "Flipped"),
                Extra = Extra(raw, OriginFields) };
        }
        internal static JObject RecordToken(WorkroomStorageState.Record value) => RecordEnvelope(value, SnapshotToken(value.Item));
        private static JObject RecordEnvelope(WorkroomStorageState.Record value, JToken item)
        {
            var raw = Merge(value.Extra, Pair("Id", value.Id), Pair("Place", value.Place), Pair("Slot", value.Slot),
                Pair("X", value.X), Pair("Y", value.Y), Pair("Item", item));
            if (value.HasReturnTo || value.ReturnTo != null)
                raw.Add("ReturnTo", value.ReturnTo == null ? JValue.CreateNull() : Merge(value.ReturnTo.Extra,
                    Pair("Place", value.ReturnTo.Place), Pair("Inventory", value.ReturnTo.Inventory), Pair("X", value.ReturnTo.X), Pair("Y", value.ReturnTo.Y),
                    Pair("Orientation", value.ReturnTo.Orientation), Pair("Flipped", value.ReturnTo.Flipped)));
            return raw;
        }
        internal static WorkroomStorageState.Record ReadRecord(JObject record)
        {
            Object(record, RecordFields);
            return RecordFromHeader(record, ReadSnapshot(Object(record["Item"])));
        }
        private static WorkroomStorageState.Record RecordFromHeader(JObject record, Snapshot item)
        {
            var origin = record["ReturnTo"];
            return new WorkroomStorageState.Record {
                Id = Text(record,"Id"), Place = Text(record,"Place"), Slot = Text(record,"Slot"), X = Int(record,"X"), Y = Int(record,"Y"),
                Item = item, ReturnTo = origin == null || origin.Type == JTokenType.Null ? null : OriginFrom(Object(origin)),
                HasReturnTo = record.Property("ReturnTo", StringComparison.Ordinal) != null, Extra = Extra(record, RecordFields.Concat(new[] { "ReturnTo" }).ToArray()) };
        }
        private static void ValidateDocument(WorkroomStorageState.Document value)
        {
            if (value == null || value.Version != 2 || value.Items == null || value.Collection == null) throw Error("储物封套字段无效");
            var ids = new HashSet<string>(StringComparer.Ordinal); var native = new HashSet<int>();
            var slots = new HashSet<string>(StringComparer.Ordinal); var racks = new HashSet<int>();
            var gallerySlots = new HashSet<int>();
            var occupied = new bool[WorkroomStorageState.Columns * WorkroomStorageState.Rows];
            foreach (var record in value.Items)
            {
                if (record == null || !Guid.TryParse(record.Id, out _) || !ids.Add(record.Id) || record.Slot == null ||
                    record.Place != "box" && record.Place != "room" && record.Place != "slot" && record.Place != "rack" &&
                    record.Place != "cleanup" && record.Place != "delivery" && record.Place != "collection_source" && record.Place != "collection" &&
                    record.Place != GalleryCustody.DisplayPlace)
                    throw Error("储物记录身份或去向无效");
                if (record.Item.Count != 1) throw Error("保管只支持独立单件");
                foreach (var id in ItemSnapshotFacts.Get(record.Item).Identities) if (!native.Add(id)) throw Error("储物记录含重复原物身份");
                if (record.Place == "slot" && (record.Slot.Length == 0 || !slots.Add(record.Slot))) throw Error("装配槽位为空或重复");
                if (record.Place == "rack" && (!WorkroomStorageState.TryRackIndex(record.Slot, out var index) || !racks.Add(index))) throw Error("机架位置无效或重复");
                if (record.Place == GalleryCustody.DisplayPlace && !GalleryCustody.AdmitCabinet(record, gallerySlots))
                    throw Error("旗舰展柜编号、展品或柜位占用无效");
                var origin = record.ReturnTo;
                if (origin != null && (origin.Place != "room" && origin.Place != "box" && origin.Place != "shop" ||
                    origin.Orientation < 0 || origin.Orientation > 3 || origin.Inventory == null || origin.Place == "shop" && origin.Inventory.Length == 0))
                    throw Error("槽位原来源无效");
                if (record.Place == "room") Fill(occupied, record.Item.Footprint, record.X, record.Y);
            }
        }

        internal static bool Fits(bool[] occupied, Shape shape, int x, int y) =>
            PCExpansion.Logic.Workroom.Placement.Fits(occupied, WorkroomStorageState.Columns, WorkroomStorageState.Rows,
                shape.Width, shape.Height, shape.Cells, x, y);
        internal static void Fill(bool[] occupied, Shape shape, int x, int y)
        {
            if (!Fits(occupied, shape, x, y)) throw new InvalidOperationException("工作间物品越界或重叠。");
            PCExpansion.Logic.Workroom.Placement.Fill(occupied, WorkroomStorageState.Columns,
                shape.Width, shape.Height, shape.Cells, x, y);
        }
    }
}
