using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace PCExpansion;

// Snapshot DTO/tag details and temporary native reconstruction stay in Mod.
// This adapter never publishes either custody or the server-room document.
internal static class ServerRoomRackNative
{
    internal static WorkroomMachineAssembly.MachineInfo Draft(WorkroomItemCodec.Snapshot source,
        ServerRoomMachine.Definition definition)
    {
        var existing = source.Nodes[0].Machine;
        if (existing == null)
            return new WorkroomMachineAssembly.MachineInfo { Version = 3, Kind = definition.Kind, Body = source };
        // Keep the original bare body and installed snapshots. Only this private
        // list is edited, and unknown envelope fields retain their JSON form.
        return new WorkroomMachineAssembly.MachineInfo
        {
            Version = existing.Version, Kind = existing.Kind, Body = existing.Body,
            Parts = new List<WorkroomMachineAssembly.Installed>(existing.Parts),
            Extra = (JObject)existing.Extra.DeepClone()
        };
    }
    internal static string Refusal(ServerRoomRackRules.Refusal reason) => reason switch
    {
        ServerRoomRackRules.Refusal.RackLocked => "机位尚未开放或已被占用。",
        ServerRoomRackRules.Refusal.BodySource => "请选择储物箱或工作间内的专用机箱。",
        ServerRoomRackRules.Refusal.BodyTier => "当前机房尚未解锁该档机箱，请先完成对应供电和散热扩建。",
        ServerRoomRackRules.Refusal.BrokenDoctor => "请先修复博士机体，再放入机架。",
        ServerRoomRackRules.Refusal.NoMachine => "机位没有机器。",
        ServerRoomRackRules.Refusal.Running => "设备运行或出租中，不能移动配件。",
        ServerRoomRackRules.Refusal.PartSource => "安装件来源已变化。",
        ServerRoomRackRules.Refusal.PartKind => "只接受完整显卡、CPU 或内存条。",
        ServerRoomRackRules.Refusal.BrokenPart => "只能安装完好的完整配件。",
        ServerRoomRackRules.Refusal.SlotsFull => "该类型插槽已满或机箱不支持此配件。",
        ServerRoomRackRules.Refusal.PartMissing => "安装件已被取出。",
        _ => throw new InvalidOperationException("未知机架拒绝原因。")
    };
}
