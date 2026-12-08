using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using PCExpansion.FormalR02;

namespace PCExpansion;

/// <summary>Small conversations have their own receipts; neither core's contract is changed.</summary>
internal static class NpcSmallStoryV1Codec
{
    internal const string SaveKey = "pcexpansion.npc-small-stories.v1";
    internal static readonly string[] NodeIds = { "L1", "L2", "L3", "L4", "L5", "J1", "J2", "J3", "J4", "J5" };
    internal sealed class Node
    {
        public string Status { get; set; } = "new";
        public int CompletedDay { get; set; } = -1;
        public WorkroomItemCodec.Snapshot? Item { get; set; }
        public List<WorkroomItemCodec.Snapshot> Gifts { get; set; } = new();
        public int CashBefore { get; set; }
        public int CashTarget { get; set; }
    }
    internal sealed class Visit
    {
        public string Token { get; set; } = "";
        public string Node { get; set; } = "";
        public string Entry { get; set; } = "";
        public int Day { get; set; } = -1;
        public int LastStoryDay { get; set; } = -1;
        public bool FinishedOnce { get; set; }
        public double TurnoverAtArrival { get; set; }
        public bool StoryEnded { get; set; }
    }
    internal sealed class Document
    {
        public int Version { get; set; } = 1;
        public string Run { get; set; } = "";
        public int Slot { get; set; }
        public long Revision { get; set; }
        public Dictionary<string, Node> Nodes { get; set; } = NodeIds.ToDictionary(id => id, _ => new Node());
        public Visit Luoxi { get; set; } = new();
        public Visit Jiangbai { get; set; } = new();
    }
    internal static Document New(string run, int slot) => new() { Run = run, Slot = slot };
    internal static string Serialize(Document value) => WorkroomJson.Serialize(value, WorkroomStorageState.JsonOptions);
    // Receipt containers are copied; published item snapshots remain immutable.
    internal static Document Copy(Document d) => new() {
        Version=d.Version, Run=d.Run, Slot=d.Slot, Revision=d.Revision,
        Nodes=d.Nodes.ToDictionary(p => p.Key, p => new Node { Status=p.Value.Status, CompletedDay=p.Value.CompletedDay,
            Item=p.Value.Item, Gifts=new List<WorkroomItemCodec.Snapshot>(p.Value.Gifts), CashBefore=p.Value.CashBefore, CashTarget=p.Value.CashTarget }),
        Luoxi=CopyVisit(d.Luoxi), Jiangbai=CopyVisit(d.Jiangbai) };
    private static Visit CopyVisit(Visit v) => new() { Token=v.Token, Node=v.Node, Entry=v.Entry, Day=v.Day,
        LastStoryDay=v.LastStoryDay, FinishedOnce=v.FinishedOnce, TurnoverAtArrival=v.TurnoverAtArrival, StoryEnded=v.StoryEnded };
    internal static PCExpansion.Logic.Npc.NpcSmallStoryRules.Document Rules(Document d) => new() {
        Nodes=d.Nodes.ToDictionary(p => p.Key, p => new PCExpansion.Logic.Npc.NpcSmallStoryRules.Node { Status=p.Value.Status, CompletedDay=p.Value.CompletedDay }),
        Luoxi=new() { LastStoryDay=d.Luoxi.LastStoryDay, FinishedOnce=d.Luoxi.FinishedOnce, TurnoverAtArrival=d.Luoxi.TurnoverAtArrival },
        Jiangbai=new() { LastStoryDay=d.Jiangbai.LastStoryDay, FinishedOnce=d.Jiangbai.FinishedOnce, TurnoverAtArrival=d.Jiangbai.TurnoverAtArrival } };
    internal static string Select(Document d, bool luoxi, int day, string core, bool reached25) => PCExpansion.Logic.Npc.NpcSmallStoryRules.Select(Rules(d), luoxi, day, core, reached25, new() {
        L2Turnover=StoryContent.Number("L2.turnover",2500), L5Turnover=StoryContent.Number("L5.turnover",10000),
        L4DelayDays=StoryContent.Number("L4.delayDays",3), L5DelayDays=StoryContent.Number("L5.delayDays",5),
        J5DelayDays=StoryContent.Number("J5.delayDays",7) });
    internal static string Resume(Document d, string node) => PCExpansion.Logic.Npc.NpcSmallStoryRules.Resume(Rules(d), node);
    internal static void Complete(Document d, string node, int day) {
        var rules = Rules(d);
        if (!PCExpansion.Logic.Npc.NpcSmallStoryRules.Complete(rules, node, day)) return;
        d.Nodes[node].Status=rules.Nodes[node].Status; d.Nodes[node].CompletedDay=rules.Nodes[node].CompletedDay;
    }
    internal static Document Parse(string raw, string run, int slot)
    {
        var json = StoredJson.Parse(raw);
        RequireUnique(json);
        RequireFields(json, "Version", "Run", "Slot", "Revision", "Nodes", "Luoxi", "Jiangbai");
        RequireFields(json.Required("Nodes"), NodeIds);
        foreach (var field in json.Required("Nodes").Properties())
            RequireFields(field.Value, "Status", "CompletedDay", "Item", "Gifts", "CashBefore", "CashTarget");
        foreach (var actor in new[] { "Luoxi", "Jiangbai" })
            RequireFields(json.Required(actor), "Token", "Node", "Entry", "Day", "LastStoryDay", "FinishedOnce", "TurnoverAtArrival", "StoryEnded");
        var value = WorkroomJson.Deserialize<Document>(raw, WorkroomStorageState.JsonOptions)
            ?? throw new InvalidOperationException("小剧情记录为空。");
        Validate(value, run, value.Slot);
        value.Slot = slot; // Native duplicate saves bind to the selected destination.
        return value;
    }
    internal static void Validate(Document value, string run, int slot)
    {
        if (value.Version != 1 || value.Run != run || string.IsNullOrEmpty(run) || value.Slot != slot || value.Revision < 0 ||
            value.Nodes == null || !NodeIds.All(value.Nodes.ContainsKey)) throw new InvalidOperationException("小剧情记录会话无效。");
        var allIdentities = new HashSet<int>();
        foreach (var pair in value.Nodes)
        {
            var n = pair.Value;
            if (n == null || n.Status is not ("new" or "accepted" or "consuming" or "paying" or "interrupted" or "paid" or "gift_pending" or "done" or "refused") ||
                !Day(n.CompletedDay) || n.Gifts == null || n.Gifts.Count is not (0 or 2) ||
                n.CompletedDay != -1 && n.Status is not ("done" or "refused")) throw new InvalidOperationException("小剧情节点状态无效。");
            if (pair.Key is not ("L2" or "J2" or "L4") && (n.Status is not ("new" or "done") || n.Item != null || n.Gifts.Count != 0))
                throw new InvalidOperationException("闲聊不能包含交易。");
            if (pair.Key == "L4" && n.Status is not ("new" or "gift_pending" or "done" or "refused") ||
                pair.Key == "J2" && n.Status == "gift_pending") throw new InvalidOperationException("小剧情节点交易阶段不符。");
            if (n.Item != null)
            {
                WorkroomItemCodec.Validate(n.Item);
                if (pair.Key is not ("L2" or "J2") || n.Item.Identifier != (pair.Key == "L2" ? "pcrepair.component_psu_t1" : "pcrepair.component_fan_t1") ||
                    n.Item.Count != 1 || n.Item.Broken) throw new InvalidOperationException("小委托货物不符。");
                foreach (var id in WorkroomItemCodec.Identities(n.Item))
                    if (!allIdentities.Add(id)) throw new InvalidOperationException("小剧情交接身份重复。");
            }
            if (n.Status is "consuming" or "paying" or "interrupted" or "paid" && n.Item == null)
                throw new InvalidOperationException("小委托缺少交接凭据。");
            if (pair.Key == "L2" && n.Status is "gift_pending" or "done" && n.Item == null ||
                pair.Key == "J2" && n.Status == "done" && n.Item == null)
                throw new InvalidOperationException("已成交委托缺少原交易凭据。");
            if (n.Status is "paying" or "interrupted" && ((long)n.CashTarget - n.CashBefore != (pair.Key == "L2" ? 75 : 30)))
                throw new InvalidOperationException("小委托付款凭据不符。");
            if (n.Gifts.Count != 0)
            {
                if (pair.Key is not ("L2" or "L4")) throw new InvalidOperationException("节点没有材料奖励。");
                var ids = new HashSet<int>();
                for (var i = 0; i < 2; i++)
                {
                    var gift = n.Gifts[i]; WorkroomItemCodec.Validate(gift);
                    if (gift.Identifier != (i == 0 ? "common_electronic" : "wire") || gift.Count != 1 || gift.Broken ||
                        WorkroomItemCodec.Identities(gift).Any(id => !ids.Add(id) || !allIdentities.Add(id))) throw new InvalidOperationException("材料赠礼凭据不符。");
                }
            }
            if (n.Status == "gift_pending" && n.Gifts.Count != 2) throw new InvalidOperationException("待领材料缺少凭据。");
        }
        ValidateVisit(value.Luoxi, 'L'); ValidateVisit(value.Jiangbai, 'J');
    }
    private static bool Day(int day) => day == -1 || day >= 1;
    private static void ValidateVisit(Visit v, char actor)
    {
        if (v == null || v.Token == null || v.Node == null || v.Entry == null || !Day(v.Day) || !Day(v.LastStoryDay) ||
            !double.IsFinite(v.TurnoverAtArrival) || v.TurnoverAtArrival < 0 ||
            v.Token.Length != 0 && (!Guid.TryParseExact(v.Token, "N", out _) || v.Day < 1) ||
            v.Token.Length == 0 && (v.Node.Length != 0 || v.Entry.Length != 0 || v.StoryEnded) ||
            v.Node.Length != 0 && (!NodeIds.Contains(v.Node) || v.Node[0] != actor || v.Entry.Length == 0 || !v.Entry.StartsWith(v.Node + "-", StringComparison.Ordinal)) ||
            v.Node.Length == 0 && v.Entry.Length != 0) throw new InvalidOperationException("小剧情来访凭据无效。");
    }
    private static void RequireFields(JToken root, params string[] fields)
    {
        if (root.Type != JTokenType.Object || root.Properties().Count() != fields.Length || fields.Any(f => !root.TryField(f, out _)))
            throw new InvalidOperationException("小剧情记录缺少字段或含未知字段。");
    }
    private static void RequireUnique(JToken root)
    {
        if (root.Type == JTokenType.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var field in root.Properties())
            { if (!names.Add(field.Name)) throw new InvalidOperationException("小剧情记录字段重复。"); RequireUnique(field.Value); }
        }
        else if (root.Type == JTokenType.Array) foreach (var child in root.Elements()) RequireUnique(child);
    }

}
