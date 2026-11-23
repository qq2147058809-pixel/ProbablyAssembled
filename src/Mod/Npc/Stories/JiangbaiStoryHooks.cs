using System;
using HarmonyLib;
namespace PCExpansion;

/// <summary>Native routing captures the original runtime for retained dialogue/end witnesses.</summary>
internal static class JiangbaiStoryHooks
{
    internal sealed class EndReceipt
    {
        internal readonly JiangbaiStoryRuntime Runtime;
        internal readonly Dialogue Line;
        internal readonly UiReference Ui;
        internal readonly int Epoch;
        internal EndReceipt(JiangbaiStoryRuntime runtime,Dialogue line,UiReference ui,int epoch)
        { Runtime=runtime; Line=line; Ui=ui; Epoch=epoch; }
    }
    internal static StoreClient CreateClient(JiangbaiStoryRuntime? runtime)
    {
        var client=StoreClientList.CreateScavGeneral() ?? throw new InvalidOperationException("江白剧情模板不可用。");
        var portrait=SpriteDict.Instance?.GetSprite("wanted3");
        if (portrait!=null) ItemSprites.SetPortraitReference(SecurityMerchantClients.SpriteKey,portrait);
        client.identifier=JiangbaiStoryRuntime.Id; client.AddTag(JiangbaiStoryRuntime.StoryTag);
        client.displayName=LanguageText.Get("security.merchant.name"); client.realName=client.displayName;
        client.spriteName=SecurityMerchantClients.SpriteKey; client.clientFaction=StoreClient.FACTION_SECURITY;
        client.AddBasicDialog(); client.isIntroduced=false;
        if (runtime!=null) runtime.ConfigureCreatedClient(client);
        else {
            var first=new Dialogue().SetText(client.displayName,JiangbaiStoryRuntime.Text("recovery"));
            first.isMainDialog=true; client.mainDialogue=first; client.repeatDialogue=first; client.isMainDialogueStarted=false;
        }
        return client;
    }
    [HarmonyPatch(typeof(StoreClientListDict), nameof(StoreClientListDict.CreateStoreClient), new[] { typeof(string) })]
    internal static class RestorePatch
    {
        private static bool Prefix(string identifier,ref StoreClient __result)
        {
            if (Core.Clean(identifier)!=JiangbaiStoryRuntime.Id) return true;
            __result=CreateClient(WorkroomDriver.Current?.JiangbaiStory); return false;
        }
    }
    [HarmonyPatch(typeof(StoreUIManager), nameof(StoreUIManager.OnNextClientArrived), new Type[] { })]
    internal static class ArrivalPatch
    {
        private static void Postfix()
        {
            var runtime=WorkroomDriver.Current?.JiangbaiStory; var store=PlayerStore.Instance;
            if (store!=null) runtime?.OnArrival(store);
        }
    }
    [HarmonyPatch(typeof(DialogUIManager), "OnCurrentTextDisplayed", new Type[] { })]
    internal static class DisplayedPatch
    { private static void Prefix(DialogUIManager __instance) => WorkroomDriver.Current?.JiangbaiStory.TextDisplayed(__instance); }
    [HarmonyPatch(typeof(DialogUIManager), "EndConversation", new Type[] { })]
    internal static class EndConversationPatch
    {
        private static void Prefix(DialogUIManager __instance,out EndReceipt? __state)
        { __state=WorkroomDriver.Current?.JiangbaiStory.BeginEnd(__instance); }
        private static void Postfix(DialogUIManager __instance,EndReceipt? __state,bool __runOriginal)
        { if (__state!=null) __state.Runtime.Ended(__instance,__state,__runOriginal); }
    }
    // Continue clears currentDialog before entering EndConversation. Capture
    // the displayed terminal here so the original delayed action can use its
    // real completion receipt after the native body has advanced the epoch.
    [HarmonyPatch(typeof(DialogUIManager), "ContinueConversation", new Type[] { })]
    internal static class ContinueConversationPatch
    {
        private static void Prefix(DialogUIManager __instance,out EndReceipt? __state)
        { __state=__instance.currentDialog!=null ? WorkroomDriver.Current?.JiangbaiStory.BeginEnd(__instance) : null; }
        private static void Postfix(DialogUIManager __instance,EndReceipt? __state,bool __runOriginal)
        { if (__state!=null) __state.Runtime.Ended(__instance,__state,__runOriginal); }
    }
    [HarmonyPatch(typeof(DialogUIManager), "InterruptDialog", new Type[] { })]
    internal static class InterruptPatch
    { private static void Prefix(DialogUIManager __instance) => WorkroomDriver.Current?.JiangbaiStory.Interrupted(__instance); }
    [HarmonyPatch(typeof(LocHelper), nameof(LocHelper.GetLocalizedClientName), new[] { typeof(string) })]
    internal static class NamePatch
    {
        private static bool Prefix(string key,ref string __result)
        { if (Core.Clean(key)!=JiangbaiStoryRuntime.Id) return true; __result=LanguageText.Get("security.merchant.name"); return false; }
    }
}
