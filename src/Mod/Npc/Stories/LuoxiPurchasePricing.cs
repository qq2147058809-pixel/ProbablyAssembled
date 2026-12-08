using System.Linq;
using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;

namespace PCExpansion;

// A quotation lives for one synchronous native purchase, never across frames,
// visitors or saves. Native methods still own all cash, callbacks and receipts.
internal static class LuoxiPurchasePricing
{
    internal sealed class Plan
    {
        internal readonly PlayerStore Store;
        internal readonly LuoxiStoryRuntime Runtime;
        internal readonly WorkroomStorage Storage;
        internal readonly PCExpansion.FormalR02.FormalStorage Writer;
        internal readonly long Epoch;
        internal readonly StoreClient Client;
        internal readonly string Run;
        internal readonly int Slot;
        internal readonly List<GameItem> Items;
        internal readonly Dictionary<UiReference, long> Prices = new();
        internal readonly bool Wholesale;
        internal int Total, Discount;
        internal bool Prepared, InBuy;
        internal Plan(PlayerStore store, LuoxiStoryRuntime runtime, StoreClient client, List<GameItem> items, bool wholesale)
        {
            Store = store; Runtime = runtime; Client = client; Run = store.runID;
            Slot = store.saveSlotId; Items = new List<GameItem>(items); Wholesale = wholesale;
            Storage = WorkroomDriver.Current!.Storage; Writer = Storage.Writer; Epoch = Storage.State.Epoch;
        }
        internal void RequireCurrent()
        {
            if (!ReferenceEquals(NativeGameAccess.ExistingStore, Store) || Store.runID != Run || Store.saveSlotId != Slot ||
                !ReferenceEquals(WorkroomDriver.Current?.LuoxiStory, Runtime) || !Runtime.Unlocked ||
                Storage.State.Epoch != Epoch || !ReferenceEquals(Storage.Writer, Writer) ||
                !ReferenceEquals(Store.currentClientInstance?.GetClientBlueprint(), Client))
                throw new InvalidOperationException("洛夕报价期间原购买会话变化，停止本次购买。");
        }
    }
    internal sealed class Call
    {
        private readonly Plan plan;
        private readonly bool root, single;
        private Call(Plan plan, bool root, bool single) { this.plan = plan; this.root = root; this.single = single; }
        internal void Finish()
        {
            if (single) plan.InBuy = false;
            if (root) active = null;
        }
        internal static Call Create(Plan plan, bool root, bool single) => new(plan, root, single);
    }
    private static Plan? active;
    private static bool singlePricing = true, wholesalePricing = true;

    private static Call? Begin(PlayerStore store, List<GameItem> items, bool wholesale, bool single)
    {
        if (!(wholesale ? wholesalePricing : singlePricing)) return null;
        if (active != null)
        {
            // BuyMultipleItem synchronously enters BuyItem once per original.
            // A quote callback or an in-flight buy cannot start another trade.
            active.RequireCurrent();
            if (!active.Prepared || !single || active.Wholesale || active.InBuy ||
                items.Count != 1 || GeneralHelper.IsItemOwned(items[0]) || !active.Prices.ContainsKey(items[0].ReferenceKey()))
                throw new InvalidOperationException("洛夕购买回调不能重入或扩大原报价货单。");
            active.InBuy = true;
            return Call.Create(active, false, true);
        }
        var runtime = WorkroomDriver.Current?.LuoxiStory;
        var client = store.currentClientInstance?.GetClientBlueprint();
        if (runtime?.Unlocked != true || !AssemblerClients.IsPhoneAssembler(client)) return null;
        var plan = new Plan(store, runtime, client!, items, wholesale);
        active = plan;
        try
        {
            runtime.ApplyDiscount(client!);
            plan.Discount = client!.wholesaleDiscount;
            var sum = 0;
            foreach (var item in plan.Items)
            {
                if (GeneralHelper.IsItemOwned(item) || plan.Prices.ContainsKey(item.ReferenceKey()))
                    throw new InvalidOperationException("洛夕报价货单含已购或重复物品。");
                var value = item.GetNegociatedValue();
                if (value < 0 || value > int.MaxValue)
                    throw new InvalidOperationException("洛夕报价超出原生购买整数范围。");
                plan.Prices.Add(item.ReferenceKey(), value);
                sum = checked(sum + (int)value);
            }
            // Native quote/feature callbacks have now run; reject a changed
            // owner/visitor before the first native cash or ownership mutation.
            plan.RequireCurrent();
            foreach (var item in plan.Items)
                if (GeneralHelper.IsItemOwned(item))
                    throw new InvalidOperationException("洛夕报价回调已改变原货单归属。");
            plan.Total = wholesale ? RNG.CalculatePercentageOff(sum, plan.Discount) : sum;
            plan.Prepared = true; plan.InBuy = single;
            return Call.Create(plan, true, single);
        }
        catch (Exception error)
        {
            // Every quote is before the native operation; no cash or delivery
            // needs replay/rollback. Release only this ephemeral price owner.
            active = null;
            Core.Log?.Warning("洛夕购买计价未确认，已停止本次购买：" + error);
            OperationNotices.Show(LuoxiStoryRuntime.Text("recovery"));
            throw;
        }
    }

    private static long Price(GameItem item) => active == null ? item.GetNegociatedValue() : active.Prices[item.ReferenceKey()];
    internal static int WholesaleTotal(PlayerStore store) => active?.Wholesale == true ? active.Total : store.GetWholesalePrice();
    private static int WholesaleDiscount(StoreClient client) => active?.Wholesale == true ? active.Discount : client.wholesaleDiscount;
    private static List<GameItem> WholesaleItems(EmporiumEntry entry) => active?.Wholesale == true ? new List<GameItem>(active.Items) : entry.GetAllNonOwnedItem();

    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.BuyItem), new[] { typeof(GameItem) })]
    internal static class SinglePatch
    {
        [HarmonyPriority(Priority.First)]
        private static void Prefix(PlayerStore __instance, GameItem item, bool __runOriginal, out Call? __state)
        { __state = __runOriginal ? Begin(__instance, new List<GameItem> { item }, false, true) : null; }
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var source = instructions.ToList();
            var result = new List<CodeInstruction>();
            var negotiatedPrice = AccessTools.Method(typeof(GameItem), nameof(GameItem.GetNegociatedValue), Type.EmptyTypes);
            var count = 0;
            foreach (var instruction in source.Select(op => new CodeInstruction(op)))
            {
                if (instruction.Calls(negotiatedPrice))
                { instruction.opcode = OpCodes.Call; instruction.operand = AccessTools.Method(typeof(LuoxiPurchasePricing), nameof(Price)); count++; }
                result.Add(instruction);
            }
            singlePricing = count == 1;
            if (!singlePricing) return PatchCompatibility.Keep(source, "Luoxi single quote");
            return result;
        }
        [HarmonyPriority(Priority.Last)]
        private static Exception? Finalizer(Call? __state, Exception? __exception)
        { __state?.Finish(); return __exception; }
    }

    [HarmonyPatch(typeof(NegociationUIManager), nameof(NegociationUIManager.BuyMultipleItem), new[] { typeof(List<GameItem>) })]
    internal static class BatchPatch
    {
        [HarmonyPriority(Priority.First)]
        private static void Prefix(ref List<GameItem> items, bool __runOriginal, out Call? __state)
        {
            __state = __runOriginal ? Begin(PlayerStore.Instance, items, false, false) : null;
            // Isolate the native reverse loop from modifications to the caller's
            // selection list in an earlier item's native callback.
            if (__state != null) items = new List<GameItem>(active!.Items);
        }
        [HarmonyPriority(Priority.Last)]
        private static Exception? Finalizer(Call? __state, Exception? __exception)
        { __state?.Finish(); return __exception; }
    }

    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.GetWholesalePrice), new Type[] { })]
    internal static class WholesaleQuotePatch
    {
        private static void Prefix(PlayerStore __instance)
        {
            // GetWholesalePrice captures wholesaleDiscount before asking for
            // item quotes; initialize it before that native local is read.
            var client = __instance.currentClientInstance?.GetClientBlueprint();
            if (client != null) WorkroomDriver.Current?.LuoxiStory.ApplyDiscount(client);
        }
    }

    [HarmonyPatch(typeof(NegociationUIManager), nameof(NegociationUIManager.OnWholesaleClick), new Type[] { })]
    internal static class WholesalePatch
    {
        [HarmonyPriority(Priority.First)]
        private static void Prefix(bool __runOriginal, out Call? __state)
        {
            __state = null;
            var store = PlayerStore.Instance;
            if (!__runOriginal || store.currentClientInstance == null || NegociationUIManager.IsTradeLocked() ||
                !store.currentClientInstance.GetClientBlueprint().isOfferWholesale) return;
            __state = Begin(store, EmporiumEntry.Instance.GetAllNonOwnedItem(), true, false);
        }
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var source = instructions.ToList();
            var result = new List<CodeInstruction>();
            var quote = AccessTools.Method(typeof(GameItem), nameof(GameItem.GetNegociatedValue), Type.EmptyTypes);
            var total = AccessTools.Method(typeof(PlayerStore), nameof(PlayerStore.GetWholesalePrice), Type.EmptyTypes);
            var items = AccessTools.Method(typeof(EmporiumEntry), nameof(EmporiumEntry.GetAllNonOwnedItem), Type.EmptyTypes);
            var discount = AccessTools.Field(typeof(StoreClient), nameof(StoreClient.wholesaleDiscount));
            var quotes = 0; var totals = 0; var lists = 0; var discounts = 0;
            foreach (var instruction in source.Select(op => new CodeInstruction(op)))
            {
                string? replacement = null;
                if (instruction.Calls(quote)) { replacement = nameof(Price); quotes++; }
                else if (instruction.Calls(total)) { replacement = nameof(WholesaleTotal); totals++; }
                else if (instruction.Calls(items)) { replacement = nameof(WholesaleItems); lists++; }
                else if (instruction.opcode == OpCodes.Ldfld && Equals(instruction.operand, discount))
                { replacement = nameof(WholesaleDiscount); discounts++; }
                if (replacement != null)
                { instruction.opcode = OpCodes.Call; instruction.operand = AccessTools.Method(typeof(LuoxiPurchasePricing), replacement); }
                result.Add(instruction);
            }
            wholesalePricing = quotes == 1 && totals == 1 && lists == 1 && discounts == 1;
            if (!wholesalePricing)
                return PatchCompatibility.Keep(source, "Luoxi wholesale quote");
            return result;
        }
        [HarmonyPriority(Priority.Last)]
        private static Exception? Finalizer(Call? __state, Exception? __exception)
        { __state?.Finish(); return __exception; }
    }
}
