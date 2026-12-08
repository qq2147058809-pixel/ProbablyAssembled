using System;
using System.Collections.Generic;
using System.Linq;

namespace PCExpansion;

// Inputs contain native assessment and parsed item facts; all capacity and
// operating arithmetic is independent of snapshots, registry and game objects.
internal static class ServerRoomCapacity
{
    private static readonly int[] Compute = { 10, 16, 25, 39, 60 };
    private static readonly int[] GpuMemory = { 8, 8, 12, 16, 32 };
    private static readonly int[] CpuMemory = { 8, 16, 32, 48, 64 };
    private static readonly int[] BoxWatts = { 12, 18, 25, 32, 45 };
    private static readonly int[] CpuWatts = { 45, 65, 95, 135, 170 };
    private static readonly int[] GpuWatts = { 45, 65, 95, 135, 190 };
    private static readonly int[] RamWatts = { 3, 4, 5, 6, 8 };

    internal sealed class Part
    {
        internal readonly string Kind, Identifier;
        internal readonly int Index, Tier;
        internal readonly long MemoryGB;
        internal readonly bool Intact;
        internal readonly decimal? BaseCompute, Watts;
        internal readonly long? RequiredMemoryGB;
        internal Part(string kind, int index, int tier, long memoryGB, bool intact, string identifier,
            decimal? baseCompute = null, long? requiredMemoryGB = null, decimal? watts = null)
        { Kind = kind; Index = index; Tier = tier; MemoryGB = memoryGB; Intact = intact;
          Identifier = identifier; BaseCompute = baseCompute; RequiredMemoryGB = requiredMemoryGB; Watts = watts; }
    }
    internal sealed class Input
    {
        internal readonly string Kind;
        internal readonly int Tier;
        internal readonly bool BodyIntact, DoctorBody, AssessmentCanRun, AssessmentIntact;
        internal readonly IReadOnlyList<string> MissingParts;
        internal readonly IReadOnlyList<Part> Parts;
        internal Input(string kind, int tier, bool bodyIntact, bool doctorBody, bool canRun,
            bool intact, IEnumerable<string> missingParts, IEnumerable<Part> parts)
        { Kind = kind; Tier = tier; BodyIntact = bodyIntact; DoctorBody = doctorBody;
          AssessmentCanRun = canRun; AssessmentIntact = intact;
          MissingParts = Array.AsReadOnly(missingParts.ToArray()); Parts = Array.AsReadOnly(parts.ToArray()); }
    }
    internal sealed class GpuResult
    {
        internal int Index { get; }
        internal string Identifier { get; }
        internal int Tier { get; }
        internal bool Intact { get; }
        internal long MemoryGB { get; }
        internal long RequiredMemoryGB { get; }
        internal decimal BaseCompute { get; }
        internal decimal Watts { get; }
        internal bool IsCoprocessor { get; }
        internal decimal EffectiveCompute => Intact && MemoryGB >= 4 ? BaseCompute : 0m;
        internal GpuResult(Part part)
        {
            Index = part.Index; Identifier = part.Identifier; Tier = part.Tier; Intact = part.Intact;
            IsCoprocessor = Identifier == ServerRoomMiningModel.ArrayCoprocessor;
            if (IsCoprocessor) return;
            MemoryGB = part.MemoryGB;
            RequiredMemoryGB = part.RequiredMemoryGB ?? GpuMemory[Tier - 1];
            BaseCompute = part.BaseCompute ?? Compute[Tier - 1];
            Watts = part.Watts ?? GpuWatts[Tier - 1];
        }
    }
    internal sealed class Result
    {
        internal string Kind { get; }
        internal int Tier { get; }
        internal bool CanRun { get; }
        internal bool Intact { get; }
        internal decimal BaseCompute { get; }
        internal decimal EffectiveCompute { get; }
        internal decimal Fraction => BaseCompute == 0 ? 0 : EffectiveCompute / BaseCompute;
        internal long MemoryGB { get; }
        internal long RequiredMemoryGB { get; }
        internal decimal Watts { get; }
        internal decimal CapacityWatts { get; }
        internal int DailyFee => ServerRoomMiningModel.ElectricityCost(Watts, 1m);
        internal IReadOnlyList<string> MissingParts { get; }
        internal IReadOnlyList<GpuResult> Gpus { get; }
        internal Result(Input input, decimal compute, decimal effective, long memory, long required,
            decimal watts, IEnumerable<GpuResult> gpus)
        {
            var cards = gpus.OrderBy(gpu => gpu.Index).ToArray();
            Kind = input.Kind; Tier = input.Tier; BaseCompute = compute; EffectiveCompute = effective;
            MemoryGB = memory; RequiredMemoryGB = required; Watts = watts;
            CapacityWatts = input.DoctorBody ? 0m : watts;
            CanRun = input.Kind == "mining"
                ? input.BodyIntact && cards.Any(gpu => gpu.Intact && !gpu.IsCoprocessor)
                : input.AssessmentCanRun;
            Intact = input.AssessmentIntact; MissingParts = input.MissingParts; Gpus = Array.AsReadOnly(cards);
        }
    }
    internal static Result Evaluate(Input input)
    {
        if (input.Kind is not ("mining" or "server") || input.Tier is < 1 or > 5)
            throw new ArgumentException("专用机器容量事实无效。");
        decimal watts = BoxWatts[input.Tier - 1], compute = 0, effective = 0;
        long memory = 0, required = 0;
        var cards = new List<GpuResult>();
        foreach (var part in input.Parts)
        {
            if (part.Tier is < 1 or > 5 || part.MemoryGB < 0)
                throw new ArgumentException("安装件容量事实无效。");
            if (part.Kind == "ram")
            { memory = checked(memory + part.MemoryGB); watts += RamWatts[part.Tier - 1]; continue; }
            if (part.Kind == "gpu")
            {
                var card = new GpuResult(part); cards.Add(card);
                compute += card.BaseCompute;
                watts += card.Watts;
                memory = checked(memory + card.MemoryGB);
                required = checked(required + card.RequiredMemoryGB);
                effective += card.EffectiveCompute;
                continue;
            }
            compute += part.BaseCompute ?? Compute[part.Tier - 1];
            watts += part.Watts ?? CpuWatts[part.Tier - 1];
            required = checked(required + (part.RequiredMemoryGB ?? CpuMemory[part.Tier - 1]));
        }
        if (input.Kind == "server") effective = required == 0 ? 0 : compute * Math.Min((decimal)memory / required, 1m);
        if (input.Kind == "server" && !input.AssessmentCanRun || !input.BodyIntact) effective = 0;
        return new Result(input, compute, effective, memory, required, watts, cards);
    }
}
