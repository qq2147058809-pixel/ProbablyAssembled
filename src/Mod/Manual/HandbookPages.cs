using System;

namespace PCExpansion;

internal enum HandbookLayout
{
    Disassembly, Workroom, Board, RepairMaterials, Capacitors, Boot, Comparison, Buyers, Purchase, Gallery, Collectibles,
    Steps, CoinMemory, RigFaults, Modes, Lease, Quote, AutoSale, Accounts,
    FirstRotor, Index, Batch, Scanner, Furnace, RotorRecipes, Dies, Queue
}

internal sealed class HandbookRow
{
    internal readonly string Art, Heading, Text;
    internal HandbookRow(string art, string heading, string text)
    {
        Art = art;
        Heading = heading;
        Text = text;
    }
}

internal sealed class HandbookPage
{
    internal readonly string Heading, Band, Note;
    internal readonly HandbookLayout Layout;
    internal readonly HandbookRow[] Rows;
    internal readonly HandbookDiagram Diagram;
    internal HandbookPage(string heading, HandbookLayout layout, string band, HandbookRow[] rows, string note = "")
    {
        Heading = heading;
        Layout = layout;
        Band = band;
        Rows = rows;
        Diagram = new HandbookDiagram(layout, rows);
        Note = note;
    }
}

internal static partial class HandbookPages
{
    internal static string? VanillaItemId(string id) => id switch
    {
        "vanilla:electronic1" => "common_electronic",
        "vanilla:wire" => "wire",
        "vanilla:nuts_metal_pile" => "nuts_metal",
        "vanilla:printer_plastic" => "printer_plastic",
        "vanilla:scrap_metal" => "scrap_metal",
        "vanilla:metal_ingot" => "metal_ingot",
        "vanilla:energy_credit" => "energy_credit",
        _ => null
    };

    internal static HandbookPage[] Read(string id) => id switch
    {
        HandbookIds.Assembly => Assembly(),
        HandbookIds.Server => Server(),
        HandbookIds.Machine => Machine(),
        _ => throw new ArgumentOutOfRangeException(nameof(id))
    };

    internal static string Title(string id) => id switch
    {
        HandbookIds.Assembly => LanguageText.Get("handbook.a.name"),
        HandbookIds.Server => LanguageText.Get("handbook.b.name"),
        HandbookIds.Machine => LanguageText.Get("handbook.c.name"),
        _ => throw new ArgumentOutOfRangeException(nameof(id))
    };
}
