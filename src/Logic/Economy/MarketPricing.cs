using System;
using System.Collections.Generic;

namespace PCExpansion;

// Prices are per whole component. Native objects, tags and saved machine JSON
// are mapped before reaching this arithmetic.
internal static class MarketPricing
{
    internal enum PartKind { Other, Cpu, Gpu, Ram }
    internal readonly struct Conditions
    {
        internal readonly bool Ai, Crypto;
        internal readonly int MaterialPercent;
        internal Conditions(bool ai, bool crypto, int materialPercent)
        { Ai = ai; Crypto = crypto; MaterialPercent = materialPercent; }
        internal double MaterialFactor => Math.Max(0, 1.0 + MaterialPercent / 100.0);
    }
    internal readonly struct Part
    {
        internal readonly PartKind Kind;
        internal readonly long Value;
        internal Part(PartKind kind, long value) { Kind = kind; Value = value; }
    }
    internal readonly struct SaleBonus
    {
        internal readonly int CpuPercent, GpuPercent;
        internal SaleBonus(int cpuPercent, int gpuPercent) { CpuPercent = cpuPercent; GpuPercent = gpuPercent; }
    }
    internal const int BonusPercent = 50;
    internal static double Multiplier(PartKind kind, Conditions events) =>
        kind == PartKind.Gpu && (events.Crypto || events.Ai) || kind == PartKind.Ram && events.Ai
            ? 1 + BonusPercent / 100.0 : 1;

    internal static long Loose(long nativeValue, PartKind kind, Conditions events)
    {
        var multiplier = Multiplier(kind, events);
        return multiplier > 1 ? checked((long)Math.Round(nativeValue * (decimal)multiplier)) : nativeValue;
    }
    internal static long AddedAssemblyValue(IReadOnlyList<Part> parts, bool isCase, Conditions events)
    {
        if (!events.Ai && !events.Crypto) return 0;
        var material = isCase ? events.MaterialFactor : 1.0;
        long extra = 0;
        foreach (var part in parts)
        {
            var multiplier = Multiplier(part.Kind, events);
            if (multiplier == 1) continue;
            extra = checked(extra + (long)Math.Round(part.Value * (material * multiplier - 1.0)));
        }
        return extra;
    }
    internal static long Assembly(long nativeValue, long machineValue, IReadOnlyList<Part> parts,
        bool isCase, Conditions events, SaleBonus sale)
    {
        var extra = AddedAssemblyValue(parts, isCase, events);
        var value = checked(nativeValue + (long)Math.Round((decimal)nativeValue * extra / machineValue));
        if (sale.CpuPercent == 0 && sale.GpuPercent == 0) return value;
        long cpu = 0, gpu = 0;
        var material = isCase ? events.MaterialFactor : 1.0;
        foreach (var part in parts)
        {
            if (part.Kind != PartKind.Cpu && part.Kind != PartKind.Gpu) continue;
            var share = part.Value;
            var multiplier = Multiplier(part.Kind, events);
            if (multiplier > 1) share = checked(share + (long)Math.Round(share * (material * multiplier - 1.0)));
            if (part.Kind == PartKind.Cpu) cpu = checked(cpu + share);
            else gpu = checked(gpu + share);
        }
        return CollectionSalePricing.Apply(value, checked(machineValue + extra), cpu, gpu, sale.CpuPercent, sale.GpuPercent);
    }
    internal static long LooseSale(long value, PartKind kind, SaleBonus sale) =>
        CollectionSalePricing.Apply(value, value, kind == PartKind.Cpu ? value : 0,
            kind == PartKind.Gpu ? value : 0, sale.CpuPercent, sale.GpuPercent);
}
