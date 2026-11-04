using System;
using System.Collections.Generic;
using System.Linq;
namespace PCExpansion.Logic.Npc;

/// <summary>Stage/date decisions and original-item facts; no native objects or publication.</summary>
internal static class LuoxiStoryRules
{
    internal class State
    {
        public string Phase { get; set; } = "new";
        public int AcceptedDay { get; set; } = -1;
        public int DueDay { get; set; } = -1;
        public string Visit { get; set; } = "";
        public string VisitKind { get; set; } = "";
        public bool Arrived { get; set; }
        public int LastVisitDay { get; set; } = -1;
        public bool RewardPending { get; set; }
    }
    internal static string VisitKind(State s, int day, bool eligible)
    {
        if (s.Phase is "success" or "failed" or "refused") return "";
        if (s.Phase == "new" && s.LastVisitDay < 1 && s.Visit.Length == 0 && !eligible) return "";
        if (s.Phase == "new") return "offer";
        if (s.Phase is "holding" or "first" && day >= s.DueDay) return "first";
        if (s.Phase is "grace" or "final" && day >= s.DueDay) return "final";
        return "";
    }
    internal static void Arrive(State s)
    {
        s.Arrived=true;
        if (s.VisitKind == "first" && s.Phase == "holding") s.Phase="first";
        if (s.VisitKind == "final" && s.Phase == "grace") s.Phase="final";
    }
    internal static void FinishVisit(State s, int day)
    {
        if (s.Phase == "first") { s.Phase="grace"; s.DueDay=checked(day+2); }
        else if (s.Phase == "final") s.Phase="failed";
        s.Visit=s.VisitKind=""; s.Arrived=false;
    }
    internal static bool ConfirmDelivery(State s, int day)
    {
        if (s.Phase != "delivery_pending") return false;
        if (day < 1) throw new InvalidOperationException("交付确认日无效。");
        var due=checked(day+3);
        s.Phase="holding"; s.AcceptedDay=day; s.DueDay=due;
        return true;
    }
    internal static void CompleteReturn(State s)
    {
        if (s.Phase == "success") return;
        if (s.Phase is not ("first" or "final")) throw new InvalidOperationException("归还完成阶段变化。");
        s.Phase="success"; s.RewardPending=true;
    }
    internal static string NotReady(State s, int day)
    {
        if (s.Phase == "first") { s.Phase="grace"; s.DueDay=checked(day+2); return "first_missing"; }
        if (s.Phase == "final") { s.Phase="failed"; return "failed"; }
        return "keeping";
    }
    internal static void ClaimReward(State s) { if (s.Phase == "success") s.RewardPending=false; }

    // Stable item identifiers include the component type and tier. Condition is
    // supplied from the complete current item; former identities/configurations
    // do not belong to the return contract.
    internal static bool MatchesGoods(string expectedIdentifier, int expectedCount, bool expectedBroken,
        string actualIdentifier, int actualCount, bool actualBroken, bool installed) =>
        expectedIdentifier == actualIdentifier && expectedCount == 1 && actualCount == 1 &&
        expectedBroken == actualBroken && !installed;
}
