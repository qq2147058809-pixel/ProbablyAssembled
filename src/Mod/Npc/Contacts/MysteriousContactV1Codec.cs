using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using PCExpansion.FormalR02;

namespace PCExpansion;

internal static class MysteriousContactV1Codec
{
    internal const string SaveKey = "pcrepair.jiangbai.contact.v1";
    internal sealed class Document
    {
        public int Version { get; set; } = 1;
        public string Run { get; set; } = "";
        public int Slot { get; set; }
        public int UsedDay { get; set; } = -1;
        public int ReadyDay { get; set; } = -1;
    }

    internal static Document New(string run, int slot) => new() { Run = run, Slot = slot };
    internal static string Serialize(Document value) => WorkroomJson.Serialize(value, WorkroomStorageState.JsonOptions);
    internal static Document Parse(string value, string expectedRun, int expectedSlot)
    {
        var json = StoredJson.Parse(value);
        var root = json;
        var names = new HashSet<string>(StringComparer.Ordinal);
        var required = new[] { "Version", "Run", "Slot", "UsedDay", "ReadyDay" };
        if (root.Type != JTokenType.Object || root.Properties().Any(p => !names.Add(p.Name)) ||
            names.Count != required.Length || required.Any(p => !names.Contains(p)))
            throw new InvalidOperationException("神秘人冷却记录字段无效。");
        var result = WorkroomJson.Deserialize<Document>(value, WorkroomStorageState.JsonOptions)
            ?? throw new InvalidOperationException("神秘人冷却记录为空。");
        Validate(result, expectedRun, result.Slot);
        result.Slot = expectedSlot;
        return result;
    }
    internal static void Validate(Document result, string expectedRun, int expectedSlot)
    {
        if (result.Version != 1 || result.Run != expectedRun || result.Slot != expectedSlot ||
            !(result.UsedDay == -1 && result.ReadyDay == -1 || result.UsedDay >= 1 && (long)result.ReadyDay == (long)result.UsedDay + 10))
            throw new InvalidOperationException("神秘人冷却版本、会话或日期无效。");
    }
}
