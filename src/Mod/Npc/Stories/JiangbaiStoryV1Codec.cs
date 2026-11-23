using System;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using PCExpansion.FormalR02;

namespace PCExpansion;

internal static class JiangbaiStoryV1Codec
{
    internal const string SaveKey = "pcrepair.jiangbai.hideout.v1";
    internal sealed class Document
    {
        public int Version { get; set; } = 1;
        public string Run { get; set; } = "";
        public int Slot { get; set; }
        public long Revision { get; set; }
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
        public WorkroomItemCodec.Snapshot? Reward { get; set; }
    }

    internal static Document New(string run, int slot) => new() { Run = run, Slot = slot };
    internal static string Serialize(Document value) => WorkroomJson.Serialize(value, WorkroomStorageState.JsonOptions);
    internal static Document Copy(Document d) => new() {
        Version=d.Version, Run=d.Run, Slot=d.Slot, Revision=d.Revision, Phase=d.Phase, AcceptedDay=d.AcceptedDay, DueDay=d.DueDay,
        Deducted=d.Deducted, ReputationBefore=d.ReputationBefore, ReputationTarget=d.ReputationTarget,
        Visit=d.Visit, VisitKind=d.VisitKind, Arrived=d.Arrived, LastVisitDay=d.LastVisitDay,
        FarewellStarted=d.FarewellStarted, RewardPending=d.RewardPending, Reward=d.Reward };
    internal static PCExpansion.Logic.Npc.JiangbaiStoryRules.State Facts(Document d) => new() {
        Phase=d.Phase, AcceptedDay=d.AcceptedDay, DueDay=d.DueDay, Deducted=d.Deducted,
        ReputationBefore=d.ReputationBefore, ReputationTarget=d.ReputationTarget,
        Visit=d.Visit, VisitKind=d.VisitKind, Arrived=d.Arrived, LastVisitDay=d.LastVisitDay,
        FarewellStarted=d.FarewellStarted, RewardPending=d.RewardPending };
    internal static void ApplyFacts(Document d, PCExpansion.Logic.Npc.JiangbaiStoryRules.State s) {
        d.Phase=s.Phase; d.AcceptedDay=s.AcceptedDay; d.DueDay=s.DueDay; d.Deducted=s.Deducted;
        d.ReputationBefore=s.ReputationBefore; d.ReputationTarget=s.ReputationTarget; d.Visit=s.Visit; d.VisitKind=s.VisitKind;
        d.Arrived=s.Arrived; d.LastVisitDay=s.LastVisitDay; d.FarewellStarted=s.FarewellStarted; d.RewardPending=s.RewardPending;
    }
    internal static Document Parse(string raw, string run, int slot)
    {
        var json = StoredJson.Parse(raw);
        var fields = new[] { "Version", "Run", "Slot", "Revision", "Phase", "AcceptedDay", "DueDay", "Deducted",
            "ReputationBefore", "ReputationTarget", "Visit", "VisitKind", "Arrived", "LastVisitDay", "FarewellStarted", "RewardPending", "Reward" };
        var root = json;
        if (root.Type != JTokenType.Object || root.Properties().Count() != fields.Length ||
            fields.Any(field => !root.TryField(field, out _))) throw new InvalidOperationException("江白剧情记录字段无效。");
        var value = WorkroomJson.Deserialize<Document>(raw, WorkroomStorageState.JsonOptions)
            ?? throw new InvalidOperationException("江白剧情记录为空。");
        Validate(value, run, value.Slot);
        value.Slot = slot; // Native duplicate saves bind to the selected destination.
        return value;
    }
    internal static void Validate(Document value, string run, int slot)
    {
        if (value.Version != 1 || value.Run != run || value.Slot != slot || value.Revision < 0 ||
            value.Phase is not ("new" or "accepting" or "holding" or "settling" or "success" or "refused") ||
            !double.IsFinite(value.Deducted) || value.Deducted < 0 || !double.IsFinite(value.ReputationBefore) || !double.IsFinite(value.ReputationTarget) ||
            value.Visit == null || value.VisitKind == null || value.LastVisitDay < -1 || value.LastVisitDay == 0 ||
            value.Visit.Length != 0 && (!Guid.TryParseExact(value.Visit, "N", out _) || value.LastVisitDay < 1 || value.VisitKind is not ("offer" or "farewell")) ||
            value.Visit.Length == 0 && (value.Arrived || value.VisitKind.Length != 0) ||
            value.Phase is "new" or "refused" && (value.AcceptedDay != -1 || value.DueDay != -1 || value.Deducted != 0 || value.FarewellStarted) ||
            value.Phase is "accepting" or "holding" or "settling" or "success" && (value.AcceptedDay < 1 || value.DueDay != (long)value.AcceptedDay + 7) ||
            value.Phase is "settling" or "success" && !value.FarewellStarted ||
            value.RewardPending && value.Phase != "success" || value.Reward != null && value.Phase is not ("settling" or "success"))
            throw new InvalidOperationException("江白剧情记录会话或状态无效。");
        if (value.Reward != null)
        {
            WorkroomItemCodec.Validate(value.Reward);
            if (value.Reward.Identifier != MysteriousContactCard.Id || value.Reward.Count != 1 || value.Reward.Broken)
                throw new InvalidOperationException("江白名片凭据无效。");
        }
    }

}
