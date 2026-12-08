using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using PCExpansion.Logic.Collection;

namespace PCExpansion;

internal sealed partial class CollectionBusinessRuntime
{
    internal sealed class AyeWholesaleCall
    {
        internal readonly string Visit;
        internal readonly Dictionary<UiReference, AyeWholesaleLine> Lines = new();
        internal int Observed;

        internal AyeWholesaleCall(string visit) { Visit = visit; }
    }

    internal sealed class AyeWholesaleLine
    {
        internal readonly GameItem Item;
        internal readonly int NativeId, Count;
        internal readonly string Slug;
        internal bool Callback;

        internal AyeWholesaleLine(GameItem item, string slug)
        { Item = item; NativeId = item.uniqueId; Count = item.unitCount; Slug = slug; }
    }

    private TradeScope? BeginAyeWholesale(PlayerStore store, MethodBase method)
    {
        var client = store.currentClientInstance?.GetClientBlueprint();
        if (client?.isOfferWholesale != true || !CollectionShops.IsMerchant(client)) return null;
        // Capture the native transaction even while the storage writer is occupied.
        // Only publishing the confirmed receipt needs the lease in Drain.
        var scope = CaptureTrade(store, method);
        if (scope?.Client is not { } seller || !TryGetAyeTradeVisit(scope.Context, seller, out var visit))
            return null;

        // SwapInv only moves stock between the two counters. REV16's wholesale
        // cart reads both; hidden stock pages do not participate in this click.
        var call = new AyeWholesaleCall(visit);
        foreach (var item in EmporiumEntry.Instance.GetAllNonOwnedItem())
        {
            AyeShopStock.TryReadOffer(item, visit, out var slug);
            if (!call.Lines.TryAdd(item.ReferenceKey(), new AyeWholesaleLine(item, slug)))
                throw new InvalidOperationException("阿夜批发清单出现重复原物。");
        }
        scope.Wholesale = call;
        trade = scope;
        return scope;
    }

    private void ObserveWholesaleBought(TradeScope scope, AyeWholesaleCall call, GameItem item)
    {
        if (scope.ObservationFailed) return;
        if (!call.Lines.TryGetValue(item.ReferenceKey(), out var line) ||
            line.Callback || item.uniqueId != line.NativeId || GeneralHelper.IsItemOwned(item) ||
            adapter.Client(scope.Context)?.ReferenceKey() != scope.Client?.ReferenceKey())
            throw new InvalidOperationException("阿夜批发回调与扣款时的原物清单不符。");
        line.Callback = true;
        call.Observed++;
    }

    private void ConfirmAyeWholesale(TradeScope scope, AyeWholesaleCall call, long paid, Exception? error)
    {
        if (paid == 0 && (call.Observed == 0 || error != null)) return;
        if (paid < 0 || paid > scope.Cash || call.Observed == 0 || call.Observed != call.Lines.Count)
            throw new InvalidOperationException("阿夜批发整单实扣或原物回调不完整。");

        var purchased = new List<CollectionShopsState.WholesaleItem>();
        foreach (var pair in call.Lines)
        {
            var line = pair.Value;
            if (!IsAcquiredOriginal(line.Item, pair.Key, line.NativeId, line.Count))
                throw new InvalidOperationException("阿夜批发未确认全部原物归玩家。");
            if (line.Slug.Length != 0)
                purchased.Add(new CollectionShopsState.WholesaleItem { Slug = line.Slug, NativeId = line.NativeId });
        }

        if (purchased.Count == 0) return;
        Enqueue(new Receipt(scope.Context, new CollectionShopsState.WholesalePurchase
        {
            Visit = call.Visit,
            Receipt = Guid.NewGuid().ToString("N"),
            Before = scope.Cash,
            Target = scope.Cash - (int)paid,
            Items = purchased
        }));
    }

    private static CollectionLedger.Document ApplyAyeWholesale(CollectionLedger.Document ledger, CollectionShopsState.WholesalePurchase purchase)
    {
        var shops = CollectionShopsState.Read(ledger.Progress.Data[CollectionShopsState.Key]);
        if (shops.Visit != purchase.Visit)
            throw new InvalidOperationException("阿夜批发凭据不属于原访问。");
        var shopItems = new List<CollectionShopsState.WholesaleItem>();
        foreach (var item in purchase.Items)
        {
            if (!AyeOfferAvailable(shops, ledger, item.Slug))
                throw new InvalidOperationException("阿夜批发凭据不匹配原访问货单。");
            if (GalleryCatalog.Find(item.Slug) is { Index: < 3 })
            {
                GalleryCustody.MarkPurchased(ledger, item.Slug);
                continue;
            }
            shopItems.Add(item);
            if (item.Slug == CollectionShopRules.Hat)
                ledger = RegisterShopCollection(ledger, CollectionShopRules.Hat, "intact", purchase.Receipt, item.NativeId);
        }
        if (shopItems.Count == 0) return ledger;
        shops.WholesalePurchases.Add(new CollectionShopsState.WholesalePurchase
        {
            Visit = purchase.Visit, Receipt = purchase.Receipt, Before = purchase.Before,
            Target = purchase.Target, Items = shopItems
        });
        ledger.Progress.Data[CollectionShopsState.Key] = CollectionShopsState.Write(shops);
        return ledger;
    }

    [HarmonyPatch(typeof(NegociationUIManager), nameof(NegociationUIManager.OnWholesaleClick), new Type[] { })]
    internal static class AyeWholesalePatch
    {
        [HarmonyPriority(Priority.Last)]
        private static void Prefix(bool __runOriginal, MethodBase __originalMethod, out TradeScope? __state)
        {
            __state = null;
            if (!__runOriginal || NativeGameAccess.ExistingStore is not { } store ||
                NativeSaveHooks.Active?.Current(store) != true || WorkroomDriver.Current?.CollectionBusiness is not { } runtime)
                return;
            try { __state = runtime.BeginAyeWholesale(store, __originalMethod); }
            catch (Exception failure) { runtime.Report("aye-wholesale-entry", failure); }
        }

        [HarmonyPriority(Priority.Last)]
        private static Exception? Finalizer(TradeScope? __state, Exception? __exception)
        {
            if (__state != null) __state.Runtime.EndTrade(__state, __exception);
            return __exception;
        }

    }
}
