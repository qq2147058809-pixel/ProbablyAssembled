using System;
using System.Collections.Generic;
using System.Linq;
using PCExpansion.Logic.Npc;

namespace PCExpansion;

// Native pools still decide faction frequency; this module only adds approved roles.
internal static class FactionCommerce
{
    private const string SignDayKey = "pcrepair.computer_sign.open_day";

    internal static void RecordOpening(PlayerStore store)
    {
        var day = StoreStation.GetDayCounter().ToString(System.Globalization.CultureInfo.InvariantCulture);
        store.modData ??= new Dictionary<string, string>();
        if (store.modData.TryGetValue(SignDayKey, out var prior) && (prior == day || prior == "-" + day)) return;
        store.modData[SignDayKey] = ShowcaseHelper.IsShowcaseContainItemById(NpcItemDefinitions.ComputerSignId) ? day : "-" + day;
    }

    internal static bool SignDisplayed(PlayerStore store, int day) =>
        store.modData != null && store.modData.TryGetValue(SignDayKey, out var recorded) &&
        recorded == day.ToString(System.Globalization.CultureInfo.InvariantCulture);

    internal static string Portrait(string faction) => faction switch
    {
        FactionCommerceRules.Upper => SpriteDict.GetRandomUpperSpriteName(),
        FactionCommerceRules.Black => SpriteDict.GetRandomShadySpriteName(),
        _ => SpriteDict.GetRandomLowerLevelSpriteName()
    };

    internal static int PickTier(string faction)
    {
        var day = StoreStation.GetDayCounter();
        return FactionCommerceRules.PickTier(faction, day,
            RNG.GetRandomInt(0, FactionCommerceRules.TotalWeight(faction, day) - 1));
    }

    internal static void Register(RandomClientPool pool, Func<StoreClient> factory, string reference)
    {
        var day = StoreStation.GetDayCounter();
        var enabled = SignDisplayed(PlayerStore.Instance, day) && FactionCommerceRules.Available(pool.factionId, day);
        var existing = pool.entries.FirstOrDefault(entry => entry.create == factory);
        if (!enabled)
        {
            if (existing != null) pool.entries.Remove(existing);
            return;
        }
        if (existing != null) return;
        var weights = new int[3];
        var found = false;
        foreach (var entry in pool.entries)
        {
            if (entry.create?.Method.Name != reference) continue;
            if (entry.tierWeights == null || entry.tierWeights.Length != 3)
                throw new InvalidOperationException("随机来客的原生权重阶段不符。");
            for (var i = 0; i < 3; i++) weights[i] = checked(weights[i] + entry.tierWeights[i]);
            found = true;
        }
        if (!found) throw new InvalidOperationException("随机来客缺少原生权重参照。");
        pool.Add(factory, weights[0], weights[1], weights[2]);
    }

    internal static string MarketFaction(int day)
    {
        // Same faction chances and ordering as native customer selection, limited to our three factions.
        foreach (var pool in new[] { StoreClientList.blackMarketPool, StoreClientList.upperLevelPool })
            if (FactionCommerceRules.Available(pool.factionId, day) && pool.RollChance()) return pool.factionId;
        return FactionCommerceRules.Lower;
    }
}
