// Copyright © 2026 阿铭。复用须先取得作者书面许可，详见项目根目录COPYRIGHT.md。
#if FORMAL_DIAGNOSTICS
using System;
using PCExpansion.FormalR02;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine.SceneManagement;

namespace PCExpansion
{
    internal sealed partial class NativeAcceptanceCommands
    {
        private const string AutoKey = "pcexpansion:r02.auto.v1";
        private bool autoRunning;
        internal static string[] AutoRequiredCases => new[] { "initial_full_state", "duplicate_store", "take_original", "duplicate_take", "store_for_reload", "final_box_state", "unrelated_state_unchanged" };
        private static string BuildIdentity => typeof(NativeAcceptanceCommands).Module.ModuleVersionId.ToString("D");
        private string AutoCheck(string confirmation)
        {
            if (confirmation != "NEW_TEST_SAVE")
                throw new InvalidOperationException("自动验收仅用于专用测试档：pce-r02-auto NEW_TEST_SAVE。");
            if (autoRunning) throw new InvalidOperationException("自动验收仍在执行；保留现场。");
            var owner = Require();
            if (owner.modData.ContainsKey(AutoKey)) return AutoStatus();
            var hasSample = owner.modData.ContainsKey(TestKey);
            if (!hasSample && (!ReferenceEquals(owner, freshStore) || SceneManager.GetActiveScene().handle != freshScene))
                throw new InvalidOperationException("读档中没有R02样本；不会创建或补发。新档首次运行才可自动创建。");
            var report = new JObject
            {
                ["Schema"] = "pcexpansion.acceptance/v2", ["Stage"] = "R02", ["EvidenceKind"] = "NativeGame",
                ["Version"] = 2, ["Attempt"] = Guid.NewGuid().ToString("D"), ["State"] = "Running",
                ["Run"] = owner.runID, ["Slot"] = owner.saveSlotId, ["Build"] = BuildIdentity,
                ["NativeTarget"] = NativeItemCodec.NativeTarget, ["StartedInstance"] = InstanceIdentity(),
                ["ReloadEvidence"] = "ModInstanceOnly", ["ColdRestart"] = "UserRequired",
                ["StartedUtc"] = DateTime.UtcNow.ToString("O"), ["Step"] = "initial",
                ["Results"] = new JArray(),
                ["Limits"] = new JArray("运行实例GUID只证明Mod实例变化，不能证明完整退出游戏后的冷重启；该项须用户另验。", "本命令只验证正式库存入口的正常存取；空间不足及销毁异常由托管Placement专项覆盖，真实满库存仍须人工查看。",
                    "本轮不开始新的现金测试；无历史扣款凭据时该项跳过。",
                    "贴图及旋转仍须人工查看；无标记/低代际等拒读边界不在本批次改档制造。")
            };
            autoRunning = true;
            try
            {
                SaveAuto(owner, report); // Publish Running before any item operation.
                if (!hasSample) AutoStep(owner, report, "create_nested", () => Create("NEW_TEST_SAVE", true));
                var test = ReadTest(owner);
                var unrelated = AutoUnrelatedState(owner, (int)test["NativeId"]!);
                report["Uuid"] = test["Uuid"]!.DeepClone(); report["NativeId"] = test["NativeId"]!.DeepClone();
                report["Identities"] = new JArray(NativeItemCodec.Identities((JObject)test["Expected"]!).OrderBy(x => x));
                AutoStep(owner, report, "initial_full_state", Check);

                var fresh = ReferenceEquals(owner, freshStore) && SceneManager.GetActiveScene().handle == freshScene;
                AutoStep(owner, report, fresh ? "duplicate_create_receipt" : "read_session_create_refused", () =>
                {
                    var before = owner.modData[TestKey]; var cashBefore = owner.GetCash();
                    ExpectAutoRefusal(() => Create("NEW_TEST_SAVE", true), fresh
                        ? "本档已有创建凭据或尝试，不再生成。"
                        : "只允许本进程明确新建的测试档创建；读档只可核对/取回。");
                    AutoAssert(owner.modData[TestKey] == before && owner.GetCash() == cashBefore, "创建拒绝后凭据或现金变化。");
                    return Check();
                });
                if ((bool)test["CashDone"]!)
                    AutoStep(owner, report, "duplicate_cash", () =>
                    {
                        var before = owner.GetCash(); var receipt = owner.modData[TestKey];
                        ExpectAutoRefusal(() => Cash("DEBIT_ONE"), "本档已完成单次现金测试，拒绝再次扣款。");
                        AutoAssert(owner.GetCash() == before && owner.modData[TestKey] == receipt, "重复扣款检查改变了余额或凭据。");
                        return "余额保持=" + before + "；" + Check();
                    });
                else ((JArray)report["Results"]!).Add(new JObject { ["Case"] = "duplicate_cash", ["Status"] = "Skipped", ["Detail"] = "该样本无现金测试凭据，没有扣款。" });

                var id = (int)test["NativeId"]!;
                if (storage.FindByNative(id) == null) AutoStep(owner, report, "store_original", Store);
                AutoStep(owner, report, "duplicate_store", () =>
                {
                    var before = storage.Revision;
                    ExpectAutoRefusal(() => Store(), "同一原物已在箱内，不重复存入。");
                    AutoAssert(before == storage.Revision, "重复存入改变了箱记录。");
                    return Check();
                });
                AutoStep(owner, report, "take_original", Take);
                AutoStep(owner, report, "duplicate_take", () =>
                {
                    var before = storage.Revision; var money = owner.GetCash();
                    ExpectAutoRefusal(() => Take(), "箱内无同一原物，不生成替代品。");
                    AutoAssert(before == storage.Revision && owner.GetCash() == money, "重复取回改变记录或现金。");
                    return Check();
                });
                AutoStep(owner, report, "store_for_reload", Store);
                AutoStep(owner, report, "final_box_state", Check);
                AutoStep(owner, report, "unrelated_state_unchanged", () =>
                {
                    AutoAssert(JToken.DeepEquals(unrelated, AutoUnrelatedState(owner, id)), "非测试库存或其他Mod数据在批次中发生变化；保留差异现场。");
                    return "非测试库存身份/数量/位置/价值及其他Mod数据摘要保持；此项不代表任意原生隐藏字段全量审计。";
                });
                AutoAssert(!inventory.Pending && !cash.Pending, "批次结束仍有未决状态。");
                report["BoxRecord"] = storage.FindByNative(id)!["Id"]!.DeepClone();
                report["State"] = "AwaitingReload"; report["Step"] = "save_and_reload_instance";
                SaveAuto(owner, report); LogAuto(report);
                return "自动批次通过；原物已留箱。请正常跨日保存，完全退出并重启同一档；届时自动核对并输出报告，不必逐条输入命令。";
            }
            catch (Exception ex)
            {
                report["State"] = "Failed"; report["Error"] = ex.GetType().Name + ": " + ex.Message;
                SaveAuto(owner, report); LogAuto(report);
                throw;
            }
            finally { autoRunning = false; }
        }

        private void AutoStep(PlayerStore owner, JObject report, string name, Func<string> operation)
        {
            report["Step"] = name; SaveAuto(owner, report);
            var detail = operation();
            ((JArray)report["Results"]!).Add(new JObject { ["Case"] = name, ["Status"] = "Passed", ["Detail"] = detail });
            SaveAuto(owner, report);
            Log("[AUTO] 通过 " + name + "：" + detail);
        }
        private JObject AutoUnrelatedState(PlayerStore owner, int sampleId)
        {
            var box = storage.ManagedSnapshot();
            foreach (var record in ((JArray)box["Items"]!).OfType<JObject>().Where(x =>
                NativeItemCodec.Identities((JObject)x["Item"]!).Contains(sampleId)).ToArray()) record.Remove();
            return new JObject
            {
                ["OtherStorage"] = box,
                ["Items"] = new JArray(EmporiumEntry.Instance.GetAllItems().Where(x => x.uniqueId != sampleId)
                    .OrderBy(x => x.uniqueId).ThenBy(x => x.identifier, StringComparer.Ordinal).Select(x => new JObject
                    {
                        ["Id"] = x.uniqueId, ["Type"] = x.identifier, ["Count"] = x.unitCount, ["Value"] = x.unitValue,
                        ["Parent"] = x.parentInventory == null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(x.parentInventory),
                        ["Shape"] = AutoShape(x.modifiedShape ?? x.shape)
                    })),
                ["ModData"] = JObject.FromObject(owner.modData.Where(x => x.Key != AutoKey && x.Key != TestKey && x.Key != FormalStorage.Key)
                    .OrderBy(x => x.Key, StringComparer.Ordinal).ToDictionary(x => x.Key, x => x.Value))
            };
        }
        internal static JObject AutoShape(GridShape shape)
        {
            // GridShapeBuilder.shape returns itself; never serialize the native object graph.
            var width = shape.globalWidth; var height = shape.globalHeight;
            var cells = new byte[checked(width * height)];
            for (var y = 0; y < height; y++) for (var x = 0; x < width; x++)
                cells[y * width + x] = shape.Get(x + shape.minX, y + shape.minY);
            return new JObject
            {
                ["X"] = shape.minX, ["Y"] = shape.minY, ["Width"] = width, ["Height"] = height,
                ["Orientation"] = shape.orientation, ["Flipped"] = shape.flipped, ["Cells"] = Convert.ToBase64String(cells)
            };
        }
        internal static void ExpectAutoRefusal(Action operation, string expected)
        {
            try { operation(); }
            catch (InvalidOperationException ex) when (ex.Message == expected) { return; }
            throw new InvalidOperationException("预期拒绝没有发生：" + expected);
        }
        private static void AutoAssert(bool condition, string message)
        { if (!condition) throw new InvalidOperationException(message); }
        private void SaveAuto(PlayerStore owner, JObject report)
        {
            if ((!ReferenceEquals(WorkroomDriver.Current, driver) || !driver.SaveSession.Current(owner)) || (string?)report["Run"] != owner.runID || (int?)report["Slot"] != owner.saveSlotId)
                throw new InvalidOperationException("自检报告会话已变化，停止写入。");
            report["UpdatedUtc"] = DateTime.UtcNow.ToString("O");
            var raw = report.ToString(Formatting.None); owner.modData[AutoKey] = raw;
            if (owner.modData[AutoKey] != raw) throw new InvalidOperationException("自检报告未确认回读。");
        }
        internal static void ValidateAutoReport(JObject report, string run, int slot, string build)
        {
            if ((string?)report["Schema"] != "pcexpansion.acceptance/v2" || (string?)report["Stage"] != "R02" ||
                (string?)report["EvidenceKind"] != "NativeGame" || (string?)report["ReloadEvidence"] != "ModInstanceOnly" ||
                (string?)report["ColdRestart"] != "UserRequired" || (int?)report["Version"] != 2 || !Guid.TryParse((string?)report["Attempt"], out _) ||
                (string?)report["Run"] != run || (int?)report["Slot"] != slot ||
                (string?)report["NativeTarget"] != NativeItemCodec.NativeTarget || (string?)report["Build"] != build ||
                !Guid.TryParse((string?)report["StartedInstance"], out _) || report["Results"] is not JArray ||
                (string?)report["State"] is not ("Running" or "Failed" or "AwaitingReload" or "Complete"))
                throw new InvalidOperationException("自检报告格式、会话或构建不匹配；原文保留，不自动续跑。");
            var results = ((JArray)report["Results"]!).OfType<JObject>().ToArray();
            if (results.Length != ((JArray)report["Results"]!).Count ||
                results.Any(x => string.IsNullOrEmpty((string?)x["Case"]) || (string?)x["Status"] is not ("Passed" or "Skipped")) ||
                results.Select(x => (string)x["Case"]!).Distinct(StringComparer.Ordinal).Count() != results.Length)
                throw new InvalidOperationException("自检步骤结果无效或重复；原文保留。");
            if ((string?)report["State"] is "AwaitingReload" or "Complete")
            {
                var passed = results.Where(x => (string?)x["Status"] == "Passed").Select(x => (string)x["Case"]!).ToArray();
                if (!Guid.TryParse((string?)report["Uuid"], out _) || report["NativeId"]?.Type != JTokenType.Integer ||
                    !Guid.TryParse((string?)report["BoxRecord"], out _) || report["Identities"] is not JArray identities || identities.Count == 0 ||
                    identities.Any(x => x.Type != JTokenType.Integer) || identities.Values<int>().Distinct().Count() != identities.Count ||
                    !identities.Values<int>().Contains((int)report["NativeId"]!) ||
                    AutoRequiredCases.Any(x => !passed.Contains(x)) ||
                    !(passed.Contains("duplicate_create_receipt") ^ passed.Contains("read_session_create_refused")) ||
                    results.Count(x => (string?)x["Case"] == "duplicate_cash") != 1 ||
                    ((string?)report["State"] == "Complete" && (!passed.Contains("new_instance_box_reload") ||
                        !IsDifferentInstance((string?)report["StartedInstance"], (string?)report["VerifiedInstance"]))))
                    throw new InvalidOperationException("自检完成凭据缺少必要步骤或唯一身份；原文保留。");
            }
        }
        internal static bool AutoNeedsReloadCheck(JObject report, string instance)
            => (string?)report["State"] == "AwaitingReload" && IsDifferentInstance((string?)report["StartedInstance"], instance);

        private void AutoLoaded(PlayerStore owner)
        {
            var report = StoredJson.ParseObject(owner.modData[AutoKey]);
            ValidateAutoReport(report, owner.runID, owner.saveSlotId, BuildIdentity);
            if (!AutoNeedsReloadCheck(report, InstanceIdentity()))
            {
                Log(Check());
                Log("[AUTO] " + AutoSummary(report));
                return; // Never rerun mutations, a failed batch, or a same-instance load.
            }
            try
            {
                var test = ReadTest(owner);
                AutoAssert((string?)report["Uuid"] == (string?)test["Uuid"] && (int?)report["NativeId"] == (int?)test["NativeId"] &&
                    JToken.DeepEquals(report["Identities"], new JArray(NativeItemCodec.Identities((JObject)test["Expected"]!).OrderBy(x => x))),
                    "实例重载后的样本身份与自检报告不符。");
                AutoAssert((string?)storage.FindByNative((int)test["NativeId"]!)?["Id"] == (string?)report["BoxRecord"] && report["BoxRecord"]?.Type == JTokenType.String,
                    "实例重载后的箱内记录与自检检查点不符。");
                AutoAssert(!inventory.Pending && !cash.Pending, "读档后仍有未决事务。");
                var detail = Check(); // Read only: no Recover, Take, Create or Cash.
                ((JArray)report["Results"]!).Add(new JObject { ["Case"] = "new_instance_box_reload", ["Status"] = "Passed", ["Detail"] = detail });
                report["State"] = "Complete"; report["VerifiedInstance"] = InstanceIdentity();
                report["CompletedUtc"] = DateTime.UtcNow.ToString("O");
            }
            catch (Exception ex) { report["State"] = "Failed"; report["Error"] = ex.GetType().Name + ": " + ex.Message; }
            SaveAuto(owner, report); LogAuto(report);
            Log("[AUTO] " + AutoSummary(report));
        }
        private string AutoStatus()
        {
            var owner = driver.SaveSession.RequireCurrent();
            if (!owner.modData.TryGetValue(AutoKey, out var raw)) return "本档尚未启动自动验收。";
            var report = StoredJson.ParseObject(raw);
            ValidateAutoReport(report, owner.runID, owner.saveSlotId, BuildIdentity);
            LogAuto(report); return AutoSummary(report);
        }
        private static string AutoSummary(JObject report)
        {
            var state = (string?)report["State"];
            return "自检=" + state + "；通过=" + ((JArray)report["Results"]!).Count(x => (string?)x["Status"] == "Passed") +
                "；跳过=" + ((JArray)report["Results"]!).Count(x => (string?)x["Status"] == "Skipped") + "；" +
                (state == "Complete" ? "历史业务及另一Mod实例读回通过；不证明冷重启，完整退出游戏重启须用户另验。" :
                 state == "AwaitingReload" ? "请正常跨日保存、完全退出并重启同档；同一Mod实例读档不算实例读回完成；冷重启另须用户验证。" :
                 "批次中断/失败，保留现场和报告，不自动重试。步骤=" + report["Step"] + "；" + report["Error"]);
        }
        private void LogAuto(JObject report) => Log("[AUTO-REPORT] " + report.ToString(Formatting.None));
    }
}
#endif
