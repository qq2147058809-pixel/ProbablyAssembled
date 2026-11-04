// Copyright © 2026 阿铭。复用须先取得作者书面许可，详见项目根目录COPYRIGHT.md。
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace PCExpansion;

// One Driver owns admission. Native hook call domains hold temporary references,
// never a second admitted session or a replacement custody owner.
internal sealed class NativeSaveRuntime
{
    private const string GenerationMetadataKey = "pcexpansion.save-generation";
    private const string GenerationMetadataCurrent = "2.6";
    private const string NativeTargetKey = "pcexpansion.formal.native-target";
    private readonly WorkroomDriver driver;
    private readonly Func<bool> transactionsReady;
    private readonly NativeLiveItems liveItems;
    internal NativeSaveRuntime(WorkroomDriver driver, Func<bool> transactionsReady)
    {
        this.driver = driver;
        this.transactionsReady = transactionsReady ?? throw new ArgumentNullException(nameof(transactionsReady));
        liveItems = new NativeLiveItems(this);
    }
    internal bool Enabled { get; private set; }
    internal bool OwnsDriver => ReferenceEquals(WorkroomDriver.Current, driver);
    internal string Status => !Enabled ? "保存门禁未启用" :
        transitionPending ? "已停止新业务，正在切换场景" :
        pendingNew ? "等待新档首次保存" : restoring ? "正在恢复已预检存档" :
        owner != null && Current(owner) ? "保存事务校验有效；槽位=" + slot + "；runID=" + run : "无已验证会话";

    private PlayerStore? owner;
    private string? run, expectedRun;
    private int slot, expectedSlot;
    private bool pendingNew, initialSave, initialWriteCompleted, restoring, earlyChecked, lateChecked, transitionPending;
    private long retirementVersion;
    private SaveAttempt? writing;
    private LoadAttempt? loading;
    private bool admittingSession;
    private int transitionDepth;
    private MethodBase? transitionMethod;

    internal sealed class SaveAttempt
    {
        internal readonly NativeSaveRuntime Runtime;
        internal readonly PlayerStore Store;
        internal readonly int Slot;
        internal string? History;
        internal long StorageRevision = -1;
        internal bool StoragePrepared;
        internal SaveAttempt(NativeSaveRuntime runtime, PlayerStore store)
        { Runtime = runtime; Store = store; Slot = store.saveSlotId; }
    }
    internal sealed class SaveRefusedException : Exception
    {
        internal SaveRefusedException() : base("当前会话或物品事务未通过最终保存校验。") { }
    }
    internal sealed class LoadRefusedException : Exception
    {
        internal LoadRefusedException(string message) : base(message) { }
    }
    internal sealed class LoadAttempt
    {
        internal readonly NativeSaveRuntime Runtime;
        internal readonly PlayerStore Store;
        internal readonly string? NativeRun, AdmittedRun;
        internal readonly int NativeSlot, AdmittedSlot;
        internal readonly PlayerStore? AdmittedOwner;
        internal readonly bool WasAdmitted;
        internal readonly long RetirementVersion;
        internal readonly object? StorageIdentity;
        internal bool RetirementStarted, Retired, MutationStarted;
        internal LoadAttempt(NativeSaveRuntime runtime, PlayerStore store)
        {
            Runtime = runtime;
            Store = store; NativeRun = store.runID; NativeSlot = store.saveSlotId;
            AdmittedOwner = runtime.owner; AdmittedRun = runtime.run; AdmittedSlot = runtime.slot;
            WasAdmitted = runtime.owner != null && !runtime.pendingNew && !runtime.restoring && runtime.Matches(runtime.owner);
            RetirementVersion = runtime.retirementVersion;
            StorageIdentity = runtime.driver.Storage.Writer;
        }
        internal bool NativeUnchanged => Runtime.OwnsDriver && IsNativeCurrent(Store) && Store.runID == NativeRun && Store.saveSlotId == NativeSlot &&
            ReferenceEquals(StorageIdentity, Runtime.driver.Storage.Writer);
        internal bool CanRestore => WasAdmitted && ReferenceEquals(Store, AdmittedOwner) && NativeUnchanged;
    }
    internal sealed class TransitionAttempt
    {
        internal readonly NativeSaveRuntime Runtime;
        internal readonly LoadAttempt? Previous;
        internal readonly MethodBase? Caller;
        internal TransitionAttempt(NativeSaveRuntime runtime, LoadAttempt? previous)
        { Runtime = runtime; Previous = previous; Caller = runtime.transitionMethod; }
    }

    internal void Activate()
    {
        NativeSaveHooks.ValidateBindings();
        ClearSession();
        Enabled = true;
        Report("正式版保存事务校验已启用；加载不要求Mod代际或专属标记，已有标记保持原文。");
    }
    internal void Deactivate()
    {
        Enabled = false;
        ClearSession();
    }
    internal void Report(string message) => Core.Log?.Msg("[PCExpansion] " + message);
    private static bool IsNativeCurrent(PlayerStore store) => PlayerStore.IsInstanceExist() && ReferenceEquals(PlayerStore.Instance, store);
    private bool Matches(PlayerStore store) => OwnsDriver && ReferenceEquals(owner, store) && IsNativeCurrent(store) &&
        !string.IsNullOrEmpty(run) && store.runID == run && store.saveSlotId == slot;
    internal bool Current(PlayerStore store) => Enabled && !transitionPending && !restoring && (!pendingNew || initialSave) && Matches(store);
    internal PlayerStore RequireCurrent()
    {
        if (owner == null || !Current(owner)) throw new InvalidOperationException("没有通过身份校验的真实存档会话。");
        return owner;
    }
    private bool PrepareSessionSave()
    {
        if (!driver.Storage.Bound) return true;
        var ready = driver.BeforeServerRoomSave();
        ready &= driver.BeforeWorldSave();
        return ready && driver.Storage.BeforeSave();
    }
    private static bool AuditedTransitionEdge(MethodBase caller, MethodBase callee) =>
        caller.DeclaringType == typeof(GameOverUIManager) && caller.Name == "GoToMainMenu" &&
            callee.DeclaringType == typeof(EscapeUIManager) && callee.Name == "OnMainMenu" ||
        (caller.DeclaringType == typeof(LoadGameUI) || caller.DeclaringType == typeof(SaveSlotElement)) &&
            caller.Name == "LoadSlot" && callee.DeclaringType == typeof(MainMenuUIController) && callee.Name == "StartNewGameClick";

    internal void DisableSession(Action release)
    {
        if (admittingSession) throw new InvalidOperationException("会话准入或退役仍在执行，不能重入禁用。");
        using var call = NativeSaveHooks.Enter(this);
        var wasSealed = transitionPending;
        admittingSession = true;
        if (owner != null && !restoring && Matches(owner)) transitionPending = false;
        try
        {
            if (!transactionsReady()) throw new InvalidOperationException("保管尚未完成，本次内部退役未开始；保留原凭据。");
#if FORMAL_WORKROOM
            if (owner != null && !driver.BeforeSessionChange(owner, "OnDisable"))
                throw new InvalidOperationException("工作间交接尚未完成，本次内部退役未开始。");
#endif
            release();
        }
        finally { if (Enabled) transitionPending = wasSealed; admittingSession = false; }
    }

    private void ClearSession()
    {
        owner = null; run = expectedRun = null;
        slot = expectedSlot = 0;
        pendingNew = initialSave = initialWriteCompleted = restoring = earlyChecked = lateChecked = transitionPending = false;
    }

    private void BeginNew(PlayerStore store)
    {
        ClearSession();
        owner = store; pendingNew = true;
#if FORMAL_R04
        driver.StartingGifts.BeginNew(store);
#endif
        if (store.modData == null) return;
        var keys = store.modData.Keys.Where(key => key.StartsWith("pcrepair.", StringComparison.Ordinal) ||
            key.StartsWith("pcexpansion.", StringComparison.Ordinal) || key.StartsWith("pcexpansion:", StringComparison.Ordinal)).ToArray();
        foreach (var key in keys) store.modData.Remove(key);
    }

    private bool ReadyToWrite(PlayerStore store) => Current(store) && transactionsReady() &&
        writing != null && writing.StoragePrepared && writing.StorageRevision == driver.Storage.Writer.Revision &&
        writing.StorageRevision == driver.Storage.Writer.PreparedSaveRevision;

    internal void BeforeRotation(PlayerStore store)
    {
        if (Enabled && (writing == null || !ReferenceEquals(writing.Store, store) || !ReadyToWrite(store)))
            throw new SaveRefusedException();
    }

    private bool Refuse(string message) { Report(message); return false; }

    private void RejectLoad(string message) { Report(message); throw new LoadRefusedException(message); }

    internal void MarkLoadMutation() { if (Enabled && loading != null) loading.MutationStarted = true; }

    internal void RememberRotation(string? history) { if (Enabled && writing != null) writing.History = history; }

    internal bool BeginTransition(MethodBase __originalMethod, out TransitionAttempt? __state)
    {
        __state = null;
        if (!Enabled) return true;
        if (admittingSession) return Refuse("会话准入或退役执行中，已阻止重入场景请求。");
        // GameOver -> Escape and LoadSlot -> StartNewGameClick are one
        // synchronous native request, not separate departure attempts.
        if (transitionDepth != 0)
        {
            if (transitionMethod == null || !AuditedTransitionEdge(transitionMethod, __originalMethod))
                return Refuse("场景请求回调中发生另一请求，已阻止重入。");
            __state = new TransitionAttempt(this, null); transitionMethod = __originalMethod; transitionDepth++; return true;
        }
        if (transitionPending) return Refuse("已有场景切换请求，不能同时开启另一请求。");
        // Run before request fields, game-over UI hiding, transition latches or coroutines mutate.
        admittingSession = true;
        try
        {
            if (writing != null || !transactionsReady()) return Refuse("物品或现金事务尚未完成，已阻止切档或返回菜单。");
#if FORMAL_WORKROOM
            if (owner != null && !driver.BeforeSessionChange(owner, __originalMethod.Name))
                return Refuse("工作间仍有交接或界面创建，已阻止切档或返回菜单。");
#endif
        }
        finally { admittingSession = false; }
        __state = new TransitionAttempt(this, owner == null ? null : new LoadAttempt(this, owner));
        // No admitted owner exists in the main menu, so there is no old
        // business to seal across its asynchronous black-screen sequence.
        transitionPending = owner != null;
        transitionDepth++;
        transitionMethod = __originalMethod;
        // Returning to the menu can wait one second for analytics. RequireCurrent closes
        // new business during that wait. Requesting a slot does not yet retire its old UI.
        return true;
    }

    internal Exception? EndTransition(Exception? __exception, TransitionAttempt? __state)
    {
        if (__state == null) return __exception;
        transitionDepth--;
        transitionMethod = __state.Caller;
        var previous = __state.Previous;
        if (__exception != null && previous != null && previous.RetirementVersion == retirementVersion &&
            ReferenceEquals(owner, previous.AdmittedOwner) && previous.CanRestore)
            transitionPending = false;
        return __exception;
    }

    internal void CheckPreload(PlayerStore __result)
    {
        if (!Enabled) return;
        var request = NewGameData.Instance;
        if (request == null || request.saveSlot == -1) return;
        if (__result == null || string.IsNullOrEmpty(__result.runID) || __result.saveSlotId != request.saveSlot)
            RejectLoad("拒绝载入：存档封套槽位或会话无效；原档保持。");
    }

    internal bool BeginSession(PlayerStore __instance, MethodBase __originalMethod, out LoadAttempt? __state)
    {
        __state = null;
        if (!Enabled) return true;
        if (admittingSession) return Refuse("会话准入或退役执行中，已阻止重入加载。");
        __state = new LoadAttempt(this, __instance);
        admittingSession = true;
        // No frame/input dispatch occurs during this synchronous preparation.
        // Keep all real native custody checks on their original admitted owner.
        if (__state.CanRestore) transitionPending = false;
        if (!IsNativeCurrent(__instance) || writing != null || !transactionsReady())
            return Refuse("当前物品或现金事务尚未完成，已阻止切换存档。");
        PlayerStore? saved = null;
        if (__originalMethod.Name == "StartNewGame")
        {
            if (NewGameData.Instance == null || NewGameData.Instance.saveSlot != -1)
                return Refuse("没有原生新档请求，不能为已有槽位改写代际标记。");
        }
        else
        {
            // PreLoadStore reads only the envelope and its Postfix verifies the requested slot.
            // Do not clear a valid previous session until this read has succeeded.
            saved = PlayerStore.PreLoadStore();
            if (saved == null) return Refuse("未取得待载入的存档封套，已停止加载。");
        }
#if FORMAL_WORKROOM
        if (!driver.BeforeSessionChange(__instance, __originalMethod.Name))
            return Refuse("工作间仍有交接或界面创建，已停止加载。");
#endif
        __state.RetirementStarted = true;
        retirementVersion++;
#if FORMAL_WORKROOM
        driver.SessionLeaving();
#endif
        __state.Retired = true;
        transitionPending = true;
        loading = __state;
        if (__originalMethod.Name == "StartNewGame")
        {
            __state.MutationStarted = true;
            BeginNew(__instance);
        }
        else
        {
            // SessionLeaving already retired the original Driver-owned gift window.
            ClearSession();
            owner = __instance; expectedRun = saved!.runID; expectedSlot = saved.saveSlotId;
            restoring = true;
        }
        return true;
    }

    internal Exception? EndSession(Exception? __exception, LoadAttempt? __state, MethodBase __originalMethod)
    {
        if (__state == null) return __exception;
        try
        {
            if (!__state.RetirementStarted)
            {
                // Preload refusal/exception has not touched the old runtime or native data.
                if (__state.CanRestore && ReferenceEquals(owner, __state.AdmittedOwner)) transitionPending = false;
            }
            else if (__exception != null || (__originalMethod.Name == "LoadGame" && !lateChecked))
            {
                if (__state.Retired && !__state.MutationStarted && __state.CanRestore)
                {
                    ClearSession();
                    owner = __state.AdmittedOwner; run = __state.AdmittedRun; slot = __state.AdmittedSlot;
#if FORMAL_WORKROOM
                    driver.SessionReady(owner!);
#endif
                }
                else if (__state.MutationStarted) ClearSession();
                else transitionPending = true;
                // A failed retirement keeps its original owners and sealed gate for explicit cleanup.
            }
            return __exception;
        }
        catch (Exception recovery)
        {
            transitionPending = true;
            return __exception == null ? recovery : new AggregateException(__exception, recovery);
        }
        finally
        {
            if (ReferenceEquals(loading, __state)) loading = null;
            admittingSession = false;
        }
    }

    internal void BeginMenuReset(PlayerStore __instance, out bool __state)
    {
        __state = false;
        if (!Enabled || !transitionPending || loading != null || !IsNativeCurrent(__instance)) return;
        if (admittingSession) RejectLoad("会话退役执行中，不能重入返回菜单。");
        admittingSession = __state = true;
        if (owner != null && !restoring && Matches(owner)) transitionPending = false;
        if (!transactionsReady()) RejectLoad("返回菜单前原保管尚未完成；已停止原生重置。");
#if FORMAL_WORKROOM
        if (!driver.BeforeSessionChange(__instance, "ReturnToMenu")) RejectLoad("工作间交接尚未完成；已停止原生重置。");
#endif
        retirementVersion++;
#if FORMAL_WORKROOM
        driver.SessionLeaving();
#endif
        ClearSession(); transitionPending = true;
    }

    internal Exception? EndMenuReset(Exception? __exception, bool __state)
    {
        if (__state) { transitionPending = __exception != null; admittingSession = false; }
        return __exception;
    }

    internal bool BeginInitialSave(PlayerStore __instance, out bool __state)
    {
        __state = false;
        if (!Enabled) return true;
        if (!pendingNew || initialSave || !ReferenceEquals(owner, __instance) || !IsNativeCurrent(__instance))
            return Refuse("首次保存缺少本次新档授权或仍有未决事务，已停止写入。");
#if FORMAL_R04
        driver.StartingGifts.HandleNewGame();
#endif
        if (!transactionsReady()) return Refuse("首次保存仍有未决事务，已停止写入。");
        if (run != null)
        {
            // A prior native attempt already allocated this new-run identity.
            // Retry its write without allocating another slot/run or awarding gifts again.
            if (!Matches(__instance)) return Refuse("首次保存重试的会话或槽位已变化，已停止写入。");
            initialWriteCompleted = false;
            initialSave = __state = true;
            __instance.SaveGame();
            return false;
        }
#if FORMAL_R04
        driver.StartingGifts.PrepareInitialSave(__instance);
#endif
        initialWriteCompleted = false;
        initialSave = __state = true;
        return true;
    }

    internal Exception? EndInitialSave(Exception? __exception, bool __state, PlayerStore __instance)
    {
        if (__state)
        {
            initialSave = false;
            if (__exception != null || !Matches(__instance)) ClearSession();
            else if (!initialWriteCompleted)
            {
                pendingNew = true;
                Report("首次保存未完成，当前新档尚未开放；请重试首次保存。");
            }
            else
            {
                pendingNew = false;
#if FORMAL_WORKROOM
                driver.SessionReady(__instance);
#endif
            }
        }
        return __exception;
    }

    internal void LoadEarly()
    {
        if (!Enabled) return;
        if (!restoring || owner == null || !IsNativeCurrent(owner) || owner.runID != expectedRun ||
            owner.saveSlotId != expectedSlot)
        { ClearSession(); RejectLoad("预检后的存档封套已变化，已停止物品恢复。"); }
        run = expectedRun; slot = expectedSlot; earlyChecked = true;
    }

    internal void LoadLate()
    {
        if (!Enabled) return;
        if (!restoring || !earlyChecked || owner == null || !Matches(owner))
        { ClearSession(); RejectLoad("物品恢复结束时会话校验失败，未开放当前存档。"); }
        try
        {
            if (!liveItems.Restore(owner!) || !Matches(owner!)) throw new InvalidOperationException("完整状态侧车未确认恢复。");
        }
        catch (Exception ex)
        { ClearSession(); Report("完整状态恢复失败，未开放当前存档：" + ex.Message); throw; }
        restoring = false; lateChecked = true;
    }

    internal void BeginDecode(PlayerStore __instance, out IDisposable? __state)
    {
        __state = null;
        if (!Enabled) return;
        if ((!earlyChecked && restoring) || !Matches(__instance))
        { ClearSession(); RejectLoad("物品解码前会话/槽位/存档代际不符，已停止加载。"); }
        __state = PCExpansion.ItemSetup.EnterRehydration();
    }

    internal Exception? EndDecode(Exception? __exception, IDisposable? __state)
    {
        __state?.Dispose();
        if (__state != null && __exception != null) ClearSession();
        return __exception;
    }

    internal bool BeginSave(PlayerStore __instance, out SaveAttempt? __state)
    {
        __state = null;
        if (!Enabled) return true;
        if (writing != null || admittingSession && !initialSave || !transactionsReady()) return Refuse("物品或现金事务尚未完成，已阻止保存。");
        if (pendingNew && initialSave && ReferenceEquals(owner, __instance) && IsNativeCurrent(__instance) && run == null && !string.IsNullOrEmpty(__instance.runID))
        {
#if FORMAL_R04
            driver.StartingGifts.BindInitialSave(__instance);
#endif
            __instance.modData ??= new Dictionary<string, string>();
            __instance.modData[GenerationMetadataKey] = GenerationMetadataCurrent;
            __instance.modData[NativeTargetKey] = NativeItemCodec.NativeTarget;
            run = __instance.runID; slot = __instance.saveSlotId;
        }
        if (!Current(__instance)) return Refuse("当前保存不属于已验证的会话和槽位，已阻止覆盖。");
        if (!PrepareSessionSave()) return Refuse("区域或工作间保存准备未完成，已停止保存。");
        writing = __state = new SaveAttempt(this, __instance);
        try
        {
            if (!liveItems.Publish(__instance) || !Matches(__instance)) throw new InvalidOperationException("完整状态侧车未确认发布。");
        }
        catch (Exception ex)
        { ClearSession(); Report("完整状态捕获失败，已停止保存：" + ex.Message); throw; }
#if FORMAL_WORKROOM
        try
        {
            if (!driver.Storage.Writer.PrepareSave()) return Refuse("储物状态未能编码，已停止保存。");
            __state.StorageRevision = driver.Storage.Writer.Revision;
            __state.StoragePrepared = __state.StorageRevision == driver.Storage.Writer.PreparedSaveRevision;
            if (!__state.StoragePrepared) return Refuse("储物编码期间版本变化，已停止保存。");
        }
        catch (Exception ex) { return Refuse("储物状态编码失败，保留内存状态供重试：" + ex.Message); }
#endif
        return true;
    }

    internal Exception? EndSave(Exception? __exception, SaveAttempt? __state)
    {
        if (__state == null) return __exception;
        try
        {
            if (__exception is SaveRefusedException)
            {
                if (!string.IsNullOrEmpty(__state.History))
                {
                    SaveFiles.RestoreFromHistory(__state.Slot, __state.History);
                    if (!ES3.FileExists(SaveFiles.Slot(__state.Slot)))
                        return new InvalidOperationException("保存已拒绝，但原生历史恢复未确认主档存在，请保留日志与历史存档。", __exception);
                }
                Report(string.IsNullOrEmpty(__state.History) ? "最终保存校验拒绝写入；原生保存流程已停止。" :
                    "最终保存校验拒绝写入；原生保存流程已停止，已轮转的主档已恢复。");
                return null;
            }
            return __exception;
        }
        finally { if (ReferenceEquals(writing, __state)) writing = null; }
    }

    internal bool BeginWrite(PlayerStore __instance, out bool __state)
    {
        __state = false;
        if (!Enabled) return true;
        if (writing == null) return Refuse("直接写档缺少本次SaveGame完整状态发布，已阻止覆盖。");
        if (ReadyToWrite(__instance)) { __state = true; return true; }
        throw new SaveRefusedException();
    }

    internal void EndWrite(bool __state)
    {
        // Prefix admission alone is not a completed write. A rejected or
        // throwing native writer cannot open the first gameplay session.
        if (__state && initialSave) initialWriteCompleted = true;
    }
}
