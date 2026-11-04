using System;
using System.Collections.Generic;

namespace PCExpansion.Logic.Collection;

internal static class CollectionQuestRules
{
    internal static string Slug(string name) => name switch
    {
        "miku" => "miku_plush", "toolbox" => "luoxi_toolbox", "xiya" => "golden_xiya",
        _ => throw new ArgumentException("Unknown collection commission.", nameof(name))
    };
    internal static int Limit(string name) => name == "toolbox" ? 3 : 1;
    internal static bool Eligible(string name, int day, int materialRepairs, bool bareCaseT3Repaired) => name switch
    {
        "miku" => day >= 7 && materialRepairs >= 1,
        "toolbox" => day >= 15 && bareCaseT3Repaired,
        "xiya" => day >= 45,
        _ => false
    };
    internal static bool CanAct(string name, string phase, CollectionQuestAction action) => action switch
    {
        CollectionQuestAction.Accept => phase == "offer",
        CollectionQuestAction.Return or CollectionQuestAction.Cancel => phase == "holding",
        CollectionQuestAction.Claim => phase == "reward",
        _ => false
    };
    internal static string AfterReturn(string name, int completed, bool cancel) =>
        cancel || completed + 1 < Limit(name) ? "offer" : "reward";
    internal static bool DirectReward(string slug, int day, int repairs, int intact, int sold) => slug switch
    {
        "blue_fish" => day >= 12 && repairs >= 20,
        "seven_dreams" => day >= 55 && intact >= 10,
        "sponsor_4070" => day >= 45 && sold >= 5,
        _ => false
    };
    internal static string Model(string id) => id.EndsWith("_broken", StringComparison.Ordinal) ? id.Substring(0, id.Length - 7) : id;
    internal static bool SameLoan(int count, string originalModel, string actualModel, bool actualBroken,
        bool intact, bool actualMachine = false) =>
        count == 1 && originalModel == actualModel && !actualMachine && (!intact || !actualBroken);
    internal static IReadOnlyList<string> ServerParts { get; } = Array.AsReadOnly(new[]
    {
        "pcrepair.server_case_t4", "pcrepair.component_cpu_t4", "pcrepair.component_ram_t4"
    });
    internal static bool ServerPartMatches(string required, string identifier, int count, bool protectedItem,
        bool intact, bool separate, long capacity) =>
        required == identifier && count == 1 && !protectedItem && intact && separate &&
        (required != "pcrepair.component_ram_t4" || capacity == 48);
}
