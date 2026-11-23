using System;
using System.Collections.Generic;
using System.Linq;

namespace PCExpansion.Logic.Workroom;

internal sealed class RecyclingItemFacts
{
    internal readonly int Count, NodeCount, SlotItemCount;
    internal readonly long Value;
    internal readonly bool Machine, Composition, Protected, TemplateWhole, WholeCandidate, PartRecognized, PartMetadata, Broken;
    internal RecyclingItemFacts(int count, int nodes, int slots, long value, bool machine, bool composition,
        bool protectedItem, bool templateWhole, bool wholeCandidate, bool partRecognized, bool partMetadata, bool broken = false)
    { Count = count; NodeCount = nodes; SlotItemCount = slots; Value = value; Machine = machine; Composition = composition;
        Protected = protectedItem; TemplateWhole = templateWhole; WholeCandidate = wholeCandidate;
        PartRecognized = partRecognized; PartMetadata = partMetadata; Broken = broken; }
}
internal sealed class RecyclingSourceFacts
{
    internal readonly string Id, Place, Slot;
    internal readonly RecyclingItemFacts Item;
    internal RecyclingSourceFacts(string id, string place, string slot, RecyclingItemFacts item)
    { Id = id; Place = place; Slot = slot; Item = item; }
}
internal sealed class RecyclingOutput
{
    internal readonly long Count, Spent, Remainder;
    internal RecyclingOutput(long count, long spent, long remainder) { Count = count; Spent = spent; Remainder = remainder; }
}
internal sealed class RecyclingPlan
{
    internal readonly string Reason;
    internal readonly long TotalValue, Budget, OutputCount, Spent, Remainder;
    internal bool Allowed => Reason == "ready";
    internal RecyclingPlan(string reason, long total, long budget, long count, long spent, long remainder)
    { Reason = reason; TotalValue = total; Budget = budget; OutputCount = count; Spent = spent; Remainder = remainder; }
}
internal static class Recycling
{
    internal static readonly IReadOnlyList<string> MaterialIds = Array.AsReadOnly(new[]
        { "common_electronic", "wire", "scrap_metal", "nuts_metal", "printer_plastic" });
    internal static bool IsMaterial(string id) => MaterialIds.Contains(id);
    internal static bool Eligible(RecyclingItemFacts item) => item.Broken && item.Count == 1 && item.Value >= 0 &&
        item.NodeCount == 1 && item.SlotItemCount == 0 && !item.Machine && !item.Composition &&
        !item.Protected && !item.TemplateWhole && (item.WholeCandidate || item.PartRecognized && item.PartMetadata);
    internal static bool Available(RecyclingSourceFacts source) =>
        (source.Place == "room" || source.Place == "box" || source.Place == "slot" && source.Slot == "entry.disassembly") &&
        Eligible(source.Item);
    internal static long Budget(long value, int percent)
    {
        if (value < 0) throw new ArgumentOutOfRangeException(nameof(value));
        return percent switch
        {
            50 => value / 2 + value % 2,
            75 => checked(value / 4 * 3 + (value % 4 * 3 + 3) / 4),
            100 => value,
            _ => throw new ArgumentOutOfRangeException(nameof(percent))
        };
    }
    // Only newly manufactured rejects use this cap; saved items retain their recorded value.
    internal static long ManufacturedBrokenValue(long intactValue, long materialAndFeeCost) =>
        Math.Max(1, Math.Min(intactValue / 5 + (intactValue % 5 == 0 ? 0 : 1),
            checked(materialAndFeeCost / 4 * 3 + (materialAndFeeCost % 4 * 3 + 3) / 4)));
    internal static RecyclingOutput Output(long budget, long unitValue)
    {
        if (budget < 0 || unitValue <= 0) throw new ArgumentOutOfRangeException(nameof(unitValue));
        var count = budget / unitValue;
        var spent = checked(count * unitValue);
        return new RecyclingOutput(count, spent, budget - spent);
    }
    internal static string SelectionRefusal(IReadOnlyList<RecyclingSourceFacts> sources, string materialId)
    {
        if (!IsMaterial(materialId)) return "invalid_material";
        if (sources.Count == 0) return "empty";
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var source in sources)
            if (string.IsNullOrEmpty(source.Id) || !ids.Add(source.Id) || !Available(source)) return "invalid_source";
        return "";
    }
    internal static RecyclingPlan Quote(IReadOnlyList<RecyclingSourceFacts> sources, string materialId,
        int percent, long unitValue, int maxOutputs)
    {
        var refusal = SelectionRefusal(sources, materialId);
        if (refusal.Length != 0) return new(refusal, 0, 0, 0, 0, 0);
        long total = 0;
        foreach (var source in sources) total = checked(total + source.Item.Value);
        var budget = Budget(total, percent);
        var output = Output(budget, unitValue);
        return new(output.Count == 0 ? "zero" : output.Count > maxOutputs ? "full" : "ready",
            total, budget, output.Count, output.Spent, output.Remainder);
    }
}
