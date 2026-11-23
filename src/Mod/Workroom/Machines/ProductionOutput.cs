using System;
using System.Globalization;

namespace PCExpansion;

internal static class ProductionOutput
{
    internal const string CaseValueTag = "PCEXPANSION_MANUFACTURED_CASE_VALUE";
    internal static WorkroomItemCodec.Snapshot Create(ProductionRecipe recipe, bool good, long value) =>
        WorkroomComponentParts.CaptureFactory(() =>
        {
            if (!recipe.OutputId.StartsWith("pcrepair.computer_case_t", StringComparison.Ordinal))
            {
                var id = recipe.OutputId + (good ? "" : "_broken");
                var isPart = ItemSetup.Definitions[id].IsPart;
                var part = ItemSetup.CreateNew(id, isPart ? new PartValues(recipe.PerfectValue, value) : null);
                try { if (!isPart) part.SetValue(value); GeneralHelper.SetItemOwned(part, true); return part; }
                catch
                {
                    WorkroomItemCodec.Destroy(new WorkroomItemCodec.Candidate { Root = part, Nodes = new() { part } });
                    throw;
                }
            }
            // The broken ordinary-case factory rolls a loot crate. Production
            // starts with its empty intact body, without invoking that initializer.
            var item = ItemSetup.CreateNew(recipe.OutputId);
            try
            {
                item.EnableTag(CaseUnboxing.SpawnedTagName, false);
                CaseUnboxing.ReleaseWorkroomLock(item);
                WorkroomCrateContents.Clear(item);
                if (!good)
                {
                    ComponentItemDefinitions.ApplyWhole(item, recipe.OutputId + "_broken");
                    item.ModifyTag(CaseValueTag, tag => tag.Enable().SetString(value.ToString(CultureInfo.InvariantCulture)));
                }
                item.SetValue(value); GeneralHelper.SetItemOwned(item, true);
                return item;
            }
            catch
            {
                WorkroomItemCodec.Destroy(new WorkroomItemCodec.Candidate { Root = item, Nodes = new() { item } });
                throw;
            }
        });
}
