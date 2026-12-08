using System;
using System.Collections.Generic;
using System.Linq;

namespace PCExpansion.Logic.Workroom;

internal enum MachineAssemblyMode { Assemble, Disassemble }
internal sealed class MachineSlotFacts
{
    internal readonly string Kind;
    internal readonly int Index;
    internal bool WrongPlatform { get; init; }
    internal readonly bool Matches;
    internal MachineSlotFacts(string kind, int index, bool matches) { Kind = kind; Index = index; Matches = matches; }
}
internal sealed class MachineAssemblyInput
{
    internal readonly string Family;
    internal readonly bool HasBody, ValidBody, Bare, HasMachine, Sealed;
    internal readonly int Tier, FixedContents;
    internal readonly IReadOnlyList<MachineSlotFacts> Staged;
    internal MachineAssemblyInput(string family, bool hasBody, bool validBody, bool bare, bool hasMachine,
        bool sealedBox, int tier, int fixedContents, IEnumerable<MachineSlotFacts> staged)
    {
        Family = family; HasBody = hasBody; ValidBody = validBody; Bare = bare; HasMachine = hasMachine;
        Sealed = sealedBox; Tier = tier; FixedContents = fixedContents;
        Staged = Array.AsReadOnly(staged.ToArray());
    }
}
internal sealed class MachineAssemblyPlan
{
    internal readonly MachineAssemblyMode Mode;
    internal readonly string Refusal;
    internal readonly bool OpenBox;
    internal bool Allowed => Refusal.Length == 0;
    internal MachineAssemblyPlan(MachineAssemblyMode mode, string refusal, bool openBox = false)
    { Mode = mode; Refusal = refusal; OpenBox = openBox; }
}
internal static class MachineAssembly
{
    // Completeness is an assessment, never an assembly requirement.
    internal static MachineAssemblyPlan Quote(MachineAssemblyInput input, MachineAssemblyMode mode)
    {
        if (input.Family != MachineLayout.Motherboard && input.Family != MachineLayout.Case ||
            !input.HasBody || !input.ValidBody) return new(mode, "wrong_slot");
        if (mode == MachineAssemblyMode.Disassemble)
        {
            if (input.Staged.Count != 0) return new(mode, "occupied");
            return new(mode, input.HasMachine || input.FixedContents > 0 || input.Sealed ? "" : "wrong_slot", !input.HasMachine);
        }
        if (!input.Bare || input.Staged.Count == 0) return new(mode, "wrong_slot");
        if (input.Staged.Any(part => part.WrongPlatform)) return new(mode, "platform_mismatch");
        var slots = new HashSet<string>(StringComparer.Ordinal);
        foreach (var part in input.Staged)
            if (!part.Matches || part.Index < 0 || part.Index >= MachineLayout.Count(input.Family, part.Kind, input.Tier) ||
                !slots.Add(part.Kind + "." + part.Index)) return new(mode, "wrong_slot");
        return new(mode, "");
    }
    internal static long Value(long bodyValue, IEnumerable<long> installedValues)
    {
        var result = bodyValue;
        foreach (var value in installedValues) result = checked(result + value);
        return result;
    }
}
