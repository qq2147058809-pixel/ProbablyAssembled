using System;
namespace PCExpansion.Logic.Npc;

/// <summary>Jiangbai's calendar, visibility and reputation decisions; native readbacks are supplied facts.</summary>
internal static class JiangbaiStoryRules
{
    internal sealed class State
    {
        public string Phase { get; set; } = "new";
        public int AcceptedDay { get; set; } = -1;
        public int DueDay { get; set; } = -1;
        public double Deducted { get; set; }
        public double ReputationBefore { get; set; }
        public double ReputationTarget { get; set; }
        public string Visit { get; set; } = "";
        public string VisitKind { get; set; } = "";
        public bool Arrived { get; set; }
        public int LastVisitDay { get; set; } = -1;
        public bool FarewellStarted { get; set; }
        public bool RewardPending { get; set; }
    }
    private static void RequireFinite(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value)) throw new InvalidOperationException("治安部声望无效。");
    }
    internal static double AcceptanceTarget(double reputation)
    {
        RequireFinite(reputation);
        return Math.Min(reputation,-60d);
    }
    internal static void BeginAccept(State s, int day, double before)
    {
        if (s.Phase!="new") return;
        var target=AcceptanceTarget(before); var due=checked(day+7);
        s.Phase="accepting"; s.ReputationBefore=before; s.ReputationTarget=target; s.AcceptedDay=day; s.DueDay=due;
    }
    internal static void BeginSettlement(State s,double before)
    {
        if (s.Phase!="holding" || !s.FarewellStarted) return;
        RequireFinite(before);
        var target=before+s.Deducted+20;
        RequireFinite(target);
        s.Phase="settling"; s.ReputationBefore=before; s.ReputationTarget=target;
    }
    internal static void ConfirmReputation(State s,double result)
    {
        RequireFinite(result);
        if (s.Phase=="accepting") { s.Deducted=Math.Max(0,s.ReputationBefore-result); s.Phase="holding"; }
        else if (s.Phase=="settling") { s.Phase="success"; s.RewardPending=true; }
    }
    internal static string VisitKind(State s,int day,bool eligible)
    {
        if (s.Phase is not ("new" or "holding")) return "";
        if (s.Phase=="new" && (day < 20 || s.LastVisitDay<1 && s.Visit.Length==0 && !eligible)) return "";
        if (s.Phase=="holding" && day<s.DueDay) return "";
        return s.Phase=="new" ? "offer" : "farewell";
    }
    internal static void Arrive(State s) { s.Arrived=true; if(s.VisitKind=="farewell") s.FarewellStarted=true; }
    internal static void FinishVisit(State s) { s.Visit=s.VisitKind=""; s.Arrived=false; }
    internal static void Refuse(State s) { if(s.Phase=="new") s.Phase="refused"; }
    internal static void ClaimReward(State s) { if(s.Phase=="success") s.RewardPending=false; }
    internal static bool SuppressesMerchant(State s) => s.Phase is not ("new" or "success");
    internal static bool ShowResident(State s) => s.Phase=="holding" && !s.FarewellStarted;
}
