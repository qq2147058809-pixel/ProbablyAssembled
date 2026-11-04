using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace PCExpansion;

/// <summary>收藏稳定身份、槽位、尺寸与修复材料规则。</summary>
internal static class CollectionCatalog
{
    internal sealed class Definition
    {
        internal Definition(string slug, int slot, int width, int height, bool repairable = false)
        {
            TypeId = "pcrepair.collection." + slug;
            IntactId = TypeId;
            BrokenId = repairable ? TypeId + "_broken" : null;
            SlotIndex = slot; Width = width; Height = height;
        }
        internal string TypeId { get; }
        internal string IntactId { get; }
        internal string? BrokenId { get; }
        internal int SlotIndex { get; }
        internal int Width { get; }
        internal int Height { get; }
    }

    private static readonly ReadOnlyCollection<Definition> definitions = Array.AsReadOnly(new[]
    {
        new Definition("bridal_miku", 0, 2, 4),
        new Definition("miku_plush", 1, 2, 2),
        new Definition("sponsor_4070", 2, 2, 4),
        new Definition("tactical_690", 3, 2, 4, true),
        new Definition("e5_2666v3", 4, 2, 2),
        new Definition("luoxi_toolbox", 5, 3, 2),
        new Definition("jiang_bai_hat", 6, 2, 2),
        new Definition("ryzen_9800x3d", 7, 2, 2),
        new Definition("rtx6000_ada", 8, 3, 2),
        new Definition("doctor_machine", 9, 5, 3, true),
        new Definition("blue_fish", 10, 2, 3),
        new Definition("limited_coin", 11, 1, 1),
        new Definition("golden_xiya", 12, 2, 3),
        new Definition("fish_ornament", 13, 3, 2),
        new Definition("seven_dreams", 14, 2, 3)
    });

    internal static IReadOnlyList<Definition> All => definitions;
    internal static Definition? Find(string? identifier)
    {
        foreach (var definition in definitions)
            if (string.Equals(identifier, definition.IntactId, StringComparison.Ordinal) ||
                definition.BrokenId != null && string.Equals(identifier, definition.BrokenId, StringComparison.Ordinal))
                return definition;
        return null;
    }
    internal static bool IsBroken(string? identifier) =>
        identifier != null && Find(identifier)?.BrokenId == identifier;

    // Only these two collection identities have a repair conversion.
    internal static IReadOnlyDictionary<string, int> RepairMaterials(string typeId) => typeId switch
    {
        "pcrepair.collection.tactical_690" => tacticalRecipe,
        "pcrepair.collection.doctor_machine" => doctorRecipe,
        _ => throw new InvalidOperationException("该藏品没有修复配方。")
    };
    private static readonly IReadOnlyDictionary<string, int> tacticalRecipe =
        new ReadOnlyDictionary<string, int>(new Dictionary<string, int>(StringComparer.Ordinal)
        { ["common_electronic"] = 6, ["wire"] = 3, ["nuts_metal"] = 2 });
    private static readonly IReadOnlyDictionary<string, int> doctorRecipe =
        new ReadOnlyDictionary<string, int>(new Dictionary<string, int>(StringComparer.Ordinal)
        { ["common_electronic"] = 40, ["wire"] = 20, ["nuts_metal"] = 20, ["metal_ingot"] = 10 });
}
