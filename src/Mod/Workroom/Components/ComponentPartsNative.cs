using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using PCExpansion.Logic.Workroom;
using HarmonyLib;
using UnityEngine;

namespace PCExpansion;

/// <summary>叶子件及组成记录。元数据随原版标签保存，快照副本供纯数据预览使用。</summary>
internal static partial class WorkroomComponentParts
{
    private static readonly Dictionary<string, Sprite> sprites = new();
    internal static PartInfo? ReadPart(GameItem item)
    {
        if (!item.IsTag(PartTag)) return null;
        var part = WorkroomJson.Deserialize<PartInfo>(item.state.GetTag(PartTag).valueString, WorkroomStorageState.JsonOptions)
            ?? throw new InvalidOperationException("部件价格记录为空。");
        if (part.Version != PartVersion) throw new InvalidOperationException("部件保存版本不支持。");
        return part;
    }
    internal static uint? ReadSeed(GameItem item)
    {
        if (!item.IsTag(SeedTag)) return null;
        if (!uint.TryParse(item.state.GetTag(SeedTag).valueString, NumberStyles.Integer, CultureInfo.InvariantCulture, out var seed))
            throw new InvalidOperationException("损坏种子无效。");
        return seed;
    }
    internal static void EnsureSeed(GameItem item, string family)
    {
        if (WorkroomItemCodec.Restoring || item.IsTag(SeedTag)) return;
        item.EnableTag(SeedTag, false);
        item.state.GetTag(SeedTag).SetString(StableSeed(family, item.uniqueId).ToString(CultureInfo.InvariantCulture));
    }
    internal const string FactorySplitTag = "PCREPAIR_GPU_FACTORY_SPLIT_V1";

    // A factory card is still unopened merchandise. Freeze the leaves without allocating native identities.
    internal static void SaveFactorySplit(GameItem item, ComponentCatalog.Item spec, long intactBudget)
    {
        var plan = ComponentAssembly.PlanSplit(ComponentRecipes.Family("gpu"), spec.Tier, intactBudget, true,
            ReadSeed(item)!.Value, 1, 1, WorkroomComponentTemplates.Prices, spec.Model);
        var saved = new JArray(plan.Select(part => new JObject
        {
            ["id"] = part.Definition.Identifier + (part.Broken ? "_broken" : ""),
            ["value"] = part.Intact
        }));
        item.EnableTag(FactorySplitTag, false);
        item.state.GetTag(FactorySplitTag).SetString(saved.ToString(Formatting.None));
    }

    internal static IReadOnlyList<PlannedComponentPart>? ReadFactorySplit(WorkroomItemCodec.Node node, long intactBudget)
    {
        if (!node.State.TryGetValue(FactorySplitTag, out var tag) || !tag["valueEnabled"].BoolValue()) return null;
        var spec = ComponentCatalog.Find(node.Identifier);
        if (spec?.Broken != true || spec.Model.IsLegacy || spec.Model.Gpu is not { } gpu)
            throw new InvalidOperationException("显卡出厂拆件记录与型号不符。");

        // Only the derived tag payload is recoverable. Null lets both callers use
        // their ordinary split plan with the saved budget, seed and native identity.
        var raw = tag["internalValueString"].ToString();
        JArray saved;
        try { saved = JArray.Parse(raw, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error }); }
        catch (JsonReaderException) { return null; }

        if (saved.Count != gpu.ModuleCount + 2) return null;
        var leaves = new List<PlannedComponentPart>(saved.Count);
        var remaining = intactBudget;
        foreach (var token in saved)
        {
            if (token is not JObject row || row["id"]?.Type != JTokenType.String ||
                !ComponentRecipes.TryPart((string)row["id"]!, out var part) ||
                row["value"] is not { Type: JTokenType.Integer } value ||
                !long.TryParse(value.ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var intact) ||
                intact > remaining) return null;
            remaining -= intact;
            leaves.Add(new PlannedComponentPart(part, intact, ((string)row["id"]!).EndsWith("_broken", StringComparison.Ordinal)));
        }
        if (remaining != 0 || !ComponentAssembly.IsFactoryDamageCount(leaves.Count, leaves.Count(part => part.Broken)) ||
            leaves.Count(part => part.Definition.Identifier == "pcrepair.gpu_body") != 1 ||
            leaves.Count(part => part.Definition.Identifier == gpu.CoreId) != 1 ||
            leaves.Count(part => part.Definition.Family.Key == "gpu" && part.Definition.Kind == "memory" &&
                part.Definition.CapacityGB == gpu.MemoryModuleGB) != gpu.ModuleCount) return null;
        return leaves;
    }

    internal static void WritePart(GameItem item, PartInfo info)
    {
        item.EnableTag(PartTag, false);
        item.state.GetTag(PartTag).SetString(WorkroomJson.Serialize(info, WorkroomStorageState.JsonOptions));
        SetPartValue(item, info.Current);
    }
    private static void SetPartValue(GameItem item, long value)
    {
        item.EnableTag(ValueTag, false);
        item.state.GetTag(ValueTag).SetString(value.ToString(CultureInfo.InvariantCulture));
        item.SetValue(value);
    }

    internal static string PartName(WorkroomComponentTemplates.PartDefinition definition, bool broken = false)
    {
        if (ComponentItemText.TryCustomCore(WorkroomComponentTemplates.ItemId(definition, broken), out var model, out var asset) &&
            model.TextKeyPrefix is string prefix)
            return ComponentItemText.CustomText(prefix, asset, "name");
        var name = definition.Family.PartName(definition.Kind);
        if (definition.Family.Key == "psu" && definition.Kind == "power")
            name = WorkroomComponentTemplates.Text("power_part_name", name, WorkroomComponentTemplates.PsuWatts(definition.Tier));
        else if (definition.CapacityGB > 0) name = WorkroomComponentTemplates.Text("capacity_part_name", name, FormatCapacity(definition.CapacityGB));
        else if (definition.Specification != "") name = WorkroomComponentTemplates.Text("spec_part_name", name,
            WorkroomComponentTemplates.Text("spec_" + definition.Specification));
        else if (definition.Tier > 0) return WorkroomComponentTemplates.Text(broken ? "part_broken_name" : "part_name", name, definition.Tier);
        return broken ? WorkroomComponentTemplates.Text("broken_spec_name", name) : name;
    }
    internal static string PartPurpose(string id) => ComponentItemText.TryCustomCore(id, out var model, out var asset)
        ? ComponentItemText.CustomText(model.TextKeyPrefix!, asset, "description")
        : HardwareCopy.Purpose(id);

    internal static string PartDescription(WorkroomComponentTemplates.PartDefinition definition, bool broken, long? intact)
    {
        var id = WorkroomComponentTemplates.ItemId(definition, broken);
        var description = PartPurpose(id) + "\n" + HardwareCopy.Appearance(id);
        if (intact.HasValue) description += "\n" + HardwareCopy.PartValue(intact.Value);
        if (definition.CapacityGB > 0)
            description += "\n" + LanguageText.Get("hardware.part.capacity", FormatCapacity(definition.CapacityGB));
        else if (definition.Family.Key == "cooler" && definition.Kind == "fan")
            description += "\n" + LanguageText.Get("hardware.part.cooler_fan");
        if (definition.Family.Key == "psu" && definition.Kind == "power")
            description += "\n" + LanguageText.Get("hardware.part.power", WorkroomComponentTemplates.PsuWatts(definition.Tier));
        if (definition.Family.Key == "fan" && definition.Kind == "rotor")
            description += "\n" + LanguageText.Get("hardware.part.rotor");
        return description;
    }

    internal static string PartFlavor(string id) => ComponentItemText.TryCustomCore(id, out var model, out var asset)
        ? ComponentItemText.CustomText(model.TextKeyPrefix!, asset, "flavor") : "";

    internal static void UpdateText(GameItem item, WorkroomComponentTemplates.PartDefinition definition, bool broken, long intact)
    {
        var name = PartName(definition, broken);
        item.identifierName = name;
        item.SetName(name);
        item.shortDescription = item.longDescription = PartDescription(definition, broken, intact);
        item.flavorText = PartFlavor(WorkroomComponentTemplates.ItemId(definition, broken));
    }
    internal static string FormatCapacity(long capacity) => capacity >= 1024 && capacity % 1024 == 0 ? capacity / 1024 + "TB" : capacity + "GB";
    internal static string SpecCapacity(long capacity) =>
        capacity >= 1024 && capacity % 1024 == 0 ? capacity / 1024 + " TB" : capacity + " GB";

    internal static string CapacityText(IEnumerable<WorkroomItemCodec.Snapshot> parts)
    {
        var power = parts.Where(part => WorkroomComponentTemplates.TryPart(part.Identifier, out var family, out var kind, out _) &&
            family.Key == "psu" && kind == "power").ToList();
        if (power.Count > 0)
        {
            var rated = ComponentAssembly.RatedPower(ComponentFacts.Parts(power));
            var working = ComponentAssembly.RatedPower(ComponentFacts.Parts(power), true);
            return WorkroomComponentTemplates.Text("power_health_summary", power.Count, rated, working, WorkroomComponentTemplates.PsuTier(rated));
        }
        var capacitive = parts.Where(part => WorkroomComponentTemplates.TryPart(part.Identifier, out _, out var kind, out _) &&
            kind is "memory" or "flash").ToList();
        if (capacitive.Count == 0) return "";
        var total = ComponentAssembly.Capacity(ComponentFacts.Parts(capacitive));
        var family = WorkroomComponentTemplates.Definition(capacitive[0].Identifier).Family.Key;
        var label = WorkroomComponentTemplates.Text(family == "gpu" ? "capacity_vram" : family == "ram" ? "capacity_ram" : "capacity_storage");
        var intact = ComponentAssembly.Capacity(ComponentFacts.Parts(capacitive.Where(part => !part.Broken)));
        return WorkroomComponentTemplates.Text("capacity_health_summary", label, FormatCapacity(total), FormatCapacity(intact));
    }
    internal static WorkroomItemCodec.Snapshot CaptureFactory(Func<GameItem> factory)
    {
        if ((WorkroomDriver.Current?.Storage ?? throw new InvalidOperationException("库存拥有者尚未接入。")).CandidateCleanupPending) throw new InvalidOperationException("临时物品尚未清理。");
        var native = factory();
        var candidate = new WorkroomItemCodec.Candidate { Root = native, Nodes = new List<GameItem> { native } };
        WorkroomItemCodec.Snapshot snapshot;
        try { snapshot = WorkroomItemCodec.Capture(native, out var nodes); candidate.Nodes = nodes; }
        finally { WorkroomItemCodec.Destroy(candidate); }
        if ((WorkroomDriver.Current?.Storage ?? throw new InvalidOperationException("库存拥有者尚未接入。")).CandidateCleanupPending) throw new InvalidOperationException("临时物品回收尚未完成。");
        return snapshot;
    }
    internal static WorkroomItemCodec.Snapshot Repair(WorkroomItemCodec.Snapshot snapshot)
    {
        if (!WorkroomComponentTemplates.TryPart(snapshot.Identifier, out var family, out var kind, out var tier))
            throw new InvalidOperationException("只允许修理叶子部件。");
        var candidate = WorkroomItemCodec.Restore(snapshot);
        WorkroomItemCodec.Snapshot result;
        try
        {
            var item = candidate.Root; var intact = IntactValue(snapshot);
            var original = snapshot.Nodes[0].Part ?? throw new InvalidOperationException("新规格部件缺少元数据。");
            var definition = WorkroomComponentTemplates.Definition(snapshot.Identifier);
            WritePart(item, new PartInfo { Version = PartVersion, Family = family.Key, Kind = kind, Tier = tier,
                CapacityGB = original.CapacityGB, Specification = original.Specification, Intact = intact, Current = intact });
            item.DisableTag(ComponentCatalog.BrokenTag, false); item.DisableTag("BROKEN_MACHINE", false);
            item.identifier = definition.Identifier;
            item.SetSpriteQuick(item.spriteAtlasPath, definition.Identifier);
            UpdateText(item, definition, false, intact);
            result = WorkroomItemCodec.Capture(item);
        }
        finally { WorkroomItemCodec.Destroy(candidate); }
        if ((WorkroomDriver.Current?.Storage ?? throw new InvalidOperationException("库存拥有者尚未接入。")).CandidateCleanupPending) throw new InvalidOperationException("临时维修对象尚未清理。");
        return result;
    }
    internal static bool UsableMaterial(WorkroomStorageState.Record record, string id) =>
        (record.Place == "room" || record.Place == "box") && WorkroomItemCodec.IsRepairMaterial(id) &&
        !CollectionProtection.Contains(record.Item) && record.Item.Identifier == id && record.Item.Count == 1 && !record.Item.Broken && WorkroomItemCodec.StackLeaf(record.Item);
    internal static bool ConsumeMaterial(List<WorkroomStorageState.Record> next, string id, int count)
    {
        if (count <= 0 || !WorkroomItemCodec.IsRepairMaterial(id)) throw new InvalidOperationException("维修耗材数量或类别无效。");
        return PlacementRecords.ConsumeMaterial(next, id, count, UsableMaterial);
    }
    internal static List<WorkroomItemCodec.Snapshot>? ReadComposition(GameItem item)
    {
        if (!item.IsTag(CompositionTag)) return null;
        var parts = ItemSnapshotCodec.Decode<List<WorkroomItemCodec.Snapshot>>(item.state.GetTag(CompositionTag).valueString)
            ?? throw new InvalidOperationException("组成记录为空。");
        ValidateComposition(parts);
        if (!WorkroomComponentTemplates.TryWhole(item.identifier, out var whole, out _, out _) ||
            !WorkroomComponentTemplates.TryPart(parts[0].Identifier, out var family, out _, out _) || family != whole)
            throw new InvalidOperationException("组成记录与成品类别不符。");
        return parts;
    }
    internal static int ConfigurationTier(GameItem item) => WorkroomMachineFacts.Read(item) is { } machine ?
        machine.ConfigurationTier : ReadComposition(item) is { } parts ? EffectiveTier(parts) : ComponentNative.TierOf(item);
    internal static string CompositionDetails(int configurationTier, List<WorkroomItemCodec.Snapshot> parts)
    {
        var details = LanguageText.Get("hardware.composition", configurationTier, parts.Count);
        var modules = parts.Select(part => part.Nodes[0].Part!)
            .Where(part => part.CapacityGB > 0 || part.Family == "psu" && part.Kind == "power").ToList();
        if (modules.Count == 0) return details;
        if (modules[0].Kind == "power")
        {
            var watts = modules.Select(part => WorkroomComponentTemplates.PsuWatts(part.Tier)).ToArray();
            var working = modules.Where(part => !part.Broken).Sum(part => WorkroomComponentTemplates.PsuWatts(part.Tier));
            return LanguageText.Get("hardware.power.health", watts.Sum(), working) + "\n" +
                LanguageText.Get("hardware.modules.power", string.Join(" + ", watts)) + "\n" + details;
        }
        var amounts = modules.Select(part => part.CapacityGB).ToArray();
        var intact = modules.Where(part => !part.Broken).Sum(part => part.CapacityGB);
        return LanguageText.Get("hardware.capacity.health", ComponentItemText.CapacityLabel(modules[0].Family),
            SpecCapacity(amounts.Sum()), SpecCapacity(intact)) + "\n" +
            LanguageText.Get("hardware.modules.memory", string.Join(" + ", amounts)) + "\n" + details;
    }

    internal static void RefreshComposition(GameItem item)
    {
        var parts = ReadComposition(item); if (parts == null) return;
        var spec = ComponentCatalog.Find(item.identifier)!; var broken = parts.Any(part => part.Broken);
        if (spec.Broken != broken) throw new InvalidOperationException("成品状态与内部部件不符。");
        var facts = ComponentFacts.Parts(parts);
        var tier = ComponentAssembly.EffectiveTier(facts);
        if (ComponentAssembly.ProductIdentifier(ComponentRecipes.Family(facts[0].Family), tier, broken, facts) != spec.Id)
            throw new InvalidOperationException("成品身份与真实配置不符。");
        var capacityGb = ComponentAssembly.Capacity(facts);
        var name = ComponentItemText.ProductName(spec, capacityGb);
        var claim = item.IsTag(ClaimTag) ? WorkroomJson.Deserialize<ClaimInfo>(item.state.GetTag(ClaimTag).valueString,
            WorkroomStorageState.JsonOptions) : null;
        claim ??= new ClaimInfo { Version = 1 };
        if (claim.Version != 1) throw new InvalidOperationException("商品标示版本无效。");
        if (claim.Source == "actual")
        {
            claim.Model = name; claim.Tier = tier; claim.CapacityGB = capacityGb;
            item.EnableTag(ClaimTag, false);
            item.state.GetTag(ClaimTag).SetString(WorkroomJson.Serialize(claim, WorkroomStorageState.JsonOptions));
        }
        else if (claim.Source == "manual" && !string.IsNullOrWhiteSpace(claim.Model)) name = claim.Model;
        else throw new InvalidOperationException("商品标示来源无效。");
        item.identifierName = name; item.SetName(name);
        var desc = ComponentItemText.Description(spec) + "\n" + CompositionDetails(tier, parts);
        item.shortDescription = desc; item.longDescription = desc;
        ComponentNative.SetTradeProperties(item, !broken && ComponentCatalog.IsHighEndEligible(spec), !broken && ComponentCatalog.IsHighContrabandEligible(spec));
        AssemblerTrading.RefreshLowerForWorkroom(item);
        // Trade features must not change the stored base value of a composition.
        item.SetValue(ComponentAssembly.Value(facts));
    }
    internal static bool IsSpriteKey(string key) => WorkroomComponentTemplates.TryPart(key, out _, out _, out _) ||
        WorkroomComponentTemplates.TryWhole(key, out var family, out _, out _) && family.Key == "ssd";
    internal static string PartArtworkName(ComponentDefinition definition, bool broken)
    {
        var family = definition.Family;
        var kind = definition.Kind;
        var variant = "";
        if (family.PerformanceKind(kind) || family.Key == "ram" && kind == "memory")
            variant = definition.Tier >= 4 || family.Key == "ram" && definition.CapacityGB == 16 ? "_advanced" : "_ordinary";
        return ComponentItemText.StateAsset("part_" + family.Key + "_" + kind + variant, broken);
    }

    internal static Sprite? Sprite(string key)
    {
        var broken = key.EndsWith("_broken", StringComparison.Ordinal);
        WorkroomComponentTemplates.Template family; string kind; int tier;
        if (WorkroomComponentTemplates.TryWhole(key, out family, out tier, out _) && family.Key == "ssd") kind = "ssd_whole";
        else if (!WorkroomComponentTemplates.TryPart(key, out family, out kind, out tier)) return null;
        var definition = kind == "ssd_whole" ? null : WorkroomComponentTemplates.Definition(key);
        var advanced = tier >= 4 || family.Key == "ram" && definition?.CapacityGB == 16;
        var cacheKey = family.Key + "." + kind + (kind == "ssd_whole" ? ".t" + tier : advanced ? ".advanced" : "") + (broken ? ".broken" : "");
        if (sprites.TryGetValue(cacheKey, out var existing) && UiElements.Alive(existing)) return existing;
        var artwork = definition == null ? ComponentItemText.StateAsset("component_ssd_t" + tier, broken) :
            PartArtworkName(definition.Rule, broken);
        var formal = ItemSprites.PartArtwork(artwork, kind == "body" ? family.BoardWidth : kind == "ssd_whole" ? 3 : 1);
        if (formal != null) { sprites[cacheKey] = formal; return formal; }
        var width = kind == "body" ? family.BoardWidth * 16 : kind == "ssd_whole" ? 48 : 16;
        var height = kind == "body" ? family.BoardHeight * 16 : 16;
        var texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
        { name = "PCExpansion.Part." + cacheKey, filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
        var fill = broken ? new Color(.36f,.22f,.22f,1) : kind == "body" ? new Color(.12f,.42f,.30f,1) :
            advanced ? new Color(.42f,.34f,.18f,1) : new Color(.28f,.34f,.44f,1);
        for (var y = 0; y < height; y++) for (var x = 0; x < width; x++)
        {
            var color = x < 2 || y < 2 || x >= width - 2 || y >= height - 2 ? new Color(.68f,.70f,.66f,1) :
                (x + y) % 8 == 0 ? new Color(.67f,.58f,.26f,1) : fill;
            if (kind == "ssd_whole") color = x < 7 ? new Color(.74f,.65f,.30f,1) :
                y > 3 && y < 12 && x % 13 > 2 && x % 13 < 11 ? new Color(.14f,.16f,.18f,1) : fill;
            if (broken && x == y % width) color = new Color(.82f,.34f,.25f,1);
            texture.SetPixel(x, y, color);
        }
        // Generated parts also use the native inventory's alpha-hit-tested Image.
        texture.Apply(false, false); UnityEngine.Object.DontDestroyOnLoad(texture);
        var sprite = UnityEngine.Sprite.Create(texture, new Rect(0,0,width,height), new Vector2(.5f,.5f), 100);
        UnityEngine.Object.DontDestroyOnLoad(sprite); sprites[cacheKey] = sprite; return sprite;
    }
}
