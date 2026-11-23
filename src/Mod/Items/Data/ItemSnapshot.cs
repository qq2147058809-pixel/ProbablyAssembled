// Copyright © 2026 阿铭。复用须先取得作者书面许可，详见项目根目录COPYRIGHT.md。
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using PCExpansion.FormalR02;

namespace PCExpansion
{
    // These are private managed plans, never a second persistent inventory.
    // Extra holds fields outside the current typed view without interpreting them.
    internal static partial class WorkroomItemCodec
    {
        internal sealed class Shape
        {
            public int Width { get; set; }
            public int Height { get; set; }
            public byte[] Cells { get; set; } = Array.Empty<byte>();
            internal JObject Extra = new JObject();
        }

        internal sealed partial class Snapshot
        {
            public int Version { get; set; }
            public string NativeTarget { get; set; } = "";
            // String only at the JsonUtility boundary; persisted as a JSON object.
            public string Payload { get; set; } = "";
            public string Name { get; set; } = "";
            public string Identifier { get; set; } = "";
            public int Count { get; set; }
            public long Value { get; set; }
            public string Sprite { get; set; } = "";
            public string Atlas { get; set; } = "";
            public bool Broken { get; set; }
            public int Orientation { get; set; }
            public bool Flipped { get; set; }
            public Shape Footprint { get; set; } = new Shape();
            public List<Node> Nodes { get; set; } = new List<Node>();
            internal JObject Extra = new JObject();
        }

        internal sealed class Node
        {
            public long Uuid { get; set; }
            public int UniqueId { get; set; }
            public string Identifier { get; set; } = "";
            public Dictionary<string, JToken> Scalars { get; set; } = new Dictionary<string, JToken>(StringComparer.Ordinal);
            public Dictionary<string, Dictionary<string, JToken>> State { get; set; } = new Dictionary<string, Dictionary<string, JToken>>(StringComparer.Ordinal);
            public Dictionary<string, Dictionary<string, JToken>> ModifiedState { get; set; } = new Dictionary<string, Dictionary<string, JToken>>(StringComparer.Ordinal);
            public List<Feature> Features { get; set; } = new List<Feature>();
            public List<Snapshot> SlotItems { get; set; } = new List<Snapshot>();
            public List<Snapshot>? Composition { get; set; }
            public WorkroomComponentParts.PartInfo? Part { get; set; }
            public uint? DamageSeed { get; set; }
            public WorkroomMachineAssembly.MachineInfo? Machine { get; set; }
            public List<Effect?>? Effects { get; set; }
            public bool EffectsNull { get; set; }
            internal JObject Extra = new JObject();
        }

        internal sealed class Effect
        {
            public string Identifier { get; set; } = "";
            public Dictionary<string, JToken> Scalars { get; set; } = new Dictionary<string, JToken>(StringComparer.Ordinal);
            public Dictionary<string, Dictionary<string, JToken>> Tags { get; set; } = new Dictionary<string, Dictionary<string, JToken>>(StringComparer.Ordinal);
            public bool Callback { get; set; }
            public bool InitCallback { get; set; }
            public bool EndCallback { get; set; }
            internal JObject Extra = new JObject();
        }

        internal sealed class Feature
        {
            public Dictionary<string, JToken> Scalars { get; set; } = new Dictionary<string, JToken>(StringComparer.Ordinal);
            public Dictionary<string, JToken>? Fake { get; set; }
            public Dictionary<string, JToken>? Real { get; set; }
            internal JObject Extra = new JObject();
        }

        internal static bool SameShape(Shape a, Shape b) =>
            a.Width == b.Width && a.Height == b.Height && a.Cells.SequenceEqual(b.Cells);

        internal static bool EquivalentData(Snapshot a, Snapshot b) =>
            ItemSnapshotCodec.EquivalentSnapshots(a, b);

        internal static IEnumerable<int> Identities(Snapshot value) => StoredNodes(value).Select(node => node.UniqueId);

        internal static IEnumerable<Node> StoredNodes(Snapshot value)
        {
            foreach (var node in value.Nodes)
            {
                yield return node;
                foreach (var item in node.SlotItems)
                    foreach (var child in StoredNodes(item)) yield return child;
                if (node.Composition != null)
                    foreach (var item in node.Composition)
                        foreach (var child in StoredNodes(item)) yield return child;
                // Machine.Body mirrors the root; it does not own another identity.
                if (node.Machine != null)
                    foreach (var part in node.Machine.Parts)
                        foreach (var child in StoredNodes(part.Item)) yield return child;
            }
        }
    }

    internal static partial class WorkroomComponentParts
    {
        internal const string CompositionTag = "PCREPAIR_COMPONENT_COMPOSITION_V3";
        internal const string PartTag = "PCREPAIR_COMPONENT_PART_STATE_V1";
        internal const string SeedTag = "PCREPAIR_COMPONENT_DAMAGE_SEED_V1";
        internal const string OriginTag = "PCREPAIR_COMPONENT_ORIGIN_V2";
        internal const string ValueTag = "PCREPAIR_COMPONENT_PART_VALUE_V2";
        internal const int PartVersion = 3;
        internal const string ClaimTag = "PCREPAIR_COMPONENT_CLAIM_V1";

        internal sealed class ClaimInfo
        {
            public int Version { get; set; }
            public string Source { get; set; } = "actual";
            public string Model { get; set; } = "";
            public int Tier { get; set; }
            public long CapacityGB { get; set; }
            internal JObject Extra = new JObject();
        }

        internal sealed class PartInfo
        {
            public int Version { get; set; }
            public string Family { get; set; } = "";
            public string Kind { get; set; } = "";
            public int Tier { get; set; }
            public int CapacityGB { get; set; }
            public string Specification { get; set; } = "";
            public long Intact { get; set; }
            public long Current { get; set; }
            public bool Broken { get; set; }
            internal JObject Extra = new JObject();
        }
    }

    internal static partial class WorkroomMachineAssembly
    {
        internal const string Motherboard = "motherboard", Case = "case";
        internal const string Tag = "PCREPAIR_MACHINE_ASSEMBLY_V3";
        internal sealed class Installed
        {
            public string Kind { get; set; } = "";
            public int Index { get; set; }
            public WorkroomItemCodec.Snapshot Item { get; set; } = new WorkroomItemCodec.Snapshot();
            internal JObject Extra = new JObject();
        }
        internal sealed class MachineInfo
        {
            public int Version { get; set; }
            public string Kind { get; set; } = "";
            public WorkroomItemCodec.Snapshot Body { get; set; } = new WorkroomItemCodec.Snapshot();
            public List<Installed> Parts { get; set; } = new List<Installed>();
            internal JObject Extra = new JObject();
        }
    }

}
