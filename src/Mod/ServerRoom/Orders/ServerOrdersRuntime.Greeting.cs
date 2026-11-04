using System;

namespace PCExpansion;

internal sealed partial class ServerOrdersRuntime
{
    // Native arrival finishes stock before its 0.25-second automatic dialogue.
    // Configure that first dialogue from the already published offer result.
    internal void ConfigureDeliveryGreeting(Dialogue? dialogue)
    {
        try
        {
            var store = PlayerStore.Instance;
            var client = store?.currentClientInstance?.GetClientBlueprint();
            if (dialogue == null || store == null || !ServerOrdersRuntime.IsDelivery(client) ||
                client!.mainDialogue == null || client.mainDialogue.ReferenceKey() != dialogue.ReferenceKey()) return;
            if (!Owns(store)) return;
            AssemblerClients.ApplyDeliveryBudget(client);
            var greeting = client.mainDialogue;
            var status = Greeting(store, client);
            switch (status)
            {
                case ServerOrderDisplay.GreetingStatus.Offered:
                    greeting.SetText(client.displayName, LanguageText.Get("serverroom.m2.delivery_greeting"));
                    greeting.SetNextDialogue(new Dialogue().SetText(client.displayName,
                        LanguageText.Get("serverroom.m2.delivery_personal")));
                    break;
                case ServerOrderDisplay.GreetingStatus.CounterFull:
                    greeting.SetText(client.displayName, LanguageText.Get("serverroom.m2.delivery_counter_full"));
                    greeting.nextDialogue = null;
                    break;
                default:
                    greeting.SetText(client.displayName, LanguageText.Get("serverroom.m2.delivery_stock_failed"));
                    greeting.nextDialogue = null;
                    break;
            }
            WorkroomDriver.Current?.LuoxiStory.ApplyDiscount(client);
        }
        catch (Exception ex) { Core.Log?.Warning("洛夕送货开场白暂未确认：" + ex); }
    }


}
