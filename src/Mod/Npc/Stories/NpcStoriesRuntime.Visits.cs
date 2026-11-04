using System;
using System.Collections.Generic;
namespace PCExpansion;
internal sealed partial class NpcStoriesRuntime
{
    private const string VisitPrefix = "PCEXPANSION_SMALL_VISIT_";
    private sealed class Binding
    {
        internal StoreClient Client = null!;
        internal string Token = "";
        internal bool Luoxi;
    }
    private Binding? binding;
    private sealed class Playback
    {
        internal StoreClient Client = null!;
        internal string Token = "", Node = "", ShownId = "", EndId = "";
        internal bool Luoxi, Displayed, Finished;
        internal int Epoch;
        internal Dialogue? Shown, Original, OriginalRepeat, Root;
        internal UiReference Store, Ui;
        internal string Run = "";
        internal int Slot;
    }
    private Playback? playback;
    private bool IsOrdinary(StoreClient? client, out bool luoxi)
    {
        luoxi = AssemblerClients.IsPhoneAssembler(client);
        return client != null && (luoxi || SecurityMerchantClients.IsMerchant(client)) &&
            !LuoxiStoryRuntime.IsStory(client) && !JiangbaiStoryRuntime.IsStory(client) && !ServerOrdersRuntime.IsDelivery(client);
    }
    private NpcSmallStoryV1Codec.Visit Visit(NpcSmallStoryV1Codec.Document d, bool luoxi) => luoxi ? d.Luoxi : d.Jiangbai;
    private string[] Tags(StoreClient client)
    {
        var tags = new List<string>();
        if (client.tag != null) foreach (var rawTag in client.tag)
        { var tag = Core.Clean(rawTag); if (tag.StartsWith(VisitPrefix, StringComparison.Ordinal)) tags.Add(tag); }
        return tags.ToArray();
    }
    private bool ExactVisit(StoreClient client, string token)
    { var tags = Tags(client); return tags.Length == 1 && tags[0] == VisitPrefix + token; }

    private void ObserveVisits(PlayerStore store)
    {
        if (!Bind(store) || !ValidateRaw()) return;
        ResolveBinding();
        if (binding != null) return;
        FinishDeparted(store,true); FinishDeparted(store,false);
        var current=store.isClientArrived ? store.currentClientInstance?.GetClientBlueprint() : null;
        if (IsOrdinary(current,out var luoxi)) Observe(store,current!,luoxi);
    }
    private void FinishDeparted(PlayerStore store, bool luoxi)
    {
        var v = Visit(Data, luoxi);
        if (v.Token.Length == 0) return;
        var current = store.currentClientInstance?.GetClientBlueprint();
        if (current != null && ExactVisit(current, v.Token)) return;
        var queue = store.storeClientManager?.clientStack;
        if (queue != null) foreach (var queued in queue) if (queued != null && ExactVisit(queued, v.Token)) return;
        Change(next =>
        {
            var visit = Visit(next, luoxi); visit.FinishedOnce = true;
            visit.Token = visit.Node = visit.Entry = ""; visit.StoryEnded = false;
        });
        if (playback?.Luoxi == luoxi) playback = null;
    }
    private void Observe(PlayerStore store, StoreClient client, bool luoxi)
    {
        var day = StoreStation.GetDayCounter(); if (day < 1) return;
        var v = Visit(Data, luoxi); var tags = Tags(client);
        if (v.Token.Length != 0)
        {
            if (!ExactVisit(client, v.Token)) throw new InvalidOperationException("小剧情当前访客与访问凭据不符。");
            return;
        }
        if (tags.Length != 0) throw new InvalidOperationException("小剧情访客存在未匹配的访问标签。");
        var token = Guid.NewGuid().ToString("N");
        // A tag is only an identity marker, never a command. Publish its receipt first.
        binding = new Binding { Client = client, Token = token, Luoxi = luoxi };
        try { Change(next =>
        {
            var visit = Visit(next, luoxi); visit.Token = token; visit.Day = day;
            visit.TurnoverAtArrival = LuoxiTurnover;
            visit.Node = visit.Entry = ""; visit.StoryEnded = false;
        }); }
        finally { ResolveBinding(); }
        if (binding != null) throw new InvalidOperationException("小剧情访问标签等待确认。");
    }
    private void ResolveBinding()
    {
        var pending = binding;
        if (pending == null || !Ready) return;
        var v = Visit(Data, pending.Luoxi);
        if (v.Token.Length == 0) { binding = null; return; } // Publication did not apply; no native tag was changed.
        if (v.Token != pending.Token || owner?.currentClientInstance?.GetClientBlueprint()?.ReferenceKey() != pending.Client.ReferenceKey())
            throw new InvalidOperationException("小剧情访问绑定期间访客变化，保留凭据。");
        var tags = Tags(pending.Client);
        if (tags.Length == 0)
        {
            try { pending.Client.AddTag(VisitPrefix + pending.Token); }
            catch { if (!ExactVisit(pending.Client, pending.Token)) throw; }
        }
        if (!ExactVisit(pending.Client, pending.Token)) throw new InvalidOperationException("小剧情访客标签冲突。");
        binding = null;
    }
}
