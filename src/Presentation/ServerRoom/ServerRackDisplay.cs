using System;
using System.Collections.Generic;
using System.Linq;

namespace PCExpansion;

// The view receives scalar facts; source ordering and action captions do not
// require native inventory objects or a live storage document.
internal static class ServerRackDisplay
{
    internal sealed class Source
    {
        internal string Id { get; }
        internal string Place { get; }
        internal string Identifier { get; }
        internal string RawName { get; }
        internal string Name => string.IsNullOrWhiteSpace(RawName) ? Identifier : RawName;
        internal long Value { get; }
        internal Source(string id, string place, string identifier, string name, long value)
        { Id = id; Place = place; Identifier = identifier; RawName = name; Value = value; }
    }
    internal sealed class ActionState
    {
        internal string ActionKey { get; }
        internal bool Allowed { get; }
        internal ActionState(bool bodies, bool movable, bool intact, bool space)
        {
            ActionKey = !intact ? "damaged" : !space ? "no_slot" : bodies ? "rack" : "install";
            Allowed = movable && intact && space;
        }
    }
    internal sealed class SourcePage
    {
        internal int Page { get; }
        internal int Count { get; }
        internal IReadOnlyList<Source> Rows { get; }
        internal SourcePage(int page, int count, IEnumerable<Source> rows)
        { Page = page; Count = count; Rows = Array.AsReadOnly(rows.ToArray()); }
    }

    internal static SourcePage Sources(IEnumerable<Source> sources, int requestedPage, int pageSize)
    {
        if (pageSize <= 0) throw new ArgumentOutOfRangeException(nameof(pageSize));
        var ordered = sources.OrderBy(source => source.Place == "room" ? 0 : 1)
            .ThenBy(source => source.RawName, StringComparer.Ordinal).ToArray();
        var page = Math.Clamp(requestedPage, 0, Math.Max(0, (ordered.Length - 1) / pageSize));
        return new SourcePage(page, ordered.Length, ordered.Skip(page * pageSize).Take(pageSize));
    }
}
