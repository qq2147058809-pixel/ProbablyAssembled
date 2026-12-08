using System;
using System.Globalization;
using System.Collections.Generic;
using System.Reflection.Emit;
using PCExpansion.Logic.Npc;
using System.Linq;
using HarmonyLib;

namespace PCExpansion;

// Native StoreRequest owns persistence, delivery, stolen-item reporting, rewards and expiry.
// Leaf subparts and intact components, including assembled boards; cases and collectibles stay excluded.
internal static class MarketPartRequests
{
    internal const string Prefix = "pcrepair.part_request.";
    internal static readonly string[] ItemIds =
    {
        "pcrepair.ram_memory_4gb", "pcrepair.ssd_flash_256gb", "pcrepair.cooler_fan_standard"
    };
    // This native ES3Serializable field is unused by our independently published requests.
    // Mark BEFORE entering native destruction/rewards. If either operation is interrupted,
    // the surviving request remains blocked after save/load, without replay or compensation.
    // Success removes the request through the native body; seenRequest still prevents reissue.
    internal const string AttemptMarker = Prefix + "delivery-attempted.v1";
    internal static bool Interrupted(StoreRequest request) => !string.IsNullOrEmpty(request.sourceEventId);
    private static bool UsesProductionPrices(StoreRequest request) =>
        request.id != null && request.id.StartsWith(Prefix + "v3.", StringComparison.Ordinal);
    internal static bool IsFactionRequest(StoreRequest request) => UsesProductionPrices(request) ||
        request.id != null && request.id.StartsWith(Prefix + "v2.", StringComparison.Ordinal);
    internal static bool IsOurs(StoreRequest request) => request.id != null &&
        request.id.StartsWith(Prefix, StringComparison.Ordinal);
    private static bool Ready => NativeSaveHooks.Active?.Enabled == true && PlayerStore.HasInstance;
    private static bool Valid(StoreRequest request) => Ready && request.duration > 0 &&
        request.requiredItemCount == 1 && Supported(request) &&
        PlayerStore.Instance.storeRequests.Contains(request) && !Interrupted(request);

    internal static void Publish()
    {
        if (!Ready || !NetworkUpgrade.IsMarketplaceRequestsUnlocked()) return;
        var day = StoreStation.GetDayCounter();
        if ((!PlayerStore.Instance.skipIntro && day <= 8) || day < 1 || day % 3 != 0) return;
        if (PlayerStore.Instance.storeRequests.Any(IsOurs)) return;
        var suffix = day.ToString(CultureInfo.InvariantCulture);
        if (PlayerStore.Instance.seenRequest.Contains(Prefix + "v3." + suffix) ||
            PlayerStore.Instance.seenRequest.Contains(Prefix + "v2." + suffix) ||
            PlayerStore.Instance.seenRequest.Contains(Prefix + suffix)) return;
        var faction = FactionCommerce.MarketFaction(day);
        var tier = FactionCommerce.PickTier(faction);
        var useLeaf = faction == FactionCommerceRules.Lower && RNG.GetRandomInt(0, 3) == 0;
        string id;
        if (useLeaf) id = ItemIds[RNG.GetRandomInt(0, ItemIds.Length - 1)];
        else
        {
            var categories = ComponentCatalog.All.Where(type => !type.IsCase).ToArray();
            var category = categories[RNG.GetRandomInt(0, categories.Length - 1)];
            id = ComponentCatalog.PickModel(category, tier, count => RNG.GetRandomInt(0, count - 1)).IntactId;
        }
        var request = new StoreRequest
        {
            id = Prefix + "v3." + suffix, isUnique = true,
            factionId = faction, duration = 3, requiredItemCount = 1,
            requiredItem = id, useCustomItemName = true, requestedItem = ItemName(id),
            title = LanguageText.Get("market.part_request.title"),
            description = LanguageText.Get("market.part_request.description"),
            requesterName = Requester(faction),
            creditReward = RequestValue(id, faction),
            reputationReward = 1
        };
        StoreRequest.ActivateRequest(request);
    }

    internal static string Requester(string faction) => faction == FactionCommerceRules.Upper ?
        LanguageText.Get("market.part_request.upper_requester") : faction == FactionCommerceRules.Black ?
        LanguageText.Get("market.part_request.black_requester") : LanguageText.Get("market.part_request.requester");
    internal static string ItemName(string id) => ComponentCatalog.Find(id) is { } component ?
        ComponentItemText.Name(component) : WorkroomComponentParts.PartName(WorkroomComponentTemplates.Definition(id));
    internal static long StandardValue(string id) => ComponentCatalog.Find(id) is { } component ?
        component.Value : WorkroomComponentTemplates.Definition(id).FixedValue!.Value;

    // Quote the canonical tags installed on this supported model, without spawning an
    // item or consulting client/world modifiers. Both permanent markups share the
    // native Market stage and add; the request premium applies to that total.
    internal static int RequestValue(string id, string faction)
    {
        var percent = 100L;
        if (ComponentCatalog.Find(id) is { } component)
        {
            if (ComponentCatalog.IsHighEndEligible(component)) percent += HighEndPricing.MarkupPercent;
            if (ComponentCatalog.IsHighContrabandEligible(component)) percent += PlayerStore.Instance.contrabandMarkupHigh;
        }
        return checked((int)((StandardValue(id) * percent *
            (faction == FactionCommerceRules.Black ? 130 : 125) + 9999) / 10000));
    }

    internal static bool Supported(StoreRequest request)
    {
        var leaf = ItemIds.Contains(request.requiredItem);
        var component = ComponentCatalog.Find(request.requiredItem);
        if (!IsFactionRequest(request)) return leaf;
        if (leaf) return request.factionId == FactionCommerceRules.Lower;
        return component != null && !component.Broken && !component.Owner.IsCase &&
            FactionCommerceRules.AllowsTier(request.factionId, component.Tier, int.MaxValue);
    }

    internal static long MinimumLeafValue(StoreRequest request) => UsesProductionPrices(request) ?
        StandardValue(request.requiredItem) : request.requiredItem == "pcrepair.ram_memory_4gb" ? 25 : 5;

    // The native search discovers candidates. Inspect only their location so delivery
    // can take stock from ordinary containers without removing installed hardware.
    private static bool AllowsInventory(GameInventory inventory)
    {
        for (var parent = inventory.GetParentItem(); parent != null; parent = inventory.GetParentItem())
        {
            if (inventory is not GameGridInventory || inventory.IsRemoveLocked() ||
                !GeneralHelper.IsItemOwned(parent) || !NativeInventoryAccess.IsStorageContainer(parent) ||
                parent.IsTag(LockHelper.ITEM_BEHIND_LOCK_TAG) || LockHelper.IsCurrentlyLocked(parent) ||
                parent.contentWindow?.isLocked == true || parent.parentInventory == null) return false;
            inventory = parent.parentInventory;
        }
        return true;
    }

    internal static bool Eligible(StoreRequest request, GameItem item)
    {
        if (!Ready || item == null || request.requiredItemCount != 1 ||
            !Supported(request) || item.identifier != request.requiredItem ||
            item.unitCount != 1 || item.parentInventory == null || !AllowsInventory(item.parentInventory) ||
            item.IsTag(ComponentCatalog.BrokenTag) || item.IsTag("BROKEN_MACHINE") ||
            item.IsTag("NOT_FOR_RESALE") ||
            item.IsTag(NativeItemCodec.CrateTag) || CollectionProtection.ProtectedNative(item) ||
            item.FindAllChildItems().Count != 0) return false;
        if (ComponentCatalog.Find(item.identifier) is { } component)
        {
            if (!ComponentNative.IsComponent(item) || component.Broken) return false;
            if (item.IsTag(NativeItemCodec.MachineTag))
            {
                if (component.Owner.Tag != ComponentCatalog.MotherboardTag) return false;
                var board = WorkroomMachineAssembly.Read(item)!;
                // This request buys the named board. Installed parts travel with it;
                // completeness is not required, but damage and a lower actual tier are refused.
                return board.Kind == WorkroomMachineAssembly.Motherboard && !WorkroomMachineAssembly.Broken(board) &&
                    WorkroomMachineAssembly.ConfigurationTier(board) == component.Tier;
            }
            var composition = WorkroomComponentParts.ReadComposition(item);
            // ReadComposition validates recipe completeness and part metadata. Require the real tier.
            if (composition != null && (WorkroomComponentParts.EffectiveTier(composition) != component.Tier ||
                composition.Any(part => part.Broken) ||
                component.Model.Gpu is { } gpu && !composition.Any(part => part.Identifier == gpu.CoreId))) return false;
            return true;
        }
        if (item.IsTag(NativeItemCodec.CompositionTag) || item.IsTag(NativeItemCodec.MachineTag)) return false;
        var part = WorkroomComponentParts.ReadPart(item);
        if (part == null) return false;
        WorkroomComponentParts.ValidatePart(new WorkroomItemCodec.Node { Identifier = item.identifier, Part = part });
        // Leaf requests still check stored intrinsic values.
        var price = MinimumLeafValue(request);
        return !part.Broken && part.Current == part.Intact && part.Intact >= price && item.unitValue >= price;
    }

    internal static double ReputationReward(StoreRequest request) =>
        FactionCommerceRules.PositiveReputation(request.factionId, IsFactionRequest(request), request.reputationReward);

    internal static void ApplyReputation(string faction, int value, bool notify, StoreRequest request)
    {
        if (!IsFactionRequest(request) || faction != FactionCommerceRules.Black)
        {
            StoreReputation.ModReputation(faction, value, notify);
            return;
        }
        // Native request calls with notify:false. Keep native talents/difficulty/cap and one application.
        StoreReputation.GetStoreReputation(faction)?.ModReputation(ReputationReward(request));
        if (RewardPatch.CheckMediatorAfterAward) AchievementTracker.Instance.CheckPerfectMediator();
    }

    [HarmonyPatch(typeof(StoreRequest), nameof(StoreRequest.DispenseReward))]
    private static class RewardPatch
    {
        // REV16 checks the cap inside the native instance method. REV13 checks at the outer call.
        internal static bool CheckMediatorAfterAward { get; private set; }
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var source = instructions.ToList();
            var result = new List<CodeInstruction>();
            var target = AccessTools.Method(typeof(StoreReputation), nameof(StoreReputation.ModReputation),
                new[] { typeof(string), typeof(int), typeof(bool) });
            var mediator = AccessTools.Method(typeof(AchievementTracker), nameof(AchievementTracker.CheckPerfectMediator));
            CheckMediatorAfterAward = PatchProcessor.GetOriginalInstructions(target).Any(call => call.Calls(mediator));
            var sites = 0;
            foreach (var instruction in source.Select(op => new CodeInstruction(op)))
            {
                if (instruction.Calls(target))
                {
                    result.Add(new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(instruction));
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = AccessTools.Method(typeof(MarketPartRequests), nameof(ApplyReputation));
                    sites++;
                }
                result.Add(instruction);
            }
            if (sites != 1) return PatchCompatibility.Keep(source, "request reputation");
            return result;
        }
    }
    [HarmonyPatch(typeof(StoreRequest), nameof(StoreRequest.StartDay))]
    private static class PublishPatch
    { private static void Postfix() => Publish(); }

    [HarmonyPatch(typeof(StoreRequest), nameof(StoreRequest.CanThisItemFillRequest), new[] { typeof(GameItem) })]
    private static class EligibilityPatch
    {
        // Keep all native lock checks and other protection patches; only narrow a true result.
        private static void Postfix(StoreRequest __instance, GameItem __0, ref bool __result)
        { if (__result && IsOurs(__instance)) __result = Eligible(__instance, __0); }
    }

    [HarmonyPatch(typeof(StoreRequest), nameof(StoreRequest.CanFillRequest))]
    private static class AvailabilityPatch
    {
        private static bool Prefix(StoreRequest __instance, ref bool __result)
        {
            if (!IsOurs(__instance) || Valid(__instance)) return true;
            __result = false; return false;
        }
    }

    [HarmonyPatch(typeof(StoreRequestElement), nameof(StoreRequestElement.Init), new[] { typeof(StoreRequest) })]
    private static class RowPatch
    {
        private static void Postfix(StoreRequestElement __instance, StoreRequest __0)
        {
            if (!IsOurs(__0)) return;
            __instance.title.text = LanguageText.Get("market.part_request.title");
            __instance.description.text = LanguageText.Get("market.part_request.description");
            if (IsFactionRequest(__0))
            {
                __instance.requester.text = LocHelper.GetLocalizedMechanic("mech_request_from", Requester(__0.factionId));
                __instance.requestedItem.text = __0.requiredItemCount + " " + DisplayItemName(__0);
                __instance.reward.text = __0.creditReward == 0 ? "" :
                    LocHelper.GetLocalizedMechanic("mech_request_reward_credits", __0.creditReward);
                if (__0.reputationReward != 0)
                    __instance.reward.text += LocHelper.GetLocalizedMechanic("mech_request_reward_rep",
                        ReputationReward(__0).ToString("0.##", CultureInfo.CurrentCulture), __0.GetFactionDisplayName());
            }
            if (Interrupted(__0))
                __instance.description.text += "\n" + LanguageText.Get("market.part_request.blocked");
        }
    }

    internal static string DisplayItemName(StoreRequest request) =>
        ComponentCatalog.Find(request.requiredItem) != null || ItemIds.Contains(request.requiredItem)
            ? ItemName(request.requiredItem) : request.requestedItem;

    [HarmonyPatch(typeof(StoreRequest), nameof(StoreRequest.FillRequest))]
    private static class DeliveryPatch
    {
        private static bool Prefix(StoreRequest __instance)
        {
            if (!IsOurs(__instance)) return true;
            // Recheck at the click, not just when the row was rendered. Single-item requests
            // avoid native partial multi-item destruction when stock becomes insufficient.
            if (!Valid(__instance) || !__instance.CanFillRequest()) return false;
            __instance.sourceEventId = AttemptMarker;
            return true;
        }
        // Deliberately no catch/finalizer that retries or turns a native failure into success.
        // The attempt remains blocked even if another mod interrupts destruction/reward.
    }
}
