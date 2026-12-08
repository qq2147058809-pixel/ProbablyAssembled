using System;
using System.Collections.Generic;

namespace PCExpansion;

internal sealed partial class ServerRoomRuntime
{
    internal sealed class NightTicket
    {
        internal readonly ServerRoomContext Context;
        internal readonly ServerRoomState.Document Source;
        internal readonly int FromDay;
        internal readonly long BenefitsRevision;
        internal readonly CollectionBenefits.Snapshot Benefits;
        internal readonly IReadOnlyList<ServerRoomEconomy.MachineFact> Machines;
        internal bool EndNightReturned, BeginDayEntered, BeginDayReturned, CoreCommitted;
        internal ServerRoomEconomy.DayResult? Plan;
        internal int CashBeforeCommit;
        internal NightTicket(ServerRoomContext context, ServerRoomState.Document source, int day, long benefitsRevision,
            CollectionBenefits.Snapshot benefits, IReadOnlyList<ServerRoomEconomy.MachineFact> machines)
        { Context = context; Source = source; FromDay = day; BenefitsRevision = benefitsRevision; Benefits = benefits; Machines = machines; }
    }
    private NightTicket? night;
    private bool sleepRequested, settlingNight, initializationFailed;
    private string? nightError;
    private void InitializeMarket()
    {
        if (!adapter.Enabled || initializationFailed || executing || operation != null || !OwnerCurrent() || error != null ||
            NightPending || document == null) return;
        int today;
        try { if (!adapter.DayAvailable) return; today = adapter.Day; }
        catch (Exception failure)
        {
            LastFailure = failure; nightError = failure.Message;
            adapter.Report("market-day", failure);
            return;
        }
        if (document.Market.Initialized)
        {
            if (document.Market.QuoteDay == today) { nightError = null; return; }
            if (document.Market.QuoteDay > today) return;
        }
        var completed = Run(source =>
        {
            var boom = adapter.MarketEvent();
            var market = ServerRoomMarket.Advance(source.Market, source.Run, source.Slot, today, boom.Active, boom.Identity);
            ServerRoomState.Document next;
            if (source.Market.Initialized)
                next = ServerRoomEconomy.AdvanceCalendar(source, market, out _);
            else
            {
                next = ServerRoomState.Advance(source);
                next.Market = market;
                next.Network = ServerRoomNetworkModel.Initialize(today, source.Run, source.Slot, ServerRoomState.CompletedStages(source) >= 1);
            }
            ServerRoomState.Validate(next);
            return new PreparedChange(new ServerRoomState.Change(next, 0));
        }, false);
        if (completed) nightError = null;
        else if (LastFailure is TypeInitializationException)
        { initializationFailed = true; nightError = "首次币市报价初始化失败，需要修复并重启游戏。"; }
        // Only a real SessionReady/world event or explicit operation can try
        // again. Neither a fault nor Pending creates a timed resurrection.
    }
    internal bool BeforeSleep()
    {
        if (!adapter.Enabled || sleepRequested || night != null || AssetPending ||
            !OwnerCurrent() || error != null)
        { adapter.SleepRejected("night-pending"); return false; }
        try
        {
            InitializeMarket();
            sleepRequested = true;
            if (nightError != null || !ValidateCurrent() || document == null || !document.Market.Initialized || !adapter.DayAvailable ||
                document.Market.QuoteDay != adapter.Day || !adapter.AssetsReadyForSleep())
            {
                sleepRequested = false; adapter.SleepRejected("assets-or-market-not-ready"); return false;
            }
            return true;
        }
        catch (Exception failure)
        { sleepRequested = false; adapter.Report("sleep-admission", failure); adapter.SleepRejected("admission-failed"); return false; }
    }
    internal NightTicket? BeforeEndNight(PlayerStore owner)
    {
        if (!Owns(owner)) return null;
        if (!sleepRequested && !BeforeSleep()) return null;
        if (night != null || AssetPending || !adapter.AssetsReadyForSleep())
            throw new InvalidOperationException("睡前经营或资产交付尚未就绪。");
        if (!TryRead(source =>
        {
            if (!source.Market.Initialized || source.Market.QuoteDay != adapter.Day)
                throw new InvalidOperationException("睡前行情日期不一致。");
            var context = bound!; var day = adapter.Day; var benefits = Benefits;
            var revision = adapter.BenefitsRevision; var machines = adapter.Machines(source);
            adapter.RequireCurrent(context);
            if (day != adapter.Day) throw new InvalidOperationException("睡前采样期间日期已变化。");
            return new NightTicket(context, source, day, revision, benefits, machines);
        }, out var value)) return null;
        night = value;
        return value;
    }
    internal NightTicket? BeforeBeginDay(PlayerStore owner)
    {
        var value = night;
        if (value == null)
        {
            if (!adapter.Enabled || sleepRequested)
                throw new InvalidOperationException("休息已开始，但缺少完成的夜晚凭据。");
            return null; // Initial/native non-night BeginDay.
        }
        if (!Owns(owner) || !ReferenceEquals(value.Context, bound) || !value.EndNightReturned ||
            value.BeginDayEntered || adapter.Day != value.FromDay)
            throw new InvalidOperationException("原版跨日顺序或会话与睡前凭据不一致。");
        value.BeginDayEntered = true;
        return value;
    }
    // Called only by a marker at the actual original method's normal ret.
    internal void OriginalNightReturned(PlayerStore owner, bool beginDay)
    {
        var value = night;
        if (value == null || !Owns(owner) || !ReferenceEquals(value.Context, bound)) return;
        if (beginDay)
        {
            if (value.BeginDayEntered) value.BeginDayReturned = true;
        }
        else value.EndNightReturned = true;
    }
    internal void AfterBeginDay(NightTicket value)
    {
        if (!ReferenceEquals(night, value) || !value.BeginDayReturned || !adapter.IsCurrent(value.Context)) return;
        TrySettleNight();
    }
    // The collection owner may finish only this exact already committed
    // night while explicit retirement has stopped new work.
    internal bool OwnsNightCompletion(NightTicket ticket) => RecoveringOriginal && settlingNight &&
        ReferenceEquals(night, ticket) && ticket.CoreCommitted && ticket.Plan != null &&
        ReferenceEquals(document, ticket.Plan.Change.Next) && adapter.IsCurrent(ticket.Context) && MatchesRaw();

    internal void NativeNightFailed(NightTicket? value, Exception failure)
    {
        LastFailure = failure; nightError = failure.Message;
        night = null; sleepRequested = false;
        adapter.Report("native-night", failure);
    }
    private void TrySettleNight()
    {
        var value = night;
        if (value == null || settlingNight || executing || !adapter.IsCurrent(value.Context)) return;
        settlingNight = true;
        var recovering = RecoveringOriginal; RecoveringOriginal = true;
        var completed = false;
        try
        {
            if (value.Plan != null && ReferenceEquals(document, value.Plan.Change.Next)) value.CoreCommitted = true;
            if (!value.CoreCommitted)
            {
                if (!value.EndNightReturned || !value.BeginDayReturned) return;
                if (adapter.Day != checked(value.FromDay + 1) || !ReferenceEquals(document, value.Source))
                    throw new InvalidOperationException("新日、原机房版本或睡前配置发生变化。");
                if (value.Plan == null)
                {
                    if (!TryRead(source =>
                    {
                        if (!ReferenceEquals(source, value.Source))
                            throw new InvalidOperationException("睡前冻结状态已被改变。");
                        ServerRoomEconomy.RequireSameMachines(value.Machines, adapter.Machines(source));
                        if (value.BenefitsRevision != adapter.BenefitsRevision || !value.Benefits.Equals(Benefits))
                            throw new InvalidOperationException("睡前展示效果发生变化，停止该次结算。");
                        // Native BeginDay has now advanced its date/events. Freeze
                        // its actual new cash and market once, never before EndNight.
                        var cash = adapter.Cash(value.Context);
                        adapter.RequireCurrent(value.Context);
                        var boom = adapter.MarketEvent();
                        var market = ServerRoomMarket.Advance(source.Market, source.Run, source.Slot,
                            adapter.Day, boom.Active, boom.Identity);
                        value.Plan = ServerRoomEconomy.PrepareDay(source, value.Machines, value.FromDay,
                            adapter.Day, cash, market, value.Benefits);
                        value.CashBeforeCommit = cash;
                        return true;
                    }, out _)) return;
                }
                if (operation != null && !RecoverOperation()) return;
                var plan = value.Plan!;
                if (!ReferenceEquals(document, plan.Change.Next))
                {
                    if (!Run(source =>
                    {
                        if (!ReferenceEquals(source, value.Source))
                            throw new InvalidOperationException("延后日结来源已变化。");
                        ServerRoomEconomy.RequireSameMachines(value.Machines, adapter.Machines(source));
                        if (value.BenefitsRevision != adapter.BenefitsRevision || !value.Benefits.Equals(Benefits))
                            throw new InvalidOperationException("延后日结的展示效果发生变化。");
                        return new PreparedChange(plan.Change, expectedCashBefore: value.CashBeforeCommit);
                    }, false)) return;
                }
                value.CoreCommitted = ReferenceEquals(document, plan.Change.Next);
                if (!value.CoreCommitted) return;
            }
            // CoreAfter owns no cash/storage lease. Keep the ORIGINAL production
            // result while the existing collection owner publishes its progress.
            // Do not recalculate an empty already-settled plan, or recheck old
            // benefits after RecordNight itself unlocks a display entitlement.
            if (!adapter.RecordNight(value.FromDay, value.Plan!, value.Machines, value)) return;
            night = null; sleepRequested = false; nightError = null;
            completed = true;
        }
        catch (Exception failure)
        { nightError = failure.Message; adapter.Report("settlement", failure); }
        finally { night = null; sleepRequested = false; RecoveringOriginal = recovering; settlingNight = false; }
        if (completed)
        {
            // Settlement is already complete. Display/audio failure cannot
            // become a failed day or replay the original money operation.
            RefreshDisplay(); Notify();
            adapter.Present(() => adapter.Notice(value.Plan!), "daily-notice");
        }
    }
}
