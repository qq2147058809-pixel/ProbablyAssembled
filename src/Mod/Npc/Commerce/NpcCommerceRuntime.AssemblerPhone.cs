using System;

namespace PCExpansion;

internal sealed partial class NpcCommerceRuntime
{
    internal bool HasAssemblerContact(PlayerStore store)
    {
        if (!ReferenceEquals(owner, store) || !OwnerCurrent) return false;
        try
        {
            if (store.modData != null && store.modData.TryGetValue(AssemblerClients.UnlockKey, out var value) && value == "1")
                return true;
            // Only an actually owned card may backfill access. Dial history is
            // not evidence, and discarding the card never removes this unlock.
            return store.IsPlayerOwnThisItem(NpcItemDefinitions.ContactCardId) && UnlockAssemblerContact(store);
        }
        catch (Exception ex)
        {
            Core.Log?.Warning("读取 0504 永久解锁状态失败：" + ex.Message);
            return false;
        }
    }

    internal bool UnlockAssemblerContact(PlayerStore store)
    {
        try
        {
            RequireOwner(store);
            store.modData ??= new System.Collections.Generic.Dictionary<string, string>();
            if (store.modData.TryGetValue(AssemblerClients.UnlockKey, out var value) && value == "1") return true;
            store.modData[AssemblerClients.UnlockKey] = "1";
            Core.Debug("[深空装机] 当前存档已永久解锁 0504；名片丢失不再影响联系。");
            return true;
        }
        catch (Exception ex)
        {
            Core.Log?.Error("保存 0504 永久解锁状态失败：" + ex);
            return false;
        }
    }

    internal bool IsAssemblerAlreadyAtStore(PlayerStore store)
    {
        if (!ReferenceEquals(owner, store) || !OwnerCurrent) return false;
        var current = store.currentClientInstance?.GetClientBlueprint();
        if (AssemblerClients.IsPhoneAssembler(current) && !ServerOrdersRuntime.IsDelivery(current)) return true;
        var queued = store.storeClientManager?.clientStack;
        if (queued != null) foreach (var client in queued)
            if (AssemblerClients.IsPhoneAssembler(client) && !ServerOrdersRuntime.IsDelivery(client)) return true;
        return false;
    }

    internal AssemblerHooks.PhoneCallReceipt? BeginAssemblerPhone(PhoneUIManager phone, long number)
    {
        if (number != AssemblerClients.PhoneNumber || owner == null || !OwnerCurrent ||
            owner.PhoneClientDict == null || !owner.PhoneClientDict.TryGetValue(number, out var contact) ||
            !AssemblerClients.IsPhoneContact(contact)) return null;
        // Missing numbers remain a native early return; do not register a
        // replacement after Start and mistake that failed call for a connection.
        var manager = DialoguePhoneUIManager.Instance;
        if (manager == null) return null;
        return new AssemblerHooks.PhoneCallReceipt(this, owner, run, slot, phone, contact,
            manager, manager.NpcNative().conversationEpoch);
    }

    internal void FinishAssemblerPhone(AssemblerHooks.PhoneCallReceipt call, bool ran)
    {
        try
        {
            if (!ran || !ReferenceEquals(call.Runtime, this) || !ReferenceEquals(owner, call.Owner) ||
                !OwnerCurrent || run != call.Run || slot != call.Slot ||
                !ReferenceEquals(PhoneUIManager.Instance, call.Phone) || !call.Phone.NpcNative().isTalking ||
                call.Phone.NpcNative().currentNumber != AssemblerClients.PhoneNumber ||
                !ReferenceEquals(call.Phone.currentPhoneClient, call.Contact) ||
                !ReferenceEquals(DialoguePhoneUIManager.Instance, call.Manager) || call.Manager.currentDialog == null ||
                call.Manager.NpcNative().conversationEpoch != unchecked(call.Epoch + 1)) return;
            var store = call.Owner;
            var contact = call.Contact;
            if (contact.phoneState == StorePhoneClient.PhoneState.Cooldown) return;
            if (IsAssemblerAlreadyAtStore(store))
            {
                contact.UseService();
                Core.Debug("[深空装机] 装机佬已在访客队列中，本次电话仍按原版规则进入三天冷却。");
                return;
            }
            var manager = store.storeClientManager;
            if (manager == null)
            {
                Core.Log?.Warning("电话已接通，但访客队列尚未就绪；未消耗装机佬冷却。");
                return;
            }
            var client = AssemblerClients.CreatePhoneAssembler();
            manager.AddNextClient(client);
            var queued = false;
            var stack = manager.clientStack;
            if (stack != null) foreach (var candidate in stack)
                if (candidate != null && candidate.ReferenceKey() == client.ReferenceKey()) { queued = true; break; }
            if (!queued || !ReferenceEquals(owner, store) || !OwnerCurrent || run != call.Run || slot != call.Slot)
            {
                Core.Log?.Warning("0504 来客未确认进入当前队列，未消耗三天冷却。");
                return;
            }
            try { driver.ServerOrders.PrioritizeQueued(store); }
            catch (Exception ex) { Core.Log?.Warning("0504 后送货队首调整暂未完成，稍后重试：" + ex); }
            contact.UseService();
            Core.Debug("[深空装机] 0504 电话已接通，装机佬已加入来客队列，原版三天冷却已启动。");
        }
        catch (Exception ex) { Core.Log?.Error("[深空装机] 处理 0504 电话来客失败：" + ex); }
    }
}
