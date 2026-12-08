namespace PCExpansion;

// Saved strings are part of the native item snapshot. Project current copy when reading the UI.
internal static class SpecialHardwareText
{
    internal static string DedicatedDescription(ServerRoomMachine.Definition definition)
    {
        var id = definition.Identifier;
        var appearance = HardwareCopy.Appearance(id);
        if (id == ServerRoomMachineCatalog.DoctorProduction)
            return LanguageText.Get("serverroom.item.doctor_machine_production_description") + "\n" + appearance;
        if (definition.Kind == ServerRoomMachine.Mining)
            return LanguageText.Get("serverroom.item.mining_description") + "\n" + appearance;
        return LanguageText.Get("serverroom.item.server_description") + "\n" + appearance;
    }

    internal static string ArrayDescription() =>
        HardwareCopy.Purpose(ServerRoomMiningModel.ArrayCoprocessor) + "\n" +
        HardwareCopy.Appearance(ServerRoomMiningModel.ArrayCoprocessor) + "\n" + HardwareCopy.ArrayBonus();

    internal static string SupplyDescription(string id) =>
        ProductionSupplyItems.Purpose(id) + "\n" + HardwareCopy.Appearance(id);

    internal static bool IsHardwareCollection(CollectionCatalog.Definition definition) =>
        CollectionHardwareProfiles.TryComponent(definition.IntactId, out _) ||
        definition.IntactId is ServerRoomMachineCatalog.Doctor or "pcrepair.collection.ryzen_9800x3d" or "pcrepair.collection.rtx6000_ada";

    internal static string CollectionDescription(string id, CollectionCatalog.Definition definition)
    {
        var effect = CollectionItemDefinitions.Effect(definition);
        return IsHardwareCollection(definition)
            ? HardwareCopy.Purpose(id) + "\n" + HardwareCopy.Appearance(id) + "\n" + effect : effect;
    }

    internal static bool TryNativeDescription(GameItem item, out string description)
    {
        var id = Core.Clean(item.identifier);
        if (!TryDescription(id, out description, out var machineBody)) return false;
        if (machineBody && WorkroomMachineAssembly.Read(item) is { } machine)
            description += "\n" + AssemblySummary(machine.Parts.Count, ServerRoomMachine.AssessValidated(machine).CanRun);
        return true;
    }

    internal static bool TryNativeFlavor(GameItem item, out string flavor) =>
        TryFlavor(Core.Clean(item.identifier), out flavor);

    internal static bool TrySnapshot(WorkroomItemCodec.Snapshot item, ItemInformationPresentation.Facts facts)
    {
        var id = item.Identifier;
        if (!TryDescription(id, out var description, out var machineBody)) return false;
        if (machineBody && item.Nodes.Count != 0 && item.Nodes[0].Machine is { } machine)
            description += "\n" + AssemblySummary(machine.Parts.Count, ServerRoomMachine.Assess(machine).CanRun);
        facts.ShortDescription = facts.LongDescription = description;
        TryFlavor(id, out facts.Flavor);
        return true;
    }

    private static string AssemblySummary(int count, bool ready) =>
        LanguageText.Get("serverroom.item.assembled_description", count,
            ready ? LanguageText.Argument("serverroom.item.ready") : LanguageText.Argument("serverroom.item.incomplete"));

    private static bool TryDescription(string id, out string description, out bool machineBody)
    {
        machineBody = false;
        if (ServerRoomMachine.TryDefinition(id, out var definition) &&
            (!definition.Model.DoctorBody || id == ServerRoomMachineCatalog.DoctorProduction))
        {
            machineBody = true;
            description = DedicatedDescription(definition);
        }
        else if (id == ServerRoomMiningModel.ArrayCoprocessor)
            description = ArrayDescription();
        else if (ProductionCatalog.IsDieSupply(id))
            description = SupplyDescription(id);
        else if (NativeItemInteraction.ProjectedCollection(id) is { } collection)
        {
            machineBody = id == ServerRoomMachineCatalog.Doctor;
            description = CollectionDescription(id, collection);
        }
        else
        {
            description = "";
            return false;
        }
        return true;
    }

    private static bool TryFlavor(string id, out string flavor)
    {
        flavor = HardwareCopy.SpecialFlavor(id);
        if (flavor.Length != 0) return true;
        if (NativeItemInteraction.ProjectedCollection(id) is { } collection)
        {
            flavor = CollectionItemDefinitions.Flavor(collection);
            return true;
        }
        return id == ServerRoomMiningModel.ArrayCoprocessor || ProductionCatalog.IsDieSupply(id);
    }
}
