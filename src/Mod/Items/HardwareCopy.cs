using System;
using PCExpansion.Logic.Workroom;

namespace PCExpansion;

// Appearance follows the inventory artwork, so parts sharing a sprite share its description.
internal static class HardwareCopy
{
    internal static string Appearance(string id)
    {
        if (ComponentCatalog.Find(id) is { } whole) return WholeAppearance(whole);
        string artwork;
        var platform = false;
        if (ComponentItemText.TryCustomCore(id, out _, out var coreAsset))
            artwork = coreAsset;
        else if (ComponentRecipes.TryPart(id, out var part))
            artwork = WorkroomComponentParts.PartArtworkName(part, id.EndsWith("_broken", StringComparison.Ordinal));
        else if (ServerRoomMachine.TryDefinition(id, out var machine))
            artwork = ServerRoomHardware.ArtworkName(machine);
        else if (!ItemSprites.TryInventoryArtwork(id, out artwork, out _, out platform))
            return "";
        return AppearanceText(artwork, platform);
    }

    internal static string WholeAppearance(ComponentCatalog.Item whole)
    {
        var asset = whole.Owner.Tag == ComponentCatalog.HddTag
            ? "component_ssd_t" + whole.Tier : whole.Model.AssetName;
        return AppearanceText(ComponentItemText.StateAsset(asset, whole.Broken), whole.Model.Platform != null);
    }

    private static string AppearanceText(string artwork, bool platform)
    {
        if (platform) return AmdPlatformContent.Text(artwork, "appearance");
        var key = "hardware.appearance." + artwork;
        return LanguageText.HasKey(key) ? LanguageText.Get(key) : "";
    }

    internal static string Purpose(string id)
    {
        if (ComponentRecipes.TryPart(id, out var part))
            return LanguageText.Get("hardware.purpose." + part.Family.Key);

        return id switch
        {
            "pcrepair.collection.bridal_miku" or "pcrepair.collection.sponsor_4070" or
                "pcrepair.collection.tactical_690" => LanguageText.Get("hardware.purpose.collection_gpu"),
            "pcrepair.collection.tactical_690_broken" or "pcrepair.collection.doctor_machine_broken" =>
                LanguageText.Get("hardware.purpose.collection_damaged"),
            "pcrepair.collection.e5_2666v3" => LanguageText.Get("hardware.purpose.collection_cpu"),
            "pcrepair.collection.ryzen_9800x3d" => LanguageText.Get("hardware.purpose.boxed_cpu"),
            "pcrepair.collection.rtx6000_ada" => LanguageText.Get("hardware.purpose.boxed_gpu"),
            ServerRoomMachineCatalog.Doctor => LanguageText.Get("hardware.purpose.doctor"),
            ServerRoomMiningModel.ArrayCoprocessor => LanguageText.Get("serverroom.item.array_coprocessor_description"),
            _ => ""
        };
    }

    internal static string SpecialFlavor(string id)
    {
        if (id == "pcrepair.mining_case_t1") return LanguageText.Get("serverroom.item.flavor");
        if (!ServerRoomMachine.TryDefinition(id, out var machine) ||
            machine.Model.DoctorBody && id != ServerRoomMachineCatalog.DoctorProduction) return "";
        return LanguageText.Get("hardware.flavor." + id.Substring("pcrepair.".Length));
    }

    internal static string ArrayBonus() => LanguageText.Get("hardware.array.bonus");
    internal static string RatedVram(string amount) => LanguageText.Get("hardware.vram.rated", amount);
    internal static string PartValue(long intact) => LanguageText.Get("hardware.part.saved_value", intact);
}
