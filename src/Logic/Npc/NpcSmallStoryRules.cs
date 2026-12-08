using System;
using System.Collections.Generic;
namespace PCExpansion.Logic.Npc;

internal static class NpcSmallStoryRules
{
    internal sealed class Settings
    {
        internal int L2Turnover=2500, L5Turnover=10000;
        internal int L4DelayDays=3, L5DelayDays=5, J5DelayDays=7;
    }
    internal sealed class Node { public string Status { get; set; } = "new"; public int CompletedDay { get; set; } = -1; }
    internal sealed class Visit
    {
        public int LastStoryDay { get; set; } = -1;
        public bool FinishedOnce { get; set; }
        public double TurnoverAtArrival { get; set; }
    }
    internal sealed class Document
    {
        public Dictionary<string, Node> Nodes { get; set; } = new();
        public Visit Luoxi { get; set; } = new();
        public Visit Jiangbai { get; set; } = new();
    }
    internal static Document New() {
        var d = new Document();
        foreach (var id in new[] { "L1", "L2", "L3", "L4", "L5", "J1", "J2", "J3", "J4", "J5" }) d.Nodes.Add(id, new Node());
        return d;
    }
    internal static Document Copy(Document d) {
        var next = new Document();
        foreach (var pair in d.Nodes) next.Nodes.Add(pair.Key, new Node { Status=pair.Value.Status, CompletedDay=pair.Value.CompletedDay });
        next.Luoxi = new Visit { LastStoryDay=d.Luoxi.LastStoryDay, FinishedOnce=d.Luoxi.FinishedOnce, TurnoverAtArrival=d.Luoxi.TurnoverAtArrival };
        next.Jiangbai = new Visit { LastStoryDay=d.Jiangbai.LastStoryDay, FinishedOnce=d.Jiangbai.FinishedOnce, TurnoverAtArrival=d.Jiangbai.TurnoverAtArrival };
        return next;
    }
    internal static bool Complete(Document d, string node, int day)
    {
        var n = d.Nodes[node];
        if (node is "L2" or "J2" or "L4" && n.Status is not ("done" or "paid" or "refused")) return false;
        if (n.Status != "refused") n.Status = "done";
        if (n.CompletedDay < 1) n.CompletedDay = day;
        return true;
    }
    // A core never depends on these small nodes. Core pending visits are handled by the caller.
    internal static string Select(Document d, bool luoxi, int day, string corePhase, bool reached25, Settings settings)
    {
        var v = luoxi ? d.Luoxi : d.Jiangbai;
        if (v.LastStoryDay == day) return "";
        bool Seen(string id) => d.Nodes[id].CompletedDay >= 1;
        bool Waiting(string id) => !Seen(id);
        bool After(string id, int days) => Seen(id) && (long)day >= (long)d.Nodes[id].CompletedDay + days;
        if (luoxi)
        {
            if (corePhase is "success" or "refused" or "failed" && Waiting("L3"))
                return corePhase == "success" ? "L3-001" : corePhase == "refused" ? "L3-301" : "L3-401";
            if (Waiting("L1") && v.TurnoverAtArrival > 0) return "L1-001";
            if (Waiting("L2") && Seen("L1") && v.TurnoverAtArrival >= settings.L2Turnover && d.Nodes["L2"].Status == "new") return "L2-001";
            if (corePhase == "success" && Waiting("L4") && After("L3", settings.L4DelayDays)) return Resume(d, "L4");
            if (corePhase == "success" && Waiting("L5") && After("L4", settings.L5DelayDays) && v.TurnoverAtArrival >= settings.L5Turnover) return "L5-001";
            if (Waiting("L2") && d.Nodes["L2"].Status != "new") return Resume(d, "L2");
        }
        else
        {
            if (!v.FinishedOnce || corePhase == "refused") return "";
            if (corePhase == "success" && Waiting("J3")) return "J3-001";
            if (Waiting("J1") && v.FinishedOnce) return "J1-001";
            if (Waiting("J2") && Seen("J1") && reached25 && d.Nodes["J2"].Status == "new") return "J2-001";
            if (corePhase == "success" && Waiting("J4") && Seen("J3")) return "J4-001";
            if (corePhase == "success" && Waiting("J5") && After("J4", settings.J5DelayDays)) return "J5-001";
            if (Waiting("J2") && d.Nodes["J2"].Status != "new") return Resume(d, "J2");
        }
        return "";
    }
    internal static string Resume(Document d, string node) => (node, d.Nodes[node].Status) switch
    {
        ("L2", "accepted" or "consuming" or "paying") => "L2-301",
        ("L2" or "J2", "interrupted") => "",
        ("L2", "paid" or "gift_pending") => "",
        ("L2", "done") => "L2-310",
        ("L2", "refused") => "L2-202",
        ("J2", "accepted" or "consuming" or "paying") => "J2-301",
        ("J2", "paid" or "done") => "J2-310",
        ("J2", "refused") => "J2-202",
        ("L4", "gift_pending") => "",
        ("L4", "done") => "L4-102",
        ("L4", "refused") => "L4-202",
        _ => node + "-001"
    };
}
