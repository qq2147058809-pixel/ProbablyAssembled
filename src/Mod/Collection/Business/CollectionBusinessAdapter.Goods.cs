using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using PCExpansion.Logic.Collection;

namespace PCExpansion;

internal sealed partial class CollectionBusinessAdapter
{
    internal WorkroomItemCodec.Snapshot CreateLoan(string name)
    {
        if (name == "toolbox") return WorkroomComponentParts.CaptureFactory(() =>
        {
            // Start with the intact empty template. The broken-case factory
            // intentionally rolls a locked loot crate, which a repair loan is not.
            var box = ItemSetup.CreateNew("pcrepair.computer_case_t3");
            try
            {
                box.EnableTag(CaseUnboxing.SpawnedTagName, false);
                CaseUnboxing.ReleaseWorkroomLock(box);
                WorkroomCrateContents.Clear(box);
                ComponentItemDefinitions.ApplyWhole(box, "pcrepair.computer_case_t3_broken");
                GeneralHelper.SetItemOwned(box, true); return box;
            }
            catch { WorkroomItemCodec.Destroy(new WorkroomItemCodec.Candidate { Root = box, Nodes = new() { box } }); throw; }
        });
        return WorkroomComponentParts.CaptureFactory(() => ItemSetup.CreateNew("pcrepair.component_gpu_t2_broken"));
    }
    internal int QuoteServer()
    {
        var context = ReadContext() ?? throw new InvalidOperationException("收藏来源业务会话尚未就绪。");
        var body = WorkroomComponentParts.CaptureFactory(() => ItemSetup.CreateNew("pcrepair.server_case_t4"));
        WorkroomItemCodec.Snapshot Part(string kind) => WorkroomComponentParts.CaptureFactory(() => ItemSetup.CreateNew("pcrepair.component_" + kind + "_t4"));
        var machine = new WorkroomMachineAssembly.MachineInfo { Version = 3, Kind = ServerRoomMachine.Server, Body = body,
            Parts = new() { new() { Kind = "cpu", Item = Part("cpu") }, new() { Kind = "ram", Item = Part("ram") } } };
        var snapshot = MachineSnapshot.Assemble(body, machine, () => IsCurrent(context))
            ?? throw new InvalidOperationException("服务器报价期间会话已变化。");
        var candidate = WorkroomItemCodec.Restore(snapshot);
        try
        {
            GeneralHelper.SetItemOwned(candidate.Root, true);
            var amount = candidate.Root.GetNegociatedValue();
            if (amount <= 0 || amount > int.MaxValue) throw new InvalidOperationException("服务器正常货款不可用。");
            return checked((int)amount);
        }
        finally { WorkroomItemCodec.Destroy(candidate); }
    }
    internal bool ServerPartMatches(string required, WorkroomItemCodec.Snapshot item)
    {
        if (item.Nodes.Count != 1) return false;
        var node = item.Nodes[0];
        // Removing the last rack part retains a valid, empty V3 envelope.
        // Both that chassis and a never-assembled chassis satisfy this quest.
        var separate = node.SlotItems.Count == 0 &&
            (node.Machine == null || required == "pcrepair.server_case_t4" &&
                node.Machine.Kind == ServerRoomMachine.Server && node.Machine.Parts.Count == 0) &&
            (required != "pcrepair.server_case_t4" || node.Composition == null);
        return CollectionQuestRules.ServerPartMatches(required, item.Identifier, item.Count,
            CollectionProtection.Contains(item), WorkroomComponentAssembly.Intact(item), separate,
            required == "pcrepair.component_ram_t4" ? WorkroomComponentAssembly.Capacity(item) : 0);
    }

    internal bool AssembledServerMatches(WorkroomItemCodec.Snapshot item)
    {
        if (item.Identifier != "pcrepair.server_case_t4" || item.Count != 1 || item.Nodes.Count != 1 ||
            CollectionProtection.Contains(item) || !WorkroomComponentAssembly.Intact(item)) return false;
        var node = item.Nodes[0];
        if (node.SlotItems.Count != 0 || node.Composition != null || node.Machine is not { } machine ||
            machine.Kind != ServerRoomMachine.Server || machine.Parts.Count != 2) return false;
        ServerRoomMachine.ValidateInfo(machine, node.Identifier, node.UniqueId);
        return ServerPartMatches("pcrepair.server_case_t4", machine.Body) &&
            machine.Parts.Count(part => part.Kind == "cpu" && part.Index == 0 &&
                ServerPartMatches("pcrepair.component_cpu_t4", part.Item)) == 1 &&
            machine.Parts.Count(part => part.Kind == "ram" && part.Index == 0 &&
                ServerPartMatches("pcrepair.component_ram_t4", part.Item)) == 1;
    }
}
