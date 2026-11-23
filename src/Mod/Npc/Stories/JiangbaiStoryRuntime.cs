using System;
using System.Collections.Generic;
using System.Linq;
using PCExpansion.Logic.Npc;
namespace PCExpansion;

/// <summary>Run-bound hideout node. Ordinary merchant visits have a separate identity.</summary>
internal sealed class JiangbaiStoryRuntime
{
    internal const string Id = "pcrepair.jiangbai_hideout";
    internal const string StoryTag = "PCREPAIR_JIANGBAI_HIDEOUT";
    private const string VisitPrefix = "PCREPAIR_JIANGBAI_HIDEOUT_VISIT_";
    private readonly WorkroomDriver driver;
    private PlayerStore? owner;
    private string? run, error;
    private bool transacting, reputationApplied, reputationLossNoticePending;
    private double reputationResult;
    private bool farewellRewardsDue, hatRewardDue;
    private int slot, openedDay = -1;
    private long warningAt;
    // Presentation faults belong to this physical visitor, not its durable story.
    private readonly HashSet<UiReference> dialogueUnavailable = new();
    private readonly Dictionary<UiReference, long> dialogueGenerations = new();
    private long DialogueGeneration(StoreClient client) =>
        dialogueGenerations.TryGetValue(client.ReferenceKey(), out var value) ? value : 0;
    internal bool DialogueAvailable(StoreClient client) => !dialogueUnavailable.Contains(client.ReferenceKey());
    private JiangbaiStoryV1Codec.Document? document;
    private Dialogue? farewellLine;
    private bool farewellDisplayed, farewellEnded;
    private UiReference farewellUi;
    private int farewellEpoch;
    internal bool Ready => document != null && error == null && SameOwner();
    internal bool ContactUnlocked => Ready && document!.Phase == "success";
    internal string Phase => Ready ? document!.Phase : "";
    internal bool Active => Ready && (document!.Visit.Length != 0 || document.Phase is "accepting" or "holding" or "settling");
    internal bool ResidentVisible => Ready && JiangbaiStoryRules.ShowResident(JiangbaiStoryV1Codec.Facts(document!));
    internal static bool IsStory(StoreClient? client) => client != null && (client.IsTag(StoryTag) || Core.Clean(client.identifier) == Id);
    internal static string Text(string key) => LanguageText.Get("jiangbai.story." + key);

    internal bool FarewellCompleted => Ready && document!.Phase=="success" && document.FarewellStarted;
    internal JiangbaiStoryRuntime(WorkroomDriver driver) { this.driver=driver; }
    internal void SessionReady(PlayerStore store)
    {
        if (!ReferenceEquals(WorkroomDriver.Current,driver) || !driver.Storage.SessionMatches(store))
            throw new InvalidOperationException("江白剧情须等待原Driver库存会话接入。");
        if (owner!=null) {
            if (!ReferenceEquals(owner,store) || run!=store.runID || slot!=store.saveSlotId)
                throw new InvalidOperationException("原江白剧情会话尚未退役。");
            return;
        }
        var exists=store.modData!=null && store.modData.ContainsKey(JiangbaiStoryV1Codec.SaveKey);
        var encoded=exists ? store.modData![JiangbaiStoryV1Codec.SaveKey] : null;
        var next=exists ? JiangbaiStoryV1Codec.Parse(encoded!,store.runID,store.saveSlotId) :
            JiangbaiStoryV1Codec.New(store.runID,store.saveSlotId);
        owner=store; run=store.runID; slot=store.saveSlotId; document=next;
        if (!exists) Publish(next);
        openedDay=-1;
        // Persisted accepting/settling are legal. Restore visitor delegates before
        // a later real event/save resumes their original reputation target.
        AfterLoad(store);
    }
    internal bool AllowsOrdinary(PlayerStore store)
    {
        return driver.Enabled && Bind(store) && !JiangbaiStoryRules.SuppressesMerchant(JiangbaiStoryV1Codec.Facts(document!));
    }

    internal void WorldChanged(PlayerStore store) => Update(store);
    internal void OnArrival(PlayerStore store) { Update(store); RetryDialogue(store); }

    internal void Update(PlayerStore store)
    {
        if (!driver.Enabled || transacting || !Bind(store)) return;
        if (document!.Phase is "accepting" or "settling") ResumeReputation();
        if (!Ready) return;
        GiveFarewellRewards();
        SuppressOrdinaryQueue(store);
        var current = store.isClientArrived ? store.currentClientInstance?.GetClientBlueprint() : null;
        if (HasExactVisit(current, document!.Visit) && !document.Arrived)
        {
            ChangeRules(JiangbaiStoryRules.Arrive);
            ConfigureDialogue(current!);
        }
        if (document.Visit.Length != 0 && !VisitExists(store, document.Visit) &&
            (document.Arrived || document.LastVisitDay < StoreStation.GetDayCounter()))
            ChangeRules(JiangbaiStoryRules.FinishVisit);
        if (openedDay == StoreStation.GetDayCounter()) Arrange(store, openedDay);
    }

    internal void OnShutterOpened(PlayerStore store)
    {
        Update(store); if (!driver.Enabled || !Bind(store)) return; RetryDialogue(store); openedDay = StoreStation.GetDayCounter(); Update(store);
    }

    private void AfterLoad(PlayerStore store)
    {
        try
        {
            if (!Bind(store)) return;
            var stories = new List<StoreClient>(); var seen = new HashSet<UiReference>();
            void Add(StoreClient? client) { if (IsStory(client) && seen.Add(client!.ReferenceKey())) stories.Add(client); }
            Add(store.currentClientInstance?.GetClientBlueprint());
            var queue = store.storeClientManager?.clientStack;
            if (queue != null) foreach (var client in queue) Add(client);
            if (stories.Count != 0 && document!.Visit.Length == 0) throw new InvalidOperationException("江白访客缺少访问凭据。");
            if (stories.Count > 1 && stories.Any(client => !HasExactVisit(client, document!.Visit)))
                throw new InvalidOperationException("江白读档访客身份冲突。");
            foreach (var client in stories)
            {
                var tags = new List<string>();
                if (client.tag != null) foreach (var tag in client.tag)
                    if (Core.Clean(tag).StartsWith(VisitPrefix, StringComparison.Ordinal)) tags.Add(Core.Clean(tag));
                if (tags.Count > 1 || tags.Count == 1 && tags[0] != VisitPrefix + document!.Visit)
                    throw new InvalidOperationException("江白访问凭据不一致。");
                if (tags.Count == 0) client.AddTag(VisitPrefix + document!.Visit);
                client.AddTag(StoryTag);
            }
            RemoveDuplicateQueuedVisits(store); SuppressOrdinaryQueue(store);
            // Configure only the retained physical visitor. Configuring a
            // removed copy would overwrite the global farewell receipt.
            stories.Clear(); seen.Clear();
            Add(store.currentClientInstance?.GetClientBlueprint());
            if (queue != null) foreach (var client in queue) Add(client);
            foreach (var client in stories) ConfigureDialogue(client);
        }
        catch (Exception ex) { error = "invalid_loaded_visitor"; Warn(ex); }
    }

    private void RetryDialogue(PlayerStore store)
    {
        if (!Bind(store)) return;
        var client = store.currentClientInstance?.GetClientBlueprint();
        if (client != null && IsStory(client) && !DialogueAvailable(client)) ConfigureDialogue(client);
    }

    internal bool BeforeSave()
    {
        if (owner==null) return true;
        if (!Ready || transacting) return false;
        try {
            var transferReady=driver.StoryTransfers.BeforeSave();
            if (!ValidateRaw()) return false;
            return transferReady && !driver.StoryTransfers.Pending && ValidateRaw() && !transacting &&
                document!.Phase is not ("accepting" or "settling");
        } catch(Exception ex) { Warn(ex); return false; }
    }
    internal void PrepareRelease()
    {
        if (!BeforeSave()) throw new InvalidOperationException("江白原声望或原物交接未确认，不能退役。");
    }
    internal void SessionLeaving()
    {
        dialogueUnavailable.Clear(); dialogueGenerations.Clear();
        owner=null; document=null; run=error=null; slot=0; openedDay=-1;
        reputationApplied=transacting=reputationLossNoticePending=false;
        farewellRewardsDue=hatRewardDue=false; reputationResult=0; warningAt=0;
        farewellLine=null; farewellDisplayed=farewellEnded=false; farewellUi=UiReference.Zero; farewellEpoch=0;
    }
    internal void Release() => SessionLeaving();

    private void Arrange(PlayerStore store, int day)
    {
        if (!Ready) return;
        var kind=JiangbaiStoryRules.VisitKind(JiangbaiStoryV1Codec.Facts(document!),day,driver.NpcStories.JiangbaiEligible(store));
        if (kind.Length==0) return;
        if (store.storeClientManager?.clientStack == null) return;
        if (document.Visit.Length == 0)
        {
            if (document.LastVisitDay == day) return;
            Change(next => { next.Visit = Guid.NewGuid().ToString("N"); next.VisitKind = kind; next.Arrived = false; next.LastVisitDay = day; });
        }
        if (VisitExists(store, document.Visit)) { Prioritize(store); return; }
        if (document.Arrived) return;
        store.storeClientManager.AddNextClient(CreateClient());
        if (!SameOwner() || !VisitExists(store, document.Visit)) throw new InvalidOperationException("江白入队未确认，保留同一凭据重试。");
        Prioritize(store);
    }

    internal void Prioritize(PlayerStore store)
    {
        var queue = store.storeClientManager?.clientStack;
        if (queue == null) return;
        driver.LuoxiStory.Prioritize(store);
        var target = queue.Count != 0 && LuoxiStoryRuntime.IsStory(queue[0]) ? 1 : 0;
        for (var i = 0; i < queue.Count; i++)
            if (IsStory(queue[i])) { var client = queue[i]; if (i != target) { queue.RemoveAt(i); queue.Insert(target, client); } break; }
        // A single final ordering: Luoxi, Jiangbai, then the existing delivery queue.
    }

    private void SuppressOrdinaryQueue(PlayerStore store)
    {
        if (!Ready || !JiangbaiStoryRules.SuppressesMerchant(JiangbaiStoryV1Codec.Facts(document!))) return;
        var queue = store.storeClientManager?.clientStack;
        if (queue != null) for (var i = queue.Count - 1; i >= 0; i--)
            if (SecurityMerchantClients.IsMerchant(queue[i])) queue.RemoveAt(i);
    }

    internal StoreClient CreateClient() => JiangbaiStoryHooks.CreateClient(this);
    internal void ConfigureCreatedClient(StoreClient client)
    {
        if (Ready && document!.Visit.Length!=0) client.AddTag(VisitPrefix+document.Visit);
        ConfigureDialogue(client);
    }

    private Dialogue Line(StoreClient client, string key) => new Dialogue().SetText(client.displayName, Text(key));
    private System.Action Command(StoreClient client, Action action)
    {
        var boundOwner = owner?.ReferenceKey() ?? UiReference.Zero; var boundRun = run; var boundSlot = slot; var boundVisit = document?.Visit;
        var boundDialogue = DialogueGeneration(client);
        return (System.Action)(Action)(() =>
        {
            try
            {
                var store = PlayerStore.Instance;
                if (!DialogueAvailable(client) || DialogueGeneration(client) != boundDialogue ||
                    !driver.Enabled || !ValidateRaw() || transacting || store == null || store.ReferenceKey() != boundOwner || store.runID != boundRun || store.saveSlotId != boundSlot ||
                    !store.isClientArrived || store.currentClientInstance?.GetClientBlueprint()?.ReferenceKey() != client.ReferenceKey() ||
                    IsStory(client) && (document!.Visit != boundVisit || !HasExactVisit(client, boundVisit ?? ""))) return;
                action();
            }
            finally { WorkroomDriver.Current?.ResumeNpcObservers(); }
        });
    }

    private void Choice(Dialogue line, StoreClient client, string key, Action action)
    {
        var response = Line(client, key == "accept" ? "accepted" : "refused");
        response.SetStartAction(Command(client, action));
        response.SetEndAction(Command(client, Leave));
        var selected = new Dialogue().SetText(DialogUIManager.PLAYER, Text(key)); selected.SetNextDialogue(response);
        line.AddChoice(ItemDirectory.CreateEmptyItem("pcrepair_jiangbai_choice"), Text(key), "", selected, null);
    }
    private void Leave() => DialogUIManager.Instance?.CurrentClientLeave(.5f);
    private void ConfigureDialogue(StoreClient client)
    {
        var key = client.ReferenceKey();
        dialogueGenerations[key] = checked(DialogueGeneration(client) + 1);
        try
        {
            BuildDialogue(client);
            dialogueUnavailable.Remove(key);
        }
        catch (Exception ex)
        {
            farewellLine = null; farewellDisplayed = farewellEnded = false; farewellUi = UiReference.Zero;
            // Invalidate old commands even when construction failed before the
            // replacement dialogue was attached. Never invalidate loaded data.
            if (dialogueUnavailable.Add(key))
            {
                Core.Log?.Warning("江白对白入口暂不可用；visitor=" + key + "; " + ex);
                try { OperationNotices.Show(Text("recovery")); }
                catch (Exception notice) { Core.Log?.Warning("江白恢复提示未显示：" + notice.Message); }
            }
        }
    }

    private void BuildDialogue(StoreClient client)
    {
        farewellLine = null; farewellDisplayed = farewellEnded = false; farewellUi = UiReference.Zero;
        Dialogue first;
        if (!Ready) first = Line(client, "recovery");
        else if (document!.Phase == "new")
        {
            first = new Dialogue();
            var firstEnd = NpcDialogueLines.SetText(first, client.displayName, Text("offer_1"));
            var second = Line(client, "offer_2"); var third = new Dialogue();
            firstEnd.SetNextDialogue(second); second.SetNextDialogue(third);
            third = NpcDialogueLines.SetText(third, client.displayName, Text("offer_3"));
            Choice(third, client, "accept", Accept);
            Choice(third, client, "refuse", () => { if (document!.Phase != "new") return; ChangeRules(JiangbaiStoryRules.Refuse); SuppressOrdinaryQueue(owner!); });
        }
        else if (document.Phase == "holding" && document.VisitKind == "farewell")
        {
            first = Line(client, "farewell_1"); var second = Line(client, "farewell_2"); var last = Line(client, "farewell_3");
            if (!CollectionAcquisition.Has("jiang_bai_hat")) last.SetText(client.displayName, Text("farewell_3") + "\n\n" + LanguageText.Get("collection.quests.hat.farewell"));
            first.SetNextDialogue(second); second.SetNextDialogue(last);
            farewellLine = last; farewellDisplayed = false;
            last.SetEndAction(Command(client, () =>
            {
                var ui = DialogUIManager.Instance;
                if (!farewellDisplayed || farewellLine?.ReferenceKey() != last.ReferenceKey() || ui == null || ui.ReferenceKey() != farewellUi ||
                    document!.Phase != "holding") return;
                // Manual continuation calls the action while the line is current.
                // Native terminal auto-end clears it first; accept only the receipt
                // captured around that exact EndConversation, never an arbitrary null UI.
                var current = ui.currentDialog?.ReferenceKey() == last.ReferenceKey() && ui.NpcNative().conversationEpoch == farewellEpoch;
                var ended = farewellEnded && ui.currentDialog == null && ui.NpcNative().conversationEpoch == unchecked(farewellEpoch + 1);
                if (!current && !ended) return;
                Complete();
                if (ContactUnlocked) Leave();
            }));
        }
        else { first = Line(client, document.Phase == "refused" ? "refused" : document.Phase == "success" ? "farewell_1" : "accepted"); first.SetEndAction(Command(client, Leave)); }
        first.isMainDialog = true; client.mainDialogue = first; client.repeatDialogue = first; client.isMainDialogueStarted = false;
    }

    private void Accept()
    {
        if (!ValidateRaw() || document!.Phase != "new" || driver.StoryTransfers.Pending) return;
        var before = StoreReputation.GetSecFaction().GetReputationExact();
        var day = StoreStation.GetDayCounter();
        reputationApplied = false;
        ChangeRules(next => JiangbaiStoryRules.BeginAccept(next,day,before));
        ResumeReputation(); SuppressOrdinaryQueue(owner!);
    }
    private void Complete()
    {
        if (!ValidateRaw() || document!.Phase != "holding" || !document.FarewellStarted || driver.StoryTransfers.Pending) return;
        var reward = CaptureCard(); var before = StoreReputation.GetSecFaction().GetReputationExact();
        if (!double.IsFinite(before)) throw new InvalidOperationException("治安部声望无效。");
        reputationApplied = false;
        Change(next => {
            var facts=JiangbaiStoryV1Codec.Facts(next);
            JiangbaiStoryRules.BeginSettlement(facts,before);
            JiangbaiStoryV1Codec.ApplyFacts(next,facts); next.Reward=reward;
        });
        ResumeReputation(); GiveFarewellRewards();
    }
    private void ResumeReputation()
    {
        if (!ValidateRaw() || transacting || document!.Phase is not ("accepting" or "settling")) return;
        transacting = true;
        try
        {
            if (!reputationApplied)
            {
                var faction = StoreReputation.GetSecFaction() ?? throw new InvalidOperationException("治安部声望未就绪。");
                // Target-relative replay never adds the refund twice after an exception.
                // Raw preserves exact doubles, avoids perks, and retains native caps.
                var delta = document.ReputationTarget - faction.GetReputationExact();
                // Already below -90 means no mutation, including no native
                // normalization of a value supplied by another mod.
                if (delta != 0) faction.ModReputationRaw(delta);
                reputationResult = faction.GetReputationExact();
                if (!double.IsFinite(reputationResult)) throw new InvalidOperationException("治安部声望回读无效。");
                reputationApplied = true;
            }
            reputationLossNoticePending = document.Phase == "accepting" && document.ReputationBefore > reputationResult;
            ChangeRules(next => JiangbaiStoryRules.ConfirmReputation(next,reputationResult));
            farewellRewardsDue = document.Phase == "success";
            reputationApplied = false;
            NotifyReputationLoss();
        }
        finally { transacting = false; }
    }
    private void NotifyReputationLoss()
    {
        if (!reputationLossNoticePending || !Ready || document!.Phase != "holding" || document.Deducted <= 0) return;
        // Consume before native UI callbacks; a failed notice must not replay settlement.
        reputationLossNoticePending = false;
        try { ReputationUIManager.Instance?.NotifyReputation(StoreClient.FACTION_SECURITY, -1); }
        catch (Exception ex) { Core.Log?.Warning("江白入住声望提示显示失败：" + ex.Message); }
    }
    private WorkroomItemCodec.Snapshot CaptureCard()
    {
        var item = ItemSetup.CreateNew(MysteriousContactCard.Id); WorkroomItemCodec.Candidate? candidate = null;
        try
        {
            GeneralHelper.SetItemOwned(item, true);
            var snapshot = WorkroomItemCodec.Capture(item, out var nodes);
            candidate = new WorkroomItemCodec.Candidate { Root = item, Nodes = nodes }; return snapshot;
        }
        finally { WorkroomItemCodec.Destroy(candidate ?? new WorkroomItemCodec.Candidate { Root = item, Nodes = new List<GameItem> { item } }); }
    }
    private bool TryGiveCard((int X, int Y, int Orientation)? placement)
    {
        if (!ValidateRaw() || document!.Phase != "success") return false;
        if (!document.RewardPending) return true;
        if (document.Reward == null) return false;
        Action committed = () =>
        {
            RequireRaw();
            if (document!.RewardPending) ChangeRules(JiangbaiStoryRules.ClaimReward);
            hatRewardDue = true;
        };
        return placement is { } spot
            ? driver.StoryTransfers.TryGrantStoryItemAt(document.Reward, committed, spot.X, spot.Y, spot.Orientation, out _)
            : driver.StoryTransfers.TryGrantStoryBatch(new[] { document.Reward }, committed, out _);
    }

    private void GiveFarewellRewards()
    {
        if ((!farewellRewardsDue && !hatRewardDue) || !ValidateRaw() ||
            document!.Phase != "success" || driver.StoryTransfers.Pending) return;
        if (farewellRewardsDue)
        {
            // One initial attempt; a full desk does not create a later claim branch.
            farewellRewardsDue = false;
            if (!driver.CollectionRewards.TryPrepareQuestReward("jiang_bai_hat", "quest:jiangbai:farewell", out var hat)) return;
            var batch = new List<WorkroomItemCodec.Snapshot>();
            if (document.RewardPending && document.Reward != null) batch.Add(document.Reward);
            if (hat != null) batch.Add(hat);
            if (!driver.StoryTransfers.TryPlanDeskBatch(batch, out var placements, out var origins)) return;
            (int X, int Y, int Orientation)? cardPlacement = document.RewardPending && document.Reward != null
                ? (origins[0].X + placements[0].X, origins[0].Y + placements[0].Y,
                    (document.Reward.Orientation + (placements[0].Rotated ? 1 : 0)) % 4) : null;
            TryGiveCard(cardPlacement);
        }
        // The original card's commit also reaches here after native recovery.
        if (hatRewardDue && !driver.StoryTransfers.Pending)
        {
            hatRewardDue = false;
            if (!CollectionAcquisition.Ever("jiang_bai_hat"))
                driver.CollectionRewards.Request("jiang_bai_hat", "quest:jiangbai:farewell");
        }
    }

    private bool Bind(PlayerStore store) => Ready && ReferenceEquals(owner,store);

    private bool VisitExists(PlayerStore store, string token) =>
        NpcVisitIdentity.Exists(store, token, VisitPrefix, IsStory);

    private bool HasExactVisit(StoreClient? client, string token) =>
        NpcVisitIdentity.HasExact(client, token, VisitPrefix, IsStory);

    private void RemoveDuplicateQueuedVisits(PlayerStore store) =>
        NpcVisitIdentity.RemoveDuplicateQueued(store, document?.Visit, VisitPrefix, IsStory);

    private void ChangeRules(Action<JiangbaiStoryRules.State> action)
    {
        Change(next => {
            var facts=JiangbaiStoryV1Codec.Facts(next);
            action(facts); JiangbaiStoryV1Codec.ApplyFacts(next,facts);
        });
    }
    private void Change(Action<JiangbaiStoryV1Codec.Document> action)
    {
        RequireRaw();
        var next=JiangbaiStoryV1Codec.Copy(document!); action(next); next.Revision=checked(next.Revision+1); Publish(next);
    }
    private void Publish(JiangbaiStoryV1Codec.Document next)
    {
        if (!SameOwner()) throw new InvalidOperationException("江白剧情写入前会话变化。");
        JiangbaiStoryV1Codec.Validate(next,run!,slot);
        var encoded=JiangbaiStoryV1Codec.Serialize(next);
        owner!.modData ??= new Dictionary<string,string>();
        owner.modData[JiangbaiStoryV1Codec.SaveKey]=encoded;
        document=next;
        BusinessRuntime.Wake();
    }
    private bool SameOwner() => ReferenceEquals(WorkroomDriver.Current,driver) && owner!=null &&
        ReferenceEquals(NativeGameAccess.ExistingStore,owner) && owner.runID==run && owner.saveSlotId==slot &&
        driver.Storage.SessionMatches(owner) && driver.SaveSession.Current(owner);
    internal bool ValidateRaw() => Ready;
    private void RequireRaw() { if (!ValidateRaw()) throw new InvalidOperationException("江白原剧情会话变化。"); }

    private void Warn(Exception ex)
    { if (NativeGameAccess.Clock < warningAt) return; warningAt = NativeGameAccess.Clock + 5000; Core.Log?.Warning("江白剧情暂未完成，保留当前状态：" + ex); }



    internal void TextDisplayed(DialogUIManager ui)
    {
        if (driver.Enabled && farewellLine!=null && ui.currentDialog?.ReferenceKey()==farewellLine.ReferenceKey() && ValidateRaw() &&
            IsStory(owner?.currentClientInstance?.GetClientBlueprint())) {
            farewellDisplayed=true; farewellEnded=false; farewellUi=ui.ReferenceKey(); farewellEpoch=ui.NpcNative().conversationEpoch;
        }
    }
    internal JiangbaiStoryHooks.EndReceipt? BeginEnd(DialogUIManager ui)
    {
        farewellEnded=false;
        if (!driver.Enabled || !ValidateRaw() || !farewellDisplayed || farewellLine==null || ui.ReferenceKey()!=farewellUi ||
            ui.currentDialog?.ReferenceKey()!=farewellLine.ReferenceKey() || ui.NpcNative().conversationEpoch!=farewellEpoch) return null;
        return new JiangbaiStoryHooks.EndReceipt(this,farewellLine,farewellUi,farewellEpoch);
    }
    internal void Ended(DialogUIManager ui,JiangbaiStoryHooks.EndReceipt receipt,bool ran)
    {
        if (ran && ReferenceEquals(receipt.Runtime,this) && ValidateRaw() && farewellDisplayed &&
            farewellLine?.ReferenceKey()==receipt.Line.ReferenceKey() && ui.ReferenceKey()==receipt.Ui &&
            farewellUi==receipt.Ui && farewellEpoch==receipt.Epoch && ui.currentDialog==null &&
            ui.NpcNative().conversationEpoch==unchecked(receipt.Epoch+1)) farewellEnded=true;
    }
    internal void Interrupted(DialogUIManager ui)
    {
        if (ui.ReferenceKey()==farewellUi)
            farewellDisplayed=farewellEnded=false;
    }

}
