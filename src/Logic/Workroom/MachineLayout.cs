using System;
using System.Collections.Generic;
using System.Linq;

namespace PCExpansion.Logic.Workroom;

internal static class MachineLayout
{
    internal const string Motherboard = "motherboard", Case = "case";
    internal static string MainSlot(string family) => "machine." + family + ".body";
    internal static string Slot(string family, string kind, int index = 0) => "machine." + family + "." + kind + "." + index;
    internal static string[] Kinds(string family) => family == Motherboard ? new[] { "cpu", "cooler", "gpu", "ram", "ssd" } :
        family == Case ? new[] { "motherboard", "psu", "fan" } : Array.Empty<string>();
    internal static int Count(string family, string kind, int tier)
    {
        if (tier < 1 || tier > 5 || !Kinds(family).Contains(kind)) return 0;
        if (family == Motherboard) return kind switch
        { "gpu" => tier >= 4 ? 2 : 1, "ram" => tier >= 3 ? 4 : 2, "ssd" => tier >= 4 ? 2 : 1, _ => 1 };
        return kind == "fan" ? Math.Max(1, tier - 1) : 1;
    }
    internal static IEnumerable<string> Slots(string family, int tier = 5)
    {
        yield return MainSlot(family);
        foreach (var kind in Kinds(family))
            for (var index = 0; index < Count(family, kind, tier); index++) yield return Slot(family, kind, index);
    }
    internal static long MaximumValue(int tier, long caseValue, long motherboardValue, Func<string, long> componentMaximum)
    {
        var result = checked(caseValue + motherboardValue);
        foreach (var family in new[] { Motherboard, Case })
            foreach (var kind in Kinds(family))
                if (kind != Motherboard) result = checked(result + Count(family, kind, tier) * componentMaximum(kind));
        return result;
    }
}
