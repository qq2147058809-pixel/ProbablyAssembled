namespace PCExpansion;

/// <summary>Presentation and tags for dedicated rack bodies.</summary>
internal static class ServerRoomHardware
{
    internal const string MarkerTag = "PCEXPANSION_SERVER_HARDWARE";
    internal const int GridWidth = 5, GridHeight = 3;
    internal static string ArtworkName(ServerRoomMachine.Definition definition, bool rack = false) =>
        definition.Model.DoctorBody
            ? (rack ? "collection_doctor_machine_rack_intact" : ItemSprites.CollectionArtworkName(
                definition.Identifier == ServerRoomMachineCatalog.DoctorProduction ? ServerRoomMachineCatalog.Doctor : definition.Identifier))
            : "server_room_" + (rack ? "rack_" : "") + definition.Kind + "_case_t" + definition.Tier;

    internal static string ProductionName() => LanguageText.Get("serverroom.item.doctor_machine_production");
    internal static string Name(ServerRoomMachine.Definition definition) =>
        definition.Identifier == ServerRoomMachineCatalog.DoctorProduction ? ProductionName() :
        definition.Model.DoctorBody ? LanguageText.Get("collection.doctor_machine.name") :
        LanguageText.Get(definition.Kind == ServerRoomMachine.Mining ?
            "serverroom.item.mining" : "serverroom.item.server", definition.Tier);

    internal static bool IsHardware(GameItem? item) => item != null &&
        ServerRoomMachine.TryDefinition(Core.Clean(item.identifier), out _);

}
