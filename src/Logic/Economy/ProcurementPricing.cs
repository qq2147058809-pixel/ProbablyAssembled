using System;
using System.Collections.Generic;
using System.Linq;
using PCExpansion.Logic.Workroom;

namespace PCExpansion;

// Supplier acquisition only. These K values do not change repair recipes,
// recycling, stored item values, customer sale prices or contract rewards.
internal static class ProcurementPricing
{
    private static readonly long[] Rotors = { 12, 23, 57, 92, 127 };
    private static readonly long[] Thermals = { 19, 59, 127, 177, 245 };
    private static readonly long[] Capacitors = { 61, 80, 200, 279, 479 };
    private static readonly long[] Cases = { 77, 110, 251, 339, 361 };
    private static readonly long[] Boards = { 74, 152, 321 };

    internal static decimal UnitBase(string family, string kind, int tier, string specification,
        long intact, bool broken)
    {
        if (!broken) return intact;
        if (kind == "body") return family switch
        { "gpu" => 16, "ram" => 7, "ssd" => 16, "psu" => 5, "fan" => 7, "cooler" => 14, _ => intact * .25m };
        if (family == "fan" && kind == "rotor") return Rotors[tier - 1];
        if (family == "cooler" && kind == "thermal") return Thermals[tier - 1];
        if (family == "psu" && kind == "power") return Capacitors[tier - 1];
        if (family == "cooler" && kind == "fan") return specification == "enhanced" ? 11 : 7;
        return intact * .25m;
    }

    internal static decimal WholeBase(string stem, int tier, long intact, bool broken)
    {
        if (!broken) return intact * 1.10m;
        if (stem == "computer_case") return Cases[tier - 1];
        if (stem == "component_motherboard" && tier <= 3) return Boards[tier - 1];
        // No composition has been exposed: the known damaged whole is one
        // unit. Never predict its hidden split damage or multiply its residual.
        return intact * .25m;
    }

    internal static decimal CompositionBase(IReadOnlyList<ComponentPartFacts> parts, long? quotedBasis = null)
    {
        if (!parts.Any(part => part.Broken))
        {
            // Keep the reviewed GraphicsQuote basis, including its existing
            // VRAM adjustment and basis rounding; only acquisition rounds last.
            var basis = quotedBasis ?? (parts[0].Family == "gpu" ? ComponentAssembly.GraphicsQuote(parts) : ComponentAssembly.Value(parts));
            return basis * 1.10m;
        }
        // Procurement values the public GPU core against usable installed VRAM
        // before applying its damage coefficient. The player's damaged-item
        // sale path in GraphicsQuote deliberately remains unchanged.
        var gpu = parts[0].Family == "gpu";
        var memory = gpu ? parts.Where(part => part.Kind == "memory" && !part.Broken).Sum(part => (long)part.CapacityGB) : 0;
        decimal total = 0;
        foreach (var part in parts)
        {
            if (gpu && part.Kind == "core")
            {
                var core = ComponentAssembly.GraphicsCoreValue(part.Tier, part.Intact, memory);
                total += part.Broken ? core * .25m : core;
            }
            else total += UnitBase(part.Family, part.Kind, part.Tier, part.Specification, part.Intact, part.Broken);
        }
        return total;
    }

    internal static long Quote(decimal acquisitionBase, long marketPercent, double finalFactor = 1, bool directed = false)
    {
        var unitPrice = Math.Max(1L, (long)decimal.Ceiling(acquisitionBase * (1m + marketPercent / 100m) * (decimal)finalFactor));
        return directed ? (long)decimal.Ceiling(unitPrice * 1.25m) : unitPrice;
    }
}
