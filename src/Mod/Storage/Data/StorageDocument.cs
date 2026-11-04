// Copyright © 2026 阿铭。复用须先取得作者书面许可，详见项目根目录COPYRIGHT.md。
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using PCExpansion.FormalR02;

namespace PCExpansion
{
    internal sealed partial class WorkroomStorageState
    {
        internal static Newtonsoft.Json.JsonSerializerSettings JsonOptions => WorkroomJson.Settings;
        internal const string SaveKey = "pcrepair.workroom.storage.v2";
        internal const int Columns = 32, Rows = 10;
        internal sealed class Document
        {
            public int Version { get; set; } = 2;
            public List<Record> Items { get; set; } = new List<Record>();
            // The host validates real collection facts. This bridge only carries them.
            public JObject Collection { get; set; } = (JObject)FormalStorage.NewDocument()["Collection"]!.DeepClone();
            internal JObject Extra = new JObject();
        }
        internal sealed class Record
        {
            public string Id { get; set; } = Guid.NewGuid().ToString("N");
            public string Place { get; set; } = "box";
            public string Slot { get; set; } = "";
            public int X { get; set; }
            public int Y { get; set; }
            public WorkroomItemCodec.Snapshot Item { get; set; } = new WorkroomItemCodec.Snapshot();
            public Origin? ReturnTo { get; set; }
            internal bool HasReturnTo = true;
            internal JObject Extra = new JObject();
        }
        internal sealed class Origin
        {
            public string Place { get; set; } = "";
            public string Inventory { get; set; } = "";
            public int X { get; set; }
            public int Y { get; set; }
            public int Orientation { get; set; }
            public bool Flipped { get; set; }
            internal JObject Extra = new JObject();
        }
        internal static Record Copy(Record source, string? place = null, string? slot = null,
            WorkroomItemCodec.Snapshot? item = null) => new Record
        {
            Id = source.Id, Place = place ?? source.Place, Slot = slot ?? source.Slot,
            X = source.X, Y = source.Y, Item = item ?? source.Item, ReturnTo = source.ReturnTo,
            HasReturnTo = source.HasReturnTo, Extra = (JObject)source.Extra.DeepClone()
        };
        internal static string RackSlot(int index) => index >= 0 && index < 10
            ? "rack." + index : throw new ArgumentOutOfRangeException(nameof(index));
        internal static bool TryRackIndex(string? slot, out int index)
        {
            for (index = 0; index < 10; index++) if (slot == RackSlot(index)) return true;
            index = -1; return false;
        }
    }
}
