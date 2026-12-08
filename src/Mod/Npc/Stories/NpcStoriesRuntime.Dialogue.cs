using System;
using HarmonyLib;
namespace PCExpansion;
internal sealed partial class NpcStoriesRuntime
{
    private bool CoreBusy(bool luoxi) => luoxi
        ? driver.LuoxiStory.Active || driver.LuoxiStory.Phase == "new" && owner != null && LuoxiEligible(owner)
        : driver.JiangbaiStory.Active || driver.JiangbaiStory.Phase == "new" && owner != null && JiangbaiEligible(owner);

    private void Attach(ref Dialogue dialogue)
    {
        var store = NativeGameAccess.ExistingStore; var client = store?.currentClientInstance?.GetClientBlueprint();
        if (!driver.Enabled || store == null || dialogue == null || !IsOrdinary(client, out var luoxi) || client!.mainDialogue == null ||
            dialogue.ReferenceKey() != client.mainDialogue.ReferenceKey() || !Bind(store) || driver.StoryTransfers.InProgress || CoreBusy(luoxi)) return;
        if (playback != null && playback.Client.ReferenceKey() == client.ReferenceKey() && playback.Root?.ReferenceKey() == dialogue.ReferenceKey()) return;
        Observe(store, client, luoxi);
        var visit = Visit(Data, luoxi);
        if (visit.StoryEnded) return;
        string entry = visit.Entry;
        if (entry.Length == 0)
        {
            entry = NpcSmallStoryV1Codec.Select(Data, luoxi, StoreStation.GetDayCounter(), luoxi ? driver.LuoxiStory.Phase : driver.JiangbaiStory.Phase, SecurityReached25);
            if (entry.Length == 0) { FamiliarGreeting(client, dialogue, luoxi); return; }
            Change(next =>
            {
                var v = Visit(next, luoxi); v.Entry = entry; v.Node = entry.Substring(0, 2);
                v.LastStoryDay = StoreStation.GetDayCounter();
            });
        }
        var node = Visit(Data, luoxi).Node;
        if (node is "L2" or "J2" or "L4" && Data.Nodes[node].Status != "new") entry = NpcSmallStoryV1Codec.Resume(Data, node);
        if (entry.Length == 0) return;
        var p = new Playback { Client = client, Token = visit.Token, Node = node, Luoxi = luoxi,
            Original = dialogue, OriginalRepeat = client.repeatDialogue, Store = store.ReferenceKey(), Run = store.runID, Slot = store.saveSlotId };
        p.Root = NpcSmallStoryDialogue.Build(client, entry, (command, line) => Command(p, command, line));
        p.Root.isMainDialog = true; playback = p;
        client.mainDialogue = p.Root; dialogue = p.Root;
    }
    private void FamiliarGreeting(StoreClient client, Dialogue greeting, bool luoxi)
    {
        var node = luoxi ? "L5" : "J5";
        if (Data.Nodes[node].CompletedDay < 1 || WorkroomDriver.Current?.CollectionBusiness.IsQuestRoot(client, greeting) == true) return;
        // Only replace the greeting, preserving native introduction, stock, and trade callbacks.
        greeting.SetText(client.displayName, NpcSmallStoryDialogue.Text(node + (StoreStation.GetDayCounter() % 2 == 0 ? "-G01" : "-G02")));
    }
    private bool Current(Playback p)
    {
        var store = PlayerStore.Instance;
        return driver.Enabled && ValidateRaw() && store != null && store.ReferenceKey() == p.Store && store.runID == p.Run && store.saveSlotId == p.Slot &&
            store.isClientArrived && store.currentClientInstance?.GetClientBlueprint()?.ReferenceKey() == p.Client.ReferenceKey() &&
            ExactVisit(p.Client, p.Token) && Visit(Data, p.Luoxi).Token == p.Token && Visit(Data, p.Luoxi).Node == p.Node;
    }
    private void Command(Playback p, string command, Dialogue line)
    {
        try
        {
            if (!Current(p)) return;
            if (command.StartsWith("shown:", StringComparison.Ordinal))
            {
                p.Shown = line; p.ShownId = command.Substring(6); p.Displayed = false; p.EndId = "";
                // Keep the ordinary introduction attached before displaying. The
                // delayed action handles a still-current line; ContinuePatch proves
                // a normal advance when native continuation runs ahead of that action.
                if (NpcSmallStoryDialogue.Graph.TryGetValue(p.ShownId, out var shown) &&
                    !shown.Player && shown.Next == null && shown.Choices.Length == 0)
                    line.nextDialogue = p.Original;
                return;
            }
            if (command.StartsWith("end:", StringComparison.Ordinal))
            {
                var ui = DialogUIManager.Instance;
                if (p.Displayed && p.Shown?.ReferenceKey() == line.ReferenceKey() && ui?.ReferenceKey() == p.Ui &&
                    ui.currentDialog?.ReferenceKey() == line.ReferenceKey() && ui.NpcNative().conversationEpoch == p.Epoch)
                    p.EndId = command.Substring(4);
                return;
            }
            if (command.StartsWith("complete:", StringComparison.Ordinal))
            {
                if (p.EndId.Length == 0 || p.Finished || !NpcSmallStoryDialogue.Graph.TryGetValue(p.EndId, out var spec)) return;
                Change(next =>
                {
                    if (spec.Complete) NpcSmallStoryV1Codec.Complete(next, p.Node, StoreStation.GetDayCounter());
                    Visit(next, p.Luoxi).StoryEnded = true;
                });
                p.Finished = true;
                // Continue the original ordinary introduction to preserve the merchant's stock action.
                line.nextDialogue = p.Original;
                if (p.Original != null) { p.Client.mainDialogue = p.Original; p.Client.repeatDialogue = p.OriginalRepeat; }
                return;
            }
            if (p.Finished || driver.StoryTransfers.InProgress) return;
            var parts = command.Split(':'); if (parts.Length != 2 || parts[1] != p.Node) return;
            var node = p.Node; var status = Data.Nodes[node].Status; string result;
            switch (parts[0])
            {
                case "accept":
                    if (status == "new") Change(next => next.Nodes[node].Status = "accepted");
                    result = Data.Nodes[node].Status == "accepted" ? node + "-102" : NpcSmallStoryV1Codec.Resume(Data, node);
                    break;
                case "refuse":
                    if (status == "new") Change(next => next.Nodes[node].Status = "refused");
                    result = Data.Nodes[node].Status == "refused" ? node + "-202" : NpcSmallStoryV1Codec.Resume(Data, node);
                    break;
                case "handin": result = HandIn(node); break;
                case "claim": result = AcceptGift(); break;
                default: return;
            }
            if (result.Length == 0)
            {
                Change(next => Visit(next, p.Luoxi).StoryEnded = true);
                p.Finished = true;
                line.nextDialogue = p.Original;
                p.Client.mainDialogue = p.Original; p.Client.repeatDialogue = p.OriginalRepeat;
                return;
            }
            NpcSmallStoryDialogue.Rewrite(line, p.Client, result, (action, target) => Command(p, action, target));
            Command(p, "shown:" + result, line);
        }
        finally { WorkroomDriver.Current?.ResumeNpcObservers(); }
    }

    [HarmonyPatch(typeof(DialogUIManager), nameof(DialogUIManager.StartDialogue), new[] { typeof(Dialogue), typeof(bool) })]
    private static class StartPatch
    {
        [HarmonyPriority(Priority.Last)]
        private static void Prefix(ref Dialogue __0)
        {
            try { WorkroomDriver.Current?.NpcStories.Attach(ref __0); }
            catch (Exception ex) { Core.Log?.Error("小剧情对白附加失败，继续当前原版对白入口：" + ex); }
        }
    }
    [HarmonyPatch(typeof(DialogUIManager), "OnCurrentTextDisplayed", new Type[] { })]
    private static class DisplayedPatch
    {
        // Fast-forward can execute the end action inside this completion callback.
        // Record completion at entry, before the native skip path invokes it.
        private static void Prefix(DialogUIManager __instance)
        {
            var runtime=WorkroomDriver.Current?.NpcStories;
            var p = runtime?.playback;
            if (p != null && runtime!.Current(p) && p.Shown?.ReferenceKey() == __instance.currentDialog?.ReferenceKey())
            { p.Displayed = true; p.Epoch = __instance.NpcNative().conversationEpoch; p.Ui = __instance.ReferenceKey(); }
        }
    }
    // Native continuation can leave a fully displayed line before its delayed end
    // action runs. Commit only the observed transition to this visit's original
    // trade dialogue, never an arbitrary change of currentDialog or epoch.
    private sealed class Advance
    {
        internal Playback Playback = null!;
        internal Dialogue Line = null!, Next = null!;
        internal string Id = "";
        internal UiReference Ui;
        internal int Epoch;
    }
    [HarmonyPatch(typeof(DialogUIManager), "ContinueConversation", new Type[] { })]
    private static class ContinuePatch
    {
        private static void Prefix(DialogUIManager __instance, out Advance? __state)
        {
            __state = null;
            var runtime=WorkroomDriver.Current?.NpcStories;
            var p = runtime?.playback;
            if (p == null || p.Finished || !p.Displayed || !runtime!.Current(p) || p.Ui != __instance.ReferenceKey() ||
                p.Epoch != __instance.NpcNative().conversationEpoch || p.Shown == null || p.Original == null ||
                p.Shown.ReferenceKey() != __instance.currentDialog?.ReferenceKey() || p.Shown.nextDialogue?.ReferenceKey() != p.Original.ReferenceKey() ||
                !NpcSmallStoryDialogue.Graph.TryGetValue(p.ShownId, out var spec) ||
                spec.Player || spec.Next != null || spec.Choices.Length != 0) return;
            __state = new Advance { Playback = p, Line = p.Shown, Next = p.Original,
                Id = p.ShownId, Ui = p.Ui, Epoch = p.Epoch };
        }
        private static void Postfix(DialogUIManager __instance, Advance? __state, bool __runOriginal)
        {
            if (!__runOriginal || __state == null) return;
            var a = __state; var p = a.Playback;
            var runtime=WorkroomDriver.Current?.NpcStories;
            try
            {
                if (!ReferenceEquals(runtime?.playback, p) || p.Finished || !p.Displayed || !runtime!.Current(p) ||
                    p.Shown?.ReferenceKey() != a.Line.ReferenceKey() || p.ShownId != a.Id || p.Ui != a.Ui || p.Epoch != a.Epoch ||
                    __instance.ReferenceKey() != a.Ui || __instance.NpcNative().conversationEpoch != a.Epoch ||
                    __instance.currentDialog?.ReferenceKey() != a.Next.ReferenceKey()) return;
                p.EndId = a.Id;
                runtime!.Command(p, "complete:" + p.Node, a.Line);
            }
            catch (Exception ex)
            {
                p.Finished = true;
                p.EndId = "";
                Core.Log?.Error("小剧情继续对白后的附加处理失败，本次回调结束：" + ex);
            }
        }
    }
    [HarmonyPatch(typeof(DialogUIManager), "InterruptDialog", new Type[] { })]
    private static class InterruptPatch
    { private static void Prefix() { var p=WorkroomDriver.Current?.NpcStories.playback; if (p != null) { p.Displayed=false; p.EndId=""; } } }
}
