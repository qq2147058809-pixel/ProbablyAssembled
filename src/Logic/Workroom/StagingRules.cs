using System;
using System.Collections.Generic;
using System.Linq;

namespace PCExpansion.Logic.Workroom;

internal enum PlacementDestination { Processing, ComponentAssembly, Motherboard, Case }
internal enum PlacementSurface { Components, Motherboard, Case }
internal sealed class StagingItemFacts
{
    internal readonly string Family, Kind, MachineFamily;
    internal readonly bool Dedicated, Whole, Broken, Cpu, Bare, CollectionRepair;
    internal readonly int Count, Tier;
    internal StagingItemFacts(string family, string kind, string machineFamily, bool dedicated,
        bool whole, bool broken, bool cpu, bool bare, int count, int tier, bool collectionRepair = false)
    { Family = family; Kind = kind; MachineFamily = machineFamily; Dedicated = dedicated; Whole = whole;
        Broken = broken; Cpu = cpu; Bare = bare; Count = count; Tier = tier; CollectionRepair = collectionRepair; }
}
internal sealed class StagingRoute
{
    internal readonly PlacementDestination Destination;
    internal readonly string Family, Slot, Refusal;
    internal readonly bool Repair;
    internal bool Allowed => Refusal.Length == 0;
    internal StagingRoute(PlacementDestination destination, string family, string slot, string refusal = "", bool repair = false)
    { Destination = destination; Family = family; Slot = slot; Refusal = refusal; Repair = repair; }
}
internal static class StagingRules
{
    internal static HashSet<string> ComponentModeSlots() => ComponentRecipes.All.SelectMany(ComponentRecipes.Slots)
        .Append("entry.body").ToHashSet(StringComparer.Ordinal);
    internal static HashSet<string> Expanded(IEnumerable<string> source)
    {
        var slots = source.ToHashSet(StringComparer.Ordinal);
        foreach (var family in ComponentRecipes.All)
            if (slots.Contains(family.Key + ".body")) slots.UnionWith(ComponentRecipes.Slots(family));
        foreach (var family in new[] { MachineLayout.Motherboard, MachineLayout.Case })
            if (slots.Contains(MachineLayout.MainSlot(family))) slots.UnionWith(MachineLayout.Slots(family));
        return slots;
    }
    internal static bool Matches(PlacementDestination destination, PlacementSurface surface) => surface switch
    {
        PlacementSurface.Components => destination == PlacementDestination.Processing || destination == PlacementDestination.ComponentAssembly,
        PlacementSurface.Motherboard => destination == PlacementDestination.Motherboard,
        _ => destination == PlacementDestination.Case
    };
    internal static StagingRoute Route(StagingItemFacts item, PlacementSurface surface, IReadOnlyList<StagingRoute> openSlots)
    {
        StagingRoute result;
        if (item.Count != 1) return new(PlacementDestination.Processing, "", "", "single");
        if (item.CollectionRepair) return surface == PlacementSurface.Components ?
            new(PlacementDestination.Processing, "", "entry.disassembly") :
            new(PlacementDestination.Processing, "", "", "unsupported");
        if (item.Dedicated) return new(PlacementDestination.Processing, "", "", "server_room");
        if (item.MachineFamily.Length != 0)
            result = new(item.MachineFamily == MachineLayout.Motherboard ? PlacementDestination.Motherboard : PlacementDestination.Case,
                item.MachineFamily, MachineLayout.MainSlot(item.MachineFamily), "", item.Broken && item.Bare && item.Tier >= 1 && item.Tier <= 3);
        else if (item.Whole)
            result = new(PlacementDestination.Processing, item.Family, "entry.disassembly");
        else if (item.Family.Length != 0 && item.Broken || item.Cpu && item.Broken)
            result = new(PlacementDestination.Processing, item.Family, "entry.disassembly");
        else if (item.Family.Length != 0 && item.Kind == "body")
            result = new(PlacementDestination.ComponentAssembly, item.Family, item.Family + ".body");
        else if (item.Family.Length != 0 || item.Cpu)
        {
            var targets = openSlots.Where(slot => Matches(slot.Destination, surface)).ToArray();
            return targets.Length == 1 ? targets[0] :
                new StagingRoute(PlacementDestination.Processing, "", "", targets.Length == 0 ? "no_slot" : "ambiguous");
        }
        else return new(PlacementDestination.Processing, "", "", "unsupported");
        return Matches(result.Destination, surface) ? result :
            new StagingRoute(result.Destination, result.Family, result.Slot, "unsupported");
    }
    internal static bool CompatibleTiers(IEnumerable<(string Kind, int Tier)> source, bool allowBoardCpuTierGap)
    {
        var parts = source.ToArray();
        if (parts.Where(part => part.Kind == "ram").Select(part => part.Tier).Distinct().Skip(1).Any()) return false;
        if (!allowBoardCpuTierGap) return WithinSpan(parts);
        // Only the board/CPU pair is exempt. Both must still fit the other parts.
        return WithinSpan(parts.Where(part => part.Kind != "cpu")) &&
            WithinSpan(parts.Where(part => part.Kind != "motherboard"));
    }
    private static bool WithinSpan(IEnumerable<(string Kind, int Tier)> parts)
    {
        var min = int.MaxValue;
        var max = int.MinValue;
        foreach (var part in parts)
        {
            min = Math.Min(min, part.Tier);
            max = Math.Max(max, part.Tier);
            if (max - min > 3) return false;
        }
        return true;
    }
}
