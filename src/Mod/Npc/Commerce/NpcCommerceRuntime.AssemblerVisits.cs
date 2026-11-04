using System;
using System.Globalization;
using PCExpansion.Logic.Npc;

namespace PCExpansion;

internal sealed partial class NpcCommerceRuntime
{
    private static bool VisitedToday(PlayerStore store, int day) =>
        store.modData != null && store.modData.ContainsKey(AssemblerClients.LastVisitedDayKey) &&
        store.modData[AssemblerClients.LastVisitedDayKey] == day.ToString(CultureInfo.InvariantCulture);

    // 用户要求合并普通装机佬的随机、橱窗及周五访问；电话装机佬使用另一 ID，不参与。
    private void MergeAssemblerVisits(PlayerStore store, StoreClientManager manager, int day)
    {
        var stack = manager.clientStack;
        if (stack == null) return;
        // 当前引用覆盖进场、在场及离场，不能仅检查 isClientArrived。
        var retained = AssemblerClients.IsLowerAssembler(store.currentClientInstance?.GetClientBlueprint()) ||
            VisitedToday(store, day);
        for (var i = 0; i < stack.Count;)
        {
            if (!AssemblerClients.IsLowerAssembler(stack[i])) { i++; continue; }
            if (retained) stack.RemoveAt(i);
            else { retained = true; i++; }
        }
    }

    internal void RecordLowerAssemblerArrival(PlayerStore store)
    {
        RequireOwner(store);
        if (!store.isClientArrived || !AssemblerClients.IsLowerAssembler(store.currentClientInstance?.GetClientBlueprint())) return;
        var day = StoreStation.GetDayCounter();
        if (store.modData == null)
            store.modData = new System.Collections.Generic.Dictionary<string, string>();
        // 仅真实到场记账；橱窗预览、造候选和原生拒绝入队均不消耗当天访问。
        store.modData[AssemblerClients.LastVisitedDayKey] = day.ToString(CultureInfo.InvariantCulture);
        if (store.storeClientManager != null) MergeAssemblerVisits(store, store.storeClientManager, day);
    }

    private static void PrioritizeFridayVisitor(StoreClientManager manager, StoreClient client)
    {
        var stack = manager.clientStack;
        if (stack == null) return;
        // Both GenerateClient postfix orders produce the same ordering:
        // existing inspectors, Friday assembler, then ordinary visitors.
        var inspectorCount = 0;
        for (var i = 0; i < stack.Count; i++)
        {
            var queued = stack[i];
            if (queued == null || Core.Clean(queued.identifier) != "securityInspector") continue;
            if (i != inspectorCount) { stack.RemoveAt(i); stack.Insert(inspectorCount, queued); }
            inspectorCount++;
        }
        stack.Insert(inspectorCount, client);
    }

    internal void ArrangeLowerAssembler(PlayerStore store, StoreClientManager manager)
    {
        try
        {
            RequireOwner(store);
            var day = StoreStation.GetDayCounter();
            if (!ReferenceEquals(store.storeClientManager, manager) || manager.clientStack == null) return;
            MergeAssemblerVisits(store, manager, day);
            if (!AssemblerCommerceRules.IsScheduledDay(day)) return;
            var dayValue = day.ToString(CultureInfo.InvariantCulture);
            var data = store.modData;
            var handled = data != null && data.ContainsKey(AssemblerClients.LastScheduledDayKey) && data[AssemblerClients.LastScheduledDayKey] == dayValue;

            var current = store.currentClientInstance?.GetClientBlueprint();
            var alreadyHere = AssemblerClients.IsLowerAssembler(current) || VisitedToday(store, day);
            StoreClient? existing = null;
            // 随机及橱窗生成在此时已结束；周五将已合并的普通装机佬提前。
            var stack = manager.clientStack;
            for (var i = stack.Count - 1; i >= 0; i--)
            {
                if (!AssemblerClients.IsLowerAssembler(stack[i])) continue;
                if (!alreadyHere && existing == null) existing = stack[i];
                stack.RemoveAt(i);
            }
            if (existing != null) PrioritizeFridayVisitor(manager, existing);
            if (handled) return;
            if (!alreadyHere && existing == null)
            {
                var client = AssemblerClients.CreateLowerLevelAssembler();
                manager.AddNextClient(client);
                RequireOwner(store);
                // 原版可能拒绝加入，不能将失败安排写成已完成。
                var queued = false;
                foreach (var candidate in stack)
                    if (candidate != null && candidate.ReferenceKey() == client.ReferenceKey()) { queued = true; break; }
                if (!queued) return;
                // AddNextClient may append or prepend. Reposition only after
                // the exact returned visitor is confirmed in the queue.
                for (var i = stack.Count - 1; i >= 0; i--)
                    if (stack[i]?.ReferenceKey() == client.ReferenceKey()) { stack.RemoveAt(i); break; }
                PrioritizeFridayVisitor(manager, client);
            }
            if (store.modData == null)
                store.modData = new System.Collections.Generic.Dictionary<string, string>();
            store.modData[AssemblerClients.LastScheduledDayKey] = dayValue;
            Core.Debug("[深空装机] 已安排周五装机佬，第 " + dayValue + " 天；同日随机及橱窗来访已合并。");
        }
        catch (Exception ex) { Core.Log?.Error("安排周五装机佬失败：" + ex); }
    }

}
