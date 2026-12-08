using System;
using System.Collections.Generic;
using System.Linq;

namespace PCExpansion;

internal static class ServerRoomRackRules
{
    internal enum Refusal { None, RackLocked, BodySource, BodyTier, BrokenDoctor, NoMachine, Running, PartSource, PartKind, BrokenPart, SlotsFull, PartMissing }
    internal sealed class Part
    {
        internal readonly string Kind;
        internal readonly int Count, Nodes, Tier, SlotItems;
        internal readonly bool Intact, Leaf, Machine, AssemblyTag, Collection, Composition, AllowsComposition;
        internal Part(string kind, int count, int nodes, int tier, bool intact, bool leaf, bool machine,
            int slotItems, bool assemblyTag, bool collection, bool composition, bool allowsComposition)
        { Kind = kind; Count = count; Nodes = nodes; Tier = tier; Intact = intact; Leaf = leaf;
          Machine = machine; SlotItems = slotItems; AssemblyTag = assemblyTag; Collection = collection;
          Composition = composition; AllowsComposition = allowsComposition; }
    }
    internal readonly struct Slot
    {
        internal readonly string Kind;
        internal readonly int Index;
        internal Slot(string kind, int index) { Kind = kind; Index = index; }
    }
    internal static bool Available(string place) => place is "room" or "box";
    internal static Refusal Rack(int rack, int unlocked, bool occupied, int highestTier, string place,
        int count, ServerRoomMachineCatalog.Model? model, bool intact)
    {
        if (rack < 0 || rack >= unlocked || occupied) return Refusal.RackLocked;
        if (!Available(place) || count != 1 || model == null) return Refusal.BodySource;
        if (model.Tier > highestTier) return Refusal.BodyTier;
        return model.DoctorBody && !intact ? Refusal.BrokenDoctor : Refusal.None;
    }
    internal static Refusal Move(bool exists, bool poweredOn, bool leased) =>
        !exists ? Refusal.NoMachine : poweredOn || leased ? Refusal.Running : Refusal.None;
    internal static bool ValidComponent(Part part, string expectedKind, string machineKind) =>
        part.Count == 1 && part.Nodes == 1 && part.Tier is >= 1 and <= 5 &&
        expectedKind is "gpu" or "cpu" or "ram" && part.Kind == expectedKind &&
        !part.Leaf && !part.Machine && part.SlotItems == 0 && !part.AssemblyTag &&
        (!part.Composition || part.AllowsComposition) &&
        (!part.Collection || part.Intact && (expectedKind == "gpu" || machineKind == ServerRoomMachineCatalog.Server));
    internal static string? PartKind(Part part) =>
        part.Count == 1 && part.Nodes == 1 && part.Kind is "gpu" or "cpu" or "ram" ? part.Kind : null;
    internal static Refusal Install(string place, Part part, string machineKind)
    {
        if (!Available(place) || part.Count != 1) return Refusal.PartSource;
        var kind = PartKind(part);
        if (kind == null || !ValidComponent(part, kind, machineKind)) return Refusal.PartKind;
        return !part.Intact ? Refusal.BrokenPart : Refusal.None;
    }
    internal static int FirstSlot(ServerRoomMachineCatalog.Model model, string kind, IEnumerable<Slot> installed)
    {
        var occupied = new HashSet<int>(installed.Where(slot => slot.Kind == kind).Select(slot => slot.Index));
        for (var index = 0; index < model.Slots(kind); index++) if (!occupied.Contains(index)) return index;
        return -1;
    }
    internal static bool ValidSlots(ServerRoomMachineCatalog.Model model, IEnumerable<Slot> installed)
    {
        var slots = new HashSet<string>(StringComparer.Ordinal);
        foreach (var slot in installed)
            if (slot.Index < 0 || slot.Index >= model.Slots(slot.Kind) || !slots.Add(slot.Kind + "." + slot.Index)) return false;
        return true;
    }
    internal static bool UniqueIdentities(IEnumerable<int> identities)
    {
        var seen = new HashSet<int>();
        foreach (var identity in identities) if (!seen.Add(identity)) return false;
        return true;
    }
    internal static long Value(long body, IEnumerable<long> parts)
    {
        if (body < 0) throw new InvalidOperationException("专用机器缺少保存价值。");
        foreach (var value in parts)
        { if (value < 0) throw new InvalidOperationException("专用机器配件保存价值无效。"); body = checked(body + value); }
        return body;
    }
    internal sealed class Assessment
    {
        internal readonly bool Intact;
        internal readonly IReadOnlyList<string> MissingParts;
        internal bool CanSell { get; }
        internal bool CanRun => CanSell && MissingParts.Count == 0;
        internal Assessment(bool intact, IReadOnlyList<string> missing, bool partsAvailable)
        { Intact = intact; MissingParts = missing; CanSell = intact && partsAvailable; }
    }
    internal static Assessment Assess(string machineKind, bool bodyIntact, IEnumerable<(string Kind, bool Intact)> parts, bool partsAvailable = true)
    {
        var values = parts.ToArray();
        var required = machineKind == ServerRoomMachineCatalog.Mining ? new[] { "gpu" } : new[] { "cpu", "ram" };
        return new Assessment(bodyIntact && values.All(part => part.Intact),
            Array.AsReadOnly(required.Where(kind => !values.Any(part => part.Kind == kind)).ToArray()), partsAvailable);
    }
}
