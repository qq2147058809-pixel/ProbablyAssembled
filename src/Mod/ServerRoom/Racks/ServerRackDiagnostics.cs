#if FORMAL_DIAGNOSTICS
using System;
using System.Collections.Generic;

namespace PCExpansion;

// Explicit diagnostic responsibility. Player commands neither generate an
// unrelated catalog of samples nor inherit a permanently failed probe cache.
internal static class ServerRackDiagnostics
{
    internal static void VerifyRoundTrips()
    {
        foreach (var definition in ServerRoomMachine.Definitions)
        {
            var sprite = ItemSprites.Get(definition.Identifier);
            if (sprite == null || sprite.texture == null || !sprite.texture.isReadable || sprite.pixelsPerUnit <= 0)
                throw new InvalidOperationException("专用机箱原生库存贴图不可读：" + definition.Identifier);
            Roundtrip(NewSnapshot(() => ItemSetup.CreateNew(definition.Identifier)));
        }
        foreach (var kind in new[] { ServerRoomMachine.Mining, ServerRoomMachine.Server })
        {
            foreach (var tier in new[] { 1, 5 })
            {
                var definition = ServerRoomMachine.DefinitionFor(kind, tier);
                var body = NewSnapshot(() => ItemSetup.CreateNew(definition.Identifier));
                var info = new WorkroomMachineAssembly.MachineInfo { Version = 3, Kind = kind, Body = body };
                if (kind == ServerRoomMachine.Mining)
                    info.Parts.Add(new WorkroomMachineAssembly.Installed
                    { Kind = "gpu", Index = 0, Item = NewSnapshot(() => ItemSetup.CreateNew("pcrepair.component_gpu_t" + tier)) });
                else
                {
                    info.Parts.Add(new WorkroomMachineAssembly.Installed
                    { Kind = "cpu", Index = 0, Item = NewSnapshot(() => ItemSetup.CreateNew("pcrepair.component_cpu_t" + tier)) });
                    info.Parts.Add(new WorkroomMachineAssembly.Installed
                    { Kind = "ram", Index = 0, Item = NewSnapshot(() => ItemSetup.CreateNew("pcrepair.component_ram_t" + tier)) });
                }
                ServerRoomMachine.ValidateInfo(info, body.Identifier, body.Nodes[0].UniqueId);
                var assembled = Assemble(body, info);
                if (!ServerRoomMachine.Assess(info).CanRun)
                    throw new InvalidOperationException("专用机器原生组装后的运行资格不符：" + kind);
                Roundtrip(assembled);
                // The first assembly starts from a bare body. Exercise the
                // installed-item edit path too: the reported failure appeared
                // only when adding or removing parts from an assembled case.
                foreach (var part in info.Parts)
                {
                    var reduced = new WorkroomMachineAssembly.MachineInfo
                    {
                        Version = 3, Kind = kind, Body = body,
                        Parts = new List<WorkroomMachineAssembly.Installed>(info.Parts)
                    };
                    reduced.Parts.Remove(part);
                    ServerRoomMachine.ValidateInfo(reduced, body.Identifier, body.Nodes[0].UniqueId);
                    var afterRemoval = Assemble(assembled, reduced);
                    Roundtrip(afterRemoval);
                    var afterInstall = Assemble(afterRemoval, info);
                    Roundtrip(afterInstall);
                    if (!WorkroomItemCodec.Equivalent(assembled, afterInstall))
                        throw new InvalidOperationException("机房配件拆装后本体未恢复：" + kind + "/" + part.Kind);
                }
            }
        }
        if ((WorkroomDriver.Current?.Storage ?? throw new InvalidOperationException("库存拥有者尚未接入。")).CandidateCleanupPending) throw new InvalidOperationException("临时机房物品清理未完成。");
    }

    private static WorkroomItemCodec.Snapshot Assemble(WorkroomItemCodec.Snapshot source,
        WorkroomMachineAssembly.MachineInfo info) =>
        MachineSnapshot.Assemble(source, info, () => true) ??
        throw new InvalidOperationException("独立诊断候选的组装未完成。");

    private static WorkroomItemCodec.Snapshot NewSnapshot(Func<GameItem> create) =>
        WorkroomComponentParts.CaptureFactory(create);

    private static void Roundtrip(WorkroomItemCodec.Snapshot source)
    {
        var candidate = WorkroomItemCodec.Restore(source);
        try
        {
            var restored = WorkroomItemCodec.Capture(candidate.Root);
            if (!WorkroomItemCodec.Equivalent(source, restored))
                throw new InvalidOperationException("机房物品恢复后身份、组成、价值或外观不一致：" + source.Identifier);
        }
        finally { WorkroomItemCodec.Destroy(candidate); }
    }
}

#endif
