using System;
using System.Collections.Generic;
using System.Linq;

namespace PCExpansion;

// Presentation keys never change custody or the source records.
internal static class WorkroomQueryPresentation
{
    internal static readonly string[] Categories =
        { "all", "cpu", "motherboard", "gpu", "ram", "ssd", "psu", "fan", "cooler", "case", "material", "gallery", "other" };

    internal static (string Identifier, string Name, long Value, bool Broken, string Signature, string? Single) GroupKey(
        string identifier, string name, long value, bool broken,
        string place, string recordId, bool complete, bool groupable, string groupSignature) =>
        (identifier, name, value, broken, groupSignature, place == "box" && complete && groupable ? null : recordId);

    internal static T[] SortGroups<T>(IEnumerable<T> groups,
        Func<T, (string Place, string Category, string Name, bool Broken, long Value)> readKey) =>
        // Stable ordering retains the first occurrence when all sort keys tie.
        groups.Select(group => (Group: group, Key: readKey(group)))
            .OrderBy(row => row.Key.Place == "box")
            .ThenBy(row => Array.IndexOf(Categories, row.Key.Category))
            .ThenBy(row => row.Key.Name, StringComparer.Ordinal)
            .ThenBy(row => row.Key.Broken)
            .ThenByDescending(row => row.Key.Value)
            .Select(row => row.Group)
            .ToArray();

    internal static bool MatchesText(string? query, string? name, string? identifier)
    {
        var text = (query ?? "").Trim();
        return text.Length == 0 || (name ?? "").IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0 ||
            (identifier ?? "").IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0;
    }
}

/// <summary>Read-only list windows; storage scrolls by rows, the picker by pages.</summary>
internal readonly record struct WorkroomQueryWindow
{
    public int Offset { get; }
    public int First { get; }
    public int End { get; }
    public int Page { get; }
    public int Pages { get; }

    public WorkroomQueryWindow(int Offset, int First, int End, int Page, int Pages)
    {
        this.Offset = Offset;
        this.First = First;
        this.End = End;
        this.Page = Page;
        this.Pages = Pages;
    }

    internal static WorkroomQueryWindow Scrolling(int count, int size, int offset)
    {
        Validate(count, size);
        offset = Math.Clamp(offset, 0, Math.Max(0, count - size));
        var end = (int)Math.Min(count, (long)offset + size);
        // A full final window may start between pages. Number it by its last row.
        return new(offset, count == 0 ? 0 : offset + 1, end, PagesFor(end, size), PagesFor(count, size));
    }

    internal static WorkroomQueryWindow Paged(int count, int size, int page)
    {
        Validate(count, size);
        page = Math.Clamp(page, 0, Math.Max(0, (count - 1) / size));
        var offset = page * size;
        return new(offset, count == 0 ? 0 : offset + 1, (int)Math.Min(count, (long)offset + size),
            page + 1, PagesFor(count, size));
    }

    // Preserve the old comparison and lazy name lookup: unavailable status wins,
    // names use ordinal order, and equal keys stay equal (no new tie-break rule).
    internal static int CompareAvailability<T>(T left, T right, Func<T, bool> unavailable, Func<T, string> name)
    {
        var order = unavailable(left).CompareTo(unavailable(right));
        return order != 0 ? order : StringComparer.Ordinal.Compare(name(left), name(right));
    }

    private static int PagesFor(int count, int size) => (int)Math.Max(1, ((long)count + size - 1) / size);
    private static void Validate(int count, int size)
    {
        if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
        if (size <= 0) throw new ArgumentOutOfRangeException(nameof(size));
    }
}
