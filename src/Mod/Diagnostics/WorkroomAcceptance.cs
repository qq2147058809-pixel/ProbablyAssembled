// Copyright © 2026 阿铭。复用须先取得作者书面许可，详见项目根目录COPYRIGHT.md。
#if FORMAL_DIAGNOSTICS
using System;
using System.Security.Cryptography;
using System.Text;
using PCExpansion.Presentation.Workroom;
using System.Collections.Generic;
using System.Linq;
using PCExpansion.Logic.Workroom;
using System.Runtime.CompilerServices;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using PCExpansion.FormalR02;
using UnityEngine.SceneManagement;

namespace PCExpansion;

// This diagnostic owns only its receipt. Inventory changes use the same native
// factories and workroom commands as players; FormalStorage remains the writer.
internal sealed class WorkroomAcceptance
{
    private readonly WorkroomDriver driver;
    private readonly NativeAcceptanceCommands diagnostics;
    internal WorkroomAcceptance(WorkroomDriver driver, NativeAcceptanceCommands diagnostics)
    { this.driver = driver; this.diagnostics = diagnostics; }

    private PartProcessingRuntime.View ProcessingView(PartProcessingMode mode)
    {
        var runtime = driver.PartProcessing;
        runtime.OpenPreview(mode);
        return runtime.GetPreview(mode);
    }
    private void ConfirmProcessing(PartProcessingMode mode)
    {
        var runtime = driver.PartProcessing;
        runtime.Confirm(runtime.GetPreview(mode).Token);
    }
    private ComponentAssemblyRuntime.View SplitView()
    {
        var runtime = driver.ComponentAssembly;
        runtime.OpenPreview();
        return runtime.PreviewSplit(State.Epoch);
    }
    private bool AssembleComponent(string family)
    {
        var runtime = driver.ComponentAssembly;
        runtime.OpenPreview();
        var preview = runtime.PreviewAssembly(family, State.Epoch);
        return runtime.Confirm(preview.Token) == ComponentAssemblyOutcome.Committed;
    }
    private MachineAssemblyRuntime.View AssemblyView(string family)
    {
        var runtime = driver.MachineAssembly;
        runtime.OpenPreview();
        return runtime.Preview(family, State.Epoch);
    }
    private MachineAssemblyOutcome ConfirmAssembly(string family, bool disassemble)
    {
        var view = AssemblyView(family);
        return driver.MachineAssembly.Confirm(disassemble ? view.DisassembleToken : view.AssembleToken);
    }

    private MachineRepairRuntime.View MachineView(string family)
    {
        return driver.OpenOwnedRepairPreview(family)!.GetPreview(family);
    }
    private void ConfirmMachine(string family)
    {
        var runtime = driver.OwnedRepairRuntime!;
        var token = runtime.GetPreview(family).Token;
        if (token?.Context.Epoch == State.Epoch) runtime.Confirm(token);
    }

    internal const string Key = "pcexpansion:r03.auto.v1";
    private bool running;
    private WorkroomItemCodec.Candidate? fixture;
    private sealed class PendingRequest
    {
        internal readonly PlayerStore Owner;
        internal readonly string Run;
        internal readonly int Slot, Scene;
        internal readonly Action<string> Log;
        internal PendingRequest(PlayerStore owner, Action<string> log)
        { Owner = owner; Run = owner.runID; Slot = owner.saveSlotId; Scene = SceneManager.GetActiveScene().handle; Log = log; }
    }
    private PendingRequest? queued;
    // Arming has no custody or cash effects and must not block cancellation.
    internal bool Running => running || fixture is { Cleaned: false };
    internal string[] RequiredCases => new[]
    {
        "native_factory_store", "native_take_restore", "duplicate_take", "store_and_room",
        "mat_route_and_split", "missing_and_wrong_slot", "autofill_and_assemble",
        "repeat_split_same_parts", "rotor_material_repair_once", "material_missing_refused",
        "material_repair", "mixed_recycling", "duplicate_recycling", "catalog_read_only",
        "machine_body_missing_refused", "machine_high_tier_refused", "machine_body_material_repair",
        "layered_board_assembly", "layered_case_assembly", "layered_native_roundtrip",
        "layered_disassembly_same_ids", "fixed_crate_native_roundtrip", "full_room_preparation",
        "full_room_take_refused", "full_room_assembly_refused", "full_room_crate_refused",
        "crate_open_fixed_contents", "empty_crate_native_roundtrip", "case_body_material_repair",
        "room_group_move", "room_group_stale_bounds_refused", "room_rotation_roundtrip", "b_final_store",
        "unrelated_state_unchanged", "final_box_checkpoint"
    };
    private string Build => typeof(WorkroomAcceptance).Module.ModuleVersionId.ToString("D");
    private WorkroomStorageState State => driver.Storage.State;
    private WorkroomStorageState.Record? At(string slot) => State.FindSlot(slot);
    private string InstanceIdentity() => diagnostics.InstanceIdentity();

    internal string Run(PlayerStore owner, bool fresh, string confirmation, Action<string> log)
    {
        Require(owner);
        if (confirmation != "NEW_TEST_SAVE") throw new InvalidOperationException("R03自动验收仅用于明确的新测试档：NEW_TEST_SAVE。");
        if (Running) throw new InvalidOperationException("R03批次仍在执行或夹具清理未决，保留现场。");
        if (queued != null) throw new InvalidOperationException("R03已排程；关闭控制台并正常进入工作间即可，不重复登记。");
        if (owner.modData.ContainsKey(Key)) return Status(owner);
        if (!fresh || owner.modData.ContainsKey("pcexpansion:r02.test.v1") || owner.modData.ContainsKey("pcexpansion:r02.auto.v1"))
            throw new InvalidOperationException("R03只在本次运行实例全新专用档首次运行；既有CPU/GPU档及读档不创建或补发。");
        if (State.Items.Count != 0) throw new InvalidOperationException("新测试档已有保管记录，拒绝添加R03夹具。");
        if (!(driver.CanCollectCurrent(true) == true))
        {
            if (!(driver.ShopEntryVisible == true)) throw new InvalidOperationException("R03排程须处于稳定店铺，或直接在允许群移的工作间执行。");
            queued = new PendingRequest(owner, log);
            return "R03已排程，尚未创建或扣款。请关闭控制台，用钥匙正常进入工作间，到达稳定状态后自动执行一次；切档、切场景或停用会取消未开始排程。";
        }
        var report = new JObject
        {
            ["Schema"] = "pcexpansion.acceptance/v2", ["Stage"] = "R03", ["EvidenceKind"] = "NativeGame",
            ["Version"] = 2, ["Attempt"] = Guid.NewGuid().ToString("D"), ["State"] = "Running",
            ["Run"] = owner.runID, ["Slot"] = owner.saveSlotId, ["Build"] = Build,
            ["NativeTarget"] = NativeItemCodec.NativeTarget, ["StartedInstance"] = InstanceIdentity(),
            ["ReloadEvidence"] = "ModInstanceOnly", ["ColdRestart"] = "UserRequired",
            ["StartedUtc"] = DateTime.UtcNow.ToString("O"), ["Step"] = "initial",
            ["Results"] = new JArray(), ["Fixtures"] = new JArray(), ["TestIdentities"] = new JArray(),
            ["Limits"] = new JArray(
                "运行实例GUID只证明Mod实例变化，不能证明完整退出游戏后的冷重启；该项须用户另验。",
                "执行真实工厂、原生库存交接和工作间业务；不代表UI拖拽、旋转视觉、声音及输入手势验收。",
                "真实填满工作间320格，不等同于玩家原生背包全满；不注入销毁异常。",
                "群移及旋转走真实业务命令；鼠标手势、旋转视觉及场景转场仍需单独体验验收。",
                "只测普通物资箱，不制造R04收藏奖励预约或专用机器/高档机箱维修解锁。",
                "维修现金只比较本次实际扣款凭据，正常跨日允许余额变化；重启不再次扣款。",
                "非测试库存检查身份、数量、位置、价值与形状摘要；不宣称审计原生全部隐藏字段。")
        };
        var identities = new HashSet<int>();
        var baseline = Unrelated(owner, identities);
        running = true;
        try
        {
            Save(owner, report);
            int gpu = 0, rotor = 0, power = 0;
            Step(owner, report, log, "native_factory_store", () =>
            {
                gpu = CreateStored(owner, report, identities, "pcrepair.component_gpu_t1");
                var record = Record(gpu);
                Assert(record.Place == "box" && record.Item.Value == 150 && record.Item.Nodes[0].Composition == null,
                    "新显卡未作为真实单件保管，或原生工厂状态不符合现行T1定义。");
                return "真实工厂→玩家主库存→唯一储物箱；GPU=" + gpu;
            });
            Step(owner, report, log, "native_take_restore", () =>
            {
                var record = Record(gpu); var expected = ItemSnapshotData.Copy(record.Item);
                Before(owner, report, "take_native");
                driver.Placement.Take(record.Id, false, State.Epoch);
                var native = Live(gpu);
                Assert(!State.Items.Any(r => WorkroomItemCodec.Identities(r.Item).Contains(gpu)) &&
                    native.parentInventory != null && WorkroomStorage.Contains(native.parentInventory, native) &&
                    GeneralHelper.IsItemOwned(native) && WorkroomItemCodec.Equivalent(expected, WorkroomItemCodec.Capture(native)),
                    "原物取回的真实归属、完整状态或唯一保管不一致。");
                return "同一原生身份取回玩家库存，完整状态一致。";
            });
            var oldGpuRecord = ((JArray)report["Fixtures"]!)[0]!["Record"]!.Value<string>()!;
            Step(owner, report, log, "duplicate_take", () =>
            {
                RefusedUnchanged(owner, report, () => driver.Placement.Take(oldGpuRecord, false, State.Epoch),
                    () => Live(gpu).unitCount == 1);
                return "已取回的旧保管ID再次取出无变化，原生库存只有同一件。";
            });
            Step(owner, report, log, "store_and_room", () =>
            {
                Before(owner, report, "store_original_again");
                Assert(driver.Placement.StoreNative(Live(gpu)), "取回后的原物未重新存箱。");
                var record = Record(gpu);
                Before(owner, report, "take_into_room");
                driver.Placement.Take(record.Id, true, State.Epoch);
                Assert(Record(gpu).Place == "room" && !NativeIds().Contains(gpu), "箱→工作间保管失败或出现原生重复身份。");
                var room = Record(gpu); var before = Raw(owner);
                Before(owner, report, "refuse_out_of_bounds");
                driver.Placement.MoveRoom(room.Id, -1, room.Y, State.Epoch);
                Assert(Raw(owner) == before, "越界移动拒绝改变了工作间原文。");
                return "同一原物再存箱→工作间；越界移动零变更。";
            });
            int[] leafIds = Array.Empty<int>();
            Step(owner, report, log, "mat_route_and_split", () =>
            {
                var source = Record(gpu);
                Assert(driver.Placement.TryPlan(source.Id, State.Epoch, source.Item.Orientation, PlacementSurface.Components,
                    out var preview, out _) && preview?.Slot == WorkroomComponentAssembly.Disassembly,
                    "场景工作台未规划到真实处理槽。");
                Before(owner, report, "stage_scene_mat");
                Assert(driver.Placement.TryStage(source.Id, State.Epoch, source.Item.Orientation, PlacementSurface.Components,
                    out _, out var failure), "工作台投入失败：" + failure);
                var splitPreview = SplitView();
                Assert(splitPreview.Allowed, "真实拆解预览未允许拆解。");
                Before(owner, report, "split_original_gpu");
                Assert(driver.ComponentAssembly.Confirm(splitPreview.Token) == ComponentAssemblyOutcome.Committed, "首次拆解实际提交失败。");
                var parts = GpuParts();
                Assert(parts.Length == 4 && parts.Sum(r => r.Item.Value) == 150 && parts.All(r => !r.Item.Broken), "首次拆解的四子件或总价不一致。");
                leafIds = parts.Select(r => r.Item.Nodes[0].UniqueId).OrderBy(x => x).ToArray();
                foreach (var part in parts) Remember(report, identities, part.Item);
                report["GpuRoot"] = gpu; report["GpuLeafIdentities"] = new JArray(leafIds);
                Assert(!NativeIds().Overlaps(leafIds), "拆解的受保管子件在原生库存出现重复身份。");
                return "T1显卡拆为机体、核心及两颗4GB显存；四个真实子件身份已记录。";
            });
            Step(owner, report, log, "missing_and_wrong_slot", () =>
            {
                var body = GpuParts().Single(r => r.Item.Identifier == "pcrepair.gpu_body");
                Before(owner, report, "stage_gpu_body");
                Assert(driver.Placement.Stage(body.Id, "gpu.body", State.Epoch, body.Item.Orientation), "机体投入失败。");
                var core = GpuParts().Single(r => r.Item.Identifier == "pcrepair.gpu_core_t1");
                RefusedUnchanged(owner, report, () => Assert(!AssembleComponent("gpu"), "缺件组装未拒绝。"),
                    () => WorkroomComponentAssembly.At("gpu.body") != null);
                RefusedUnchanged(owner, report, () => Assert(!driver.Placement.Stage(core.Id, "gpu.memory.0", State.Epoch, core.Item.Orientation),
                    "核心被放入显存槽。"), () => Record(core.Item.Nodes[0].UniqueId).Place == "room");
                return "缺核心/显存拒绝组装；核心进显存槽拒绝；原文、库存、现金不变。";
            });
            Step(owner, report, log, "autofill_and_assemble", () =>
            {
                var options = new AutoFillSolver.Options { Minimum = 1, Maximum = 1, Quantity = 2,
                    Counts = new Dictionary<string, int>(StringComparer.Ordinal) { ["core"] = 1, ["memory"] = 2 } };
                var placement = driver.Placement;
                var plan = placement.PreviewAutoFill("gpu", false, State.Epoch, options);
                Before(owner, report, "apply_real_autofill");
                Assert(plan.Complete && plan.CanFill && plan.AddedCount == 3 && placement.ConfirmAutoFill(plan.Token, false), "真实自动填槽未完整提交三件。");
                RefusedUnchanged(owner, report, () => Assert(!placement.ConfirmAutoFill(plan.Token, false), "同一填槽计划重复提交。"),
                    () => WorkroomComponentAssembly.CanAssemble(WorkroomComponentTemplates.All.Single(t => t.Key == "gpu")));
                Before(owner, report, "assemble_gpu");
                Assert(AssembleComponent("gpu"), "实际GPU组装失败。");
                VerifyGpu(gpu, leafIds);
                return "固定机体＋自动填三件；重复填槽拒绝；成品保原根身份及四个子件身份/150价值。";
            });
            Step(owner, report, log, "repeat_split_same_parts", () =>
            {
                var source = Record(gpu);
                Before(owner, report, "stage_gpu_again");
                Assert(driver.Placement.Stage(source.Id, WorkroomComponentAssembly.Disassembly, State.Epoch, source.Item.Orientation), "第二次拆解投入失败。");
                var splitPreview = SplitView();
                Before(owner, report, "split_same_gpu_again");
                Assert(driver.ComponentAssembly.Confirm(splitPreview.Token) == ComponentAssemblyOutcome.Committed, "再次拆解实际提交失败。");
                Assert(GpuParts().Select(r => r.Item.Nodes[0].UniqueId).OrderBy(x => x).SequenceEqual(leafIds), "再次拆解重抽或替换了内部身份。");
                var family = WorkroomComponentTemplates.All.Single(t => t.Key == "gpu");
                foreach (var kind in family.Kinds)
                {
                    var matching = GpuParts().Where(r => WorkroomComponentTemplates.Definition(r.Item.Identifier).Kind == kind)
                        .OrderBy(r => r.Item.Nodes[0].UniqueId).ToArray();
                    for (var i = 0; i < matching.Length; i++)
                    {
                        Before(owner, report, "restage_" + WorkroomComponentAssembly.Slot(family, kind, i));
                        Assert(driver.Placement.Stage(matching[i].Id, WorkroomComponentAssembly.Slot(family, kind, i),
                            State.Epoch, matching[i].Item.Orientation), "同一子件再次装槽失败。");
                    }
                }
                Before(owner, report, "assemble_same_gpu_again");
                Assert(AssembleComponent("gpu"), "第二次实际组装失败。");
                VerifyGpu(gpu, leafIds);
                var product = Record(gpu); Before(owner, report, "store_gpu_product");
                driver.Placement.StoreRoom(product.Id, State.Epoch);
                Assert(Record(gpu).Place == "box", "组装成品未实际存箱。");
                return "第二次拆装仍是原根和同四子件；成品已留箱。";
            });
            Step(owner, report, log, "rotor_material_repair_once", () =>
            {
                rotor = CreateStored(owner, report, identities, "pcrepair.fan_rotor_t1_broken");
                var wire = CreateStored(owner, report, identities, "wire");
                StageProcessing(owner, report, rotor);
                var source = Record(rotor); var expectedIds = WorkroomItemCodec.Identities(source.Item).ToArray();
                var intact = WorkroomComponentParts.IntactValue(source.Item);
                var quote = ProcessingView(PartProcessingMode.Repair);
                var before = owner.GetCash();
                Assert(quote.Allowed && quote.CashFee == null && quote.Cash == before && source.Item.Broken &&
                    quote.Token!.Plan.Materials.Count == 1 && quote.Token.Plan.Materials[0].Id == "wire" &&
                    quote.Token.Plan.Materials[0].Required == 1 && quote.Token.Plan.Materials[0].Owned == 1,
                    "T1坏转子未按实际电线一单位报价。");
                report["RepairReceipt"] = new JObject { ["NativeId"] = rotor, ["MaterialNativeId"] = wire,
                    ["Before"] = before, ["Fee"] = 0, ["State"] = "Consuming" };
                Before(owner, report, "commit_rotor_material_repair");
                ConfirmProcessing(PartProcessingMode.Repair);
                var repaired = Record(rotor);
                Assert(!repaired.Item.Broken && repaired.Item.Identifier == "pcrepair.fan_rotor_t1" && repaired.Item.Value == intact &&
                    WorkroomItemCodec.Identities(repaired.Item).SequenceEqual(expectedIds) && owner.GetCash() == before &&
                    !State.Items.Any(record => WorkroomItemCodec.Identities(record.Item).Contains(wire)) &&
                    State.Collection.Progress.Repaired.Contains(rotor),
                    "材料维修未确认同一原件、电线单次消耗、维修进度及现金不变。");
                var receipt = (JObject)report["RepairReceipt"]!;
                receipt["After"] = owner.GetCash(); receipt["State"] = "Committed";
                StageProcessing(owner, report, rotor); // Restage through the real command after optional automatic return.
                RefusedUnchanged(owner, report, () => ConfirmProcessing(PartProcessingMode.Repair),
                    () => !Record(rotor).Item.Broken && !ProcessingView(PartProcessingMode.Repair).Allowed);
                Before(owner, report, "return_repaired_rotor");
                Assert(driver.Placement.ReturnSlots(new[] { WorkroomComponentAssembly.Disassembly }, State.Epoch), "已修转子归还失败。");
                return "同一坏转子修复只耗一单位电线且现金不变；完好件重复维修拒绝。";
            });
            Step(owner, report, log, "material_missing_refused", () =>
            {
                power = CreateStored(owner, report, identities, "pcrepair.psu_power_t1_broken");
                StageProcessing(owner, report, power);
                Assert(!ProcessingView(PartProcessingMode.Repair).Allowed, "无箱内电子/线缆却允许材料维修。");
                RefusedUnchanged(owner, report, () => ConfirmProcessing(PartProcessingMode.Repair),
                    () => Record(power).Item.Broken);
                return "坏100W电容缺电子及线缆各1，拒绝后完整原文/原物/余额不变。";
            });
            Step(owner, report, log, "material_repair", () =>
            {
                var electronic = CreateStored(owner, report, identities, "common_electronic");
                var wire = CreateStored(owner, report, identities, "wire");
                var before = owner.GetCash();
                var intact = WorkroomComponentParts.IntactValue(Record(power).Item);
                var quote = ProcessingView(PartProcessingMode.Repair);
                Assert(quote.Allowed && quote.CashFee == null && quote.Token!.Plan.Materials.Count == 2 && quote.Token!.Plan.Materials.All(m => m.Required == 1 && m.Owned == 1),
                    "实际材料维修未识别独立单件电子/线缆各1。");
                Before(owner, report, "commit_material_repair");
                ConfirmProcessing(PartProcessingMode.Repair);
                var repaired = Record(power);
                Assert(repaired.Item.Identifier == "pcrepair.psu_power_t1" && !repaired.Item.Broken && repaired.Item.Value == intact &&
                    repaired.Item.Nodes[0].UniqueId == power && !State.Items.Any(r => WorkroomItemCodec.Identities(r.Item).Contains(electronic) ||
                        WorkroomItemCodec.Identities(r.Item).Contains(wire)) && owner.GetCash() == before,
                    "材料维修未精确消耗两原料、保留原电容身份或误扣现金。");
                return "真实材料各1被消耗，同一电容15→75，现金保持。";
            });
            BatchRecyclingRuntime.View? recycling = null;
            var recyclingRuntime = driver.Recycling;
            Step(owner, report, log, "mixed_recycling", () =>
            {
                var sourceIds = new[] { Record(rotor).Id, Record(power).Id };
                var beforeCash = owner.GetCash(); var beforeIds = State.Items.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
                RefusedUnchanged(owner, report, () => Assert(recyclingRuntime.Confirm(recyclingRuntime.Preview(
                    new[] { sourceIds[0], sourceIds[0] }, "wire", State.Epoch).Token) != BatchRecyclingOutcome.Committed, "重复来源回收未拒绝。"), () => Record(rotor) != null);
                recyclingRuntime.OpenPreview();
                recycling = Recycling.MaterialIds.Select(id => recyclingRuntime.Preview(sourceIds, id, State.Epoch))
                    .Where(p => p.Allowed && p.OutputCount > 0).OrderBy(p => p.OutputCount).FirstOrDefault();
                Assert(recycling != null && recycling.TotalValue == 100 && recycling.Budget ==
                    Recycling.Budget(100, BatchRecyclingAdapter.RecoveryPercent), "真实混合回收无可执行的100元选单。");
                var plan = recycling = recyclingRuntime.Preview(sourceIds, recycling!.MaterialId, State.Epoch);
                Before(owner, report, "apply_mixed_recycling");
                Assert(plan.OutputCount == plan.Budget / plan.MaterialValue && recyclingRuntime.Confirm(plan.Token) == BatchRecyclingOutcome.Committed, "混合回收实际提交失败。");
                var outputs = State.Items.Where(r => !beforeIds.Contains(r.Id)).ToArray();
                Assert(!State.Items.Any(r => sourceIds.Contains(r.Id)) && outputs.LongLength == plan.OutputCount &&
                    outputs.All(r => r.Place == "room" && r.Item.Identifier == plan.MaterialId && r.Item.Count == 1 &&
                        r.Item.Value == plan.MaterialValue && !r.Item.Broken) && owner.GetCash() == beforeCash,
                    "混回收来源、真实工厂产物数量/价格/位置或现金不一致。");
                foreach (var output in outputs) Remember(report, identities, output.Item);
                report["RecyclingReceipt"] = new JObject { ["Sources"] = new JArray(rotor, power), ["Material"] = plan.MaterialId,
                    ["TotalValue"] = plan.TotalValue, ["Percent"] = plan.RecoveryPercent, ["Budget"] = plan.Budget,
                    ["UnitValue"] = plan.MaterialValue, ["Count"] = plan.OutputCount, ["Remainder"] = plan.Remainder };
                return "两类完好叶子总价100，按实际预算/材料单价一次回收，产物=" + plan.OutputCount;
            });
            Step(owner, report, log, "duplicate_recycling", () =>
            {
                RefusedUnchanged(owner, report, () => Assert(recyclingRuntime.Confirm(recycling!.Token) != BatchRecyclingOutcome.Committed, "同一回收计划重复执行。"), () => recycling!.Token!.Used);
                return "同一已消费的回收计划拒绝重放；原文、身份与现金不变。";
            });
            Step(owner, report, log, "catalog_read_only", () =>
            {
                foreach (var record in State.RoomItems.ToArray())
                { Before(owner, report, "store_recycled_material_" + record.Id); driver.Placement.StoreRoom(record.Id, State.Epoch); }
                var raw = Raw(owner); var native = NativeSummary(); var cash = owner.GetCash();
                var catalog = new WorkroomStorageCatalog.Index().Update(State.Items); var found = new List<WorkroomStorageCatalog.Group>();
                var assembled = Record(gpu).Item;
                Assert(WorkroomStorageCatalog.TypeFor(assembled) == "other" && !WorkroomItemCodec.CanDisplayGroup(assembled),
                    "已组装GPU应沿现有规则归other且不能分组合并。");
                Assert(WorkroomStorageCatalog.Query(catalog, found, "COMPONENT_GPU", "gpu", "intact", "all", "assembled") == 1 &&
                    found.Single().Representative.Item.Nodes[0].UniqueId == gpu, "真实目录交集未找到同一已组装GPU。");
                Assert(WorkroomStorageCatalog.Query(catalog, found, "COMPONENT_GPU", "gpu", "broken", "all", "assembled") == 0 &&
                    WorkroomStorageCatalog.Query(catalog, found, "COMPONENT_GPU", "gpu", "intact", "all", "unassembled") == 0 &&
                    WorkroomStorageCatalog.Query(catalog, found, "COMPONENT_GPU", "ram", "intact", "all", "assembled") == 0,
                    "真实目录的状态/组装/类别交集错误。");
                Assert(Raw(owner) == raw && owner.GetCash() == cash && JToken.DeepEquals(native, NativeSummary()), "只读筛选改变了库存、原文或现金。");
                ((JArray)report["Limits"]!).Add("现行已组装GPU的类型为other且不能分组合并；本批次以全部类型验证类别/状态/组装交集，不改变玩家分类规则。");
                return "标识忽略大小写＋GPU＋完好＋全部类型＋已组装命中1；互斥条件各0；现行other/不可分组断言通过，查询零变更。";
            });
            RunB(owner, report, log, identities);
            Step(owner, report, log, "unrelated_state_unchanged", () =>
            {
                Assert(JToken.DeepEquals(baseline, Unrelated(owner, identities)), "非测试库存或其他Mod数据摘要变化，保留现场。");
                return "非测试原生库存和非测试保管记录、其他Mod数据摘要保持。";
            });
            Step(owner, report, log, "final_box_checkpoint", () =>
            {
                VerifyGpu(gpu, leafIds);
                Assert(State.Items.All(r => r.Place == "box") && !driver.Storage.Pending && fixture == null,
                    "结束检查点存在槽/地面件或真实未决事务。");
                State.ValidatePersisted();
                Assert(!NativeIds().Overlaps(State.Items.SelectMany(r => WorkroomItemCodec.Identities(r.Item))), "箱内身份与真实库存重复。");
                report["ExpectedStorage"] = Raw(owner);
                var records = (JArray)driver.Storage.Writer.ManagedSnapshot()["Items"]!;
                report["ExpectedRecords"] = records.DeepClone();
                report["BoxRecords"] = new JArray(State.Items.Select(r => r.Id).OrderBy(x => x, StringComparer.Ordinal));
                report["NativeIds"] = new JArray(State.Items.Select(r => r.Item.Nodes[0].UniqueId).OrderBy(x => x));
                report["Identities"] = new JArray(State.Items.SelectMany(r => WorkroomItemCodec.Identities(r.Item)).OrderBy(x => x));
                return "完整箱原文、所有根/内部身份已建立检查点；无原生重复或未决事务。";
            });
            report["State"] = "AwaitingReload"; report["Step"] = "save_and_reload_instance";
            Save(owner, report); Log(report, log);
            return "R03真实业务批次通过；样本留箱。请正常跨日保存，完全退出并重启同档，届时只读核对，不重跑或扣款。";
        }
        catch (Exception ex)
        {
            report["State"] = "Failed"; report["Error"] = ex.GetType().Name + ": " + ex.Message;
            Save(owner, report); Log(report, log);
            throw;
        }
        finally { running = false; }
    }

    private void RunB(PlayerStore owner, JObject report, Action<string> log, HashSet<int> identities)
    {
        var cash = owner.GetCash();
        var survivingBeforeB = State.Items.SelectMany(r => WorkroomItemCodec.Identities(r.Item)).ToArray();
        Assert(survivingBeforeB.All(id => id > 0) && survivingBeforeB.Distinct().Count() == survivingBeforeB.Length,
            "B开始前A存续身份已经重复或无效，保留现场。");
#if FORMAL_R04
        Assert(driver.CollectionEffects.Current.Benefits.MaterialReturnChancePercent == 0, "新专用档出现返料效果，不能按零返料夹具验收。");
#else
        Assert(CollectionRuntime.Benefits.MaterialReturnChancePercent == 0, "新专用档出现返料效果，不能按零返料夹具验收。");
#endif
        int board = 0, highBoard = 0, crate = 0, capacityBoard = 0, probe = 0, ssdA = 0, ssdB = 0;
        var core = new Dictionary<string, int>(StringComparer.Ordinal);
        var originals = new Dictionary<int, WorkroomItemCodec.Snapshot>();
        var unchanged = new Dictionary<int, WorkroomItemCodec.Snapshot>();
        var nine = Array.Empty<int>();
        var heldElectronic = new List<int>();
        var fillers = new List<int>();
        var contents = Array.Empty<WorkroomItemCodec.Snapshot>();
        WorkroomStorage.RoomDrop[] previousSelection = Array.Empty<WorkroomStorage.RoomDrop>();
        Step(owner, report, log, "machine_body_missing_refused", () =>
        {
            heldElectronic = HoldMaterials(owner, report, identities, "common_electronic");
            board = CreateStored(owner, report, identities, "pcrepair.component_motherboard_t1_broken");
            StageMachine(owner, report, board, "motherboard", "body");
            Assert(Record(board).Item.Value == 20 && !MachineView("motherboard").Allowed, "坏T1板价格或真实缺料计划不符。");
            RefusedUnchanged(owner, report, () => ConfirmMachine("motherboard"),
                () => Record(board).Item.Broken && Record(board).Item.Value == 20);
            ReturnMachine(owner, report, "motherboard");
            return "坏主板20，箱内无电子；真实本体维修拒绝且原文/库存/现金不变。";
        });
        Step(owner, report, log, "machine_high_tier_refused", () =>
        {
            highBoard = CreateStored(owner, report, identities, "pcrepair.component_motherboard_t4_broken");
            unchanged.Add(highBoard, ItemSnapshotData.Copy(Record(highBoard).Item));
            StageMachine(owner, report, highBoard, "motherboard", "body");
            Assert(Record(highBoard).Item.Value == 100 && !MachineView("motherboard").Allowed, "T4坏主板未按现行高档拒修。");
            RefusedUnchanged(owner, report, () => ConfirmMachine("motherboard"),
                () => Record(highBoard).Item.Broken && Record(highBoard).Item.Value == 100);
            ReturnMachine(owner, report, "motherboard");
            return "T4坏主板真实高档拒修，原身份/价格/库存及现金保留。";
        });
        Step(owner, report, log, "machine_body_material_repair", () =>
        {
            StageMachine(owner, report, board, "motherboard", "body");
            var before = ItemSnapshotData.Copy(Record(board).Item);
            var electronic = CreateStored(owner, report, identities, "common_electronic");
            var quote = MachineView("motherboard");
            Assert(quote.Allowed && quote.Token!.Plan.Materials.Count == 1 &&
                quote.Token!.Plan.Materials[0].Required == 1 && quote.Token!.Plan.Materials[0].Owned == 1, "T1板真实维修未精确识别电子1。");
            Before(owner, report, "repair_t1_motherboard");
            ConfirmMachine("motherboard");
            var repaired = Record(board).Item;
            Assert(repaired.Identifier == "pcrepair.component_motherboard_t1" && !repaired.Broken && repaired.Value == 100 &&
                WorkroomItemCodec.Identities(repaired).SequenceEqual(WorkroomItemCodec.Identities(before)) &&
                WorkroomItemCodec.SameShape(repaired.Footprint, before.Footprint) && repaired.Orientation == before.Orientation &&
                repaired.Flipped == before.Flipped && !State.Items.Any(r => WorkroomItemCodec.Identities(r.Item).Contains(electronic)) && owner.GetCash() == cash,
                "真实本体维修未保同主板身份/形状、20→100、精确耗料或误扣现金。");
            ReturnMachine(owner, report, "motherboard");
            RestoreMaterials(owner, report, heldElectronic);
            report["RepairedBoardRoot"] = board;
            return "同一T1板20→100，真实消耗新电子1，未扣现金；临时移走的A电子原物已归箱。";
        });
        Step(owner, report, log, "layered_board_assembly", () =>
        {
            core.Add("motherboard", board);
            foreach (var model in new[] { ("cpu", "component_cpu"), ("cooler", "component_cooler"), ("gpu", "component_gpu"),
                ("ram", "component_ram"), ("ssd", "component_hdd"), ("case", "computer_case"), ("psu", "component_psu"), ("fan", "component_fan") })
                core.Add(model.Item1, CreateStored(owner, report, identities, "pcrepair." + model.Item2 + "_t1"));
            nine = core.Values.OrderBy(id => id).ToArray();
            Assert(nine.Length == 9 && nine.Distinct().Count() == 9, "分层夹具不是九个独立原件。");
            foreach (var id in nine) originals.Add(id, ItemSnapshotData.Copy(Record(id).Item));
            report["LayeredCaseRoot"] = core["case"]; report["LayeredIdentities"] = new JArray(nine);
            StageMachine(owner, report, board, "motherboard", "body");
            Assert(!AssemblyView("motherboard").CanAssemble, "空裸板不应允许零内部件组装。");
            RefusedUnchanged(owner, report, () => ConfirmAssembly("motherboard", false),
                () => Record(board).Place == "slot" && Record(board).Item.Nodes[0].Machine == null);
            foreach (var kind in new[] { "cpu", "cooler", "gpu", "ram", "ssd" }) StageMachine(owner, report, core[kind], "motherboard", kind);
            Before(owner, report, "assemble_complete_motherboard");
            ConfirmAssembly("motherboard", false);
            VerifyMachine(board, "motherboard", nine.Where(id => id != core["case"] && id != core["psu"] && id != core["fan"]).ToArray(), 590);
            Assert(Record(board).Place == "room" && Record(board).Item.Nodes[0].Machine!.Parts.Count == 5, "主板成品未真实落地或内部件不为五件。");
            return "真实九原件中六件组为完整主板590；空板拒绝、板根与五内部身份保持。";
        });
        Step(owner, report, log, "layered_case_assembly", () =>
        {
            StageMachine(owner, report, core["case"], "case", "body");
            foreach (var kind in new[] { "motherboard", "psu", "fan" }) StageMachine(owner, report, core[kind], "case", kind);
            Before(owner, report, "assemble_complete_case");
            ConfirmAssembly("case", false);
            VerifyMachine(core["case"], "case", nine, 880);
            Assert(Record(core["case"]).Place == "room" && Record(core["case"]).Item.Nodes[0].Machine!.Parts.Count == 3,
                "整机成品未真实落地或顶层三件不符。");
            return "590主板＋180机箱＋80电源＋30风扇=880；完整嵌套整机仍为原九身份。";
        });
        Step(owner, report, log, "layered_native_roundtrip", () =>
        {
            NativeRoundTrip(owner, report, core["case"]);
            VerifyMachine(core["case"], "case", nine, 880);
            return "同一整机真实存箱→原生玩家库存→再存箱，原九身份、完整嵌套及880基础价保持。";
        });
        Step(owner, report, log, "layered_disassembly_same_ids", () =>
        {
            StageMachine(owner, report, core["case"], "case", "body");
            Before(owner, report, "disassemble_case_layer");
            ConfirmAssembly("case", true);
            Assert(At("machine.case.body")?.Item.Nodes[0].UniqueId == core["case"] &&
                At("machine.case.motherboard.0")?.Item.Nodes[0].UniqueId == board &&
                At("machine.case.motherboard.0")?.Item.Nodes[0].Machine?.Parts.Count == 5 &&
                At("machine.case.psu.0")?.Item.Nodes[0].UniqueId == core["psu"] &&
                At("machine.case.fan.0")?.Item.Nodes[0].UniqueId == core["fan"], "拆机箱没有保原板层与顶层原件。");
            ReturnMachine(owner, report, "case");
            StageMachine(owner, report, board, "motherboard", "body");
            Before(owner, report, "disassemble_motherboard_layer");
            ConfirmAssembly("motherboard", true);
            foreach (var pair in core)
                Assert(WorkroomItemCodec.Equivalent(originals[pair.Value], Record(pair.Value).Item), "分层拆回改变了原件完整状态：" + pair.Key);
            Assert(State.Items.SelectMany(r => WorkroomItemCodec.Identities(r.Item)).Where(nine.Contains).OrderBy(id => id).SequenceEqual(nine) &&
                !NativeIds().Overlaps(nine) && owner.GetCash() == cash, "逐层拆回的九身份重复/丢失或误动现金。");
            Before(owner, report, "reassemble_same_motherboard");
            ConfirmAssembly("motherboard", false);
            StageMachine(owner, report, core["case"], "case", "body");
            foreach (var kind in new[] { "motherboard", "psu", "fan" }) StageMachine(owner, report, core[kind], "case", kind);
            Before(owner, report, "reassemble_same_case");
            ConfirmAssembly("case", false);
            VerifyMachine(core["case"], "case", nine, 880);
            StoreAllRoom(owner, report);
            return "先拆机箱、再拆板，九原件完整Equivalent；用原件再装880整机并留箱，没有新抽身份。";
        });
        Step(owner, report, log, "fixed_crate_native_roundtrip", () =>
        {
            crate = CreateStored(owner, report, identities, "pcrepair.computer_case_t1_broken");
            var source = ItemSnapshotData.Copy(Record(crate).Item);
            contents = source.Nodes[0].SlotItems.Select(ItemSnapshotData.Copy).ToArray();
            Assert(source.Value == 550 && source.Broken && contents.Length is >= 1 and <= 12 &&
                WorkroomMachineAssembly.ActiveTag(source.Nodes[0], CaseUnboxing.LockedTagName) &&
                WorkroomMachineAssembly.ActiveTag(source.Nodes[0], CaseUnboxing.SpawnedTagName), "工厂未生成真实550元固定封箱。");
            var ledger = State.Collection;
            Assert(!ledger.Progress.Boxes.TryGetValue(crate, out var reward) || reward.Reward.Length == 0 || reward.Opened,
                "原箱含R04未接入的收藏奖励预约，保留原箱，不伪造解锁/奖励状态。");
            report["CrateRoot"] = crate; report["CrateSource"] = ItemSnapshotCodec.WriteSnapshot(source);
            report["CrateContentIdentities"] = new JArray(contents.SelectMany(WorkroomItemCodec.Identities).OrderBy(id => id));
            NativeRoundTrip(owner, report, crate);
            Assert(WorkroomItemCodec.Equivalent(source, Record(crate).Item), "封箱原生往返发生重抽或改变固定内容。");
            StageMachine(owner, report, crate, "case", "body");
            Assert(AssemblyView("case").CanDisassemble && !MachineView("case").Allowed, "封箱的真实开封/维修资格不符。");
            RefusedUnchanged(owner, report, () => ConfirmMachine("case"),
                () => WorkroomMachineAssembly.ActiveTag(Record(crate).Item.Nodes[0], CaseUnboxing.LockedTagName));
            return "真实T1锁箱550，固定内容经原生往返不重抽；未开封维修拒绝，原箱留处理槽。";
        });
        Step(owner, report, log, "full_room_preparation", () =>
        {
            StoreAllRoom(owner, report);
            Assert(State.RoomItems.Count == 0, "容量夹具前工作间未清空。");
            for (var row = 0; row < 2; row++) for (var column = 0; column < 8; column++)
            {
                var id = CreateStored(owner, report, identities, "pcrepair.component_motherboard_t1"); fillers.Add(id);
                unchanged.Add(id, ItemSnapshotData.Copy(Record(id).Item));
                PutInRoom(owner, report, id, column * 4, row * 4);
            }
            for (var column = 0; column < 16; column++)
            {
                var id = CreateStored(owner, report, identities, "pcrepair.component_fan_t1"); fillers.Add(id);
                unchanged.Add(id, ItemSnapshotData.Copy(Record(id).Item));
                PutInRoom(owner, report, id, column * 2, 8);
            }
            VerifyFullRoom(fillers);
            report["RoomCapacityReceipt"] = new JObject { ["Columns"] = 32, ["Rows"] = 10, ["OccupiedCells"] = 320,
                ["FillerRoots"] = new JArray(fillers), ["Kind"] = "ActualWorkroomCapacity" };
            return "16块4×4板＋16个2×2风扇经真实库存/储物操作填满320格，逐cell核无重叠/空洞。";
        });
        Step(owner, report, log, "full_room_take_refused", () =>
        {
            probe = CreateStored(owner, report, identities, "pcrepair.component_cpu_t1");
            unchanged.Add(probe, ItemSnapshotData.Copy(Record(probe).Item));
            var id = Record(probe).Id;
            VerifyFullRoom(fillers);
            RefusedUnchanged(owner, report, () => driver.Placement.Take(id, true, State.Epoch),
                () => Record(probe).Id == id && Record(probe).Place == "box");
            return "真实320满格时额外CPU取到工作间被拒绝；原GUID/完整状态仍箱内，无原文/现金/原生库存变化。";
        });
        Step(owner, report, log, "full_room_assembly_refused", () =>
        {
            capacityBoard = CreateStored(owner, report, identities, "pcrepair.component_motherboard_t1");
            unchanged.Add(capacityBoard, ItemSnapshotData.Copy(Record(capacityBoard).Item));
            StageMachine(owner, report, capacityBoard, "motherboard", "body");
            StageMachine(owner, report, probe, "motherboard", "cpu");
            Assert(AssemblyView("motherboard").AssembleToken?.Plan.Refusal == "full", "容量拒绝夹具未先达到真实可组装条件。");
            VerifyFullRoom(fillers);
            RefusedUnchanged(owner, report, () => ConfirmAssembly("motherboard", false),
                () => Record(capacityBoard).Place == "slot" && Record(capacityBoard).Item.Nodes[0].Machine == null && Record(probe).Place == "slot");
            ReturnMachine(owner, report, "motherboard");
            return "可组装板与CPU从box进槽，地面仍满320格；真实组装拒绝，源件原样保槽后归箱。";
        });
        Step(owner, report, log, "full_room_crate_refused", () =>
        {
            VerifyFullRoom(fillers);
            Assert(AssemblyView("case").DisassembleToken?.Plan.Refusal == "full", "满格拒开夹具不是仍可开封的原箱。");
            RefusedUnchanged(owner, report, () => ConfirmAssembly("case", true),
                () => Record(crate).Place == "slot" && Record(crate).Item.Value == 550 &&
                    Record(crate).Item.Nodes[0].SlotItems.Count == contents.Length && WorkroomMachineAssembly.ActiveTag(Record(crate).Item.Nodes[0], CaseUnboxing.LockedTagName));
            return "真实320满格拒开原550封箱，固定全部内容/身份及锁保持，容量预检零提交。";
        });
        Step(owner, report, log, "crate_open_fixed_contents", () =>
        {
            StoreAllRoom(owner, report);
            Assert(State.RoomItems.Count == 0, "开箱前真实容量未释放。");
            Before(owner, report, "open_original_fixed_crate");
            ConfirmAssembly("case", true);
            var empty = Record(crate).Item;
            Assert(Record(crate).Place == "slot" && empty.Broken && empty.Value == 0 && empty.Nodes[0].SlotItems.Count == 0 &&
                empty.Nodes[0].Machine == null && !WorkroomMachineAssembly.ActiveTag(empty.Nodes[0], CaseUnboxing.LockedTagName),
                "真实开封未留下同根0元空坏壳。");
            foreach (var expected in contents)
            {
                var actual = Record(expected.Nodes[0].UniqueId);
                Assert(actual.Place == "room" && WorkroomItemCodec.Equivalent(expected, actual.Item), "原固定出货件未完整落到工作间。");
            }
            Assert(State.RoomItems.Count == contents.Length && !NativeIds().Overlaps(contents.SelectMany(WorkroomItemCodec.Identities)) && owner.GetCash() == cash,
                "原箱开封出现额外/缺失出货、原生重复或现金变化。");
            return "清场后同箱真实开封550→0，固定原件逐项Equivalent并完整落地，没有重抽。";
        });
        Step(owner, report, log, "empty_crate_native_roundtrip", () =>
        {
            Assert(!AssemblyView("case").CanDisassemble, "已开空箱仍被视为可再次开封。");
            RefusedUnchanged(owner, report, () => ConfirmAssembly("case", true),
                () => Record(crate).Item.Value == 0 && Record(crate).Item.Nodes[0].SlotItems.Count == 0);
            ReturnMachine(owner, report, "case");
            NativeRoundTrip(owner, report, crate);
            Assert(Record(crate).Item.Value == 0 && Record(crate).Item.Nodes[0].SlotItems.Count == 0, "空壳原生恢复重生内容或错误抬价。");
            StageMachine(owner, report, crate, "case", "body");
            return "空箱重复开封拒绝，空壳经实际原生库存恢复仍同根0元、无内容不重抽。";
        });
        Step(owner, report, log, "case_body_material_repair", () =>
        {
            var held = HoldMaterials(owner, report, identities, "scrap_metal");
            Assert(!MachineView("case").Allowed, "无箱内废金属却允许空坏壳维修。");
            RefusedUnchanged(owner, report, () => ConfirmMachine("case"),
                () => Record(crate).Item.Broken && Record(crate).Item.Value == 0);
            var scrap = CreateStored(owner, report, identities, "scrap_metal");
            var quote = MachineView("case");
            Assert(quote.Allowed && quote.Token!.Plan.Materials.Count == 1 && quote.Token!.Plan.Materials[0].Required == 1 && quote.Token!.Plan.Materials[0].Owned == 1,
                "T1空壳维修未精确识别废金属1。");
            Before(owner, report, "repair_original_empty_case");
            ConfirmMachine("case");
            var repaired = Record(crate).Item;
            Assert(repaired.Identifier == "pcrepair.computer_case_t1" && repaired.Value == 180 && !repaired.Broken &&
                repaired.Nodes[0].SlotItems.Count == 0 && repaired.Nodes[0].Machine == null &&
                !State.Items.Any(r => WorkroomItemCodec.Identities(r.Item).Contains(scrap)) && owner.GetCash() == cash,
                "原空坏壳没有精确耗废金属1成为同根180元完好空壳。");
            ReturnMachine(owner, report, "case"); RestoreMaterials(owner, report, held);
            return "原空壳缺料拒绝后，用真实废金属1修成同身份180元完好壳，现金不动，A材料原物归箱。";
        });
        Step(owner, report, log, "room_group_move", () =>
        {
            StoreAllRoom(owner, report);
            ssdA = CreateStored(owner, report, identities, "pcrepair.component_hdd_t1");
            ssdB = CreateStored(owner, report, identities, "pcrepair.component_hdd_t1");
            unchanged.Add(ssdB, ItemSnapshotData.Copy(Record(ssdB).Item));
            PutInRoom(owner, report, ssdA, 0, 0); PutInRoom(owner, report, ssdB, 4, 0);
            var first = ItemSnapshotCodec.WriteSnapshot(Record(ssdA).Item); var second = ItemSnapshotCodec.WriteSnapshot(Record(ssdB).Item);
            var firstRecord = Record(ssdA).Id; var secondRecord = Record(ssdB).Id;
            previousSelection = new[] { new WorkroomStorage.RoomDrop(Record(ssdA)), new WorkroomStorage.RoomDrop(Record(ssdB)) };
            Assert((driver.CanCollectCurrent(true) == true) && driver.Placement.CanMoveGroup(previousSelection, 1, 1, State.Epoch),
                "真实工作间群移门禁或可放位置未满足，不能以伪Ready继续。");
            Before(owner, report, "move_actual_room_group");
            Assert(driver.Placement.MoveGroup(previousSelection, 1, 1, State.Epoch), "真实群移没有提交。");
            Assert(Record(ssdA).Id == firstRecord && Record(ssdB).Id == secondRecord && Record(ssdA).X == 1 && Record(ssdA).Y == 1 &&
                Record(ssdB).X == 5 && Record(ssdB).Y == 1 && JToken.DeepEquals(first, ItemSnapshotCodec.WriteSnapshot(Record(ssdA).Item)) &&
                JToken.DeepEquals(second, ItemSnapshotCodec.WriteSnapshot(Record(ssdB).Item)) && owner.GetCash() == cash,
                "群移改变了原件完整内容、身份、姿态或未得到实际偏移。");
            return "两SSD实际群移(+1,+1)，原保管GUID/身份/完整Item快照/姿态及现金保持。";
        });
        Step(owner, report, log, "room_group_stale_bounds_refused", () =>
        {
            Assert((driver.CanCollectCurrent(true) == true) && previousSelection.All(drop => !drop.Unchanged) &&
                !driver.Placement.CanMoveGroup(previousSelection, 1, 0, State.Epoch), "旧选单未因真实来源变化失效。");
            RefusedUnchanged(owner, report, () => Assert(!driver.Placement.MoveGroup(previousSelection, 1, 0, State.Epoch), "旧选单群移未拒绝。"),
                () => Record(ssdA).X == 1 && Record(ssdB).X == 5);
            var current = new[] { new WorkroomStorage.RoomDrop(Record(ssdA)), new WorkroomStorage.RoomDrop(Record(ssdB)) };
            Assert((driver.CanCollectCurrent(true) == true) && !driver.Placement.CanMoveGroup(current, -100, 0, State.Epoch), "越界选单未被真实几何规划拒绝。");
            RefusedUnchanged(owner, report, () => Assert(!driver.Placement.MoveGroup(current, -100, 0, State.Epoch), "越界群移未拒绝。"),
                () => Record(ssdA).X == 1 && Record(ssdB).X == 5);
            return "真实工作间门禁满足时，旧选单与越界群移均拒绝，完整原文/库存/现金零变化。";
        });
        Step(owner, report, log, "room_rotation_roundtrip", () =>
        {
            var source = ItemSnapshotData.Copy(Record(ssdA).Item); var id = Record(ssdA).Id;
            Assert(source.Orientation == 0 && source.Footprint.Width == 3 && source.Footprint.Height == 1, "旋转夹具并非初始3×1 SSD。");
            Before(owner, report, "rotate_ssd_to_one"); driver.Placement.MoveRoom(id, 1, 1, State.Epoch, 1);
            var turned = Record(ssdA).Item;
            Assert(turned.Orientation == 1 && turned.Footprint.Width == 1 && turned.Footprint.Height == 3 && turned.Value == 70 &&
                turned.Flipped == source.Flipped && WorkroomItemCodec.Identities(turned).SequenceEqual(WorkroomItemCodec.Identities(source)),
                "真实旋转未保身份/价值/翻转或1×3占格不符。");
            Before(owner, report, "rotate_ssd_back_to_zero"); driver.Placement.MoveRoom(id, 1, 1, State.Epoch, 0);
            Assert(JToken.DeepEquals(ItemSnapshotCodec.WriteSnapshot(source), ItemSnapshotCodec.WriteSnapshot(Record(ssdA).Item)), "0→1→0旋转改变了完整原件状态。");
            Before(owner, report, "rotate_ssd_for_reload"); driver.Placement.MoveRoom(id, 1, 1, State.Epoch, 1);
            NativeRoundTrip(owner, report, ssdA);
            Assert(Record(ssdA).Item.Orientation == 1 && Record(ssdA).Item.Footprint.Width == 1 && Record(ssdA).Item.Footprint.Height == 3,
                "实际原生往返未保持方向1的SSD。");
            report["RotatedRoot"] = ssdA;
            return "真实SSD3×1↔1×3旋转完整可逆；方向1经原生存取保持并留箱纳入重启核对。";
        });
        Step(owner, report, log, "b_final_store", () =>
        {
            ReturnMachine(owner, report, "motherboard"); ReturnMachine(owner, report, "case");
            StoreAllRoom(owner, report);
            VerifyMachine(core["case"], "case", nine, 880);
            foreach (var expected in contents) Assert(WorkroomItemCodec.Equivalent(expected, Record(expected.Nodes[0].UniqueId).Item), "B收尾改变了原箱出货件完整状态。");
            var expectedSurvivors = survivingBeforeB.Concat(nine).Concat(new[] { highBoard, crate, capacityBoard, probe, ssdA, ssdB })
                .Concat(fillers).Concat(contents.SelectMany(WorkroomItemCodec.Identities)).OrderBy(id => id).ToArray();
            var actualSurvivors = State.Items.SelectMany(r => WorkroomItemCodec.Identities(r.Item)).OrderBy(id => id).ToArray();
            Assert(expectedSurvivors.All(id => id > 0) && expectedSurvivors.Distinct().Count() == expectedSurvivors.Length &&
                actualSurvivors.Distinct().Count() == actualSurvivors.Length && actualSurvivors.SequenceEqual(expectedSurvivors),
                "B存续身份未与A原存续件、九原件、全部夹具及箱原内容严格守恒，或发生重复/额外身份。");
            foreach (var expected in unchanged)
                Assert(WorkroomItemCodec.Equivalent(expected.Value, Record(expected.Key).Item), "B未改造夹具完整状态变化：" + expected.Key);
            Assert(State.Items.All(r => r.Place == "box") && owner.GetCash() == cash && !NativeIds().Overlaps(identities) &&
                !driver.Storage.Pending, "B最终仍有地面/槽件、现金变化、原生测试残留或未决保管。");
            return "A+B全部" + expectedSurvivors.Length + "个应存续身份严格守恒且无重复；" + unchanged.Count +
                "个未改造夹具完整Equivalent；所有原件/32容量夹具/箱原内容归箱，整机九身份保持，B全程无现金变化。";
        });
    }

    internal void OnLoaded(PlayerStore owner, Action<string> log)
    {
        if (!owner.modData.TryGetValue(Key, out var raw)) return;
        RequireDiagnosticOwner(owner);
        var report = Read(owner, raw);
        if ((string?)report["State"] != "AwaitingReload" || !NativeAcceptanceCommands.IsDifferentInstance((string?)report["StartedInstance"], InstanceIdentity()))
        { Log(report, log); log(Summary(report)); return; }
        try
        {
            RequireRead(owner); State.ValidatePersisted();
            Assert((string?)report["ExpectedStorage"] == Raw(owner), "实例重载后完整储物原文与批次检查点不同。");
            Assert(JToken.DeepEquals(report["ExpectedRecords"], driver.Storage.Writer.ManagedSnapshot()["Items"]) &&
                JToken.DeepEquals(report["BoxRecords"], new JArray(State.Items.Select(r => r.Id).OrderBy(x => x, StringComparer.Ordinal))) &&
                JToken.DeepEquals(report["NativeIds"], new JArray(State.Items.Select(r => r.Item.Nodes[0].UniqueId).OrderBy(x => x))),
                "实例重载后的完整记录、保管ID或根身份与报告检查点不一致。");
            var ids = State.Items.SelectMany(r => WorkroomItemCodec.Identities(r.Item)).OrderBy(x => x).ToArray();
            Assert(JToken.DeepEquals(report["Identities"], new JArray(ids)) && ids.Distinct().Count() == ids.Length &&
                !NativeIds().Overlaps(ids) && State.Items.All(r => r.Place == "box"), "实例重载后样本身份、唯一保管或原生库存重复核对失败。");
            VerifyGpu((int)report["GpuRoot"]!, ((JArray)report["GpuLeafIdentities"]!).Values<int>().ToArray());
            VerifyMachine((int)report["LayeredCaseRoot"]!, "case", ((JArray)report["LayeredIdentities"]!).Values<int>().ToArray(), 880);
            var openedBody = Record((int)report["CrateRoot"]!).Item;
            Assert(openedBody.Identifier == "pcrepair.computer_case_t1" && !openedBody.Broken && openedBody.Value == 180 &&
                openedBody.Nodes[0].SlotItems.Count == 0 && openedBody.Nodes[0].Machine == null,
                "实例重载后原开封/维修机箱的身份或本体状态不同。");
            var crateSource = ItemSnapshotCodec.ReadSnapshot((JObject)report["CrateSource"]!);
            foreach (var original in crateSource.Nodes[0].SlotItems)
                Assert(WorkroomItemCodec.Equivalent(original, Record(original.Nodes[0].UniqueId).Item), "实例重载后原封箱出货件的完整状态不同。");
            var rotated = Record((int)report["RotatedRoot"]!).Item;
            Assert(rotated.Identifier == "pcrepair.component_hdd_t1" && rotated.Value == 70 && rotated.Orientation == 1 &&
                rotated.Footprint.Width == 1 && rotated.Footprint.Height == 3, "实例重载后SSD保存方向或占格不同。");
            var repair = report["RepairReceipt"] as JObject;
            Assert(repair != null && (string?)repair["State"] == "Committed" && (int?)repair["Fee"] == 0 &&
                (int?)repair["Before"] == (int?)repair["After"] &&
                !State.Items.Any(record => WorkroomItemCodec.Identities(record.Item).Contains((int)repair["MaterialNativeId"]!)),
                "原单次材料维修凭据或实际耗材不符。");
            ((JArray)report["Results"]!).Add(new JObject { ["Case"] = "new_instance_box_reload", ["Status"] = "Passed",
                ["Detail"] = "另一Mod实例只读核对完整储物原文及所有身份；历史转子维修只耗电线且现金不变，当前余额=" + owner.GetCash() + "，未再次维修。" });
            report["State"] = "Complete"; report["Step"] = "complete";
            report["VerifiedInstance"] = InstanceIdentity(); report["CompletedUtc"] = DateTime.UtcNow.ToString("O");
        }
        catch (Exception ex) { report["State"] = "Failed"; report["Error"] = ex.GetType().Name + ": " + ex.Message; }
        Save(owner, report); Log(report, log); log(Summary(report));
    }

    internal string Status(PlayerStore owner)
    {
        RequireDiagnosticOwner(owner);
        return owner.modData.TryGetValue(Key, out var raw) ? Summary(Read(owner, raw)) :
            ReferenceEquals(queued?.Owner, owner)
                ? "R03已排程，尚未创建或扣款；关闭控制台并正常进入工作间后执行一次。" : "本档没有R03自动验收凭据。";
    }


    internal void Recover()
    {
        if (!running) RecoverFixture();
    }
    internal void PrepareRelease()
    {
        CancelQueued();
        if (running) throw new InvalidOperationException("诊断批次仍在执行，保留原拥有者。");
        RecoverFixture();
        if (Running) throw new InvalidOperationException("诊断夹具清理尚未确认，保留原拥有者。");
    }
    private void RecoverFixture()
    {
        if (fixture == null) return;
        if (!ReferenceEquals(WorkroomDriver.Current, driver) || !fixture.SameOwner ||
            !ReferenceEquals(fixture.Native.Custodian, driver.Storage))
            throw new InvalidOperationException("诊断夹具不属于当前原会话，保留原候选。");
        if (fixture.Cleaned) { fixture = null; return; }
        var root = fixture.Root;
        if (root.parentInventory == null)
        {
            WorkroomItemCodec.Destroy(fixture);
            if (fixture.Cleaned) fixture = null;
        }
        else if (WorkroomStorage.Contains(root.parentInventory, root) && GeneralHelper.IsItemOwned(root) &&
            WorkroomStorage.Sources().Any(source => ReferenceEquals(source, root.parentInventory)))
            fixture = null;
        if (fixture != null) throw new InvalidOperationException("诊断夹具的销毁或原生归属尚未确认。");
    }

    internal void CancelQueued() => queued = null;

    internal void OnRegionArrival(WorkroomTransition.Region previous, WorkroomTransition.Region current)
    {
        if (!ReferenceEquals(WorkroomDriver.Current, driver)) { queued = null; return; }
        if (previous != WorkroomTransition.Region.Shop || current != WorkroomTransition.Region.Workroom || queued == null) return;
        var request = queued;
        queued = null;
        if (!ReferenceEquals(NativeGameAccess.ExistingStore, request.Owner) || request.Owner.runID != request.Run ||
            request.Owner.saveSlotId != request.Slot || SceneManager.GetActiveScene().handle != request.Scene)
        { request.Log("R03排程的原新档会话已改变，已取消；未创建或扣款。"); return; }
        try { request.Log(Run(request.Owner, true, "NEW_TEST_SAVE", request.Log)); }
        catch (Exception error) { request.Log("R03自动验收停止：" + error.GetType().Name + "：" + error.Message); }
    }

    private void Require(PlayerStore owner)
    {
        RequireRead(owner);
#if FORMAL_R04
        if (driver.CollectionEffects.Current.Ready != true || !WorkroomNativeContext.InventoryTransferAllowed())
#else
        if (!CollectionRuntime.Ready || !WorkroomGameAdapter.InventoryTransferAllowed())
#endif
            throw new InvalidOperationException("真实R03库存交互尚未就绪，保留现场。");
    }
    private void RequireDiagnosticOwner(PlayerStore owner)
    {
        if (!ReferenceEquals(WorkroomDriver.Current, driver) || !driver.SaveSession.Current(owner))
            throw new InvalidOperationException("诊断拥有者或存档会话已更换。");
    }
    private void RequireRead(PlayerStore owner)
    {
        if ((!ReferenceEquals(WorkroomDriver.Current, driver) || !driver.SaveSession.Current(owner)) || !driver.Storage.SessionMatches(owner) || !driver.Storage.Ready ||
            driver.Storage.Pending)
            throw new InvalidOperationException("真实R03会话或保管尚未就绪，保留现场。");
    }
    private int CreateStored(PlayerStore owner, JObject report, HashSet<int> identities, string identifier)
    {
        Before(owner, report, "factory_" + identifier);
        var native = DirectoryMaster.Item(identifier, true) ?? throw new InvalidOperationException("真实工厂未返回：" + identifier);
        fixture = new WorkroomItemCodec.Candidate { Root = native, Nodes = new List<GameItem> { native } };
        try
        {
            GeneralHelper.SetItemOwned(native, true); native.GetUniqueID();
            var id = native.uniqueId;
            Assert(id > 0 && !identities.Contains(id), "夹具原生身份缺失或重复。");
            var receipt = new JObject { ["Identifier"] = identifier, ["NativeId"] = id, ["State"] = "Placing" };
            ((JArray)report["Fixtures"]!).Add(receipt); Save(owner, report);
            var target = EmporiumEntry.Instance.invElement;
            Before(owner, report, "native_place_" + id);
            PlaceFixture(native, target);
            Assert(ReferenceEquals(native.parentInventory, target) && target.childItems.Contains(native) &&
                GeneralHelper.IsItemOwned(native), "夹具未确认真实落入玩家主库存。");
            fixture = null; // Native inventory now owns the physical item, even if later storage refuses.
            Remember(report, identities, WorkroomItemCodec.Capture(native));
            receipt["State"] = "NativeInventory"; Save(owner, report);
            Before(owner, report, "store_native_" + id);
            Assert(driver.Placement.StoreNative(native), "真实物品未交接储物箱：" + identifier);
            var stored = Record(id);
            Assert(stored.Place == "box" && !NativeIds().Contains(id) && !driver.Storage.Pending, "存箱尚未完成唯一保管。");
            receipt["Record"] = stored.Id; receipt["State"] = "Stored"; Save(owner, report);
            return id;
        }
        finally
        {
            RecoverFixture();
        }
    }
    private void PlaceFixture(GameItem item, GameGridInventory target)
    {
        if (target.IsInsertLocked() || !GeneralHelper.MayPlayerInsertInto(target) || !GeneralHelper.MayOwnershipAcceptItem(item, target))
            throw new InvalidOperationException("原生夹具目标库存不接受物品。");
        var grid = target.inventoryShape; var shape = item.modifiedShape ?? item.shape;
        for (var y = grid.minY; y <= grid.maxY; y++)
            for (var x = grid.minX; x <= grid.maxX; x++)
            {
                var proposed = new GridShapeBuilder(shape).SetTransform(x, y, shape.flipped, shape.orientation).Build();
                if (!target.CheckInventorySlotStillValid(item, proposed, item.modifiedState)) continue;
                // Explicit empty cells and a null targetItem select native placement,
                // never the automatic merge branch for an existing material stack.
                var occupied = false;
                foreach (var other in target.childItems)
                {
                    var otherShape = other.modifiedShape ?? other.shape;
                    for (var iy = Math.Max(proposed.minY, otherShape.minY); iy <= Math.Min(proposed.maxY, otherShape.maxY) && !occupied; iy++)
                        for (var ix = Math.Max(proposed.minX, otherShape.minX); ix <= Math.Min(proposed.maxX, otherShape.maxX); ix++)
                            if (proposed.Get(ix, iy) != 0 && otherShape.Get(ix, iy) != 0) { occupied = true; break; }
                    if (occupied) break;
                }
                if (occupied) continue;
                var marker = new SlotMarker { item = item, inventory = target, itemGridShape = proposed, numTransfer = 1 };
                if (!marker.IsValid() || marker.targetItem != null) continue;
                marker.AcceptUnchecked();
                return;
            }
        throw new InvalidOperationException("原生主库存无独立空位；不改起始堆栈或替换原物。");
    }
    private void StageMachine(PlayerStore owner, JObject report, int identity, string family, string kind)
    {
        var record = Record(identity);
        var slot = kind == "body" ? WorkroomMachineAssembly.MainSlot(family) : WorkroomMachineAssembly.Slot(family, kind);
        Before(owner, report, "stage_" + slot + "_" + identity);
        Assert(driver.Placement.Stage(record.Id, slot, State.Epoch, record.Item.Orientation) &&
            At(slot)?.Item.Nodes[0].UniqueId == identity, "原件未通过真实业务进入机器槽：" + slot);
    }
    private void ReturnMachine(PlayerStore owner, JObject report, string family)
    {
        Before(owner, report, "return_" + family + "_slots");
        var slots = WorkroomMachineAssembly.Slots(family).ToArray();
        Assert(driver.Placement.ReturnSlots(slots, State.Epoch) && slots.All(slot => At(slot) == null),
            "机器槽原件尚未真实归还：" + family);
    }
    private void StoreAllRoom(PlayerStore owner, JObject report)
    {
        foreach (var record in State.RoomItems.ToArray())
        {
            Before(owner, report, "store_room_" + record.Id);
            driver.Placement.StoreRoom(record.Id, State.Epoch);
            Assert(State.Find(record.Id)?.Place == "box", "地面原件没有经真实业务存箱。");
        }
    }
    private void PutInRoom(PlayerStore owner, JObject report, int identity, int x, int y)
    {
        var source = Record(identity);
        Assert(source.Place == "box", "真实地面夹具来源不在箱内。");
        Before(owner, report, "take_room_fixture_" + identity);
        driver.Placement.Take(source.Id, true, State.Epoch);
        Assert(Record(identity).Place == "room", "夹具未真实取到工作间。");
        Before(owner, report, "place_room_fixture_" + identity);
        driver.Placement.MoveRoom(Record(identity).Id, x, y, State.Epoch, 0);
        var actual = Record(identity);
        Assert(actual.Place == "room" && actual.X == x && actual.Y == y && actual.Item.Orientation == 0,
            "夹具未通过真实移动落在指定空位。");
    }
    private void NativeRoundTrip(PlayerStore owner, JObject report, int identity)
    {
        var record = Record(identity);
        if (record.Place == "room")
        {
            Before(owner, report, "store_roundtrip_" + identity);
            driver.Placement.StoreRoom(record.Id, State.Epoch); record = Record(identity);
        }
        Assert(record.Place == "box", "原生往返源件必须实际在箱内。");
        var expected = ItemSnapshotData.Copy(record.Item);
        var ids = WorkroomItemCodec.Identities(expected).OrderBy(id => id).ToArray();
        Before(owner, report, "native_take_roundtrip_" + identity);
        driver.Placement.Take(record.Id, false, State.Epoch);
        var native = Live(identity);
        Assert(native.parentInventory != null && WorkroomStorage.Contains(native.parentInventory, native) && GeneralHelper.IsItemOwned(native) &&
            !State.Items.Any(r => WorkroomItemCodec.Identities(r.Item).Any(ids.Contains)), "原生往返未保持真实归属或唯一保管。");
        var observed = WorkroomItemCodec.Capture(native);
        if (!WorkroomItemCodec.Equivalent(expected, observed))
        {
            var before = ItemSnapshotCodec.WriteSnapshot(expected);
            var after = ItemSnapshotCodec.WriteSnapshot(observed);
            report["NativeRoundTripMismatch"] = new JObject { ["Identity"] = identity, ["Expected"] = before, ["Actual"] = after };
            throw new InvalidOperationException("原生往返完整状态不符。差异：" + NativeItemCodec.DescribeDifference(before, after));
        }
        Before(owner, report, "native_restore_roundtrip_" + identity);
        Assert(driver.Placement.StoreNative(native), "原生往返原物未真实重新存箱。");
        var actual = Record(identity);
        Assert(actual.Place == "box" && WorkroomItemCodec.Equivalent(expected, actual.Item) &&
            WorkroomItemCodec.Identities(actual.Item).OrderBy(id => id).SequenceEqual(ids) && !NativeIds().Overlaps(ids),
            "原生往返后的完整箱记录或原物身份不符。");
    }
    private void VerifyMachine(int identity, string family, int[] expectedIds, long value)
    {
        var item = Record(identity).Item;
        var machine = item.Nodes[0].Machine;
        Assert(machine != null && machine.Kind == family && machine.Version == 3 && item.Value == value &&
            WorkroomMachineAssembly.Value(machine) == value && WorkroomMachineAssembly.Assess(machine).Complete &&
            WorkroomItemCodec.Identities(item).OrderBy(id => id).SequenceEqual(expectedIds.OrderBy(id => id)) &&
            expectedIds.Distinct().Count() == expectedIds.Length && !item.Broken,
            "真实分层机器的完整性、原根/内部身份或基础价值不符：" + family);
    }
    private void VerifyFullRoom(IReadOnlyCollection<int> identities)
    {
        var room = State.RoomItems;
        Assert(identities.Count == 32 && room.Count == 32 && room.Select(r => r.Item.Nodes[0].UniqueId).OrderBy(id => id)
            .SequenceEqual(identities.OrderBy(id => id)), "满容量夹具不是指定32个真实原件。");
        var occupied = new bool[WorkroomStorageState.Columns * WorkroomStorageState.Rows];
        foreach (var record in room)
        {
            var shape = record.Item.Footprint;
            Assert(record.Item.Count == 1 && shape.Width > 0 && shape.Height > 0 && shape.Cells.Length == shape.Width * shape.Height &&
                record.X >= 0 && record.Y >= 0 && record.X + shape.Width <= WorkroomStorageState.Columns && record.Y + shape.Height <= WorkroomStorageState.Rows,
                "真实满容量夹具的形状或边界无效。");
            for (var y = 0; y < shape.Height; y++) for (var x = 0; x < shape.Width; x++)
            {
                if (shape.Cells[y * shape.Width + x] == 0) continue;
                var cell = (record.Y + y) * WorkroomStorageState.Columns + record.X + x;
                Assert(!occupied[cell], "满容量夹具有重叠，不能按面积冒充实满。"); occupied[cell] = true;
            }
        }
        Assert(occupied.Length == 320 && occupied.All(value => value), "真实工作间尚有空洞，不能验收满容量拒绝。");
    }
    private List<int> HoldMaterials(PlayerStore owner, JObject report, HashSet<int> testIds, string material)
    {
        var held = new List<int>();
        if (report["MaterialHolds"] is not JArray) report["MaterialHolds"] = new JArray();
        foreach (var record in State.Items.Where(r => WorkroomComponentParts.UsableMaterial(r, material)).ToArray())
        {
            var identity = record.Item.Nodes[0].UniqueId;
            Assert(testIds.Contains(identity), "缺料测试不能移动非本工具材料。");
            var expected = ItemSnapshotData.Copy(record.Item);
            var receipt = new JObject { ["NativeId"] = identity, ["Material"] = material,
                ["Expected"] = ItemSnapshotCodec.WriteSnapshot(expected), ["State"] = "Taking" };
            ((JArray)report["MaterialHolds"]!).Add(receipt);
            if (record.Place == "room")
            { Before(owner, report, "hold_material_store_" + identity); driver.Placement.StoreRoom(record.Id, State.Epoch); }
            Before(owner, report, "hold_own_material_" + identity);
            driver.Placement.Take(Record(identity).Id, false, State.Epoch);
            var native = Live(identity);
            Assert(GeneralHelper.IsItemOwned(native) && native.parentInventory != null && WorkroomStorage.Contains(native.parentInventory, native) &&
                WorkroomItemCodec.Equivalent(expected, WorkroomItemCodec.Capture(native)) && !State.Items.Any(r => WorkroomItemCodec.Identities(r.Item).Contains(identity)),
                "本工具材料未真实移至原生库存，不能制造缺料预期。");
            held.Add(identity); receipt["State"] = "HeldNative"; Save(owner, report);
        }
        return held;
    }
    private void RestoreMaterials(PlayerStore owner, JObject report, IReadOnlyList<int> identities)
    {
        foreach (var identity in identities)
        {
            var receipt = ((JArray)report["MaterialHolds"]!).OfType<JObject>().Single(r => (int?)r["NativeId"] == identity);
            var expected = ItemSnapshotCodec.ReadSnapshot((JObject)receipt["Expected"]!);
            var native = Live(identity);
            Assert(WorkroomItemCodec.Equivalent(expected, WorkroomItemCodec.Capture(native)), "暂存的A材料原物状态变化。");
            Before(owner, report, "restore_own_material_" + identity);
            Assert(driver.Placement.StoreNative(native) && Record(identity).Place == "box" && WorkroomItemCodec.Equivalent(expected, Record(identity).Item),
                "暂存的A材料原物没有真实归箱。");
            receipt["State"] = "RestoredBox"; Save(owner, report);
        }
    }
    private void StageProcessing(PlayerStore owner, JObject report, int identity)
    {
        var record = Record(identity);
        if (record.Place == "slot" && record.Slot == WorkroomComponentAssembly.Disassembly) return;
        Before(owner, report, "stage_processing_" + identity);
        Assert(driver.Placement.Stage(record.Id, WorkroomComponentAssembly.Disassembly, State.Epoch, record.Item.Orientation), "原件未进入真实处理槽。");
    }
    private WorkroomStorageState.Record Record(int identity) => State.Items.SingleOrDefault(r => r.Item.Nodes[0].UniqueId == identity)
        ?? throw new InvalidOperationException("未找到原件保管，不补发：" + identity);
    private GameItem Live(int identity) => EmporiumEntry.Instance.GetAllItems().SingleOrDefault(item => item.uniqueId == identity)
        ?? throw new InvalidOperationException("未找到真实库存原物，不补发：" + identity);
    private WorkroomStorageState.Record[] GpuParts() => State.Items.Where(r =>
        WorkroomComponentTemplates.TryPart(r.Item.Identifier, out var family, out _, out _) && family.Key == "gpu").ToArray();
    private void VerifyGpu(int root, int[] leafIds)
    {
        var item = Record(root).Item; var composition = item.Nodes[0].Composition;
        Assert(item.Identifier == "pcrepair.component_gpu_t1" && item.Value == 150 && !item.Broken && composition?.Count == 4 &&
            composition.SelectMany(WorkroomItemCodec.Identities).OrderBy(x => x).SequenceEqual(leafIds) &&
            WorkroomItemCodec.Identities(item).OrderBy(x => x).SequenceEqual(leafIds.Append(root).OrderBy(x => x)),
            "组装GPU的原根、完整四子件身份、状态或价值不一致。");
    }
    private void Remember(JObject report, HashSet<int> identities, WorkroomItemCodec.Snapshot item)
    {
        foreach (var id in WorkroomItemCodec.Identities(item)) identities.Add(id);
        report["TestIdentities"] = new JArray(identities.OrderBy(x => x));
    }
    private HashSet<int> NativeIds() => FormalStorage.LiveIdentities();
    private string Raw(PlayerStore owner) => owner.modData.TryGetValue(FormalStorage.Key, out var raw) ? raw : "";
    private JObject NativeSummary() => new()
    {
        ["Items"] = new JArray(EmporiumEntry.Instance.GetAllItems().OrderBy(item => item.uniqueId).Select(item => new JObject
        {
            ["Id"] = item.uniqueId, ["Type"] = item.identifier, ["Count"] = item.unitCount, ["Value"] = item.unitValue,
            ["Parent"] = item.parentInventory == null ? 0 : RuntimeHelpers.GetHashCode(item.parentInventory),
            ["Shape"] = NativeAcceptanceCommands.AutoShape(item.modifiedShape ?? item.shape)
        }))
    };
    private JObject Unrelated(PlayerStore owner, HashSet<int> identities)
    {
        var native = NativeSummary();
        foreach (var item in ((JArray)native["Items"]!).Where(item => identities.Contains((int)item["Id"]!)).ToArray()) item.Remove();
        var storage = driver.Storage.Writer.ManagedSnapshot();
        var records = new JArray(((JArray)storage["Items"]!).OfType<JObject>().Where(record =>
            !NativeItemCodec.Identities((JObject)record["Item"]!).Any(identities.Contains)).Select(record => record.DeepClone()));
        return new JObject { ["Native"] = native, ["OtherStorageItems"] = records,
            ["OtherModData"] = JObject.FromObject(owner.modData.Where(pair => pair.Key != Key && pair.Key != FormalStorage.Key &&
                !pair.Key.StartsWith("pcexpansion:r02.", StringComparison.Ordinal) && !pair.Key.StartsWith("pcexpansion:r03.", StringComparison.Ordinal))
                .OrderBy(pair => pair.Key, StringComparer.Ordinal).ToDictionary(pair => pair.Key, pair => pair.Value)) };
    }
    private void RefusedUnchanged(PlayerStore owner, JObject report, Action operation, Func<bool> result)
    {
        var raw = Raw(owner); var native = NativeSummary(); var cash = owner.GetCash();
        Before(owner, report, "refuse_" + report["Step"]);
        operation();
        Assert(result() && Raw(owner) == raw && owner.GetCash() == cash && JToken.DeepEquals(native, NativeSummary()) &&
            !driver.Storage.Pending, "预期拒绝未保留原文、实际库存、余额或清理状态。");
    }
    private void Step(PlayerStore owner, JObject report, Action<string> log, string name, Func<string> operation)
    {
        report["State"] = "Running"; report["Step"] = name; Save(owner, report);
        var detail = operation();
        Assert(!driver.Storage.Pending && fixture == null, "步骤结束存在真实未决交接或夹具。");
        ((JArray)report["Results"]!).Add(new JObject { ["Case"] = name, ["Status"] = "Passed", ["Detail"] = detail });
        Save(owner, report); log("[R03-AUTO] 通过 " + name + "：" + detail);
    }
    private void Before(PlayerStore owner, JObject report, string action)
    { report["State"] = "Running"; report["Action"] = action; Save(owner, report); }
    private void Save(PlayerStore owner, JObject report)
    {
        if ((!ReferenceEquals(WorkroomDriver.Current, driver) || !driver.SaveSession.Current(owner)) || (string?)report["Run"] != owner.runID || (int?)report["Slot"] != owner.saveSlotId)
            throw new InvalidOperationException("R03诊断凭据会话变化，停止写入。");
        report["UpdatedUtc"] = DateTime.UtcNow.ToString("O");
        var raw = report.ToString(Formatting.None); owner.modData[Key] = raw;
        Assert(owner.modData[Key] == raw, "R03诊断凭据未确认回读。");
    }
    private JObject Read(PlayerStore owner, string raw)
    {
        var report = StoredJson.ParseObject(raw);
        Assert((string?)report["Schema"] == "pcexpansion.acceptance/v2" && (string?)report["Stage"] == "R03" &&
            (string?)report["EvidenceKind"] == "NativeGame" && (string?)report["ReloadEvidence"] == "ModInstanceOnly" &&
            (string?)report["ColdRestart"] == "UserRequired" && (int?)report["Version"] == 2 && Guid.TryParse((string?)report["Attempt"], out _) &&
            (string?)report["Run"] == owner.runID && (int?)report["Slot"] == owner.saveSlotId && (string?)report["Build"] == Build &&
            (string?)report["NativeTarget"] == NativeItemCodec.NativeTarget && Guid.TryParse((string?)report["StartedInstance"], out _) &&
            report["Results"] is JArray && report["Limits"] is JArray && ((string?)report["State"] is "Running" or "Failed" or "AwaitingReload" or "Complete"),
            "R03报告格式、会话或构建不符，原文保留，不续跑。");
        var results = ((JArray)report["Results"]!).OfType<JObject>().ToArray();
        Assert(results.Length == ((JArray)report["Results"]!).Count && results.All(r => (string?)r["Status"] == "Passed" &&
            !string.IsNullOrEmpty((string?)r["Case"])) && results.Select(r => (string)r["Case"]!).Distinct(StringComparer.Ordinal).Count() == results.Length,
            "R03报告结果无效或重复，原文保留。");
        if ((string?)report["State"] is "AwaitingReload" or "Complete")
            Assert(RequiredCases.All(name => results.Any(r => (string?)r["Case"] == name)) &&
            report["ExpectedStorage"]?.Type == JTokenType.String && report["Identities"] is JArray expected && expected.Count != 0 &&
                expected.All(id => id.Type == JTokenType.Integer && id.Value<int>() > 0) && expected.Values<int>().Distinct().Count() == expected.Count &&
                report["NativeIds"] is JArray roots && roots.Count != 0 && roots.All(id => id.Type == JTokenType.Integer && id.Value<int>() > 0) &&
                roots.Values<int>().Distinct().Count() == roots.Count && roots.Values<int>().All(expected.Values<int>().Contains) &&
                report["ExpectedRecords"] is JArray records && records.Count == roots.Count &&
                report["BoxRecords"] is JArray boxes && boxes.Count == records.Count && boxes.All(id => id.Type == JTokenType.String && Guid.TryParse(id.Value<string>(), out _)) &&
                boxes.Values<string>().Distinct(StringComparer.Ordinal).Count() == boxes.Count &&
                records.OfType<JObject>().Count() == records.Count && records.All(r => (string?)r["Place"] == "box" && r["Item"] is JObject) &&
                records.Select(r => (string)r["Id"]!).OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(boxes.Values<string>().OrderBy(x => x, StringComparer.Ordinal)) &&
                records.Select(r => (int)r["Item"]!["Nodes"]![0]!["UniqueId"]!).OrderBy(x => x).SequenceEqual(roots.Values<int>().OrderBy(x => x)) &&
                report["GpuRoot"]?.Type == JTokenType.Integer && report["GpuLeafIdentities"] is JArray leaf && leaf.Count == 4 &&
                roots.Values<int>().Contains((int)report["GpuRoot"]!) &&
                leaf.All(id => id.Type == JTokenType.Integer && id.Value<int>() > 0 && id.Value<int>() != (int)report["GpuRoot"]!) &&
                leaf.Values<int>().Distinct().Count() == 4 && leaf.Values<int>().All(expected.Values<int>().Contains) &&
                report["LayeredCaseRoot"]?.Type == JTokenType.Integer && roots.Values<int>().Contains((int)report["LayeredCaseRoot"]!) &&
                report["LayeredIdentities"] is JArray layered && layered.Count == 9 && layered.All(id => id.Type == JTokenType.Integer && id.Value<int>() > 0) &&
                layered.Values<int>().Distinct().Count() == 9 && layered.Values<int>().All(expected.Values<int>().Contains) &&
                report["CrateRoot"]?.Type == JTokenType.Integer && roots.Values<int>().Contains((int)report["CrateRoot"]!) && report["CrateSource"] is JObject &&
                report["CrateContentIdentities"] is JArray crateItems && crateItems.Count is >= 1 and <= 12 &&
                crateItems.All(id => id.Type == JTokenType.Integer && id.Value<int>() > 0 && id.Value<int>() != (int)report["CrateRoot"]!) &&
                crateItems.Values<int>().Distinct().Count() == crateItems.Count && crateItems.Values<int>().All(expected.Values<int>().Contains) &&
                report["RotatedRoot"]?.Type == JTokenType.Integer && roots.Values<int>().Contains((int)report["RotatedRoot"]!) &&
                report["MaterialHolds"] is JArray holds && holds.All(hold => (string?)hold["State"] == "RestoredBox") &&
                ((string?)report["State"] != "Complete" || results.Any(r => (string?)r["Case"] == "new_instance_box_reload") &&
                    NativeAcceptanceCommands.IsDifferentInstance((string?)report["StartedInstance"], (string?)report["VerifiedInstance"])),
                "R03完成凭据缺少真实步骤、检查点或另一Mod实例证明，原文保留。");
        return report;
    }
    private string Summary(JObject report) => "R03自检=" + report["State"] + "；通过=" + ((JArray)report["Results"]!).Count +
        "；步骤=" + report["Step"] + ((string?)report["State"] == "AwaitingReload" ? "；正常跨日保存后完全退出并重启同档。" :
        (string?)report["State"] == "Complete" ? "；真实业务及另一Mod实例箱内读回通过；不证明冷重启，完整退出重启须用户另验。" : "；保留现场，不自动续跑。" + report["Error"]);
    private void Log(JObject report, Action<string> log)
    { foreach (var line in ReportLines(report)) log(line); }
    private IEnumerable<string> ReportLines(JObject report)
    {
        var json = report.ToString(Formatting.None);
        // Leave room for the host's log prefix beneath QuantumConsole's 8192 limit.
        if (json.Length < 7600)
        {
            yield return "[AUTO-REPORT] " + json;
            yield break;
        }
        var bytes = Encoding.UTF8.GetBytes(json);
        string hash;
        using (var sha = SHA256.Create())
            hash = BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "");
        var data = Convert.ToBase64String(bytes);
        var count = (data.Length + 5999) / 6000;
        for (var index = 0; index < count; index++)
        {
            var offset = index * 6000;
            var envelope = new JObject
            {
                ["Version"] = 1, ["Attempt"] = report["Attempt"]!.Value<string>(),
                ["UpdatedUtc"] = report["UpdatedUtc"]!.Value<string>(),
                ["Index"] = index, ["Count"] = count, ["Length"] = bytes.Length,
                ["Sha256"] = hash, ["Data"] = data.Substring(offset, Math.Min(6000, data.Length - offset))
            };
            yield return "[AUTO-REPORT-PART] " + envelope.ToString(Formatting.None);
        }
    }

    private void Assert(bool condition, string message)
    { if (!condition) throw new InvalidOperationException(message); }
}
#endif
