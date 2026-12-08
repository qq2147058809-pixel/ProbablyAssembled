using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;

namespace PCExpansion;

// The addon owns its data, language CSVs and artwork. The host owns the factory directory.
internal sealed class AmdPlatformContent
{
    internal const string ModId = "pcexpansionamd";
    private readonly Dictionary<string, byte[]> artwork = new(StringComparer.Ordinal);
    internal readonly ComponentCatalog.PlatformPart[] Parts;
    internal static AmdPlatformContent? Active { get; private set; }

    internal AmdPlatformContent(IReadOnlyDictionary<string, byte[]> files)
    {
        foreach (var pair in files)
            if (pair.Key.EndsWith(".png", StringComparison.Ordinal))
                artwork.Add(pair.Key, (byte[])pair.Value.Clone());
        using var reader = new StreamReader(new MemoryStream(files["platform.json"], false));
        var data = ContentJson.ParseObject(reader.ReadToEnd());
        var parts = new List<ComponentCatalog.PlatformPart>();
        static long ReadPrice(JToken row, string field)
        {
            // The JSON reader represents in-range integer tokens as Int64.
            if (row[field] is JValue { Value: long price } && price is > 0 and <= int.MaxValue) return price;
            throw new InvalidDataException($"AMD platform {row["key"]}: {field} must be a positive Int32.");
        }
        foreach (var row in (JArray)data["cpus"]!)
            parts.Add(new((string)row["key"]!, (string)row["name"]!, (int)row["tier"]!, ReadPrice(row, "price"),
                ReadPrice(row, "diePrice"), (int)row["game"]!, (int)row["render"]!, (int)row["load"]!));
        foreach (var row in (JArray)data["boards"]!)
            parts.Add(new((string)row["key"]!, (string)row["name"]!, (int)row["tier"]!, ReadPrice(row, "price")));
        Parts = parts.ToArray();
    }

    // Native Set only stores a delegate. Once the directory has confirmed the whole batch,
    // derive every business view synchronously on the registration thread, before returning.
    internal void Activate(ComponentCatalog.Index components)
    {
        try
        {
            ComponentCatalog.Use(components);
            ProductionCatalog.Use(ProductionCatalog.CreatePlatform());
            var definitions = ItemSetup.BuildDefinitions();
            var planner = CaseUnboxing.CreatePlanner();
            var boxes = SeizureBoxes.CreateCatalog();
            ProductionContractConfiguration.ClearModelCache();
            ItemSetup.PlatformDefinitions = definitions;
            CaseUnboxing.SetPlanner(planner);
            SeizureBoxes.SetCatalog(boxes);
            Active = this;
        }
        finally
        {
            if (Active != this)
            {
                ComponentCatalog.Use(ComponentCatalog.BuiltIn);
                ProductionCatalog.Use(ProductionCatalog.BuiltIn);
            }
        }
    }

    internal static void Deactivate()
    {
        Active = null;
        ComponentCatalog.Use(ComponentCatalog.BuiltIn);
        ProductionCatalog.Use(ProductionCatalog.BuiltIn);
        ProductionContractConfiguration.ClearModelCache();
        ItemSetup.PlatformDefinitions = null;
        CaseUnboxing.SetPlanner(null);
        SeizureBoxes.SetCatalog(null);
    }

    internal byte[] Artwork(string asset) => artwork.TryGetValue(asset + ".png", out var png) ? png :
        throw new InvalidDataException("AMD platform artwork is missing: " + asset);

    internal static string Text(string asset, string field)
    {
        var key = asset + "_" + field;
        return LanguageText.Ready ? ModHelper.GetLocalized(ModId, key) : key;
    }
}
