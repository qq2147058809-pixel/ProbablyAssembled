using System;
using System.Collections.Generic;
namespace PCExpansion;

internal static class LuoxiStoryGoods
{
    internal static readonly string[] Identifiers = {
        "pcrepair.component_cpu_t4", "pcrepair.component_gpu_t4", "pcrepair.component_motherboard_t4",
        "pcrepair.component_ram_t4", "pcrepair.component_hdd_t4" };

    internal static WorkroomItemCodec.Snapshot Create(string identifier, bool stolen)
    {
#if FORMAL_DIAGNOSTICS
        using var timing = new FeedbackDiagnostics.Operation("LuoxiGoods " + identifier);
#endif
        var item = ItemSetup.CreateNew(identifier);
        WorkroomItemCodec.Candidate? candidate = null;
        try
        {
            GeneralHelper.SetItemOwned(item, true);
            if (stolen) StolenHelper.InitStolenItem(item, 30);
            var result = WorkroomItemCodec.Capture(item, out var nodes);
            candidate = new WorkroomItemCodec.Candidate { Root = item, Nodes = nodes };
            return result;
        }
        finally
        {
            candidate ??= new WorkroomItemCodec.Candidate { Root = item, Nodes = new List<GameItem> { item } };
            WorkroomItemCodec.Destroy(candidate);
        }
    }

}
