using System;

namespace PCExpansion;

// Values belonging to a newly split/story leaf, never overrides for a restored original.
internal sealed class PartValues
{
    internal readonly long? Intact, Current;
    internal PartValues(long? intact = null, long? current = null) { Intact = intact; Current = current; }
}

internal sealed class ItemDefinition
{
    internal readonly string Id, NativeTemplate;
    internal readonly bool NativeNew;
    internal readonly Action<GameItem, PartValues?> InitializeData;
    internal readonly ItemAttachment[] Attachments;
    internal readonly Action<GameItem>? InitializeNew;
    internal readonly bool IsPart;
    internal ItemDefinition(string id, string nativeTemplate, Action<GameItem, PartValues?> initializeData,
        ItemAttachment[] attachments, Action<GameItem>? initializeNew = null, bool nativeNew = true, bool isPart = false)
    {
        Id = id; NativeTemplate = nativeTemplate; InitializeData = initializeData;
        Attachments = attachments; InitializeNew = initializeNew; NativeNew = nativeNew; IsPart = isPart;
    }
}