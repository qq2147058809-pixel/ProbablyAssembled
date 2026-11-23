using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using PCExpansion.FormalR02;

namespace PCExpansion;

/// <summary>A one-time day-12 tutorial. Deferred gifts use existing ordinary visits only.</summary>
internal sealed class LuoxiMiningIntroduction
{
    internal const string Id = "pcrepair.luoxi_mining_intro";
    internal const string SaveKey = "pcrepair.luoxi.mining-intro.v1";
    internal const string ItemId = "pcrepair.mining_case_t1";
    private const string VisitTag = "PCREPAIR_LUOXI_MINING_VISIT_";
    private const string TeachingTag = "PCREPAIR_LUOXI_MINING_TEACHING";
    private readonly WorkroomDriver driver;
    internal LuoxiMiningIntroduction(WorkroomDriver driver) { this.driver = driver; }

    internal sealed class Document
    {
        public int Version { get; set; } = 1;
        public string Run { get; set; } = "";
        public int Slot { get; set; }
        public string Visit { get; set; } = "";
        public bool Arrived { get; set; }
        public bool Delivered { get; set; }
        public string Attempt { get; set; } = "";
        public WorkroomItemCodec.Snapshot? Gift { get; set; }
    }

    internal static bool IsVisit(StoreClient? client) => client != null &&
        (Core.Clean(client.identifier) == Id || client.IsTag(TeachingTag));

    private bool Ready(PlayerStore store) => driver.Enabled && ReferenceEquals(WorkroomDriver.Current, driver) &&
        ReferenceEquals(NativeGameAccess.ExistingStore, store) && driver.Storage.SessionMatches(store) &&
        driver.Storage.State.Ready;

    internal static Document? Read(PlayerStore store)
    {
        if (store.modData == null || !store.modData.TryGetValue(SaveKey, out var raw)) return null;
        var json = StoredJson.Parse(raw);
        var fields = new[] { "Version", "Run", "Slot", "Visit", "Arrived", "Delivered", "Attempt", "Gift" };
        if (json.Type != JTokenType.Object || json.Properties().Count() != fields.Length ||
            fields.Any(field => json.Properties().Count(property => property.Name == field) != 1))
            throw new InvalidOperationException("洛夕挖矿介绍记录字段无效。");
        var value = WorkroomJson.Deserialize<Document>(raw, WorkroomStorageState.JsonOptions)
            ?? throw new InvalidOperationException("洛夕挖矿介绍记录为空。");
        value.Slot = store.saveSlotId;
        Validate(value, store);
        return value;
    }

    private static void Validate(Document value, PlayerStore store)
    {
        if (value.Version != 1 || value.Run != store.runID || value.Slot != store.saveSlotId ||
            !Guid.TryParseExact(value.Visit, "N", out _) || value.Attempt == null ||
            value.Attempt.Length != 0 && !Guid.TryParseExact(value.Attempt, "N", out _) ||
            value.Delivered && (!value.Arrived || value.Attempt.Length == 0 || value.Gift != null) ||
            !value.Arrived && (value.Attempt.Length != 0 || value.Gift != null))
            throw new InvalidOperationException("洛夕挖矿介绍记录会话或状态无效。");
        if (value.Gift == null) return;
        WorkroomItemCodec.Validate(value.Gift);
        if (value.Gift.Identifier != ItemId || value.Gift.Count != 1)
            throw new InvalidOperationException("洛夕挖矿赠品型号无效。");
    }

    private void Write(PlayerStore store, Document value)
    {
        if (!Ready(store)) throw new InvalidOperationException("洛夕挖矿介绍原会话已变化。");
        Validate(value, store);
        store.modData ??= new Dictionary<string, string>();
        store.modData[SaveKey] = WorkroomJson.Serialize(value, WorkroomStorageState.JsonOptions);
    }

    internal void OnOpenDay(PlayerStore store)
    {
        if (!Ready(store) || StoreStation.GetDayCounter() != 12) return;
        var manager = store.storeClientManager;
        if (manager?.clientStack == null) return;
        var value = Read(store);
        if (value == null)
        {
            value = new Document { Run = store.runID, Slot = store.saveSlotId, Visit = Guid.NewGuid().ToString("N") };
            Write(store, value);
        }
        if (value.Arrived || value.Delivered) return;
        NpcVisitIdentity.RemoveDuplicateQueued(store, value.Visit, VisitTag, IsVisit);
        if (NpcVisitIdentity.Exists(store, value.Visit, VisitTag, IsVisit)) return;
        var client = CreateClient();
        client.AddTag(VisitTag + value.Visit);
        manager.AddNextClient(client);
        if (!Ready(store) || !NpcVisitIdentity.Exists(store, value.Visit, VisitTag, IsVisit))
            throw new InvalidOperationException("洛夕教学来访尚未确认入队，保留原访问凭据。");
    }

    internal static StoreClient CreateClient()
    {
        var client = AssemblerClients.CreatePhoneAssembler();
        client.identifier = Id;
        client.AddTag(TeachingTag);
        ConfigureVisitor(client);
        return client;
    }

    private static void ConfigureVisitor(StoreClient client)
    {
        client.clientIntent = StoreClient.ClientIntent.DIALOGUE;
        client.SetBudget(0); client.OverrideBudget(0); client.clientCash = 0;
        client.isMultiBuyDisabled = true;
        var root = new Dialogue().SetText(client.displayName, LanguageText.Get("luoxi.mining_intro.line1"));
        root.isMainDialog = true;
        client.mainDialogue = client.repeatDialogue = root;
    }

    // Called before ordinary stock, both on arrival and on restoration.
    internal bool PrepareVisitor(PlayerStore store, StoreClient client)
    {
        if (!Ready(store)) return IsVisit(client);
        var value = Read(store);
        if (!IsVisit(client))
        {
            if (value == null || !value.Arrived || value.Delivered ||
                !AssemblerClients.IsPhoneAssembler(client) || LuoxiStoryRuntime.IsStory(client) ||
                ServerOrdersRuntime.IsDelivery(client)) return false;
            client.AddTag(TeachingTag);
            client.AddTag(VisitTag + Guid.NewGuid().ToString("N"));
        }
        if (value == null) throw new InvalidOperationException("洛夕教学访客缺少存档凭据。");
        if (!value.Arrived && Core.Clean(client.identifier) == Id)
        {
            // Native reconstruction may build the blueprint before restoring its tags.
            if (!client.tag.Any(tag => Core.Clean(tag).StartsWith(VisitTag, StringComparison.Ordinal)))
                client.AddTag(VisitTag + value.Visit);
            if (!NpcVisitIdentity.HasExact(client, value.Visit, VisitTag, IsVisit))
                throw new InvalidOperationException("洛夕教学访问凭据冲突。");
            value.Arrived = true;
            Write(store, value);
        }
        ConfigureVisitor(client);
        return true;
    }

    private static string Token(StoreClient client)
    {
        var tags = client.tag.Where(tag => Core.Clean(tag).StartsWith(VisitTag, StringComparison.Ordinal)).ToArray();
        if (tags.Length != 1) throw new InvalidOperationException("洛夕教学访问身份不唯一。");
        return Core.Clean(tags[0]).Substring(VisitTag.Length);
    }

    internal void Attach(ref Dialogue root)
    {
        var store = NativeGameAccess.ExistingStore;
        var client = store?.currentClientInstance?.GetClientBlueprint();
        if (store == null || client == null || !IsVisit(client) || !Ready(store) ||
            root == null || client.mainDialogue == null || root.ReferenceKey() != client.mainDialogue.ReferenceKey()) return;
        var value = Read(store) ?? throw new InvalidOperationException("洛夕教学记录缺失。");
        var token = Token(client);
        var epoch = driver.Storage.State.Epoch;
        var run = store.runID; var slot = store.saveSlotId;
        var lines = new[] {
            LanguageText.Get("luoxi.mining_intro.line1"), LanguageText.Get("luoxi.mining_intro.line2"),
            LanguageText.Get("luoxi.mining_intro.line3"), LanguageText.Get("luoxi.mining_intro.line4"),
            LanguageText.Get("luoxi.mining_intro.line5"), LanguageText.Get("luoxi.mining_intro.line6"),
            LanguageText.Get("luoxi.mining_intro.line7") };
        Dialogue? first = null, last = null;
        foreach (var text in lines)
        {
            var line = new Dialogue().SetText(client.displayName, text);
            if (first == null) first = line; else last!.SetNextDialogue(line);
            last = line;
        }
        first!.isMainDialog = true;
        last!.SetEndAction((Action)(() => Complete(store, client, token, run, slot, epoch)));
        client.mainDialogue = client.repeatDialogue = root = first;
    }

    internal void Complete(PlayerStore store, StoreClient client, string token, string run, int slot, long epoch)
    {
        // The native dialogue can outlive the visit or save which created it.
        if (!Ready(store) || store.runID != run || store.saveSlotId != slot || driver.Storage.State.Epoch != epoch ||
            store.currentClientInstance?.GetClientBlueprint()?.ReferenceKey() != client.ReferenceKey() ||
            !store.isClientArrived || !NpcVisitIdentity.HasExact(client, token, VisitTag, IsVisit)) return;
        var value = Read(store) ?? throw new InvalidOperationException("洛夕教学记录缺失。");
        if (value.Delivered || value.Attempt == token) return;
        if (driver.StoryTransfers.Pending)
        {
            driver.Storage.NotifyText(LanguageText.Get("luoxi.transfer.busy"));
            return;
        }
        value.Attempt = token;
        Write(store, value);
        if (value.Gift == null)
        {
            value.Gift = LuoxiStoryGoods.Create(ItemId, false);
            Write(store, value);
        }
        // The shared transfer owns native Accept/read-back/rollback and the save barrier.
        // An ordinary full desk leaves no live ticket and preserves this same snapshot.
        var delivered = driver.StoryTransfers.TryGrantStoryBatch(new[] { value.Gift }, () =>
        {
            if (!Ready(store) || store.runID != run || store.saveSlotId != slot || driver.Storage.State.Epoch != epoch)
                throw new InvalidOperationException("洛夕赠品提交时原会话已变化。");
            value.Delivered = true; value.Gift = null;
            Write(store, value);
        }, out var reason);
        if (delivered || !driver.StoryTransfers.Pending)
            DialogUIManager.Instance?.CurrentClientLeave(.5f);
        else driver.Storage.NotifyText(reason);
    }

    internal bool BeforeSave()
    {
        var store = NativeGameAccess.ExistingStore;
        if (store != null && Ready(store)) Read(store);
        return true;
    }

    [HarmonyPatch(typeof(StoreClientListDict), nameof(StoreClientListDict.CreateStoreClient), new[] { typeof(string) })]
    private static class FactoryPatch
    {
        private static bool Prefix(string identifier, ref StoreClient __result)
        {
            if (Core.Clean(identifier) != Id) return true;
            __result = CreateClient(); return false;
        }
    }

    [HarmonyPatch(typeof(DialogUIManager), nameof(DialogUIManager.StartDialogue), new[] { typeof(Dialogue), typeof(bool) })]
    private static class DialoguePatch
    {
        [HarmonyPriority(Priority.First)]
        private static void Prefix(ref Dialogue __0)
        {
            try { WorkroomDriver.Current?.LuoxiMining.Attach(ref __0); }
            catch (Exception ex) { Core.Log?.Error("洛夕挖矿教学对白附加失败，继续当前原版对白入口：" + ex); }
        }
    }
}
