using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using Newtonsoft.Json.Linq;
using PCExpansion.Logic.Workroom;

namespace PCExpansion;

// Materials and samples leave the public box in the same after-image that
// records their custody. No native factory is called by Read or a preview.
internal sealed class ProductionRuntime
{
    internal const string CommittedWarning = "committed_with_warning";
    internal const int QueueCapacity = 5;
    internal const int MetalCapacity = 5000;
    internal sealed class BatchView
    {
        internal string Id = "", RecipeId = "";
        internal int Count, Progress, Required, YieldPercent;
        internal bool Started;
    }
    internal sealed class View
    {
        internal string Summary = "", SampleName = "";
        internal bool Locked, CanAdvance, PowerOn;
        internal int Progress, Required, MetalPoints, ReservedMetal;
        internal readonly int MetalCapacity = ProductionRuntime.MetalCapacity;
        internal long StoredMetal;
        internal WorkroomItemCodec.Snapshot? Sample;
        internal long StartFee;
        internal IReadOnlyList<BatchView> Queue = Array.Empty<BatchView>();
    }
    internal sealed class MachineSchedule
    {
        internal int NativeId, MetalPoints, ScanRemaining;
        internal bool Unavailable;
        internal IReadOnlyList<BatchView> Queue = Array.Empty<BatchView>();
    }
    internal IReadOnlyList<MachineSchedule> Schedules()
    {
        if (!Current) return Array.Empty<MachineSchedule>();
        return ((JObject)Ledger()["Machines"]!).Properties().Select(entry =>
        {
            var nativeId = int.Parse(entry.Name, CultureInfo.InvariantCulture);
            if (activity.UnavailableMachines.Contains(entry.Name)) return new MachineSchedule { NativeId = nativeId, Unavailable = true };
            var state = (JObject)entry.Value;
            var scan = state["Scan"] as JObject;
            var queue = ((JArray)state["Queue"]!).Cast<JObject>().Select(batch =>
            {
                var recipe = BatchRecipe(batch);
                return new BatchView { Id = (string)batch["Id"]!, RecipeId = recipe.OutputId,
                    Count = (int)batch["Count"]!, Progress = (int)batch["Progress"]!,
                    Required = ProductionProgress.Required(recipe, (int)batch["Count"]!),
                    Started = (bool)batch["Started"]!, YieldPercent = (int?)batch["Yield"] ?? recipe.BaseYieldPercent };
            }).ToArray();
            return new MachineSchedule { NativeId = nativeId, MetalPoints = (int)state["Metal"]!,
                ScanRemaining = scan == null ? 0 : ProductionCatalog.Find((string)scan["Recipe"]!).ScanWorkPoints - (int)scan["Progress"]!, Queue = queue };
        }).ToArray();
    }
    private sealed class Activity
    {
        internal bool Running;
        internal long CachedEpoch = -1, CachedRevision = -1;
        internal JObject? CachedLedger;
        internal object? CachedSource;
        internal IReadOnlyList<ProductionRecipe>? CachedRecipes;
        internal HashSet<string> UnavailableMachines = new(StringComparer.Ordinal);
        internal Dictionary<JObject, WorkroomStorageState.Record> Held = new();
        internal readonly HashSet<(int Machine, string Cycle)> FailedCycles = new();
    }
    private static readonly ConditionalWeakTable<WorkroomDriver, Activity> activities = new();
    private static readonly Random outcomes = new();
    private readonly WorkroomDriver driver;
    private readonly GameItem? machine;
    private readonly PlayerStore? owner;
    private readonly string? run;
    private readonly int slot;
    private readonly long epoch;
    private readonly Activity activity;
    private long plannedFee;
    internal ProductionRuntime(WorkroomDriver driver) : this(driver, null) { }
    internal ProductionRuntime(WorkroomDriver driver, GameItem? machine)
    {
        this.driver = driver; this.machine = machine;
        owner = NativeGameAccess.ExistingStore; run = owner?.runID; slot = owner?.saveSlotId ?? -1;
        epoch = driver.Storage.State.Epoch;
        activity = activities.GetValue(driver, d => { var value = new Activity(); d.RegisterForeignTransfer(() => value.Running); return value; });
    }
    internal bool Current => ReferenceEquals(WorkroomDriver.Current, driver) && driver.Enabled && driver.SessionValid &&
        owner != null && ReferenceEquals(NativeGameAccess.ExistingStore, owner) && owner.runID == run && owner.saveSlotId == slot &&
        driver.Storage.SessionMatches(owner) && driver.Storage.State.Ready && driver.Storage.State.Epoch == epoch;
    private string MachineKey => machine!.uniqueId.ToString(CultureInfo.InvariantCulture);
    private bool Scanner => machine != null && Core.Clean(machine.identifier) == "pcrepair.component_scanner";
    private ProductionMachine? ManufacturingKind => machine == null ? null : ProductionCycleMachine.Kind(Core.Clean(machine.identifier));
    private bool HasMelter => ManufacturingKind is ProductionMachine.CaseFormer or ProductionMachine.PartsMill;
    private bool Manufacturer => ManufacturingKind.HasValue;
    private bool MachineCurrent => Current && machine != null && (Scanner || Manufacturer) &&
        GeneralHelper.IsItemOwned(machine) && (BatchServiceWorkroomHost.IsHosted(machine) || machine.parentInventory != null) &&
        !ItemSetup.Restoring && !machine.IsTag("ITEM_BEHIND_LOCK_TAG") && !machine.IsTag(MachineBrokenHelper.BROKEN_MACHINE_TAG);

    private JObject Ledger()
    {
        var state = driver.Storage.State;
        var source = state.ProductionStamp;
        if (activity.CachedLedger != null && activity.CachedEpoch == state.Epoch && ReferenceEquals(activity.CachedSource, source) &&
            ReferenceEquals(activity.CachedRecipes, ProductionCatalog.Recipes))
        {
            if (activity.CachedRevision != state.Revision)
            {
                // Unrelated inventory edits cannot change production records.
                // Recheck only their custody against the published indexes.
                foreach (var held in activity.Held.Values)
                    if (state.Find(held.Id) != null || ItemSnapshotFacts.Get(held.Item).Identities.Any(state.OwnsNativeIdentity))
                        throw new InvalidOperationException("生产保管与箱内身份重复。");
                activity.CachedRevision = state.Revision;
            }
            return activity.CachedLedger;
        }
        var ledger = driver.Storage.ProductionState;
        if (!ledger.HasValues) ledger = new JObject { ["Version"] = 1, ["Known"] = new JArray(), ["Machines"] = new JObject() };
        var unavailable = new HashSet<string>(StringComparer.Ordinal);
        var parsed = ValidateLedger(ledger, state.Items, unavailable);
        // Work on the detached ledger. Old saves keep their identity and exact receipts.
        foreach (var entry in ((JObject)ledger["Machines"]!).Properties())
        {
            var machineState = (JObject)entry.Value;
            var legacy = (JArray)machineState["Cycles"]!;
            if (legacy.Count == 0) continue;
            var remaining = new JArray();
            foreach (var token in legacy)
            {
                var id = (string)token!;
                if (CycleSequence(entry.Name, id, out var series, out var number))
                    RecordSequence(machineState, series, number);
                else remaining.Add(id);
            }
            machineState["Cycles"] = remaining;
        }
        // A load can restore the same run, slot, machine and boost nonce. Only
        // durable cycle receipts cross that boundary, never an uncertain attempt.
        if (activity.CachedEpoch != epoch) activity.FailedCycles.Clear();
        activity.UnavailableMachines = unavailable; activity.CachedRecipes = ProductionCatalog.Recipes;
        activity.Held = parsed; activity.CachedSource = source;
        activity.CachedLedger = ledger; activity.CachedEpoch = state.Epoch; activity.CachedRevision = state.Revision;
        return ledger;
    }
    private static ProductionRecipe BatchRecipe(JObject batch)
    {
        var id = (string)batch["Recipe"]!;
        return (int?)batch["RecipeRevision"] == 3 ? ProductionCatalog.Find(id) :
            throw new InvalidOperationException("制造配方版本不兼容。");
    }
    // AMD shares the base blueprint keys. Only its saved output IDs need an inactive-catalog path.
    private static bool InactivePlatformRecipe(string? id) => ReferenceEquals(ProductionCatalog.Recipes, ProductionCatalog.BuiltIn.Recipes) &&
        id != null && (id.StartsWith("pcrepair.component_cpu_amd_", StringComparison.Ordinal) ||
                       id.StartsWith("pcrepair.component_motherboard_amd_", StringComparison.Ordinal));

    private static Dictionary<JObject, WorkroomStorageState.Record> ValidateLedger(JObject ledger,
        IReadOnlyList<WorkroomStorageState.Record> items, HashSet<string>? unavailable)
    {
        var parsed = new Dictionary<JObject, WorkroomStorageState.Record>();
        if ((int?)ledger["Version"] != 1 || ledger["Known"] is not JArray known || ledger["Machines"] is not JObject machines)
            throw new InvalidOperationException("生产账本字段无效。");
        if (known.Any(x => x.Type != JTokenType.String || !ProductionCatalog.TryFind((string)x!, out _)) || known.Select(x => (string)x!).Distinct(StringComparer.Ordinal).Count() != known.Count)
            throw new InvalidOperationException("生产已学清单无效。");
        var recordIds = new HashSet<string>(StringComparer.Ordinal);
        var nativeIds = new HashSet<int>();
        foreach (var record in items)
        {
            recordIds.Add(record.Id);
            nativeIds.UnionWith(ItemSnapshotFacts.Get(record.Item).Identities);
        }
        foreach (var entry in machines.Properties())
        {
            if (!int.TryParse(entry.Name, out _) || entry.Value is not JObject state || state["Queue"] is not JArray queue || queue.Count > QueueCapacity ||
                state["Cycles"] is not JArray cycles || state["Metal"]?.Type != JTokenType.Integer || (int)state["Metal"]! < 0 ||
                cycles.Any(x => x.Type != JTokenType.String || string.IsNullOrEmpty((string?)x)) || cycles.Select(x => (string)x!).Distinct(StringComparer.Ordinal).Count() != cycles.Count)
                throw new InvalidOperationException("生产设备账本无效。");
            if (state.TryGetValue("CycleRanges", out var savedRanges))
            {
                if (savedRanges is not JObject ranges) throw new InvalidOperationException("生产周期区间无效。");
                foreach (var group in ranges.Properties())
                {
                    if ((group.Name != "boost" && !group.Name.StartsWith("night:", StringComparison.Ordinal)) ||
                        group.Value is not JArray spans) throw new InvalidOperationException("生产周期序列无效。");
                    long previous = -2;
                    foreach (var token in spans)
                    {
                        if (token is not JArray pair || pair.Count != 2 || pair[0].Type != JTokenType.Integer ||
                            pair[1].Type != JTokenType.Integer || (long)pair[0] < 0 || (long)pair[0] <= previous + 1 ||
                            (long)pair[1] < (long)pair[0] || (long)pair[1] > int.MaxValue)
                            throw new InvalidOperationException("生产周期区间重叠或无效。");
                        previous = (long)pair[1];
                    }
                }
                foreach (var token in cycles)
                    if (CycleSequence(entry.Name, (string)token!, out var series, out var number) && HasSequence(ranges, series, number))
                        throw new InvalidOperationException("生产周期回执重复。");
            }
            var batchIds = new HashSet<string>(StringComparer.Ordinal);
            if (queue.Any(x => x is not JObject)) throw new InvalidOperationException("生产队列项无效。");
            foreach (var batch in queue.OfType<JObject>())
            {
                var id = (string?)batch["Recipe"];
                var inactive = InactivePlatformRecipe(id);
                var recipe = inactive ? null : ProductionCatalog.Find(id!);
                var count = (int)batch["Count"]!;
                var progress = (int)batch["Progress"]!;
                if ((int?)batch["RecipeRevision"] != 3) throw new InvalidOperationException("制造配方版本不兼容。");
                if (count < 1 || progress < 0 || recipe != null && (count > recipe.BatchLimit || progress >= ProductionProgress.Required(recipe, count)) ||
                    batch["Started"]?.Type != JTokenType.Boolean || batch["Inputs"] is not JArray inputs ||
                    !Guid.TryParseExact((string?)batch["Id"], "N", out _) || !batchIds.Add((string)batch["Id"]!))
                    throw new InvalidOperationException("生产批次无效。");
                var started = (bool)batch["Started"]!;
                if (started ? inputs.Count != 0 || (int?)batch["Yield"] is not int lockedYield || lockedYield < 0 || lockedYield > 100 :
                    progress != 0 || recipe != null && inputs.Count != recipe.Materials.Values.Sum() * count)
                    throw new InvalidOperationException("生产领料或良率无效。");
                var held = inputs.Select(x => ValidateHeld((JObject)x)).ToArray();
                if (recipe == null) unavailable?.Add(entry.Name);
                else if (!started && recipe.Materials.Any(need => held.Count(x => Material(x, need.Key)) != need.Value * count))
                    throw new InvalidOperationException("生产领料配方不符。");
            }
            if (state["Scan"] is JObject scan)
            {
                var sample = ValidateHeld((JObject)scan["Sample"]!);
                var id = (string?)scan["Recipe"];
                var progress = (int)scan["Progress"]!;
                if (InactivePlatformRecipe(id)) unavailable?.Add(entry.Name);
                else if (!ScanRecipe(sample.Item, out var recipe) || recipe.OutputId != id || progress >= recipe.ScanWorkPoints)
                    throw new InvalidOperationException("扫描样品或进度无效。");
                if (sample.Place != "box" || progress < 0 || scan["Started"]?.Type != JTokenType.Boolean)
                    throw new InvalidOperationException("扫描样品或进度无效。");
            }
        }
        return parsed;
        WorkroomStorageState.Record ValidateHeld(JObject raw)
        {
            var held = StorageDocumentCodec.ReadRecord(raw);
            if (!recordIds.Add(held.Id) || ItemSnapshotFacts.Get(held.Item).Identities.Any(id => !nativeIds.Add(id)))
                throw new InvalidOperationException("生产保管与箱内身份重复。");
            parsed.Add(raw, held);
            return held;
        }
    }
    private JObject MachineState(JObject ledger, bool create = false)
    {
        var machines = (JObject)ledger["Machines"]!;
        if (machines[MachineKey] is JObject existing) return existing;
        var state = new JObject { ["Queue"] = new JArray(), ["Cycles"] = new JArray(), ["Metal"] = 0 };
        if (create) machines[MachineKey] = state;
        return state;
    }
    private static bool Knows(JArray known, ProductionRecipe recipe) =>
        known.Any(x => (string?)x == recipe.BlueprintId);
    internal bool IsKnown(string id) => Current && ProductionCatalog.TryFind(id, out var recipe) &&
        Knows((JArray)Ledger()["Known"]!, recipe);
    internal bool CanLearn(string id, out string reason)
    {
        reason = !Current || driver.Storage.Busy || activity.Running ? "unavailable" :
            !ProductionCatalog.TryFind(id, out _) ? "unsupported" : IsKnown(id) ? "known" : "";
        return reason.Length == 0;
    }
    internal bool HasCustody(GameItem item)
    {
        if (item == null || !ProductionCycleMachine.IsMachine(Core.Clean(item.identifier))) return false;
        if (!Current) return true;
        var key = item.uniqueId.ToString(CultureInfo.InvariantCulture);
        var states = (JObject)Ledger()["Machines"]!;
        return states[key] is JObject state && (state["Scan"] is JObject || ((JArray)state["Queue"]!).Count != 0);
    }
    internal IReadOnlyList<ProductionRecipe> Recipes
    {
        get
        {
            if (!MachineCurrent || !Manufacturer) return Array.Empty<ProductionRecipe>();
            var ledger = Ledger();
            if (activity.UnavailableMachines.Contains(MachineKey)) return Array.Empty<ProductionRecipe>();
            var known = new HashSet<string>(((JArray)ledger["Known"]!).Select(x => (string)x!), StringComparer.Ordinal);
            return ProductionCatalog.Recipes.Where(x => x.Machine == ManufacturingKind && known.Contains(x.BlueprintId)).ToArray();
        }
    }
    internal bool TryLearn(string id, out string reason) => TryLearn(id, 0, out reason);
    internal bool TryLearn(string id, int purchasePrice, out string reason)
    {
        if (!CanLearn(id, out reason)) return false;
        if (purchasePrice < 0) { reason = "quantity"; return false; }
        var recipe = ProductionCatalog.Find(id);
        return Change((ledger, next) =>
        {
            var known = (JArray)ledger["Known"]!;
            if (Knows(known, recipe)) return "known";
            if (owner!.GetCash() < purchasePrice) return "missing_cash";
            Pay(purchasePrice); known.Add(recipe.BlueprintId);
            foreach (var entry in ((JObject)ledger["Machines"]!).Properties())
            {
                var state = (JObject)entry.Value;
                if (activity.UnavailableMachines.Contains(entry.Name) || state["Scan"] is not JObject scan ||
                    ProductionCatalog.Find((string)scan["Recipe"]!).BlueprintId != recipe.BlueprintId) continue;
                next.Add(WorkroomStorageState.Copy(StorageDocumentCodec.ReadRecord((JObject)scan["Sample"]!), "box", ""));
                state.Remove("Scan");
            }
            return "";
        }, false, out reason);
    }
    internal bool CanScan(string recordId, out string reason)
    {
        reason = "unsupported";
        var record = driver.Storage.State.Find(recordId);
        return record != null && record.Place == "box" && CanSelectSample(record.Item, out reason);
    }
    internal bool CanSelectSample(WorkroomItemCodec.Snapshot item, out string reason)
    {
        if (!MachineCurrent || !Scanner || driver.Storage.Busy || activity.Running) { reason = "unavailable"; return false; }
        reason = ScanSelectionReason(item, Ledger());
        return reason.Length == 0;
    }
    private string ScanSelectionReason(WorkroomItemCodec.Snapshot item, JObject ledger)
    {
        if (!Scanner || !ScanRecipe(item, out var recipe)) return "unsupported";
        if (Knows((JArray)ledger["Known"]!, recipe)) return "known";
        if (MachineState(ledger)["Scan"] is JObject) return "busy";
        return item.Broken && MachineryHelper.GetCurrentQualityBonus(machine!) < recipe.BrokenScanQuality ? "waiting" : "";
    }
    internal static bool ScanRecipe(WorkroomItemCodec.Snapshot sample, out ProductionRecipe recipe)
    {
        var id = sample.Identifier.EndsWith("_broken", StringComparison.Ordinal) ? sample.Identifier.Substring(0, sample.Identifier.Length - 7) : sample.Identifier;
        return ProductionCatalog.TryFind(id, out recipe!) && recipe.CanScan && WorkroomItemCodec.IsUnassembledSingle(sample) &&
            (recipe.IsCpu || sample.Nodes[0].Part != null) && !CollectionProtection.Contains(sample) && !CollectionAcquisition.BoxReward(sample.Nodes[0].UniqueId);
    }
    internal IReadOnlyList<WorkroomStorageState.Record> Candidates()
    {
        if (!MachineCurrent || !Scanner) return Array.Empty<WorkroomStorageState.Record>();
        var ledger = Ledger();
        if (MachineState(ledger)["Scan"] is JObject) return Array.Empty<WorkroomStorageState.Record>();
        var known = new HashSet<string>(((JArray)ledger["Known"]!).Select(x => (string)x!), StringComparer.Ordinal);
        var samples = new Dictionary<string, WorkroomStorageState.Record>(StringComparer.Ordinal);
        foreach (var record in driver.Storage.State.Items)
        {
            if (record.Place != "box" || !ScanRecipe(record.Item, out var recipe) || known.Contains(recipe.BlueprintId)) continue;
            if (!samples.TryGetValue(recipe.BlueprintId, out var previous) || previous.Item.Broken && !record.Item.Broken)
                samples[recipe.BlueprintId] = record;
        }
        return samples.Values.ToArray();
    }
    internal bool TryStartScan(string recordId, out string reason) => Change((ledger, next) =>
    {
        var record = next.FirstOrDefault(x => x.Id == recordId && x.Place == "box");
        if (record == null) return "changed";
        var rejected = ScanSelectionReason(record.Item, ledger);
        if (rejected.Length != 0) return rejected;
        ScanRecipe(record.Item, out var recipe);
        MachineState(ledger, true)["Scan"] = new JObject { ["Recipe"] = recipe.OutputId, ["Sample"] = StorageDocumentCodec.RecordToken(record),
            ["Progress"] = 0, ["Started"] = false };
        next.Remove(record); return "";
    }, true, out reason);

    internal View Read()
    {
        if (!MachineCurrent) return new View { Summary = "unavailable" };
        var ledger = Ledger();
        var state = MachineState(ledger);
        if (activity.UnavailableMachines.Contains(MachineKey))
            return new View { Summary = "unsupported", PowerOn = ProductionCycleMachine.PowerOn(machine!),
                Locked = (bool?)state["Scan"]?["Started"] == true || ((JArray)state["Queue"]!).Any(batch => (bool)batch["Started"]!) };
        var batches = ((JArray)state["Queue"]!).Cast<JObject>().Select(batch =>
        {
            var recipe = BatchRecipe(batch);
            return new BatchView { Id = (string)batch["Id"]!, RecipeId = recipe.OutputId, Count = (int)batch["Count"]!,
                Progress = (int)batch["Progress"]!, Required = ProductionProgress.Required(recipe, (int)batch["Count"]!),
                Started = (bool)batch["Started"]!, YieldPercent = (int?)batch["Yield"] ?? recipe.BaseYieldPercent };
        }).ToArray();
        var view = new View { Queue = batches, MetalPoints = (int)state["Metal"]!, ReservedMetal = ReservedMetal(state),
            PowerOn = ProductionCycleMachine.PowerOn(machine!), Locked = batches.Any(x => x.Started), CanAdvance = batches.Length != 0 };
        view.StoredMetal = (long)view.MetalPoints + view.ReservedMetal;
        if (batches.Length != 0 && !batches[0].Started)
            view.StartFee = checked(ProductionCatalog.Find(batches[0].RecipeId).ProcessFee * batches[0].Count);
        if (state["Scan"] is JObject scan)
        {
            var recipe = ProductionCatalog.Find((string)scan["Recipe"]!);
            var sample = activity.Held[(JObject)scan["Sample"]!];
            view.Sample = sample.Item; view.SampleName = sample.Item.Name; view.Progress = (int)scan["Progress"]!; view.Required = recipe.ScanWorkPoints;
            view.Locked = (bool)scan["Started"]!; view.CanAdvance = true;
            if (!view.Locked && !Knows((JArray)ledger["Known"]!, recipe)) view.StartFee = recipe.ScanFee;
        }
        view.CanAdvance &= view.PowerOn;
        return view;
    }
    internal View Read(int quality)
    {
        var view = Read();
        foreach (var batch in view.Queue)
            if (!batch.Started) batch.YieldPercent = ProductionProgress.Yield(ProductionCatalog.Find(batch.RecipeId).BaseYieldPercent, quality);
        return view;
    }
    internal bool TryEnqueue(string recipeId, int count, out string reason) => Change((ledger, next) =>
    {
        if (!Manufacturer || !ProductionCatalog.TryFind(recipeId, out var recipe) || recipe.Machine != ManufacturingKind) return "unsupported";
        if (!IsKnown(recipeId)) return "unknown";
        if (count < 1 || count > recipe.BatchLimit) return "quantity";
        var state = MachineState(ledger, true); var queue = (JArray)state["Queue"]!;
        if (queue.Count >= QueueCapacity) return "queue_full";
        var inputs = Take(next, recipe, count);
        if (inputs == null) return "missing_material";
        var metal = checked(recipe.MetalPoints * count);
        if ((int)state["Metal"]! < metal) return "missing_metal";
        state["Metal"] = (int)state["Metal"]! - metal;
        queue.Add(new JObject { ["Id"] = Guid.NewGuid().ToString("N"), ["Recipe"] = recipeId, ["RecipeRevision"] = 3, ["Count"] = count,
            ["Progress"] = 0, ["Started"] = false, ["Inputs"] = new JArray(inputs.Select(StorageDocumentCodec.RecordToken)) });
        return "";
    }, true, out reason);
    private static List<WorkroomStorageState.Record>? Take(List<WorkroomStorageState.Record> next, ProductionRecipe recipe, int count)
    {
        var inputs = new List<WorkroomStorageState.Record>();
        foreach (var need in recipe.Materials)
        {
            var total = checked(need.Value * count);
            var candidates = next.Where(x => Material(x, need.Key));
            if (need.Key == "metal_ingot") candidates = candidates.Where(x => MetalInput(x.Item)).OrderBy(x => MetalValue(x.Item));
            var found = candidates.Take(total).ToArray();
            if (found.Length != total) return null;
            inputs.AddRange(found);
        }
        foreach (var input in inputs) next.Remove(input);
        return inputs;
    }
    private long materialEpoch = -1, materialRevision = -1;
    private IReadOnlyList<ProductionSupply>? countedSupplies;
    private Dictionary<string, int> materialCounts = new(StringComparer.Ordinal);

    // One bounded table per machine view. A new session, box contents or published
    // supply catalog changes the counts. Balance, quality and page changes reuse them.
    internal IReadOnlyDictionary<string, int> AvailableMaterials()
    {
        var state = driver.Storage.State;
        var items = state.Items; // Refresh the projection before reading its stamps.
        var supplies = ProductionCatalog.Supplies;
        if (materialEpoch == state.Epoch && materialRevision == state.CatalogRevision &&
            ReferenceEquals(countedSupplies, supplies)) return materialCounts;
        var counts = supplies.ToDictionary(supply => supply.ItemId, _ => 0, StringComparer.Ordinal);
        foreach (var record in items)
        {
            var id = record.Item.Identifier;
            if (counts.TryGetValue(id, out var count) && Material(record, id) && (id != "metal_ingot" || MetalInput(record.Item)))
                counts[id] = count + 1;
        }
        materialCounts = counts;
        countedSupplies = supplies;
        materialEpoch = state.Epoch;
        materialRevision = state.CatalogRevision;
        return counts;
    }

    private static bool Material(WorkroomStorageState.Record item, string id) => item.Place == "box" && item.Item.Identifier == id &&
        item.Item.Count == 1 && !item.Item.Broken && WorkroomItemCodec.IsUnassembledSingle(item.Item) && !CollectionProtection.Contains(item.Item);
    internal IReadOnlyList<WorkroomStorageState.Record> MetalCandidates() => !MachineCurrent || !HasMelter ? Array.Empty<WorkroomStorageState.Record>() :
        driver.Storage.State.Items.Where(x => x.Place == "box" && MetalInput(x.Item)).ToArray();
    internal static int MetalValue(WorkroomItemCodec.Snapshot item)
    {
        if (!WorkroomItemCodec.IsUnassembledSingle(item)) return 0;
        var node = item.Nodes[0];
        if (item.Identifier == "scrap_metal") return item.Broken ? 0 : 20;
        if (item.Identifier != "metal_ingot")
        {
            var spec = ComponentCatalog.Find(item.Identifier);
            return item.Broken && spec != null && spec.Broken && spec.Owner.IsCase &&
                !WorkroomMachineAssembly.ActiveTag(node, CaseUnboxing.LockedTagName) &&
                !WorkroomMachineAssembly.ActiveTag(node, WorkroomCrateContents.Tag) ? spec.Tier * 60 : 0;
        }
        if (item.Broken) return 0;
        // IngotPurityHelper.GetPurity reads GameItem.GetTagReadonly, i.e. the effective modified tag.
        if (!node.ModifiedState.TryGetValue("INGOT_PURITY_TAG", out var tag)) return 0;
        if ((bool?)tag["valueEnabled"] != true) return 0;
        return (string?)tag["internalValueString"] switch
        {
            "INGOT_PURITY_VERY_LOW" => 75, "INGOT_PURITY_LOW" => 85, "INGOT_PURITY_FAIR" => 100,
            "INGOT_PURITY_HIGH" => 125, "INGOT_PURITY_VERY_HIGH" => 150, "INGOT_PURITY_PERFECT" => 300, _ => 0
        };
    }
    private static int ReservedMetal(JObject state) => checked(((JArray)state["Queue"]!).Cast<JObject>()
        .Where(batch => !(bool)batch["Started"]!).Sum(batch => BatchRecipe(batch).MetalPoints * (int)batch["Count"]!));
    private static bool MetalInput(WorkroomItemCodec.Snapshot item) => MetalValue(item) > 0 && !CollectionProtection.Contains(item) && !WorkroomItemCodec.Identities(item).Any(CollectionAcquisition.BoxReward);
    private static bool FitsMetal(JObject state, long amount) => amount > 0 && (long)(int)state["Metal"]! + ReservedMetal(state) + amount <= MetalCapacity;
    internal bool CanLoadMetal(int amount, out string reason)
    {
        if (!MachineCurrent || !HasMelter || driver.Storage.Busy || activity.Running) { reason = "unavailable"; return false; }
        var state = MachineState(Ledger());
        reason = activity.UnavailableMachines.Contains(MachineKey) ? "unsupported" :
            amount <= 0 ? "quantity" : FitsMetal(state, amount) ? "" : "metal_capacity";
        return reason.Length == 0;
    }
    internal bool CanLoadMetal(WorkroomItemCodec.Snapshot item, out string reason)
    {
        if (!MetalInput(item)) { reason = "unsupported"; return false; }
        return CanLoadMetal(MetalValue(item), out reason);
    }
    internal bool TryLoadMetal(string recordId, out string reason) => LoadMetals(new[] { recordId }, true, out reason);
    internal bool TryLoadMetals(IReadOnlyList<string> recordIds, out string reason) => LoadMetals(recordIds, false, out reason);
    private bool LoadMetals(IReadOnlyList<string> recordIds, bool allowRoom, out string reason)
    {
        if (recordIds == null || recordIds.Count == 0) { reason = "quantity"; return false; }
        var ids = recordIds.ToArray();
        if (ids.Any(string.IsNullOrEmpty) || ids.Distinct(StringComparer.Ordinal).Count() != ids.Length) { reason = "changed"; return false; }
        return Change((ledger, next) =>
        {
            if (!HasMelter) return "unsupported";
            var inputs = new List<WorkroomStorageState.Record>(); long amount = 0;
            foreach (var id in ids)
            {
                var input = next.FirstOrDefault(x => x.Id == id);
                if (input == null || input.Place != "box" && (!allowRoom || input.Place != "room") || !MetalInput(input.Item)) return "changed";
                inputs.Add(input); amount += MetalValue(input.Item);
            }
            var state = MachineState(ledger, true);
            if (!FitsMetal(state, amount)) return "metal_capacity";
            state["Metal"] = checked((int)state["Metal"]! + (int)amount);
            foreach (var input in inputs) next.Remove(input);
            return "";
        }, true, out reason);
    }
    internal bool PausedForMissingRecipe(int identity)
    {
        if (ComponentCatalog.AmdEnabled || identity <= 0 || !Current) return false;
        Ledger();
        return activity.UnavailableMachines.Contains(identity.ToString(CultureInfo.InvariantCulture));
    }

    internal bool TrySetPower(bool on, out string reason)
    {
        try
        {
            return Change((ledger, next) =>
            {
                if (!Manufacturer) return "unsupported";
                ProductionCycleMachine.SetPower(machine!, on);
                return IncludeMachineState(next, null);
            }, true, out reason, powerSwitch: on);
        }
        finally { if (Current && !driver.Storage.Busy) BatchServiceWorkroomHost.FlushMachine(machine!); }
    }
    internal bool TryCancel(string batchId, out string reason) => Change((ledger, next) =>
    {
        var state = MachineState(ledger, true);
        if (Scanner && state["Scan"] is JObject scan && batchId == "scan")
        {
            if ((bool)scan["Started"]!) return "started";
            next.Add(WorkroomStorageState.Copy(StorageDocumentCodec.ReadRecord((JObject)scan["Sample"]!), "box", ""));
            state.Remove("Scan"); return "";
        }
        return CancelBatch(state, next, batchId);
    }, true, out reason);
    private static string CancelBatch(JObject state, List<WorkroomStorageState.Record> next, string batchId)
    {
        var queue = (JArray)state["Queue"]!;
        var batch = queue.OfType<JObject>().FirstOrDefault(x => (string?)x["Id"] == batchId);
        if (batch == null) return "changed";
        if ((bool)batch["Started"]!) return "started";
        foreach (var raw in (JArray)batch["Inputs"]!) next.Add(WorkroomStorageState.Copy(StorageDocumentCodec.ReadRecord((JObject)raw), "box", ""));
        state["Metal"] = checked((int)state["Metal"]! + BatchRecipe(batch).MetalPoints * (int)batch["Count"]!);
        batch.Remove(); return "";
    }
    internal bool TryResize(string batchId, int count, out string reason) => Change((ledger, next) =>
    {
        var state = MachineState(ledger, true);
        var batch = ((JArray)state["Queue"]!).OfType<JObject>().FirstOrDefault(x => (string?)x["Id"] == batchId);
        if (batch == null) return "changed";
        if ((bool)batch["Started"]!) return "started";
        var recipe = BatchRecipe(batch);
        if (count < 1 || count > recipe.BatchLimit) return "quantity";
        var oldCount = (int)batch["Count"]!; var held = ((JArray)batch["Inputs"]!).Select(x => StorageDocumentCodec.ReadRecord((JObject)x)).ToList();
        if (count > oldCount)
        {
            var extra = Take(next, recipe, count - oldCount);
            if (extra == null) return "missing_material";
            if ((int)state["Metal"]! < recipe.MetalPoints * (count - oldCount)) return "missing_metal";
            held.AddRange(extra);
        }
        else foreach (var need in recipe.Materials)
        {
            foreach (var item in held.Where(x => x.Item.Identifier == need.Key).Take(need.Value * (oldCount - count)).ToArray())
            { held.Remove(item); next.Add(WorkroomStorageState.Copy(item, "box", "")); }
        }
        state["Metal"] = checked((int)state["Metal"]! - recipe.MetalPoints * (count - oldCount));
        batch["Count"] = count; batch["Inputs"] = new JArray(held.Select(StorageDocumentCodec.RecordToken)); return "";
    }, true, out reason);

    // Only the two native formats have numeric sequences. Keep arbitrary or noncanonical
    // IDs verbatim. A gap is a genuinely unused cycle, even below the largest receipt.
    private static bool CycleSequence(string machineKey, string id, out string series, out int number)
    {
        number = 0;
        series = "boost";
        string digits;
        var boost = "boost:" + machineKey + ":";
        if (id.StartsWith(boost, StringComparison.Ordinal)) digits = id.Substring(boost.Length);
        else
        {
            if (!id.StartsWith("night:", StringComparison.Ordinal) || !id.EndsWith(":" + machineKey, StringComparison.Ordinal)) return false;
            var end = id.Length - machineKey.Length - 1;
            if (end <= 6) return false;
            var start = id.LastIndexOf(':', end - 1);
            if (start < 5) return false;
            series = id.Substring(0, start);
            digits = id.Substring(start + 1, end - start - 1);
        }
        return int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out number) &&
            digits == number.ToString(CultureInfo.InvariantCulture);
    }

    // Find the first span whose end reaches the requested number.
    private static int SequencePosition(JArray spans, int number)
    {
        int low = 0, high = spans.Count;
        while (low < high)
        {
            var middle = low + (high - low) / 2;
            if ((int)spans[middle][1]! < number) low = middle + 1;
            else high = middle;
        }
        return low;
    }
    private static bool HasSequence(JObject? ranges, string series, int number)
    {
        if (ranges?[series] is not JArray spans) return false;
        var i = SequencePosition(spans, number);
        return i < spans.Count && (int)spans[i][0]! <= number;
    }
    private static bool HasCycle(JObject state, string key, string id) =>
        CycleSequence(key, id, out var series, out var number) && HasSequence(state["CycleRanges"] as JObject, series, number) ||
        ((JArray)state["Cycles"]!).Any(token => (string?)token == id);

    private static void RecordSequence(JObject state, string series, int number)
    {
        var ranges = state["CycleRanges"] as JObject;
        if (ranges == null) state["CycleRanges"] = ranges = new JObject();
        var spans = ranges[series] as JArray;
        if (spans == null) ranges[series] = spans = new JArray();
        var i = SequencePosition(spans, number);
        var joinsNext = i < spans.Count && (long)spans[i][0]! == (long)number + 1;
        if (i > 0 && (long)spans[i - 1][1]! + 1 == number)
        {
            spans[i - 1][1] = joinsNext ? (int)spans[i][1]! : number;
            if (joinsNext) spans.RemoveAt(i);
        }
        else if (joinsNext) spans[i][0] = number;
        else spans.Insert(i, new JArray(number, number));
    }

    internal bool CanAdvance(int quality) => CanAdvance(null, quality);
    internal bool CanAdvance(string? cycleId, int quality)
    {
        if (!MachineCurrent || !ProductionCycleMachine.PowerOn(machine!) || activity.Running) return false;
        var ledger = Ledger();
        if (activity.UnavailableMachines.Contains(MachineKey)) return false;
        var state = MachineState(ledger);
        if (cycleId != null && (cycleId.Length == 0 || activity.FailedCycles.Contains((machine!.uniqueId, cycleId)) || HasCycle(state, MachineKey, cycleId))) return false;
        if (Scanner && state["Scan"] is JObject scan)
        {
            var recipe = ProductionCatalog.Find((string)scan["Recipe"]!);
            var sample = activity.Held[(JObject)scan["Sample"]!];
            var already = Knows((JArray)ledger["Known"]!, recipe);
            return (already || !sample.Item.Broken || quality >= recipe.BrokenScanQuality) &&
                ((bool)scan["Started"]! || already || owner!.GetCash() >= recipe.ScanFee);
        }
        var batch = ((JArray)state["Queue"]!).OfType<JObject>().FirstOrDefault();
        return Manufacturer && batch != null && ((bool)batch["Started"]! || owner!.GetCash() >= checked(BatchRecipe(batch).ProcessFee * (int)batch["Count"]!));
    }
    internal bool Advance(string cycleId, int workPoints, int quality, out string reason) =>
        AdvanceCycle(cycleId, workPoints, quality, null, null, out reason);

    internal bool AdvanceTurbo(string cycleId, int workPoints, int quality, GameItemElement tool,
        WorkroomStorageState.Record? storedTool, out string reason) =>
        AdvanceCycle(cycleId, workPoints, quality, tool, storedTool, out reason);

    private bool AdvanceCycle(string cycleId, int workPoints, int quality, GameItemElement? tool,
        WorkroomStorageState.Record? storedTool, out string reason)
    {
        if (workPoints <= 0 || !CanAdvance(cycleId, quality)) { reason = "waiting"; return false; }
        return Change((ledger, next) =>
        {
            var state = MachineState(ledger, true);
            if (HasCycle(state, MachineKey, cycleId)) return "repeated";
            var toolIndex = storedTool == null ? -1 : next.IndexOf(storedTool);
            if (storedTool != null && toolIndex < 0) return "changed";
            if (CycleSequence(MachineKey, cycleId, out var series, out var number)) RecordSequence(state, series, number);
            else ((JArray)state["Cycles"]!).Add(cycleId);
            if (Scanner && state["Scan"] is JObject scan)
            {
                var recipe = ProductionCatalog.Find((string)scan["Recipe"]!);
                var known = (JArray)ledger["Known"]!;
                var already = Knows(known, recipe);
                if (!(bool)scan["Started"]! && !already) Pay(recipe.ScanFee);
                scan["Started"] = true;
                scan["Progress"] = Math.Min(recipe.ScanWorkPoints, checked((int)scan["Progress"]! + workPoints));
                if (already || (int)scan["Progress"]! >= recipe.ScanWorkPoints)
                {
                    if (!already) known.Add(recipe.BlueprintId);
                    next.Add(WorkroomStorageState.Copy(StorageDocumentCodec.ReadRecord((JObject)scan["Sample"]!), "box", ""));
                    state.Remove("Scan");
                }
            }
            else
            {
                var batch = ((JArray)state["Queue"]!).OfType<JObject>().First();
                var recipe = BatchRecipe(batch); var count = (int)batch["Count"]!;
                if (!(bool)batch["Started"]!)
                {
                    Pay(checked(recipe.ProcessFee * count)); batch["Yield"] = ProductionProgress.Yield(recipe.BaseYieldPercent, quality);
                    batch["Started"] = true; batch["Inputs"] = new JArray();
                }
                batch["Progress"] = Math.Min(ProductionProgress.Required(recipe, count), checked((int)batch["Progress"]! + workPoints));
                if ((int)batch["Progress"]! >= ProductionProgress.Required(recipe, count))
                {
                    // Lock each native result before publication. Publication and removal
                    // of the finished batch share one image, so reload cannot re-roll it.
                    for (var i = 0; i < count; i++)
                    {
                        var good = outcomes.Next(100) < (int)batch["Yield"]!;
                        var value = good ? recipe.PerfectValue : Recycling.ManufacturedBrokenValue(recipe.PerfectValue, recipe.UnitCost);
                        WorkroomItemCodec.Snapshot item;
                        try { item = ProductionOutput.Create(recipe, good, value); }
                        catch (Exception error) { return BoundaryFailure(cycleId, "创建产物", error); }
                        next.Add(new WorkroomStorageState.Record { Item = item });
                    }
                    batch.Remove();
                }
            }
            if (tool != null)
            {
                try { ProductionCycleMachine.ApplyTurboTool(tool, machine!); }
                catch (Exception error) { return BoundaryFailure(cycleId, "加速器回调", error); }
                if (storedTool != null)
                {
                    if (tool.IsDestroyed()) next.RemoveAt(toolIndex);
                    else
                    {
                        WorkroomItemCodec.Snapshot snapshot;
                        try { snapshot = WorkroomItemCodec.Capture(tool); }
                        catch (Exception error) { return BoundaryFailure(cycleId, "记录加速器", error); }
                        next[toolIndex] = WorkroomStorageState.Copy(storedTool, item: snapshot);
                    }
                }
            }
            return IncludeMachineState(next, cycleId);
        }, true, out reason, cycleId);
    }

    private string IncludeMachineState(List<WorkroomStorageState.Record> next, string? cycle)
    {
        var error = BatchServiceWorkroomHost.IncludeState(machine!, next, reportCapture: true);
        return error == null ? "" : BoundaryFailure(cycle, "记录设备", error);
    }

    internal string BoundaryFailure(string? cycle, string stage, Exception error, bool committed = false)
    {
        var sameSession = driver.Storage.State.Epoch == epoch;
        if (cycle != null && !committed && sameSession)
            activity.FailedCycles.Add((machine!.uniqueId, cycle));
        // The cycle caller displays a committed publication warning after its native follow-up.
        var notifyNow = sameSession && (cycle == null || !committed);
        ProductionNightHooks.ReportMachineFailure(notifyNow ? driver : null, stage, machine?.uniqueId ?? 0, error, committed);
        return committed ? CommittedWarning : "failed";
    }

    private void Pay(long fee)
    {
        plannedFee = checked(plannedFee + fee);
    }
    private bool Change(Func<JObject, List<WorkroomStorageState.Record>, string> change, bool requireMachine, out string reason, string? cycle = null, bool? powerSwitch = null)
    {
        var rejected = "unavailable"; var committed = false;
        if (!Current || requireMachine && !MachineCurrent || activity.Running) { reason = rejected; return false; }
        driver.Storage.TryRunCommand(() =>
        {
            activity.Running = true;
            try
            {
                var revision = driver.Storage.State.Revision;
                plannedFee = 0;
                var currentLedger = Ledger();
                if (requireMachine && powerSwitch != false && activity.UnavailableMachines.Contains(MachineKey)) { rejected = "unsupported"; return; }
                // The switch changes native equipment only. Its inventory publication shares
                // the immutable production document, including all historical cycle receipts.
                var ledger = powerSwitch.HasValue ? currentLedger : (JObject)currentLedger.DeepClone();
                var next = driver.Storage.State.Items.ToList();
                rejected = change(ledger, next);
                if (rejected.Length != 0) return;
                if (!Current || driver.Storage.State.Revision != revision) { rejected = "changed"; return; }
                FormalStoragePublication proof;
                if (powerSwitch.HasValue) proof = driver.Storage.PrepareExternalReplacement(next, epoch, revision);
                else
                {
                    ValidateLedger(ledger, next, null);
                    proof = driver.Storage.PrepareProductionReplacement(next, ledger, epoch, revision);
                }

                var cash = owner!.GetCash();
                if (plannedFee < 0 || plannedFee > int.MaxValue || cash < plannedFee)
                { rejected = "missing_cash"; return; }
                if (plannedFee != 0)
                {
                    try { owner.PayMoney((int)plannedFee, false); }
                    catch (Exception error) { rejected = BoundaryFailure(cycle, "扣费", error); return; }
                }
                if (!Current || owner.GetCash() != cash - plannedFee)
                {
                    rejected = BoundaryFailure(cycle, "核对扣费", new InvalidOperationException("生产费用未能确认。"));
                    return;
                }
                driver.Storage.CommitExternalPublication(proof);
                committed = true;
                var notification = driver.Storage.State.RefreshProductionNotification();
                if (notification != null) rejected = BoundaryFailure(cycle, "库存通知", notification, committed);
            }
            finally { activity.Running = false; }
        });
        reason = rejected; return committed;
    }
}
