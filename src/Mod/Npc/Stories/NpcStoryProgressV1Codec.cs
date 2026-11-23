using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using PCExpansion.FormalR02;

using Document = PCExpansion.Logic.Npc.NpcStoryProgressRules.Document;
namespace PCExpansion;

/// <summary>Only observed, paid business and observed security thresholds; no inferred history.</summary>
internal static class NpcStoryProgressV1Codec
{
    internal const string SaveKey = "pcexpansion.npc-story-progress.v1";
    internal static Document New(string run, int slot) => new() { Run = run, Slot = slot };
    internal static string Serialize(Document value) => WorkroomJson.Serialize(value);
    internal static Document Parse(string raw, string run, int slot)
    {
        var json = StoredJson.Parse(raw);
        var fields = new HashSet<string>(new[] { "Version", "Run", "Slot", "Revision", "LuoxiTurnover", "SecurityReached25", "SecurityReached50", "PaymentReceipts" }, StringComparer.Ordinal);
        if (json.Type != JTokenType.Object) throw new InvalidOperationException("NPC进度记录不是对象。");
        foreach (var field in json.Properties())
            if (!fields.Remove(field.Name)) throw new InvalidOperationException("NPC进度记录含重复或未知字段。");
        if (fields.Count != 0) throw new InvalidOperationException("NPC进度记录缺少字段。");
        var value = WorkroomJson.Deserialize<Document>(raw) ?? throw new InvalidOperationException("NPC进度记录为空。");
        Validate(value, run, value.Slot);
        value.Slot = slot; // Native duplicate saves bind to the selected destination.
        return value;
    }
    internal static void Validate(Document value, string run, int slot)
    {
        if (value.Version != 1 || value.Run != run || string.IsNullOrEmpty(run) || value.Slot != slot || value.Revision < 0 ||
            !double.IsFinite(value.LuoxiTurnover) || value.LuoxiTurnover < 0 || value.SecurityReached50 && !value.SecurityReached25 ||
            value.PaymentReceipts == null || value.PaymentReceipts.Any(receipt => string.IsNullOrWhiteSpace(receipt) || receipt.Length > 160) ||
            value.PaymentReceipts.Distinct(StringComparer.Ordinal).Count() != value.PaymentReceipts.Count)
            throw new InvalidOperationException("NPC进度记录版本、会话或数据无效。");
    }
}
