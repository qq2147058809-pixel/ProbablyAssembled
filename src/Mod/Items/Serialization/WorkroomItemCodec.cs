using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using PCExpansion.FormalR02;
using UnityEngine;

namespace PCExpansion;

internal static partial class WorkroomItemCodec
{
    internal sealed class Candidate
    {
        internal readonly NativeItemCodec.Candidate Native;
        internal Candidate() : this(new NativeItemCodec.Candidate(NativeGameAccess.ExistingStore ?? throw new InvalidOperationException("当前物品会话不存在。"))) { }
        internal Candidate(NativeItemCodec.Candidate value) { Native = value; }
        internal GameItem Root { get => Native.Root; set => Native.Root = value; }
        internal List<GameItem> Nodes { get => Native.Nodes; set => Native.Nodes = value; }
        internal bool SameOwner => Native.SameOwner;
        internal bool Cleaned => Native.Cleaned;
    }
    internal static bool Restoring => ItemSetup.Restoring;
    private static readonly HashSet<string> repairMaterialIds = new(ComponentRepair.GetRepairMaterialIds(), StringComparer.Ordinal);
    internal static bool IsRepairMaterial(string id) => repairMaterialIds.Contains(id);
    // Trusted builders are checked structurally; no runtime JSON image is kept.
    internal static void Validate(Snapshot snapshot) => ItemSnapshotFacts.Validate(snapshot);
    internal static Snapshot Capture(GameItem item) => Capture(item, out _);
    internal static Snapshot Capture(GameItem item, out List<GameItem> nodes)
    {
        using var performance = PerformanceTrace.Begin(PerformanceTrace.Part.Capture);
        return ItemSnapshotCodec.FromCaptured(NativeItemCodec.Capture(item, out nodes));
    }
    internal static Candidate Restore(Snapshot snapshot)
    {
        using var performance = PerformanceTrace.Begin(PerformanceTrace.Part.Restore);
        return new Candidate(NativeItemCodec.Restore(ItemSnapshotCodec.WriteSnapshot(snapshot)));
    }
    internal static void Destroy(Candidate candidate)
    {
        using var performance = PerformanceTrace.Begin(PerformanceTrace.Part.Destroy);
        NativeItemCodec.Destroy(candidate.Native);
    }
    internal static void RestoreLeafOnto(Snapshot snapshot, GameItem item)
    {
        var raw = ItemSnapshotCodec.WriteSnapshot(snapshot);
        if (snapshot.Nodes.Count != 1 || snapshot.Identifier != Core.Clean(item.identifier) || snapshot.Nodes[0].UniqueId != item.uniqueId)
            throw new InvalidOperationException("本体恢复目标不是同一单节点原物。");
        var state = JsonUtility.FromJson<SaveState>(NativeItemCodec.ExpandPayload(raw).ToString(Formatting.None));
        NativeItemCodec.ApplyNode(item, state.saveItems[0], (JObject)raw["Nodes"]![0]!);
        if (!Equivalent(snapshot, Capture(item))) throw new InvalidOperationException("本体恢复后完整状态不一致。");
    }
    internal static Snapshot Reorient(Snapshot snapshot, int orientation)
    {
        Validate(snapshot);
        if (orientation < 0 || orientation > 3) throw new InvalidOperationException("物品方向无效。");
        if (snapshot.Orientation == orientation) return snapshot;
        var result = ItemSnapshotData.Copy(snapshot);
        var expected = result.Footprint;
        for (var turn = snapshot.Orientation; turn != orientation; turn = ItemPose.Turn(turn, false))
        {
            var rotated = ItemPose.Rotate(expected.Width, expected.Height, expected.Cells, false);
            expected = new Shape { Width = rotated.Width, Height = rotated.Height, Cells = rotated.Cells };
        }
        result.Payload = ItemSnapshotCodec.ReorientPayload(snapshot.Payload, snapshot.Orientation, orientation);
        result.Orientation = orientation; result.Footprint = expected;
        ItemSnapshotFacts.Invalidate(result);
        Validate(result);
        return result;
    }
    internal static Shape Footprint(GridShape shape)
    {
        var result = new Shape { Width = shape.globalWidth, Height = shape.globalHeight, Cells = new byte[shape.globalWidth * shape.globalHeight] };
        for (var y = 0; y < result.Height; y++) for (var x = 0; x < result.Width; x++)
            result.Cells[y * result.Width + x] = shape.Get(x + shape.minX, y + shape.minY);
        return result;
    }
    internal static bool CanUseOne(Snapshot item) => item.Count == 1;
    internal static bool StackLeaf(Snapshot item)
    {
        if (item.Nodes == null || item.Nodes.Count != 1 || item.Nodes[0] == null) return false;
        var node = item.Nodes[0]; var part = WorkroomComponentTemplates.TryPart(item.Identifier, out _, out _, out _);
        return (part || IsRepairMaterial(item.Identifier)) && node.SlotItems.Count == 0 && node.Composition == null && node.Machine == null &&
            node.Identifier == item.Identifier && (part ? node.Part != null : node.Part == null) && node.DamageSeed == null && node.Effects?.Count == 0;
    }
    internal static bool IsUnassembledSingle(Snapshot item) => item != null && item.Count == 1 && item.Nodes?.Count == 1 &&
        item.Nodes[0] is { } node && node.Composition == null && node.Machine == null && node.SlotItems?.Count == 0;
    internal static bool HasDisplayGroupShape(Snapshot item) => item.Count == 1 && item.Nodes is { Count: > 0 } &&
        item.Identifier != ProductionMaterialCrate.Id && !GalleryCatalog.IsItem(item.Identifier);
    internal static bool CanDisplayGroup(Snapshot item) => ItemSnapshotFacts.Get(item).Groupable;
    internal static Snapshot ComparisonSnapshot(Snapshot item) => ItemSnapshotData.ProjectNames(item, NativeItemInteraction.NormalizeName);
    internal static bool Equivalent(Snapshot a, Snapshot b) => EquivalentData(ComparisonSnapshot(a), ComparisonSnapshot(b));
    internal sealed partial class Snapshot
    {
        private string? nameIdentifier, sourceName, displayName;
        [JsonIgnore] public string DisplayName
        {
            get
            {
                if (Identifier.StartsWith("pcrepair.", StringComparison.Ordinal))
                {
                    var root = Nodes.Count == 0 ? null : Nodes[0];
                    string? title;
                    if (GalleryCatalog.IsItem(Identifier))
                        title = GalleryItemDefinitions.Name(GalleryCatalog.Find(Identifier));
                    else if (ComponentCatalog.Find(Identifier) is { } whole)
                    {
                        var claim = ComponentItemText.SnapshotTag(root, WorkroomComponentParts.ClaimTag, true);
                        title = ComponentItemText.ManualTitle(claim) ?? ComponentItemText.WholeTitle(whole,
                            ComponentItemText.HasCapacityTitle(whole) ? ComponentItemText.InstalledCapacity(root?.Composition) : 0,
                            root?.Machine != null);
                    }
                    else if (WorkroomComponentTemplates.TryPart(Identifier, out _, out _, out _))
                        title = WorkroomComponentParts.PartName(WorkroomComponentTemplates.Definition(Identifier),
                            Identifier.EndsWith("_broken", StringComparison.Ordinal));
                    else
                        title = NativeItemInteraction.SpecialTitle(Identifier);
                    if (title != null)
                    {
                        var custom = ComponentItemText.SnapshotTag(root, "CUSTOM_NAME_TAG");
                        return custom == null ? title : custom + " (" + title + ")";
                    }
                }
                if (!LanguageText.IsChinese && Identifier != ProductionCycleMachine.ScannerId) return Name;
                if (Name != sourceName || Identifier != nameIdentifier || displayName == null)
                { displayName = NativeItemInteraction.NormalizeName(Identifier, Name); sourceName = Name; nameIdentifier = Identifier; }
                return displayName;
            }
        }
    }
}
