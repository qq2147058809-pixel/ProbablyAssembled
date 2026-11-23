using System;
using System.Collections.Generic;
using System.Globalization;

namespace PCExpansion;

internal sealed partial class NpcCommerceRuntime
{
    private const string SecurityLastDayKey = "pcrepair.security_seizure.last_scheduled_day";

    internal void RestoreSecurity(PlayerStore store)
    {
        RequireOwner(store);
        SecurityMerchantClients.EnsureRegistered();
        var current = store.currentClientInstance?.GetClientBlueprint();
        if (SecurityMerchantClients.IsMerchant(current))
        {
            current!.AddBasicDialog();
            if (!current.isIntroduced) SecurityMerchantClients.ConfigureDialogue(current);
            if (store.isClientArrived) StockSecurity(store, current);
        }
        var stack = store.storeClientManager?.clientStack;
        if (stack != null)
            foreach (var client in stack)
                if (SecurityMerchantClients.IsMerchant(client) && !client.isIntroduced)
                    SecurityMerchantClients.ConfigureDialogue(client);
    }

    internal void StockSecurity(PlayerStore store, StoreClient client)
    {
        RequireOwner(store);
        if (!SecurityMerchantClients.IsMerchant(client) ||
            store.currentClientInstance?.GetClientBlueprint()?.ReferenceKey() != client.ReferenceKey() ||
            !driver.JiangbaiStory.AllowsOrdinary(store)) return;
        var failures = new List<Exception>();
        try { StockSecurityOne(store, client, SeizureBoxes.LargeId, "SECURITY_SEIZURE_LARGE"); }
        catch (Exception error) { failures.Add(error); }
        try { StockSecurityOne(store, client, SeizureBoxes.SmallId, "SECURITY_SEIZURE_SMALL"); }
        catch (Exception error) { failures.Add(error); }
        if (failures.Count != 0) throw new AggregateException("江白供货未完成。", failures);
    }

    private void StockSecurityOne(PlayerStore store, StoreClient client, string id, string group)
    {
        Stock(store, client, SecurityMerchantClients.StockTag, group,
            () => new List<string> { id }, 1, 1, candidate => candidate == id,
            configure: SeizureBoxes.PrepareStock,
            existingFilter: item => Core.Clean(item.identifier) == id);
    }

    internal void QueueThursday(PlayerStore store)
    {
        RequireOwner(store);
        var day = StoreStation.GetDayCounter();
        if (!driver.JiangbaiStory.AllowsOrdinary(store) || day < 11 || day % 7 != 4) return;
        var manager = store.storeClientManager;
        var stack = manager?.clientStack;
        if (manager == null || stack == null) return;
        SecurityMerchantClients.EnsureRegistered();
        var text = day.ToString(CultureInfo.InvariantCulture);
        var current = store.currentClientInstance?.GetClientBlueprint();
        if (SecurityMerchantClients.IsMerchant(current)) { RecordSecurityDay(store, text); return; }
        StoreClient? existing = null;
        for (var i = stack.Count - 1; i >= 0; i--)
        {
            if (!SecurityMerchantClients.IsMerchant(stack[i])) continue;
            existing ??= stack[i];
            stack.RemoveAt(i);
        }
        if (existing != null)
        {
            stack.Insert(0, existing);
            RecordSecurityDay(store, text);
            return;
        }
        if (store.modData != null && store.modData.ContainsKey(SecurityLastDayKey) &&
            store.modData[SecurityLastDayKey] == text) return;
        var client = SecurityMerchantClients.Create();
        manager.AddNextClient(client);
        for (var i = stack.Count - 1; i >= 0; i--)
        {
            if (stack[i] == null || stack[i].ReferenceKey() != client.ReferenceKey()) continue;
            stack.RemoveAt(i);
            stack.Insert(0, client);
            RecordSecurityDay(store, text);
            Core.Debug("[治安收缴] 江白已排在周四队首：第 " + text + " 天。");
            return;
        }
        Core.Log?.Warning("江白入队未确认，保留次日重试资格。");
    }

    private static void RecordSecurityDay(PlayerStore store, string day)
    {
        store.modData ??= new System.Collections.Generic.Dictionary<string, string>();
        store.modData[SecurityLastDayKey] = day;
    }
}
