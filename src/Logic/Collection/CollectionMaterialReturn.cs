using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace PCExpansion;

// Receives the exact serialized seed from Mod; no JSON or item representation belongs here.
internal static class CollectionMaterialReturn
{
    internal static string? Choose(string seed, IReadOnlyList<KeyValuePair<string, int>> sortedRecipe, int chance)
    {
        if (chance is < 0 or > 100 || sortedRecipe.Count == 0 || sortedRecipe.Any(pair => pair.Value <= 0))
            throw new InvalidOperationException("材料返还概率或数量无效。");
        var recipe = sortedRecipe;
        if (Uniform(seed, "chance", 100) >= chance) return null;
        var total = recipe.Aggregate(0, (sum, value) => checked(sum + value.Value));
        var unit = Uniform(seed, "material", total);
        foreach (var requirement in recipe)
        {
            if (unit < requirement.Value) return requirement.Key;
            unit -= requirement.Value;
        }
        throw new InvalidOperationException("返料加权抽取越界。");
    }

    // Rejection sampling avoids modulo bias for both 10% and quantity weighting.
    internal static int MapSample(uint sample, int bound)
    {
        if (bound <= 0) throw new ArgumentOutOfRangeException(nameof(bound));
        var limit = (1UL << 32) / (uint)bound * (uint)bound;
        return sample < limit ? (int)(sample % (uint)bound) : -1;
    }

    internal static int Uniform(string seed, string purpose, int bound)
    {
        for (var counter = 0; ; counter = checked(counter + 1))
        {
            using var hash = SHA256.Create();
            var digest = hash.ComputeHash(Encoding.UTF8.GetBytes(seed + "\n" + purpose + "\n" +
                counter.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            for (var offset = 0; offset < digest.Length; offset += sizeof(uint))
            {
                var mapped = MapSample((uint)(digest[offset] | digest[offset + 1] << 8 | digest[offset + 2] << 16 | digest[offset + 3] << 24), bound);
                if (mapped >= 0) return mapped;
            }
        }
    }
}
