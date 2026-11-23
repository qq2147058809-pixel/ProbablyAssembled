using System;
using TMPro;
using UnityEngine;
using PCExpansion.Logic.Collection;
using PCExpansion.Presentation.Collection;

namespace PCExpansion;

internal sealed class CollectionShopView
{
    private readonly CollectionBusinessRuntime owner;
    private Canvas? canvas;
    internal CollectionShopView(CollectionBusinessRuntime owner) { this.owner = owner; }
    internal bool Open => OwnedUiCleanup.IsAlive(canvas);
    internal void Show(CollectionBusinessRuntime.ShopView view)
    {
        Close();
        var title = Text(CollectionBusinessPresentation.OfferKey(view.Slug));
        var buy = Text("buy"); var cancel = Text("cancel");
        var balance = LanguageText.Get("serverroom.hardcore.cash_available", PlayerStore.Instance.GetCash());
        var font = UiFonts.Require(title + buy + cancel + balance);
        canvas = UiElements.NewCanvas("PCExpansion.CollectionShop", 32640);
        var face = UiElements.Image(canvas.transform, "Offer", new Color(.12f, .17f, .16f, 1), true);
        UiSurfaceAssets.Fill(face, RenderingGeometry.WindowRadius);
        var rect = UiElements.Rect(face.gameObject);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(1, 1);
        rect.anchoredPosition = new Vector2(-24, -110); rect.sizeDelta = new Vector2(460, 212);
        var text = UiElements.Text(face.transform, "OfferText", title, font, 16, true);
        text.richText = true;
        text.enableWordWrapping = true; text.overflowMode = TextOverflowModes.Overflow;
        UiElements.Place(text.gameObject, 18, 12, 424, 100);
        var wallet = UiElements.Text(face.transform, "Balance", balance, font, 16);
        UiElements.Place(wallet.gameObject, 18, 110, 424, 30);
        Add("Buy", buy, 18, () =>
        {
            if (view.Token == null) return;
            var result = owner.Purchase(view.Token);
            if (result == CollectionBusinessOutcome.Committed) return;
            // A rejected/insufficient purchase preserves the displayed offer.
            // Its token is consumed only once side effects start.
        });
        Add("Cancel", cancel, 240, owner.CloseShop);
        void Add(string name, string label, float x, Action action)
        {
            var button = UiElements.Button(canvas, face.transform, name, name == "Buy" ? new Color(.30f, .48f, .34f, 1) : new Color(.21f, .26f, .23f, 1), () =>
            {
                try { action(); }
                catch (Exception error)
                {
                    owner.Report("shop-view", error);
                    try { owner.CloseShop(); }
                    catch (Exception cleanup) { throw new AggregateException(error, cleanup); }
                    throw;
                }
            });
            UiSurfaceAssets.Fill(button.GetComponent<UnityEngine.UI.Image>());
            UiElements.Place(button, x, 155, 202, 38);
            var caption = UiElements.Text(button.transform, "Label", label, font, 16);
            UiElements.Stretch(caption.gameObject);
        }
    }
    internal void Close()
    {
        if (ReferenceEquals(canvas, null)) return;
        UiElements.Destroy(canvas);
        canvas = null; // A failed native destruction keeps this exact view owner reachable.
    }
    private static string Text(string key) => LanguageText.Get("collection.shops." + key);
}
