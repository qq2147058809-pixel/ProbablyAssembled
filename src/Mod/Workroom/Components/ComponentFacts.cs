using System;
using System.Collections.Generic;
using System.Linq;
using PCExpansion.Logic.Workroom;

namespace PCExpansion;

internal static class ComponentFacts
{
    internal static ComponentPartFacts Part(WorkroomItemCodec.Snapshot item, string slot = "")
    {
        var node = item.Nodes.Count == 1 ? item.Nodes[0] : null;
        var part = node?.Part;
        return new ComponentPartFacts(item.Identifier, node?.Identifier ?? "", part?.Family ?? "", part?.Kind ?? "",
            part?.Specification ?? "", slot, item.Count, item.Nodes.Count, node?.SlotItems.Count ?? 0,
            part?.Version ?? 0, part?.Tier ?? 0, part?.CapacityGB ?? 0, part?.Intact ?? 0, part?.Current ?? 0,
            item.Value, node?.Composition != null, node?.Machine != null, item.Broken, part?.Broken ?? false);
    }
    internal static ComponentPartFacts Part(WorkroomItemCodec.Node node)
    {
        var part = node.Part;
        return new ComponentPartFacts(node.Identifier, node.Identifier, part?.Family ?? "", part?.Kind ?? "",
            part?.Specification ?? "", "", 1, 1, node.SlotItems.Count, part?.Version ?? 0, part?.Tier ?? 0,
            part?.CapacityGB ?? 0, part?.Intact ?? 0, part?.Current ?? 0, part?.Current ?? 0,
            node.Composition != null, node.Machine != null, part?.Broken ?? false);
    }
    internal static IReadOnlyList<ComponentPartFacts> Parts(IEnumerable<WorkroomItemCodec.Snapshot> parts) =>
        parts.Select(part => Part(part)).ToArray();
}
internal static partial class WorkroomComponentParts
{
    internal static long BrokenValue(long intact) => ComponentAssembly.BrokenValue(intact);
    internal static uint StableSeed(string family, int identity) => ComponentAssembly.StableSeed(family, identity);
    internal static int ProcessingTier(WorkroomItemCodec.Snapshot part) => WorkroomComponentTemplates.Definition(part.Identifier).ProcessingTier;
    internal static long IntactValue(WorkroomItemCodec.Snapshot part) => part.Nodes[0].Part?.Intact ?? part.Value;
    internal static int EffectiveTier(List<WorkroomItemCodec.Snapshot> parts) => ComponentAssembly.EffectiveTier(ComponentFacts.Parts(parts));
    internal static void ValidatePart(WorkroomItemCodec.Node node)
    {
        if (node.Part == null && !WorkroomComponentTemplates.TryPart(node.Identifier, out _, out _, out _)) return;
        if (!ComponentAssembly.ValidPart(ComponentFacts.Part(node)))
            throw new InvalidOperationException("部件元数据与身份、容量或规格不符。");
    }
    internal static void ValidateComposition(List<WorkroomItemCodec.Snapshot> parts)
    {
        if (!ComponentAssembly.ValidComposition(ComponentFacts.Parts(parts)))
            throw new InvalidOperationException("组成部件或六类配方无效。");
    }
}
