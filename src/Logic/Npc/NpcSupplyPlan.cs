using System;
using System.Collections.Generic;
using System.Linq;

namespace PCExpansion.Logic.Npc;

internal static class NpcSupplyPlan
{
    internal sealed class Part
    {
        internal string Id { get; }
        internal string Kind { get; }
        internal int Tier { get; }
        internal bool Broken { get; }
        internal bool IsCase { get; }
        internal Part(string id, string kind, int tier, bool broken, bool isCase)
        { Id = id; Kind = kind; Tier = tier; Broken = broken; IsCase = isCase; }
    }
    private static readonly string[] Materials =
        { "nuts_metal", "common_electronic", "wire", "printer_plastic", "scrap_metal", "metal_ingot" };

    internal static bool Accepts(bool thief, Part part) =>
        !part.IsCase && (thief ? part.Tier >= 4 : !part.Broken && part.Tier <= 3);

    private static int SellerTier(Func<int, int, int> next)
    { var roll = next(0, 100); return roll < 50 ? 1 : roll < 80 ? 2 : 3; }

    internal static List<string> Create(bool thief, IReadOnlyList<Part> catalog, Func<int, int, int> next)
    {
        var plan = new List<string>();
        var partCount = thief ? next(2, 4) : next(1, 3);
        for (var i = 0; i < partCount; i++)
        {
            var tier = thief ? (next(0, 100) < 90 ? 4 : 5) : SellerTier(next);
            var broken = thief && i > 0 && next(0, 2) == 1;
            var parts = catalog.Where(part => !part.IsCase && part.Tier == tier && part.Broken == broken &&
                (!broken || part.Kind != "cpu" && part.Kind != "motherboard")).GroupBy(part => part.Kind).ToArray();
            if (parts.Length == 0) throw new InvalidOperationException("电脑供应者可选配件不足。");
            var category = parts[next(0, parts.Length)];
            var first = category.First();
            var id = first.Id;
            if (category.Skip(1).Any())
            {
                var type = ComponentCatalog.Find(id)!.Owner;
                id = ComponentCatalog.PickModel(type, tier, maximum => next(0, maximum)).Identifier(broken);
            }
            plan.Add(id);
        }
        if (!thief)
        {
            var cpuTier = SellerTier(next);
            var cpus = catalog.Where(part => part.Kind == "cpu" && part.Tier == cpuTier && !part.Broken).ToArray();
            if (cpus.Length == 0) throw new InvalidOperationException("电脑材料卖家可选CPU不足。");
            plan.Add(ComponentCatalog.AmdEnabled ? ComponentCatalog.PickModel(ComponentCatalog.Find(cpus[0].Id)!.Owner,
                cpuTier, count => next(0, count)).IntactId : cpus[next(0, cpus.Length)].Id);
            var materials = new List<string> { "wire", "printer_plastic", "scrap_metal", "metal_ingot" };
            for (var i = materials.Count - 1; i > 0; i--)
            { var j = next(0, i + 1); (materials[i], materials[j]) = (materials[j], materials[i]); }
            plan.Add("nuts_metal"); plan.Add("common_electronic");
            plan.Add(materials[0]); plan.Add(materials[1]);
        }
        Validate(thief, plan, catalog);
        return plan;
    }

    internal static void ValidateOffer(IReadOnlyList<string> plan, int minimum, int maximum, Func<string, bool> accepts)
    {
        if (plan.Count < minimum || plan.Count > maximum) throw new InvalidOperationException("NPC货单数量无效。");
        foreach (var id in plan)
            if (string.IsNullOrEmpty(id) || !accepts(id)) throw new InvalidOperationException("NPC货单商品无效：" + id);
    }

    internal static void Validate(bool thief, IReadOnlyList<string> plan, IReadOnlyList<Part> catalog)
    {
        if (thief ? plan.Count < 2 || plan.Count > 3 : plan.Count < 6 || plan.Count > 7)
            throw new InvalidOperationException("电脑供应者货单数量无效。");
        var partCount = thief ? plan.Count : plan.Count - 4;
        for (var i = 0; i < partCount; i++)
        {
            var part = catalog.FirstOrDefault(value => value.Id == plan[i]);
            if (part == null || !Accepts(thief, part) || thief &&
                (i == 0 && part.Broken || part.Broken && (part.Kind == "cpu" || part.Kind == "motherboard")))
                throw new InvalidOperationException("电脑供应者货单配件不符合供货范围。");
        }
        if (thief) return;
        var cpu = catalog.FirstOrDefault(value => value.Id == plan[partCount - 1]);
        if (cpu == null || cpu.Kind != "cpu" || cpu.Broken || cpu.Tier is < 1 or > 3)
            throw new InvalidOperationException("电脑材料卖家货单缺少额外完好CPU。");
        var materials = new HashSet<string>(StringComparer.Ordinal);
        for (var i = partCount; i < plan.Count; i++)
            if (Array.IndexOf(Materials, plan[i]) < 0 || !materials.Add(plan[i]))
                throw new InvalidOperationException("电脑材料卖家货单材料无效或重复。");
        if (!materials.Contains("nuts_metal") || !materials.Contains("common_electronic"))
            throw new InvalidOperationException("电脑材料卖家货单缺少螺丝或电子零件。");
    }
}
