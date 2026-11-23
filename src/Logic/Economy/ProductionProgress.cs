using System;

namespace PCExpansion;

internal static class ProductionProgress
{
    private static readonly int[] quality = { 0, 8, 16, 24, 32, 48, 64, 72 };
    private static readonly int[] recovery = { 0, 15, 24, 32, 45, 66, 86, 100 };
    internal static int Yield(int basis, int q)
    {
        if (basis < 0 || basis > 100) throw new ArgumentOutOfRangeException(nameof(basis));
        if (q >= 72) return 100;
        double healed;
        if (q < 0) healed = q / 48d;
        else
        {
            var i = 0;
            while (quality[i + 1] <= q) i++;
            healed = (recovery[i] + (recovery[i + 1] - recovery[i]) * (q - quality[i]) / (double)(quality[i + 1] - quality[i])) / 100d;
        }
        return Math.Max(0, Math.Min(99, (int)Math.Ceiling(basis + (100 - basis) * healed)));
    }
    internal static int Expected(int count, int percent) => checked((count * percent + 99) / 100);
    internal static int Required(ProductionRecipe recipe, int count) => checked(recipe.WorkPoints * count);
}
