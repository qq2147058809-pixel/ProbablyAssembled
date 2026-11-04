using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using static PCExpansion.WorkroomItemCodec;

namespace PCExpansion;

// Detached builders and explicit exports own their copies. Published snapshots stay shared.
internal static class ItemSnapshotData
{
    internal static Snapshot Copy(Snapshot value) => value == null ? null! : new Snapshot
    {
        Version = value.Version,
        NativeTarget = value.NativeTarget,
        Payload = value.Payload,
        Name = value.Name,
        Identifier = value.Identifier,
        Count = value.Count,
        Value = value.Value,
        Sprite = value.Sprite,
        Atlas = value.Atlas,
        Broken = value.Broken,
        Orientation = value.Orientation,
        Flipped = value.Flipped,
        Footprint = Copy(value.Footprint),
        Nodes = CopyList(value.Nodes, item => Copy(item))!,
        Extra = CopyToken(value.Extra)!,
    };

    internal static bool Same(Snapshot? left, Snapshot? right)
    {
        if (ReferenceEquals(left, right)) return true;
        if (left == null || right == null) return false;
        return left.Version == right.Version &&
            left.NativeTarget == right.NativeTarget &&
            left.Payload == right.Payload &&
            left.Name == right.Name &&
            left.Identifier == right.Identifier &&
            left.Count == right.Count &&
            left.Value == right.Value &&
            left.Sprite == right.Sprite &&
            left.Atlas == right.Atlas &&
            left.Broken == right.Broken &&
            left.Orientation == right.Orientation &&
            left.Flipped == right.Flipped &&
            Same(left.Footprint, right.Footprint) &&
            SameList(left.Nodes, right.Nodes, (a, b) => Same(a, b)) &&
            SameOptionalToken(left.Extra, right.Extra);
    }

    internal static WorkroomStorageState.Record Copy(WorkroomStorageState.Record value) => value == null ? null! : new WorkroomStorageState.Record
    {
        Id = value.Id,
        Place = value.Place,
        Slot = value.Slot,
        X = value.X,
        Y = value.Y,
        Item = Copy(value.Item),
        ReturnTo = Copy(value.ReturnTo),
        HasReturnTo = value.HasReturnTo,
        Extra = CopyToken(value.Extra)!,
    };

    internal static bool Same(WorkroomStorageState.Record? left, WorkroomStorageState.Record? right)
    {
        if (ReferenceEquals(left, right)) return true;
        if (left == null || right == null) return false;
        return left.Id == right.Id &&
            left.Place == right.Place &&
            left.Slot == right.Slot &&
            left.X == right.X &&
            left.Y == right.Y &&
            Same(left.Item, right.Item) &&
            Same(left.ReturnTo, right.ReturnTo) &&
            left.HasReturnTo == right.HasReturnTo &&
            SameOptionalToken(left.Extra, right.Extra);
    }

    internal static WorkroomStorageState.Document Copy(WorkroomStorageState.Document value) => value == null ? null! : new WorkroomStorageState.Document
    {
        Version = value.Version,
        Items = CopyList(value.Items, item => Copy(item))!,
        Collection = CopyToken(value.Collection)!,
        Extra = CopyToken(value.Extra)!,
    };

    internal static bool Same(WorkroomStorageState.Document? left, WorkroomStorageState.Document? right)
    {
        if (ReferenceEquals(left, right)) return true;
        if (left == null || right == null) return false;
        return left.Version == right.Version &&
            SameList(left.Items, right.Items, (a, b) => Same(a, b)) &&
            SameOptionalToken(left.Collection, right.Collection) &&
            SameOptionalToken(left.Extra, right.Extra);
    }

    internal static WorkroomStorageState.Origin? Copy(WorkroomStorageState.Origin? value) => value == null ? null! : new WorkroomStorageState.Origin
    {
        Place = value.Place,
        Inventory = value.Inventory,
        X = value.X,
        Y = value.Y,
        Orientation = value.Orientation,
        Flipped = value.Flipped,
        Extra = CopyToken(value.Extra)!,
    };

    internal static bool Same(WorkroomStorageState.Origin? left, WorkroomStorageState.Origin? right)
    {
        if (ReferenceEquals(left, right)) return true;
        if (left == null || right == null) return false;
        return left.Place == right.Place &&
            left.Inventory == right.Inventory &&
            left.X == right.X &&
            left.Y == right.Y &&
            left.Orientation == right.Orientation &&
            left.Flipped == right.Flipped &&
            SameOptionalToken(left.Extra, right.Extra);
    }

    private static Shape Copy(Shape value) => value == null ? null! : new Shape
    {
        Width = value.Width,
        Height = value.Height,
        Cells = value.Cells == null ? null! : (byte[])value.Cells.Clone(),
        Extra = CopyToken(value.Extra)!,
    };

    private static bool Same(Shape? left, Shape? right)
    {
        if (ReferenceEquals(left, right)) return true;
        if (left == null || right == null) return false;
        return left.Width == right.Width &&
            left.Height == right.Height &&
            SameBytes(left.Cells, right.Cells) &&
            SameOptionalToken(left.Extra, right.Extra);
    }

    private static Node Copy(Node value) => value == null ? null! : new Node
    {
        Uuid = value.Uuid,
        UniqueId = value.UniqueId,
        Identifier = value.Identifier,
        Scalars = CopyFields(value.Scalars)!,
        State = CopyTags(value.State)!,
        ModifiedState = CopyTags(value.ModifiedState)!,
        Features = CopyList(value.Features, item => Copy(item))!,
        SlotItems = CopyList(value.SlotItems, item => Copy(item))!,
        Composition = CopyList(value.Composition, item => Copy(item))!,
        Part = Copy(value.Part),
        DamageSeed = value.DamageSeed,
        Machine = Copy(value.Machine),
        Effects = CopyList(value.Effects, item => Copy(item))!,
        EffectsNull = value.EffectsNull,
        Extra = CopyToken(value.Extra)!,
    };

    private static bool Same(Node? left, Node? right)
    {
        if (ReferenceEquals(left, right)) return true;
        if (left == null || right == null) return false;
        return left.Uuid == right.Uuid &&
            left.UniqueId == right.UniqueId &&
            left.Identifier == right.Identifier &&
            SameMap(left.Scalars, right.Scalars, SameOptionalToken) &&
            SameMap(left.State, right.State, (a, b) => SameMap(a, b, SameOptionalToken)) &&
            SameMap(left.ModifiedState, right.ModifiedState, (a, b) => SameMap(a, b, SameOptionalToken)) &&
            SameList(left.Features, right.Features, (a, b) => Same(a, b)) &&
            SameList(left.SlotItems, right.SlotItems, (a, b) => Same(a, b)) &&
            SameList(left.Composition, right.Composition, (a, b) => Same(a, b)) &&
            Same(left.Part, right.Part) &&
            left.DamageSeed == right.DamageSeed &&
            Same(left.Machine, right.Machine) &&
            SameList(left.Effects, right.Effects, (a, b) => Same(a, b)) &&
            left.EffectsNull == right.EffectsNull &&
            SameOptionalToken(left.Extra, right.Extra);
    }

    private static Feature Copy(Feature value) => value == null ? null! : new Feature
    {
        Scalars = CopyFields(value.Scalars)!,
        Fake = CopyFields(value.Fake)!,
        Real = CopyFields(value.Real)!,
        Extra = CopyToken(value.Extra)!,
    };

    private static bool Same(Feature? left, Feature? right)
    {
        if (ReferenceEquals(left, right)) return true;
        if (left == null || right == null) return false;
        return SameMap(left.Scalars, right.Scalars, SameOptionalToken) &&
            SameMap(left.Fake, right.Fake, SameOptionalToken) &&
            SameMap(left.Real, right.Real, SameOptionalToken) &&
            SameOptionalToken(left.Extra, right.Extra);
    }

    private static Effect? Copy(Effect? value) => value == null ? null! : new Effect
    {
        Identifier = value.Identifier,
        Scalars = CopyFields(value.Scalars)!,
        Tags = CopyTags(value.Tags)!,
        Callback = value.Callback,
        InitCallback = value.InitCallback,
        EndCallback = value.EndCallback,
        Extra = CopyToken(value.Extra)!,
    };

    private static bool Same(Effect? left, Effect? right)
    {
        if (ReferenceEquals(left, right)) return true;
        if (left == null || right == null) return false;
        return left.Identifier == right.Identifier &&
            SameMap(left.Scalars, right.Scalars, SameOptionalToken) &&
            SameMap(left.Tags, right.Tags, (a, b) => SameMap(a, b, SameOptionalToken)) &&
            left.Callback == right.Callback &&
            left.InitCallback == right.InitCallback &&
            left.EndCallback == right.EndCallback &&
            SameOptionalToken(left.Extra, right.Extra);
    }

    private static WorkroomComponentParts.PartInfo? Copy(WorkroomComponentParts.PartInfo? value) => value == null ? null! : new WorkroomComponentParts.PartInfo
    {
        Version = value.Version,
        Family = value.Family,
        Kind = value.Kind,
        Tier = value.Tier,
        CapacityGB = value.CapacityGB,
        Specification = value.Specification,
        Intact = value.Intact,
        Current = value.Current,
        Broken = value.Broken,
        Extra = CopyToken(value.Extra)!,
    };

    private static bool Same(WorkroomComponentParts.PartInfo? left, WorkroomComponentParts.PartInfo? right)
    {
        if (ReferenceEquals(left, right)) return true;
        if (left == null || right == null) return false;
        return left.Version == right.Version &&
            left.Family == right.Family &&
            left.Kind == right.Kind &&
            left.Tier == right.Tier &&
            left.CapacityGB == right.CapacityGB &&
            left.Specification == right.Specification &&
            left.Intact == right.Intact &&
            left.Current == right.Current &&
            left.Broken == right.Broken &&
            SameOptionalToken(left.Extra, right.Extra);
    }

    private static WorkroomMachineAssembly.MachineInfo? Copy(WorkroomMachineAssembly.MachineInfo? value) => value == null ? null! : new WorkroomMachineAssembly.MachineInfo
    {
        Version = value.Version,
        Kind = value.Kind,
        Body = Copy(value.Body),
        Parts = CopyList(value.Parts, item => Copy(item))!,
        Extra = CopyToken(value.Extra)!,
    };

    private static bool Same(WorkroomMachineAssembly.MachineInfo? left, WorkroomMachineAssembly.MachineInfo? right)
    {
        if (ReferenceEquals(left, right)) return true;
        if (left == null || right == null) return false;
        return left.Version == right.Version &&
            left.Kind == right.Kind &&
            Same(left.Body, right.Body) &&
            SameList(left.Parts, right.Parts, (a, b) => Same(a, b)) &&
            SameOptionalToken(left.Extra, right.Extra);
    }

    private static WorkroomMachineAssembly.Installed Copy(WorkroomMachineAssembly.Installed value) => value == null ? null! : new WorkroomMachineAssembly.Installed
    {
        Kind = value.Kind,
        Index = value.Index,
        Item = Copy(value.Item),
        Extra = CopyToken(value.Extra)!,
    };

    private static bool Same(WorkroomMachineAssembly.Installed? left, WorkroomMachineAssembly.Installed? right)
    {
        if (ReferenceEquals(left, right)) return true;
        if (left == null || right == null) return false;
        return left.Kind == right.Kind &&
            left.Index == right.Index &&
            Same(left.Item, right.Item) &&
            SameOptionalToken(left.Extra, right.Extra);
    }

    private static T? CopyToken<T>(T? value) where T : JToken => value == null ? null : (T)value.DeepClone();
    private static List<T>? CopyList<T>(List<T>? values, Func<T, T> copy) => values?.Select(copy).ToList();
    private static Dictionary<string, JToken>? CopyFields(Dictionary<string, JToken>? fields) =>
        fields?.ToDictionary(pair => pair.Key, pair => CopyToken(pair.Value)!, StringComparer.Ordinal);
    private static Dictionary<string, Dictionary<string, JToken>>? CopyTags(Dictionary<string, Dictionary<string, JToken>>? tags) =>
        tags?.ToDictionary(pair => pair.Key, pair => CopyFields(pair.Value)!, StringComparer.Ordinal);

    private static bool SameList<T>(List<T>? left, List<T>? right, Func<T, T, bool> same)
    {
        if (ReferenceEquals(left, right)) return true;
        if (left == null || right == null || left.GetType() != right.GetType() || left.Count != right.Count) return false;
        for (var i = 0; i < left.Count; i++) if (!same(left[i], right[i])) return false;
        return true;
    }
    private static bool SameMap<T>(Dictionary<string, T>? left, Dictionary<string, T>? right, Func<T, T, bool> same)
    {
        if (ReferenceEquals(left, right)) return true;
        if (left == null || right == null || left.GetType() != right.GetType() || left.Count != right.Count) return false;
        using var a = left.GetEnumerator();
        using var b = right.GetEnumerator();
        while (a.MoveNext())
            if (!b.MoveNext() || a.Current.Key != b.Current.Key || !same(a.Current.Value, b.Current.Value)) return false;
        return !b.MoveNext();
    }
    private static bool SameBytes(byte[]? left, byte[]? right)
    {
        if (ReferenceEquals(left, right)) return true;
        if (left == null || right == null || left.Length != right.Length) return false;
        for (var i = 0; i < left.Length; i++) if (left[i] != right[i]) return false;
        return true;
    }
    private static bool SameOptionalToken(JToken? left, JToken? right) =>
        ReferenceEquals(left, right) || left != null && right != null && SameToken(left, right);

    private static bool SameScalar(object? left, object? right)
    {
        if (ReferenceEquals(left, right)) return true;
        if (left == null || right == null || left.GetType() != right.GetType()) return false;
        if (left is byte[] bytes) return SameBytes(bytes, (byte[])right);
        if (left is decimal number)
        {
            var a = decimal.GetBits(number); var b = decimal.GetBits((decimal)right);
            for (var i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }
        if (left is double real) return BitConverter.DoubleToInt64Bits(real) == BitConverter.DoubleToInt64Bits((double)right);
        if (left is float single)
            return BitConverter.ToInt32(BitConverter.GetBytes(single), 0) == BitConverter.ToInt32(BitConverter.GetBytes((float)right), 0);
        return Equals(left, right);
    }

    internal static bool SameToken(JToken current, JToken saved)
    {
        if (ReferenceEquals(current, saved)) return true;
        if (current.Type != saved.Type) return false;
        if (saved is JValue value) return SameScalar(((JValue)current).Value, value.Value);
        if (saved is JProperty property && ((JProperty)current).Name != property.Name) return false;
        if (saved is JConstructor constructor && ((JConstructor)current).Name != constructor.Name) return false;
        var left = current.First; var right = saved.First;
        while (left != null && right != null)
        {
            if (!SameToken(left, right)) return false;
            left = left.Next; right = right.Next;
        }
        return left == null && right == null;
    }

    // Comparison-only name projection. Saving and cache guards keep the original labels.
    internal static Snapshot ProjectNames(Snapshot value, Func<string, string, string> project)
    {
        if (!NameTree(value).Any(item => project(item.Identifier, item.Name) != item.Name)) return value;
        var copy = ItemSnapshotData.Copy(value);
        foreach (var item in NameTree(copy)) item.Name = project(item.Identifier, item.Name);
        return copy;
    }

    private static IEnumerable<Snapshot> NameTree(Snapshot value)
    {
        yield return value;
        foreach (var node in value.Nodes)
        {
            foreach (var child in node.SlotItems)
                foreach (var item in NameTree(child)) yield return item;
            if (node.Composition != null)
                foreach (var child in node.Composition)
                    foreach (var item in NameTree(child)) yield return item;
            if (node.Machine != null)
            {
                foreach (var item in NameTree(node.Machine.Body)) yield return item;
                foreach (var child in node.Machine.Parts)
                    foreach (var item in NameTree(child.Item)) yield return item;
            }
        }
    }
}
