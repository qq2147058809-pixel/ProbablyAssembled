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
    private ActionWidget productionPrevious, productionNext, productionSubmitOrder;
    private readonly List<ProductionCard> productionCards = new();
    private readonly Dictionary<string, int> productionQuantities = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> materialBasketQuantities = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> dieBasketQuantities = new(StringComparer.Ordinal);
    private int productionSite, productionPrintPage;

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
            card.BlueprintMachine = BrowserText(card.Root.transform, "BlueprintMachine", "", 24, 57, 318, 22, 10, WebBlue);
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
        productionStatus = BrowserText(root, "OrderStatus", "", 770, 20, 326, 170, 12, wrap: true);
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
        if (productionSite != site && UiElements.Alive(productionFeedback)) productionFeedback.text = "";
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
        var basket = !prints && runtime.Today >= ProductionSupplyRules.BasketOpeningDay;
        var channel = site == 3 ? ProductionSupplyChannel.Materials : ProductionSupplyChannel.Dies;
        var quantities = !basket ? productionQuantities : channel == ProductionSupplyChannel.Materials ? materialBasketQuantities : dieBasketQuantities;
        SetBrowserTone(productionBrowser.GetComponent<Image>(), prints ? BrowserTone.Subtle : BrowserTone.CatalogBack);
        var supplies = ProductionCatalog.Supplies.Where(value => value.Channel == channel && (basket || ProductionSupplyRules.LegacySupply(value))).ToArray();
        var recipes = ProductionCatalog.Recipes;
        var pages = (recipes.Count + 7) / 8;
        productionPrintPage = Math.Max(0, Math.Min(pages - 1, productionPrintPage));
        productionTerms.text = basket ? LanguageText.Get("production.supply.basket_terms") : site == 3 ? LanguageText.Get("production.supply.material_terms") :
            site == 4 ? LanguageText.Get("production.supply.die_terms") : LanguageText.Get("production.supply.blueprint_terms");
        for (var i = 0; i < productionCards.Count; i++)
        {
            var card = productionCards[i]; var index = prints ? productionPrintPage * 8 + i : i;
            card.Root.SetActive(index < (prints ? recipes.Count : supplies.Length));
            if (!card.Root.activeSelf) continue;
            var recipe = prints ? recipes[index] : null;
            var supply = prints ? null : supplies[index];
            var id = prints ? recipe.OutputId : supply.ItemId;
            card.Name.text = prints ? ProductionOutputName(id) : ProductionSupplyVisitors.Name(id);
            card.Icon.sprite = ItemSprites.Get(id) ?? ProductionMaterialIcon(id);
            card.Icon.enabled = UiElements.Alive(card.Icon.sprite);
            var opening = prints ? recipe.BlueprintOpeningDay : basket && document != null ? ProductionSupplyRules.NextBasketDay(document, channel) :
                document == null ? ProductionCatalog.AccessDay(supply.OpeningDay) : ProductionSupplyRules.AvailableDay(document, supply);
            var price = prints ? recipe.BlueprintPrice : supply.UnitPrice;
            var maximum = prints ? 0 : basket ? ProductionSupplyRules.BasketMaximum(supply) : supply.MaximumQuantity;
            var leadDays = basket ? ProductionSupplyRules.BasketLeadDays : ProductionCatalog.AccessDay(2);
            UiElements.Place(card.Detail.gameObject, 64, prints ? 24 : 22, prints ? 178 : 278, prints ? 32 : 37);
            card.BlueprintMachine.gameObject.SetActive(prints);
            card.Total.gameObject.SetActive(!prints);
            card.Maximum.Root.SetActive(!prints);
            card.Detail.text = prints ? LanguageText.Get("production.supply.blueprint_row", price, opening) :
                LanguageText.Get("production.supply.catalog_row", price, opening, Math.Max(opening, runtime.Today) + leadDays, maximum);
            card.Minus.Root.SetActive(!prints); card.Plus.Root.SetActive(!prints); card.Quantity.gameObject.SetActive(!prints);
            StyleWidget(card.Buy, prints ? WebBlue : WebBrown, BrowserTone.OnAccent);
            if (prints)
            {
                card.BlueprintMachine.text = LanguageText.Get("production.supply.blueprint_machine", ProductionCycleMachine.Name(recipe.Machine));
                var known = runtime.Ready && runtime.IsKnown(id);
                Bind(card.Buy, known ? LanguageText.Get("production.supply.known") : LanguageText.Get("production.supply.buy_blueprint"),
                    runtime.Ready && !known && runtime.Today >= opening, () => BuyProductionBlueprint(id));
            }
            else
            {
                var minimum = basket ? 0 : 1;
                var count = quantities.TryGetValue(id, out var selected) ? selected : minimum;
                void SelectCount(int value)
                {
                    if (value == 0) quantities.Remove(id);
                    else quantities[id] = value;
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
                if (basket)
                {
                    card.Buy.Root.SetActive(false);
                    continue;
                }
                var reason = document == null ? "unavailable" : ProductionSupplyRules.CanOrder(document, id, count, runtime.Today);
                Bind(card.Buy, LanguageText.Get("production.supply.place_order"), runtime.Ready && reason.Length == 0, () =>
                {
                    var success = runtime.Place(id, count, document.Revision, out var failure);
                    productionFeedback.text = success ? LanguageText.Get("production.supply.ordered", runtime.Today + ProductionCatalog.AccessDay(2)) : ProductionSupplyVisitors.Reason(failure);
                    RefreshProductionBrowser(site);
                });
            }
        }
        productionPageCount.gameObject.SetActive(prints && pages > 1);
        Bind(productionPrevious, LanguageText.Get("production.supply.previous"), productionPrintPage > 0,
            () => { productionPrintPage--; RefreshProductionBrowser(site); }, prints && pages > 1);
        Bind(productionNext, LanguageText.Get("production.supply.next"), productionPrintPage + 1 < pages,
            () => { productionPrintPage++; RefreshProductionBrowser(site); }, prints && pages > 1);
        productionPageCount.text = LanguageText.Get("production.supply.page", productionPrintPage + 1, pages);
        productionSubmitOrder.Root.SetActive(false);
        if (!runtime.Ready)
        { productionStatus.text = LanguageText.Get("production.supply.unavailable"); return; }
        if (basket)
        {
            var total = quantities.Sum(pair => pair.Value * ProductionCatalog.Supply(pair.Key).UnitPrice);
            productionStatus.text = LanguageText.Get("production.supply.basket_summary", quantities.Count, total);
            foreach (var batch in ProductionSupplyRules.ForCompany(document, channel).GroupBy(row => string.IsNullOrEmpty(row.BasketId) ? row.Id : row.BasketId)
                         .OrderBy(batch => batch.First().DueDay))
                productionStatus.text += "\n" + LanguageText.Get("production.supply.basket_due", batch.First().DueDay, batch.Count(),
                    batch.Sum(row => row.Quantity - row.Purchased));
            var reason = ProductionSupplyRules.CanPlaceBasket(document, channel, quantities, runtime.Today);
            if (reason.Length > 0 && quantities.Count > 0) productionStatus.text += "\n" + ProductionSupplyVisitors.Reason(reason);
            Bind(productionSubmitOrder, LanguageText.Get("production.supply.submit_basket"), reason.Length == 0, () =>
            {
                var placed = runtime.PlaceBasket(channel, quantities, document.Revision, out var failure);
                if (placed) quantities.Clear();
                productionFeedback.text = placed ? LanguageText.Get("production.supply.ordered", runtime.Today + ProductionSupplyRules.BasketLeadDays) :
                    ProductionSupplyVisitors.Reason(failure);
                RefreshProductionBrowser(site);
            });
            return;
        }
        var order = prints ? null : ProductionSupplyRules.Active(document, channel);
        productionStatus.text = prints ? "" : order == null ? LanguageText.Get("production.supply.no_order") :
            LanguageText.Get("production.supply.order_summary", ProductionSupplyVisitors.Name(order.ItemId), order.Quantity, order.Purchased, order.UnitPrice, order.DueDay);
    }
    private void BuyProductionBlueprint(string id)
    {
        var success = owner.ProductionSupplies.PurchaseBlueprint(id, out var reason);
        productionFeedback.text = success ? LanguageText.Get("production.supply.blueprint_done") : ProductionSupplyVisitors.Reason(reason);
        RefreshProductionBrowser(productionSite);
    }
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
