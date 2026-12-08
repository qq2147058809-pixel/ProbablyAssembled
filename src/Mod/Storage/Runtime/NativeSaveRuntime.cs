// Copyright © 2026 阿铭。复用须先取得作者书面许可，详见项目根目录COPYRIGHT.md。
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace PCExpansion;

// Bind mod work to the current native session. Native save, load and menu
// operations are not conditional on completion of mod business transactions.
internal sealed class NativeSaveRuntime
{
    private const string GenerationMetadataKey = "pcexpansion.save-generation";
    private const string GenerationMetadataCurrent = "2.6";
    private const string NativeTargetKey = "pcexpansion.formal.native-target";
    private readonly WorkroomDriver driver;
    private readonly NativeLiveItems liveItems;
    private PlayerStore? owner;
    private string? run;
    private int slot;
    private bool pendingNew, initialSave, initialWriteCompleted, restoring, transitionPending;
    private bool preserveLiveItemRecord;
    private SaveAttempt? writing;
    private TransitionAttempt? transition;
    internal object SessionToken { get; private set; } = new object();
    internal object? InitialOperation { get; private set; }
    internal NativeSaveRuntime(WorkroomDriver driver, Func<bool> transactionsReady)
    { this.driver = driver; liveItems = new NativeLiveItems(this); }
    internal bool Enabled { get; private set; }
    internal bool OwnsDriver => ReferenceEquals(WorkroomDriver.Current, driver);
    internal Exception? LastFailure { get; private set; }
    internal string Status => !Enabled ? "存档接入未启用" : LastFailure != null ? "模组操作失败：" + LastFailure.Message :
        transitionPending ? "正在切换场景" : pendingNew ? "等待新档首次保存" : restoring ? "正在恢复存档" :
        owner != null && Current(owner) ? "已绑定原版会话；槽位=" + slot + "；runID=" + run : "无当前会话";
    internal sealed class SaveAttempt
    {
        internal readonly NativeSaveRuntime Runtime;
        internal readonly PlayerStore Store;
        internal readonly object SessionToken;
        internal SaveAttempt(NativeSaveRuntime runtime, PlayerStore store) { Runtime = runtime; Store = store; SessionToken = runtime.SessionToken; }
    }
    internal sealed class LoadAttempt
    {
        internal readonly NativeSaveRuntime Runtime;
        internal readonly object SessionToken = new object();
        internal LoadAttempt(NativeSaveRuntime runtime) { Runtime = runtime; }
    }
    internal sealed class TransitionAttempt
    {
        internal readonly NativeSaveRuntime Runtime;
        internal readonly object SessionToken;
        internal TransitionAttempt(NativeSaveRuntime runtime) { Runtime = runtime; SessionToken = runtime.SessionToken; }
    }
    internal void Activate()
    {
        NativeSaveHooks.ValidateBindings(); ClearSession(); Enabled = true;
        Report("正式存档接入已启用；原版保存、加载和离开流程不等待模组业务恢复。");
    }
    internal void Deactivate() { Enabled = false; ClearSession(); }
    internal void Report(string message) => Core.Log?.Msg("[PCExpansion] " + message);
    internal void Failed(string operation, Exception error)
    { LastFailure = error; Report(operation + "失败；本次模组操作结束，原版流程继续：" + error); }
    private static bool IsNativeCurrent(PlayerStore store) => PlayerStore.IsInstanceExist() && ReferenceEquals(PlayerStore.Instance, store);
    private bool Matches(PlayerStore store) => OwnsDriver && ReferenceEquals(owner, store) && IsNativeCurrent(store) &&
        !string.IsNullOrEmpty(run) && store.runID == run && store.saveSlotId == slot;
    internal bool Current(PlayerStore store) => Enabled && !transitionPending && !restoring && (!pendingNew || initialSave) && Matches(store);
    internal PlayerStore RequireCurrent()
    {
        if (owner == null || !Current(owner)) throw new InvalidOperationException("没有当前原版存档会话。");
        return owner;
    }
    internal void DisableSession(Action release)
    { using var call = NativeSaveHooks.Enter(this); release(); }
    private void ClearSession()
    {
        owner = null; run = null; slot = 0;
        pendingNew = initialSave = initialWriteCompleted = restoring = transitionPending = false;
        preserveLiveItemRecord = false;
        writing = null; transition = null; LastFailure = null;
        SessionToken = new object(); InitialOperation = null;
    }
    private void BeginNew(PlayerStore store)
    {
        var token = SessionToken;
        owner = store; pendingNew = true;
#if FORMAL_R04
        try { driver.StartingGifts.BeginNew(store); }
        catch (Exception error)
        {
            if (!ReferenceEquals(token, SessionToken)) return;
            driver.StartingGifts.SessionLeaving(); Failed("新档赠品开始", error);
        }
#endif
        if (!ReferenceEquals(token, SessionToken) || store.modData == null) return;
        var keys = store.modData.Keys.Where(key => key.StartsWith("pcrepair.", StringComparison.Ordinal) ||
            key.StartsWith("pcexpansion.", StringComparison.Ordinal) || key.StartsWith("pcexpansion:", StringComparison.Ordinal)).ToArray();
        foreach (var key in keys) store.modData.Remove(key);
    }
    internal bool BeginTransition(MethodBase method, out TransitionAttempt? state)
    {
        transition = state = Enabled ? new TransitionAttempt(this) : null;
        if (Enabled && owner != null) transitionPending = true;
        return true;
    }
    internal Exception? EndTransition(Exception? error, TransitionAttempt? state)
    {
        if (state != null && ReferenceEquals(transition, state) && ReferenceEquals(state.SessionToken, SessionToken) && error != null)
            transitionPending = false;
        return error;
    }
    internal bool BeginSession(PlayerStore store, MethodBase method, out LoadAttempt? state)
    {
        state = null;
        if (!Enabled) return true;
        state = new LoadAttempt(this);
        // Publish the new call identity before cleanup: native callbacks may start another load.
        SessionToken = state.SessionToken;
        LastFailure = null;
#if FORMAL_WORKROOM
        // Cleanup belongs to the old owner. Its failure must not reject the
        // user's load request or replay an old payment in the next session.
        try { driver.SessionLeaving(); }
        catch (Exception error) { if (ReferenceEquals(state.SessionToken, SessionToken)) Failed("离开模组会话", error); }
#endif
        if (!ReferenceEquals(state.SessionToken, SessionToken)) return true;
        var failure = LastFailure;
        ClearSession(); SessionToken = state.SessionToken; LastFailure = failure;
        if (method.Name == "StartNewGame") BeginNew(store);
        else { owner = store; restoring = true; }
        return true;
    }
    internal Exception? EndSession(Exception? error, LoadAttempt? state, MethodBase method)
    { if (state != null && ReferenceEquals(state.SessionToken, SessionToken) && error != null) ClearSession(); return error; }
    internal void BeginMenuReset(PlayerStore store, out bool state)
    {
        state = Enabled && transitionPending && !restoring && IsNativeCurrent(store);
        if (!state) return;
        var token = SessionToken;
        LastFailure = null;
#if FORMAL_WORKROOM
        try { driver.SessionLeaving(); }
        catch (Exception error) { if (ReferenceEquals(token, SessionToken)) Failed("返回菜单清理", error); }
#endif
        if (!ReferenceEquals(token, SessionToken)) return;
        var failure = LastFailure;
        ClearSession(); LastFailure = failure;
    }
    internal Exception? EndMenuReset(Exception? error, bool state) => error;
    internal bool BeginInitialSave(PlayerStore store, out bool state)
    {
        state = Enabled && pendingNew && ReferenceEquals(owner, store) && IsNativeCurrent(store);
        if (!state) return true;
        var token = SessionToken;
#if FORMAL_R04
        if (driver.StartingGifts.Executing)
        {
            // This native call allocates its own identity. Keep the outer
            // preparation receipt and publish only handoffs already confirmed.
            if (initialSave) { state = false; return true; }
            try { driver.StartingGifts.InterruptForInitialSave(store); }
            catch (Exception error) { if (ReferenceEquals(token, SessionToken)) Failed("保存已确认的开局赠品", error); }
            state = ReferenceEquals(token, SessionToken);
            if (state) { initialWriteCompleted = false; initialSave = true; }
            return true;
        }
#endif
        var operation = InitialOperation = new object();
#if FORMAL_R04
        try
        {
            driver.StartingGifts.HandleNewGame();
            if (ReferenceEquals(token, SessionToken) && ReferenceEquals(operation, InitialOperation))
                driver.StartingGifts.PrepareInitialSave(store);
        }
        catch (Exception error)
        {
            if (ReferenceEquals(token, SessionToken) && ReferenceEquals(operation, InitialOperation))
            { driver.StartingGifts.SessionLeaving(); Failed("新档赠品准备", error); }
        }
#endif
        state = ReferenceEquals(token, SessionToken) && ReferenceEquals(operation, InitialOperation);
        if (state) { initialWriteCompleted = false; initialSave = true; }
        return true;
    }
    internal Exception? EndInitialSave(Exception? error, bool state, PlayerStore store)
    {
        if (state)
        {
#if FORMAL_R04
            if (driver.StartingGifts.Executing)
            {
                // The outer new-game sequence will still perform its own InitialSave.
                // Do not bind a storage session or retire its operation on the inner slot.
                initialSave = false; initialWriteCompleted = false;
                if (error != null) Failed("首次保存", error);
                return error;
            }
#endif
            initialSave = false; InitialOperation = null;
            if (error != null) Failed("首次保存", error);
            if (initialWriteCompleted && Matches(store))
            {
                pendingNew = false;
#if FORMAL_WORKROOM
                var token = SessionToken;
                try { driver.SessionReady(store); }
                catch (Exception failure) { if (ReferenceEquals(token, SessionToken)) Failed("新档模组接入", failure); }
#endif
            }
        }
        return error;
    }
    internal void LoadEarly()
    {
        if (!Enabled || !restoring || owner == null) return;
        // Native LoadGame has already selected the destination slot here.
        // DuplicateSlot intentionally leaves the serialized source slot intact.
        run = owner.runID; slot = owner.saveSlotId;
    }
    internal void LoadLate()
    {
        if (!Enabled || !restoring || owner == null) return;
        var token = SessionToken;
        try
        {
            if (!liveItems.Restore(owner)) throw new InvalidOperationException("完整状态侧车未恢复。");
        }
        catch (Exception error)
        {
            if (ReferenceEquals(token, SessionToken))
            {
                preserveLiveItemRecord = true;
                Failed("模组物品恢复（本会话保留原记录，后续物品附加变化无法保存）", error);
            }
        }
        finally { if (ReferenceEquals(token, SessionToken)) restoring = false; }
    }
    internal void BeginDecode(PlayerStore store, out IDisposable? state, ref string raw)
    {
        state = Enabled ? ItemSetup.EnterRehydration() : null;
        // COMPAT_SAVE_1412_CLEANUP: only the active LoadGame receives the filtered inventory argument.
        if (!Enabled || !restoring || !Matches(store)) return;
        try { raw = LegacySaveCleanup.NativeInventory(raw); }
        catch (Exception error) { Failed("旧手册库存读取", error); }
    }
    internal Exception? EndDecode(Exception? error, IDisposable? state)
    { state?.Dispose(); return error; }
    internal bool BeginSave(PlayerStore store, out SaveAttempt? state)
    {
        state = null;
        if (!Enabled || writing != null) return true;
        var token = SessionToken;
        if (pendingNew && initialSave && ReferenceEquals(owner, store) && IsNativeCurrent(store) && !string.IsNullOrEmpty(store.runID))
        {
#if FORMAL_R04
            try { if (!driver.StartingGifts.Executing) driver.StartingGifts.BindInitialSave(store); }
            catch (Exception error) { if (ReferenceEquals(token, SessionToken)) Failed("新档赠品绑定", error); }
#endif
            if (!ReferenceEquals(token, SessionToken)) return true;
            store.modData ??= new Dictionary<string, string>();
            store.modData[GenerationMetadataKey] = GenerationMetadataCurrent;
            store.modData[NativeTargetKey] = NativeItemCodec.NativeTarget;
            run = store.runID; slot = store.saveSlotId;
        }
        // Foreign or retired callbacks cannot publish this driver's data.
        // They also cannot prevent the original game's own save operation.
        if (!Current(store)) return true;
        writing = state = new SaveAttempt(this, store);
        try
        {
            if (driver.Storage.Bound)
            {
                driver.BeforeServerRoomSave();
                if (!ReferenceEquals(token, SessionToken)) return true;
                driver.BeforeWorldSave();
                if (!ReferenceEquals(token, SessionToken)) return true;
                if (!driver.Storage.BeforeSave()) throw new InvalidOperationException("储物保存准备未通过，本次跳过物品侧车和储物文档写入。");
                if (!ReferenceEquals(token, SessionToken)) return true;
            }
            var liveRecord = preserveLiveItemRecord ? null : liveItems.CaptureForSave(store);
#if FORMAL_WORKROOM
            if (!ReferenceEquals(token, SessionToken)) return true;
            if (!driver.Storage.Writer.PrepareSave()) throw new InvalidOperationException("储物状态未能编码。");
#endif
            if (liveRecord != null)
            {
                store.modData ??= new Dictionary<string, string>();
                store.modData[NativeLiveItems.Key] = liveRecord;
            }
        }
        catch (Exception error) { if (ReferenceEquals(token, SessionToken)) Failed("模组保存准备", error); }
        return true;
    }
    internal Exception? EndSave(Exception? error, SaveAttempt? state)
    { if (ReferenceEquals(writing, state)) writing = null; return error; }
    internal bool BeginWrite(PlayerStore store, out bool state)
    { state = Enabled && ReferenceEquals(owner, store); return true; }
    internal void EndWrite(bool state) { if (state && initialSave) initialWriteCompleted = true; }
}
