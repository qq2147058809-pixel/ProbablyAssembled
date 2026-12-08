using System;
using System.Collections.Generic;
using System.Linq;

namespace PCExpansion;

internal static class GalleryCatalog
{
    internal const string Prefix = "pcrepair.gallery.";
    internal const string BoxId = Prefix + "blind_box";

    internal sealed class Definition
    {
        internal string Id { get; }
        internal string Key { get; }
        internal int Year { get; }
        internal int Width { get; }
        internal int Height { get; }
        internal int Index { get; }

        internal Definition(string key, int year, int width, int height, int index)
        {
            Id = Prefix + key;
            Key = key;
            Year = year;
            Width = width;
            Height = height;
            Index = index;
        }
    }

    internal static IReadOnlyList<Definition> All { get; } = Array.AsReadOnly(new Definition[]
    {
        new("intel_8088", 1979, 2, 2, 0),
        new("next_board", 1988, 4, 4, 1),
        new("orchid_voodoo", 1996, 2, 4, 2),
        new("radeon_9700_pro", 2002, 2, 4, 3),
        new("raptor_x", 2006, 2, 3, 4),
        new("phenom_x3_720", 2009, 2, 2, 5),
        new("xeon_e3_1230_v2", 2012, 2, 2, 6),
        new("titan_x_maxwell", 2015, 2, 4, 7),
        new("gtx_1080_ti", 2017, 2, 4, 8),
        new("threadripper_3990x", 2020, 2, 2, 9),
        new("rtx_3060_launch", 2021, 2, 4, 10),
        new("h100_pcie", 2022, 2, 4, 11),
        new("instinct_mi300x", 2023, 2, 2, 12),
        new("rtx_5090_dual_signed", 2026, 2, 4, 13),
        new("rubin_gpu", 2026, 2, 2, 14),
    });

    private static readonly Dictionary<string, Definition> byId =
        All.ToDictionary(model => model.Id, StringComparer.Ordinal);

    internal static Definition? Find(string id) => byId.TryGetValue(id, out var model) ? model : null;

    internal static bool IsItem(string id) => id == BoxId || Find(id) != null;
}