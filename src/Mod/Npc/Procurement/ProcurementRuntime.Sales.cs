using System;
using System.Collections.Generic;
using System.Linq;

namespace PCExpansion;

internal sealed partial class ProcurementRuntime
{
    private SaleCall? sale;
    internal sealed class SaleCall
    {
        internal readonly ProcurementRuntime Runtime;
        internal readonly ServerOrderContext Binding;
        internal readonly StoreClient Buyer;
        internal readonly GameItem Item;
        internal readonly ProductionContractChannel Channel;
        internal readonly string ContractId, VisitId, Receipt = Guid.NewGuid().ToString("N");
        internal readonly int NativeId, Count, BeforeCash, SoldRecordsBefore;
        internal readonly long Price;
        internal int? Observed;
        internal bool Returned, Rejected;
        internal long ReservedBonus;
        internal SaleCall(ProcurementRuntime runtime, ServerOrderContext binding, StoreClient buyer, GameItem item,
            ProcurementDocument.Company company, int count)
        { Runtime = runtime; Binding = binding; Buyer = buyer; Item = item; Channel = company.Channel;
            ContractId = company.Contract!.Id; VisitId = company.VisitId; NativeId = item.GetUniqueID(); Count = count;
            BeforeCash = binding.Owner.GetCash(); SoldRecordsBefore = binding.Owner.soldItemsTracker?.Count ?? 0;
            Price = item.GetNegociatedValue(); }
    }
    private ProcurementDocument.Company? Active(StoreClient client) => Ready && WorkroomNativeContext.InventoryTransferAllowed() && ReferenceEquals(client, Visitor) && context!.Owner.isClientArrived
        ? document!.Companies.SingleOrDefault(item => Matches(client, item) && item.Arrived && item.VisitKind == "delivery" &&
            item.Contract is { Status: "accepted", DeliveryArrived: true }) : null;
    internal bool Allows(StoreClient client, GameItem item)
    {
        var company = Active(client);
        return company?.Contract is { } contract && item.unitCount > 0 &&
            item.unitCount <= contract.Offer.Quantity - contract.Delivered &&
            !contract.Receipts.Any(receipt => receipt.NativeId == item.GetUniqueID()) &&
            ProductionContractMatchAdapter.Matches(contract.Offer.Spec, item);
    }
    internal bool BusinessDone(StoreClient client) => Ready && document!.Companies.Any(company => Matches(client, company) &&
        (company.VisitKind == "delivery" && company.Contract?.Status == "complete" ||
         company.VisitKind == "offer" && company.Contract?.Status == "accepted"));
    internal bool TryQuote(GameItem item, long normalPrice, out long price)
    {
        price = 0;
        if (NoteOrder(item) != null && !GeneralHelper.IsItemOwned(item))
        { price = ProcurementVisitors.NotePrice; return true; }
        if (sale is { } call && ReferenceEquals(call.Item, item))
        {
            if (!ReferenceEquals(call.Binding, context) || !Current || item.GetUniqueID() != call.NativeId)
                throw new InvalidOperationException("采购成交报价会话变化。");
            if (call.Observed == null && !Allows(call.Buyer, item)) throw new InvalidOperationException("采购成交前物品资格变化。");
            price = call.Price; return true;
        }
        var visitor = Visitor;
        if (visitor == null || !Allows(visitor, item)) return false;
        var offer = Active(visitor)!.Contract!.Offer;
        price = checked(offer.UnitPrice * item.unitCount);
        if (offer.Spec.Kind == ProductionContractKind.Computer)
            price = Math.Max(price, ProductionContractRules.Up(normalPrice, 110));
        return true;
    }
    private ProcurementDocument.Company? NoteOrder(GameItem item)
    {
        if (item.identifier != "handnote" || !Ready || Visitor is not { } visitor || !context!.Owner.isClientArrived) return null;
        return document!.Companies.SingleOrDefault(c => c.VisitKind == "offer" && Matches(visitor, c) &&
            c.Contract?.Status == "offered" && item.IsTag(ProcurementVisitors.NoteTag + c.Contract.Id));
    }
    internal bool BuyNotesFromTable(PlayerStore store)
    {
        if (!Ready || !ReferenceEquals(context!.Owner, store) || !ProcurementVisitors.IsBuyer(Visitor)) return false;
        var items = EmporiumEntry.Instance.backInvinvElement.childItems;
        var note = items.FirstOrDefault(item => NoteOrder(item) != null && !GeneralHelper.IsItemOwned(item));
        if (note == null) return false;
        if (store.CanBuyItemFromTable() && store.GetCash() >= note.GetNegociatedValue()) store.BuyItem(note);
        return true;
    }
    internal Action? NotePurchase(PlayerStore owner, GameItem note)
    {
        var company = NoteOrder(note);
        if (company == null || !ReferenceEquals(context!.Owner, owner) ||
            GeneralHelper.IsItemOwned(note)) return null;
        var binding = context;
        var visitor = Visitor!;
        var id = company.Contract!.Id;
        return () =>
        {
            if (GeneralHelper.IsItemOwned(note)) Decide(visitor, binding, company.VisitId, id, true);
        };
    }
    internal bool BeginSale(PlayerStore owner, GameItem item, out SaleCall? call)
    {
        call = null;
        var visitor = owner.currentClientInstance?.GetClientBlueprint();
        if (!ProcurementVisitors.IsBuyer(visitor)) return true;
        using var fresh = ProductionContractMatchAdapter.FreshQuery();
        if (Ready && Active(visitor!)?.Contract is { } available && item.unitCount > available.Offer.Quantity - available.Delivered)
        { driver.Storage.NotifyText(LanguageText.Get("production.procurement.quota")); return false; }
        if (!Ready || Pending || !ReferenceEquals(context!.Owner, owner) || !Allows(visitor!, item) ||
            EmporiumEntry.Instance == null || !EmporiumEntry.Instance.backInvinvElement.childItems.Contains(item)) return Reject();
        Require(); var company = Active(visitor!)!;
        var candidate = new SaleCall(this, context!, visitor!, item, company, item.unitCount);
        var contract = company.Contract!;
        var bonus = !contract.BonusClaimed && candidate.Count == contract.Offer.Quantity - contract.Delivered ? contract.Offer.Bonus : 0;
        // Quotation invokes native/third-party callbacks. Recheck this exact
        // binding and item before publishing the frozen sale or changing cash.
        candidate.ReservedBonus = bonus;
        if (!ReferenceEquals(candidate.Binding, context) || !Current || !Allows(visitor!, item) ||
            EmporiumEntry.Instance?.backInvinvElement?.childItems.Contains(item) != true ||
            item.GetUniqueID() != candidate.NativeId || item.unitCount != candidate.Count ||
            candidate.Price < 0 || candidate.Price > int.MaxValue - (long)owner.GetCash() - bonus ||
            visitor!.GetBudget() < candidate.Price) return Reject();
        sale = candidate;
        try
        {
            if (!owner.CanSellThisItem(item)) return Reject();
            call = candidate; return true;
        }
        finally { if (call == null) sale = null; }
    }
    internal bool AcceptNativeQuote(PlayerStore owner, StoreClient buyer, GameItem item, long quoted)
    {
        var call = sale;
        if (call == null || !ReferenceEquals(call.Binding, context) || !Current || !ReferenceEquals(owner, call.Binding.Owner) ||
            !ReferenceEquals(buyer, call.Buyer) || !ReferenceEquals(item, call.Item)) return false;
        var payable = buyer.useClientBudget ? Math.Min(quoted, buyer.GetBudget()) : quoted;
        // The last pricing callback can change the actual item or the buyer's budget.
        using var fresh = ProductionContractMatchAdapter.FreshQuery();
        var company = Active(buyer);
        if (company?.Contract is { } contract && company.VisitId == call.VisitId && contract.Id == call.ContractId &&
            quoted >= 0 && quoted <= int.MaxValue && payable >= 0 && item.uniqueId == call.NativeId && item.unitCount == call.Count &&
            (contract.Offer.Spec.Kind != ProductionContractKind.Computer || payable >= checked(contract.Offer.UnitPrice * call.Count)) &&
            GeneralHelper.IsItemOwned(item) && Allows(buyer, item) && EmporiumEntry.Instance?.backInvinvElement?.childItems.Contains(item) == true &&
            payable <= int.MaxValue - (long)owner.GetCash() - call.ReservedBonus)
            return true;
        call.Rejected = true;
        return Reject();
    }
    private bool Reject()
    { driver.Storage.NotifyText(LanguageText.Get("production.procurement.not_qualified")); return false; }
    internal void ObserveBought(StoreClient client, GameItem item, int cost)
    {
        if (sale is not { } call || !ReferenceEquals(client, call.Buyer) || !ReferenceEquals(item, call.Item)) return;
        if (call.Observed != null && call.Observed != cost) throw new InvalidOperationException("采购原生成交重复金额冲突。");
        call.Observed = cost;
    }
    internal void EndSale(SaleCall call, Exception? failure)
    {
        if (!ReferenceEquals(sale, call)) return;
        try
        {
            if (call.Rejected || !ReferenceEquals(call.Binding, context) || !Current || !ReferenceEquals(Visitor, call.Buyer)) return;
            if (failure != null)
            {
                if (!ReferenceEquals(call.Binding, context) || !Current || call.Observed is not { } observed) return;
                var sold = EmporiumEntry.Instance?.soldElement;
                var records = call.Binding.Owner.soldItemsTracker;
                if (sold == null || !ReferenceEquals(call.Item.parentInventory, sold) || !WorkroomStorage.Contains(sold, call.Item) ||
                    records == null || !records.Skip(call.SoldRecordsBefore).Any(record => record.itemUniqueId == call.NativeId &&
                        record.itemId == call.Item.identifier && record.clientId == call.Buyer.identifier && record.soldPrice == observed)) return;
            }
            else if (!call.Returned) return;
            Require();
            if (!ReferenceEquals(call.Binding, context) || !ReferenceEquals(Visitor, call.Buyer) || call.Item.GetUniqueID() != call.NativeId ||
                GeneralHelper.IsItemOwned(call.Item) || call.Observed is not { } paid || paid < 0 ||
                (long)context!.Owner.GetCash() - call.BeforeCash != paid)
                throw new InvalidOperationException("采购实际成交身份或实付凭据不一致。");
            var company = ProcurementDocument.At(document!, call.Channel);
            if (company.VisitId != call.VisitId || company.Contract?.Id != call.ContractId || company.Contract.Status != "accepted")
                throw new InvalidOperationException("采购订单在成交期间变化。");
            Change(call.Channel, item =>
            {
                var contract = item.Contract!;
                contract.Receipts.Add(new ProcurementDocument.Receipt { Id = call.Receipt, NativeId = call.NativeId, Count = call.Count, Paid = paid });
                contract.Delivered += call.Count; contract.Paid += paid;
                if (contract.Delivered == contract.Offer.Quantity)
                { contract.Status = "complete"; contract.EndDay = Today; item.NextOfferDay = Today + ProcurementDocument.Cooldown(item.Channel); item.LastResult = "complete"; }
            });
            var actual = ProcurementDocument.At(document!, call.Channel).Contract!;
            var progress = LanguageText.Get("production.procurement.progress", actual.Delivered, actual.Offer.Quantity, actual.Paid, actual.BonusPaid ? actual.Offer.Bonus : 0);
            driver.Storage.NotifyText(progress);
            call.Buyer.allDoneDialogue = new Dialogue().SetText(call.Buyer.displayName, progress);
            call.Buyer.allDoneDialogue.SetEndAction((Action)(() => FinishDialogue(call.Buyer, call.Binding, call.VisitId)));
            WorldChanged(context!.Owner);
        }
        catch (Exception error) { Fault(error); }
        finally { sale = null; }
    }
    internal Func<bool>? BindBatch(StoreClient buyer)
    {
        var binding = context;
        var company = Active(buyer);
        if (binding == null || company == null) return null;
        return () => ReferenceEquals(binding, context) && Current && ReferenceEquals(Visitor, buyer) &&
            ProcurementDocument.At(document!, company.Channel).VisitId == company.VisitId;
    }

    internal bool SellBatchItem(PlayerStore owner, StoreClient buyer, GameItem item)
    {
        var binding = context;
        var company = Active(buyer);
        if (company?.Contract is not { } original) return false;
        var receiptCount = original.Receipts.Count;
        var nativeId = item.GetUniqueID();
        owner.SellItem(item);
        if (!ReferenceEquals(binding, context) || !Current || !ReferenceEquals(Visitor, buyer)) return false;
        var current = ProcurementDocument.At(document!, company.Channel).Contract;
        if (current == null || current.Id != original.Id) return false;
        for (var index = receiptCount; index < current.Receipts.Count; index++)
            if (current.Receipts[index].NativeId == nativeId) return true;
        return false;
    }

    internal bool ValidateBatch(List<GameItem> items)
    {
        var visitor = NativeGameAccess.ExistingStore?.currentClientInstance?.GetClientBlueprint();
        if (!ProcurementVisitors.IsBuyer(visitor)) return true;
        using var fresh = ProductionContractMatchAdapter.FreshQuery();
        if (!Ready || Pending || items.Count == 0 || items.Distinct().Count() != items.Count || EmporiumEntry.Instance == null) return Reject();
        var company = Active(visitor!);
        if (company?.Contract is not { } contract || items.Any(item => !EmporiumEntry.Instance.backInvinvElement.childItems.Contains(item) ||
            !Allows(visitor!, item) || visitor!.IsClientRefusingItem(item)) ||
            items.Select(item => item.GetUniqueID()).Distinct().Count() != items.Count) return Reject();
        var count = items.Sum(item => item.unitCount);
        if (count > contract.Offer.Quantity - contract.Delivered) return Reject();
        long total = 0;
        foreach (var item in items) total = checked(total + item.GetNegociatedValue());
        var bonus = !contract.BonusClaimed && count == contract.Offer.Quantity - contract.Delivered ? contract.Offer.Bonus : 0;
        if (total < 0 || total > int.MaxValue - (long)context!.Owner.GetCash() - bonus || total > visitor!.GetBudget()) return Reject();
        return true;
    }
}
