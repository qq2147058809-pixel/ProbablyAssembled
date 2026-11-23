using System;
using System.Collections.Generic;

namespace PCExpansion;

internal static class HandbookIds
{
    internal const string Assembly = "pcrepair.assembly_handbook";
    internal const string Server = "pcrepair.server_handbook";
    internal const string Machine = "pcrepair.machine_handbook";
    internal static readonly IReadOnlyList<string> NewEditions = Array.AsReadOnly(new[] { Assembly, Server, Machine });
    internal static bool IsNew(string? id) => id is Assembly or Server or Machine;
}
