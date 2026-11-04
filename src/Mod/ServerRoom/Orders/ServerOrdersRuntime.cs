using System;
using System.Collections.Generic;
using System.Linq;

namespace PCExpansion;

internal sealed partial class ServerOrdersRuntime
{
    internal sealed class Token
    {
        private readonly ServerOrdersRuntime runtime;
        private readonly ServerOrderContext context;
        private readonly ServerOrderRules.Document document;
        private readonly long generation;
        private readonly int day;
        private bool used;
        internal bool Used => used;
        internal Token(ServerOrdersRuntime runtime, ServerOrderContext context, ServerOrderRules.Document document, long generation, int day)
        { this.runtime = runtime; this.context = context; this.document = document; this.generation = generation; this.day = day; }
        internal bool Matches(ServerOrdersRuntime owner, ServerOrderContext? current, ServerOrderRules.Document? value,
            long currentGeneration, int today) => !used && ReferenceEquals(runtime, owner) &&
            ReferenceEquals(context, current) && ReferenceEquals(document, value) && generation == currentGeneration && day == today;
        internal void Consume() { used = true; }
    }
    internal sealed class View
    {
        internal Token? Token { get; }
        internal ServerOrderDisplay.Snapshot Display { get; }
        internal View(Token? token, ServerOrderDisplay.Snapshot display) { Token = token; Display = display; }
    }
    private readonly ServerOrderAdapter adapter;
    private ServerOrderContext? bound;
    private ServerOrderRules.Document? document;
    private string? raw, error;
    private bool present, attached, executing;
    private long generation;
    private int openedDay = -1;
    private ServerOrderContext? openedContext;
    private ServerOrderDisplay.Snapshot projection = Empty();
    internal event Action? Changed;
    private readonly ServerRoomRuntime server;
    internal ServerOrdersRuntime(WorkroomDriver driver)
    { server = driver.ServerRoom; adapter = new ServerOrderAdapter(driver); }
    internal ServerOrderDisplay.Snapshot Current => projection;
    internal bool Ready => document != null && error == null && !executing && OwnerCurrent() && adapter.ServerReady;
    internal long? CurrentRevision => Ready ? document?.Revision : null;
    internal string? Error => error;
    internal bool Pending => executing || purchaseCall != null || queueTicket != null || purchases.Count != 0;
    internal bool Owns(PlayerStore store) => bound != null && ReferenceEquals(bound.Owner, store) && adapter.IsCurrent(bound);
    private bool OwnerCurrent() => bound != null && adapter.IsCurrent(bound);
    private static ServerOrderDisplay.Snapshot Empty(string? failure = null) => new(false, failure, -1, 3, 0,
        false, false, -1, -1, Array.Empty<ServerOrderDisplay.Order>(), Array.Empty<ServerOrderDisplay.Model>());

    internal void Attach()
    {
        if (attached) return;
        attached = true; server.Changed += ServerChanged;
    }
    private void ServerChanged()
    { if (bound != null && OwnerCurrent()) WorldChanged(bound.Owner); }
    internal void SessionReady(PlayerStore store)
    {
        if (bound != null)
        {
            if (!Owns(store)) throw new InvalidOperationException("预订原会话尚未退役。");
            Observe();
            return;
        }
        bound = adapter.Context(store);
        Load();
        Observe();
    }
    private void Load()
    {
        if (!OwnerCurrent() || document != null || error != null || !adapter.ServerReady) return;
        var context = bound!;
        try
        {
            var input = adapter.Read(context); present = input.Present; raw = input.Raw;
            var loaded = ServerOrderCodec.Load(present, raw, context.Run, context.Slot);
            if (loaded != null) document = loaded;
            else
            {
                var next = ServerOrderRules.New(context.Run, context.Slot);
                var encoded = ServerOrderCodec.Serialize(next);
                // All preparation precedes the ordinary synchronous dictionary
                // assignment. No before/after publication state machine exists.
                adapter.RequireCurrent(context);
                adapter.Write(context, encoded);
                raw = encoded; present = true; document = next;
            }
            generation = checked(generation + 1);
        }
        catch (Exception failure)
        {
            error = "data_error"; projection = Empty(error); Notify();
            adapter.Report("load", failure);
        }
    }
    private bool MatchesRaw()
    {
        if (!OwnerCurrent()) return false;
        var current = adapter.Read(bound!);
        return current.Present == present && string.Equals(current.Raw, raw, StringComparison.Ordinal);
    }
    private void RequireDocument()
    {
        if (document == null || error != null || !OwnerCurrent() || !adapter.ServerReady || !adapter.ValidateServer())
            throw new InvalidOperationException("预订会话不可用。");
        if (!MatchesRaw()) throw new InvalidOperationException("预订原文在会话绑定后被外部改变。");
    }
    internal View Open(string selectedOrderId = "")
    {
        if (executing || !OwnerCurrent()) return new View(null, Empty(error));
        Load();
        if (document == null || error != null) return new View(null, projection);
        RequireDocument(); EnsureCatalog();
        generation = checked(generation + 1);
        var display = Display(document, selectedOrderId);
        return new View(new Token(this, bound!, document, generation, display.Today), display);
    }
    private bool Accept(Token? token)
    {
        if (token == null || executing || purchaseCall != null || !OwnerCurrent() || error != null ||
            !token.Matches(this, bound, document, generation, adapter.Day)) return false;
        RequireDocument();
        // This preflight precedes the execution flag; its shared command gate
        // must not mistake this module's own synchronous operation for foreign work.
        return adapter.CommandsAllowed && adapter.ServerEnabled;
    }
    private bool ProductAllowed(string kind, int tier, string replacing)
    {
        _ = ServerOrderCatalog.Identifier(kind, tier);
        adapter.RequireUnlock();
        if (ServerOrderCatalog.IsComponent(kind))
            return adapter.ComponentUnlocked && ServerOrderRules.Available(document!, kind, tier, adapter.Day, replacing);
        return tier <= adapter.HighestTier;
    }
    internal bool Add(Token? token, string kind, int tier)
    {
        if (!Accept(token) || document!.Orders.Count >= (adapter.ComponentUnlocked ? 5 : 3) ||
            !ProductAllowed(kind, tier, "")) return false;
        var change = ServerOrderRules.PrepareAdd(document!, Guid.NewGuid().ToString("N"), kind, tier,
            adapter.Day, adapter.ComponentUnlocked ? 5 : 3);
        return Execute(token!, change);
    }
    internal bool Replace(Token? token, string id, string kind, int tier)
    {
        if (!Accept(token) || !Editable(id) || !ProductAllowed(kind, tier, id)) return false;
        return Execute(token!, ServerOrderRules.PrepareReplace(document!, id, kind, tier, adapter.Day));
    }
    internal bool Cancel(Token? token, string id)
    {
        if (!Accept(token) || !Editable(id)) return false;
        return Execute(token!, ServerOrderRules.PrepareCancel(document!, id));
    }
    private bool Execute(Token token, ServerOrderRules.Change change)
    {
        executing = true;
        try { token.Consume(); Commit(change); return true; }
        finally { executing = false; }
    }
    private void EnsureCatalog()
    {
        if (document == null || !adapter.ComponentUnlocked || document.CatalogDay == adapter.Day) return;
        adapter.RequireUnlock();
        Commit(ServerOrderRules.PrepareRefreshCatalog(document, adapter.Day,
            ServerOrderCatalog.ForDay(document.Run, document.Slot, adapter.Day)));
    }
    private void Commit(ServerOrderRules.Change change)
    {
        RequireDocument();
        if (!change.Changed) return;
        if (change.Next.Revision != checked(document!.Revision + 1))
            throw new InvalidOperationException("预订候选版本无效。");
        adapter.RequireUnlock();
        var encoded = ServerOrderCodec.Serialize(change.Next);
        var display = Display(change.Next, "");
        var nextGeneration = checked(generation + 1);
        adapter.Write(bound!, encoded);
        // These assignments have no callbacks. Notify only after the entire
        // new document, raw stamp and immutable display have become visible.
        raw = encoded; present = true; document = change.Next;
        generation = nextGeneration; projection = display;
        Notify();
        try { adapter.Wake(); } catch (Exception failure) { adapter.Report("notification", failure); }
    }
    private ServerOrderDisplay.Snapshot Display(ServerOrderRules.Document value, string selected)
    {
        var day = adapter.Day; var unlocked = adapter.ComponentUnlocked;
        var enabled = adapter.ServerEnabled; var highest = adapter.HighestTier; var limit = unlocked ? 5 : 3;
        var locked = QueuedRequests();
        var orders = value.Orders.Select(order => new ServerOrderDisplay.Order(order.Id, order.Kind, order.Tier,
            order.VisitId, order.DueDay, order.Placed, order.OrderDay, order.VisitId == "" && !locked.Contains(order.Id))).ToArray();
        var replacing = orders.Any(order => order.Id == selected && order.Editable);
        var ready = error == null && OwnerCurrent() && adapter.ServerReady;
        var models = value.Catalog.Select(model =>
        {
            var available = ServerOrderRules.Available(value, model.Kind, model.Tier, day, replacing ? selected : "");
            return new ServerOrderDisplay.Model(model.Kind, model.Tier, available, unlocked,
                ready && enabled && unlocked && available && (replacing || orders.Length < limit));
        });
        return new ServerOrderDisplay.Snapshot(ready, error, value.Revision, limit, highest,
            enabled, unlocked, day, value.CatalogDay, orders, models);
    }
    private bool Editable(string id) => document!.Orders.Any(order => order.Id == id && order.VisitId == "") &&
        !QueuedRequests().Contains(id);
    private HashSet<string> QueuedRequests()
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        if (bound == null) return result;
        var stack = adapter.Queue(bound.Owner);
        if (stack != null) foreach (var visitor in stack)
            if (IsDelivery(visitor)) foreach (var id in Requests(visitor)) result.Add(id);
        if (queueTicket?.Visitor is { } original)
            foreach (var id in Requests(original)) result.Add(id);
        return result;
    }
    internal void WorldChanged(PlayerStore store)
    {
        if (!Owns(store)) return;
        var context = bound!;
        adapter.Schedule(() =>
        {
            if (!ReferenceEquals(bound, context) || !adapter.IsCurrent(context)) return false;
            try { Observe(); } catch (Exception failure) { adapter.Report("world-event", failure); }
            return false; // Only a real new event requests another step.
        });
    }
    private void Observe()
    {
        if (executing || purchaseCall != null || !OwnerCurrent()) return;
        executing = true;
        try
        {
            Load();
            if (document == null || error != null) return;
            RequireDocument(); EnsureCatalog();
            ResolveQueue(); ReconcileOwned(); ReleaseDeparted();
            if (openedContext != null && ReferenceEquals(openedContext, bound) && openedDay == adapter.Day) Arrange();
            var client = adapter.Visitor(bound!.Owner);
            if (adapter.Arrived(bound.Owner) && IsDelivery(client))
            {
                StockCore(client!);
            }
            projection = Display(document, ""); Notify();
        }
        finally { executing = false; }
    }
    internal bool BeforeSave()
    {
        if (bound == null) return true;
        if (executing || purchaseCall != null || !OwnerCurrent()) return false;
        executing = true;
        try
        {
            if (error != null || document == null || !MatchesRaw()) return false;
            ResolveQueue(); ReconcileOwned(); ReleaseDeparted();
            return queueTicket == null && purchases.Count == 0 && MatchesRaw();
        }
        catch (Exception failure) { adapter.Report("save", failure); return false; }
        finally { executing = false; }
    }
    internal bool BeforeSessionChange()
    {
        if (executing || purchaseCall != null) return false;
        // Unfulfilled order intentions and corrupt external text own no asset.
        // Only a live queue/purchase observation requires settlement.
        return queueTicket == null && purchases.Count == 0 || BeforeSave() && !Pending;
    }
    internal void PrepareRelease()
    {
        if (!BeforeSessionChange()) throw new InvalidOperationException("送货原凭据未确认，不能退役预订所有者。");
        adapter.CancelScheduled();
        bound = null; document = null; raw = error = null; present = false;
        openedContext = null; openedDay = -1; generation = checked(generation + 1);
        projection = Empty(); Notify();
    }
    internal void SessionLeaving() => PrepareRelease();
    internal void Release()
    {
        PrepareRelease();
        if (!attached) return;
        server.Changed -= ServerChanged; attached = false;
    }
    private void Notify()
    {
        var listeners = Changed;
        if (listeners == null) return;
        foreach (Action listener in listeners.GetInvocationList())
            try { listener(); } catch (Exception failure) { adapter.Report("view-notification", failure); }
    }
    internal void Report(string stage, Exception failure) => adapter.Report(stage, failure);
}
