using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using HarmonyLib;

namespace PCExpansion;

// Old saves retain their scalar values. Hide this retired line only while
// composing tooltips; the native getter also serves save encoding.
[HarmonyPatch(typeof(GameItemElement), "GetTooltipBasic")]
internal static class ContactCardTooltipPatch
{
    internal static string DisplayFlavor(GameItem item) =>
        Core.Clean(item.identifier) == NpcItemDefinitions.ContactCardId ? "" : item.flavorText;

    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        var getter = AccessTools.PropertyGetter(typeof(GameItem), "flavorText")
            ?? throw new InvalidOperationException("Native flavorText getter was not found.");
        var reads = code.Where(instruction => instruction.Calls(getter)).ToArray();
        if (reads.Length != 2)
            throw new InvalidOperationException("Native GetTooltipBasic must contain exactly two flavorText reads.");
        var display = AccessTools.Method(typeof(ContactCardTooltipPatch), nameof(DisplayFlavor));
        foreach (var read in reads)
        {
            read.opcode = OpCodes.Call;
            read.operand = display;
        }
        return code;
    }
}
