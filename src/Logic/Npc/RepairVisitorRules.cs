using System;
using System.Globalization;

namespace PCExpansion.Logic.Npc;

/// <summary>Versioned, deterministic visit requirements. No inventory or cash ownership.</summary>
internal static class RepairVisitorRules
{
    internal const string FactionPrefix = "pcrepair.repair_visitor.v2/";
    internal static string IdentityForFaction(ComponentCatalog.Item broken, string faction)
    {
        if (!broken.Broken || broken.Owner.IsCase ||
            (faction != FactionCommerceRules.Lower && faction != FactionCommerceRules.Upper) ||
            !FactionCommerceRules.AllowsTier(faction, broken.Tier, int.MaxValue))
            throw new ArgumentException("Invalid repair visitor model/faction/tier.");
        // Freeze the starting budget; restoring never consults current prices.
        var budget = checked((int)Math.Min(int.MaxValue, Math.Max(1, ComponentCatalog.ValueFor(broken.Owner, broken.Tier, false) * 2)));
        if (faction == FactionCommerceRules.Upper) budget = checked(budget * 115 / 100);
        return FactionPrefix + broken.Id + "/" + budget.ToString(CultureInfo.InvariantCulture) + "/" + faction;
    }
    internal static string Faction(string id)
    {
        Read(id, out _);
        return id.Substring(FactionPrefix.Length).Split('/')[2];
    }
    internal static bool IsIdentity(string id) => id.StartsWith(FactionPrefix, StringComparison.Ordinal);

    internal static ComponentCatalog.Item Read(string id, out int budget)
    {
        if (!IsIdentity(id)) throw new ArgumentException("不是维修客身份。", nameof(id));
        var fields = id.Substring(FactionPrefix.Length).Split('/');
        var item = fields.Length == 3 ? ComponentCatalog.Find(fields[0]) : null;
        if (item == null || !item.Broken || item.Owner.IsCase ||
            !int.TryParse(fields[1], NumberStyles.None, CultureInfo.InvariantCulture, out budget) || budget <= 0)
            throw new InvalidOperationException("维修客需求身份无效，禁止重新抽取需求。");
        if ((fields[2] != FactionCommerceRules.Lower && fields[2] != FactionCommerceRules.Upper) ||
            !FactionCommerceRules.AllowsTier(fields[2], item.Tier, int.MaxValue))
            throw new InvalidOperationException("Invalid saved repair faction/tier; demand must not be rerolled.");
        return item;
    }

    internal static bool Matches(ComponentCatalog.Item broken, string identifier, int count, bool damaged,
        int actualTier, bool alreadyBought) => !alreadyBought && count == 1 && !damaged &&
        actualTier == broken.Tier && identifier == new ComponentCatalog.Item(broken.Owner, broken.Tier, false).Id;
}
