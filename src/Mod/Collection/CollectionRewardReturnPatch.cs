using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace PCExpansion;

internal sealed partial class CollectionRewardRuntime
{
    private sealed class ReturnAttempt
    {
        internal readonly CollectionRewardContext Context;
        internal readonly MapUIManager Map;
        internal readonly GameGridInventory Ground;
        internal Action? Original, Scheduled;
        internal object? Closure;
        internal AfterhourLocation? Location;
        internal bool Approved, Entered, Returned, Invoking, WaitingScheduled, ResumeAllowed;
        internal ReturnAttempt(CollectionRewardContext context, MapUIManager map, GameGridInventory ground)
        { Context = context; Map = map; Ground = ground; }
    }
    private ReturnAttempt? returnAttempt;
    // A queued delegate keeps its own attempt alive. Weak closure witnesses
    // reject late direct callbacks without retaining completed trips forever.
    private readonly ConditionalWeakTable<object, ReturnAttempt> returnCallbacks = new();
    private bool ReturnPending => returnAttempt != null;

    // Healthy exposure permits normal play/save. Intercept only an actual
    // departure that must settle this runtime's assets, or its exact retry.
    internal bool BeforeReturnNow(MapUIManager map)
    {
        if (returnAttempt is { } attempt)
        {
            if (executing || attempt.Invoking || attempt.Entered || attempt.WaitingScheduled || !attempt.ResumeAllowed ||
                !ReturnCurrent(attempt, map) || attempt.Original == null) return false;
            try { InvokeReturnAction(attempt); }
            catch (Exception error) { Report("return-resume", error); }
            return false; // Resume the captured action, never schedule a second blackscreen.
        }
        if (active == null && exposures.Count == 0) return true;
        if (!PrepareReturnAssets()) return false;
        if (active == null && exposures.Count == 0) return true;
        var context = adapter.ReadContext();
        var ground = adapter.ScavengingInventory();
        if (context == null || ground == null) return false;
        returnAttempt = new ReturnAttempt(context, map, ground);
        return true;
    }
    internal void AfterReturnIntent(MapUIManager map, Exception? error)
    {
        // A normal guard return before the unique blackscreen call scheduled
        // no action for this intent. Keep all exposures, release only that intent.
        if (returnAttempt is not { } attempt || !ReferenceEquals(attempt.Map, map)) return;
        if (attempt.Original == null && error == null) returnAttempt = null;
        else if (error != null && !attempt.Entered && !attempt.Returned)
        {
            // StartCoroutine may have queued the Action before throwing. The
            // retained wrapper still rejects that late callback after recovery.
            attempt.WaitingScheduled = false;
            attempt.ResumeAllowed = attempt.Original != null;
        }
    }
    internal Action CaptureReturnAction(MapUIManager map, Action original)
    {
        var attempt = returnAttempt;
        if (attempt == null) return original;
        if (!ReturnCurrent(attempt, map) || attempt.Original != null && !ReferenceEquals(attempt.Original, original) ||
            !CollectionRewardReturnPatch.IsReturnAction(original, map, out var location) ||
            !ReferenceEquals(location, CollectionRewardReturnPatch.CurrentLocation(map)))
            throw new InvalidOperationException("返店动作不是当前收藏交接的原始异步尝试。");
        attempt.Original = original; attempt.Closure = original.Target; attempt.Location = location;
        if (returnCallbacks.TryGetValue(original.Target!, out var registered))
        {
            if (!ReferenceEquals(registered, attempt)) throw new InvalidOperationException("返店原闭包已经属于另一尝试。");
        }
        else returnCallbacks.Add(original.Target!, attempt);
        attempt.WaitingScheduled = true; attempt.ResumeAllowed = false;
        return attempt.Scheduled ??= () => InvokeScheduledReturn(attempt);
    }
    private void InvokeScheduledReturn(ReturnAttempt attempt)
    {
        if (attempt.Returned || attempt.Entered || attempt.Invoking || !ReferenceEquals(returnAttempt, attempt)) return;
        attempt.WaitingScheduled = false;
        InvokeReturnAction(attempt);
    }
    private void InvokeReturnAction(ReturnAttempt attempt)
    {
        if (attempt.Returned || attempt.Entered || attempt.Invoking) return;
        if (!ReturnIntentCurrent(attempt)) { attempt.ResumeAllowed = true; return; }
        attempt.Invoking = true; attempt.ResumeAllowed = false;
        try { attempt.Original!(); }
        finally
        {
            attempt.Invoking = false;
            if (!attempt.Entered && !attempt.Returned) attempt.ResumeAllowed = true;
        }
    }
    internal bool BeforeReturnCallback(object closure)
    {
        var attempt = returnAttempt;
        if (returnCallbacks.TryGetValue(closure, out var registered) && !ReferenceEquals(registered, attempt)) return false;
        if (attempt == null) return true;
        if (!ReferenceEquals(attempt.Closure, closure) || !attempt.Invoking || attempt.Entered || executing || !ReturnIntentCurrent(attempt)) return false;
        try
        {
            // inTransit is already true. Use the captured ground and original
            // candidate ownership; new-reward channel availability is irrelevant.
            if (!PrepareReturnAssets() || !SettleExposures()) return false;
            if (!ReturnIntentCurrent(attempt)) return false;
            attempt.Approved = true;
            return true;
        }
        catch (Exception error) { Report("return-settlement", error); return false; }
    }
    internal bool EnterReturnCallback(object closure)
    {
        var attempt = returnAttempt;
        if (returnCallbacks.TryGetValue(closure, out var registered) && !ReferenceEquals(registered, attempt)) return false;
        if (attempt == null) return true;
        if (!ReferenceEquals(attempt.Closure, closure) || !attempt.Invoking || !attempt.Approved || attempt.Entered || executing || !ReturnIntentCurrent(attempt))
            return false;
        attempt.Approved = false; attempt.Entered = true;
        return true;
    }
    internal void AfterReturnCallback(object closure, bool entered, Exception? error)
    {
        var attempt = returnAttempt;
        if (attempt == null || !ReferenceEquals(attempt.Closure, closure) || !entered || !attempt.Entered) return;
        if (error != null)
        {
            // Current/inTransit change halfway through OnReturning. They cannot
            // prove the remaining native callback completed, so never replay it.
            Report("return-native-started", error); return;
        }
        if (!ReturnCurrent(attempt, attempt.Map)) return;
        attempt.Returned = true;
        returnAttempt = null;
    }
    private bool ReturnIntentCurrent(ReturnAttempt attempt) =>
        ReturnCurrent(attempt, attempt.Map) && ReferenceEquals(attempt.Location, CollectionRewardReturnPatch.CurrentLocation(attempt.Map)) &&
        ReferenceEquals(EmporiumEntry.Instance?.afterhourInventory, attempt.Ground);
    private bool ReturnCurrent(ReturnAttempt attempt, MapUIManager map) =>
        ReferenceEquals(attempt.Map, map) && adapter.IsCurrent(attempt.Context) &&
        ReferenceEquals(MapUIManager.Instance, map);
}

// Native return has a synchronous intent and a delayed action. Capture the
// original Action before StartCoroutine can fail; reject the action before its
// first native effect. No other travel action is wrapped or replayed.
internal static class CollectionRewardReturnPatch
{
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
    private static readonly Type Closure = typeof(MapUIManager).GetNestedType("<>c__DisplayClass47_0", BindingFlags.NonPublic)
        ?? throw new InvalidOperationException("原生返店闭包类型不匹配。");
    private static readonly FieldInfo Map = RequiredField("<>4__this", typeof(MapUIManager));
    private static readonly FieldInfo Location = RequiredField("location", typeof(AfterhourLocation));
    private static readonly MethodInfo Callback = Closure.GetMethod("<ReturnNow>b__0", Instance, null, Type.EmptyTypes, null)
        ?? throw new InvalidOperationException("原生返店回调不匹配。");
    private static readonly MethodInfo Black = typeof(StoreUIManager).GetMethod("StartBlackscreenSequence", Instance, null,
        new[] { typeof(bool), typeof(Action), typeof(Action), typeof(float), typeof(float) }, null)
        ?? throw new InvalidOperationException("原生返店黑屏入口不匹配。");
    private static readonly FieldInfo Current = typeof(MapUIManager).GetField("<Current>k__BackingField", Instance)
        ?? throw new InvalidOperationException("原生返店位置字段不匹配。");
    internal static AfterhourLocation? CurrentLocation(MapUIManager map) => (AfterhourLocation?)Current.GetValue(map);
    private static bool EnterOriginal(object closure)
    {
        var runtime = WorkroomDriver.Current?.CollectionRewards;
        try { return runtime?.EnterReturnCallback(closure) ?? true; }
        catch (Exception error) { runtime?.Report("return-native-entry", error); return false; }
    }
    private static FieldInfo RequiredField(string name, Type type)
    {
        var field = Closure.GetField(name, Instance);
        return field != null && field.FieldType == type ? field : throw new InvalidOperationException("原生返店闭包字段不匹配：" + name);
    }
    internal static bool IsReturnAction(Action action, MapUIManager map, out AfterhourLocation? location)
    {
        location = null;
        if (action.Method != Callback || action.Target == null || action.Target.GetType() != Closure ||
            !ReferenceEquals(Map.GetValue(action.Target), map)) return false;
        location = (AfterhourLocation?)Location.GetValue(action.Target);
        return location != null;
    }
    private static void StartBlack(StoreUIManager manager, bool full, Action during, Action? after, float wait, float sequence)
    {
        if (during != null && during.Target != null && during.Target.GetType() == Closure)
        {
            var map = (MapUIManager)Map.GetValue(during.Target)!;
            during = WorkroomDriver.Current?.CollectionRewards.CaptureReturnAction(map, during) ?? during;
        }
        // This exact native capability remains the single blackscreen scheduler.
        manager.StartBlackscreenSequence(full, during, after!, wait, sequence);
    }

    [HarmonyPatch(typeof(MapUIManager), nameof(MapUIManager.ReturnNow))]
    private static class Intent
    {
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(MapUIManager __instance)
        {
            var runtime = WorkroomDriver.Current?.CollectionRewards;
            if (runtime == null) return true;
            try { return runtime.BeforeReturnNow(__instance); }
            catch (Exception error) { runtime.Report("return-intent", error); return !runtime.Pending && runtime.ExposureCount == 0; }
        }
        private static Exception? Finalizer(MapUIManager __instance, Exception? __exception)
        {
            var runtime = WorkroomDriver.Current?.CollectionRewards;
            try { runtime?.AfterReturnIntent(__instance, __exception); }
            catch (Exception error) { runtime?.Report("return-intent-exit", error); }
            return __exception;
        }
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var count = 0;
            foreach (var instruction in instructions)
            {
                if (instruction.Calls(Black))
                {
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = typeof(CollectionRewardReturnPatch).GetMethod(nameof(StartBlack), BindingFlags.Static | BindingFlags.NonPublic)!;
                    count++;
                }
                yield return instruction;
            }
            if (count != 1) throw new InvalidOperationException("原生ReturnNow必须具有唯一原Action黑屏调用。");
        }
    }
    [HarmonyPatch]
    private static class Delayed
    {
        private static MethodBase TargetMethod()
        {
            if (Callback.ReturnType != typeof(void) || Callback.IsStatic || Callback.IsGenericMethod)
                throw new InvalidOperationException("原生返店回调结构变化。");
            return Callback;
        }
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
        {
            var code = instructions.ToList();
            if (code.Count == 0) throw new InvalidOperationException("原生返店回调没有方法体。");
            var original = generator.DefineLabel();
            code[0].labels.Add(original);
            // Prefix approval is not a witness that other Harmony prefixes let
            // the original body run. This marker precedes its first real effect.
            yield return new CodeInstruction(OpCodes.Ldarg_0);
            yield return new CodeInstruction(OpCodes.Call, typeof(CollectionRewardReturnPatch).GetMethod(nameof(EnterOriginal), BindingFlags.Static | BindingFlags.NonPublic)!);
            yield return new CodeInstruction(OpCodes.Brtrue, original);
            yield return new CodeInstruction(OpCodes.Ret);
            foreach (var instruction in code) yield return instruction;
        }
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(object __instance, out bool __state)
        {
            __state = false;
            var runtime = WorkroomDriver.Current?.CollectionRewards;
            try { __state = runtime?.BeforeReturnCallback(__instance) ?? true; }
            catch (Exception error) { runtime?.Report("return-callback-entry", error); }
            return __state;
        }
        private static Exception? Finalizer(object __instance, bool __state, Exception? __exception)
        {
            var runtime = WorkroomDriver.Current?.CollectionRewards;
            try { runtime?.AfterReturnCallback(__instance, __state, __exception); }
            catch (Exception error) { runtime?.Report("return-callback-exit", error); }
            return __exception;
        }
    }
}
