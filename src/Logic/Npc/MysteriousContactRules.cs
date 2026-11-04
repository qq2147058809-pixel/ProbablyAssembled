using System;
using System.Collections.Generic;

namespace PCExpansion.Logic.Npc;

/// <summary>27571 only clears current suspected crime and records an absolute ten-day cooldown.</summary>
internal static class MysteriousContactRules
{
    internal static int Remaining(int readyDay, int day) => readyDay < 0 ? 0 : Math.Max(0, readyDay - day);

    internal static bool HasWork(IReadOnlyList<int> crimes, int evidence)
    {
        if (evidence != 0) return true;
        for (var i = 0; i < crimes.Count; i++)
            if (crimes[i] != 0) return true;
        return false;
    }

    internal static int CreateReadyDay(int day)
    {
        if (day < 1) throw new InvalidOperationException("当前游戏日无效。");
        return checked(day + 10);
    }
}
