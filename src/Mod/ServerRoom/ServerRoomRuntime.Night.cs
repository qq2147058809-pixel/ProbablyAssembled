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
    private sealed class SleepRequest
    {
        internal readonly ServerRoomContext Context;
        internal bool ScheduleAttempted, DuringEntered, DuringActive, DuringReturned, AfterEntered, Cancelled;
        internal Action? During, After;
        internal SleepRequest(ServerRoomContext context) { Context = context; }
    }
    private SleepRequest? sleepRequest;
    internal bool HasSleepRequest => sleepRequest != null;
    // Core settlement may finish before the original sleep Action returns.
    // Its remaining postfixes cannot start another EndNight/BeginDay cycle.
    private bool UnfinishedSleepAction => sleepRequest?.DuringActive == true;
    internal (Action During, Action After) CaptureSleepActions(Action during, Action after)
    {
        var request = sleepRequest ?? throw new InvalidOperationException("休息请求已退役。");
        adapter.RequireCurrent(request.Context);
        request.During = during; request.After = after; request.ScheduleAttempted = true;
        return (() =>
        {
            if (!ReferenceEquals(sleepRequest, request) || request.Cancelled || request.DuringEntered ||
                !adapter.IsCurrent(request.Context)) return;
            request.DuringEntered = true; request.DuringActive = true;
            try { request.During(); request.DuringReturned = true; }
            catch (Exception failure) { NativeNightFailed(night, failure); throw; }
            finally { request.DuringActive = false; }
        }, () =>
        {
            if (!ReferenceEquals(sleepRequest, request) || request.Cancelled || request.AfterEntered ||
                !request.DuringReturned || !adapter.IsCurrent(request.Context)) return;
            request.AfterEntered = true;
            try { request.After(); }
            finally { if (ReferenceEquals(sleepRequest, request)) sleepRequest = null; }
        });
    }
    internal void CancelUnstartedSleep()
    {
        var request = sleepRequest;
        if (night != null || request == null || request.ScheduleAttempted || !adapter.IsCurrent(request.Context)) return;
        request.Cancelled = true; sleepRequest = null; sleepRequested = false;
        RefreshDisplay(); Notify();
    }
    private void RetireSleepRequest()
    { if (sleepRequest != null) sleepRequest.Cancelled = true; sleepRequest = null; }

    private NightTicket? night;
    private bool sleepRequested, settlingNight, initializationFailed;
    private string? nightError;
    private void InitializeMarket()
    {
        if (initializationFailed || executing || operation != null || !OwnerCurrent() || error != null ||
            NightPending || document == null || document.Market.Initialized || !adapter.DayAvailable) return;
        var completed = Run(source =>
        {
            var day = adapter.Day; var boom = adapter.MarketEvent();
            var next = ServerRoomState.Advance(source);
            next.Market = ServerRoomMarket.Initialize(source.Market, source.Run, source.Slot, day, boom.Active, boom.Identity);
            next.Network = ServerRoomNetworkModel.Initialize(day, source.Run, source.Slot,
                ServerRoomState.CompletedStages(source) >= 1);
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
        if (sleepRequested || UnfinishedSleepAction || night != null || AssetPending ||
            !OwnerCurrent() || error != null || nightError != null)
        { adapter.SleepRejected("night-pending"); return false; }
        RetireSleepRequest(); sleepRequest = new SleepRequest(bound!); sleepRequested = true;
        try
        {
            if (!ValidateCurrent() || document == null || !document.Market.Initialized || !adapter.DayAvailable ||
                document.Market.QuoteDay != adapter.Day || !adapter.AssetsReadyForSleep())
            {
                CancelUnstartedSleep(); adapter.SleepRejected("assets-or-market-not-ready"); return false;
            }
            adapter.SleepAccepted();
            return true;
        }
        catch (Exception failure)
        { CancelUnstartedSleep(); adapter.Report("sleep-admission", failure); adapter.SleepRejected("admission-failed"); return false; }
    }
    internal NightTicket? BeforeEndNight(PlayerStore owner)
    {
        if (!Owns(owner)) return null;
        if (!sleepRequested && !BeforeSleep()) return null;
        if (night != null || AssetPending || !adapter.AssetsReadyForSleep())
            throw new InvalidOperationException("睡前经营或资产交付尚未就绪。");
        var value = Read(source =>
        {
            if (!source.Market.Initialized || source.Market.QuoteDay != adapter.Day)
                throw new InvalidOperationException("睡前行情日期不一致。");
            var context = bound!; var day = adapter.Day; var benefits = Benefits;
            var revision = adapter.BenefitsRevision; var machines = adapter.Machines(source);
            adapter.RequireCurrent(context);
            if (day != adapter.Day) throw new InvalidOperationException("睡前采样期间日期已变化。");
            return new NightTicket(context, source, day, revision, benefits, machines);
        });
        night = value;
        return value;
    }
    internal NightTicket? BeforeBeginDay(PlayerStore owner)
    {
        var value = night;
        if (value == null)
        {
            if (sleepRequested || UnfinishedSleepAction)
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
    internal void NativeNightFailed(NightTicket? value, Exception failure)
    {
        adapter.Report("native-night", failure);
        if (value == null && night == null && sleepRequest?.ScheduleAttempted != true)
        { CancelUnstartedSleep(); return; }
        if (value == null && sleepRequested && night == null ||
            value != null && ReferenceEquals(night, value) && !(value.BeginDayReturned && value.CoreCommitted))
            nightError = failure.Message;
    }
    private void TrySettleNight()
    {
        var value = night;
        if (value == null || settlingNight || executing || !adapter.IsCurrent(value.Context)) return;
        settlingNight = true;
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
                    Read(source =>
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
                    });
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
            if (!adapter.RecordNight(value.FromDay, value.Plan!, value.Machines)) return;
            night = null; sleepRequested = false; nightError = null;
            RefreshDisplay(); Notify();
            try { adapter.Notice(value.Plan!); }
            catch (Exception failure) { adapter.Report("daily-notice", failure); }
        }
        catch (Exception failure)
        { nightError = failure.Message; adapter.Report("settlement", failure); }
        finally { settlingNight = false; }
    }
}
