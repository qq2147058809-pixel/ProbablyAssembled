using System;
using PCExpansion.Logic.Collection;
using PCExpansion.Presentation.Collection;

namespace PCExpansion;

internal sealed class CollectionQuestDialogue
{
    private sealed class Conversation
    {
        internal readonly CollectionBusinessContext Context;
        internal readonly StoreClient Client;
        internal readonly Dialogue Original, Root;
        internal Dialogue Prompt;
        internal readonly long Generation;
        internal Conversation(CollectionBusinessContext context, StoreClient client, Dialogue original, Dialogue root, long generation)
        { Context = context; Client = client; Original = original; Root = root; Prompt = root; Generation = generation; }
    }
    private readonly CollectionBusinessRuntime owner;
    private readonly CollectionBusinessAdapter adapter;
    private Conversation? current;
    private long generation;
    internal CollectionQuestDialogue(CollectionBusinessRuntime owner, CollectionBusinessAdapter adapter) { this.owner = owner; this.adapter = adapter; }
    internal bool IsQuestRoot(StoreClient client, Dialogue root) => current != null &&
        current.Client.ReferenceKey() == client.ReferenceKey() && current.Root.ReferenceKey() == root.ReferenceKey();
    private bool Same(Conversation conversation) => ReferenceEquals(current, conversation) && conversation.Generation == generation &&
        adapter.ClientCurrent(conversation.Context, conversation.Client);
    internal void Attach(ref Dialogue root)
    {
        if (owner.Pending && !owner.CanResumeQuest || root == null) return;
        var context = adapter.ReadContext(); if (context == null) return;
        var client = adapter.Client(context);
        if (client == null || !adapter.ClientCurrent(context, client) || !adapter.Ordinary(client) ||
            client.mainDialogue == null || root.ReferenceKey() != client.mainDialogue.ReferenceKey()) return;
        if (current != null && current.Client.ReferenceKey() == client.ReferenceKey() && root.ReferenceKey() != current.Root.ReferenceKey()) return;
        var original = current != null && current.Client.ReferenceKey() == client.ReferenceKey() && root.ReferenceKey() == current.Root.ReferenceKey() ? current.Original : root;
        var conversation = new Conversation(context, client, original, Line(client, "greeting"), ++generation);
        var count = 0;
        void Add(string key, Func<CollectionBusinessOutcome> action)
        {
            AddChoice(conversation, key, action); count++;
        }
        void Node(string name)
        {
            var view = owner.OpenQuest(name, client); var token = view.Token;
            if (token == null) return;
            if (view.CanAccept)
            {
                conversation.Prompt = NpcDialogueLines.SetText(conversation.Root, client.displayName, Text(name + ".offer", name == "xiya" ? view.Quote : view.Completed + 1));
                Add("accept", () => owner.Execute(token, CollectionQuestAction.Accept));
            }
            else if (view.Phase == "holding")
            {
                conversation.Prompt = NpcDialogueLines.SetText(conversation.Root, client.displayName, Text(name + ".holding", name == "xiya" ? view.Quote : view.Completed + 1));
                if (view.CanReturn) Add("return", () => owner.Execute(token, CollectionQuestAction.Return));
                if (view.CanCancel) Add("cancel", () => owner.Execute(token, CollectionQuestAction.Cancel));
            }
            else if (view.CanClaim) Add("claim", () => owner.Execute(token, CollectionQuestAction.Claim));
        }
        if (Core.Clean(client.identifier) == AssemblerClients.LowerId)
        {
            Node("miku");
            if (owner.MilestoneVisible("blue_fish", client)) Add("blue_fish", () => owner.RequestMilestone("blue_fish", client));
            if (owner.MilestoneVisible("seven_dreams", client)) Add("seven_dreams", () => owner.RequestMilestone("seven_dreams", client));
        }
        else if (AssemblerClients.IsPhoneAssembler(client)) Node("toolbox");
        else if (UpperBuyerClients.IsBuyer(client))
        {
            Node("xiya");
            if (owner.MilestoneVisible("sponsor_4070", client)) Add("sponsor_4070", () => owner.RequestMilestone("sponsor_4070", client));
        }
        if (count == 0) return;
        var later = new Dialogue().SetText(DialogUIManager.PLAYER, Text("later")); later.SetNextDialogue(original);
        conversation.Prompt.AddChoice(ItemDirectory.CreateEmptyItem("pcrepair_collection_quest_later"), Text("later"), "", later, null);
        conversation.Root.isMainDialog = true;
        current = conversation; client.mainDialogue = conversation.Root; root = conversation.Root;
    }
    private void AddChoice(Conversation conversation, string key, Func<CollectionBusinessOutcome> action)
    {
        var selected = new Dialogue().SetText(DialogUIManager.PLAYER, Text(key));
        var response = Line(conversation.Client, CollectionBusinessPresentation.ResponseKey(key, false));
        response.SetNextDialogue(conversation.Original); selected.SetNextDialogue(response);
        var executed = false;
        response.SetStartAction((System.Action)(Action)(() =>
        {
            if (executed || !Same(conversation)) return;
            executed = true;
            CollectionBusinessOutcome outcome;
            try { outcome = action(); }
            catch (Exception error) { owner.Report("quest-command", error); outcome = CollectionBusinessOutcome.Failed; }
            try
            {
                var committed = outcome == CollectionBusinessOutcome.Committed;
                var text = Text(CollectionBusinessPresentation.ResponseKey(key, committed));
                if (committed && key == "sponsor_4070") text = CollectionBusinessPresentation.Offer(text,
                    LanguageText.Get("collection.letter.sponsor.body"), LanguageText.Get("collection.letter.sponsor.signature"));
                response.SetText(conversation.Client.displayName, text);
            }
            catch (Exception error)
            {
                owner.Report("quest-view", error);
                try { Close(); } catch (Exception cleanup) { owner.Report("quest-view-cleanup", cleanup); }
            }
            finally { try { WorkroomDriver.Current?.ResumeNpcObservers(); } catch (Exception error) { owner.Report("quest-wake", error); } }
        }));
        conversation.Prompt.AddChoice(ItemDirectory.CreateEmptyItem("pcrepair_collection_quest_choice"), Text(key), "", selected, null);
    }
    internal void Close()
    {
        generation++;
        var previous = current; if (previous == null) return;
        if (previous.Client.mainDialogue?.ReferenceKey() == previous.Root.ReferenceKey()) previous.Client.mainDialogue = previous.Original;
        current = null;
    }
    private static Dialogue Line(StoreClient client, string key) => new Dialogue().SetText(client.displayName, Text(key));
    private static string Text(string key, params object[] values) => LanguageText.Get("collection.quests." + key, values);
}
