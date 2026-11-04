using System;

namespace PCExpansion;

internal sealed partial class NpcCommerceRuntime
{
    private long introductionGeneration;
    internal void InvalidateIntroductions() => introductionGeneration = unchecked(introductionGeneration + 1);

    // Native factories also execute before restoration has bound a Driver.
    // Capture the runtime only when this particular terminal starts.
    internal static void BindIntroduction(StoreClient client, Dialogue root, Dialogue terminal,
        Action<NpcCommerceRuntime, StoreClient> introduce)
    {
        var armed = false;
        NpcCommerceRuntime? runtime = null;
        PlayerStore? owner = null;
        var displayedMain = UiReference.Zero;
        string? run = null;
        var slot = 0;
        long expectedGeneration = 0;
        terminal.SetStartAction((Action)(() =>
        {
            armed = false;
            var store = PlayerStore.Instance;
            var current = WorkroomDriver.Current?.NpcCommerce;
            if (store == null || current == null || !current.OwnerCurrent ||
                !ReferenceEquals(current.owner, store) || !store.isClientArrived ||
                store.currentClientInstance?.GetClientBlueprint()?.ReferenceKey() != client.ReferenceKey()) return;
            runtime = current; owner = store; run = store.runID; slot = store.saveSlotId;
            displayedMain = client.mainDialogue?.ReferenceKey() ?? UiReference.Zero;
            expectedGeneration = current.introductionGeneration; armed = true;
        }));
        terminal.SetEndAction((Action)(() =>
        {
            if (!armed) return;
            armed = false;
            var store = PlayerStore.Instance;
            var original = runtime;
            if (original == null || !original.OwnerCurrent ||
                original.introductionGeneration != expectedGeneration || store == null ||
                !ReferenceEquals(store, owner) || store.runID != run || store.saveSlotId != slot ||
                !store.isClientArrived ||
                store.currentClientInstance?.GetClientBlueprint()?.ReferenceKey() != client.ReferenceKey() ||
                (client.mainDialogue?.ReferenceKey() != root.ReferenceKey() &&
                 client.mainDialogue?.ReferenceKey() != displayedMain) || client.isIntroduced) return;
            introduce(original, client);
        }));
    }

    internal void IntroduceSupplier(StoreClient client)
    {
        try
        {
            if (!NpcSupplier.IsSupplier(client)) return;
            var store = owner ?? throw new InvalidOperationException("电脑材料卖家介绍尚未接入原会话。");
            RequireOwner(store);
            StockSupplier(client);
            RequireOwner(store);
            client.OnIntroduced();
        }
        catch (Exception ex) { Core.Log?.Error("电脑材料卖家开始交易失败：" + ex); }
    }

    internal void IntroduceSecurity(StoreClient client)
    {
        try
        {
            if (!SecurityMerchantClients.IsMerchant(client)) return;
            var store = owner ?? throw new InvalidOperationException("江白介绍尚未接入原会话。");
            RequireOwner(store);
            StockSecurity(store, client);
            RequireOwner(store);
            client.OnIntroduced();
        }
        catch (Exception ex) { Core.Log?.Error("江白开始交易失败：" + ex); }
    }
}
