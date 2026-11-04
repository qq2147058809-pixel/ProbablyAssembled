using System;
using System.Collections.Generic;
using HarmonyLib;
namespace PCExpansion;

internal static class MarketEventCatalog
{
    internal const string AiId = "pcrepair.ai_demand_surge";
    internal const string CryptoId = "pcrepair.crypto_boom";
    internal const int BonusPercent = MarketPricing.BonusPercent;
    private const int PoolWeight = 15;
    private static readonly System.Func<StoreEvent> aiFactory = (System.Func<StoreEvent>)(Func<StoreEvent>)CreateAi;
    private static readonly System.Func<StoreEvent> cryptoFactory = (System.Func<StoreEvent>)(Func<StoreEvent>)CreateCrypto;

    internal static StoreEventManager? Manager
    {
        get
        {
            var station = StoreStation.Instance;
            return station == null ? null : station.storeEventManager;
        }
    }

    internal static void Register(StoreEventManager manager)
    {
        var pool = StoreEventManager.normalEventBlueprints;
        if (pool == null) return;
        if (!Contains(pool, AiId)) pool.Add(new StoreEventBlueprint(aiFactory, PoolWeight, AiId));
        if (!Contains(pool, CryptoId)) pool.Add(new StoreEventBlueprint(cryptoFactory, PoolWeight, CryptoId));
    }

    private static bool Contains(System.Collections.Generic.List<StoreEventBlueprint> pool, string id)
    {
        foreach (var blueprint in pool)
            if (blueprint != null && Core.Clean(blueprint.identifier) == id) return true;
        return false;
    }

    internal static StoreEvent CreateAi() => Create(AiId, CryptoId,
        "event.ai.name", "event.ai.news", "event.ai.description");

    internal static StoreEvent CreateCrypto() => Create(CryptoId, AiId,
        "event.crypto.name", "event.crypto.news", "event.crypto.description");

    private static StoreEvent Create(string id, string incompatibleId,
        string nameKey, string newsKey, string descriptionKey)
    {
        var result = new StoreEvent
        {
            identifier = id,
            newsName = LanguageText.Get(newsKey),
            displayName = LanguageText.Get(nameKey),
            newsDescription = LanguageText.Get(descriptionKey),
            duration = 5,
            importance = 4,
            isDurationVisible = true,
        };
        result.InitNormalEvent();
        result.imcompatibleEvents.Add(incompatibleId);
        return result;
    }

    internal static string? PresentationKey(string id) => Core.Clean(id) switch
    {
        AiId => "event.ai.",
        CryptoId => "event.crypto.",
        _ => null
    };

    internal static MarketPricing.Conditions ReadConditions(bool includeMaterial)
    {
        var manager = Manager;
        if (manager == null) return new MarketPricing.Conditions(false, false, 0);
        var ai = manager.IsEventActive(AiId);
        var crypto = manager.IsEventActive(CryptoId);
        var percent = 0;
        if (includeMaterial && (ai || crypto))
            foreach (var storeEvent in manager.GetActiveEvents())
            {
                if (storeEvent == null || Core.Clean(storeEvent.identifier) == AiId ||
                    Core.Clean(storeEvent.identifier) == CryptoId) continue;
                foreach (var data in storeEvent.negociationDatas)
                    if (data != null && Core.Clean(data.itemType) == "MATERIAL")
                        percent = checked(percent + data.value);
            }
        return new MarketPricing.Conditions(ai, crypto, percent);
    }

    // Each game/UI callback owns its diagnostic; no timed revival or session
    // state is attached to the game's permanent blueprint factories.
    internal static void Report(Exception error)
    {
        try { Core.Log?.Warning("电脑行情事件处理失败：" + error.Message); }
        catch { }
    }

    [HarmonyPatch(typeof(StoreEventManager), nameof(StoreEventManager.QueueEvent), new Type[] { })]
    internal static class RegistrationPatch
    {
        [HarmonyPriority(Priority.First)]
        private static void Prefix(StoreEventManager __instance)
        {
            try { Register(__instance); }
            catch (Exception ex) { Report(ex); }
        }
    }

    [HarmonyPatch(typeof(StoreEventManager), MethodType.Constructor, new Type[] { })]
    internal static class ConstructorPatch
    {
        private static void Postfix(StoreEventManager __instance)
        {
            try { Register(__instance); }
            catch (Exception ex) { Report(ex); }
        }
    }

}
