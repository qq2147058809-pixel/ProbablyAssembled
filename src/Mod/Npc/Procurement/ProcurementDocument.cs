using System;
using System.Collections.Generic;
using System.Linq;

namespace PCExpansion;

internal static class ProcurementDocument
{
    internal sealed class Document
    {
        public int Version = 1;
        public string Run = "";
        public int Slot;
        public long Revision;
        public List<Company> Companies = new();
    }
    internal sealed class Company
    {
        public ProductionContractChannel Channel;
        public int NextOfferDay, AttemptDay = -1;
        public string VisitId = "", VisitKind = "", LastResult = "";
        public bool Arrived;
        public Contract? Contract;
    }
    internal sealed class Contract
    {
        public string Id = "", Status = "offered";
        public ProductionContractOffer Offer = null!;
        public int Delivered, EndDay = -1;
        public long Paid;
        public bool DeliveryArrived, BonusClaimed, BonusPaid;
        public List<Receipt> Receipts = new();
    }
    internal sealed class Receipt
    {
        public string Id = "";
        public int NativeId, Count;
        public long Paid;
    }
    internal static int Cooldown(ProductionContractChannel channel) => channel == ProductionContractChannel.Factory ? 4 : 6;
    internal static bool Resolved(Contract value) => value.Status is "complete" or "expired" or "refused";
    internal static Document New(string run, int slot) => new() { Run = run, Slot = slot,
        Companies = new() { new Company { Channel = ProductionContractChannel.Factory, NextOfferDay = ProductionCatalog.AccessDay(12) },
            new Company { Channel = ProductionContractChannel.Enterprise, NextOfferDay = ProductionCatalog.AccessDay(18) } } };
    internal static Company At(Document value, ProductionContractChannel channel) => value.Companies.Single(item => item.Channel == channel);
    internal static Document Copy(Document value) => new()
    {
        Version = value.Version, Run = value.Run, Slot = value.Slot, Revision = value.Revision,
        Companies = value.Companies.Select(company => new Company { Channel = company.Channel, NextOfferDay = company.NextOfferDay,
            AttemptDay = company.AttemptDay, VisitId = company.VisitId, VisitKind = company.VisitKind, Arrived = company.Arrived, LastResult = company.LastResult,
            Contract = company.Contract is not { } contract ? null : new Contract { Id = contract.Id, Status = contract.Status, Offer = contract.Offer,
                Delivered = contract.Delivered, EndDay = contract.EndDay, Paid = contract.Paid, DeliveryArrived = contract.DeliveryArrived,
                BonusClaimed = contract.BonusClaimed, BonusPaid = contract.BonusPaid,
                Receipts = contract.Receipts.Select(receipt => new Receipt { Id = receipt.Id, NativeId = receipt.NativeId, Count = receipt.Count, Paid = receipt.Paid }).ToList() } }).ToList()
    };
    internal static void Validate(Document value)
    {
        if (value.Version != 1 || string.IsNullOrWhiteSpace(value.Run) || value.Slot < 0 || value.Revision < 0 ||
            value.Companies == null || value.Companies.Count != 2 || value.Companies.Select(company => company.Channel).Distinct().Count() != 2)
            throw new InvalidOperationException("采购存档封套或公司数无效。");
        foreach (var company in value.Companies)
        {
            if (!Enum.IsDefined(typeof(ProductionContractChannel), company.Channel) || company.NextOfferDay < 0 || company.AttemptDay < -1 ||
                company.VisitKind is not ("" or "offer" or "delivery") || company.VisitId.Length == 0 != (company.VisitKind.Length == 0) ||
                company.VisitId.Length > 0 && !Guid.TryParseExact(company.VisitId, "N", out _) || company.Arrived && company.VisitId.Length == 0)
                throw new InvalidOperationException("采购来访记录无效。");
            if (company.Contract is not { } contract) continue;
            ProductionContractRules.Validate(contract.Offer);
            if (!Guid.TryParseExact(contract.Id, "N", out _) || contract.Status is not ("offered" or "accepted" or "complete" or "expired" or "refused") ||
                contract.Delivered < 0 || contract.Delivered > contract.Offer.Quantity || contract.Paid < 0 || contract.EndDay < -1 ||
                contract.Receipts == null || contract.Receipts.Any(receipt => !Guid.TryParseExact(receipt.Id, "N", out _) || receipt.NativeId <= 0 ||
                    receipt.Count < 1 || receipt.Paid < 0 || contract.Offer.Spec.Kind == ProductionContractKind.Computer &&
                        receipt.Paid < checked(contract.Offer.UnitPrice * receipt.Count)) ||
                contract.Receipts.Select(receipt => receipt.Id).Distinct(StringComparer.Ordinal).Count() != contract.Receipts.Count ||
                contract.Receipts.Select(receipt => receipt.NativeId).Distinct().Count() != contract.Receipts.Count ||
                contract.Receipts.Sum(receipt => receipt.Count) != contract.Delivered || contract.Receipts.Sum(receipt => receipt.Paid) != contract.Paid ||
                contract.Status == "offered" && contract.Delivered != 0 || contract.Status == "complete" != (contract.Delivered == contract.Offer.Quantity) ||
                contract.BonusClaimed && contract.Status != "complete" || contract.BonusPaid && !contract.BonusClaimed ||
                Resolved(contract) && contract.EndDay < contract.Offer.OfferDay)
                throw new InvalidOperationException("采购数量、付款或奖金凭据无效。");
        }
    }
}
