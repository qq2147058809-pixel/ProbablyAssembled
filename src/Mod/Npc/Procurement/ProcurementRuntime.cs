using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace PCExpansion;

internal sealed partial class ProcurementRuntime
{
    internal const string VisitTag = "PCREPAIR_PROCUREMENT_VISIT_";
    private readonly WorkroomDriver driver;
    private ServerOrderContext? context;
    private ProcurementDocument.Document? document;
    private string? raw;
    private int openedDay = -1;
    private bool executing;
    private readonly Dictionary<ProductionContractChannel, (StoreClient Visitor, string Stamp)> configured = new();
    private readonly Dictionary<ProductionContractChannel, string> companyErrors = new();
    internal string Error { get; private set; } = "";
    internal ProcurementRuntime(WorkroomDriver driver) { this.driver = driver; }
    internal bool Pending => executing || sale != null;
    internal long Revision => document?.Revision ?? 0;
    private bool Current => context != null && ReferenceEquals(WorkroomDriver.Current, driver) && driver.Enabled &&
        ReferenceEquals(NativeGameAccess.ExistingStore, context.Owner) && context.Owner.runID == context.Run &&
        context.Owner.saveSlotId == context.Slot && driver.Storage.State.Epoch == context.Epoch &&
        ReferenceEquals(driver.Storage.Writer, context.Writer) && driver.Storage.SessionMatches(context.Owner);
    internal bool Ready => Current && document != null && Error.Length == 0;
    private int Today => StoreStation.GetDayCounter();
    private StoreClient? Visitor => context?.Owner.currentClientInstance?.GetClientBlueprint();
    private List<StoreClient>? Queue => context?.Owner.storeClientManager?.clientStack;
    internal void SessionReady(PlayerStore owner)
    {
        if (context != null) { if (!Current) throw new InvalidOperationException("采购旧会话尚未退役。"); WorldChanged(owner); return; }
        context = new ServerOrderContext(owner, driver.Storage.Writer, driver.Storage.State.Epoch);
        try
        {
            ProcurementVisitors.EnsureRegistered();
            if (!Current) throw new InvalidOperationException("采购会话尚未就绪。");
            document = owner.modData != null && owner.modData.TryGetValue(ProcurementCodec.SaveKey, out raw)
                ? ProcurementCodec.Parse(raw, context.Run, context.Slot) : ProcurementDocument.New(context.Run, context.Slot);
            RestoreDialogues(); WorldChanged(owner);
        }
        catch (Exception failure) { Fault(failure); }
    }
    private void Require()
    {
        string? saved = null;
        if (!Ready || !driver.Storage.State.Ready) throw new InvalidOperationException("采购会话不可用。");
        context!.Owner.modData?.TryGetValue(ProcurementCodec.SaveKey, out saved);
        if (!string.Equals(saved, raw, StringComparison.Ordinal)) throw new InvalidOperationException("采购存档或会话已变化。");
    }
    private void Commit(ProcurementDocument.Document next)
    {
        Require(); next.Revision = checked(document!.Revision + 1);
        var encoded = ProcurementCodec.Serialize(next);
        context!.Owner.modData ??= new Dictionary<string, string>();
        context.Owner.modData[ProcurementCodec.SaveKey] = encoded; raw = encoded; document = next;
    }
    private void Change(ProductionContractChannel channel, Action<ProcurementDocument.Company> change)
    { var next = ProcurementDocument.Copy(document!); change(ProcurementDocument.At(next, channel)); Commit(next); }
    internal JObject Read()
    {
        // Detached facts only: no clock-driven creation, queueing, cash or persistence.
        return new JObject { ["Schema"] = 1, ["Ready"] = Ready, ["Error"] = Error,
            ["Run"] = context?.Run ?? "", ["Slot"] = context?.Slot ?? -1,
            ["Revision"] = document?.Revision ?? 0, ["Today"] = Current ? Today : -1, ["CompanyErrors"] = JObject.FromObject(companyErrors),
            ["Companies"] = document == null ? new JArray() : JArray.FromObject(document.Companies) };
    }
    internal void OnShutterOpened(PlayerStore owner)
    { if (!Current || !ReferenceEquals(context!.Owner, owner)) return; openedDay = Today; Observe(); }
    internal void WorldChanged(PlayerStore owner)
    {
        if (!Current || !ReferenceEquals(context!.Owner, owner)) return;
        var binding = context;
        BusinessWork.Schedule("production-procurement", () =>
        { if (ReferenceEquals(binding, context) && Current) Observe(); return false; }, delayMs: 50);
    }
    private static bool Matches(StoreClient client, ProcurementDocument.Company company) =>
        ProcurementVisitors.Channel(client) == company.Channel && company.VisitId.Length > 0 && client.IsTag(VisitTag + company.VisitId);
    private bool Live(ProcurementDocument.Company company) => Visitor != null && Matches(Visitor, company) || Queue?.Any(client => Matches(client, company)) == true;
    private void Observe()
    {
        if (!Ready || Pending) return;
        executing = true;
        try
        {
            Require();
            var binding = context;
            foreach (var snapshot in document!.Companies.ToArray())
            {
                if (!ReferenceEquals(binding, context) || !Current) return;
                var channel = snapshot.Channel;
                var company = ProcurementDocument.At(document!, channel);
                if (company.Contract is { Status: "complete", BonusClaimed: false }) PayBonus(channel);
                company = ProcurementDocument.At(document!, channel);
                if (Visitor is { } visitor && Matches(visitor, company) && context!.Owner.isClientArrived)
                {
                    if (!company.Arrived)
                    {
                        Change(channel, item => {
                            item.Arrived = true;
                            if (item.VisitKind == "delivery" && item.Contract != null) item.Contract.DeliveryArrived = true;
                        });
                    }
                    Bind(visitor, ProcurementDocument.At(document!, channel));
                }
                else if (company.Arrived && !Live(company)) EndVisit(channel);
                else if (!Live(company) && openedDay == Today && company.AttemptDay != Today)
                {
                    if (company.VisitId.Length > 0) Arrange(channel, company.VisitKind);
                    else if (company.Contract is { Status: "accepted" } accepted && accepted.Offer.DueDay <= Today) Arrange(channel, "delivery");
                    else if ((company.Contract == null || ProcurementDocument.Resolved(company.Contract) && company.Contract is not { Status: "complete", BonusClaimed: false }) && company.NextOfferDay <= Today &&
                        FactionCommerce.SignDisplayed(context!.Owner, Today)) Arrange(channel, "offer");
                }
            }
            RestoreDialogues();
        }
        catch (Exception failure) { Fault(failure); }
        finally { executing = false; }
    }
    private void Arrange(ProductionContractChannel channel, string kind)
    {
        if (Queue == null) return;
        var company = ProcurementDocument.At(document!, channel);
        var id = company.VisitId.Length == 0 ? Guid.NewGuid().ToString("N") : company.VisitId;
        var visitor = ProcurementVisitors.Create(channel); visitor.AddTag(VisitTag + id);
        var newOffer = kind == "offer" && company.VisitId.Length == 0;
        var offer = newOffer ? ProductionContractMatchAdapter.Generate(driver, Today, channel,
            upper => UnityEngine.Random.Range(0, upper)) : null;
        Change(channel, item =>
        {
            item.VisitId = id; item.VisitKind = kind; item.AttemptDay = Today; item.Arrived = false;
            if (newOffer) item.Contract = offer == null ? null : new ProcurementDocument.Contract
                { Id = Guid.NewGuid().ToString("N"), Offer = offer };
        });
        var binding = context!;
        try { binding.Owner.storeClientManager.AddNextClient(visitor); }
        catch (Exception failure)
        {
            if (ReferenceEquals(binding, context) && Current)
            {
                companyErrors[channel] = failure.Message;
                Core.Log?.Warning("采购来访排队失败：" + channel + " " + failure);
            }
            return;
        }
        if (!ReferenceEquals(binding, context) || !Current) return;
        companyErrors.Remove(channel);
        driver.JiangbaiStory.Prioritize(context.Owner);
    }
    private void EndVisit(ProductionContractChannel channel)
    {
        var ended = ProcurementDocument.At(document!, channel);
        if (ended.VisitKind == "delivery" && ended.Contract is { Status: "accepted" } partial)
            driver.Storage.NotifyText(LanguageText.Get("production.procurement.partial_end", partial.Delivered, partial.Offer.Quantity));
        Change(channel, item =>
        {
            if (item.Contract is { Status: "offered" or "accepted" } contract &&
                (item.VisitKind == "delivery" || contract.Status == "offered"))
            { contract.Status = contract.Status == "offered" ? "refused" : "expired"; contract.EndDay = Today;
                item.NextOfferDay = Today + ProcurementDocument.Cooldown(channel); item.LastResult = contract.Status; }
            if (item.Contract == null) item.NextOfferDay = Today + ProcurementDocument.Cooldown(channel);
            item.VisitId = ""; item.VisitKind = ""; item.Arrived = false;
        });
    }
    private void RestoreDialogues()
    {
        if (document == null) return;
        var visitors = new List<StoreClient>(); if (Visitor != null) visitors.Add(Visitor); if (Queue != null) visitors.AddRange(Queue);
        foreach (var visitor in visitors.Where(ProcurementVisitors.IsBuyer))
        {
            var company = document.Companies.SingleOrDefault(item => Matches(visitor, item));
            if (company != null && company.Arrived) Bind(visitor, company);
        }
    }
    private void Bind(StoreClient visitor, ProcurementDocument.Company company)
    {
        var stamp = company.VisitId + "/" + company.VisitKind;
        if (configured.TryGetValue(company.Channel, out var prior) && ReferenceEquals(prior.Visitor, visitor) && prior.Stamp == stamp) return;
        ProcurementVisitors.Configure(visitor, this, company, context!); configured[company.Channel] = (visitor, stamp);
    }
    internal bool Decide(StoreClient visitor, ServerOrderContext binding, string visit, string id, bool accept)
    {
        if (!Ready || Pending || !WorkroomNativeContext.InventoryTransferAllowed() || !ReferenceEquals(binding, context) || !ReferenceEquals(visitor, Visitor) || !context!.Owner.isClientArrived) return false;
        var company = document!.Companies.SingleOrDefault(item => item.VisitId == visit && Matches(visitor, item));
        if (company?.Contract is not { Status: "offered" } contract || contract.Id != id || company.VisitKind != "offer") return false;
        Change(company.Channel, item => { item.Contract!.Status = accept ? "accepted" : "refused";
            if (!accept) { item.Contract.EndDay = Today; item.NextOfferDay = Today + ProcurementDocument.Cooldown(item.Channel); }
            item.LastResult = accept ? "accepted" : "refused"; });
        return true;
    }
    internal void FinishDialogue(StoreClient visitor, ServerOrderContext binding, string visit)
    {
        if (!Ready || !ReferenceEquals(binding, context) || !ReferenceEquals(visitor, Visitor) ||
            !document!.Companies.Any(company => company.VisitId == visit && Matches(visitor, company))) return;
        context!.Owner.DismissCurrentClient(false, true, false);
    }
    private void PayBonus(ProductionContractChannel channel)
    {
        var company = ProcurementDocument.At(document!, channel); var amount = checked((int)company.Contract!.Offer.Bonus);
        var visitor = Visitor != null && Matches(Visitor, company) ? Visitor : null;
        var binding = context!;
        var before = binding.Owner.GetCash();
        if ((long)before + amount > int.MaxValue)
        {
            companyErrors[channel] = "采购奖金等待现金余额留出空间。";
            return;
        }
        companyErrors.Remove(channel);
        Change(channel, item => item.Contract!.BonusClaimed = true);
        binding.Owner.ModCash(amount, false);
        if (!ReferenceEquals(binding, context) || !Current || (long)binding.Owner.GetCash() - before != amount) throw new InvalidOperationException("采购奖金实际付款不一致，本次不重发。");
        if (visitor != null) visitor.ModBudget(-amount);
        Change(channel, item => item.Contract!.BonusPaid = true);
        var message = LanguageText.Get("production.procurement.completed", amount);
        driver.Storage.NotifyText(message);
        if (visitor != null)
        { visitor.allDoneDialogue = new Dialogue().SetText(visitor.displayName, message);
            var visit = company.VisitId;
            visitor.allDoneDialogue.SetEndAction((Action)(() => FinishDialogue(visitor, binding, visit))); }
    }
    internal sealed class SalePreview
    { internal long UnitPrice; internal int Quantity, Remaining; internal string OrderId = ""; }
    internal SalePreview? ProductionSalePreview(string recipeId, int count)
    {
        if (!Ready || count <= 0) return null;
        var recipe = ProductionCatalog.Recipes.FirstOrDefault(item => item.OutputId == recipeId);
        if (recipe == null) return null;
        foreach (var company in document!.Companies)
        {
            if (company.Contract is not { Status: "accepted" } contract) continue;
            var spec = contract.Offer.Spec;
            if (!ProductionContractRules.ManufacturedMatches(spec, recipeId)) continue;
            var remaining = contract.Offer.Quantity - contract.Delivered;
            return new SalePreview { UnitPrice = contract.Offer.UnitPrice, Remaining = remaining, Quantity = Math.Min(count, remaining), OrderId = contract.Id };
        }
        return null;
    }
    internal bool BeforeSave() => !Pending;
    internal bool BeforeSessionChange() => !Pending;
    internal void SessionLeaving() => Release();
    internal void Release()
    { BusinessWork.Cancel("production-procurement"); configured.Clear(); companyErrors.Clear(); context = null; document = null; raw = null; Error = ""; openedDay = -1; sale = null; }
    private void Fault(Exception failure)
    { Error = failure.Message; Core.Log?.Warning("采购本次操作停止：" + failure); }
}
