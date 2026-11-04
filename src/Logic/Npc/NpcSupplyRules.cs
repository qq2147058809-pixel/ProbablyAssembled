using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace PCExpansion.Logic.Npc;

internal static class NpcSupplyRules
{
    internal static int FirstDay(bool thief) => thief ? 12 : 5;
    internal static int Chance(bool thief, bool sign) => thief ? sign ? 30 : 15 : sign ? 75 : 30;

    internal static bool Roll(string run, int day, string id, int chance)
    {
        using var sha = SHA256.Create();
        var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes("PCREPAIR_SUPPLIER_V1\n" + run + "\n" +
            day.ToString(CultureInfo.InvariantCulture) + "\n" + id));
        var value = (uint)bytes[0] | (uint)bytes[1] << 8 | (uint)bytes[2] << 16 | (uint)bytes[3] << 24;
        return value < (1UL << 32) * (ulong)chance / 100;
    }
}
