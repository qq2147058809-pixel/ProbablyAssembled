using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using HarmonyLib;
using PCExpansion.Logic.StartingPerks;
using UnityEngine;

namespace PCExpansion;

internal static class StartingMerchant
{
    internal const string Id = "pcexpansion.diy_computer_merchant";

    internal const string IconKey = "scenario_diy_computer_merchant";

    internal static bool IsSelected(PlayerStore store) => store.startScenarioId == Id;

    private static bool Owns(StartingScenario? scenario) =>
        scenario != null && scenario.source == StartingPerkRules.Source && scenario.onStart == ApplyStartingEconomy;

    internal static void Register()
    {
        var previous = StartingScenario.Get(Id);
        if (previous != null)
        {
            if (Owns(previous)) return;
            throw new InvalidOperationException("开局职业ID已被占用：" + Id);
        }

        ModHelper.AddStartingScenario(StartingPerkRules.Source, Id,
            title: () => LanguageText.Get("starting_scenario.diy_computer_merchant.name"),
            description: () => LanguageText.Get("starting_scenario.diy_computer_merchant.description"),
            startWith: new Func<string>[] {
                () => LanguageText.Get("starting_scenario.diy_computer_merchant.starting_item_1"),
                () => LanguageText.Get("starting_scenario.diy_computer_merchant.starting_item_2"),
                () => LanguageText.Get("starting_scenario.diy_computer_merchant.starting_item_3"),
                () => LanguageText.Get("starting_scenario.diy_computer_merchant.starting_item_4")
            },
            onStart: ApplyStartingEconomy,
            tag: () => LocHelper.GetLocalizedNewGame("advanced_start"),
            tagTone: StartingScenario.TagTone.Warning, skipIntro: true, comingSoon: false);
    }

    private static void ApplyStartingEconomy()
    {
        // Native scenario setup precedes the perk adjustments to cash and first rent.
        var store = PlayerStore.Instance;
        store.playerCash -= 250;
        store.startingRent += 20;
        store.rentValue = store.startingRent;
    }

    [HarmonyPatch(typeof(IconProvider), nameof(IconProvider.GetIcon), new[] { typeof(string) })]
    internal static class IconPatch
    {
        internal static void Postfix(string __0, ref Sprite __result)
        {
            if (__0 == Id) __result = ItemSprites.StartingMerchantIcon();
        }
    }

    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.HandleSkipIntro), new Type[] { })]
    internal static class SkipIntroSuppliesPatch
    {
        internal static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var start = code.FindIndex(i => i.opcode == OpCodes.Ldstr && Equals(i.operand, "magnifier")) - 2;
            var guides = code.FindIndex(i => i.opcode == OpCodes.Ldstr && Equals(i.operand, "cigarette_guide")) - 2;
            var add = AccessTools.Method(typeof(GraphUtils), nameof(GraphUtils.EmporiumTryAdd),
                new[] { typeof(GraphNodeStorage), typeof(GameItem) });
            if (start < 0 || guides - start != 27 ||
                !code[guides - 8].Calls(AccessTools.Method(typeof(PlayerStore), nameof(PlayerStore.IsJunkerStart))) ||
                code[guides - 7].operand is not Label continueWithGuides || !code[guides].labels.Contains(continueWithGuides))
                return PatchCompatibility.Keep(code, "merchant starting supplies");

            var supplies = code.GetRange(start, guides - start);
            if (!supplies.Where(i => i.opcode == OpCodes.Ldstr).Select(i => (string)i.operand)
                    .SequenceEqual(new[] { "magnifier", "labeler", "topical_bandage_item", "fanny_pack" }) ||
                supplies.Count(i => i.Calls(add)) != 4 || supplies.Any(i => i.blocks.Count != 0 || i.labels.Count != 0))
                return PatchCompatibility.Keep(code, "merchant starting supplies");

            // Join the native guide path without creating any of the four extra items.
            code.InsertRange(start, new[] {
                new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(StartingMerchant), nameof(IsSelected))),
                new CodeInstruction(OpCodes.Brtrue, continueWithGuides)
            });
            return code;
        }
    }

    internal static void Unregister()
    {
        if (Owns(StartingScenario.Get(Id)))
            ModHelper.RemoveStartingScenarios(StartingPerkRules.Source);
    }
}
