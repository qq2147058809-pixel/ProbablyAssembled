using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using PCExpansion.Logic.Workroom;

namespace PCExpansion;

// Language binding stays with native item presentation.
internal static class ComponentItemText
{
    internal static string Name(ComponentCatalog.Item item)
    {
        if (item.Model.TextKeyPrefix is string prefix)
            return CustomText(prefix, StateAsset(item.Model.AssetName, item.Broken), "name");
        var model = item.Model.Name;
        if (item.Owner.Tag == ComponentCatalog.HddTag)
            return LanguageText.Get(item.Broken ? "item.display.broken" : "item.display.intact",
                LanguageText.Argument("workroom.component.ssd"), model, item.Tier);
        return LanguageText.Get(item.Broken ? "item.display.broken" : "item.display.intact",
            LanguageText.Argument(item.Owner.NameKey), model, item.Tier);
    }

    internal static string ProductName(ComponentCatalog.Item item, long capacityGB)
    {
        var name = Name(item);
        if (capacityGB > 0 && item.Owner.Tag is ComponentCatalog.RamTag or ComponentCatalog.HddTag)
            return Regex.Replace(name, @"\d+\s*(?:GB|TB)", WorkroomComponentParts.FormatCapacity(capacityGB));
        return name;
    }

    internal static string? ManualTitle(string? rawClaim)
    {
        var claim = string.IsNullOrEmpty(rawClaim) ? null :
            WorkroomJson.Deserialize<WorkroomComponentParts.ClaimInfo>(rawClaim, WorkroomStorageState.JsonOptions);
        return claim is { Version: 1, Source: "manual" } && !string.IsNullOrWhiteSpace(claim.Model) ? claim.Model : null;
    }

    internal static string WholeTitle(ComponentCatalog.Item item, long capacityGB, bool assembled)
    {
        var name = ProductName(item, capacityGB);
        return assembled ? name + WorkroomMachineAssembly.Text("assembled_name") : name;
    }

    internal static bool HasCapacityTitle(ComponentCatalog.Item item) =>
        item.Owner.Tag is ComponentCatalog.RamTag or ComponentCatalog.HddTag;

    internal static long InstalledCapacity(List<WorkroomItemCodec.Snapshot>? parts) =>
        parts?.Sum(part => (long)part.Nodes[0].Part!.CapacityGB) ?? 0;

    // A native tooltip reads its title and body separately. Retain only their derived values,
    // keyed by the immutable serialized composition, never the item or its decoded tree.
    private sealed record MemoryText(ComponentCatalog.Item Spec, string Locale, bool Ready, long Capacity, string Details);
    private static readonly ConditionalWeakTable<string, MemoryText> memoryText = new();

    internal static (long Capacity, string Details) NativeMemoryText(GameItem item, ComponentCatalog.Item spec)
    {
        if (!item.IsTag(WorkroomComponentParts.CompositionTag)) return (0, "");
        var raw = item.state.GetTag(WorkroomComponentParts.CompositionTag).valueString;
        if (!memoryText.TryGetValue(raw, out var text) || text.Spec != spec ||
            text.Locale != LanguageText.LocaleCode || text.Ready != LanguageText.Ready)
        {
            var parts = WorkroomComponentParts.ReadComposition(item)!;
            text = new MemoryText(spec, LanguageText.LocaleCode, LanguageText.Ready, InstalledCapacity(parts), WholeDetails(spec, parts));
            memoryText.Remove(raw);
            memoryText.Add(raw, text);
        }
        return (text.Capacity, text.Details);
    }

    internal static string Description(ComponentCatalog.Item item) =>
        WholePurpose(item) + "\n" + HardwareCopy.WholeAppearance(item);

    private static string WholePurpose(ComponentCatalog.Item item)
    {
        if (item.Model.TextKeyPrefix is string prefix)
            return CustomText(prefix, StateAsset(item.Model.AssetName, item.Broken), "description");
        return item.Owner.Tag == ComponentCatalog.HddTag
            ? WorkroomComponentTemplates.Text(item.Broken ? "ssd_broken_description" : "ssd_description")
            : LanguageText.Get("item.type." + item.Owner.Stem + (item.Broken ? ".broken" : ".intact"));
    }

    internal static string Flavor(ComponentCatalog.Item item) => item.Model.TextKeyPrefix is string prefix
        ? CustomText(prefix, StateAsset(item.Model.AssetName, item.Broken), "flavor")
        : LanguageText.Get("flavor." + item.Owner.Stem + ".t" + item.Tier + (item.Broken ? ".broken" : ".intact"));

    internal static string StateAsset(string assetName, bool broken) => broken ? assetName + "_broken" : assetName;

    internal static bool TryCustomCore(string id, out ComponentCatalog.Model model, out string assetKey)
    {
        model = ComponentCatalog.ForCore(id)!;
        if (model?.Gpu?.CoreAssetName is not string assetName)
        {
            assetKey = "";
            return false;
        }

        assetKey = StateAsset(assetName, id.EndsWith("_broken", StringComparison.Ordinal));
        return true;
    }

    internal static string? SnapshotTag(WorkroomItemCodec.Node? node, string tag, bool readBaseValue = false)
    {
        if (node == null || !node.ModifiedState.TryGetValue(tag, out var active) ||
            !active.TryGetValue("valueEnabled", out var enabled) || enabled.Type != JTokenType.Boolean || !enabled.BoolValue())
            return null;
        var fields = readBaseValue && node.State.TryGetValue(tag, out var saved) ? saved : active;
        return fields.TryGetValue("internalValueString", out var stored) && stored.Type == JTokenType.String ? stored.TextValue() : null;
    }

    internal static object CapacityLabel(string family) => family switch
    {
        "gpu" => LanguageText.Argument("hardware.spec.gpu"),
        "ram" => LanguageText.Argument("hardware.spec.ram"),
        _ => LanguageText.Argument("hardware.spec.ssd")
    };

    internal static string WholeDetails(ComponentCatalog.Item item, List<WorkroomItemCodec.Snapshot>? composition)
    {
        if (composition != null)
            return WorkroomComponentParts.CompositionDetails(WorkroomComponentParts.EffectiveTier(composition), composition);
        if (item.Model.Gpu is { } gpu)
        {
            var amount = WorkroomComponentParts.SpecCapacity(gpu.StandardMemoryGB);
            return item.Broken ? HardwareCopy.RatedVram(amount) : LanguageText.Get("workroom.component.capacity_summary",
                CapacityLabel("gpu"), amount);
        }
        var tag = item.Owner.Tag;
        if (tag is not (ComponentCatalog.RamTag or ComponentCatalog.HddTag or ComponentCatalog.PsuTag)) return "";
        var family = ComponentRecipes.Family(tag == ComponentCatalog.RamTag ? "ram" : tag == ComponentCatalog.HddTag ? "ssd" : "psu");
        var kind = tag == ComponentCatalog.RamTag ? "memory" : tag == ComponentCatalog.HddTag ? "flash" : "power";
        var module = ComponentRecipes.DefaultPart(family, kind, item.Tier);
        var count = family.DefaultCount(kind, item.Tier);
        if (kind == "power")
            return LanguageText.Get("hardware.power.rated", count * ComponentRecipes.PsuWatts(module.Tier));
        var amountText = WorkroomComponentParts.SpecCapacity(count * module.CapacityGB);
        var label = CapacityLabel(family.Key);
        return item.Broken ? LanguageText.Get("hardware.capacity.rated", label, amountText) :
            LanguageText.Get("workroom.component.capacity_summary", label, amountText);
    }

    internal static string WithDetails(string description, ComponentCatalog.Item spec, List<WorkroomItemCodec.Snapshot>? composition)
    {
        var details = WholeDetails(spec, composition);
        return details.Length == 0 ? description : description + "\n" + details;
    }

    internal static string CustomText(string prefix, string assetKey, string field) =>
        prefix == "item.amd." ? AmdPlatformContent.Text(assetKey, field) : LanguageText.Get(prefix + assetKey + "." + field);
}
