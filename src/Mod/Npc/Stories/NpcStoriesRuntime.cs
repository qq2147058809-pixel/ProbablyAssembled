using System;
using System.Collections.Generic;
using System.Linq;
using PCExpansion.Logic.Npc;
namespace PCExpansion;

/// <summary>The original Driver owns both documents and all visit, dialogue and payment observations.</summary>
internal sealed partial class NpcStoriesRuntime
{
    private readonly WorkroomDriver driver;
    private PlayerStore? owner;
    private string run = "";
    private int slot;
    private NpcStoryProgressRules.Document? progress;
    private NpcSmallStoryV1Codec.Document? document;
    private long warningAt, observationWarningAt;
    private bool drainingPayments;
    private sealed record PaymentReceipt(double Amount, string Receipt);
    private readonly Queue<PaymentReceipt> payments = new();
    internal NpcStoriesRuntime(WorkroomDriver driver) { this.driver = driver; }
    private bool SameOwner() => ReferenceEquals(WorkroomDriver.Current, driver) && owner != null &&
        ReferenceEquals(NativeGameAccess.ExistingStore, owner) && owner.runID == run && owner.saveSlotId == slot &&
        driver.SaveSession.Current(owner) && driver.Storage.SessionMatches(owner);
    internal bool Ready => SameOwner() && document != null && progress != null;
    internal PlayerStore? Store => Ready ? owner : null;
    internal NpcSmallStoryV1Codec.Document Data => document ?? throw new InvalidOperationException("小剧情尚未绑定。");
    internal double LuoxiTurnover => Ready ? progress!.LuoxiTurnover : 0;
    internal bool SecurityReached25 => Ready && progress!.SecurityReached25;
    internal bool SecurityReached50 => Ready && progress!.SecurityReached50;
    private bool Bind(PlayerStore store) => Ready && ReferenceEquals(owner, store);
    internal void SessionReady(PlayerStore store)
    {
        if (!ReferenceEquals(WorkroomDriver.Current, driver) || !driver.Storage.SessionMatches(store))
            throw new InvalidOperationException("剧情须绑定原Driver的库存会话。");
        if (owner != null) {
            if (!ReferenceEquals(owner, store) || run != store.runID || slot != store.saveSlotId)
                throw new InvalidOperationException("原剧情会话尚未退役。");
            return;
        }
        // Strict parsing and the paying admission check precede active ownership.
        // Rejected input stays untouched; no live payment or release barrier is fabricated.
        var nextRun=store.runID; var nextSlot=store.saveSlotId;
        var hasProgress=store.modData != null && store.modData.ContainsKey(NpcStoryProgressV1Codec.SaveKey);
        var hasSmall=store.modData != null && store.modData.ContainsKey(NpcSmallStoryV1Codec.SaveKey);
        var nextProgressRaw=hasProgress ? store.modData![NpcStoryProgressV1Codec.SaveKey] : null;
        var nextRaw=hasSmall ? store.modData![NpcSmallStoryV1Codec.SaveKey] : null;
        var nextProgress=hasProgress ? NpcStoryProgressV1Codec.Parse(nextProgressRaw!,nextRun,nextSlot) : NpcStoryProgressV1Codec.New(nextRun,nextSlot);
        var nextSmall=hasSmall ? NpcSmallStoryV1Codec.Parse(nextRaw!,nextRun,nextSlot) : NpcSmallStoryV1Codec.New(nextRun,nextSlot);
        if (nextSmall.Nodes.Values.Any(n => n.Status == "paying"))
            throw new InvalidOperationException("加载的小剧情付款没有本会话原付款凭据，保留原文并拒收。");
        owner=store; run=nextRun; slot=nextSlot;
        progress=nextProgress; document=nextSmall;
        if (!hasProgress) PublishProgress(progress);
        if (!hasSmall) Publish(document);
        ObserveSecurity(); ObserveVisits(store);
    }
    internal void WorldChanged(PlayerStore store)
    {
        if (!driver.Enabled || !Bind(store)) return;
        // World observations never replay a failed physical exchange or payment.
        DrainPayments(); ObserveSecurity(); ObserveVisits(store);
    }
    internal bool LuoxiEligible(PlayerStore store) => driver.Enabled && Bind(store) && progress!.LuoxiTurnover >= StoryContent.Number("luoxi.core.turnover",5000);
    internal bool JiangbaiEligible(PlayerStore store) => driver.Enabled && Bind(store) &&
        StoreStation.GetDayCounter() >= 20 && Data.Jiangbai.FinishedOnce && progress!.SecurityReached50;
    internal bool RecordLuoxiPayment(PlayerStore store, double amount, string receipt)
    {
        try {
            if (!Bind(store)) return false;
            if (progress!.PaymentReceipts.Contains(receipt)) return true;
            if (!double.IsFinite(amount) || amount <= 0 || string.IsNullOrWhiteSpace(receipt) || receipt.Length > 160)
                throw new InvalidOperationException("剧情成交金额或凭据无效。");
            if (!payments.Any(p => p.Receipt == receipt)) payments.Enqueue(new PaymentReceipt(amount, receipt));
            DrainPayments();
            return Bind(store) && progress!.PaymentReceipts.Contains(receipt);
        } catch (Exception ex) {
            Warn(ex);
            return Bind(store) && progress!.PaymentReceipts.Contains(receipt);
        }
    }
    private void DrainPayments()
    {
        // Publication notifications can reenter the world observer. Retain the
        // original queue head until its receipt and effect are published together.
        if (drainingPayments) return;
        drainingPayments = true;
        try {
            while (payments.Count != 0) {
                RequireRaw();
                var payment=payments.Peek(); var next=NpcStoryProgressRules.Copy(progress!);
                if (NpcStoryProgressRules.AddPayment(next,payment.Amount,payment.Receipt)) {
                    next.Revision=checked(next.Revision+1);
                    var paymentOwner = owner;
                    var acknowledged = false;
                    try { PublishProgress(next); }
                    finally
                    {
                        // Wake can retire this session and replace the queue head synchronously.
                        if (ReferenceEquals(owner, paymentOwner) &&
                            payments.TryPeek(out var head) && ReferenceEquals(head, payment) &&
                            progress?.PaymentReceipts.Contains(payment.Receipt) == true)
                        {
                            payments.Dequeue();
                            acknowledged = true;
                        }
                    }
                    if (!acknowledged) return;
                }
                else payments.Dequeue();
            }
        } finally { drainingPayments = false; }
    }
    private void ObserveSecurity()
    {
        RequireRaw();
        var faction=StoreReputation.GetSecFaction(); if (faction == null) return;
        var next=NpcStoryProgressRules.Copy(progress!);
        NpcStoryProgressRules.ObserveSecurity(next,faction.GetReputationExact());
        if (next.SecurityReached25 == progress!.SecurityReached25 && next.SecurityReached50 == progress.SecurityReached50) return;
        next.Revision=checked(next.Revision+1); PublishProgress(next);
    }
    internal void SecurityChanged(PlayerStore store)
    {
        if (!driver.Enabled || !Bind(store)) return;
        ObserveSecurity();
    }
    internal bool BeforeTrade(PlayerStore store, StoreClient? client)
    {
        if (!AssemblerClients.IsPhoneAssembler(client) || LuoxiStoryRuntime.IsStory(client)) return true;
        try {
            if (!driver.Enabled || !Bind(store)) return false;
            driver.LuoxiStory.Update(store);
            DrainPayments();
            return ValidateRaw() && driver.LuoxiStory.ValidateRaw() && !ExchangePending && !drainingPayments && payments.Count == 0;
        } catch(Exception ex) { Warn(ex); return false; }
    }
    internal void ObserveTrade(PlayerStore store, StoreClient? client, bool buy, int amount, bool callback, bool conflict, long ownDelta,
        string? receipt = null)
    {
        if (!AssemblerClients.IsPhoneAssembler(client) || LuoxiStoryRuntime.IsStory(client)) return;
        // Evidence failure precedes publication admission. It owns no asset or
        // confirmed progress receipt, so it cannot poison the story/save state.
        var paid=buy ? -ownDelta : ownDelta;
        if (!Bind(store) || !callback || conflict || amount <= 0 || paid != amount) {
            if (ownDelta != 0 || callback) WarnObservation(amount, callback, conflict, ownDelta);
            return;
        }
        // The production native scope supplies one stable token. Keep the
        // optional fallback for direct callers, but never queue an unkeyed effect.
        receipt ??= "native-trade:" + Guid.NewGuid().ToString("N");
        // Once admitted, failures retain the original receipt/queue and normal
        // save barrier. They must never enter the dropped-observation branch.
        RecordLuoxiPayment(store, amount, receipt);
    }
    private void WarnObservation(int amount, bool callback, bool conflict, long ownDelta)
    {
        if (NativeGameAccess.Clock < observationWarningAt) return;
        observationWarningAt=NativeGameAccess.Clock+5000;
        Core.Log?.Warning("NPC剧情观察已跳过 [0504/trade-readback] callbackAmount=" + amount +
            " callback=" + callback + " conflict=" + conflict + " ownCashDelta=" + ownDelta +
            " session=" + SameOwner() + "; 原资产及已确认发布凭据保持不变。");
    }
    internal bool BeforeSave()
    {
        if (owner == null) return true;
        if (!Ready || exchangeExecuting) return false;
        try {
            return ValidateRaw() && payments.Count == 0 && !ExchangePending && !driver.StoryTransfers.Pending;
        } catch(Exception ex) { Warn(ex); return false; }
    }
    internal void PrepareRelease()
    {
        if (!BeforeSave()) throw new InvalidOperationException("剧情原成交或原物交接尚未确认，不能退役。");
    }
    internal void SessionLeaving()
    {
        payments.Clear();
        owner=null; progress=null; document=null; playback=null;
        run=""; slot=0; observationWarningAt=0;
        paymentAttempts.Clear();
    }
    internal void Release() => SessionLeaving();
    internal bool ValidateRaw() => Ready;
    private void RequireRaw() { if (!Ready) throw new InvalidOperationException("剧情原会话不可用。"); }
    internal void Change(Action<NpcSmallStoryV1Codec.Document> action)
    {
        RequireRaw();
        var next=NpcSmallStoryV1Codec.Copy(Data); action(next); next.Revision=checked(next.Revision+1); Publish(next);
    }
    private void PublishProgress(NpcStoryProgressRules.Document next)
    {
        if (!SameOwner()) throw new InvalidOperationException("NPC进度发布前会话变化。");
        NpcStoryProgressV1Codec.Validate(next,run,slot);
        var encoded=NpcStoryProgressV1Codec.Serialize(next);
        owner!.modData ??= new Dictionary<string,string>();
        owner.modData[NpcStoryProgressV1Codec.SaveKey]=encoded;
        progress=next;
        BusinessRuntime.Wake();
    }
    private void Publish(NpcSmallStoryV1Codec.Document next)
    {
        if (!SameOwner()) throw new InvalidOperationException("小剧情发布前会话变化。");
        NpcSmallStoryV1Codec.Validate(next,run,slot);
        var encoded=NpcSmallStoryV1Codec.Serialize(next);
        owner!.modData ??= new Dictionary<string,string>();
        owner.modData[NpcSmallStoryV1Codec.SaveKey]=encoded;
        document=next;
        BusinessRuntime.Wake();
    }
    private void Warn(Exception ex) {
        if (NativeGameAccess.Clock < warningAt) return;
        warningAt=NativeGameAccess.Clock+5000; Core.Log?.Warning("NPC剧情保留原凭据："+ex);
    }
}
