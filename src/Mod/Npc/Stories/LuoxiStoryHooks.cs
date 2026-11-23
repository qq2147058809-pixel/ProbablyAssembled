using System;
using HarmonyLib;
namespace PCExpansion;

/// <summary>Stateless native entry points; retained delegates belong to the original runtime.</summary>
internal static class LuoxiStoryHooks
{
    internal static StoreClient CreateClient(LuoxiStoryRuntime? runtime)
    {
        var client=AssemblerClients.CreatePhoneAssembler();
        client.identifier=LuoxiStoryRuntime.Id;
        client.AddTag(LuoxiStoryRuntime.StoryTag);
        if (runtime!=null) runtime.ConfigureCreatedClient(client);
        else {
            var first=new Dialogue().SetText(client.displayName,LanguageText.Get("luoxi.story.recovery"));
            first.isMainDialog=true; client.mainDialogue=first; client.repeatDialogue=first; client.isMainDialogueStarted=false;
        }
        return client;
    }
    [HarmonyPatch(typeof(StoreClientListDict), nameof(StoreClientListDict.CreateStoreClient), new[] { typeof(string) })]
    internal static class RestorePatch
    {
        private static bool Prefix(string identifier, ref StoreClient __result)
        {
            if(Core.Clean(identifier)!=LuoxiStoryRuntime.Id) return true;
            __result=CreateClient(WorkroomDriver.Current?.LuoxiStory); return false;
        }
    }
    [HarmonyPatch(typeof(GameItem), nameof(GameItem.GetNegociatedValue), new Type[] { })]
    internal static class DiscountPatch
    {
        private static void Prefix(GameItem __instance)
        {
            {
                var runtime=WorkroomDriver.Current?.LuoxiStory;
                var client=NativeGameAccess.ExistingStore?.currentClientInstance?.GetClientBlueprint();
                if(runtime?.Unlocked!=true || !AssemblerClients.IsPhoneAssembler(client) ||
                    GeneralHelper.IsItemOwned(__instance)) return;
                runtime.ApplyDiscount(client!);
                var discount=__instance.FindItemFeatureByID("discount");
                if(discount==null) __instance.AddItemFeature(ItemFeatureList.Discount(-10));
                else discount.SetValueModifier(-10);
                // Setter/add callbacks can be patched; a purchase must never
                // carry on with a missing or replaced discount feature.
                var applied = __instance.FindItemFeatureByID("discount");
                if (applied == null || applied.isDisabled || applied.GetCurrentValueMod() != -10)
                    throw new InvalidOperationException("洛夕物品折扣回读不一致，停止计价。");
            }
        }
    }
}
