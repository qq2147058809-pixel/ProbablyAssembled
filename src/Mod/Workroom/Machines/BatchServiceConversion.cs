using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using PCExpansion.Logic.Workroom;

namespace PCExpansion;

// The service machine reuses the hand-workbench transformations. These helpers
// prepare detached results; they never publish storage or consume an input.
internal static class BatchServiceConversion
{
    internal static bool Bare(WorkroomItemCodec.Snapshot item) => item.Count == 1 && item.Nodes.Count == 1 &&
        item.Nodes[0].Machine == null && item.Nodes[0].Composition == null && item.Nodes[0].SlotItems.Count == 0;

    internal static bool SealedCase(WorkroomItemCodec.Snapshot item) => WorkroomMachineAssembly.Sealed(item) &&
        WorkroomMachineAssembly.IsBody(WorkroomMachineAssembly.Case, item);

    internal static bool Splittable(WorkroomItemCodec.Snapshot item) => item.Identifier != BatchServiceMachine.Id && item.Count == 1 && item.Nodes.Count == 1 &&
        (SealedCase(item) || !WorkroomMachineAssembly.Sealed(item) && !CollectionProtection.Contains(item) &&
        (item.Nodes[0].Machine != null || item.Nodes[0].SlotItems.Count != 0 ||
            WorkroomComponentTemplates.TryWhole(item.Identifier, out _, out _, out _)));

    internal static ComponentAssemblyPlan ComponentPlan(WorkroomItemCodec.Snapshot source)
    {
        WorkroomComponentTemplates.TryWhole(source.Identifier, out var family, out var tier, out _);
        var node = source.Nodes[0];
        var existing = node.Composition;
        long residual = 0, baseline = 0;
        if (source.Broken && existing == null)
        {
            residual = 1; baseline = 5;
            if (node.State.TryGetValue(ComponentItemDefinitions.SplitBudgetTag, out var budget) && budget["valueEnabled"].BoolValue())
            {
                baseline = long.Parse(budget["internalValueString"].ToString(), CultureInfo.InvariantCulture);
                residual = Math.Max(1, source.Value);
            }
        }
        return ComponentAssembly.Quote(new ComponentAssemblyInput(ComponentAssemblyMode.Split, family.Key, true, true,
            CollectionProtection.Contains(source), source.Broken, existing != null, source.Count, source.Nodes.Count,
            node.SlotItems.Count, tier, node.UniqueId, source.Value, residual, baseline, node.DamageSeed,
            existing?.Select(part => ComponentFacts.Part(part)) ?? Enumerable.Empty<ComponentPartFacts>(),
            WorkroomComponentTemplates.Prices, ComponentCatalog.Find(source.Identifier)!.Model,
            existing == null ? WorkroomComponentParts.ReadFactorySplit(node, baseline) : null));
    }

    internal static int OutputCount(WorkroomItemCodec.Snapshot source, bool deep)
    {
        var node = source.Nodes[0];
        if (node.Machine is { } machine)
            return 1 + machine.Parts.Sum(part => deep && Splittable(part.Item) ? OutputCount(part.Item, true) : 1);
        if (node.SlotItems.Count != 0 || SealedCase(source))
            return 1 + node.SlotItems.Sum(item => deep && Splittable(item) ? OutputCount(item, true) : 1);
        var plan = ComponentPlan(source);
        if (!plan.Allowed) throw new InvalidOperationException("拆修机拆件计划无效：" + plan.Refusal);
        // Component children are leaves, so deeper traversal stops here.
        return plan.ExistingComposition ? node.Composition!.Count : plan.CreatedParts.Count;
    }

    internal static IReadOnlyList<WorkroomItemCodec.Snapshot> Split(WorkroomItemCodec.Snapshot source, bool deep, Func<bool> current)
    {
        var node = source.Nodes[0];
        var outputs = new List<WorkroomItemCodec.Snapshot>();
        if (node.Machine is { } machine)
        {
            outputs.Add(machine.Body);
            outputs.AddRange(machine.Parts.Select(part => part.Item));
        }
        else if (node.SlotItems.Count != 0 || SealedCase(source))
        {
            var shell = MachineSnapshot.EmptyCrate(source, current);
            if (shell == null) throw new InvalidOperationException("拆修机原件在开壳期间变化。");
            outputs.Add(shell); outputs.AddRange(node.SlotItems);
        }
        else
        {
            var plan = ComponentPlan(source);
            if (!plan.Allowed) throw new InvalidOperationException("拆修机拆件计划无效：" + plan.Refusal);
            if (plan.ExistingComposition) outputs.AddRange(node.Composition!);
            else foreach (var part in plan.CreatedParts)
            {
                outputs.Add(ComponentAssemblyAdapter.CreateSplitPart(part, source));
                if (!current()) throw new InvalidOperationException("拆修机来源在拆件工厂回调期间变化。");
            }
            if (!plan.ExistingComposition) WorkroomComponentParts.ValidateComposition(outputs);
        }
        if (!deep) return outputs;
        var expanded = new List<WorkroomItemCodec.Snapshot>();
        foreach (var item in outputs)
        {
            if (Splittable(item)) expanded.AddRange(Split(item, true, current));
            else expanded.Add(item);
        }
        return expanded;
    }

    internal static bool Repairable(WorkroomItemCodec.Snapshot item, bool highTierCases) => Bare(item) &&
        ItemSnapshotFacts.SnapshotBroken(item) && !CollectionProtection.Contains(item) &&
        (WorkroomComponentTemplates.TryPart(item.Identifier, out var family, out var kind, out _) ?
            PartProcessing.Requirements(family.Key, kind,
                WorkroomComponentParts.ProcessingTier(item)).Count != 0 :
            ComponentCatalog.Find(item.Identifier) is { } spec && !WorkroomMachineAssembly.Sealed(item) &&
            MachineRepair.BodyRepairAllowed(spec.Owner.IsCase ? "case" : spec.Owner.Tag == ComponentCatalog.MotherboardTag ? "motherboard" : "",
                spec.Tier, highTierCases));

    internal static IReadOnlyDictionary<string, int> RepairMaterials(WorkroomItemCodec.Snapshot item)
    {
        if (WorkroomComponentTemplates.TryPart(item.Identifier, out var family, out var kind, out _))
            return PartProcessing.Requirements(family.Key, kind, WorkroomComponentParts.ProcessingTier(item));
        var spec = ComponentCatalog.Find(item.Identifier)!;
        return MachineRepair.BodyRecipe(spec.Owner.IsCase ? "case" : "motherboard", spec.Tier);
    }

    internal static WorkroomItemCodec.Snapshot Repair(WorkroomItemCodec.Snapshot item)
    {
        if (WorkroomComponentTemplates.TryPart(item.Identifier, out _, out _, out _))
        {
            var repaired = WorkroomComponentParts.Repair(item);
            PartProcessingAdapter.ValidateRepair(item, repaired);
            return repaired;
        }
        var spec = ComponentCatalog.Find(item.Identifier)!;
        var intact = new ComponentCatalog.Item(spec.Model, false);
        return MachineRepairAdapter.RepairBody(item, new RepairPlan(RepairRefusal.None, intact.Id, intact.Value,
            Array.Empty<MaterialRequirement>(), Array.Empty<string>()));
    }
}
