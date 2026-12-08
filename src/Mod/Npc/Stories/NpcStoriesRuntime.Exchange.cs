using System;
using System.Collections.Generic;
using System.Linq;
namespace PCExpansion;

/// <summary>One-item purchases and one-time gifts. Native custody is verified; executed native balance changes retain their receipt.</summary>
internal sealed partial class NpcStoriesRuntime
{
    private bool exchangeExecuting;
    private long exchangeWarningAt;
    private sealed class PaymentAttempt {
        internal int Before, Target;
        internal bool Confirmed;
    }
    private readonly Dictionary<string, PaymentAttempt> paymentAttempts = new();

    private bool ExchangePending
    {
        get
        {
            if (exchangeExecuting) return true;
            return Ready && Data.Nodes.Values.Any(n => n.Status == "paying");
        }
    }

    // A selected original can still be absent before any removal happened. Keep
    // its old save semantics, while ensuring consuming also receives recovery.
    private bool RecoveryPending
    {
        get
        {
            if (exchangeExecuting) return true;
            return Ready && Data.Nodes.Values.Any(n => n.Status is "consuming" or "paying");
        }
    }

    private sealed class Session
    {
        internal readonly PlayerStore Store;
        private readonly UiReference pointer;
        private readonly string run;
        private readonly int slot;
        private readonly NpcStoriesRuntime runtime;
        internal Session(NpcStoriesRuntime runtime)
        {
            this.runtime=runtime;
            Store = runtime.Store ?? throw new InvalidOperationException("小剧情店铺不可用。");
            pointer = Store.ReferenceKey(); run = Store.runID; slot = Store.saveSlotId;
            Require();
        }
        internal void Require()
        {
            var current = runtime.Store;
            if (current == null || current.ReferenceKey() != pointer ||
                current.runID != run || current.saveSlotId != slot || !PlayerStore.IsInstanceExist() ||
                PlayerStore.Instance == null || PlayerStore.Instance.ReferenceKey() != pointer ||
                !runtime.driver.Storage.State.Ready || !runtime.driver.Storage.State.SameOwner())
                throw new InvalidOperationException("小剧情交易会话变化，保留原凭据。");
        }
    }

    internal string HandIn(string node)
    {
        if (node is not ("L2" or "J2")) throw new ArgumentException("Unknown small-story purchase.", nameof(node));
        if (!driver.Enabled || exchangeExecuting || !Ready || driver.StoryTransfers.Pending) return node + "-321";
        exchangeExecuting = true;
        try
        {
            var session = new Session(this);
            var state = Data.Nodes[node];
            if (state.CompletedDay >= 0) return Repeat(node);
            if (state.Status == "accepted")
            {
                var item = state.Item ?? Select(session, node);
                if (item == null) return node + "-320";
                Change(d => { d.Nodes[node].Item = item; d.Nodes[node].Status = "consuming"; });
                session.Require();
            }
            if (Data.Nodes[node].Status == "consuming") Consume(session, node);
            if (!driver.StoryTransfers.Pending && Data.Nodes[node].Status == "paying") Pay(session, node);
            state = Data.Nodes[node];
            if (node == "L2" && state.Status is "paid" or "gift_pending") Grant(session, node);
            session.Require();
            state = Data.Nodes[node];
            if (state.Status == "done" || node == "J2" && state.Status == "paid") return node + "-310";
            return node + "-321";
        }
        catch (Exception ex)
        {
            WarnExchange(ex);
            return node + "-321";
        }
        finally { exchangeExecuting = false; BusinessRuntime.Wake(); }
    }

    internal string AcceptGift()
    {
        if (!driver.Enabled || exchangeExecuting || !Ready || driver.StoryTransfers.Pending) return "";
        exchangeExecuting = true;
        try
        {
            var session = new Session(this);
            var state = Data.Nodes["L4"];
            if (state.CompletedDay >= 0) return Repeat("L4");
            if (state.Status == "new") Grant(session, "L4");
            session.Require();
            return Data.Nodes["L4"].Status switch
            {
                "done" => "L4-102",
                "new" when Data.Nodes["L4"].Gifts.Count == 2 => "L4-003",
                _ => ""
            };
        }
        catch (Exception ex) { WarnExchange(ex); return ""; }
        finally { exchangeExecuting = false; BusinessRuntime.Wake(); }
    }

    private string Repeat(string node) => Data.Nodes[node].Status == "refused" ? node + "-202" :
        node == "J2" ? "J2-903" : node + "-901";
    private static string Identifier(string node) => node == "L2" ? "pcrepair.component_psu_t1" : "pcrepair.component_fan_t1";
    private static int Price(string node) => node == "L2" ? 75 : 30;

    private static bool Eligible(WorkroomItemCodec.Snapshot item, string node) =>
        item.Identifier == Identifier(node) && item.Count == 1 && WorkroomComponentAssembly.Intact(item) && item.Nodes.Count != 0 &&
        item.Nodes.All(n => n.Machine == null) && item.Footprint.Cells.All(cell => cell != 0);

    private WorkroomItemCodec.Snapshot? Select(Session session, string node)
    {
        session.Require();
        driver.StoryTransfers.TrySelectDeskItem(item => Eligible(item, node), out var selected);
        session.Require();
        return selected;
    }

    private void Consume(Session session, string node)
    {
        session.Require();
        var state = Data.Nodes[node];
        var item = state.Item ?? throw new InvalidOperationException("已锁定的委托货物凭据缺失。");
        if (!Eligible(item, node)) throw new InvalidOperationException("委托货物合同不符。");
        var consumed = driver.StoryTransfers.TryConsumeStoryBatch(new[] { item }, () =>
        {
            session.Require();
            var current = Data.Nodes[node];
            if (current.Item == null ||
                current.Item.Nodes[0].UniqueId != item.Nodes[0].UniqueId)
                throw new InvalidOperationException("委托扣物回调与锁定货物不一致。");
            if (current.Status == "paying") {
                if (!paymentAttempts.ContainsKey(node)) throw new InvalidOperationException("缺少原付款尝试。");
                return;
            }
            if (current.Status != "consuming") throw new InvalidOperationException("委托扣物阶段变化。");
            // This callback runs only after removal, while the transfer's own save barrier remains installed.
            int before = session.Store.GetCash();
            int target = checked(before + Price(node));
            paymentAttempts[node] = new PaymentAttempt { Before=before, Target=target };
            Change(d =>
            {
                var next = d.Nodes[node]; next.CashBefore = before; next.CashTarget = target; next.Status = "paying";
            });
            session.Require();
            if (Data.Nodes[node].Status != "paying")
                throw new InvalidOperationException("委托扣物完成凭据尚未发布。");
        }, out _);
        if (!consumed && !driver.StoryTransfers.Pending && Data.Nodes[node].Status == "consuming")
        {
            // A failed preflight has no native transaction to recover. Keep the
            // commission accepted and require another explicit hand-in choice.
            Change(d => { d.Nodes[node].Item = null; d.Nodes[node].Status = "accepted"; });
        }
    }

    private void Pay(Session session, string node)
    {
        session.Require();
        var state = Data.Nodes[node];
        if (state.Status != "paying") return;
        if (!paymentAttempts.TryGetValue(node,out var attempt) ||
            attempt.Before != state.CashBefore || attempt.Target != state.CashTarget)
            throw new InvalidOperationException("小剧情没有本会话原付款凭据。");
        int before=attempt.Before, target=attempt.Target;
        if ((long)target-before != Price(node)) throw new InvalidOperationException("委托付款金额无效。");
        if (!attempt.Confirmed) {
            if (session.Store.GetCash() != before) throw new InvalidOperationException("委托付款前余额变化。");
            session.Store.ModCash(Price(node),false);
            // With sound disabled, native ModCash only changes playerCash.
            // Retain this receipt if subsequent publication or rewards fail.
            attempt.Confirmed=true;
        }
        session.Require();
        if (node == "L2" && !RecordLuoxiPayment(session.Store, 75, "smallstory.L2.payment"))
            throw new InvalidOperationException("委托实际成交收据尚未确认。");
        session.Require();
        Change(d => d.Nodes[node].Status = "paid");
        session.Require();
    }

    private void Grant(Session session, string node)
    {
        session.Require();
        var state = Data.Nodes[node];
        if (state.Status == "done") return;
        if (node == "L2" && state.Status is not ("paid" or "gift_pending") ||
            node == "L4" && state.Status is not ("new" or "gift_pending")) return;
        if (state.Gifts.Count == 0)
        {
            var gifts = new List<WorkroomItemCodec.Snapshot>();
            foreach (var id in new[] { "common_electronic", "wire" })
            {
                var snapshot = WorkroomComponentParts.CaptureFactory(() =>
                {
                    var native = DirectoryMaster.Item(id, true) ?? throw new InvalidOperationException("剧情材料工厂缺失：" + id);
                    try { GeneralHelper.SetItemOwned(native, true); return native; }
                    catch
                    {
                        WorkroomItemCodec.Destroy(new WorkroomItemCodec.Candidate { Root = native, Nodes = new List<GameItem> { native } });
                        throw;
                    }
                });
                WorkroomItemCodec.Validate(snapshot);
                if (snapshot.Identifier != id || snapshot.Count != 1 || snapshot.Broken || snapshot.Nodes.Count != 1 ||
                    snapshot.Nodes[0].Composition != null || snapshot.Nodes[0].SlotItems.Count != 0 ||
                    !snapshot.Footprint.Cells.All(cell => cell != 0))
                    throw new InvalidOperationException("剧情材料工厂结果不符合单件矩形合同。");
                gifts.Add(snapshot);
            }
            session.Require();
            Change(d => { d.Nodes[node].Gifts = gifts; d.Nodes[node].Status = "gift_pending"; });
            session.Require();
        }
        else if (state.Status != "gift_pending")
        {
            Change(d => d.Nodes[node].Status = "gift_pending");
            session.Require();
        }
        var batch = Data.Nodes[node].Gifts;
        if (batch.Count != 2 || batch[0].Identifier != "common_electronic" || batch[1].Identifier != "wire")
            throw new InvalidOperationException("剧情材料奖励凭据不完整，禁止重建。");
        void Committed()
        {
            session.Require();
            var current = Data.Nodes[node];
            if (current.Gifts.Count != batch.Count ||
                !current.Gifts.Select(s => s.Nodes[0].UniqueId).SequenceEqual(batch.Select(s => s.Nodes[0].UniqueId)))
                throw new InvalidOperationException("剧情奖励回调与持久货单不一致。");
            if (current.Status == "done") return;
            if (current.Status != "gift_pending") throw new InvalidOperationException("剧情奖励发放阶段变化。");
            Change(d => d.Nodes[node].Status = "done");
            session.Require();
        }

        if (node != "L4")
        {
            driver.StoryTransfers.TryGrantStoryBatch(batch, Committed, out _);
            return;
        }

        driver.StoryTransfers.GrantBatch(batch, Committed, out var reason, out var waitingForSpace);
        if (waitingForSpace)
        {
            session.Require();
            // The offer is still open. Reuse its saved pair on the next explicit claim.
            Change(d => d.Nodes[node].Status = "new");
            OperationNotices.Feedback(() => driver.Storage.NotifyText(reason));
        }
    }

    internal void RetryRecovery()
    {
        if (exchangeExecuting || !RecoveryPending || !ValidateRaw() || driver.StoryTransfers.Pending) return;
        exchangeExecuting = true;
        try
        {
            var session = new Session(this);
            foreach (var node in new[] { "L2", "J2" })
            {
                if (Data.Nodes[node].Status is not ("consuming" or "paying")) continue;
                if (Data.Nodes[node].Status == "consuming") Consume(session, node);
                if (driver.StoryTransfers.Pending) return;
                if (Data.Nodes[node].Status == "paying") Pay(session, node);
                if (node == "L2" && Data.Nodes[node].Status == "paid") Grant(session, node);
            }
            // Recovery finishes the initial exchange; already pending gifts are not reissued.
        }
        catch (Exception ex) { WarnExchange(ex); }
        finally { exchangeExecuting = false; }
    }

    private void WarnExchange(Exception ex)
    {
        if (NativeGameAccess.Clock < exchangeWarningAt) return;
        exchangeWarningAt = NativeGameAccess.Clock + 2000;
        Core.Log?.Warning("小剧情交接保留凭据等待恢复：" + ex.Message);
    }
}
