using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using PCExpansion.Logic.Collection;
using System.Collections.Generic;
using System.Linq;

namespace PCExpansion;

/// <summary>Independent, strict quest nodes inside the collection transaction document.</summary>
internal static class CollectionQuestsState
{
    internal const string Prefix = "quests.";
    internal static readonly string[] Names = { "miku", "toolbox", "xiya" };
    internal sealed class Node
    {
        public int Version { get; set; } = 1;
        public string Phase { get; set; } = "offer";
        public string Receipt { get; set; } = "";
        public int Completed { get; set; }
        public WorkroomItemCodec.Snapshot? Original { get; set; }
        public int Quote { get; set; }
        public string Goods { get; set; } = "";
        public int CashBefore { get; set; }
        public WorkroomItemCodec.Snapshot? Delivery { get; set; }
        public bool PaymentAttempted { get; set; }
    }
    internal static Node Read(Dictionary<string, string> data, string name)
    {
        if (!Names.Contains(name)) throw new InvalidOperationException("未知收藏委托。");
        if (!data.TryGetValue(Prefix + name, out var raw)) return new();
        var json = StoredJson.ParseObject(raw);
        var fields = new[] { "Version", "Phase", "Receipt", "Completed", "Original", "Quote", "Goods", "CashBefore", "Delivery", "PaymentAttempted" };
        var root = json;
        if (root.Type != JTokenType.Object || root.Properties().Count() != fields.Length || fields.Any(f => !root.TryField(f, out _)))
            throw new InvalidOperationException("收藏委托字段无效，原文保留。");
        var n = WorkroomJson.Deserialize<Node>(raw, WorkroomStorageState.JsonOptions) ?? throw new InvalidOperationException("收藏委托为空。");
        Validate(name, n); return n;
    }
    internal static void Write(Dictionary<string, string> data, string name, Node node)
    { Validate(name, node); data[Prefix + name] = WorkroomJson.Serialize(node, WorkroomStorageState.JsonOptions); }
    internal static void ValidateData(Dictionary<string, string> data)
    {
        foreach (var key in data.Keys.Where(k => k.StartsWith(Prefix, StringComparison.Ordinal)))
            if (!Names.Contains(key.Substring(Prefix.Length))) throw new InvalidOperationException("未知收藏委托节点。");
        foreach (var name in Names) _ = Read(data, name);
    }
    private static void Validate(string name, Node n)
    {
        if (n.Version != 1 || n.Phase is not ("offer" or "holding" or "payment" or "reward" or "done") ||
            n.Receipt == null || n.Goods == null || n.Quote < 0 || n.CashBefore < 0 || n.Completed < 0 ||
            n.Completed > (name == "toolbox" ? 3 : 1) || n.Receipt.Length != 0 && !Guid.TryParseExact(n.Receipt, "N", out _) ||
            n.Phase != "offer" && n.Receipt.Length == 0 || n.Phase == "payment" && (name != "xiya" || n.Goods.Length == 0 || n.Quote <= 0) ||
            n.Goods.Length != 0 && !Guid.TryParseExact(n.Goods, "N", out _) ||
            n.Phase == "holding" && (name == "xiya" ? n.Quote <= 0 || n.Original != null : n.Original == null) ||
            n.Phase != "holding" && n.Original != null || name != "xiya" && (n.Quote != 0 || n.Goods.Length != 0 || n.CashBefore != 0))
            throw new InvalidOperationException("收藏委托状态无效，禁止覆盖。");
        if ((n.Delivery != null) != (n.Phase == "payment")) throw new InvalidOperationException("服务器交付保管凭据缺失。");
        if (n.PaymentAttempted && (name != "xiya" || n.Phase is not ("payment" or "reward" or "done"))) throw new InvalidOperationException("货款尝试状态无效。");
        var limit = name == "toolbox" ? 3 : 1;
        if ((n.Phase is "reward" or "done") != (n.Completed == limit) || n.Phase == "offer" && n.Receipt.Length != 0 ||
            n.Phase == "offer" && (n.Quote != 0 || n.Goods.Length != 0 || n.CashBefore != 0) ||
            name == "xiya" && (n.Phase is "reward" or "done") && !n.PaymentAttempted)
            throw new InvalidOperationException("收藏委托进度或完成凭据无效。");
        if (n.Delivery != null)
        {
            WorkroomItemCodec.Validate(n.Delivery);
            if (n.Delivery.Identifier != "pcrepair.server_case_t4" || n.Delivery.Count != 1 || n.Delivery.Broken)
                throw new InvalidOperationException("未决服务器货物无效。");
        }
        if (n.Original != null)
        {
            WorkroomItemCodec.Validate(n.Original);
            var expected = name == "miku" ? "pcrepair.component_gpu_t2_broken" : "pcrepair.computer_case_t3_broken";
            if (n.Original.Identifier != expected || n.Original.Count != 1 || !n.Original.Broken)
                throw new InvalidOperationException("借用物品与委托不符。");
        }
    }
    internal static string Model(string id) => CollectionQuestRules.Model(id);
    internal static bool SameLoan(WorkroomItemCodec.Snapshot original, WorkroomItemCodec.Snapshot actual, bool intact)
        => actual.Nodes.Count == 1 && CollectionQuestRules.SameLoan(actual.Count, Model(original.Identifier),
            Model(actual.Identifier), ItemSnapshotFacts.SnapshotBroken(actual), intact, actual.Nodes[0].Machine != null) &&
            (Model(original.Identifier) != "pcrepair.computer_case_t3" ||
                actual.Nodes[0].SlotItems.Count == 0 && actual.Nodes[0].Composition == null);
}
