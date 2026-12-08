using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using HarmonyLib;
using PCExpansion.Logic.Collection;

namespace PCExpansion;

internal static class GalleryCommerce
{
    internal const string BoxStock = "PCREPAIR_GALLERY_BOX_STOCK";

    private static bool IsBoxOffer(GameItem item) =>
        item.identifier == GalleryCatalog.BoxId && item.IsTag(BoxStock) && !GeneralHelper.IsItemOwned(item);

    [HarmonyPatch(typeof(GameItem), nameof(GameItem.GetNegociatedValue), new Type[] { })]
    private static class SinglePrice
    {
        [HarmonyPriority(Priority.Last)]
        private static void Postfix(GameItem __instance, ref long __result)
        {
            if (IsBoxOffer(__instance) && UpperBuyerClients.IsBuyer(NativeGameAccess.ExistingStore?.currentClientInstance?.GetClientBlueprint()))
                __result = GalleryCommerceRules.BoxPrice;
        }
    }

    private static bool HasBox(EmporiumEntry? entry)
    {
        // The native enumerator needs both grids. Preserve partial-counter previews
        // supplied by replacing quote mods while the scene is being initialized.
        if (entry?.frontInvinvElement == null) return entry?.backInvinvElement?.childItems.Exists(IsBoxOffer) == true;
        if (entry.backInvinvElement == null) return entry.frontInvinvElement.childItems.Exists(IsBoxOffer);
        // Ask for the complete native basket, including pages contributed by other mods.
        // A probe during a replaced or nested quote must see the unfiltered basket.
        var parent = quoting;
        quoting = null;
        try { return entry.GetAllNonOwnedItem().Exists(IsBoxOffer); }
        finally { quoting = parent; }
    }

    [ThreadStatic] private static WholesalePrice? quoting;
    [ThreadStatic] private static WholesaleClick? checkout;

    // The preflight runs before the front counter moves. Its amount is discarded.
    // Native checkout moves the goods and prices the resulting cart again.
    [HarmonyPatch(typeof(NegociationUIManager), nameof(NegociationUIManager.OnWholesaleClick))]
    private sealed class WholesaleClick
    {
        private readonly WholesaleClick? parent = checkout;
        private readonly WholesalePrice? parentQuote = quoting;
        internal readonly StoreClient? Seller;
        private readonly PlayerStore? store;
        private readonly StoreClientInstance? visit;
        private readonly string? run;
        private readonly int slot;
        private readonly List<(GameItem Item, GridShape Shape)> front = new();
        internal bool ReadingDebitQuote;
        internal bool ContainsBox;
        internal bool Refused;
        internal int QuotedBoxes;
        internal HashSet<GameItem>? QuotedCart;
        private static bool HasDebitGuard;
        internal static bool CanPriceBoxes;

        private WholesaleClick(PlayerStore? store, StoreClient? seller)
        {
            this.store = store;
            visit = store?.currentClientInstance;
            run = store?.runID;
            slot = store?.saveSlotId ?? 0;
            Seller = seller;
        }

        internal bool IsCurrent() => store != null && ReferenceEquals(NativeGameAccess.ExistingStore, store) &&
            store.runID == run && store.saveSlotId == slot && ReferenceEquals(store.currentClientInstance, visit) &&
            ReferenceEquals(visit?.GetClientBlueprint(), Seller);

        private static bool MayQuote()
        {
            if (checkout is not { Seller: not null } click) return true;
            if (!click.IsCurrent()) return false;
            click.ReadingDebitQuote = true;
            return true;
        }

        [HarmonyPriority(Priority.First)]
        private static bool Prefix(out WholesaleClick? __state)
        {
            var store = NativeGameAccess.ExistingStore;
            var seller = store?.currentClientInstance?.GetClientBlueprint();
            var eligible = seller?.isOfferWholesale == true && UpperBuyerClients.IsBuyer(seller);
            __state = null;
            if (!eligible && checkout == null && quoting == null) return true;
            // A nested click has its own complete basket, even inside another slot's price callback.
            checkout = __state = new WholesaleClick(store, eligible ? seller : null);
            quoting = null;
            if (!eligible || NegociationUIManager.IsTradeLocked()) return true;
            var entry = EmporiumEntry.Instance;
            __state.ContainsBox = HasBox(entry);
            if (!__state.IsCurrent()) return false;
            if (__state.ContainsBox && (store!.GetWholesalePrice() < 0 || !__state.IsCurrent() || !seller!.isOfferWholesale))
                return false;
            if (!HasDebitGuard) return true;
            // SwapInv may introduce the first box. Capture the front positions while they still exist.
            foreach (var item in entry.frontInvinvElement.childItems)
                __state.front.Add((item, item.modifiedShape));
            return true;
        }

        private static int LocalSlot(CodeInstruction instruction)
        {
            var opcode = instruction.opcode;
            if (opcode == OpCodes.Ldloc_0 || opcode == OpCodes.Stloc_0) return 0;
            if (opcode == OpCodes.Ldloc_1 || opcode == OpCodes.Stloc_1) return 1;
            if (opcode == OpCodes.Ldloc_2 || opcode == OpCodes.Stloc_2) return 2;
            if (opcode == OpCodes.Ldloc_3 || opcode == OpCodes.Stloc_3) return 3;
            return instruction.operand is LocalBuilder local ? local.LocalIndex : Convert.ToInt32(instruction.operand);
        }

        // REV13/16 subtract the price local, then enumerate a second time for delivery.
        // For a gallery click, read that exact delivery list before the cash write and
        // reuse its native local afterwards. Ordinary sellers keep the original order.
        [HarmonyPriority(Priority.Last)]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
        {
            var code = instructions.ToList();
            var cash = AccessTools.Field(typeof(PlayerStore), nameof(PlayerStore.playerCash));
            var store = AccessTools.PropertyGetter(typeof(PlayerStore), nameof(PlayerStore.Instance));
            var swap = code.FindIndex(op => op.Calls(AccessTools.Method(typeof(EmporiumEntry), nameof(EmporiumEntry.SwapInv))));
            var write = code.FindIndex(op => op.StoresField(cash));
            var debit = write - 5;
            var items = write + 1;
            // Anchor on the cash mutation, independently of the method that produced the price.
            HasDebitGuard = swap >= 0 && debit > swap + 1 && items + 3 < code.Count &&
                write == code.FindLastIndex(op => op.StoresField(cash)) &&
                code[debit - 1].IsStloc() && code[debit].Calls(store) && code[debit + 1].opcode == OpCodes.Dup &&
                code[debit + 2].LoadsField(cash) && code[debit + 3].IsLdloc() &&
                LocalSlot(code[debit + 3]) == LocalSlot(code[debit - 1]) && code[debit + 4].opcode == OpCodes.Sub &&
                code[items].Calls(AccessTools.PropertyGetter(typeof(EmporiumEntry), nameof(EmporiumEntry.Instance))) &&
                (code[items + 1].Calls(AccessTools.Method(typeof(EmporiumEntry), nameof(EmporiumEntry.GetAllNonOwnedItem))) ||
                 code[items + 1].Calls(AccessTools.Method(typeof(LuoxiPurchasePricing), "WholesaleItems"))) &&
                code[items + 2].IsStloc() && code[items + 3].IsLdloc() &&
                LocalSlot(code[items + 3]) == LocalSlot(code[items + 2]) &&
                !code.Take(items + 3).Any(op => op.blocks.Count != 0) &&
                !code.Skip(swap + 1).Take(items + 2 - swap).Any(op => op.labels.Count != 0);
            CanPriceBoxes = HasDebitGuard && debit == swap + 4 && code[swap + 1].Calls(store) &&
                (code[swap + 2].Calls(AccessTools.Method(typeof(PlayerStore), nameof(PlayerStore.GetWholesalePrice), Type.EmptyTypes)) ||
                 code[swap + 2].Calls(((Func<PlayerStore, int>)LuoxiPurchasePricing.WholesaleTotal).Method));
            if (!HasDebitGuard) return code;

            var checkedCart = generator.DeclareLocal(typeof(bool));
            var readStore = generator.DefineLabel();
            var selectCart = generator.DefineLabel();
            var pay = generator.DefineLabel();
            var deliver = generator.DefineLabel();
            code[swap + 1].labels.Add(readStore);
            code[debit].labels.Add(pay);
            code[items + 3].labels.Add(deliver);
            var readPrice = code[debit + 3].Clone();
            var entry = code[items].Clone();
            var readItems = code[items + 1].Clone();
            var saveItems = code[items + 2].Clone();
            code.InsertRange(items, new[] {
                new CodeInstruction(OpCodes.Ldloc, checkedCart), new CodeInstruction(OpCodes.Brtrue, deliver)
            });
            code.InsertRange(debit, new[] {
                new CodeInstruction(OpCodes.Ldloca, checkedCart),
                new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(WholesaleClick), nameof(FinishQuote))),
                new CodeInstruction(OpCodes.Brtrue, selectCart), new CodeInstruction(OpCodes.Ret),
                new CodeInstruction(OpCodes.Ldloc, checkedCart).WithLabels(selectCart), new CodeInstruction(OpCodes.Brfalse, pay),
                readPrice, entry, readItems, new CodeInstruction(OpCodes.Dup), saveItems,
                new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(WholesaleClick), nameof(AllowDebit))),
                new CodeInstruction(OpCodes.Brtrue, pay), new CodeInstruction(OpCodes.Ret)
            });
            code.InsertRange(swap + 1, new[] {
                new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(WholesaleClick), nameof(MayQuote))),
                new CodeInstruction(OpCodes.Brtrue, readStore), new CodeInstruction(OpCodes.Ret)
            });
            return code;
        }

        private static bool FinishQuote(out bool checkCart)
        {
            var click = checkout;
            checkCart = click?.ReadingDebitQuote == true;
            if (!checkCart) return true;
            click!.ReadingDebitQuote = false;
            return click.IsCurrent();
        }

        private static bool AllowDebit(int price, List<GameItem> delivery)
        {
            var click = checkout!;
            // The real basket getter can run paging callbacks after FinishQuote.
            if (!click.IsCurrent()) return false;
            var boxes = delivery.Count(IsBoxOffer);
            if (!click.ContainsBox && boxes == 0) return true;
            var matches = boxes == click.QuotedBoxes && (boxes == 0 ||
                click.QuotedCart is { } cart && cart.Count == delivery.Count && cart.SetEquals(delivery));
            var validQuote = matches && !click.Refused && click.Seller!.isOfferWholesale && price >= 0;
            if (validQuote && price <= click.store!.GetCash()) return true;
            if (!validQuote) click.Seller!.isOfferWholesale = false;
            // Callbacks in SwapInv can change the price or occupy original cells.
            // Return the surviving front originals to their original cells, without
            // touching items added by callbacks or running any payment a second time.
            var entry = EmporiumEntry.Instance;
            List<int>? unreturned = null;
            foreach (var (item, shape) in click.front)
            {
                if (!ReferenceEquals(item.parentInventory, entry.backInvinvElement)) continue;
                var slot = entry.frontInvinvElement.TryInventorySlot(item, shape);
                if (slot == null || slot.numTransfer != item.unitCount || slot.TryAcceptOnce() != item.unitCount)
                    (unreturned ??= new List<int>()).Add(item.uniqueId);
            }
            if (unreturned != null)
            {
                Core.Log?.Warning("盲盒批发已取消，未归位的原物 UID：" + string.Join(", ", unreturned));
                OperationNotices.Show(LanguageText.Get("gallery.wholesale.return_incomplete"));
            }
            else if (validQuote)
                OperationNotices.Show(LanguageText.Get("production.reason.missing_cash"));
            else if (!click.Refused)
                OperationNotices.Show(LanguageText.Get("gallery.wholesale.unavailable"));
            return false;
        }

        private static void Finalizer(WholesaleClick? __state)
        {
            if (__state == null) return;
            checkout = __state.parent;
            quoting = __state.parentQuote;
        }
    }

    // The native till and other pricing mods receive their normal basket of ordinary
    // goods, including any fees or rounding. Only the list returned for this quote
    // is filtered. Checkout validates and delivers the complete list after the quote returns.
    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.GetWholesalePrice), new Type[] { })]
    private sealed class WholesalePrice
    {
        private readonly WholesalePrice? parent;
        internal readonly StoreClient? Seller;
        internal int? Boxes;
        internal readonly WholesaleClick? Click;

        private WholesalePrice(StoreClient? seller)
        {
            parent = quoting;
            Seller = seller;
            if (checkout?.ReadingDebitQuote == true && ReferenceEquals(checkout.Seller, seller) && parent == null)
                Click = checkout;
        }

        [HarmonyPriority(Priority.First)]
        private static void Prefix(PlayerStore __instance, out WholesalePrice? __state)
        {
            var client = __instance.currentClientInstance?.GetClientBlueprint();
            var eligible = client?.isOfferWholesale == true && UpperBuyerClients.IsBuyer(client);
            __state = null;
            if (!eligible && quoting == null) return;
            quoting = __state = new WholesalePrice(eligible ? client : null);
        }

        [HarmonyPriority(Priority.Last)]
        private static int Postfix(int __result, PlayerStore __instance, WholesalePrice? __state)
        {
            // A higher-priority replacing prefix may skip our stateful prefix.
            var seller = __state?.Seller ?? __instance.currentClientInstance?.GetClientBlueprint();
            if (seller == null || !UpperBuyerClients.IsBuyer(seller)) return __result;
            var click = __state?.Click ?? (__state == null && quoting == null && checkout?.ReadingDebitQuote == true &&
                ReferenceEquals(checkout.Seller, seller) ? checkout : null);
            if (click == null ? !seller.isOfferWholesale : !click.IsCurrent()) return __result;
            var count = __state?.Boxes;
            if (count == 0) return __result;
            if (!count.HasValue && (!HasBox(EmporiumEntry.Instance) || (click != null && !click.IsCurrent()))) return __result;
            if (click != null) click.ContainsBox = true;
            if (seller.isOfferWholesale && count.HasValue && WholesaleClick.CanPriceBoxes && __result >= 0)
            {
                if (click != null) click.QuotedBoxes = count.Value;
                return checked(__result + count.Value * GalleryCommerceRules.BoxPrice);
            }

            seller.isOfferWholesale = false;
            var message = LanguageText.Get("gallery.wholesale.unavailable");
            OperationNotices.Show(message);
            if (click != null) click.Refused = true;
            return -1;
        }

        private static Exception? Finalizer(WholesalePrice? __state, Exception? __exception)
        {
            if (__state == null) return __exception;
            quoting = __state.parent;
            return __exception;
        }
    }

    [HarmonyPatch(typeof(EmporiumEntry), nameof(EmporiumEntry.GetAllNonOwnedItem), new Type[] { })]
    private static class WholesaleBasket
    {
        [HarmonyPriority(Priority.Last)]
        private static void Postfix(ref List<GameItem> __result)
        {
            if (quoting is not { Seller: not null } scope) return;
            var first = __result.FindIndex(IsBoxOffer);
            if (first < 0) { scope.Boxes = 0; return; }
            var ordinary = __result.GetRange(0, first);
            for (var i = first + 1; i < __result.Count; i++)
                if (!IsBoxOffer(__result[i])) ordinary.Add(__result[i]);
            scope.Boxes = __result.Count - ordinary.Count;
            if (scope.Click != null) scope.Click.QuotedCart = new HashSet<GameItem>(__result);
            __result = ordinary;
        }
    }

    // Wholesale debits GetWholesalePrice, then independently discounts every
    // line before OnItemBought. This callback also feeds native buy-price history.
    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.OnItemBought), new[] { typeof(GameItem), typeof(int) })]
    private static class BoughtBox
    {
        [HarmonyPriority(Priority.First)]
        private static void Prefix(PlayerStore __instance, GameItem gameItem, ref int cost, out bool __state)
        {
            __state = IsBoxOffer(gameItem) && UpperBuyerClients.IsBuyer(__instance.currentClientInstance?.GetClientBlueprint());
            if (__state) cost = GalleryCommerceRules.BoxPrice;
        }

        private static void Postfix(GameItem gameItem, bool __state, bool __runOriginal)
        {
            if (__runOriginal && __state && GeneralHelper.IsItemOwned(gameItem))
                gameItem.DisableTag(BoxStock, false);
        }
    }
}
