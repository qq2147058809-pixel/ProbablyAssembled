using System;
using System.Collections.Generic;
using System.Globalization;

namespace PCExpansion;

internal sealed partial class NpcCommerceRuntime
{
    private const string SecurityLargeSkippedTag = "PCREPAIR_SECURITY_SEIZURE_LARGE_SKIPPED";
    private const string SecuritySmallSkippedTag = "PCREPAIR_SECURITY_SEIZURE_SMALL_SKIPPED";
    private const string SecurityLastDayKey = "pcrepair.security_seizure.last_scheduled_day";

    internal void RestoreSecurity(PlayerStore store)
    {
        try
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
        catch (Exception ex) { Core.Log?.Error("读档恢复江白失败：" + ex); }
    }

    internal void StockSecurity(PlayerStore store, StoreClient client)
    {
        try
        {
            RequireOwner(store);
            if (!SecurityMerchantClients.IsMerchant(client) ||
                store.currentClientInstance?.GetClientBlueprint()?.ReferenceKey() != client.ReferenceKey() ||
                !driver.JiangbaiStory.AllowsOrdinary(store)) return;
            StockSecurityOne(store, client, SeizureBoxes.LargeId, "SECURITY_SEIZURE_LARGE", SecurityLargeSkippedTag);
            StockSecurityOne(store, client, SeizureBoxes.SmallId, "SECURITY_SEIZURE_SMALL", SecuritySmallSkippedTag);
        }
        catch (Exception ex) { Core.Log?.Error("江白上柜失败：" + ex); }
    }

    private void StockSecurityOne(PlayerStore store, StoreClient client,
        string id, string group, string skippedTag)
    {
        if (client.IsTag(skippedTag)) return;
        try
        {
            Stock(store, client, SecurityMerchantClients.StockTag, group,
                () => new List<string> { id }, 1, 1, candidate => candidate == id,
                configure: SeizureBoxes.PrepareStock,
                existingFilter: item => Core.Clean(item.identifier) == id);
        }
        catch (Exception ex)
        {
            if (SeizureBoxes.IsStockExhausted(ex) && !Pending)
            {
                client.AddTag(skippedTag);
                Core.Log?.Warning("江白本次来访少上一只" +
                    (id == SeizureBoxes.LargeId ? "大" : "小") + "盒：三次装箱均未完成。");
                return;
            }
            Core.Log?.Error("江白单盒上柜失败：" + ex);
        }
    }

    internal void QueueThursday(PlayerStore store)
    {
        try
        {
            RequireOwner(store);
            var day = StoreStation.GetDayCounter();
            if (!driver.JiangbaiStory.AllowsOrdinary(store) || day < 4 || day % 7 != 4) return;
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
        catch (Exception ex) { Core.Log?.Error("安排周四江白失败：" + ex); }
    }

    private static void RecordSecurityDay(PlayerStore store, string day)
    {
        store.modData ??= new System.Collections.Generic.Dictionary<string, string>();
        store.modData[SecurityLastDayKey] = day;
    }
}
