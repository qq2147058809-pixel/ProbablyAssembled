using System;
using System.Collections.Generic;
using System.Linq;
using PCExpansion.Logic.Npc;
namespace PCExpansion;

internal static class NpcSupplyState
{
    internal const string PlanPrefix = "PCREPAIR_COMPUTER_MATERIAL_PLAN_";
    internal const string PostedPrefix = "PCREPAIR_COMPUTER_MATERIAL_POSTED_";
    internal const string StockedTag = "PCREPAIR_COMPUTER_MATERIAL_STOCKED";
    internal const string PlanReadyTag = "PCREPAIR_COMPUTER_SUPPLIER_PLAN_READY";
    internal const string BatchPrefix = "PCREPAIR_COMPUTER_SUPPLIER_BATCH_";
    internal static NpcSupplyPlan.Part[] Catalog() => ComponentCatalog.AllItems().Select(spec =>
        new NpcSupplyPlan.Part(spec.Id, spec.Owner.Tag == ComponentCatalog.CpuTag ? "cpu" :
            spec.Owner.Tag == ComponentCatalog.MotherboardTag ? "motherboard" : spec.Owner.Tag,
            spec.Tier, spec.Broken, spec.Owner.IsCase)).ToArray();

    internal static List<string> ReadPlan(StoreClient client)
    {
        var plan = new List<string>();
        var ended = false;
        for (var slot = 0; slot < 7; slot++)
        {
            var prefix = PlanPrefix + slot + "_";
            string? id = null;
            if (client.tag != null)
                foreach (var tag in client.tag)
                {
                    var value = Core.Clean(tag);
                    if (!value.StartsWith(prefix, StringComparison.Ordinal)) continue;
                    if (id != null) throw new InvalidOperationException("电脑供应者货单槽位重复，保留原记录。");
                    id = value.Substring(prefix.Length);
                }
            if (id == null) { ended = true; continue; }
            if (ended || string.IsNullOrEmpty(id)) throw new InvalidOperationException("电脑供应者货单有缺失槽位。");
            plan.Add(id);
        }
        return plan;
    }
    internal static string BatchId(StoreClient client, bool create = true)
    {
        string? id = null;
        if (client.tag != null)
            foreach (var tag in client.tag)
            {
                var value = Core.Clean(tag);
                if (!value.StartsWith(BatchPrefix, StringComparison.Ordinal)) continue;
                if (id != null) throw new InvalidOperationException("电脑供应者批次重复。");
                id = value.Substring(BatchPrefix.Length);
                if (!Guid.TryParseExact(id, "N", out _)) throw new InvalidOperationException("电脑供应者批次无效。");
            }
        if (id != null) return id;
        if (!create) throw new InvalidOperationException("已介绍电脑供应者缺少既有批次，禁止补造货单。");
        id = Guid.NewGuid().ToString("N");
        client.AddTag(BatchPrefix + id);
        return id;
    }

}
