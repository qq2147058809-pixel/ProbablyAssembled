#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Events;
using BrowserTone = PCExpansion.ServerRoomBrowserPalette.Tone;

namespace PCExpansion;

internal sealed partial class ServerRoomView
{
    private sealed class ProductionCard
    {
        internal GameObject Root;
        internal Image Icon;
        internal TextMeshProUGUI Name, Detail, BlueprintMachine, Total;
        internal TMP_InputField Quantity;
        internal ActionWidget Buy, Minus, Plus, Maximum;
        internal Action ReadQuantity;
        internal int Count;
    }
    private GameObject productionBrowser;
    private TextMeshProUGUI productionTerms, productionStatus, productionFeedback, productionPageCount;
    private ActionWidget productionPrevious, productionNext, productionSubmitOrder, pendingPrevious, pendingNext;
    private readonly List<ProductionCard> productionCards = new();
    private readonly Dictionary<string, int> productionQuantities = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> materialBasketQuantities = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> dieBasketQuantities = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> earlyCpuQuantities = new(StringComparer.Ordinal);
    private int productionSite, productionPrintPage, pendingPage;

    private void DrawProductionBrowser(Transform parent)
    {
        productionCards.Clear();
        productionBrowser = WebBox(parent, "ProductionSupplies", 0, 124, 1120, 464, BrowserTone.CatalogBack);
        var root = productionBrowser.transform;
        productionTerms = BrowserText(root, "Terms", "", 24, 4, 710, 40, 11, wrap: true);
        for (var i = 0; i < 8; i++)
        {
            var card = new ProductionCard();
            card.Root = BrowserCard(root, "Supply" + i, 24 + i % 2 * 362, 47 + i / 2 * 90, 350, 86);
            card.Icon = UiElements.Image(card.Root.transform, "Icon", Color.white, false);
            UiElements.Place(card.Icon.gameObject, 8, 4, 48, 40); card.Icon.preserveAspect = true;
            card.Icon.rectTransform.pivot = new Vector2(.5f, .5f); card.Icon.rectTransform.anchoredPosition = new Vector2(32, -24);
            card.Name = BrowserText(card.Root.transform, "Name", "", 64, 3, 178, 24, 11.5f, strong: true);
            card.Detail = BrowserText(card.Root.transform, "Detail", "", 64, 23, 178, 48, 10, wrap: true);
            card.BlueprintMachine = BrowserText(card.Root.transform, "BlueprintMachine", "", 12, 53, 326, 29, 10, WebBlue, wrap: true);
            card.Buy = Widget(card.Root.transform, "Order", 234, 3, 108, 23);
            card.Minus = Widget(card.Root.transform, "Minus", 8, 59, 25, 24);
            card.Quantity = MakeQuantityField(card.Root.transform, 36, 59, 48, 24, 13, "");
            card.Quantity.characterValidation = TMP_InputField.CharacterValidation.Digit;
            card.Quantity.characterLimit = 9;
            card.Quantity.onFocusSelectAll = true;
            var read = BindView(() => card.ReadQuantity?.Invoke());
            var finish = BindView(() => card.Quantity.SetTextWithoutNotify(card.Count.ToString()));
            card.Quantity.onValueChanged.AddListener(new UnityAction<string>(_ => read()));
            card.Quantity.onEndEdit.AddListener(new UnityAction<string>(_ => finish()));
            card.Maximum = Widget(card.Root.transform, "Maximum", 120, 59, 67, 24);
            StyleWidget(card.Maximum);
            card.Total = BrowserText(card.Root.transform, "Subtotal", "", 192, 59, 150, 24, 12, right: true);
            card.Plus = Widget(card.Root.transform, "Plus", 88, 59, 25, 24);
            StyleWidget(card.Buy, WebBrown, BrowserTone.OnAccent); StyleWidget(card.Minus); StyleWidget(card.Plus);
            productionCards.Add(card);
        }
        productionStatus = BrowserText(root, "OrderStatus", "", 770, 20, 326, 151, 12, wrap: true);
        pendingPrevious = Widget(root, "PriorOrders", 770, 171, 153, 26);
        pendingNext = Widget(root, "MoreOrders", 943, 171, 153, 26);
        StyleWidget(pendingPrevious); StyleWidget(pendingNext);
        productionSubmitOrder = Widget(root, "SubmitOrder", 770, 202, 326, 34); StyleWidget(productionSubmitOrder, WebBrown, BrowserTone.OnAccent);
        productionFeedback = BrowserText(root, "Feedback", "", 770, 250, 326, 140, 12, wrap: true);
        productionPrevious = Widget(root, "Previous", 24, 414, 116, 28);
        productionNext = Widget(root, "Next", 622, 414, 116, 28);
        productionPageCount = BrowserText(root, "Page", "", 156, 414, 450, 28, 11);
        StyleWidget(productionPrevious); StyleWidget(productionNext);
        productionBrowser.SetActive(false);
    }
    private void SetProductionBrowserPage(int site)
    {
        if (productionSite != site)
        {
            productionPrintPage = pendingPage = 0;
            if (UiElements.Alive(productionFeedback)) productionFeedback.text = "";
        }
        productionSite = site;
        if (UiElements.Alive(productionBrowser)) productionBrowser.SetActive(site is 3 or 4 or 5);
    }
    private void RefreshProductionBrowser(int site)
    {
        if (!UiElements.Alive(productionBrowser) || site is not (3 or 4 or 5)) return;
        SetProductionBrowserPage(site);
        var runtime = owner.ProductionSupplies;
        var document = runtime.CurrentOrders;
        var prints = site == 5;
        var today = runtime.Today;
        var basket = !prints && today >= ProductionSupplyRules.BasketOpeningDay;
        var early = ComponentCatalog.AmdEnabled && site == 4 && !basket;
        var channel = site == 3 ? ProductionSupplyChannel.Materials : ProductionSupplyChannel.Dies;
        var active = prints || basket || document == null ? null : ProductionSupplyRules.Active(document, channel);
        var quantities = !basket ? productionQuantities : channel == ProductionSupplyChannel.Materials ? materialBasketQuantities : dieBasketQuantities;
        var draft = basket ? quantities : earlyCpuQuantities;
        var total = basket || site == 4 ? SupplyDraftTotal(draft) : 0;
        SetBrowserTone(productionBrowser.GetComponent<Image>(), prints ? BrowserTone.Subtle : BrowserTone.CatalogBack);
        var supplies = ProductionCatalog.Supplies.Where(value => value.Channel == channel && (basket || ProductionSupplyRules.LegacySupply(value))).ToArray();
        var recipes = ProductionCatalog.Blueprints;
        var pages = ((prints ? recipes.Count : supplies.Length) + 7) / 8;
        productionPrintPage = Math.Max(0, Math.Min(pages - 1, productionPrintPage));
        productionTerms.text = basket ? LanguageText.Get("production.supply.basket_terms") : site == 3 ? LanguageText.Get("production.supply.material_terms", ProductionCatalog.AccessDay(2)) :
            site == 4 ? LanguageText.Get("production.supply.die_terms", ProductionCatalog.AccessDay(2)) : LanguageText.Get("production.supply.blueprint_terms");
        if (early) productionTerms.text = LanguageText.Get("production.supply.cpu_mix_terms");
        for (var i = 0; i < productionCards.Count; i++)
        {
            var card = productionCards[i]; var index = productionPrintPage * 8 + i;
            card.Root.SetActive(index < (prints ? recipes.Count : supplies.Length));
            if (!card.Root.activeSelf) continue;
            var recipe = prints ? recipes[index] : null;
            var supply = prints ? null : supplies[index];
            var id = prints ? recipe.OutputId : supply.ItemId;
            var outputs = prints ? BlueprintOutputNames(recipe) : Array.Empty<string>();
            var shared = outputs.Length > 1;
            card.Name.text = shared ? LanguageText.Get("production.supply.blueprint_shared", recipe.Difficulty) :
                prints ? ProductionOutputName(id) : ProductionSupplyVisitors.Name(id);
            card.Icon.sprite = ItemSprites.Get(id) ?? ProductionMaterialIcon(id);
            card.Icon.enabled = UiElements.Alive(card.Icon.sprite);
            var (opening, due) = prints ? (recipe.BlueprintOpeningDay, 0) : CatalogDates(supply, document, today, active);
            var price = prints ? recipe.BlueprintPrice : supply.UnitPrice;
            var mix = early && supply?.Cpu != null;
            var selectedRows = mix ? earlyCpuQuantities : quantities;
            var (maximum, tierRemaining) = prints ? (0, 0) : QuantityLimits(supply, selectedRows, basket, mix);
            UiElements.Place(card.Detail.gameObject, 64, prints ? 24 : 22, prints && !shared ? 178 : 278, prints ? 29 : 37);
            card.BlueprintMachine.gameObject.SetActive(prints);
            card.Total.gameObject.SetActive(!prints);
            card.Maximum.Root.SetActive(!prints);
            card.Detail.text = prints ? LanguageText.Get("production.supply.blueprint_row", price, opening) :
                ComponentCatalog.AmdEnabled && supply.Cpu != null ? LanguageText.Get("production.supply.cpu_catalog_row",
                    price, opening, due, supply.Cpu.Tier, tierRemaining) :
                LanguageText.Get("production.supply.catalog_row", price, opening, due, maximum);
            card.Minus.Root.SetActive(!prints); card.Plus.Root.SetActive(!prints); card.Quantity.gameObject.SetActive(!prints);
            StyleWidget(card.Buy, prints ? WebBlue : WebBrown, BrowserTone.OnAccent);
            if (prints)
            {
                var machine = LanguageText.Get("production.supply.blueprint_machine", ProductionCycleMachine.Name(recipe.Machine));
                card.BlueprintMachine.text = shared
                    ? LanguageText.Get("production.supply.blueprint_unlocks", string.Join(" · ", outputs)) : machine;
                if (shared) card.Detail.text += "\n" + machine;
                var known = runtime.Ready && runtime.IsKnown(id);
                Bind(card.Buy, known ? LanguageText.Get("production.supply.known") : LanguageText.Get("production.supply.buy_blueprint"),
                    runtime.Ready && !known && runtime.Today >= opening, () => BuyProductionBlueprint(id));
            }
            else
            {
                var minimum = basket || mix ? 0 : 1;
                var count = selectedRows.TryGetValue(id, out var selected) ? selected : minimum;
                void SelectCount(int value)
                {
                    if (value == 0) selectedRows.Remove(id);
                    else selectedRows[id] = value;
                    RefreshProductionBrowser(site);
                }
                card.Count = count;
                if (!card.Quantity.isFocused) card.Quantity.SetTextWithoutNotify(count.ToString());
                card.Total.text = count + " × " + price + " = " + count * price + " C";
                card.ReadQuantity = () =>
                {
                    int.TryParse(card.Quantity.text, out var entered);
                    var value = Math.Clamp(entered, minimum, maximum);
                    if (entered > maximum) card.Quantity.SetTextWithoutNotify(value.ToString());
                    if (value == card.Count) return;
                    SelectCount(value);
                };
                Bind(card.Maximum, LanguageText.Get("production.supply.maximum"), count < maximum, () => SelectCount(maximum));
                Bind(card.Minus, "−", count > minimum, () => SelectCount(count - 1));
                Bind(card.Plus, "+", count < maximum, () => SelectCount(count + 1));
                if (basket || mix)
                {
                    card.Buy.Root.SetActive(false);
                    continue;
                }
                var reason = document == null ? "unavailable" : ProductionSupplyRules.CanOrder(document, id, count, runtime.Today);
                Bind(card.Buy, LanguageText.Get("production.supply.place_order"), runtime.Ready && reason.Length == 0, () =>
                {
                    var success = runtime.PlaceWithDueDay(id, count, document.Revision, out var failure, out var dueDay);
                    productionFeedback.text = success ? LanguageText.Get("production.supply.ordered", dueDay) : ProductionSupplyVisitors.Reason(failure);
                    RefreshProductionBrowser(site);
                });
            }
        }
        productionPageCount.gameObject.SetActive(pages > 1);
        Bind(productionPrevious, LanguageText.Get("production.supply.previous"), productionPrintPage > 0,
            () => { productionPrintPage--; RefreshProductionBrowser(site); }, pages > 1);
        Bind(productionNext, LanguageText.Get("production.supply.next"), productionPrintPage + 1 < pages,
            () => { productionPrintPage++; RefreshProductionBrowser(site); }, pages > 1);
        productionPageCount.text = LanguageText.Get("production.supply.page", productionPrintPage + 1, pages);
        productionSubmitOrder.Root.SetActive(false);
        pendingPrevious.Root.SetActive(false); pendingNext.Root.SetActive(false);
        if (!runtime.Ready)
        { productionStatus.text = LanguageText.Get("production.supply.unavailable"); return; }
        if (basket || early)
        {
            quantities = draft;
            productionStatus.text = LanguageText.Get("production.supply.basket_summary", quantities.Count, total);
            const int rowsPerPage = 3;
            var pending = PendingSupplyLines(document, channel).ToArray();
            var lastPendingPage = Math.Max(0, (pending.Length - 1) / rowsPerPage);
            pendingPage = Math.Clamp(pendingPage, 0, lastPendingPage);
            foreach (var line in pending.Skip(pendingPage * rowsPerPage).Take(rowsPerPage)) productionStatus.text += "\n" + line;
            Bind(pendingPrevious, LanguageText.Get("production.supply.previous"), pendingPage > 0,
                () => { pendingPage--; RefreshProductionBrowser(site); }, lastPendingPage > 0);
            Bind(pendingNext, LanguageText.Get("production.supply.next"), pendingPage < lastPendingPage,
                () => { pendingPage++; RefreshProductionBrowser(site); }, lastPendingPage > 0);
            var reason = early ? ProductionSupplyRules.CanPlaceCpuOrder(document, quantities, runtime.Today) :
                ProductionSupplyRules.CanPlaceBasket(document, channel, quantities, runtime.Today);
            if (reason.Length > 0 && quantities.Count > 0) productionStatus.text += "\n" + ProductionSupplyVisitors.Reason(reason);
            Bind(productionSubmitOrder, LanguageText.Get("production.supply.submit_basket"), reason.Length == 0, () =>
            {
                var placed = runtime.PlaceBasketWithDueDay(channel, quantities, document.Revision, out var failure, out var dueDay);
                if (placed) quantities.Clear();
                productionFeedback.text = placed ? LanguageText.Get("production.supply.ordered", dueDay) :
                    ProductionSupplyVisitors.Reason(failure);
                RefreshProductionBrowser(site);
            });
            return;
        }
        productionStatus.text = prints ? "" : active == null ? LanguageText.Get("production.supply.no_order") :
            OrderSummary(active);
    }
    private static long SupplyDraftTotal(Dictionary<string, int> draft)
    {
        foreach (var withdrawn in draft.Keys.Where(id => !ProductionCatalog.SupplyAvailable(id)).ToArray())
            draft.Remove(withdrawn);
        return draft.Sum(pair => pair.Value * ProductionCatalog.Supply(pair.Key).UnitPrice);
    }
    private static (int Opening, int Due) CatalogDates(ProductionSupply supply, ProductionSupplyRules.Document document, int today, ProductionSupplyRules.Order active)
    {
        var companyDay = document == null ? ProductionSupplyRules.BasketOpeningDay : ProductionSupplyRules.NextBasketDay(document, supply.Channel);
        var earlyDay = document == null ? ProductionCatalog.AccessDay(supply.OpeningDay) : ProductionSupplyRules.AvailableDay(document, supply);
        if (active != null && active.ArrivedDay < 0)
        {
            var earliestArrival = Math.Max(today, active.DueDay);
            var cooldown = supply.Channel == ProductionSupplyChannel.Materials && active.ItemId == supply.ItemId ? supply.ReorderDays : 0;
            earlyDay = Math.Max(earlyDay, earliestArrival + cooldown);
        }
        if (today >= ProductionSupplyRules.BasketOpeningDay || earlyDay >= ProductionSupplyRules.BasketOpeningDay)
            return (companyDay, Math.Max(today, companyDay) + ProductionSupplyRules.BasketLeadDays);
        return (earlyDay, Math.Max(today, earlyDay) + ProductionCatalog.AccessDay(2));
    }
    private static (int RowMaximum, int TierRemaining) QuantityLimits(ProductionSupply supply,
        IReadOnlyDictionary<string, int> selected, bool company, bool mixedCpu)
    {
        var rowMaximum = ProductionSupplyRules.Remaining(supply, selected, company);
        selected.TryGetValue(supply.ItemId, out var current);
        var tierRemaining = rowMaximum - current;
        if (mixedCpu && selected.Keys.Any(key => ProductionCatalog.CpuForDie(key)?.Tier != supply.Cpu.Tier))
            return (0, 0);
        return (rowMaximum, tierRemaining);
    }
    private static IEnumerable<string> PendingSupplyLines(ProductionSupplyRules.Document document, ProductionSupplyChannel channel)
    {
        foreach (var batch in ProductionSupplyRules.ForCompany(document, channel)
                     .GroupBy(row => string.IsNullOrEmpty(row.BasketId) ? row.Id : row.BasketId)
                     .OrderBy(batch => batch.First().DueDay))
        {
            var company = ProductionSupplyRules.CompanyBatch(batch.First());
            if (company)
                yield return LanguageText.Get("production.supply.basket_due", batch.First().DueDay, batch.Count(),
                    batch.Sum(row => row.Quantity - row.Purchased));
            foreach (var row in batch)
            {
                yield return company || ProductionSupplyRules.EarlyMix(row)
                    ? LanguageText.Get("production.supply.mixed_line", ProductionSupplyVisitors.Name(row.ItemId),
                        row.Purchased, row.Quantity, row.UnitPrice, row.DueDay)
                    : OrderSummary(row);
            }
        }
    }
    private static string OrderSummary(ProductionSupplyRules.Order order) =>
        LanguageText.Get("production.supply.order_summary", ProductionSupplyVisitors.Name(order.ItemId),
            order.Quantity, order.Purchased, order.UnitPrice, order.DueDay);
    private void BuyProductionBlueprint(string id)
    {
        var success = owner.ProductionSupplies.PurchaseBlueprint(id, out var reason);
        productionFeedback.text = success ? LanguageText.Get("production.supply.blueprint_done") : ProductionSupplyVisitors.Reason(reason);
        RefreshProductionBrowser(productionSite);
    }
    private static string[] BlueprintOutputNames(ProductionRecipe blueprint) => ProductionCatalog.Recipes
        .Where(recipe => recipe.BlueprintId == blueprint.BlueprintId)
        .Select(recipe => ComponentCatalog.ForCore(recipe.OutputId)?.Name ?? ProductionOutputName(recipe.OutputId))
        .ToArray();
    private static string ProductionOutputName(string id) => WorkroomComponentTemplates.TryPart(id, out _, out _, out _)
        ? WorkroomComponentParts.PartName(WorkroomComponentTemplates.Definition(id))
        : ComponentItemText.Name(ComponentCatalog.Find(id) ?? throw new InvalidOperationException("图纸产物型号未注册。"));
    private static Sprite ProductionMaterialIcon(string id) => id switch
    {
        "common_electronic" => RenderHandler.LoadFromAtlas("Items/items_material", "electronic1"),
        "wire" => RenderHandler.LoadFromAtlas("Items/items_construction", "wire"),
        "nuts_metal" => RenderHandler.LoadFromAtlas("Items/items_construction", "nuts_metal_pile"),
        "printer_plastic" or "scrap_metal" or "metal_ingot" => RenderHandler.LoadFromAtlas("Items/items_material", id),
        _ => null
    };
}
