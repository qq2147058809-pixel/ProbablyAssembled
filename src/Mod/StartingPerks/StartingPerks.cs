using System;
using System.Collections.Generic;
using PCExpansion.Logic.StartingPerks;

namespace PCExpansion;

/// <summary>Native catalog registration and selected-perk reads; no gift/session state.</summary>
internal static class StartingPerks
{
    internal const string EfficientRecycling = StartingPerkRules.EfficientRecycling;
    internal const string ComputerApprentice = StartingPerkRules.ComputerApprentice;
    internal const string CryptoExpert = StartingPerkRules.CryptoExpert;

    internal static bool HasEfficientRecycling()
    {
        var owner = NativeGameAccess.ExistingStore;
        return owner != null && Has(owner, EfficientRecycling);
    }
    internal static bool Has(PlayerStore owner, string identifier)
    {
        if (owner.startingPerks == null) return false;
        foreach (var perk in owner.startingPerks) if (perk != null && perk.id == identifier) return true;
        return false;
    }

    internal static void Register()
    {
        var definitions = StartingPerkRules.Definitions;
        // Check every ID before any catalog mutation or construction.
        for (var i = 0; i < definitions.Count; i++)
        {
            var previous = StartingPerkList.GetModPerk(definitions[i].Id);
            if (previous != null && previous.source != StartingPerkRules.Source)
                throw new InvalidOperationException("开局特性ID已被其他模组占用：" + definitions[i].Id);
        }
        StartingMerchant.Register();
        var perks = new List<StartingPerk>();
        foreach (var definition in definitions)
        {
            var name = definition.Name;
            perks.Add(new StartingPerk {
                id = definition.Id, source = StartingPerkRules.Source, iconKey = definition.Id,
                cost = definition.Cost, maxSlot = 0, incompatiblePerks = new List<string>(),
                type = StartingPerk.StartingPerkType.POSITIVE,
                // Native getters prefer raw text; defer lookup until CSV assets are ready.
                nameProvider = () => LanguageText.Get("starting_perk." + name + ".name"),
                descriptionProvider = () => LanguageText.Get("starting_perk." + name + ".description")
            });
        }
        foreach (var perk in perks)
        {
            StartingPerkList.RegisterModPerk(perk);
            if (!ReferenceEquals(StartingPerkList.GetModPerk(perk.id), perk))
                throw new InvalidOperationException("开局特性注册回读不符：" + perk.id);
        }
    }
    internal static void Unregister()
    {
        StartingMerchant.Unregister();
        StartingPerkList.RemoveModPerks(StartingPerkRules.Source);
    }
}
