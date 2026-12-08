using System.Linq;

namespace PCExpansion;

internal sealed partial class ServerOrdersRuntime
{
    // Native arrival finishes stock before its 0.25-second automatic dialogue.
    // Configure that first dialogue from the already published offer result.
    internal void ConfigureDeliveryGreeting(Dialogue? dialogue)
    {
        var store = NativeGameAccess.ExistingStore;
        var client = store?.currentClientInstance?.GetClientBlueprint();
        if (dialogue == null || store == null || !ServerOrdersRuntime.IsDelivery(client) ||
            client!.mainDialogue == null || client.mainDialogue.ReferenceKey() != dialogue.ReferenceKey()) return;
        if (!adapter.Enabled || !Owns(store)) return;
        AssemblerClients.ApplyDeliveryBudget(client);
        var greeting = client.mainDialogue;
        var status = DescribeGreeting(store, client, out var failedOrders);
        switch (status)
        {
            case ServerOrderDisplay.GreetingStatus.Offered:
                var text = failedOrders == null
                    ? LanguageText.Get("serverroom.m2.delivery_greeting")
                    : LanguageText.Get("serverroom.m2.delivery_partial_failed", string.Join(", ",
                        failedOrders.Select(order => ServerRoomView.OrderProductName(ServerOrderCatalog.Product(order.Kind, order.ModelId), order.Tier))));
                greeting.SetText(client.displayName, text);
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


}
