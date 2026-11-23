using System.Collections.Generic;

namespace PCExpansion;

internal enum PageInk { Body, Heading, Accent, Reverse, Rule, Solid, Wash }
internal enum PageAlign { Left, Center, Right, MiddleCenter }
internal enum PageMark { Text, Art, Fill }

internal readonly struct HandbookElement
{
    internal readonly PageMark Kind;
    internal readonly string Value;
    internal readonly int X, Y, Width, Height, Size;
    internal readonly PageInk Ink;
    internal readonly PageAlign Align;

    internal HandbookElement(PageMark kind, string value, int x, int y, int width, int height,
        int size = 0, PageInk ink = PageInk.Body, PageAlign align = PageAlign.Left)
    {
        Kind = kind;
        Value = value;
        X = x;
        Y = y;
        Width = width;
        Height = height;
        Size = size;
        Ink = ink;
        Align = align;
    }
}

// Coordinates are in the 628 × 804 native paper space. The same elements supply
// text to the game's font atlas and graphics to its reader.
internal sealed partial class HandbookDiagram
{
    private readonly HandbookRow[] rows;
    internal readonly List<HandbookElement> Elements = new();

    internal HandbookDiagram(HandbookLayout layout, HandbookRow[] rows)
    {
        this.rows = rows;
        switch (layout)
        {
            case HandbookLayout.Disassembly: Disassembly(); break;
            case HandbookLayout.Workroom: Workroom(); break;
            case HandbookLayout.Board: Board(); break;
            case HandbookLayout.RepairMaterials: RepairMaterials(); break;
            case HandbookLayout.Capacitors: Capacitors(); break;
            case HandbookLayout.Boot: Boot(); break;
            case HandbookLayout.Buyers: Buyers(); break;
            case HandbookLayout.Purchase: Purchase(); break;
            case HandbookLayout.Gallery: Gallery(); break;
            case HandbookLayout.Collectibles: Collectibles(); break;
            case HandbookLayout.CoinMemory: CoinMemory(); break;
            case HandbookLayout.RigFaults: RigFaults(); break;
            case HandbookLayout.Modes: Modes(); break;
            case HandbookLayout.Lease: Lease(); break;
            case HandbookLayout.Quote: Quote(); break;
            case HandbookLayout.AutoSale: AutoSale(); break;
            case HandbookLayout.Accounts: Accounts(); break;
            case HandbookLayout.FirstRotor: FirstRotor(); break;
            case HandbookLayout.Batch: Batch(); break;
            case HandbookLayout.Scanner: Scanner(); break;
            case HandbookLayout.Furnace: Furnace(); break;
            case HandbookLayout.RotorRecipes: RotorRecipes(); break;
            case HandbookLayout.Dies: Dies(); break;
            case HandbookLayout.Queue: Queue(); break;
            case HandbookLayout.Comparison:
            case HandbookLayout.Steps:
            case HandbookLayout.Index:
                break;
            default: throw new System.ArgumentOutOfRangeException(nameof(layout));
        }
    }

    private void Text(string value, int x, int y, int width, int height, int size,
        PageInk ink = PageInk.Body, PageAlign align = PageAlign.Left) =>
        Elements.Add(new HandbookElement(PageMark.Text, value, x, y, width, height, size, ink, align));

    private void Art(string id, int x, int y, int width, int height) =>
        Elements.Add(new HandbookElement(PageMark.Art, id, x, y, width, height));

    private void Fill(int x, int y, int width, int height, PageInk ink) =>
        Elements.Add(new HandbookElement(PageMark.Fill, string.Empty, x, y, width, height, ink: ink));

    // Derive both layers from one rectangle so a wrapped caption shares its frame's center.
    private void FramedLabel(string value, int x, int y, int width, int height, int size,
        PageInk background = PageInk.Solid)
    {
        Fill(x, y, width, height, background);
        var ink = background == PageInk.Solid ? PageInk.Reverse : PageInk.Heading;
        Text(value, x + 3, y, width - 6, height, size, ink, PageAlign.MiddleCenter);
    }

    private void Rule(int y) => Fill(78, y, 505, 1, PageInk.Rule);
}
