using System;
using System.Collections.Generic;
using System.Linq;

namespace PCExpansion;

// Display facts have no reference to the rule document, JSON, Unity or native
// visitors. Every row is immutable and the backing arrays remain private.
internal static class ServerOrderDisplay
{
    internal enum GreetingStatus { Offered, CounterFull, Failed }
    internal sealed class Order
    {
        internal string Id { get; }
        internal string Kind { get; }
        internal int Tier { get; }
        internal string VisitId { get; }
        internal int DueDay { get; }
        internal bool Placed { get; }
        internal int OrderDay { get; }
        internal bool Editable { get; }
        internal Order(string id, string kind, int tier, string visitId, int dueDay, bool placed, int orderDay, bool editable)
        { Id = id; Kind = kind; Tier = tier; VisitId = visitId; DueDay = dueDay; Placed = placed; OrderDay = orderDay; Editable = editable; }
    }
    internal sealed class Model
    {
        internal string Kind { get; }
        internal int Tier { get; }
        internal bool Available { get; }
        internal bool Unlocked { get; }
        internal bool CanChoose { get; }
        internal Model(string kind, int tier, bool available, bool unlocked, bool canChoose)
        { Kind = kind; Tier = tier; Available = available; Unlocked = unlocked; CanChoose = canChoose; }
    }
    internal sealed class Snapshot
    {
        internal bool Ready { get; }
        internal string? Error { get; }
        internal long Revision { get; }
        internal int Limit { get; }
        internal int HighestTier { get; }
        internal bool Enabled { get; }
        internal bool ComponentUnlocked { get; }
        internal bool DirectedUnlocked { get; }
        internal int Today { get; }
        internal int CatalogDay { get; }
        internal IReadOnlyList<Order> Orders { get; }
        internal IReadOnlyList<Model> Catalog { get; }
        internal Snapshot(bool ready, string? error, long revision, int limit, int highestTier,
            bool enabled, bool componentUnlocked, bool directedUnlocked, int today, int catalogDay,
            IEnumerable<Order> orders, IEnumerable<Model> catalog)
        {
            Ready = ready; Error = error; Revision = revision; Limit = limit; HighestTier = highestTier;
            Enabled = enabled; ComponentUnlocked = componentUnlocked; DirectedUnlocked = directedUnlocked;
            Today = today; CatalogDay = catalogDay;
            Orders = Array.AsReadOnly(orders.ToArray()); Catalog = Array.AsReadOnly(catalog.ToArray());
        }
        internal bool CanChoose(bool unlocked, bool available, bool hasReplacement) =>
            Ready && Enabled && unlocked && available && (hasReplacement || Orders.Count < Limit);
    }
}
