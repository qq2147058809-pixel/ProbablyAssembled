using System;
using System.Collections.Generic;
using System.Linq;

namespace PCExpansion;

// Slot geometry and stable model identity have one pure source. Native prices
// remain supplied by the existing hardware economy table.
internal static class ServerRoomMachineCatalog
{
    internal const string Mining = "mining", Server = "server";
    internal const string Doctor = "pcrepair.collection.doctor_machine";
    internal const string DoctorProduction = "pcrepair.doctor_machine_production";
    internal sealed class Model
    {
        internal readonly string Identifier, Kind;
        internal readonly int Tier, GpuSlots, CpuSlots, RamSlots;
        internal readonly bool DoctorBody;
        internal Model(string kind, int tier, int gpu, int cpu, int ram, string? identifier = null, bool doctor = false)
        {
            Kind = kind; Tier = tier; GpuSlots = gpu; CpuSlots = cpu; RamSlots = ram; DoctorBody = doctor;
            Identifier = identifier ?? "pcrepair." + (kind == Mining ? "mining_case" : "server_case") + "_t" + tier;
        }
        internal int Slots(string kind) => kind switch { "gpu" => GpuSlots, "cpu" => CpuSlots, "ram" => RamSlots, _ => 0 };
    }
    internal static IReadOnlyList<Model> Ordinary { get; } = Array.AsReadOnly(new[]
    {
        new Model(Mining,1,1,0,0), new Model(Mining,2,2,0,0), new Model(Mining,3,3,0,0),
        new Model(Mining,4,4,0,0), new Model(Mining,5,6,0,0),
        new Model(Server,1,0,1,2), new Model(Server,2,0,1,4), new Model(Server,3,0,2,6),
        new Model(Server,4,0,3,8), new Model(Server,5,0,4,12)
    });
    internal static Model Production { get; } = new Model(Mining,5,10,0,0,DoctorProduction,true);
    private static readonly IReadOnlyDictionary<string, Model> models = Ordinary.Concat(new[]
    {
        new Model(Mining,5,10,0,0,Doctor,true), new Model(Mining,5,10,0,0,Doctor + "_broken",true), Production
    }).ToDictionary(model => model.Identifier, StringComparer.Ordinal);
    internal static bool IsKind(string? kind) => kind is Mining or Server;
    internal static bool TryFind(string? identifier, out Model model)
    {
        if (identifier != null && models.TryGetValue(identifier, out var found)) { model = found; return true; }
        model = null!; return false;
    }
}
