using System;
using System.Collections.Generic;
using System.Linq;
using PCExpansion.Logic.Collection;

namespace PCExpansion;

internal sealed partial class CollectionBusinessRuntime
{
    internal sealed class QuestToken
    {
        private readonly CollectionBusinessRuntime owner;
        internal readonly CollectionBusinessContext Context;
        internal readonly StoreClient Client;
        internal readonly string Name, Phase, Receipt;
        internal readonly int Completed, Quote;
        internal readonly long Generation;
        internal bool Used;
        internal QuestToken(CollectionBusinessRuntime owner, CollectionBusinessContext context, StoreClient client,
            string name, CollectionQuestsState.Node node, int quote, long generation)
        {
            this.owner = owner; Context = context; Client = client; Name = name; Phase = node.Phase;
            Receipt = node.Receipt; Completed = node.Completed; Quote = quote; Generation = generation;
        }
        internal bool BelongsTo(CollectionBusinessRuntime value) => ReferenceEquals(owner, value);
    }
    internal sealed class QuestView
    {
        internal string Name { get; }
        internal string Phase { get; }
        internal int Quote { get; }
        internal int Completed { get; }
        internal QuestToken? Token { get; }
        internal bool CanAccept { get; }
        internal bool CanReturn => Token != null && CollectionQuestRules.CanAct(Name, Phase, CollectionQuestAction.Return);
        internal bool CanCancel => Token != null && CollectionQuestRules.CanAct(Name, Phase, CollectionQuestAction.Cancel);
        internal bool CanClaim => Token != null && Phase == "reward";
        internal QuestView(string name, CollectionQuestsState.Node node, int quote, bool eligible, QuestToken? token)
        { Name = name; Phase = node.Phase; Quote = quote; Completed = node.Completed; Token = token; CanAccept = token != null && eligible && Phase == "offer"; }
    }
    private long questGeneration;
    private sealed class QuestTransfer
    {
        internal readonly QuestToken Token;
        internal readonly CollectionQuestAction Action;
        internal readonly WorkroomItemCodec.Snapshot[] Batch;
        internal readonly string Receipt = Guid.NewGuid().ToString("N");
        internal QuestTransfer(QuestToken token, CollectionQuestAction action, params WorkroomItemCodec.Snapshot[] batch)
        { Token = token; Action = action; Batch = batch; }
    }
    private QuestTransfer? questTransfer;
    internal bool CanResumeQuest => questTransfer != null && adapter.IsCurrent(questTransfer.Token.Context);
    internal QuestView OpenQuest(string name, StoreClient client)
    {
        var empty = new CollectionQuestsState.Node();
        if (questTransfer is { } transfer)
        {
            if (name != transfer.Token.Name || !adapter.IsCurrent(transfer.Token.Context) ||
                !adapter.ClientCurrent(transfer.Token.Context, client)) return new QuestView(name, empty, 0, false, null);
            var held = new CollectionQuestsState.Node { Phase = transfer.Token.Phase,
                Receipt = transfer.Token.Receipt, Completed = transfer.Token.Completed, Quote = transfer.Token.Quote };
            return new QuestView(name, held, transfer.Token.Quote, true,
                new QuestToken(this, transfer.Token.Context, client, name, held, transfer.Token.Quote, questGeneration));
        }
        if (!BeforeSave()) return new QuestView(name, empty, 0, false, null);
        var view = new QuestView(name, empty, 0, false, null);
        Run(() =>
        {
            var context = adapter.ReadContext();
            if (context == null || !adapter.Ordinary(client) || !adapter.ClientCurrent(context, client) || !QuestActor(name, client)) return;
            var state = Current; var node = state.Quests[name];
            if (CollectionProgress.Ever(state.Ledger, CollectionQuestRules.Slug(name))) return;
            var eligible = CollectionQuestRules.Eligible(name, adapter.Day, state.Ledger.Progress.Repaired.Count, state.Ledger.Progress.BareCaseT3Repaired);
            var quote = name == "xiya" && node.Phase == "offer" && eligible ? adapter.QuoteServer() : node.Quote;
            adapter.RequireCurrent(context);
            if (!adapter.ClientCurrent(context, client)) return;
            view = new QuestView(name, node, quote, eligible, new QuestToken(this, context, client, name, node, quote, questGeneration));
        });
        return view;
    }
    private static bool QuestActor(string name, StoreClient client) => name switch
    {
        "miku" => Core.Clean(client.identifier) == AssemblerClients.LowerId,
        "toolbox" => AssemblerClients.IsPhoneAssembler(client),
        "xiya" => UpperBuyerClients.IsBuyer(client),
        _ => false
    };
    internal CollectionBusinessOutcome Execute(QuestToken token, CollectionQuestAction action)
    {
        if (!token.BelongsTo(this) || token.Used || token.Generation != questGeneration) return CollectionBusinessOutcome.Refused;
        if (questTransfer is { } retry)
        {
            if (retry.Token.Name != token.Name || retry.Action != action ||
                !adapter.IsCurrent(retry.Token.Context) || !adapter.ClientCurrent(retry.Token.Context, token.Client)) return CollectionBusinessOutcome.Refused;
            token.Used = true;
            var resumed = AdvanceQuestTransfer(retry);
            if (publication == null && payment != null && questTransfer == null) resumed = Run(RecoverPayment);
            if (resumed == CollectionBusinessOutcome.Committed && action == CollectionQuestAction.Return) AdvanceQuestReward(token.Name);
            return resumed;
        }
        if (Pending) return CollectionBusinessOutcome.Refused;
        token.Used = true;
        var claim = false;
        var result = Run(() =>
        {
            if (!adapter.IsCurrent(token.Context) || !adapter.ClientCurrent(token.Context, token.Client))
            { outcome = CollectionBusinessOutcome.Stale; return; }
            var state = Current; var node = state.Quests[token.Name];
            if (node.Phase != token.Phase || node.Receipt != token.Receipt || node.Completed != token.Completed)
            { outcome = CollectionBusinessOutcome.Stale; return; }
            if (!CollectionQuestRules.CanAct(token.Name, node.Phase, action)) return;
            if (action == CollectionQuestAction.Claim) { claim = true; outcome = CollectionBusinessOutcome.Waiting; return; }
            if (action == CollectionQuestAction.Accept) AcceptQuest(token);
            else if (token.Name == "xiya" && action == CollectionQuestAction.Return) DeliverServer(token);
            else ReturnQuest(token, action == CollectionQuestAction.Cancel);
        });
        if (questTransfer is { } transfer) result = AdvanceQuestTransfer(transfer);
        if (publication == null && payment != null) result = Run(RecoverPayment);
        if (claim || result == CollectionBusinessOutcome.Committed && action == CollectionQuestAction.Return) AdvanceQuestReward(token.Name);
        if (!claim) return result;
        if (!adapter.IsCurrent(token.Context) || !OwnerCurrent()) return CollectionBusinessOutcome.Stale;
        if (publication != null || adapter.Rewards.Pending) return CollectionBusinessOutcome.Unknown;
        var completed = Current.Quests[token.Name];
        return completed.Receipt == token.Receipt && completed.Phase == "done"
            ? CollectionBusinessOutcome.Committed : CollectionBusinessOutcome.Waiting;
    }
    private void AcceptQuest(QuestToken token)
    {
        var state = Current;
        if (!CollectionQuestRules.Eligible(token.Name, adapter.Day, state.Ledger.Progress.Repaired.Count, state.Ledger.Progress.BareCaseT3Repaired) ||
            CollectionProgress.Ever(state.Ledger, CollectionQuestRules.Slug(token.Name))) return;
        var quote = token.Name == "xiya" ? adapter.QuoteServer() : 0;
        adapter.RequireCurrent(token.Context);
        if (token.Name == "xiya" && quote != token.Quote) { outcome = CollectionBusinessOutcome.Stale; return; }
        var snapshot = token.Name == "xiya" ? null : adapter.CreateLoan(token.Name);
        adapter.RequireCurrent(token.Context);
        if (!adapter.ClientCurrent(token.Context, token.Client)) { outcome = CollectionBusinessOutcome.Stale; return; }
        if (snapshot != null)
        { questTransfer = new QuestTransfer(token, CollectionQuestAction.Accept, snapshot); outcome = CollectionBusinessOutcome.Waiting; return; }
        var ledger = CandidateLedger(); var node = CollectionQuestsState.Read(ledger.Progress.Data, token.Name);
        node.Phase = "holding"; node.Receipt = Guid.NewGuid().ToString("N"); node.Original = snapshot; node.Quote = quote;
        CollectionQuestsState.Write(ledger.Progress.Data, token.Name, node);
        PublishLedger(token.Context, ledger);
    }
    private void ReturnQuest(QuestToken token, bool cancel)
    {
        var ledger = CandidateLedger(); var node = CollectionQuestsState.Read(ledger.Progress.Data, token.Name);
        if (token.Name == "xiya")
        {
            if (!cancel) return;
            CollectionQuestsState.Write(ledger.Progress.Data, token.Name, new());
            PublishLedger(token.Context, ledger); return;
        }
        if (node.Original == null) throw new InvalidOperationException("借物原件合同缺失。");
        if (!adapter.Transfers.TrySelectDeskItem(item => CollectionQuestsState.SameLoan(node.Original, item, !cancel), out var selected, operation))
        { Present(() => adapter.Notify(LanguageText.Get("collection.quests.desk_missing"))); return; }
        adapter.RequireCurrent(token.Context);
        if (!adapter.ClientCurrent(token.Context, token.Client)) { outcome = CollectionBusinessOutcome.Stale; return; }
        questTransfer = new QuestTransfer(token, cancel ? CollectionQuestAction.Cancel : CollectionQuestAction.Return, selected!);
        outcome = CollectionBusinessOutcome.Waiting;
    }
    private void DeliverServer(QuestToken token)
    {
        var ledger = CandidateLedger(); var node = CollectionQuestsState.Read(ledger.Progress.Data, "xiya");
        var cash = adapter.Cash(token.Context);
        if (cash < 0 || (long)cash + node.Quote > int.MaxValue) return;
        var goods = new List<WorkroomItemCodec.Snapshot>();
        foreach (var required in CollectionQuestRules.ServerParts)
        {
            if (!adapter.Transfers.TrySelectDeskItem(item => adapter.ServerPartMatches(required, item), out var selected, operation))
            { Present(() => adapter.Notify(LanguageText.Get("collection.quests.desk_missing"))); return; }
            goods.Add(selected!);
        }
        adapter.RequireCurrent(token.Context);
        if (!adapter.ClientCurrent(token.Context, token.Client)) { outcome = CollectionBusinessOutcome.Stale; return; }
        questTransfer = new QuestTransfer(token, CollectionQuestAction.Return, goods.ToArray());
        outcome = CollectionBusinessOutcome.Waiting;
    }
    private CollectionBusinessOutcome AdvanceQuestTransfer(QuestTransfer transfer)
    {
        if (!ReferenceEquals(questTransfer, transfer) || !adapter.IsCurrent(transfer.Token.Context)) return CollectionBusinessOutcome.Stale;
        bool completed;
        if (transfer.Action == CollectionQuestAction.Accept)
        {
            completed = adapter.Transfers.TryGrantQuestBatch(transfer.Batch, () => CompleteQuestTransfer(transfer),
                () => RollBackQuestGrant(transfer), out var reason);
            if (!completed && reason.Length != 0) Present(() => adapter.Notify(reason));
        }
        else
        {
            completed = adapter.Transfers.TryConsumeStoryBatch(transfer.Batch, () => CompleteQuestTransfer(transfer), out _);
            if (!completed) Present(() => adapter.Notify(LanguageText.Get("collection.quests.desk_missing")));
        }
        if (!completed && !adapter.Transfers.Pending && publication == null && ReferenceEquals(questTransfer, transfer)) questTransfer = null;
        return completed ? CollectionBusinessOutcome.Committed : publication != null ? CollectionBusinessOutcome.Unknown : CollectionBusinessOutcome.Waiting;
    }
    private void RollBackQuestGrant(QuestTransfer transfer)
    {
        var token = transfer.Token;
        adapter.RequireCurrent(token.Context);
        if (!ReferenceEquals(questTransfer, transfer) || transfer.Action != CollectionQuestAction.Accept || publication != null)
            throw new InvalidOperationException("委托发物回滚凭据变化。");
        var node = Current.Quests[token.Name];
        if (node.Phase != token.Phase || node.Receipt != token.Receipt || node.Completed != token.Completed)
            throw new InvalidOperationException("委托发物来源已变化，不能认作未接取。");
        // Only the transfer's proved complete physical rollback releases the
        // uncommitted source intent. No quest progress or item is recreated.
        questTransfer = null;
    }
    private void CompleteQuestTransfer(QuestTransfer transfer)
    {
        var token = transfer.Token;
        adapter.RequireCurrent(token.Context);
        if (publication != null)
        {
            if (!ResolvePublication(retryKnownBefore: true)) throw new InvalidOperationException("委托结算发布尚未确认。");
            questTransfer = null; return;
        }
        var ledger = CandidateLedger(); var node = CollectionQuestsState.Read(ledger.Progress.Data, token.Name);
        if (node.Phase != token.Phase || node.Receipt != token.Receipt || node.Completed != token.Completed)
            throw new InvalidOperationException("委托交接原凭据变化。");
        Payment? starting = null;
        if (transfer.Action == CollectionQuestAction.Accept)
        {
            node.Phase = "holding"; node.Receipt = transfer.Receipt; node.Original = transfer.Batch[0];
        }
        else if (token.Name == "xiya")
        {
            var cash = adapter.Cash(token.Context);
            if (cash < 0 || (long)cash + node.Quote > int.MaxValue) throw new InvalidOperationException("服务器货款无法结算。");
            // The batch receipt proves all three removals; Delivery retains the empty body as its payment witness.
            node.Goods = transfer.Receipt; node.Delivery = transfer.Batch[0]; node.CashBefore = cash; node.Phase = "payment";
            starting = new Payment(token.Context, PaymentKind.QuestCredit, "xiya", node.Receipt, cash, node.Quote);
        }
        else
        {
            var cancel = transfer.Action == CollectionQuestAction.Cancel;
            node.Original = null; node.Phase = CollectionQuestRules.AfterReturn(token.Name, node.Completed, cancel);
            if (!cancel) node.Completed++;
            if (node.Phase == "offer") node.Receipt = "";
        }
        CollectionQuestsState.Write(ledger.Progress.Data, token.Name, node);
        // The transfer retains its save/reentry barrier until this exact source
        // publication is proved. Its physical side is never repeated on retry.
        if (!Publish(token.Context, adapter.State.Items, ledger, startingPayment: starting))
            throw new InvalidOperationException("委托结算发布尚未确认。");
        questTransfer = null;
    }
    private void PrepareQuestPayment()
    {
        var original = payment!;
        var ledger = CandidateLedger(); var node = CollectionQuestsState.Read(ledger.Progress.Data, "xiya");
        if (node.Phase != "payment" || node.Receipt != original.Receipt || node.PaymentAttempted)
            throw new InvalidOperationException("服务器付款尝试凭据变化。");
        node.PaymentAttempted = true; CollectionQuestsState.Write(ledger.Progress.Data, "xiya", node);
        PublishLedger(original.Context, ledger, () => original.Ready = true);
    }
    internal bool IsQuestRoot(StoreClient client, Dialogue root) => dialogue.IsQuestRoot(client, root);
    internal CollectionBusinessOutcome RequestMilestone(string slug, StoreClient client)
    {
        var eligible = false;
        Run(() =>
        {
            var context = adapter.ReadContext(); if (context == null || !adapter.ClientCurrent(context, client) || !adapter.Ordinary(client)) return;
            eligible = MilestoneVisible(slug, client);
        });
        if (!eligible) return CollectionBusinessOutcome.Refused;
        var source = slug == "blue_fish" ? "quest:blue-fish:repairs20" : slug == "seven_dreams" ? "quest:seven-dreams:intact10" : "quest:sponsor4070:sold5";
        var result = adapter.Rewards.Request(slug, source);
        return result == RewardOutcome.Delivered ? CollectionBusinessOutcome.Committed : result == RewardOutcome.Unknown ?
            CollectionBusinessOutcome.Unknown : CollectionBusinessOutcome.Waiting;
    }
    internal bool MilestoneVisible(string slug, StoreClient client)
    {
        if (questTransfer != null || !OwnerCurrent() || !adapter.State.Ready || CollectionProgress.Ever(Current.Ledger, slug)) return false;
        var actor = slug == "sponsor_4070" ? UpperBuyerClients.IsBuyer(client) : Core.Clean(client.identifier) == AssemblerClients.LowerId;
        return actor && CollectionQuestRules.DirectReward(slug, adapter.Day, Current.Ledger.Progress.Repaired.Count,
            Current.Ledger.Entries.Count(entry => entry.EverIntact), Current.Ledger.Progress.SoldComputers.Count);
    }
}
