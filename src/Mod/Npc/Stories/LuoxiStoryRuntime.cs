using System;
using System.Collections.Generic;
using System.Linq;
using PCExpansion.Logic.Npc;
namespace PCExpansion;

/// <summary>One custody node, independent of the phone card and its cooldown.</summary>
internal sealed class LuoxiStoryRuntime
{
    internal const string Id = "pcrepair.luoxi_story";
    internal const string StoryTag = "PCREPAIR_LUOXI_STORY";
    private const string VisitPrefix = "PCREPAIR_LUOXI_STORY_VISIT_";
    private readonly WorkroomDriver driver;
    private PlayerStore? owner;
    private string? run, raw, error;
    private bool present, publishing, returnRewardDue;
    private int slot, openedDay = -1;
    private long warningAt;
    private Dialogue? responseTarget;
    private LuoxiStoryV1Codec.Document? document;
    internal bool Ready
    { get { try { return document != null && error == null && !publishing && SameOwner(); } catch { return false; } } }
    internal bool Unlocked => Ready && document!.Phase == "success";
    internal string Phase => Ready ? document!.Phase : "";
    internal bool Active => Ready && (document!.Visit.Length != 0 || document.Phase is "delivery_pending" or "holding" or "first" or "grace" or "final");
    internal static bool IsStory(StoreClient? client) => client != null && (client.IsTag(StoryTag) || Core.Clean(client.identifier) == Id);
    internal static string Text(string key, params object[] args) => LanguageText.Get("luoxi.story." + key, args);

    internal LuoxiStoryRuntime(WorkroomDriver driver) { this.driver=driver; }

    internal void SessionReady(PlayerStore store)
    {
        if (!ReferenceEquals(WorkroomDriver.Current,driver) || !driver.Storage.SessionMatches(store))
            throw new InvalidOperationException("洛夕剧情须等待原Driver库存会话接入。");
        if (owner != null) {
            if (!ReferenceEquals(owner,store) || run!=store.runID || slot!=store.saveSlotId)
                throw new InvalidOperationException("原洛夕剧情会话尚未退役。");
            return;
        }
        var exists=store.modData!=null && store.modData.ContainsKey(LuoxiStoryV1Codec.SaveKey);
        var encoded=exists ? store.modData![LuoxiStoryV1Codec.SaveKey] : null;
        var next=exists ? LuoxiStoryV1Codec.Parse(encoded!,store.runID,store.saveSlotId) :
            LuoxiStoryV1Codec.New(store.runID,store.saveSlotId);
        owner=store; run=store.runID; slot=store.saveSlotId; raw=encoded; present=exists; document=next;
        if (!exists) Publish(next);
        openedDay=-1;
        AfterLoad(store);
    }

    private bool Bind(PlayerStore store) => SameOwner() && ReferenceEquals(owner,store) && document!=null;
    internal void WorldChanged(PlayerStore store) => Update(store);
    internal void Update(PlayerStore store)
    {
        try {
            if (!Bind(store) || publishing || !ValidateRaw() || driver.StoryTransfers.Pending) return;
            GiveReturnReward();
            if (driver.StoryTransfers.Pending) return;
            RemoveDuplicateQueuedVisits(store);
            var current=store.isClientArrived ? store.currentClientInstance?.GetClientBlueprint() : null;
            if (IsStory(current) && document!.Visit.Length!=0 && HasExactVisit(current,document.Visit) && !document.Arrived) {
                ChangeRules(LuoxiStoryRules.Arrive);
                ConfigureStoryDialogue(current!);
            }
            if (document!.Arrived && !VisitExists(store,document.Visit)) FinishVisit();
            if (openedDay==StoreStation.GetDayCounter()) Arrange(store,openedDay);
        } catch(Exception ex) { Warn(ex); }
    }

    // Native blueprint factories can run before the story record is bound.
    // Rebuild their runtime dialogue delegates after the complete native load,
    // before Update is allowed to interpret a missing visitor as a departure.
    private void AfterLoad(PlayerStore store)
    {
        try
        {
            if (!Bind(store) || !Ready) return;
            var clients = new List<StoreClient>(); var seen = new HashSet<UiReference>();
            void Add(StoreClient? client)
            { if (AssemblerClients.IsPhoneAssembler(client) || IsStory(client)) if (seen.Add(client!.ReferenceKey())) clients.Add(client); }
            Add(store.currentClientInstance?.GetClientBlueprint());
            var queue = store.storeClientManager?.clientStack;
            if (queue != null) foreach (var client in queue) Add(client);
            var stories = clients.Where(IsStory).ToArray();
            if (document!.Visit.Length != 0)
            {
                // Only duplicates carrying the exact saved visit can be merged.
                // Untagged or conflicting visitors must still stop restoration.
                if (stories.Length > 1 && stories.Any(client => !HasExactVisit(client, document.Visit)))
                    throw new InvalidOperationException("读档中剧情访客不唯一，停止自动认领访问。");
                foreach (var client in stories)
                {
                    var visits = new List<string>();
                    if (client.tag != null)
                        foreach (var rawTag in client.tag)
                        {
                            var tag = Core.Clean(rawTag);
                            if (tag.StartsWith(VisitPrefix, StringComparison.Ordinal)) visits.Add(tag.Substring(VisitPrefix.Length));
                        }
                    if (visits.Count > 1 || visits.Count == 1 && visits[0] != document.Visit)
                        throw new InvalidOperationException("读档中的剧情访问标签与当前存档凭据冲突。");
                    // The independent native identifier identifies this story
                    // visitor even if its blueprint was constructed unbound.
                    if (visits.Count == 0) client.AddTag(VisitPrefix + document.Visit);
                    if (!client.IsTag(StoryTag)) client.AddTag(StoryTag);
                    if (!client.IsTag(AssemblerClients.PhoneClientTag)) client.AddTag(AssemblerClients.PhoneClientTag);
                }
            }
            RemoveDuplicateQueuedVisits(store);
            foreach (var client in clients)
                if (IsStory(client)) ConfigureStoryDialogue(client);
                else ApplyDiscount(client);
        }
        catch (Exception ex) { error = "invalid_loaded_visitor"; Warn(ex); }
    }

    internal void OnShutterOpened(PlayerStore store)
    {
        Update(store);
        if (!Bind(store)) return;
        openedDay=StoreStation.GetDayCounter();
        Update(store);
    }
    internal bool BeforeSave()
    {
        if (owner==null) return true;
        if (!SameOwner() || publishing) return false;
        if (!driver.StoryTransfers.BeforeSave() || !ValidateRaw()) return false;
        GiveReturnReward();
        return !driver.StoryTransfers.Pending;
    }
    internal void PrepareRelease()
    {
        if (!BeforeSave()) throw new InvalidOperationException("洛夕原交接或剧情凭据未确认，不能退役。");
    }
    internal void SessionLeaving()
    {
        if (publishing || driver.StoryTransfers.Pending)
            throw new InvalidOperationException("洛夕原物交接尚未清理。");
        owner=null; document=null; run=raw=error=null; present=false; slot=0; openedDay=-1; warningAt=0; responseTarget=null; returnRewardDue=false;
    }
    internal void Release() => SessionLeaving();

    private void Arrange(PlayerStore store, int day)
    {
        if (!Ready || driver.StoryTransfers.Pending) return;
        var queue = store.storeClientManager?.clientStack;
        if (queue == null) return;
        var value = document!;
        var kind=LuoxiStoryRules.VisitKind(LuoxiStoryV1Codec.Facts(value),day,driver.NpcStories.LuoxiEligible(store));
        if (kind.Length==0) return;
        if (value.Visit.Length == 0)
        {
            if (value.LastVisitDay == day) return;
            Change(next => { next.Visit = Guid.NewGuid().ToString("N"); next.VisitKind = kind; next.Arrived = false; next.LastVisitDay = day; });
        }
        if (VisitExists(store, document!.Visit)) { Prioritize(store); return; }
        // An arrived visitor missing from both native locations is handled by
        // FinishVisit; queue insertion failure never counts as a failed visit.
        if (document.Arrived) return;
        var visitor = CreateClient();
        store.storeClientManager!.AddNextClient(visitor);
        if (!SameOwner() || StoreStation.GetDayCounter() != day) throw new InvalidOperationException("剧情来访入队时会话变化。");
        if (!VisitExists(store, document.Visit)) throw new InvalidOperationException("剧情访客尚未确认入队，保留同一访问凭据重试。");
        Prioritize(store);
    }

    internal void Prioritize(PlayerStore store)
    {
        var queue = store.storeClientManager?.clientStack;
        if (queue == null) return;
        for (var i = 0; i < queue.Count; i++)
            if (IsStory(queue[i])) { if (i != 0) { var visitor = queue[i]; queue.RemoveAt(i); queue.Insert(0, visitor); } return; }
    }
    private bool VisitExists(PlayerStore store, string token) =>
        NpcVisitIdentity.Exists(store, token, VisitPrefix, IsStory);

    private bool HasExactVisit(StoreClient? client, string token) =>
        NpcVisitIdentity.HasExact(client, token, VisitPrefix, IsStory);

    private void RemoveDuplicateQueuedVisits(PlayerStore store) =>
        NpcVisitIdentity.RemoveDuplicateQueued(store, document?.Visit, VisitPrefix, IsStory);

    private void FinishVisit()
    {
        if (driver.StoryTransfers.Pending) return;
        ChangeRules(next => LuoxiStoryRules.FinishVisit(next,StoreStation.GetDayCounter()));
    }

    internal StoreClient CreateClient() => LuoxiStoryHooks.CreateClient(this);
    internal void ConfigureCreatedClient(StoreClient client)
    {
        if (Ready && document!.Visit.Length!=0) client.AddTag(VisitPrefix+document.Visit);
        ConfigureStoryDialogue(client);
    }

    internal void OnArrival(PlayerStore store, StoreClient client)
    {
        Update(store);
        if (!IsStory(client)) return;
        ConfigureStoryDialogue(client);
    }

    private Dialogue Line(StoreClient client, string key) => new Dialogue().SetText(client.displayName, Text(key));
    private System.Action ActionFor(StoreClient client, Dialogue response, Action action)
    {
        var boundOwner = owner?.ReferenceKey() ?? UiReference.Zero; var boundRun = run; var boundSlot = slot;
        var boundVisit = document?.Visit; var boundPhase = document?.Phase;
        return (System.Action)(Action)(() =>
        {
            try
            {
                var store = PlayerStore.Instance;
                var current = store?.isClientArrived == true ? store.currentClientInstance?.GetClientBlueprint() : null;
                if (!SameOwner() || store == null || store.ReferenceKey() != boundOwner || store.runID != boundRun || store.saveSlotId != boundSlot ||
                    !ValidateRaw() || current == null || current.ReferenceKey() != client.ReferenceKey() || driver.StoryTransfers.Pending) return;
                if (IsStory(client) && (document!.Visit != boundVisit || !client.IsTag(VisitPrefix + boundVisit))) return;
                Update(store);
                var phase = document!.Phase;
                if (phase != boundPhase && !(boundPhase == "holding" && phase == "first") && !(boundPhase == "grace" && phase == "final")) return;
                responseTarget = response;
                action();
            }
            catch (Exception ex) { Warn(ex); OperationNotices.Show(Text("recovery")); }
            finally { responseTarget = null; WorkroomDriver.Current?.ResumeNpcObservers(); }
        });
    }
    private void Choice(Dialogue line, StoreClient client, string key, Action action)
    {
        // Native AddChoice ignores a null choice item. SelectChoice also reads
        // its current dialogue again after choiceAction, so commands run on the
        // response start rather than replacing currentDialog inside that action.
        var response = Line(client, "recovery");
        response.SetNextDialogue(AssemblerClients.CreatePhoneTradeDialogue(client));
        response.SetStartAction(ActionFor(client, response, action));
        var selected = new Dialogue().SetText(DialogUIManager.PLAYER, Text(key));
        selected.SetNextDialogue(response);
        line.AddChoice(ItemDirectory.CreateEmptyItem("pcrepair_luoxi_choice"), Text(key), "", selected, null);
    }

    internal void ConfigureStoryDialogue(StoreClient client)
    {
        Dialogue first;
        if (!Ready || document!.Phase == "delivery_pending") first = Line(client, "recovery");
        else if (document!.Phase == "new")
        {
            first = Line(client, "offer_1");
            var second = new Dialogue(); first.SetNextDialogue(second);
            second = NpcDialogueLines.SetText(second, client.displayName, Text("offer_2"));
            Choice(second, client, "accept", () => Accept(client));
            Choice(second, client, "refuse", () => { Change(next => next.Phase = "refused"); Display(client, "refused"); ConfigureStoryDialogue(client); });
        }
        else if (document.Phase is "first" or "final" || document.Phase == "holding" && document.VisitKind == "first" || document.Phase == "grace" && document.VisitKind == "final")
        {
            first = new Dialogue();
            var lastPrompt = NpcDialogueLines.SetText(first, client.displayName, Text(document.Phase is "final" or "grace" ? "final" : "first"));
            Choice(lastPrompt, client, "return", () => Return(client));
            Choice(lastPrompt, client, "not_ready", () => NotReady(client));
        }
        else if (document.Phase is "holding" or "grace") first = Line(client, document.Phase == "grace" ? "first_missing" : "keeping");
        else if (document.Phase == "success")
        {
            first = Line(client, "complete_1"); var second = Line(client, "complete_2"); first.SetNextDialogue(second);
        }
        else first = Line(client, document.Phase == "refused" ? "refused" : "failed_2");
        var last = first;
        while (last.nextDialogue != null) last = last.nextDialogue;
        if (!last.HasChoices()) last.SetNextDialogue(AssemblerClients.CreatePhoneTradeDialogue(client));
        first.isMainDialog = true; client.mainDialogue = first; client.repeatDialogue = first; client.isMainDialogueStarted = false;
    }

    private void Accept(StoreClient client)
    {
        if (!ValidateRaw() || document!.Phase != "new") return;
        var goods = LuoxiStoryGoods.Identifiers.Select(identifier => LuoxiStoryGoods.Create(identifier, true)).ToList();
        Change(next => { next.Goods = goods; next.Phase = "delivery_pending"; });
        var received = driver.StoryTransfers.TryGrantStoryBatch(document!.Goods, () =>
        {
            RequireRaw();
            if (document!.Phase != "delivery_pending") return;
            // Physical completion, including a later-day recovery of this original ticket, starts the clock.
            var receivedDay=StoreStation.GetDayCounter();
            ChangeRules(next => LuoxiStoryRules.ConfirmDelivery(next,receivedDay));
        }, out _);
        if (received) Display(client, "accepted");
        ConfigureStoryDialogue(client);
    }

    private void Return(StoreClient client)
    {
        if (!ValidateRaw() || document!.Phase is not ("first" or "final") || document.VisitKind != document.Phase) return;
        var response = responseTarget;
        if (!driver.StoryTransfers.TrySelectDeskBatch(document.Goods, out var goods, out var missing) ||
            !driver.StoryTransfers.TryConsumeStoryBatch(goods, () =>
        {
            RequireRaw();
            if (document!.Phase != "success") ChangeRules(LuoxiStoryRules.CompleteReturn);
            // The grant starts after this consumption ticket releases its barrier.
            returnRewardDue = true;
            ConfigureStoryDialogue(client);
            if (response != null) response.SetNextDialogue(client.mainDialogue);
        }, out missing))
        {
            var message = Text("missing", string.Join("、", missing));
            OperationNotices.Show(message);
            if (responseTarget != null) responseTarget.SetText(client.displayName, Text("wrong_goods"));
            return;
        }
        ApplyDiscount(client);
        Display(client, "complete_1", "complete_2");
        OperationNotices.Show(Text("unlocked"));
        GiveReturnReward();
        ConfigureStoryDialogue(client);
    }

    private void NotReady(StoreClient client)
    {
        string result="";
        ChangeRules(next => result=LuoxiStoryRules.NotReady(next,StoreStation.GetDayCounter()));
        if (result=="failed") Display(client,"failed_1","failed_2");
        else Display(client,result);
        ConfigureStoryDialogue(client);
    }

    private void GiveReturnReward()
    {
        if (!returnRewardDue || driver.StoryTransfers.Pending) return;
        returnRewardDue = false;
        ClaimReward();
    }

    private void ClaimReward()
    {
        if (!ValidateRaw() || document!.Phase != "success" || !document.RewardPending) return;
        if (document.Reward == null)
        {
            var reward = LuoxiStoryGoods.Create("pcrepair.component_gpu_t4", false);
            Change(next => next.Reward = reward);
        }
        driver.StoryTransfers.TryGrantStoryBatch(new[] { document!.Reward! }, () =>
        {
            RequireRaw();
            if (document!.RewardPending) ChangeRules(LuoxiStoryRules.ClaimReward);
        }, out _);
    }

    private void Display(StoreClient client, string first, string? second = null)
    {
        var next = AssemblerClients.CreatePhoneTradeDialogue(client);
        if (second != null)
        {
            var last = Line(client, second);
            last.SetNextDialogue(next); next = last;
        }
        if (responseTarget != null)
        {
            responseTarget.SetText(client.displayName, Text(first));
            responseTarget.SetNextDialogue(next);
            return;
        }
        var dialogue = Line(client, first);
        dialogue.SetNextDialogue(next);
        DialogUIManager.Instance?.StartDialogue(dialogue, false);
    }

    internal void ApplyDiscount(StoreClient client)
    {
        if (Unlocked && AssemblerClients.IsPhoneAssembler(client)) client.wholesaleDiscount = -10;
    }

    private void ChangeRules(Action<LuoxiStoryRules.State> action)
    {
        Change(next => {
            var facts=LuoxiStoryV1Codec.Facts(next);
            action(facts); LuoxiStoryV1Codec.ApplyFacts(next,facts);
        });
    }
    private void Change(Action<LuoxiStoryV1Codec.Document> change)
    {
        RequireRaw();
        var next=LuoxiStoryV1Codec.Copy(document!);
        change(next); next.Revision=checked(next.Revision+1); Publish(next);
    }
    private void Publish(LuoxiStoryV1Codec.Document next)
    {
        if (!SameOwner() || publishing || !MatchesRaw())
            throw new InvalidOperationException("洛夕剧情写入前会话或原文变化。");
        var encoded=LuoxiStoryV1Codec.Serialize(next);
        LuoxiStoryV1Codec.Parse(encoded,run!,slot);
        publishing=true;
        try {
            owner!.modData ??= new Dictionary<string,string>();
            owner.modData[LuoxiStoryV1Codec.SaveKey]=encoded;
            document=next; raw=encoded; present=true;
        } finally { publishing=false; }
        BusinessRuntime.Wake();
    }
    private bool SameOwner() => ReferenceEquals(WorkroomDriver.Current,driver) && owner!=null &&
        ReferenceEquals(NativeGameAccess.ExistingStore,owner) && owner.runID==run && owner.saveSlotId==slot &&
        driver.Storage.SessionMatches(owner) && driver.SaveSession.Current(owner);
    private bool MatchesRaw() => owner!=null && (owner.modData!=null && owner.modData.ContainsKey(LuoxiStoryV1Codec.SaveKey))==present &&
        (present ? owner.modData![LuoxiStoryV1Codec.SaveKey] : null)==raw;
    internal bool ValidateRaw() { try { return Ready && MatchesRaw(); } catch { return false; } }
    private void RequireRaw() { if (!ValidateRaw()) throw new InvalidOperationException("洛夕原会话或剧情原文变化。"); }
    private void Warn(Exception ex)
    { if (NativeGameAccess.Clock < warningAt) return; warningAt = NativeGameAccess.Clock + 5000; Core.Log?.Warning("洛夕剧情暂未完成，保留当前状态：" + ex); }

}
