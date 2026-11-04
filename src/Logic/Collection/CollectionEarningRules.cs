using System.Security.Cryptography;
using System.Text;

namespace PCExpansion.Logic.Collection;

internal readonly struct CollectionChance
{
    internal readonly string Slug;
    internal readonly int Percent, Pity;
    internal CollectionChance(string slug, int percent, int pity) { Slug = slug; Percent = percent; Pity = pity; }
}
internal static class CollectionEarningRules
{
    internal static bool Hit(string seed, string source, string slug, int percent)
    {
        using var hash = SHA256.Create();
        var bytes = hash.ComputeHash(Encoding.UTF8.GetBytes(seed + "|" + source + "|" + slug));
        var value = (uint)(bytes[0] | bytes[1] << 8 | bytes[2] << 16 | bytes[3] << 24);
        return value % 100 < percent;
    }
    internal static bool Attempt(bool alreadyReserved, int previous, string seed, string source, CollectionChance chance) =>
        !alreadyReserved && (previous + 1 >= chance.Pity || Hit(seed, source, chance.Slug, chance.Percent));
    internal static CollectionChance Box(int tier, int day, bool previouslyObtainedAda)
    {
        if (tier == 4 && day >= 20) return new CollectionChance("ryzen_9800x3d", 8, 8);
        if (tier == 5)
        {
            if (previouslyObtainedAda && day >= 40) return new CollectionChance("bridal_miku", 5, 12);
            if (!previouslyObtainedAda && day >= 25) return new CollectionChance("rtx6000_ada", 8, 8);
        }
        return new CollectionChance("", 0, 0);
    }
    internal static bool CanScavenge(int previousCount) => previousCount < 3;
    internal static bool ScavengingEligible(string slug, int day) => slug == "tactical_690" ? day >= 3 : slug == "e5_2666v3" && day >= 5;
    // This reads counts before inserting the threshold visit, as the original contract does.
    internal static bool FoodEligible(int day, int oldVisits, int distinctDays) => day >= 45 && oldVisits >= 10 && distinctDays >= 5;
    internal static long Paid(bool buy, int beforeCash, int afterCash, long childrenDelta) =>
        (buy ? -1L : 1L) * ((long)afterCash - beforeCash - childrenDelta);
}
