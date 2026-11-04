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
    private string? progressRaw, raw, progressError, error;
    private bool progressPresent, present, publishing;
    private NpcStoryProgressRules.Document? progress;
    private NpcSmallStoryV1Codec.Document? document;
    private long warningAt;
    private readonly Queue<(double Amount, string? Receipt)> payments = new();
    internal NpcStoriesRuntime(WorkroomDriver driver) { this.driver = driver; }
    private bool SameOwner() => ReferenceEquals(WorkroomDriver.Current, driver) && owner != null &&
        ReferenceEquals(NativeGameAccess.ExistingStore, owner) && owner.runID == run && owner.saveSlotId == slot &&
        driver.SaveSession.Current(owner) && driver.Storage.SessionMatches(owner);
    internal bool Ready => SameOwner() && document != null && progress != null && error == null && progressError == null && !publishing;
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
        progressPresent=hasProgress; present=hasSmall; progressRaw=nextProgressRaw; raw=nextRaw;
        progress=nextProgress; document=nextSmall;
        if (!progressPresent) PublishProgress(progress);
        if (!present) Publish(document);
        try { ObserveSecurity(); ObserveVisits(store); }
        catch(Exception ex) { Warn(ex); }
    }
    internal void WorldChanged(PlayerStore store)
    {
        if (!Bind(store)) return;
        try {
            driver.StoryTransfers.RetryRecovery();
            DrainPayments(); ObserveSecurity(); RetryRecovery(); ObserveVisits(store);
        } catch (Exception ex) { Warn(ex); }
    }
    internal bool LuoxiEligible(PlayerStore store) => Bind(store) && ValidateRaw() && LuoxiTurnover >= StoryContent.Number("luoxi.core.turnover",5000);
    internal bool JiangbaiEligible(PlayerStore store) => Bind(store) && ValidateRaw() && SecurityReached50;
    internal bool RecordLuoxiPayment(PlayerStore store, double amount, string receipt)
    {
        try {
            if (!Bind(store) || !ValidateRaw()) return false;
            if (progress!.PaymentReceipts.Contains(receipt)) return true;
            var candidate=NpcStoryProgressRules.Copy(progress);
            NpcStoryProgressRules.AddPayment(candidate,amount,receipt);
            if (!payments.Any(p => p.Receipt == receipt)) payments.Enqueue((amount,receipt));
            DrainPayments();
            return progress.PaymentReceipts.Contains(receipt);
        } catch (Exception ex) { Warn(ex); return false; }
    }
    private void DrainPayments()
    {
        while (payments.Count != 0) {
            RequireRaw();
            var payment=payments.Peek(); var next=NpcStoryProgressRules.Copy(progress!);
            if (NpcStoryProgressRules.AddPayment(next,payment.Amount,payment.Receipt)) {
                next.Revision=checked(next.Revision+1); PublishProgress(next);
            }
            payments.Dequeue();
        }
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
        try {
            if (!Bind(store) || !ValidateRaw()) return;
            ObserveSecurity();
        } catch(Exception ex) { Warn(ex); }
    }
    internal bool BeforeTrade(PlayerStore store, StoreClient? client)
    {
        if (!AssemblerClients.IsPhoneAssembler(client) || LuoxiStoryRuntime.IsStory(client)) return true;
        try {
            if (!Bind(store)) return false;
            driver.LuoxiStory.Update(store);
            DrainPayments();
            return ValidateRaw() && driver.LuoxiStory.ValidateRaw() && !ExchangePending;
        } catch(Exception ex) { Warn(ex); return false; }
    }
    internal void ObserveTrade(PlayerStore store, StoreClient? client, bool buy, int amount, bool callback, bool conflict, long ownDelta)
    {
        if (!AssemblerClients.IsPhoneAssembler(client) || LuoxiStoryRuntime.IsStory(client)) return;
        try {
            if (!Bind(store) || !ValidateRaw()) throw new InvalidOperationException("洛夕成交回读时原Driver或会话变化。");
            var paid=buy ? -ownDelta : ownDelta;
            if (callback && !conflict && amount > 0 && paid == amount) {
                payments.Enqueue((amount,null)); DrainPayments();
            } else if (ownDelta != 0) throw new InvalidOperationException("洛夕资金变动与原生成交凭据不一致，未推测成交额。");
        } catch (Exception ex) { progressError ??= "unconfirmed_trade"; Warn(ex); }
    }
    internal bool BeforeSave()
    {
        if (owner == null) return true;
        if (!SameOwner() || publishing || exchangeExecuting) return false;
        try {
            driver.StoryTransfers.BeforeSave();
            if (!Ready) return false;
            DrainPayments(); ObserveSecurity(); RetryRecovery(); ResolveBinding();
            return ValidateRaw() && payments.Count == 0 && binding == null && !ExchangePending && !driver.StoryTransfers.Pending;
        } catch(Exception ex) { Warn(ex); return false; }
    }
    internal void PrepareRelease()
    {
        if (!BeforeSave()) throw new InvalidOperationException("剧情原成交或原物交接尚未确认，不能退役。");
    }
    internal void SessionLeaving()
    {
        if (publishing || exchangeExecuting || payments.Count != 0 || ExchangePending || binding != null)
            throw new InvalidOperationException("剧情原凭据尚未清理。");
        owner=null; progress=null; document=null; playback=null; binding=null;
        progressRaw=raw=progressError=error=null; run=""; slot=0; present=progressPresent=false;
        paymentAttempts.Clear();
    }
    internal void Release() => SessionLeaving();
    internal bool ValidateRaw() => Ready && MatchesRaw();
    private void RequireRaw() { if (!ValidateRaw()) throw new InvalidOperationException("剧情原会话或存档原文变化。"); }
    private bool HasKey(string key) => owner?.modData != null && owner.modData.ContainsKey(key);
    private string? Read(string key) => HasKey(key) ? owner!.modData![key] : null;
    private bool MatchesRaw() => HasKey(NpcStoryProgressV1Codec.SaveKey) == progressPresent &&
        Read(NpcStoryProgressV1Codec.SaveKey) == progressRaw && HasKey(NpcSmallStoryV1Codec.SaveKey) == present &&
        Read(NpcSmallStoryV1Codec.SaveKey) == raw;
    internal void Change(Action<NpcSmallStoryV1Codec.Document> action)
    {
        RequireRaw();
        var next=NpcSmallStoryV1Codec.Copy(Data); action(next); next.Revision=checked(next.Revision+1); Publish(next);
    }
    private void PublishProgress(NpcStoryProgressRules.Document next)
    {
        if (!SameOwner() || publishing || !MatchesRaw()) throw new InvalidOperationException("NPC进度发布前会话或原文变化。");
        var encoded=NpcStoryProgressV1Codec.Serialize(next);
        NpcStoryProgressV1Codec.Parse(encoded,run,slot);
        publishing=true;
        try { owner!.modData ??= new Dictionary<string,string>(); owner.modData[NpcStoryProgressV1Codec.SaveKey]=encoded;
            progressRaw=encoded; progressPresent=true; progress=next; }
        finally { publishing=false; }
        BusinessRuntime.Wake();
    }
    private void Publish(NpcSmallStoryV1Codec.Document next)
    {
        if (!SameOwner() || publishing || !MatchesRaw()) throw new InvalidOperationException("小剧情发布前会话或原文变化。");
        var encoded=NpcSmallStoryV1Codec.Serialize(next);
        NpcSmallStoryV1Codec.Parse(encoded,run,slot);
        publishing=true;
        try { owner!.modData ??= new Dictionary<string,string>(); owner.modData[NpcSmallStoryV1Codec.SaveKey]=encoded;
            raw=encoded; present=true; document=next; }
        finally { publishing=false; }
        BusinessRuntime.Wake();
    }
    private void Warn(Exception ex) {
        if (NativeGameAccess.Clock < warningAt) return;
        warningAt=NativeGameAccess.Clock+5000; Core.Log?.Warning("NPC剧情保留原凭据："+ex);
    }
}
