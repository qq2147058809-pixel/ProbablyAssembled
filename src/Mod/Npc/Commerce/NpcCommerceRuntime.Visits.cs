using System;
using System.Globalization;
using PCExpansion.Logic.Npc;
namespace PCExpansion;

internal sealed partial class NpcCommerceRuntime
{
    private const string SellerDecisionKey = "pcrepair.computer_supplier.seller_day";
    private const string ThiefDecisionKey = "pcrepair.computer_supplier.thief_day";
    private static bool Present(PlayerStore store, StoreClientManager manager, string id)
    {
        var current = store.currentClientInstance?.GetClientBlueprint();
        if (store.isClientArrived && current != null && Core.Clean(current.identifier) == id) return true;
        foreach (var client in manager.clientStack)
            if (client != null && Core.Clean(client.identifier) == id) return true;
        return false;
    }

    private void ArrangeOne(PlayerStore store, StoreClientManager manager, int day,
        string run, string id, string key, int firstDay, int chance)
    {
        if (day < firstDay) return;
        var owner = store.ReferenceKey(); var slot = store.saveSlotId;
        void RequireSession()
        {
            if (!OwnerCurrent || !PlayerStore.IsInstanceExist() || PlayerStore.Instance == null || PlayerStore.Instance.ReferenceKey() != owner ||
                PlayerStore.Instance.runID != run || PlayerStore.Instance.saveSlotId != slot || StoreStation.GetDayCounter() != day)
                throw new InvalidOperationException("电脑供应者安排期间存档或日期已变化。");
        }
        RequireSession();
        store.modData ??= new System.Collections.Generic.Dictionary<string, string>();
        var data = store.modData;
        var dayText = day.ToString(CultureInfo.InvariantCulture);
        var chosen = false; var queued = false; var recorded = false;
        if (data.ContainsKey(key))
        {
            var parts = Core.Clean(data[key]).Split(':');
            if (parts.Length != 3 || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var priorDay) ||
                (parts[1] != "0" && parts[1] != "1") || (parts[2] != "0" && parts[2] != "1") ||
                parts[1] == "0" && parts[2] == "1")
                throw new InvalidOperationException("电脑供应者每日记录无效，保留原记录。");
            if (priorDay == day)
            { recorded = true; chosen = parts[1] == "1"; queued = parts[2] == "1"; }
        }
        if (Present(store, manager, id))
        {
            RequireSession();
            data[key] = dayText + ":1:1";
            return;
        }
        if (!recorded)
        {
            chosen = NpcSupplyRules.Roll(run, day, id, chance);
            // 失败结果也保存；工厂或入队失败保持成功决定，重试不重新抽。
            data[key] = dayText + (chosen ? ":1:0" : ":0:0");
            Core.Debug("电脑供应者第" + dayText + "天判定：" + id + "，概率=" + chance + "%，结果=" + chosen);
        }
        if (!chosen || queued) return;
        var client = NpcSupplier.Create(id);
        RequireSession();
        try { manager.AddClient(client); }
        finally
        {
            RequireSession();
            foreach (var actual in manager.clientStack)
                if (actual != null && actual.ReferenceKey() == client.ReferenceKey())
                {
                    data[key] = dayText + ":1:1";
                    Core.Debug("[深空装机] 已在当日来客队尾加入" + client.displayName + "，第" + dayText + "天。");
                    break;
                }
        }
    }

    internal void OnShutterOpened(PlayerStore store)
    {
        if (arranging || stocking) return;
        RequireOwner(store);
        arranging = true;
        try
        {
            if (!PlayerStore.IsInstanceExist() || PlayerStore.Instance == null || PlayerStore.Instance.ReferenceKey() != store.ReferenceKey()) return;
            var manager = store.storeClientManager;
            var run = store.runID;
            var day = StoreStation.GetDayCounter();
            if (manager == null || manager.clientStack == null || string.IsNullOrEmpty(run) || day < 5) return;
            NpcSupplier.EnsureRegistered();
            var sign = ShowcaseHelper.IsShowcaseContainItemById(NpcItemDefinitions.ComputerSignId);
            try { ArrangeOne(store, manager, day, run, NpcSupplier.SellerId, SellerDecisionKey, NpcSupplyRules.FirstDay(false),
                NpcSupplyRules.Chance(false, sign)); }
            catch (Exception ex) { Core.Log?.Error("安排电脑材料卖家失败：" + ex); }
            try { ArrangeOne(store, manager, day, run, NpcSupplier.ThiefId, ThiefDecisionKey, NpcSupplyRules.FirstDay(true),
                NpcSupplyRules.Chance(true, sign)); }
            catch (Exception ex) { Core.Log?.Error("安排电脑配件小偷失败：" + ex); }
        }
        catch (Exception ex) { Core.Log?.Error("电脑供应者每日安排失败：" + ex); }
        finally { arranging = false; }
    }

}
