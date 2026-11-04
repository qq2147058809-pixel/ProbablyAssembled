#if FORMAL_DIAGNOSTICS
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using PCExpansion.FormalR02;
using QFSW.QC;
using UnityEngine.SceneManagement;

namespace PCExpansion;

// Diagnostics owns its sample receipts and commands; it is never an IMod or a second storage writer.
internal sealed partial class NativeAcceptanceCommands
{
    private const string TestKey = "pcexpansion:r02.test.v1";
    private string runtimeInstance = Guid.NewGuid().ToString("D");
    internal string InstanceIdentity() => runtimeInstance;
    internal static bool IsDifferentInstance(string? started, string? verified) =>
        Guid.TryParse(started, out var first) && Guid.TryParse(verified, out var second) && first != second;
    private readonly DiagnosticCashProtocol cash = new DiagnosticCashProtocol(() => { });
    private readonly WorkroomDriver driver;
    internal readonly WorkroomAcceptance Workroom;
    private readonly ItemCatalog catalog;
    private readonly Func<bool> isEnabled, transactionsReady;
    private readonly Action<string> logger;
    private readonly List<CommandData> commands = new();
    private bool attempted, creating, subscribed;
    private PlayerStore? freshStore;
    private int freshScene;
    private WorkroomStorage inventory => driver.Storage;
    private FormalStorage storage => inventory.Writer;
    private bool enabled => isEnabled();
    internal bool Pending => creating || autoRunning || Workroom.Running;
    internal bool CashPending => cash.Pending;
    internal NativeAcceptanceCommands(WorkroomDriver driver, ItemCatalog catalog, Func<bool> enabled,
        Func<bool> transactionsReady, Action<string> log)
    { this.driver = driver; Workroom = new WorkroomAcceptance(driver, this); this.catalog = catalog; isEnabled = enabled; this.transactionsReady = transactionsReady; logger = log; }
    private NativeItemCodec.Candidate? sampleCandidate;
    private JObject? samplePublication;
    private string sampleUuid = "";
    private bool sampleCreationRunning;
    internal void Recover()
    {
        var cleanup = new OwnedUiCleanup();
        cleanup.Run("diagnostics.sample", RecoverSample);
        cleanup.Run("diagnostics.workroom", Workroom.Recover);
        cleanup.Run("diagnostics.cash", cash.RetryRecovery);
        cleanup.ThrowIfFailed();
    }
    internal void PrepareRelease()
    {
        Workroom.CancelQueued();
        if (sampleCreationRunning || autoRunning) throw new InvalidOperationException("诊断操作仍在执行，保留原拥有者。");
        Workroom.PrepareRelease();
        Recover();
        cash.AllowSessionChange();
        if (creating || Workroom.Running || cash.HasReceipts)
            throw new InvalidOperationException("诊断原物或现金凭据未决，保留原拥有者。");
    }
    private void RecoverSample()
    {
        if (sampleCreationRunning || sampleCandidate == null) return;
        var candidate = sampleCandidate;
        if (!ReferenceEquals(WorkroomDriver.Current, driver) || !candidate.SameOwner ||
            !ReferenceEquals(candidate.Custodian, driver.Storage))
            throw new InvalidOperationException("诊断样本属于旧会话，保留原候选。");
        var item = candidate.Root;
        if (item.parentInventory == null)
        {
            NativeItemCodec.Destroy(candidate);
            if (!candidate.Cleaned) throw new InvalidOperationException("诊断样本销毁尚未确认。");
        }
        else
        {
            if (!WorkroomStorage.Contains(item.parentInventory, item) || !GeneralHelper.IsItemOwned(item) ||
                !WorkroomStorage.Sources().Any(source => ReferenceEquals(source, item.parentInventory)) ||
                sampleUuid.Length == 0)
                throw new InvalidOperationException("诊断样本原生归属尚未确认，禁止重建。");
            samplePublication ??= new JObject { ["Run"] = candidate.Run, ["Slot"] = candidate.Slot,
                ["Uuid"] = sampleUuid, ["NativeId"] = item.uniqueId, ["Expected"] = NativeItemCodec.Capture(item),
                ["CashDone"] = false, ["CashAfter"] = candidate.Owner.GetCash() };
            WriteTest(candidate.Owner, samplePublication);
        }
        sampleCandidate = null; samplePublication = null; sampleUuid = ""; creating = false;
    }
    private bool TransactionsReady() => transactionsReady();
    internal void OnNewGame()
    { attempted = false; freshStore = PlayerStore.HasInstance ? PlayerStore.Instance : null; freshScene = SceneManager.GetActiveScene().handle; }
    internal void OnLoadedInit() { freshStore = null; attempted = false; }
    internal void OnLoaded(PlayerStore owner)
    {
        if (owner.modData.ContainsKey(AutoKey)) AutoLoaded(owner);
        else if (owner.modData.ContainsKey(TestKey)) Log(Check());
        Workroom.OnLoaded(owner, Log);
    }
    private void SceneUnloaded(Scene scene) { if (scene.handle == freshScene) freshStore = null; }
    internal void Enable()
    {
        if (subscribed) return;
        runtimeInstance = Guid.NewGuid().ToString("D");
        subscribed = true; SceneManager.sceneUnloaded += SceneUnloaded;
        Add(new LambdaCommandData((Func<string>)Status, "pce-r02-status", "显示R02物品、保存和保管状态。"));
        Add(new LambdaCommandData((Func<string>)(() => Reply("工作间=" + inventory.Ready + "；原生接入=" + NativeUiHooks.Ready)), "pce-r03-status", "只读显示工作间与原生接入状态。"));
        Add(new LambdaCommandData((Func<string, string>)(confirmation => Run(() => Workroom.Run(Require(),
            ReferenceEquals(NativeGameAccess.ExistingStore, freshStore) && SceneManager.GetActiveScene().handle == freshScene,
            confirmation, Log))), "pce-r03-auto", "仅本进程全新专用档：pce-r03-auto NEW_TEST_SAVE。"));
        Add(new LambdaCommandData((Func<string>)(() => Run(() => Workroom.Status(driver.SaveSession.RequireCurrent()))), "pce-r03-report", "只读显示R03报告。"));
        Add(new LambdaCommandData((Func<string, string>)(confirmation => Run(() =>
        {
            var owner = Require();
            if (confirmation != "NEW_TEST_SAVE" || !ReferenceEquals(owner, freshStore) ||
                SceneManager.GetActiveScene().handle != freshScene)
                throw new InvalidOperationException("机房原生样本验证仅用于本进程新测试档：pce-server-racks-probe NEW_TEST_SAVE。");
            creating = true;
            try
            {
                ServerRackDiagnostics.VerifyRoundTrips();
                return "机房全机型原生往返及逐件拆装验证通过。";
            }
            finally { creating = false; }
        })), "pce-server-racks-probe", "仅新测试档：十档机箱、两类T1/T5的原生往返与拆装。"));
        Add(new LambdaCommandData((Func<string, string>)(confirmation => Run(() => Create(confirmation, false))), "pce-r02-create", "仅新测试档：NEW_TEST_SAVE。"));
        Add(new LambdaCommandData((Func<string, string>)(confirmation => Run(() => Create(confirmation, true))), "pce-r02-nested", "仅新测试档创建嵌套样本。"));
        Add(new LambdaCommandData((Func<string>)(() => Run(Store)), "pce-r02-store", "完整存入测试原物。"));
        Add(new LambdaCommandData((Func<string>)(() => Run(Take)), "pce-r02-take", "取回同一测试原物。"));
        Add(new LambdaCommandData((Func<string>)(() => Run(Check)), "pce-r02-check", "只读核对测试凭据。"));
        Add(new LambdaCommandData((Func<string, string>)(confirmation => Run(() => AutoCheck(confirmation))), "pce-r02-auto", "专用新档自动验收。"));
        Add(new LambdaCommandData((Func<string>)(() => Run(AutoStatus)), "pce-r02-report", "只读显示验收报告。"));
        Add(new LambdaCommandData((Func<string, string>)(confirmation => Run(() => Cash(confirmation))), "pce-r02-cash", "DEBIT_ONE仅扣一次1元。"));
        Add(new LambdaCommandData((Func<string>)(() => Run(() => TransactionsReady() ? "待决保管已清。" : "仍有待决凭据。")), "pce-r02-recover", "推进原保管/现金凭据。"));
    }
    internal void Release()
    {
        PrepareRelease();
        var cleanup = new OwnedUiCleanup();
        cleanup.Run("diagnostics.events", () => { if (subscribed) { SceneManager.sceneUnloaded -= SceneUnloaded; subscribed = false; } });
        foreach (var command in commands.ToArray())
            cleanup.Run("diagnostics.command:" + command.CommandName, () => { QuantumConsoleProcessor.TryRemoveCommand(command); commands.Remove(command); });
        cleanup.ThrowIfFailed(); freshStore = null;
    }
    private void Add(CommandData command)
    {
        if (!QuantumConsoleProcessor.TryAddCommand(command)) throw new InvalidOperationException("诊断命令已占用：" + command.CommandName);
        commands.Add(command);
    }
    private string Reply(string text) { Log(text); return text; }
    private void Log(string text) => logger("[Diagnostics] " + text);
        private PlayerStore Require()
        {
            if (!ReferenceEquals(WorkroomDriver.Current, driver)) throw new InvalidOperationException("诊断拥有者已更换。");
            var owner = driver.SaveSession.RequireCurrent();
            if (!catalog.Ready) throw new InvalidOperationException("本实例工厂未完整注册。");
            if (!inventory.SessionMatches(owner)) throw new InvalidOperationException("库存尚未绑定当前正式会话。");
            if (!inventory.Ready || inventory.Pending || cash.Pending || creating)
                throw new InvalidOperationException("保管/现金有未决记录，请保留日志并执行pce-r02-recover。");
            return owner;
        }
        private JObject ReadTest(PlayerStore owner)
        {
            if (owner.modData == null || !owner.modData.TryGetValue(TestKey, out var raw))
                throw new InvalidOperationException("本档无R02样本记录；不会创建或补发。");
            var value = StoredJson.ParseObject(raw);
            if ((string?)value["Run"] != owner.runID || (int?)value["Slot"] != owner.saveSlotId ||
                !Guid.TryParse((string?)value["Uuid"], out _) || value["Expected"] is not JObject expected)
                throw new InvalidOperationException("R02记录会话/身份无效。");
            NativeItemCodec.Validate(expected);
            return value;
        }
        private void WriteTest(PlayerStore owner, JObject value)
        {
            if ((!ReferenceEquals(WorkroomDriver.Current, driver) || !driver.SaveSession.Current(owner))) throw new InvalidOperationException("写测试凭据前会话变化。");
            owner.modData ??= new Dictionary<string, string>();
            var raw = value.ToString(Formatting.None); owner.modData[TestKey] = raw;
            if (!owner.modData.TryGetValue(TestKey, out var read) || raw != read)
                throw new InvalidOperationException("R02测试凭据未确认回读。");
        }
        private string Create(string confirmation, bool nested)
        {
            var owner = Require();
            if (confirmation != "NEW_TEST_SAVE" || !ReferenceEquals(owner, freshStore) || SceneManager.GetActiveScene().handle != freshScene)
                throw new InvalidOperationException("只允许本进程明确新建的测试档创建；读档只可核对/取回。");
            if (attempted || owner.modData.ContainsKey(TestKey)) throw new InvalidOperationException("本档已有创建凭据或尝试，不再生成。");
            attempted = creating = true;
            sampleCreationRunning = true;
            NativeItemCodec.Candidate? candidate = null;
            try
            {
                var item = ItemSetup.CreateNew(nested ? "pcrepair.component_gpu_t1" : "pcrepair.component_cpu_t1");
                candidate = new NativeItemCodec.Candidate(owner) { Root = item, Nodes = new List<GameItem> { item } };
                sampleCandidate = candidate;
                if (nested) AddDefaultComposition(item, owner);
                GeneralHelper.SetItemOwned(item, true); item.GetUniqueID();
                var uuid = Guid.NewGuid().ToString("D"); sampleUuid = uuid;
                item.EnableTag("PCREPAIR_R02_TEST_ID", false); item.state.GetTag("PCREPAIR_R02_TEST_ID").SetString(uuid);
                // These fields are intentionally absent from the native item
                // envelope; they exercise the real full-state save sidecar.
                item.longDescription += "\nR02完整状态校验：" + uuid;
                item.customText = "R02:" + uuid;
                var target = EmporiumEntry.Instance.invElement;
                var remainder = GraphUtils.TryAcceptAll(target, item, -1);
                if (remainder != 0 || !ReferenceEquals(item.parentInventory, target) || !target.childItems.Contains(item) || !GeneralHelper.IsItemOwned(item))
                    throw new InvalidOperationException("创建的原物尚未确认落入玩家库存，禁止再次创建。");
                var expected = NativeItemCodec.Capture(item);
                samplePublication = new JObject { ["Run"] = owner.runID, ["Slot"] = owner.saveSlotId, ["Uuid"] = uuid,
                    ["NativeId"] = item.uniqueId, ["Expected"] = expected, ["CashDone"] = false, ["CashAfter"] = owner.GetCash() };
                WriteTest(owner, samplePublication);
                sampleCandidate = null; samplePublication = null; sampleUuid = "";
                creating = false;
                return "已创建" + (nested ? "带内部件的显卡" : "普通CPU") + "；UUID=" + uuid + "；原生ID=" + item.uniqueId +
                    "；完整身份数=" + NativeItemCodec.Identities(expected).Count() + "。下一步 pce-r02-store。";
            }
            catch
            {
                sampleCreationRunning = false;
                RecoverSample();
                throw;
            }
            finally { sampleCreationRunning = false; }
        }
        private static void AddDefaultComposition(GameItem item, PlayerStore owner)
        {
            var family = WorkroomComponentTemplates.All.Single(x => x.Key == "gpu");
            var parts = new JArray();
            foreach (var kind in family.Kinds)
                for (var index = 0; index < family.DefaultCount(kind, 1); index++)
                {
                    var part = ItemSetup.CreateNew(WorkroomComponentTemplates.ItemId(WorkroomComponentTemplates.DefaultPart(family, kind, 1), false));
                    var candidate = new NativeItemCodec.Candidate(owner) { Root = part, Nodes = new List<GameItem> { part } };
                    try { part.GetUniqueID(); parts.Add(NativeItemCodec.Capture(part)); }
                    finally { NativeItemCodec.Destroy(candidate); }
                }
            item.EnableTag(NativeItemCodec.CompositionTag, false);
            item.state.GetTag(NativeItemCodec.CompositionTag).SetString(StoredJson.Encode(parts));
            item.SetValue(parts.Sum(x => (long)x["Value"]!));
        }
        private string Store()
        {
            var owner = Require(); var test = ReadTest(owner); var id = (int)test["NativeId"]!;
            if (storage.FindByNative(id) != null) throw new InvalidOperationException("同一原物已在箱内，不重复存入。");
            var item = EmporiumEntry.Instance.GetAllItems().SingleOrDefault(x => x.uniqueId == id)
                ?? throw new InvalidOperationException("未找到原测试物品，不补发。");
            var actual = NativeItemCodec.Capture(item);
            if (!NativeItemCodec.Equivalent((JObject)test["Expected"]!, actual))
                throw new InvalidOperationException("原物完整状态已改变，先核对，不存替代品。差异：" + NativeItemCodec.DescribeDifference((JObject)test["Expected"]!, actual));
            var record = inventory.StoreNative(item) ?? throw new InvalidOperationException("原物存入尚未完成，保留实际保管凭据。");
            return "原物已存箱；记录=" + record + "；现在正常保存、完全退出并重启同档，执行 pce-r02-check。";
        }
        private string Take()
        {
            var owner = Require(); var test = ReadTest(owner);
            var record = storage.FindByNative((int)test["NativeId"]!) ?? throw new InvalidOperationException("箱内无同一原物，不生成替代品。");
            if (!inventory.DeliverNative((string)record["Id"]!))
                throw new InvalidOperationException("原物取回未完成，保留实际保管凭据。");
            return "原物已取回；" + Check() + " 请再次正常保存、退出并重启同档核对。";
        }
        private string Cash(string confirmation)
        {
            var owner = Require(); var test = ReadTest(owner);
            if (confirmation != "DEBIT_ONE") throw new InvalidOperationException("原生现金测试需输入 pce-r02-cash DEBIT_ONE（只扣1元）。");
            CashReceiptInfo(test, owner.GetCash());
            if ((bool?)test["CashDone"] == true)
            {
                throw new InvalidOperationException("本档已完成单次现金测试，拒绝再次扣款。");
            }
            var before = owner.GetCash();
            cash.Commit(new FormalCashAccount(driver, owner), 1, () =>
            {
                if ((!ReferenceEquals(WorkroomDriver.Current, driver) || !driver.SaveSession.Current(owner))) throw new InvalidOperationException("扣款期间会话变化。");
            }, () =>
            {
                test["CashBefore"] = before; test["CashAfter"] = owner.GetCash(); test["CashDone"] = true;
                WriteTest(owner, test);
            });
            return "原生现金核对通过：" + before + " → " + owner.GetCash() + "（扣1元）；凭据已写入，不会再次扣款。";
        }
        private string Check()
        {
            var owner = driver.SaveSession.RequireCurrent(); if (!inventory.SessionMatches(owner)) throw new InvalidOperationException("库存尚未绑定当前正式会话。");
            var test = ReadTest(owner); var id = (int)test["NativeId"]!;
            var record = storage.FindByNative(id);
            var live = EmporiumEntry.Instance.GetAllItems().Where(x => x.uniqueId == id).ToList();
            JObject actual;
            string place;
            if (record != null && live.Count == 0 && (string?)record["Place"] == "box")
            { actual = (JObject)record["Item"]!; place = "箱内"; }
            else if (record == null && live.Count == 1 && GeneralHelper.IsItemOwned(live[0]) && live[0].unitCount == 1 && live[0].parentInventory != null)
            { actual = NativeItemCodec.Capture(live[0]); place = "玩家实际库存"; }
            else throw new InvalidOperationException("原物归属不唯一：箱记录=" + (record != null) + "；实体数=" + live.Count + "；不补发。");
            if (!NativeItemCodec.Equivalent((JObject)test["Expected"]!, actual))
                throw new InvalidOperationException("完整状态或内部身份与原记录不一致。差异：" + NativeItemCodec.DescribeDifference((JObject)test["Expected"]!, actual));
            var cashInfo = CashReceiptInfo(test, owner.GetCash());
            return "R02完整核对通过：UUID=" + test["Uuid"] + "；原生ID=" + id + "；位置=" + place +
                "；完整身份数=" + NativeItemCodec.Identities(actual).Count() + "；槽位=" + owner.saveSlotId +
                "；runID=" + owner.runID + cashInfo + "。只读，不补发。";
        }
        internal static string CashReceiptInfo(JObject test, int currentCash)
        {
            if (test["CashDone"]?.Type != JTokenType.Boolean)
                throw new InvalidOperationException("现金测试凭据的完成标记无效。");
            if (!(bool)test["CashDone"]!) return "；现金测试未执行";
            if (test["CashBefore"]?.Type != JTokenType.Integer || test["CashAfter"]?.Type != JTokenType.Integer ||
                (long)test["CashBefore"]!.Value<int>() - test["CashAfter"]!.Value<int>() != 1)
                throw new InvalidOperationException("原单次现金扣款凭据无效；保留原记录，不再次扣款。");
            // Native day-end saving can legitimately change total cash. Keep
            // the original debit evidence; never rebase it to today's balance.
            return "；当前现金=" + currentCash + "；单次扣款凭据=" + test["CashBefore"] + "→" + test["CashAfter"] + "（已记录，允许正常跨日余额变化）";
        }
        private string Status() => Reply("R02启用=" + enabled + "；工厂=" + catalog.Ready + "/" + catalog.Count +
            "；" + driver.SaveSession.Status + "；" + storage.Status + "；现金待决=" + cash.Pending +
            "；实体清理待决=" + inventory.CandidateCleanupPending + "；无逐帧业务。命令：pce-r02-create NEW_TEST_SAVE / pce-r02-nested NEW_TEST_SAVE / pce-r02-store / pce-r02-take / pce-r02-cash DEBIT_ONE / pce-r02-check。");
        private string Run(Func<string> operation)
        { try { return Reply(operation()); } catch (Exception ex) { return Reply("R02停止：" + ex.GetType().Name + "：" + ex.Message); } }
        private sealed class FormalCashAccount : IDiagnosticCashAccount
        {
            private readonly WorkroomDriver driver;
            private readonly PlayerStore owner;
            private readonly IntPtr token;
            internal FormalCashAccount(WorkroomDriver driver, PlayerStore owner) { this.driver = driver; this.owner = owner; token = new IntPtr(RuntimeHelpers.GetHashCode(owner)); }
            public DiagnosticCashSession Session => new DiagnosticCashSession(token, owner.runID, owner.saveSlotId);
            public bool IsCurrent(DiagnosticCashSession value) => ReferenceEquals(WorkroomDriver.Current, driver) && driver.SaveSession.Current(owner) && value.Matches(token, owner.runID, owner.saveSlotId);
            public int GetCash() => owner.GetCash();
            public void Pay(int amount) => owner.PayMoney(amount, false);
            public void Refund(int amount) => owner.ModCash(amount, false);
        }
}
#endif
