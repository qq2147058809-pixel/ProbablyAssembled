using System;
using System.Collections.Generic;
using HarmonyLib;

namespace PCExpansion;

// Borrow the effective native tables only when the actual loot consumer first asks.
// NativeGameAccess binding validation never initializes this separate owner.
internal static class NativeLootRegistry
{
    private static class Live
    {
        internal static readonly Dictionary<string, List<LootEntry>> Tables = Read("tables");
        internal static readonly Dictionary<string, List<LootEntry>> Groups = Read("groups");
        internal static readonly Action Rebuild = (Action)(
            AccessTools.DeclaredMethod(typeof(LootRegistry), "RebuildIfDirty", Type.EmptyTypes)
                ?? throw new MissingMethodException("LootRegistry.RebuildIfDirty")).CreateDelegate(typeof(Action));
        static Live() { }
    }

    private static Dictionary<string, List<LootEntry>> Read(string name)
    {
        var field = AccessTools.DeclaredField(typeof(LootRegistry), name)
            ?? throw new MissingFieldException(typeof(LootRegistry).FullName, name);
        if (!field.IsStatic || !field.IsInitOnly || field.FieldType != typeof(Dictionary<string, List<LootEntry>>))
            throw new InvalidOperationException("正式掉落表字段签名变化：" + name);
        return (Dictionary<string, List<LootEntry>>)(field.GetValue(null)
            ?? throw new InvalidOperationException("正式掉落表尚未初始化：" + name));
    }

    internal static Dictionary<string, List<LootEntry>> Tables => Live.Tables;
    internal static Dictionary<string, List<LootEntry>> Groups => Live.Groups;
    internal static void Rebuild() => Live.Rebuild();
}
